//! The seam for other programs: what `System.Diagnostics.Process` asks of the
//! host.
//!
//! One hook, [`crate::Host::program`], takes a [`ProgramOp`] and answers a
//! number: a handle, a count or a status `>= 0`, or one of the negative values
//! below. A host without other programs writes nothing: the default answers
//! [`UNSUPPORTED`], which `Process.Start` turns into a
//! `PlatformNotSupportedException`. With `std` the default is real
//! ([`std_program`]).

#[allow(unused_imports)]
use crate::prelude::*;

/// No timeout.
pub const FOREVER: u32 = u32::MAX;

/// Nothing came, or it has not ended, within the time given.
pub const TIMED_OUT: i64 = -1;
/// There is no such program.
pub const NOT_FOUND: i64 = -2;
/// It is there, but this program must not start it.
pub const DENIED: i64 = -13;
/// The handle names nothing (any more), or its input is closed.
pub const GONE: i64 = -32;
/// This host starts no programs.
pub const UNSUPPORTED: i64 = -38;
/// Anything else that went wrong.
pub const FAILED: i64 = -5;

/// How to start a program.
#[derive(Debug, Default)]
pub struct ProgramStart {
    /// A path, or a name to be looked for.
    pub file: String,
    pub args: Vec<String>,
    /// `ProcessStartInfo.Arguments`: one text, with quotes. `None` = [`args`](Self::args).
    pub line: Option<String>,
    /// Its folder; empty = this program's.
    pub folder: String,
    /// Its whole environment; `None` = this program's.
    pub environment: Option<Vec<(String, String)>>,
    pub input: bool,
    pub output: bool,
    pub error: bool,
    /// `UseShellExecute`: `file` may be a document or an address, to be shown
    /// by whatever shows such things.
    pub open: bool,
    /// Without a window of its own.
    pub no_window: bool,
}

/// One question about a program. `h` is the handle [`Start`](Self::Start) gave.
#[derive(Debug)]
pub enum ProgramOp<'a> {
    Start(&'a ProgramStart),
    /// Its number in the system.
    Id { h: u64 },
    /// What it printed (or, with `error`, what it printed to its standard
    /// error). 0 = there will be no more.
    Read { h: u64, error: bool, room: &'a mut [u8], timeout_ms: u32 },
    /// Bytes for its standard input; answers how many it took, 0 = later again.
    Write { h: u64, data: &'a [u8] },
    /// There is no more input.
    CloseInput { h: u64 },
    /// Its exit code, as the 32 bits it is.
    Wait { h: u64, timeout_ms: u32 },
    /// Ends it, with `tree` everything it started too.
    Kill { h: u64, tree: bool },
    /// The handle is not needed any more; the program goes on.
    Release { h: u64 },
}

/// The words of a command line, as a C program's `main` gets them: blanks
/// part them, `"` keeps blanks, `\"` is a quote.
pub fn words(line: &str) -> Vec<String> {
    let mut out = Vec::new();
    let mut word: Option<String> = None;
    let mut quoted = false;
    let mut slashes = 0;
    for c in line.chars() {
        if c == '\\' {
            slashes += 1;
            continue;
        }
        if slashes > 0 {
            let w = word.get_or_insert_with(String::new);
            let shown = if c == '"' { slashes / 2 } else { slashes };
            w.extend(core::iter::repeat_n('\\', shown));
            let literal = c == '"' && slashes % 2 == 1;
            slashes = 0;
            if literal {
                w.push('"');
                continue;
            }
        }
        match c {
            '"' => {
                quoted = !quoted;
                word.get_or_insert_with(String::new);
            }
            ' ' | '\t' if !quoted => out.extend(word.take()),
            _ => word.get_or_insert_with(String::new).push(c),
        }
    }
    if slashes > 0 {
        word.get_or_insert_with(String::new).extend(core::iter::repeat_n('\\', slashes));
    }
    out.extend(word);
    out
}

#[cfg(feature = "std")]
mod real {
    use super::*;
    use std::collections::{HashMap, VecDeque};
    use std::io::{ErrorKind, Read, Write};
    use std::process::{Child, ChildStdin, Command, Stdio};
    use std::sync::{Arc, Condvar, Mutex, OnceLock};
    use std::time::{Duration, Instant};

    /// How much a program may print before somebody reads it.
    const ROOM: usize = 1 << 20;

    #[derive(Default)]
    struct Stream {
        text: Mutex<(VecDeque<u8>, bool)>,
        changed: Condvar,
    }

    struct Program {
        id: u32,
        child: Mutex<Child>,
        input: Mutex<Option<ChildStdin>>,
        output: Arc<Stream>,
        error: Arc<Stream>,
    }

    fn table() -> &'static Mutex<(u64, HashMap<u64, Arc<Program>>)> {
        static TABLE: OnceLock<Mutex<(u64, HashMap<u64, Arc<Program>>)>> = OnceLock::new();
        TABLE.get_or_init(Default::default)
    }

    fn of(h: u64) -> Option<Arc<Program>> {
        table().lock().ok()?.1.get(&h).cloned()
    }

    /// A thread carries what the program prints into a [`Stream`].
    fn carry(from: Option<impl Read + Send + 'static>) -> Arc<Stream> {
        let stream = Arc::new(Stream::default());
        let to = stream.clone();
        let Some(mut from) = from else {
            to.text.lock().unwrap().1 = true;
            return stream;
        };
        std::thread::spawn(move || {
            let mut part = [0u8; 16 << 10];
            loop {
                let n = match from.read(&mut part) {
                    Ok(n) => n,
                    Err(e) if e.kind() == ErrorKind::Interrupted => continue,
                    Err(_) => 0,
                };
                let mut text = to.text.lock().unwrap();
                while text.0.len() > ROOM && Arc::strong_count(&to) > 1 {
                    text = to.changed.wait_timeout(text, Duration::from_millis(100)).unwrap().0;
                }
                text.0.extend(&part[..n]);
                text.1 = n == 0;
                to.changed.notify_all();
                if n == 0 {
                    return;
                }
            }
        });
        stream
    }

    fn command(s: &ProgramStart) -> Command {
        if s.open {
            let args = s.args.iter().map(String::as_str);
            let mut c;
            if cfg!(windows) {
                c = Command::new("cmd");
                c.args(["/c", "start", "", &s.file]);
            } else {
                c = Command::new(if cfg!(target_os = "macos") { "open" } else { "xdg-open" });
                c.arg(&s.file);
            }
            c.args(args);
            return c;
        }
        let mut c = Command::new(&s.file);
        match &s.line {
            #[cfg(windows)]
            Some(line) => {
                use std::os::windows::process::CommandExt;
                c.raw_arg(line);
            }
            #[cfg(not(windows))]
            Some(line) => {
                c.args(words(line));
            }
            None => {
                c.args(&s.args);
            }
        }
        c
    }

    fn start(s: &ProgramStart) -> i64 {
        let mut c = command(s);
        if !s.folder.is_empty() {
            c.current_dir(&s.folder);
        }
        if let Some(all) = &s.environment {
            c.env_clear().envs(all.iter().map(|(k, v)| (k, v)));
        }
        let pipe = |yes: bool| if yes { Stdio::piped() } else { Stdio::inherit() };
        c.stdin(pipe(s.input)).stdout(pipe(s.output)).stderr(pipe(s.error));
        #[cfg(windows)]
        if s.no_window {
            use std::os::windows::process::CommandExt;
            c.creation_flags(0x0800_0000);
        }
        let mut child = match c.spawn() {
            Ok(c) => c,
            Err(e) => {
                return match e.kind() {
                    ErrorKind::NotFound => NOT_FOUND,
                    ErrorKind::PermissionDenied => DENIED,
                    ErrorKind::Unsupported => UNSUPPORTED,
                    _ => FAILED,
                }
            }
        };
        let program = Program {
            id: child.id(),
            input: Mutex::new(child.stdin.take()),
            output: carry(child.stdout.take()),
            error: carry(child.stderr.take()),
            child: Mutex::new(child),
        };
        let mut all = table().lock().unwrap();
        all.0 += 1;
        let h = all.0;
        all.1.insert(h, Arc::new(program));
        h as i64
    }

    fn until(timeout_ms: u32) -> Option<Instant> {
        (timeout_ms != FOREVER).then(|| Instant::now() + Duration::from_millis(timeout_ms as u64))
    }

    fn read(stream: &Stream, room: &mut [u8], timeout_ms: u32) -> i64 {
        let end = until(timeout_ms);
        let mut text = stream.text.lock().unwrap();
        loop {
            if !text.0.is_empty() {
                let n = text.0.len().min(room.len());
                for (to, from) in room.iter_mut().zip(text.0.drain(..n)) {
                    *to = from;
                }
                stream.changed.notify_all();
                return n as i64;
            }
            if text.1 {
                return 0;
            }
            let left = end.map_or(Duration::from_secs(1), |e| e.saturating_duration_since(Instant::now()));
            if left.is_zero() {
                return TIMED_OUT;
            }
            text = stream.changed.wait_timeout(text, left).unwrap().0;
        }
    }

    fn wait(p: &Program, timeout_ms: u32) -> i64 {
        let end = until(timeout_ms);
        let mut nap = 1;
        loop {
            match p.child.lock().unwrap().try_wait() {
                Ok(Some(status)) => {
                    #[cfg(unix)]
                    let code = {
                        use std::os::unix::process::ExitStatusExt;
                        status.code().unwrap_or_else(|| 128 + status.signal().unwrap_or(0))
                    };
                    #[cfg(not(unix))]
                    let code = status.code().unwrap_or(-1);
                    return code as u32 as i64;
                }
                Ok(None) => {}
                Err(_) => return FAILED,
            }
            let left = end.map_or(Duration::from_secs(1), |e| e.saturating_duration_since(Instant::now()));
            if left.is_zero() {
                return TIMED_OUT;
            }
            std::thread::sleep(left.min(Duration::from_millis(nap)));
            nap = (nap * 2).min(16);
        }
    }

    pub fn std_program(op: ProgramOp<'_>) -> i64 {
        let h = match &op {
            ProgramOp::Start(s) => return start(s),
            ProgramOp::Release { h } => return table().lock().unwrap().1.remove(h).map_or(GONE, |_| 0),
            ProgramOp::Id { h } | ProgramOp::Read { h, .. } | ProgramOp::Write { h, .. } | ProgramOp::CloseInput { h } | ProgramOp::Wait { h, .. } | ProgramOp::Kill { h, .. } => *h,
        };
        let Some(p) = of(h) else { return GONE };
        match op {
            ProgramOp::Id { .. } => p.id as i64,
            ProgramOp::Read { error, room, timeout_ms, .. } => read(if error { &p.error } else { &p.output }, room, timeout_ms),
            ProgramOp::Write { data, .. } => match p.input.lock().unwrap().as_mut().map(|i| i.write_all(data).and_then(|()| i.flush())) {
                Some(Ok(())) => data.len() as i64,
                _ => GONE,
            },
            ProgramOp::CloseInput { .. } => p.input.lock().unwrap().take().map_or(GONE, |_| 0),
            ProgramOp::Wait { timeout_ms, .. } => wait(&p, timeout_ms),
            ProgramOp::Kill { tree, .. } => {
                if tree && cfg!(windows) && wait(&p, 0) == TIMED_OUT {
                    let mut c = Command::new("taskkill");
                    let _ = c.args(["/pid", &p.id.to_string(), "/t", "/f"]).stdin(Stdio::null()).stdout(Stdio::null()).stderr(Stdio::null()).status();
                }
                let _ = p.child.lock().unwrap().kill();
                0
            }
            ProgramOp::Start(_) | ProgramOp::Release { .. } => 0,
        }
    }
}

#[cfg(feature = "std")]
pub use real::std_program;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_line_becomes_the_words_main_would_get() {
        for (line, want) in [
            ("a b  c", vec!["a", "b", "c"]),
            ("\"a b\" c", vec!["a b", "c"]),
            ("a\\\"b", vec!["a\"b"]),
            ("\"a\\\\\" b", vec!["a\\", "b"]),
            ("c:\\x\\y \"\"", vec!["c:\\x\\y", ""]),
            ("  ", vec![]),
            ("x\\", vec!["x\\"]),
        ] {
            assert_eq!(words(line), want, "{line}");
        }
    }

    #[cfg(feature = "std")]
    #[test]
    fn a_program_reads_prints_and_ends() {
        let s = if cfg!(windows) {
            ProgramStart { file: "cmd".into(), line: Some("/c \"set /p X= & call echo %X%! & echo salah 1>&2 & exit 3\"".into()), input: true, output: true, error: true, no_window: true, ..Default::default() }
        } else {
            ProgramStart { file: "sh".into(), args: vec!["-c".into(), "read X; echo $X!; echo salah >&2; exit 3".into()], input: true, output: true, error: true, ..Default::default() }
        };
        let h = std_program(ProgramOp::Start(&s)) as u64;
        assert!(h as i64 > 0);
        let mut room = [0; 256];
        assert_eq!(std_program(ProgramOp::Wait { h, timeout_ms: 0 }), TIMED_OUT);
        assert_eq!(std_program(ProgramOp::Write { h, data: b"halo\r\n" }), 6);
        assert_eq!(std_program(ProgramOp::CloseInput { h }), 0);
        for (error, want) in [(false, "halo!"), (true, "salah")] {
            let mut text = String::new();
            loop {
                match std_program(ProgramOp::Read { h, error, room: &mut room, timeout_ms: 20_000 }) {
                    0 => break,
                    n => text.push_str(core::str::from_utf8(&room[..usize::try_from(n).unwrap()]).unwrap()),
                }
            }
            assert_eq!(text.split_whitespace().collect::<String>(), want);
        }
        assert_eq!(std_program(ProgramOp::Wait { h, timeout_ms: 20_000 }), 3);
        assert_eq!(std_program(ProgramOp::Release { h }), 0);
        assert_eq!(std_program(ProgramOp::Id { h }), GONE);
        assert_eq!(std_program(ProgramOp::Start(&ProgramStart { file: "no-such-program-here".into(), ..Default::default() })), NOT_FOUND);
    }
}

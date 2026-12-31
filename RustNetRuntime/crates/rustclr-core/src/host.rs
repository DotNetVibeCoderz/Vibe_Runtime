//! The seam between the runtime and its embedder.
//!
//! Console output, standard input and the clock all go through this trait so
//! that a hosting application — the CodeGen IDE, a test harness, an embedded
//! target with no OS console — can redirect them.

#[cfg(feature = "std")]
use std::io::Write;

#[allow(unused_imports)]
use crate::prelude::*;

/// Services the runtime needs from its host.
pub trait Host: Send {
    fn write_out(&mut self, text: &str);
    fn write_err(&mut self, text: &str);
    /// Returns `None` at end of input.
    fn read_line(&mut self) -> Option<String>;
    /// Milliseconds since an arbitrary fixed origin, for `Stopwatch`.
    fn monotonic_millis(&mut self) -> u64;
    /// Unix epoch milliseconds, for `DateTime.Now`.
    fn wall_clock_millis(&mut self) -> i64;

    /// Minutes the local time zone is ahead of UTC, for `DateTime.Now`.
    ///
    /// Zero by default, which makes `Now` equal `UtcNow`: correct on a board
    /// with no time zone and on a server running in UTC. A browser host knows
    /// the real offset and overrides it.
    fn utc_offset_minutes(&mut self) -> i32 {
        0
    }

    /// Monotonic nanoseconds, for the profiler.
    ///
    /// Milliseconds by default, scaled — correct but coarse, which is the
    /// right answer for a host that has nothing finer. A host with a
    /// high-resolution clock should override it: at a 1 ms sampling period a
    /// millisecond clock cannot tell a sample that arrived on time from one
    /// that arrived twice as late.
    fn monotonic_nanos(&mut self) -> u64 {
        self.monotonic_millis().saturating_mul(1_000_000)
    }

    /// Asks an event loop to call back after `millis`, for a runtime without
    /// threads (a browser tab).
    ///
    /// `Task.Delay` and `CancellationTokenSource.CancelAfter` arm one of these.
    /// A host that answers `true` promises to call
    /// `rustclr_bcl::timers::fire(interp, ticket)` once the time has passed
    /// and no managed code is running. `false`, the default, means there is no
    /// loop to come back from: a delay then sleeps where it stands.
    fn arm_timer(&mut self, ticket: u32, millis: u64) -> bool {
        let _ = (ticket, millis);
        false
    }

    /// Command-line arguments visible to the program.
    fn args(&self) -> &[String] {
        &[]
    }
    /// Requests process exit with a code; the runtime honours it at the next
    /// safe point.
    fn exit(&mut self, code: i32) {
        let _ = code;
    }
    /// Ends the process here and now, every thread with it: `Environment.Exit`
    /// on a thread that is not the program's first. A host that shares its
    /// process with something else leaves it alone.
    fn exit_process(&mut self, code: i32) {
        let _ = code;
    }

    // File hooks, for `System.IO.File` / `Directory`. The defaults are
    // `std::fs` where there is `std` (every desktop host gets real files),
    // and "no file system" without it (a board: every file is missing and
    // every write fails). An embedder with its own file system overrides
    // them.

    /// The whole file at `path`; `None` = no such file.
    fn file_read(&mut self, path: &str) -> Option<Vec<u8>> {
        #[cfg(feature = "std")]
        return std::fs::read(path).ok();
        #[cfg(not(feature = "std"))]
        {
            let _ = path;
            None
        }
    }

    /// Writes (or with `append`, appends to) the file at `path`, creating it.
    /// Returns whether it worked.
    fn file_write(&mut self, path: &str, data: &[u8], append: bool) -> bool {
        #[cfg(feature = "std")]
        return if append {
            std::fs::OpenOptions::new().create(true).append(true).open(path).and_then(|mut f| f.write_all(data)).is_ok()
        } else {
            std::fs::write(path, data).is_ok()
        };
        #[cfg(not(feature = "std"))]
        {
            let _ = (path, data, append);
            false
        }
    }

    /// What `path` names, for `File.Exists` / `Directory.Exists`.
    fn path_kind(&mut self, path: &str) -> PathKind {
        #[cfg(feature = "std")]
        return match std::fs::metadata(path) {
            Ok(m) if m.is_dir() => PathKind::Directory,
            Ok(_) => PathKind::File,
            Err(_) => PathKind::Missing,
        };
        #[cfg(not(feature = "std"))]
        {
            let _ = path;
            PathKind::Missing
        }
    }

    /// How many bytes a file has. The default reads it.
    fn path_length(&mut self, path: &str) -> Option<u64> {
        #[cfg(feature = "std")]
        if let Ok(m) = std::fs::metadata(path) {
            return m.is_file().then_some(m.len());
        }
        self.file_read(path).map(|bytes| bytes.len() as u64)
    }

    /// Reads the bytes from `at` on of a file into `room`, as many as there
    /// are; `None` = no such file. The default without `std` reads it whole.
    fn file_read_at(&mut self, path: &str, at: u64, room: &mut [u8]) -> Option<usize> {
        #[cfg(feature = "std")]
        return held::with(path, false, |file| {
            use std::io::{ErrorKind, Read, Seek, SeekFrom};
            file.seek(SeekFrom::Start(at))?;
            let mut done = 0;
            while done < room.len() {
                match file.read(&mut room[done..]) {
                    Ok(0) => break,
                    Ok(n) => done += n,
                    Err(e) if e.kind() == ErrorKind::Interrupted => {}
                    Err(e) => return Err(e),
                }
            }
            Ok(done)
        });
        #[cfg(not(feature = "std"))]
        {
            let all = self.file_read(path)?;
            let part = all.get(at as usize..).unwrap_or(&[]);
            let n = part.len().min(room.len());
            room[..n].copy_from_slice(&part[..n]);
            Some(n)
        }
    }

    /// Writes `data` over the bytes from `at` on of a file that is there; it
    /// grows as needed, with zeros in a gap. Returns whether it worked.
    fn file_write_at(&mut self, path: &str, at: u64, data: &[u8]) -> bool {
        #[cfg(feature = "std")]
        return held::with(path, true, |file| {
            use std::io::{Seek, SeekFrom, Write as _};
            file.seek(SeekFrom::Start(at))?;
            file.write_all(data)
        })
        .is_some();
        #[cfg(not(feature = "std"))]
        {
            let Some(mut all) = self.file_read(path) else { return false };
            let end = at as usize + data.len();
            if all.len() < end {
                all.resize(end, 0);
            }
            all[at as usize..end].copy_from_slice(data);
            self.file_write(path, &all, false)
        }
    }

    /// Cuts a file, or fills it up with zeros. Returns whether it worked.
    fn file_set_length(&mut self, path: &str, length: u64) -> bool {
        #[cfg(feature = "std")]
        return held::with(path, true, |file| file.set_len(length)).is_some();
        #[cfg(not(feature = "std"))]
        {
            let Some(mut all) = self.file_read(path) else { return false };
            all.resize(length as usize, 0);
            self.file_write(path, &all, false)
        }
    }

    /// The program is done with a file it read or wrote in parts. A host that
    /// kept it open lets go; what comes for that path next starts afresh.
    fn file_close(&mut self, path: &str) {
        #[cfg(feature = "std")]
        held::forget(path);
        #[cfg(not(feature = "std"))]
        let _ = path;
    }

    /// When a file or directory was last written, in milliseconds since 1970
    /// (UTC), where the host keeps that.
    fn path_written(&mut self, path: &str) -> Option<i64> {
        #[cfg(feature = "std")]
        {
            let written = std::fs::metadata(path).ok()?.modified().ok()?;
            return Some(match written.duration_since(std::time::UNIX_EPOCH) {
                Ok(d) => d.as_millis() as i64,
                Err(e) => -(e.duration().as_millis() as i64),
            });
        }
        #[cfg(not(feature = "std"))]
        {
            let _ = path;
            None
        }
    }

    /// Sets when a file or directory was last written; false where the host
    /// keeps no such time or will not have it changed.
    fn path_set_written(&mut self, path: &str, millis: i64) -> bool {
        #[cfg(feature = "std")]
        {
            let span = std::time::Duration::from_millis(millis.unsigned_abs());
            let at = if millis < 0 { std::time::UNIX_EPOCH - span } else { std::time::UNIX_EPOCH + span };
            std::fs::OpenOptions::new().write(true).open(path).and_then(|f| f.set_modified(at)).is_ok()
        }
        #[cfg(not(feature = "std"))]
        {
            let _ = (path, millis);
            false
        }
    }

    /// Gives a file or a directory another path. Returns whether it worked.
    fn path_rename(&mut self, from: &str, to: &str) -> bool {
        #[cfg(feature = "std")]
        {
            held::forget(from);
            held::forget(to);
            return std::fs::rename(from, to).is_ok();
        }
        #[cfg(not(feature = "std"))]
        {
            let _ = (from, to);
            false
        }
    }

    /// Deletes a file or an empty directory. Returns whether it worked.
    fn path_delete(&mut self, path: &str) -> bool {
        self.file_close(path);
        #[cfg(feature = "std")]
        return match std::fs::metadata(path) {
            Ok(m) if m.is_dir() => std::fs::remove_dir(path).is_ok(),
            Ok(_) => std::fs::remove_file(path).is_ok(),
            Err(_) => false,
        };
        #[cfg(not(feature = "std"))]
        {
            let _ = path;
            false
        }
    }

    /// Creates a directory and its missing parents. Returns whether it exists
    /// afterwards.
    fn dir_create(&mut self, path: &str) -> bool {
        #[cfg(feature = "std")]
        return std::fs::create_dir_all(path).is_ok();
        #[cfg(not(feature = "std"))]
        {
            let _ = path;
            false
        }
    }

    /// The entries of a directory as (name, is a directory), sorted by name;
    /// `None` = not a directory.
    fn dir_list(&mut self, path: &str) -> Option<Vec<(String, bool)>> {
        #[cfg(feature = "std")]
        {
            let mut out: Vec<(String, bool)> = std::fs::read_dir(path)
                .ok()?
                .filter_map(|e| e.ok())
                .map(|e| (e.file_name().to_string_lossy().into_owned(), e.file_type().map(|t| t.is_dir()).unwrap_or(false)))
                .collect();
            out.sort();
            return Some(out);
        }
        #[cfg(not(feature = "std"))]
        {
            let _ = path;
            None
        }
    }

    /// The bytes of an assembly `Assembly.Load` / `LoadFrom` asked for, by
    /// what the program passed (a simple name, a display name or a path),
    /// after the already-loaded assemblies were searched. `None` = not found.
    ///
    /// `std` hosts are searched by the loader's own paths first and only
    /// come here if that failed; a host without `std` (Buitenzorg's clrhost)
    /// maps the name onto its own file system here.
    fn assembly_bytes(&mut self, name: &str) -> Option<Vec<u8>> {
        #[cfg(feature = "std")]
        return std::fs::read(name).ok();
        #[cfg(not(feature = "std"))]
        {
            let _ = name;
            None
        }
    }

    /// The bytes of a TrueType/OpenType font for `family` in the given style,
    /// for `System.Drawing` and SkiaSharp text. Generic names ("sans-serif",
    /// "serif", "monospace", "Microsoft Sans Serif", ...) are the host's to
    /// map. `None` when the host has no such font: the caller then asks for
    /// the regular style, then "sans-serif", and fakes bold/italic.
    ///
    /// `std` hosts search the operating system's font folders.
    fn font_file(&mut self, family: &str, bold: bool, italic: bool) -> Option<Vec<u8>> {
        #[cfg(feature = "std")]
        return system_font(family, bold, italic);
        #[cfg(not(feature = "std"))]
        {
            let _ = (family, bold, italic);
            None
        }
    }

    /// The GPU SkiaSharp surfaces may draw with (`GRContext.CreateGl`), or
    /// `None`: then `CreateGl` returns null, as it does on a computer without
    /// OpenGL, and programs draw on the CPU. Identifiers it gives out are valid
    /// on every thread.
    fn gpu(&mut self) -> Option<&mut dyn crate::gpu::Gpu> {
        None
    }

    /// One `System.Net.Sockets` operation ([`crate::sockets`]). `std` hosts
    /// get real `std::net` sockets; without `std` every operation answers
    /// `OperationNotSupported`, which surfaces as a `SocketException`.
    fn socket(&mut self, op: crate::sockets::SocketOp<'_>) -> crate::sockets::SocketReply {
        #[cfg(feature = "std")]
        return crate::sockets::std_socket(op);
        #[cfg(not(feature = "std"))]
        crate::sockets::unsupported(op)
    }

    /// One question about another program ([`crate::programs`]), for
    /// `System.Diagnostics.Process`. With `std` the default is
    /// [`crate::programs::std_program`], without it "this host starts none".
    fn program(&mut self, op: crate::programs::ProgramOp<'_>) -> i64 {
        #[cfg(feature = "std")]
        return crate::programs::std_program(op);
        #[cfg(not(feature = "std"))]
        {
            let _ = op;
            crate::programs::UNSUPPORTED
        }
    }

    /// How much memory the machine has, for `GC.GetGCMemoryInfo`. `None`,
    /// the answer without `std`, is "not known".
    fn memory(&mut self) -> Option<crate::memory::MachineMemory> {
        #[cfg(feature = "std")]
        return crate::memory::std_memory();
        #[cfg(not(feature = "std"))]
        None
    }

    /// One question for the terminal behind the console
    /// ([`crate::terminal`]): its size, the keys typed, Ctrl+C.
    /// [`crate::terminal::NONE`], the default, is "there is no terminal".
    fn terminal(&mut self, op: crate::terminal::TerminalOp<'_>) -> i64 {
        let _ = op;
        crate::terminal::NONE
    }

    /// Fills `buf` from a cryptographically secure source, for
    /// `RandomNumberGenerator`. Returns false when the host has none (a
    /// board without a generator): the caller then throws rather than hand
    /// out predictable bytes.
    fn random_bytes(&mut self, buf: &mut [u8]) -> bool {
        #[cfg(feature = "std")]
        return crate::sockets::os_random(buf);
        #[cfg(not(feature = "std"))]
        {
            let _ = buf;
            false
        }
    }

    /// Everything written to stdout so far, for hosts that buffer it.
    ///
    /// Streaming hosts return `None`; there is nothing to replay once bytes
    /// have gone to a terminal.
    fn captured_output(&self) -> Option<&str> {
        None
    }

    /// Everything written to stderr so far, for hosts that buffer it.
    fn captured_error(&self) -> Option<&str> {
        None
    }
}

/// Files read and written in parts, kept open between the parts: to open one
/// again for each took milliseconds where a scanner looks at every file that
/// was written. The last few by path; whoever has a file in hand takes it out
/// of the list, so two threads never share a position.
#[cfg(feature = "std")]
mod held {
    use std::fs::{File, OpenOptions};
    use std::string::String;
    use std::sync::Mutex;
    use std::vec::Vec;

    const MOST: usize = 16;
    /// Path, whether it may be written, and the file; the last used is last.
    static HELD: Mutex<Vec<(String, bool, File)>> = Mutex::new(Vec::new());

    pub fn with<T>(path: &str, write: bool, work: impl FnOnce(&mut File) -> std::io::Result<T>) -> Option<T> {
        let mut held = HELD.lock().unwrap_or_else(|e| e.into_inner());
        let known = held.iter().position(|(p, w, _)| p == path && (*w || !write)).map(|n| held.remove(n));
        drop(held);
        let (writes, mut file) = match known {
            Some((_, writes, file)) => (writes, file),
            // For both when it is to be written: what is written gets read.
            None if write => (true, OpenOptions::new().read(true).write(true).open(path).or_else(|_| OpenOptions::new().write(true).open(path)).ok()?),
            None => (false, File::open(path).ok()?),
        };
        let answer = work(&mut file).ok()?;
        let mut held = HELD.lock().unwrap_or_else(|e| e.into_inner());
        held.retain(|(p, w, _)| p != path || (*w && !writes));
        if held.len() >= MOST {
            held.remove(0);
        }
        held.push((path.into(), writes, file));
        Some(answer)
    }

    pub fn forget(path: &str) {
        HELD.lock().unwrap_or_else(|e| e.into_inner()).retain(|(p, ..)| p != path);
    }
}

/// What a path names ([`Host::path_kind`]).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum PathKind {
    Missing,
    File,
    Directory,
}

/// The default host: real stdio and the system clock.
///
/// Absent without `std`, which is the whole reason [`Host`] is a trait: a board
/// supplies its own, writing to a UART and reading a hardware timer. Nothing in
/// the interpreter knows the difference.
#[cfg(feature = "std")]
pub struct SystemHost {
    args: Vec<String>,
    start: std::time::Instant,
    pub exit_code: Option<i32>,
    gpu: crate::gpu::Reference,
}

#[cfg(feature = "std")]
impl SystemHost {
    pub fn new() -> Self {
        Self {
            args: Vec::new(),
            start: std::time::Instant::now(),
            exit_code: None,
            gpu: crate::gpu::Reference,
        }
    }

    pub fn with_args(args: Vec<String>) -> Self {
        Self { args, ..Self::new() }
    }
}

#[cfg(feature = "std")]
impl Default for SystemHost {
    fn default() -> Self {
        Self::new()
    }
}

#[cfg(feature = "std")]
impl Host for SystemHost {
    /// The reference device, when `RUSTCLR_GPU=software` asks for it: what a
    /// program does with a `GRContext` can then be tried without a GPU.
    fn gpu(&mut self) -> Option<&mut dyn crate::gpu::Gpu> {
        crate::gpu::Reference::asked().then_some(&mut self.gpu)
    }

    fn terminal(&mut self, op: crate::terminal::TerminalOp<'_>) -> i64 {
        crate::terminal::std_terminal(op)
    }

    fn write_out(&mut self, text: &str) {
        let mut out = std::io::stdout().lock();
        let _ = out.write_all(text.as_bytes());
        let _ = out.flush();
    }

    fn write_err(&mut self, text: &str) {
        let mut err = std::io::stderr().lock();
        let _ = err.write_all(text.as_bytes());
        let _ = err.flush();
    }

    fn read_line(&mut self) -> Option<String> {
        let mut buf = String::new();
        match std::io::stdin().read_line(&mut buf) {
            Ok(0) => None,
            Ok(_) => Some(buf.trim_end_matches(['\r', '\n']).to_string()),
            Err(_) => None,
        }
    }

    fn monotonic_millis(&mut self) -> u64 {
        self.start.elapsed().as_millis() as u64
    }

    fn monotonic_nanos(&mut self) -> u64 {
        self.start.elapsed().as_nanos() as u64
    }

    fn wall_clock_millis(&mut self) -> i64 {
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map(|d| d.as_millis() as i64)
            .unwrap_or(0)
    }

    fn utc_offset_minutes(&mut self) -> i32 {
        local_offset_minutes()
    }

    fn args(&self) -> &[String] {
        &self.args
    }

    fn exit_process(&mut self, code: i32) {
        let _ = std::io::Write::flush(&mut std::io::stdout());
        std::process::exit(code);
    }

    fn exit(&mut self, code: i32) {
        self.exit_code = Some(code);
    }
}

/// A host that buffers everything, for tests and for the IDE's output pane.
#[derive(Debug, Default)]
pub struct CaptureHost {
    pub out: String,
    pub err: String,
    pub input: VecDeque<String>,
    pub args: Vec<String>,
    pub exit_code: Option<i32>,
    clock: u64,
    /// The date programs are told, in milliseconds since 1970; a day in
    /// November 2023 by default, so that output does not change with the date.
    pub today: Option<i64>,
    /// The GPU programs get, none by default.
    pub gpu: Option<Box<dyn crate::gpu::Gpu + Send>>,
}

impl CaptureHost {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn with_input(lines: impl IntoIterator<Item = String>) -> Self {
        Self {
            input: lines.into_iter().collect(),
            ..Self::default()
        }
    }

    /// Everything written to stdout so far.
    pub fn output(&self) -> &str {
        &self.out
    }

    /// Output split into lines, with the trailing empty line removed.
    pub fn lines(&self) -> Vec<&str> {
        let mut v: Vec<&str> = self.out.split('\n').map(|l| l.trim_end_matches('\r')).collect();
        if v.last().is_some_and(|l| l.is_empty()) {
            v.pop();
        }
        v
    }
}

impl Host for CaptureHost {
    fn gpu(&mut self) -> Option<&mut dyn crate::gpu::Gpu> {
        self.gpu.as_mut().map(|g| &mut **g as &mut dyn crate::gpu::Gpu)
    }

    fn write_out(&mut self, text: &str) {
        self.out.push_str(text);
    }

    fn write_err(&mut self, text: &str) {
        self.err.push_str(text);
    }

    fn read_line(&mut self) -> Option<String> {
        self.input.pop_front()
    }

    fn monotonic_millis(&mut self) -> u64 {
        // Deterministic clock so tests that measure elapsed time are stable.
        self.clock += 1;
        self.clock
    }

    fn wall_clock_millis(&mut self) -> i64 {
        self.today.unwrap_or(1_700_000_000_000)
    }

    fn args(&self) -> &[String] {
        &self.args
    }

    fn exit(&mut self, code: i32) {
        self.exit_code = Some(code);
    }

    fn captured_output(&self) -> Option<&str> {
        Some(&self.out)
    }

    fn captured_error(&self) -> Option<&str> {
        Some(&self.err)
    }
}

/// Finds a font in the operating system's font folders: Windows file names
/// (`arialbd.ttf`), `Family-Bold.ttf` style names, and the usual Linux and
/// macOS families behind the generic names.
#[cfg(feature = "std")]
pub fn system_font(family: &str, bold: bool, italic: bool) -> Option<Vec<u8>> {
    let mut dirs: Vec<std::path::PathBuf> = Vec::new();
    if let Ok(w) = std::env::var("WINDIR") {
        dirs.push(std::path::Path::new(&w).join("Fonts"));
    }
    if let Ok(l) = std::env::var("LOCALAPPDATA") {
        dirs.push(std::path::Path::new(&l).join("Microsoft").join("Windows").join("Fonts"));
    }
    for d in [
        "/usr/share/fonts/truetype/dejavu",
        "/usr/share/fonts/truetype/liberation",
        "/usr/share/fonts/truetype/liberation2",
        "/usr/share/fonts/TTF",
        "/usr/share/fonts/dejavu",
        "/usr/share/fonts/truetype",
        "/System/Library/Fonts/Supplemental",
        "/System/Library/Fonts",
        "/Library/Fonts",
    ] {
        dirs.push(std::path::PathBuf::from(d));
    }
    let lower = family.trim().to_ascii_lowercase();
    // Generic names and common Windows families -> candidate families.
    let families: Vec<&str> = match lower.as_str() {
        "" | "sans-serif" | "sans serif" | "microsoft sans serif" | "segoe ui" | "tahoma" | "verdana" | "helvetica" | "generic sans serif" => {
            vec!["Segoe UI", "Arial", "DejaVuSans", "LiberationSans", "Helvetica"]
        }
        "serif" | "times" | "times new roman" | "generic serif" => vec!["Times New Roman", "DejaVuSerif", "LiberationSerif", "Times"],
        "monospace" | "courier" | "courier new" | "consolas" | "generic monospace" => vec!["Consolas", "Courier New", "DejaVuSansMono", "LiberationMono", "Menlo"],
        _ => vec![family.trim()],
    };
    for fam in families {
        let compact: String = fam.chars().filter(|c| !c.is_whitespace()).collect();
        let lc = compact.to_ascii_lowercase();
        // Windows short names for the families that have them.
        let win: Option<[&str; 4]> = match lc.as_str() {
            "arial" => Some(["arial", "arialbd", "ariali", "arialbi"]),
            "segoeui" => Some(["segoeui", "segoeuib", "segoeuii", "segoeuiz"]),
            "timesnewroman" => Some(["times", "timesbd", "timesi", "timesbi"]),
            "couriernew" => Some(["cour", "courbd", "couri", "courbi"]),
            "consolas" => Some(["consola", "consolab", "consolai", "consolaz"]),
            "verdana" => Some(["verdana", "verdanab", "verdanai", "verdanaz"]),
            "tahoma" => Some(["tahoma", "tahomabd", "tahoma", "tahomabd"]),
            _ => None,
        };
        let idx = (bold as usize) | ((italic as usize) << 1);
        let style = ["Regular", "Bold", "Italic", "BoldItalic"][idx];
        let alt_style = ["", "Bold", "Oblique", "BoldOblique"][idx];
        let mut names: Vec<String> = Vec::new();
        if let Some(w) = win {
            names.push(format!("{}.ttf", w[idx]));
        }
        names.push(format!("{compact}-{style}.ttf"));
        if !alt_style.is_empty() {
            names.push(format!("{compact}-{alt_style}.ttf"));
        }
        if idx == 0 {
            names.push(format!("{compact}.ttf"));
            names.push(format!("{lc}.ttf"));
            names.push(format!("{compact}.ttc"));
        }
        for d in &dirs {
            for n in &names {
                let p = d.join(n);
                if let Ok(bytes) = std::fs::read(&p) {
                    return Some(bytes);
                }
            }
        }
    }
    None
}

/// Minutes the system's time zone is ahead of UTC now.
#[cfg(all(feature = "std", windows))]
fn local_offset_minutes() -> i32 {
    #[repr(C)]
    struct Zone {
        bias: i32,
        standard_name: [u16; 32],
        standard_date: [u16; 8],
        standard_bias: i32,
        daylight_name: [u16; 32],
        daylight_date: [u16; 8],
        daylight_bias: i32,
    }
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetTimeZoneInformation(zone: *mut Zone) -> u32;
    }
    let mut zone = Zone {
        bias: 0,
        standard_name: [0; 32],
        standard_date: [0; 8],
        standard_bias: 0,
        daylight_name: [0; 32],
        daylight_date: [0; 8],
        daylight_bias: 0,
    };
    // SAFETY: the structure is the one it fills.
    let which = unsafe { GetTimeZoneInformation(&mut zone) };
    -(zone.bias
        + match which {
            1 => zone.standard_bias,
            2 => zone.daylight_bias,
            _ => 0,
        })
}

#[cfg(all(feature = "std", unix))]
fn local_offset_minutes() -> i32 {
    /// `struct tm` of glibc, musl and macOS, with room to spare.
    #[repr(C)]
    struct Tm {
        clock: [i32; 9],
        gmtoff: core::ffi::c_long,
        zone: *const core::ffi::c_char,
        spare: [u64; 4],
    }
    unsafe extern "C" {
        fn localtime_r(time: *const i64, tm: *mut Tm) -> *mut Tm;
    }
    let now = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map_or(0, |d| d.as_secs() as i64);
    let mut tm = Tm { clock: [0; 9], gmtoff: 0, zone: core::ptr::null(), spare: [0; 4] };
    // SAFETY: both are of the C library's types, on 64-bit systems.
    if cfg!(target_pointer_width = "64") && !unsafe { localtime_r(&now, &mut tm) }.is_null() {
        return (tm.gmtoff / 60) as i32;
    }
    0
}

#[cfg(all(feature = "std", not(any(windows, unix))))]
fn local_offset_minutes() -> i32 {
    0
}

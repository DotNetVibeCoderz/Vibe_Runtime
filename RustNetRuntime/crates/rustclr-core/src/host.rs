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

    /// Deletes a file or an empty directory. Returns whether it worked.
    fn path_delete(&mut self, path: &str) -> bool {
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

    /// One `System.Net.Sockets` operation ([`crate::sockets`]). `std` hosts
    /// get real `std::net` sockets; without `std` every operation answers
    /// `OperationNotSupported`, which surfaces as a `SocketException`.
    fn socket(&mut self, op: crate::sockets::SocketOp<'_>) -> crate::sockets::SocketReply {
        #[cfg(feature = "std")]
        return crate::sockets::std_socket(op);
        #[cfg(not(feature = "std"))]
        crate::sockets::unsupported(op)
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
}

#[cfg(feature = "std")]
impl SystemHost {
    pub fn new() -> Self {
        Self {
            args: Vec::new(),
            start: std::time::Instant::now(),
            exit_code: None,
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

    fn args(&self) -> &[String] {
        &self.args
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
        1_700_000_000_000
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

//! The terminal behind `System.Console`: its size, the keys typed on it, and
//! the signals it sends.
//!
//! Text goes both ways as a terminal's own language: what a program writes
//! may hold escape sequences, and an arrow key arrives as `ESC [ A`. The C#
//! half (`RustBCL.Members`, `Console.cs`) makes `ConsoleKeyInfo`s of that, so
//! a host answers eight questions and knows nothing of .NET.
//!
//! A host without a terminal -- one that captures the output, a board --
//! answers [`NONE`] to everything, which .NET calls redirected.

#[allow(unused_imports)]
use crate::prelude::*;

/// There is no terminal, or it cannot say.
pub const NONE: i64 = -1;
/// No timeout.
pub const FOREVER: u32 = u32::MAX;

/// [`TerminalOp::Streams`] bits: which of the standard streams are a terminal.
pub const STDIN: i64 = 1;
pub const STDOUT: i64 = 2;
pub const STDERR: i64 = 4;

/// What [`TerminalOp::Signal`] answers.
pub const NO_SIGNAL: i64 = 0;
/// Ctrl+C.
pub const INTERRUPT: i64 = 1;
/// Ctrl+Break, or Ctrl+\ where there is no such key.
pub const QUIT: i64 = 2;
/// The program is asked to end.
pub const TERMINATE: i64 = 3;
/// The terminal has another size.
pub const RESIZED: i64 = 4;

/// How keys arrive.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Input {
    /// A line at a time, edited and echoed by the terminal.
    Lines,
    /// Each key as it is typed, unseen. Ctrl+C still interrupts.
    Keys,
    /// Ctrl+C is a key as well.
    AllKeys,
}

/// One question for the terminal.
#[derive(Debug)]
pub enum TerminalOp<'a> {
    /// Which standard streams are a terminal: [`STDIN`] | [`STDOUT`] | [`STDERR`].
    Streams,
    /// `columns | rows << 16`.
    Size,
    /// Where the cursor is, `column | row << 16` from 0. A host that answers
    /// [`NONE`] is asked with `ESC [ 6 n`.
    Cursor,
    /// Changes how keys arrive.
    Input(Input),
    /// What was typed, as UTF-8: the number of bytes, 0 when nothing came in
    /// time, [`NONE`] at the end of the input.
    Read { into: &'a mut [u8], timeout_ms: u32 },
    /// Whether the program looks after signals itself. 1 when it can.
    CatchSignals(bool),
    /// Waits for a signal.
    Signal { timeout_ms: u32 },
}

/// The process's own terminal.
#[cfg(feature = "std")]
pub fn std_terminal(op: TerminalOp<'_>) -> i64 {
    match op {
        TerminalOp::Streams => {
            use std::io::IsTerminal;
            system::terminal(TerminalOp::Streams);
            (std::io::stdin().is_terminal() as i64) * STDIN
                | (std::io::stdout().is_terminal() as i64) * STDOUT
                | (std::io::stderr().is_terminal() as i64) * STDERR
        }
        op => system::terminal(op),
    }
}

/// Signals that came and nobody has asked for yet, a bit for each.
#[cfg(feature = "std")]
mod pending {
    use super::NO_SIGNAL;
    use std::sync::atomic::{AtomicU32, Ordering};
    use std::time::{Duration, Instant};

    static CAME: AtomicU32 = AtomicU32::new(0);

    /// Called from a signal handler: an atomic is all it may touch.
    pub fn came(signal: i64) {
        CAME.fetch_or(1 << signal, Ordering::SeqCst);
    }

    fn take() -> i64 {
        let all = CAME.load(Ordering::SeqCst);
        if all == 0 {
            return NO_SIGNAL;
        }
        let first = all.trailing_zeros();
        CAME.fetch_and(!(1 << first), Ordering::SeqCst);
        first as i64
    }

    /// Looks every 20 ms: a handler cannot wake a waiting thread safely.
    /// `also` is asked in between (a size that changed without a signal).
    pub fn wait(timeout_ms: u32, mut also: impl FnMut() -> i64) -> i64 {
        let start = Instant::now();
        loop {
            let signal = match take() {
                NO_SIGNAL => also(),
                signal => signal,
            };
            if signal != NO_SIGNAL {
                return signal;
            }
            if timeout_ms != super::FOREVER && start.elapsed() >= Duration::from_millis(timeout_ms as u64) {
                return NO_SIGNAL;
            }
            std::thread::sleep(Duration::from_millis(20));
        }
    }
}

#[cfg(all(feature = "std", windows))]
mod system {
    use super::*;
    use std::sync::Mutex;
    use std::vec::Vec;

    type Handle = *mut core::ffi::c_void;

    #[repr(C)]
    #[derive(Clone, Copy, Default)]
    struct Info {
        size: [i16; 2],
        cursor: [i16; 2],
        attributes: u16,
        /// Left, top, right, bottom.
        window: [i16; 4],
        most: [i16; 2],
    }

    /// INPUT_RECORD with its KEY_EVENT_RECORD.
    #[repr(C)]
    #[derive(Clone, Copy, Default)]
    struct Event {
        kind: u16,
        _pad: u16,
        down: i32,
        repeat: u16,
        key: u16,
        scan: u16,
        unit: u16,
        state: u32,
    }

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetStdHandle(which: u32) -> Handle;
        fn GetConsoleMode(handle: Handle, mode: *mut u32) -> i32;
        fn SetConsoleMode(handle: Handle, mode: u32) -> i32;
        fn GetConsoleScreenBufferInfo(handle: Handle, info: *mut Info) -> i32;
        fn ReadConsoleInputW(handle: Handle, events: *mut Event, room: u32, read: *mut u32) -> i32;
        fn WaitForSingleObject(handle: Handle, millis: u32) -> u32;
        fn SetConsoleCtrlHandler(handler: Option<unsafe extern "system" fn(u32) -> i32>, add: i32) -> i32;
    }

    const IN: u32 = -10i32 as u32;
    const OUT: u32 = -11i32 as u32;
    const KEY_EVENT: u16 = 1;
    const PROCESSED_INPUT: u32 = 0x1;
    const LINE_INPUT: u32 = 0x2;
    const ECHO_INPUT: u32 = 0x4;
    const VIRTUAL_TERMINAL_INPUT: u32 = 0x200;
    const VIRTUAL_TERMINAL_OUTPUT: u32 = 0x4;

    struct State {
        /// The input's mode when the program began.
        first: Option<u32>,
        /// UTF-8 of a key whose bytes did not all fit.
        left: Vec<u8>,
        /// The first half of a character outside the basic plane.
        high: Option<u16>,
    }
    static STATE: Mutex<State> = Mutex::new(State { first: None, left: Vec::new(), high: None });

    fn info() -> Option<Info> {
        let mut info = Info::default();
        // SAFETY: a valid handle or an error, and room for the answer.
        (unsafe { GetConsoleScreenBufferInfo(GetStdHandle(OUT), &mut info) } != 0).then_some(info)
    }

    /// Escape sequences are what the program will write.
    fn virtual_output() {
        let mut mode = 0;
        // SAFETY: as above.
        unsafe {
            let out = GetStdHandle(OUT);
            if GetConsoleMode(out, &mut mode) != 0 && mode & VIRTUAL_TERMINAL_OUTPUT == 0 {
                SetConsoleMode(out, mode | VIRTUAL_TERMINAL_OUTPUT);
            }
        }
    }

    fn size() -> i64 {
        info().map_or(NONE, |i| (i.window[2] - i.window[0] + 1) as i64 | ((i.window[3] - i.window[1] + 1) as i64) << 16)
    }

    unsafe extern "system" fn control(which: u32) -> i32 {
        pending::came(match which {
            0 => INTERRUPT,
            1 => QUIT,
            _ => TERMINATE,
        });
        1
    }

    fn set_input(input: Input) -> i64 {
        // SAFETY: as above.
        unsafe {
            let handle = GetStdHandle(IN);
            let mut now = 0;
            if GetConsoleMode(handle, &mut now) == 0 {
                return NONE;
            }
            let mut state = STATE.lock().unwrap_or_else(|e| e.into_inner());
            let first = *state.first.get_or_insert(now);
            let mode = match input {
                Input::Lines => first,
                Input::Keys => first & !(LINE_INPUT | ECHO_INPUT) | PROCESSED_INPUT | VIRTUAL_TERMINAL_INPUT,
                Input::AllKeys => first & !(LINE_INPUT | ECHO_INPUT | PROCESSED_INPUT) | VIRTUAL_TERMINAL_INPUT,
            };
            if mode == now || SetConsoleMode(handle, mode) != 0 { 1 } else { NONE }
        }
    }

    fn read(into: &mut [u8], timeout_ms: u32) -> i64 {
        let start = std::time::Instant::now();
        loop {
            {
                let mut state = STATE.lock().unwrap_or_else(|e| e.into_inner());
                if !state.left.is_empty() {
                    let n = state.left.len().min(into.len());
                    into[..n].copy_from_slice(&state.left[..n]);
                    state.left.drain(..n);
                    return n as i64;
                }
            }
            let wait = match timeout_ms {
                FOREVER => FOREVER,
                ms => ms.saturating_sub(start.elapsed().as_millis().min(u32::MAX as u128) as u32),
            };
            // SAFETY: as above.
            unsafe {
                let handle = GetStdHandle(IN);
                match WaitForSingleObject(handle, wait) {
                    0 => {}
                    // WAIT_TIMEOUT
                    0x102 => return 0,
                    _ => return NONE,
                }
                let (mut events, mut count) = ([Event::default(); 32], 0u32);
                if ReadConsoleInputW(handle, events.as_mut_ptr(), 32, &mut count) == 0 {
                    return NONE;
                }
                let mut state = STATE.lock().unwrap_or_else(|e| e.into_inner());
                for event in &events[..count as usize] {
                    if event.kind != KEY_EVENT || event.down == 0 || event.unit == 0 {
                        continue;
                    }
                    let units = match (state.high.take(), event.unit) {
                        (None, high @ 0xD800..=0xDBFF) => {
                            state.high = Some(high);
                            continue;
                        }
                        (Some(high), low) => [high, low],
                        (None, unit) => [unit, 0],
                    };
                    let units = if units[1] == 0 { &units[..1] } else { &units[..] };
                    for c in char::decode_utf16(units.iter().copied()).flatten() {
                        for _ in 0..event.repeat.max(1) {
                            state.left.extend_from_slice(c.encode_utf8(&mut [0; 4]).as_bytes());
                        }
                    }
                }
            }
        }
    }

    pub fn terminal(op: TerminalOp<'_>) -> i64 {
        match op {
            TerminalOp::Streams => {
                virtual_output();
                NONE
            }
            TerminalOp::Size => size(),
            TerminalOp::Cursor => info().map_or(NONE, |i| (i.cursor[0] - i.window[0]) as i64 | ((i.cursor[1] - i.window[1]).max(0) as i64) << 16),
            TerminalOp::Input(input) => set_input(input),
            TerminalOp::Read { into, timeout_ms } => read(into, timeout_ms),
            // SAFETY: the handler lives as long as the program.
            TerminalOp::CatchSignals(on) => (unsafe { SetConsoleCtrlHandler(Some(control), on as i32) } != 0) as i64,
            TerminalOp::Signal { timeout_ms } => {
                let was = size();
                pending::wait(timeout_ms, || if size() != was && was != NONE { RESIZED } else { NO_SIGNAL })
            }
        }
    }
}

#[cfg(all(feature = "std", unix))]
mod system {
    use super::*;
    use core::ffi::{c_int, c_ulong, c_void};
    use std::sync::Mutex;

    unsafe extern "C" {
        fn ioctl(fd: c_int, request: c_ulong, ...) -> c_int;
        fn tcgetattr(fd: c_int, termios: *mut c_void) -> c_int;
        fn tcsetattr(fd: c_int, when: c_int, termios: *const c_void) -> c_int;
        fn cfmakeraw(termios: *mut c_void);
        fn poll(fds: *mut PollFd, count: c_ulong, millis: c_int) -> c_int;
        fn read(fd: c_int, into: *mut c_void, room: usize) -> isize;
        fn signal(number: c_int, handler: usize) -> usize;
    }

    #[repr(C)]
    struct PollFd {
        fd: c_int,
        events: i16,
        revents: i16,
    }

    #[cfg(target_os = "macos")]
    const WINDOW_SIZE: c_ulong = 0x4008_7468;
    #[cfg(not(target_os = "macos"))]
    const WINDOW_SIZE: c_ulong = 0x5413;
    const SIGNALS: [(c_int, i64); 4] = [(2, INTERRUPT), (3, QUIT), (15, TERMINATE), (28, RESIZED)];

    /// `struct termios`, of which only two flags are ours: it is bigger here
    /// than on any system, and the C library does the rest.
    #[repr(C, align(8))]
    #[derive(Clone, Copy)]
    struct Termios([u8; 128]);

    static FIRST: Mutex<Option<Termios>> = Mutex::new(None);

    fn size() -> i64 {
        let mut size = [0u16; 4];
        // SAFETY: TIOCGWINSZ fills four shorts.
        if unsafe { ioctl(1, WINDOW_SIZE, size.as_mut_ptr()) } != 0 || size[0] == 0 || size[1] == 0 {
            return NONE;
        }
        size[1] as i64 | (size[0] as i64) << 16
    }

    fn set_input(input: Input) -> i64 {
        let mut now = Termios([0; 128]);
        // SAFETY: room for the structure on every system.
        unsafe {
            if tcgetattr(0, now.0.as_mut_ptr().cast()) != 0 {
                return NONE;
            }
            let mut first = FIRST.lock().unwrap_or_else(|e| e.into_inner());
            let mut mode = *first.get_or_insert(now);
            if input != Input::Lines {
                cfmakeraw(mode.0.as_mut_ptr().cast());
                // A line feed still goes to the start of the line, and
                // Ctrl+C still interrupts.
                #[cfg(target_os = "macos")]
                let (output, local, signals) = (8, 24, 0x80);
                #[cfg(not(target_os = "macos"))]
                let (output, local, signals) = (4, 12, 0x01);
                mode.0[output] |= 1;
                if input == Input::Keys {
                    mode.0[local] |= signals;
                }
            }
            if tcsetattr(0, 0, mode.0.as_ptr().cast()) == 0 { 1 } else { NONE }
        }
    }

    fn read_some(into: &mut [u8], timeout_ms: u32) -> i64 {
        let start = std::time::Instant::now();
        loop {
            let millis = match timeout_ms {
                FOREVER => -1,
                ms => ms.saturating_sub(start.elapsed().as_millis().min(u32::MAX as u128) as u32).min(i32::MAX as u32) as c_int,
            };
            let mut fd = PollFd { fd: 0, events: 1, revents: 0 };
            // SAFETY: one descriptor, and the room `into` has.
            unsafe {
                match poll(&mut fd, 1, millis) {
                    0 => return 0,
                    // A signal came: go on waiting.
                    n if n < 0 => continue,
                    _ => {}
                }
                return match read(0, into.as_mut_ptr().cast(), into.len()) {
                    n if n > 0 => n as i64,
                    _ => NONE,
                };
            }
        }
    }

    extern "C" fn arrived(number: c_int) {
        if let Some((_, signal)) = SIGNALS.iter().find(|(n, _)| *n == number) {
            pending::came(*signal);
        }
    }

    pub fn terminal(op: TerminalOp<'_>) -> i64 {
        match op {
            TerminalOp::Streams | TerminalOp::Cursor => NONE,
            TerminalOp::Size => size(),
            TerminalOp::Input(input) => set_input(input),
            TerminalOp::Read { into, timeout_ms } => read_some(into, timeout_ms),
            TerminalOp::CatchSignals(on) => {
                for (number, _) in SIGNALS {
                    // SAFETY: the handler touches an atomic; 0 is SIG_DFL.
                    unsafe { signal(number, if on { arrived as *const () as usize } else { 0 }) };
                }
                1
            }
            TerminalOp::Signal { timeout_ms } => pending::wait(timeout_ms, || NO_SIGNAL),
        }
    }
}

#[cfg(all(feature = "std", not(any(windows, unix))))]
mod system {
    pub fn terminal(_op: super::TerminalOp<'_>) -> i64 {
        super::NONE
    }
}

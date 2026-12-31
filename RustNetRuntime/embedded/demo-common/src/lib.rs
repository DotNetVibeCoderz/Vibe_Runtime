//! The on-chip demonstration, shared by every board.
//!
//! Four firmwares now run this — Xtensa, RISC-V 32, Arm Cortex-M7 and
//! Cortex-M0+ — and the whole point is that they print the *same* report. That
//! only stays true if there is one copy of it, so this crate holds the report
//! and each board supplies a `core::fmt::Write` to receive it.
//!
//! It does three things on the chip:
//!
//! 1. **Parses a real assembly.** A Roslyn-built `HelloWorld.dll`, supplied by
//!    the caller from flash, read by `rustclr-metadata` — PE header, CLI
//!    header, metadata tables, string heap. The same reader the desktop
//!    runtime uses, unchanged.
//!
//! 2. **Executes it.** `rustclr-core` loads the assembly into a type registry,
//!    `rustclr-bcl` supplies `System.Console` and the rest, and the interpreter
//!    runs the entry point. The C# prints from the chip. This is the whole
//!    project's claim in miniature: the same IL, the same runtime source, a
//!    different processor and no operating system underneath.
//!
//! 3. **Runs the collector.** `rustclr-gc` allocates into a heap with a hard
//!    slot ceiling, builds a reference cycle, drops the root, and collects.

#![no_std]

extern crate alloc;

use alloc::boxed::Box;
use alloc::vec::Vec;
use core::any::Any;
use core::fmt::Write;

use rustclr_hal::{Board, HalError};

/// The trait a firmware implements to give the program a console.
pub use rustclr_core::host::Host;
use rustclr_core::{CaptureHost, Interpreter};
use rustclr_gc::{GcObject, Handle, Heap, RootSet, Tracer};
use rustclr_metadata::{Image, TableId};

/// Peak allocation needed to run a program with the whole of RustBCL.
///
/// Measured, not estimated — a counting allocator around
/// `Interpreter::with_host` → `rustclr_bcl::install` → `load_image` →
/// `run_entry_point`, with [`EXEC_SLOTS`] slots:
///
/// Measured by `cargo test -p rustclr-bcl --test footprint`, which counts
/// through a wrapping `GlobalAlloc` and **fails if this constant drifts below
/// what the bindings actually cost**. That test exists because this number did
/// drift: an M5Stack Core2 with 278,528 bytes read `260702 bytes needed`,
/// picked the full tier, and panicked part-way through registration on a
/// 46-byte request. A stale threshold is worse than none — it is a board that
/// says it will fit and then dies where nobody can attach a debugger.
///
/// The figure is measured with `std`, where the prelude is `HashMap`; a board
/// builds without it and gets `BTreeMap`, which costs less per entry. So this
/// is an **upper bound** on what a chip pays, which is the safe direction for
/// a threshold to be wrong in.
/// Raised from 385,070 (measured 512,221, rounded up) when the business-application bindings landed
/// (formatting, dates, enums by name, events, the collection and LINQ gaps):
/// about 300 bindings and 17 types, which only the full tier installs.
/// Raised again to 640,000 (measured 636,625) for `System.Text.RegularExpressions`
/// and `DateTimeOffset`: the regex bindings tip the host's binding `HashMap`
/// over a capacity step, and the peak counts the old and new tables together.
/// A chip's `BTreeMap` has no such step, so it pays less than this.
/// Raised to 690,000 (measured 686,193) for Milestone 8.6's bindings — the
/// argument-exception constructors, `KeyValuePair.Create`, `Comparer<T>.Create`
/// and the cached `StringComparer`s — and the native types and static slots
/// behind them. No firmware's heap lies between the old figure and the new,
/// so no board changed tier.
/// Raised to 690,700 (measured 690,461) for System.IO.File / Directory,
/// Path.GetTempPath / separators, AppContext.BaseDirectory and
/// Environment.ProcessId; no firmware's heap lies in between.
/// Raised to 720,000 (measured 700,847) for `Uri`, host timers, the member
/// descriptions of reflection, the keyed LINQ operators with a comparer and
/// `DateTime.Kind`, with room for the next few; still no firmware in between.
/// Raised to 820,000 (measured 812,148 on a host build) for the sockets,
/// cryptography and drawing natives; a board build has no `drawing` feature,
/// so its real cost stays below this and the choice only gets more cautious.
/// Raised to 880,000 (measured 855,338 on a host build) for the BCL gaps an
/// unmodified Avalonia needs (HashCode, delegates, spans, Marshal.Copy,
/// IConvertible, thread data slots, ...); no firmware's heap lies in between.
/// Raised to 900,000 (measured 886,238) for the SkiaSharp natives (path ops,
/// path effects, noise, SkSL, LockBits); still nothing between 376 KiB and 3 MiB.
/// Raised to 920,000 (measured 902,211) for Reflection.Emit's metadata writer
/// (image + bind natives).
/// Raised to 1,060,000 for everything unmodified NuGet packages and the C#
/// compiler ask for (expression trees, `dynamic`, reflection over interfaces,
/// the coders, sorted collections, ...). Still nothing between 376 KiB and 3 MiB.
/// Raised to 1,300,000 (measured 1,268,986) for `dynamic`, lazy LINQ and the
/// types and members .NET's own XML, JSON and data libraries lean on. Still
/// nothing in between.
/// Raised to 1,350,000 (measured 1,305,038) for the file, span and text natives
/// databases and native packages ask for. Still nothing in between.
/// Raised to 1,375,000 (measured 1,358,052) for other programs, WebSocket
/// compression and `Vector<T>`. Still nothing in between.
pub const FULL_BCL_BYTES: usize = 1_375_000;

/// Peak allocation with only the bindings a console program needs.
///
/// `System.Object`, `Console`, `String`, `Math`, interpolated strings and the
/// HAL — no LINQ, no collections, no reflection, no tasks. That is 133 KB less
/// than the full set, which is the difference between running and not running
/// on a board with 278 KB of usable RAM.
///
/// Measured the same way and guarded by the same test. Raised from 253,700
/// (measured 253,915) when `Random` became .NET's seeded generator with
/// `NextInt64`, `NextSingle`, `NextBytes` and `Random.Shared`. Raised to
/// 254,400 (measured 254,128) when `OperationCanceledException`,
/// `CancellationTokenRegistration` and the source's two slots joined the
/// types every tier registers. Raised to 288,500 (measured 288,082) when
/// `MathF` and the `float` overloads of `Math` joined the numerics every tier
/// has: the extra bindings tip the host's binding `HashMap` over a capacity
/// step (as the regex bindings did for the full tier); a chip's `BTreeMap`
/// pays only for the entries. Raised to 289,100 (measured 289,073) when
/// `KeyNotFoundException`, `TimeoutException` and `ObjectDisposedException`
/// became types every tier registers, so they can be caught, and the loader
/// gained the log that keeps per-thread copies identical. Their constructors'
/// bindings live in the full tier, which is the one that throws them; they
/// had cost the console subset another 790 bytes. Raised to 289,400 (measured
/// 289,354) when `Stopwatch` gained `Elapsed`, `ElapsedTicks`, `GetTimestamp`
/// and `GetElapsedTime`, which every tier registers with the rest of it.
/// Raised to 289,700 (measured 289,643) when the interpreter gained its
/// intrinsic table and field-slot cache: empty, they allocate nothing, but
/// the interpreter itself is larger by their headers. The host heap's shards
/// are not in that figure: a board has no threads, and the test measures with
/// the one-shard heap a board has.
/// Raised to 290,900 (measured 290,680) when the type registry started
/// reserving room for its 257 native types (three file exceptions had pushed
/// the type `Vec` past 256 entries, doubling it: +73 KB of peak) and the
/// interpreter gained its zero-value and accessor caches. The 288 KiB boards
/// (ESP32, Meadow F7) stay on this tier.
/// Raised to 292,000 (measured 291,311): `Dictionary` and `HashSet` keep their
/// comparer. The 288 KiB boards (294,912 bytes) stay on this tier.
/// Raised to 292,400 (measured 292,016): the interpreter gained the byte
/// layouts of structs and the library offers, empty here but for their headers.
/// Measured 283,027 since the names of the bindings are kept without the room a
/// `format!` leaves: 12 KB less, and 12 KB below what the 288 KiB boards have.
pub const MINIMAL_BCL_BYTES: usize = 292_400;

/// What a board's memory budget allows.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Tier {
    /// Every native binding RustBCL has.
    Full,
    /// Console, strings and maths only.
    Minimal,
    /// Not enough RAM to load the runtime at all.
    None,
}

impl Tier {
    /// The tier a heap of `heap_bytes` can support.
    ///
    /// A plain comparison against measured figures. It errs by refusing rather
    /// than by trying and panicking: an allocation failure on a chip is a hard
    /// fault with a backtrace, which tells the user far less than a line of
    /// text saying how much memory the runtime wanted.
    pub const fn for_budget(heap_bytes: usize) -> Self {
        if heap_bytes >= FULL_BCL_BYTES {
            Tier::Full
        } else if heap_bytes >= MINIMAL_BCL_BYTES {
            Tier::Minimal
        } else {
            Tier::None
        }
    }
}

/// Slots the *interpreter's* managed heap may use.
///
/// Larger than [`MANAGED_SLOTS`], and for a different job: that one demonstrates
/// a ceiling being hit, this one has to be big enough to actually run a program.
/// Still a hard limit — a runaway program on a chip must fail an allocation, not
/// exhaust the RAM the HAL is using.
///
/// **The ceiling is paid for up front.** `Heap::embedded` reserves the whole
/// slot table on construction, deliberately: a bounded heap that grows into
/// fragmented memory is not bounded. At 24 bytes a slot, 4,096 slots is a
/// single 96 KB allocation, which is what a first attempt at this asked the
/// ESP32-C3 for — and did not get.
///
/// Measured rather than guessed: a slot costs 41 bytes, so 512 slots is 21 KB.
/// The rest of the budget is the runtime itself — 127 KB for the loader's 202
/// pre-registered framework types, and 106 KB for RustBCL's 826 native
/// bindings. `HelloWorld` uses exactly one slot; the other 511 are headroom.
pub mod appserver;
pub mod install;
pub mod rndp;

pub const EXEC_SLOTS: usize = 512;

/// Slots the managed heap may use. A *ceiling*, not a hint: allocation past it
/// fails rather than growing into memory budgeted for something else.
pub const MANAGED_SLOTS: usize = 128;

/// A node in the demonstration object graph.
struct Node {
    /// Kept so the graph is more than pointers.
    #[allow(dead_code)]
    id: u32,
    next: Handle,
}

impl GcObject for Node {
    fn trace(&self, tracer: &mut Tracer) {
        tracer.edge(self.next);
    }
    fn size_hint(&self) -> usize {
        core::mem::size_of::<Node>()
    }
    fn type_name(&self) -> &str {
        "Node"
    }
    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

/// A root set backed by a fixed list of handles.
struct Roots(Vec<Handle>);

impl RootSet for Roots {
    fn collect_roots(&self, out: &mut Vec<Handle>) {
        out.extend_from_slice(&self.0);
    }
}

/// The banner, the metadata report, the program, and the collector report.
///
/// `board` names the hardware; `detail` is anything the board wants to record
/// about how it got there — a clock source, a console — or empty. `heap_bytes`
/// is the size of the board's allocator arena, which decides how much of the
/// runtime will fit: see [`Tier::for_budget`].
pub fn run<W: Write>(
    out: &mut W,
    board_name: &str,
    detail: &str,
    assembly: &[u8],
    heap_bytes: usize,
    board: Option<Box<dyn Board>>,
    // `console`: where the *program's* own output goes. The firmware supplies
    // it because only the firmware knows what its console is. `None` buffers
    // into a `CaptureHost` and prints at the end, which is right for a program
    // that returns and useless for one that loops forever — which is most
    // device programs.
    console: Option<Box<dyn rustclr_core::host::Host>>,
    // `libraries`: assemblies the program references, in dependency order. A
    // board has no filesystem to resolve an `AssemblyRef` against, so the
    // firmware carries what the program needs. They are loaded first, because
    // a `TypeRef` binds only to a type the registry already has.
    libraries: &[&[u8]],
) {
    let _ = writeln!(out);
    let _ = writeln!(out, "========================================");
    let _ = writeln!(out, " RustCLR on {board_name}");
    let _ = writeln!(out, " Built by Gravicode Studios, led by Kang Fadhil");
    let _ = writeln!(out, "========================================");
    let _ = writeln!(out);
    if !detail.is_empty() {
        let _ = writeln!(out, "{detail}");
        let _ = writeln!(out);
    }

    let mut board = board;
    if let Some(board) = board.as_mut() {
        exercise_board(out, board.as_mut());
        let _ = writeln!(out);
    }

    read_assembly(out, assembly);
    let _ = writeln!(out);
    execute_assembly(out, assembly, heap_bytes, libraries, board, console);
    let _ = writeln!(out);
    exercise_collector(out);

    let _ = writeln!(out);
    let _ = writeln!(out, "done.");
}

/// Reads an assembly with the same metadata reader the desktop runtime uses.
fn read_assembly<W: Write>(out: &mut W, assembly: &[u8]) {
    let _ = writeln!(out, "-- metadata reader --");
    let _ = writeln!(out, "image bytes      {}", assembly.len());

    let image = match Image::from_bytes(assembly.to_vec()) {
        Ok(image) => image,
        Err(e) => {
            let _ = writeln!(out, "FAILED to parse: {e}");
            return;
        }
    };

    let pe = image.pe();
    let _ = writeln!(out, "machine          {}", pe.machine.name());
    let _ = writeln!(out, "PE32+            {}", pe.is_pe32_plus);
    let _ = writeln!(out, "IL only          {}", pe.is_il_only());
    let _ = writeln!(out, "assembly         {}", image.assembly_name());

    let md = image.metadata();
    let _ = writeln!(out, "metadata version {}", md.version);
    let _ = writeln!(out, "types            {}", md.row_count(TableId::TypeDef));
    let _ = writeln!(out, "methods          {}", md.row_count(TableId::MethodDef));
    let _ = writeln!(out, "member refs      {}", md.row_count(TableId::MemberRef));
    let _ = writeln!(out, "assembly refs    {}", md.row_count(TableId::AssemblyRef));

    match image.entry_point() {
        Some(token) => match md.method_def(token.row()) {
            Ok(method) => {
                let _ = writeln!(out, "entry point      {}", method.name);
            }
            Err(e) => {
                let _ = writeln!(out, "entry point      <unreadable: {e}>");
            }
        },
        None => {
            let _ = writeln!(out, "entry point      <none>");
        }
    }

    let _ = writeln!(out, "declared types:");
    for row in 1..=md.row_count(TableId::TypeDef) {
        if let Ok(t) = md.type_def(row) {
            let _ = writeln!(out, "  {}", t.full_name());
        }
    }
}

/// Loads the assembly into the runtime and runs its entry point.
///
/// The program's own output is buffered rather than streamed: [`CaptureHost`]
/// collects it and this replays it afterwards, which avoids handing the
/// interpreter a borrow of the board's console for the length of the run. The
/// bytes are the same either way.
fn execute_assembly<W: Write>(
    out: &mut W,
    assembly: &[u8],
    heap_bytes: usize,
    libraries: &[&[u8]],
    board: Option<Box<dyn Board>>,
    console: Option<Box<dyn rustclr_core::host::Host>>,
) {
    let _ = writeln!(out, "-- il interpreter --");

    let tier = Tier::for_budget(heap_bytes);
    let _ = writeln!(out, "heap budget      {heap_bytes} bytes");
    match tier {
        Tier::Full => {
            let _ = writeln!(out, "bcl tier         full ({FULL_BCL_BYTES} bytes needed)");
        }
        Tier::Minimal => {
            let _ = writeln!(out, "bcl tier         minimal ({MINIMAL_BCL_BYTES} bytes needed)");
            let _ = writeln!(out, "                 console, strings and maths; no LINQ,");
            let _ = writeln!(out, "                 collections, reflection or tasks");
        }
        Tier::None => {
            // Said plainly rather than discovered as an allocator panic. This
            // board can read metadata and collect garbage; it cannot hold the
            // type registry and the binding table at the same time.
            let _ = writeln!(out, "bcl tier         none - SKIPPED");
            let _ = writeln!(out, "                 the runtime needs {MINIMAL_BCL_BYTES} bytes");
            let _ = writeln!(out, "                 to load at all, and this board has");
            let _ = writeln!(out, "                 {heap_bytes}. Metadata and the collector");
            let _ = writeln!(out, "                 still run; IL execution does not.");
            return;
        }
    }

    let image = match Image::from_bytes(assembly.to_vec()) {
        Ok(image) => image,
        Err(e) => {
            let _ = writeln!(out, "FAILED to parse: {e}");
            return;
        }
    };

    let streaming = console.is_some();
    let mut interp = match console {
        Some(host) => Interpreter::with_host(host),
        None => Interpreter::with_host(Box::new(CaptureHost::new())),
    };
    // The program gets the same board the report above described. Without
    // this a `Display.Present` or a `Gpio.Write` is told there is no board on
    // a chip that plainly has one.
    interp.board = board;
    // A hard ceiling here too: the interpreter allocates every string and boxed
    // value the program makes, and it must not be able to take the whole chip.
    interp.heap = Heap::embedded(EXEC_SLOTS).into();
    match tier {
        Tier::Full => rustclr_bcl::install(&mut interp),
        // Pay for what you use. `install_minimal` is the same subset
        // `rustnet run --bcl minimal` installs, so a program can be checked
        // against this board's limits on a desktop before it is flashed.
        Tier::Minimal => rustclr_bcl::install_minimal(&mut interp),
        Tier::None => unreachable!("returned above"),
    }
    let _ = writeln!(out, "native bindings  {}", interp.native_count());

    // Libraries first. Each one's types have to be in the registry before the
    // program's `TypeRef`s are resolved against them, which is the same order
    // `Loader::load_from_file` uses on a desktop — there it walks the
    // directory, here the firmware supplies the list.
    for (index, library) in libraries.iter().enumerate() {
        let image = match Image::from_bytes(library.to_vec()) {
            Ok(image) => image,
            Err(e) => {
                let _ = writeln!(out, "library {index}        FAILED to parse: {e}");
                return;
            }
        };
        // The same two bytes again, now that the image owns its own copy and
        // the BCL has taken its 252 KB. If they differ from the line above,
        // something wrote over the buffer between here and there — which is a
        // memory fault, not a parser one, and the two produce the same error.
        match interp.loader.load_image(image) {
            Ok(id) => {
                let _ = writeln!(
                    out,
                    "library {index}        {}",
                    interp.loader.assembly(id).name
                );
            }
            Err(e) => {
                let _ = writeln!(out, "library {index}        FAILED to load: {e}");
                return;
            }
        }
    }

    let id = match interp.loader.load_image(image) {
        Ok(id) => id,
        Err(e) => {
            let _ = writeln!(out, "FAILED to load: {e}");
            return;
        }
    };
    let _ = writeln!(out, "types registered {}", interp.loader.registry.type_count());
    let _ = writeln!(out, "methods          {}", interp.loader.registry.method_count());

    // Before the first instruction, so the board answers host tools *while*
    // its program runs. A device program loops forever; waiting until it
    // returns would mean waiting for ever.
    install::install(out, &mut interp);

    let outcome = interp.run_entry_point(id);

    let _ = writeln!(out);
    if streaming {
        // Already on the wire, byte by byte, as the program wrote it.
        let _ = writeln!(out, "--- end of program output ---");
    } else {
        let _ = writeln!(out, "--- program output ---");
    }
    if let Some(text) = interp.host.captured_output() {
        for line in text.split('\n') {
            // Trailing CR, because `Console.WriteLine` emits CRLF and the board
            // console adds its own newline.
            let _ = writeln!(out, "{}", line.trim_end_matches('\r'));
        }
    }
    let _ = writeln!(out, "--- end ---");

    match outcome {
        Ok(code) => {
            let _ = writeln!(out, "exit code        {code}");
        }
        Err(e) => {
            let _ = writeln!(out, "FAILED to run: {e}");
        }
    }

    let stats = interp.heap.stats();
    let _ = writeln!(out, "il executed      {}", interp.stats.instructions_executed);
    let _ = writeln!(out, "calls            {}", interp.stats.calls);
    let _ = writeln!(out, "managed allocs   {}", stats.total_allocations);
    let _ = writeln!(out, "peak live bytes  {}", stats.peak_live_bytes);

    // The board stays reachable after the demo, so a host tool can ask it
    // things and give it applications to run. `serve` returns immediately
    // on a board whose HAL cannot answer -- see `rndp::Capability` -- so a
    // firmware that could not do this before behaves exactly as it did.
    appserver::serve(out, &mut interp, libraries);
}

/// Allocates, builds a cycle, drops the root and collects.
fn exercise_collector<W: Write>(out: &mut W) {
    let _ = writeln!(out, "-- garbage collector --");

    let mut heap = Heap::embedded(MANAGED_SLOTS);
    let _ = writeln!(out, "collector        {}", heap.collector_name());
    let _ = writeln!(out, "slot ceiling     {:?}", heap.slot_limit());

    // A three-node ring. Reference counting would never reclaim this; a tracing
    // collector reclaims it the moment nothing outside points in.
    let a = heap.alloc(Node { id: 1, next: Handle::NULL });
    let b = heap.alloc(Node { id: 2, next: a });
    let c = heap.alloc(Node { id: 3, next: b });
    if let Some(node) = heap.get_as_mut::<Node>(a) {
        node.next = c;
    }
    let _ = writeln!(
        out,
        "after 3 allocs   live={} bytes={}",
        heap.live_count(),
        heap.live_bytes()
    );

    let rooted = Roots(alloc::vec![c]);
    heap.collect(&rooted);
    let _ = writeln!(out, "cycle rooted     live={}", heap.live_count());

    let empty = Roots(Vec::new());
    heap.collect(&empty);
    let _ = writeln!(out, "cycle unrooted   live={}", heap.live_count());

    // A stale handle is detected rather than dereferenced — the property that
    // motivated a handle table instead of raw pointers.
    let _ = writeln!(out, "stale handle     valid={}", heap.is_valid(a));

    let mut allocated = 0usize;
    let mut refused = false;
    for id in 0..(MANAGED_SLOTS as u32 + 8) {
        match heap.try_alloc(Node { id, next: Handle::NULL }) {
            Some(_) => allocated += 1,
            None => {
                refused = true;
                break;
            }
        }
    }
    let _ = writeln!(out, "filled to        {allocated} slots");
    let _ = writeln!(out, "refused past it  {refused}");

    let stats = heap.stats();
    let _ = writeln!(out, "collections      {}", stats.collections);
    let _ = writeln!(out, "total allocs     {}", stats.total_allocations);
    let _ = writeln!(out, "objects freed    {}", stats.total_objects_freed);
    let _ = writeln!(out, "peak live bytes  {}", stats.peak_live_bytes);
}

/// Reports what the board underneath actually offers.
///
/// **Nothing here drives an output.** A firmware demo that wrote a pin would
/// be writing an arbitrary pin on hardware it does not know the wiring of —
/// on a real board that is a short across a driver, or a relay clicking in a
/// cabinet nobody is watching. Asking the HAL to *resolve* a peripheral proves
/// the whole path is wired, and it cannot damage anything.
fn exercise_board<W: Write>(out: &mut W, board: &mut dyn Board) {
    let _ = writeln!(out, "-- hardware abstraction layer --");
    let _ = writeln!(out, "board            {}", board.name());

    // Each of these is the same question: does this chip have one, and does
    // the trait object reach it? A `NotSupported` is an answer, not a failure.
    let gpio = match board.gpio(0) {
        Ok(_) => "yes",
        Err(HalError::NotSupported) => "not on this chip",
        Err(_) => "error",
    };
    let _ = writeln!(out, "gpio pin 0       {gpio}");

    let adc = match board.adc(0) {
        Ok(channel) => {
            // Reading an ADC is passive: it samples a voltage that is already
            // there. Safe on any board, and it proves the path end to end.
            let bits = channel.resolution_bits();
            match channel.read_raw() {
                Ok(raw) => {
                    let _ = writeln!(out, "adc channel 0    {raw} raw at {bits} bits");
                    None
                }
                Err(e) => Some(e),
            }
        }
        Err(e) => Some(e),
    };
    if let Some(e) = adc {
        let _ = writeln!(out, "adc channel 0    {e}");
    }

    for (label, present) in [
        ("i2c bus 0", board.i2c(0).is_ok()),
        ("spi bus 0", board.spi(0).is_ok()),
        ("uart port 0", board.uart(0).is_ok()),
        ("pwm channel 0", board.pwm(0).is_ok()),
        ("external memory", board.extmem(0).is_ok()),
    ] {
        let _ = writeln!(out, "{label:<16} {}", if present { "yes" } else { "not on this chip" });
    }

    let watchdog = board.watchdog();
    let _ = writeln!(
        out,
        "watchdog         {}",
        if watchdog.is_running() { "running" } else { "idle" }
    );

    // The monotonic clock the profiler and `Stopwatch` read. Two reads a few
    // microseconds apart must not go backwards; a clock that did would make
    // every duration on this board nonsense.
    let delay = board.delay();
    let first = delay.now_us();
    delay.delay_us(50);
    let second = delay.now_us();
    let _ = writeln!(
        out,
        "monotonic clock  {}",
        if second >= first {
            "moves forward"
        } else {
            "GOES BACKWARDS - durations on this board are wrong"
        }
    );
}

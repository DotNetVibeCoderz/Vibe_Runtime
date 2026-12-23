# RustNetRuntime

**C# on a runtime rebuilt in Rust.**

*[Baca dalam Bahasa Indonesia →](README.id.md)*

RustNetRuntime replaces CoreCLR. C# stays the language you write; underneath it,
the runtime — garbage collector, loader, execution engine, interop — is Rust.
This is not a port of CoreCLR's C++. It is a re-implementation, built to take
the safety and concurrency model Rust offers rather than to reproduce the
original line by line.

Alongside the runtime is **CodeGen**, a desktop IDE whose assistant — *Jack, The
Code Bender* — scaffolds projects, writes code, and runs it on either runtime
without leaving the window.

---

## It runs real assemblies today

This is the check that matters. A C# program compiled by Roslyn — with
inheritance, interfaces, structs, enums, delegates, generics and exception
handling — produces identical output on both runtimes:

```console
$ dotnet Conformance.dll
checks=361 failures=0

$ rustnet run Conformance.dll --stats
checks=361 failures=0

─── execution ──────────────────────────────
  wall clock                1367.141 ms
  IL instructions             844563
  throughput                  617759 instr/s
  managed calls                89024
  native calls                 47506
  compiled calls                 169
  methods compiled                19
  code emitted                  6603 bytes
  peak frame depth                32
─── heap ───────────────────────────────────
  collector               mark-sweep
  allocations                  46942
  bytes allocated            3774119
  collections                      0
  live objects                 46942
  peak live bytes            3774119
```

Read the wall clock with one caveat: most of it is threads *sleeping*. The
concurrency checks rendezvous and wait on real OS threads, so the throughput
line divides all 844,563 instructions by time that was largely spent blocked,
and understates the interpreter considerably. The counters either side of it —
instructions, calls, allocations — are exact.

The 361 checks cover arithmetic and overflow, `long` maths, control flow,
strings, arrays, class inheritance, virtual and interface dispatch, properties,
structs, enums, boxing and casting, `try`/`catch`/`finally`, exception filters,
nested handlers, divide-by-zero, delegates, generics, LINQ, `async`/`await`,
`Span<T>`, raw pointers and `stackalloc`, reflection over real `System.Type`
objects, real threads with `lock`, `Interlocked` and `Monitor.Wait`/`Pulse`, and
allocation under collection pressure. A second suite,
`tests/fixtures/ModernSyntax/`, does the same for 35 modern C# features. Both
are normal C# projects you can read and extend.

`cargo test --workspace` runs 416 tests across the twenty-five crates.

---

## CodeGen

![CodeGen editing a project, with the RustCLR run output and live runtime counters](docs/images/codegen-main.png)

A three-pane workspace: file explorer, editor with syntax highlighting and line
numbers, and the assistant on the right. The status bar carries the thing this
project is actually about — what the runtime did on the last run:
`IL 4,812 · HEAP 3.1 KB · GC 0`.

![Jack changing code in response to a request, showing which tools he used](docs/images/codegen-chat.png)

Jack is not a chat window bolted onto an editor. He has tools: he reads and
writes files in the open project, edits precise blocks rather than rewriting
whole files, builds, runs on either runtime, disassembles IL, searches the web,
and does arithmetic. The line under each reply lists the tools he actually
called.

Four providers, one interface — **OpenAI**, **Claude**, **Gemini** and
**Ollama**. Everything goes through Semantic Kernel, so the assistant's tools
work identically whichever you pick.

![The New Project dialog, showing templates with a live preview of what will be created](docs/images/codegen-new-project.png)

Twenty templates spanning console, web, desktop, mobile, IoT and library
projects, across business, science, education and games. Templates marked *runs
on RustCLR* stay inside the IL subset the runtime executes today, and the eight
IoT ones additionally stay inside the bindings a small board can hold.

That claim is checked rather than asserted. `CodeGen --verify-templates`
scaffolds every template, builds it, runs it on both runtimes and compares the
output byte for byte — running the board-targeted ones against `--bcl minimal`,
the same 314 bindings a 192 KB board carries. It found three templates using a
span-based `string + char` concat that RustCLR does not implement, and two
genuine runtime gaps behind them.

![Devices, showing each board's heap against the two memory thresholds](docs/images/codegen-devices.png)

**Devices** (`Ctrl+D`) finds attached boards, reports what they are, and puts
firmware or your program on one. Each board is drawn against the two numbers
that decide what it can run — 192,045 bytes for console, strings and maths, and
260,702 for every binding — so a board's tier reads as arithmetic rather than as
a label. The Nucleo-F401RE's bar stopping short of the first mark is the whole
explanation for why it cannot run a C# program.

Deploy compiles the open project *into* the firmware image: these boards have no
filesystem to copy an assembly onto, so `RUSTCLR_APP` tells the firmware's build
script which assembly to embed. For a board on the reduced binding set, the
program is run against those limits on the desktop first — a failure there means
it would fail on the board, and nothing is flashed.

![Settings, with every value stored in app.config](docs/images/codegen-settings.png)

Every setting lives in `app.config` and is editable here — model, key, endpoint,
temperature, system prompt, toolchain paths, editor preferences and layout.
There is no second configuration store.

---

## Speed

The same assembly on both runtimes. Best of three runs, wall clock including
process start; .NET built with tiered compilation off so the JIT runs at full
speed.

| Workload | .NET | RustCLR | Ratio |
| --- | ---: | ---: | ---: |
| Recursion (fib 27) — *compiled* | 111 ms | **77 ms** | **0.7x** |
| Field access (3M) — *compiled, scalarised* | 124 ms | **95 ms** | **0.8x** |
| Process start | 84 ms | **73 ms** | **0.9x** |
| Sieve (1M) — *compiled* | 93 ms | **85 ms** | **0.9x** |
| Matrix multiply (120 squared) — *compiled* | 105 ms | **92 ms** | **0.9x** |
| Quicksort (200k) — *compiled, recursive* | 123 ms | **109 ms** | **0.9x** |
| Arithmetic via helpers — *compiled, inlined* | 111 ms | **97 ms** | **0.9x** |
| Virtual calls (2M) — *compiled, devirtualised* | 118 ms | 129 ms | 1.1x |
| Exceptions (50k throws) | 144 ms | 159 ms | 1.1x |
| Integer kernels — *compiled, calling compiled helpers* | 96 ms | 142 ms | 1.5x |
| Allocation (300k objects) — *compiled* | 117 ms | 199 ms | 1.7x |
| Array walk — *compiled* | 135 ms | 244 ms | 1.8x |
| Strings (20k concats) | 102 ms | 203 ms | 2.0x |

Read the top of that table carefully rather than triumphantly. Process start is
**73 ms**, and every row down to quicksort lands within about 35 ms of that
floor — so
much of what they measure is starting the process, not computing. The honest
comparison is against their own history:

| Row | was | now | what changed |
| --- | ---: | ---: | --- |
| Sieve, matrix | ~1,500 ms | 85–92 ms | tiering compiles a method whose body loops |
| Field access | 3,173 ms | 95 ms | non-escaping objects replaced by their fields |
| Virtual calls | 1,923 ms | 129 ms | guarded devirtualisation |
| Allocation | 1,093 ms | 199 ms | safe points, then compiled field access |
| Arithmetic via helpers | 477 ms | 97 ms | the inliner learned to flatten more than one level |
| Integer kernels | 350 ms | 142 ms | one compiled method may call another |

**Every row is now compiled or native**, and none is slower than 2.0×. The last
to move was `kernels`, which factors its work into helpers that *loop* — so they
cannot be spliced at any inlining depth, and the only way to compile the loop
around them was to give compiled code a calling convention of its own.
`sort` came with it, since `Sort` calls `QuickSort`.

**Exceptions and strings stay close** to .NET because that work happens in
native Rust inside RustBCL, never in interpreted IL.

Every row's checksum is compared between the runtimes before it is timed; a
mismatch prints `MISMATCH` instead of a number.

```bash
cd benchmarks && bash run.sh
```

Detail: [docs/benchmarks.md](docs/benchmarks.md).

---

## Install

**Windows:** the installer from the [releases page](https://github.com/DotNetVibeCoderz/Vibe_Runtime/releases)
(`RustNetRuntime-<version>-win-x64-setup.exe`, or arm64) puts `rustnet` on `PATH` and CodeGen in
the Start menu. **Linux, macOS:** the archive for your platform from the same page, then
`./install.sh`. **Anywhere with the .NET SDK:**

```bash
dotnet tool install -g RustNetRuntime    # the rustnet command; not to be confused with the RustNet package
```

Or build a package yourself:

```bash
./packaging/build.sh              # for this machine
./packaging/build.sh linux-arm64  # or a Raspberry Pi, win-x64, osx-arm64
```

Then, from the unpacked package:

```bash
./install.sh          # Linux and macOS, into ~/.local, no root needed
install.ps1           # Windows, into %LOCALAPPDATA%, no elevation needed
```

Both take `--uninstall`. A package carries the toolchain, a self-contained
CodeGen, the docs and the samples: everything except the .NET SDK, which you
still need to *compile* C#.

Full guide: [docs/installation.md](docs/installation.md).

---

## Getting started

**Prerequisites:** Rust 1.85+ and the .NET SDK 10.

```bash
# Build the runtime and toolchain
cargo build --release

# Compile a C# program with the .NET SDK, then run it on RustCLR
cd tests/fixtures/HelloWorld
dotnet build -c Release
../../../target/release/rustnet run bin/Release/net10.0/HelloWorld.dll
```

```bash
# Launch the IDE
dotnet run --project src/CodeGen
```

Add an API key under **Settings → Providers** to wake Jack up. Ollama needs no
key; point it at your local server and pick a model.

Full walkthrough: [docs/getting-started.md](docs/getting-started.md).

---

## What is in the box

| Component | What it is |
| --- | --- |
| **RustCLR** | The runtime: garbage collector, type system, assembly loader, IL execution engine, exception handling |
| **RustBCL** | The base class library, implemented natively in Rust — `Console`, `String`, `Math`, `Convert`, `StringBuilder`, `Array`, `GC`, and more |
| **RustNet Toolchain** | `rustnet` — build, run, inspect, disassemble, verify, **debug** and **profile** assemblies |
| **Interop Bridge** | P/Invoke into native libraries, with marshalling and safe handle wrappers |
| **CodeGen** | The Avalonia IDE and its assistant |

Twenty-five Rust crates:

```
rustclr-metadata   PE/COFF and ECMA-335 reader
rustclr-gc         Managed heap, pluggable collectors
rustclr-core       Type system, loader, IL interpreter
rustclr-bcl        Native base class library
rustclr-sched      Lock-free queue, channels, thread pool
rustclr-interop    P/Invoke and marshalling
rustclr-jit        Compilation interface and IL verifier
rustclr-hal        Board traits — the seam to the hardware
rustclr-hal-host   A simulated board, so device code runs on a desktop
rustclr-hal-k210   Kendryte K210 (RISC-V 64)
rustclr-hal-esp32c3  ESP32-C3 (RISC-V 32)
rustclr-hal-rp2040   RP2040 (Cortex-M0+)
rustclr-hal-stm32    STM32F4 and F7 (Cortex-M4F / M7)
rustclr-flashfs    Log-structured store for raw NOR flash
rustclr-crypto     SHA-256, HMAC, AES-CTR, CRC-32
rustclr-secureboot Signed image containers
rustclr-ota        A/B slots, verified images, automatic rollback
rustclr-gfx        RGB565 framebuffer, primitives, an 8x8 font
rustclr-mqtt       An MQTT 3.1.1 codec, transport-free
rustclr-usb        USB descriptors and device classes
rustclr-db         An embedded record store
rustclr-diag       Structured logging and health counters
rustclr-net        HTTP, Modbus, a small web server (host only)
rustclr-espat      Espressif AT commands, without a UART
rustnet-cli        The toolchain binary
```

Architecture in detail: [docs/architecture.md](docs/architecture.md).

---

## The toolchain

```bash
rustnet run <assembly> [--stats] [--trace]   # execute on RustCLR
rustnet info <assembly> [--verbose]          # metadata summary
rustnet disasm <assembly> [filter]           # disassemble to IL
rustnet verify <assembly>                    # report what will not resolve
rustnet build [project] [--run]              # compile, then run here
rustnet capabilities                         # what this runtime implements
rustnet debug <assembly> --break File.cs:42  # stop at a source line
rustnet debug <assembly> --dap               # speak DAP, so an editor can attach
rustnet profile <assembly> [--top N]         # where the time went, and what allocated
```

`verify` is the one to reach for first when porting: it names every member a
program references that RustCLR cannot yet supply, before you run it.

`profile` samples between IL instructions — no sampling thread, so the same
profiler runs on a microcontroller — and reports self and inclusive time per
method, exact call counts, and allocation by type, with arrays charged to their
element type. It measures wall clock, profiles the thread that runs `Main`, and
interprets by default, because compiled code executes no IL.

`debug` stops before a chosen line or IL offset, steps into, over and out, and
shows every frame's arguments and locals — by name, where the portable PDB the
SDK writes beside the assembly names them. With `--dap` it is a Debug Adapter
Protocol server over stdin and stdout, which is what VSCode and Rider speak.

Reference: [docs/cli.md](docs/cli.md).

---

## What works, and what does not

Being straight about this is more useful than a feature list.

**Works.** Classes, interfaces, inheritance, virtual and interface dispatch,
value types, enums, delegates (unicast and multicast), arrays, strings with
correct UTF-16 semantics, boxing, casting, `try`/`catch`/`finally`, static
constructors, P/Invoke, and a garbage collector that handles cycles.

**Modern C# works too.** String interpolation, tuples and deconstruction, ranges
and indices (`a[^1]`, `a[1..4]`), nullable value types, init-only properties,
records, pattern matching, switch expressions, target-typed `new`, local
functions and `out` variables. `tests/fixtures/ModernSyntax/` exercises 35 of
them and reports `failures=0` on both runtimes.

**Collections and LINQ.** `List<T>`, `Dictionary<K,V>`, `HashSet<T>`,
`Queue<T>` and `Stack<T>` are implemented natively, and so is LINQ — about forty
`Enumerable` operators including `GroupBy` and `OrderBy`/`ThenBy`.

```csharp
var totals = orders
    .Where(o => o.Paid)
    .GroupBy(o => o.Region)
    .OrderBy(g => g.Key)
    .ToDictionary(g => g.Key, g => g.Sum(o => o.Amount));
```

That runs, byte-identically to .NET. So does `foreach` over `IEnumerable<T>`,
over a `yield return` iterator, and over any type implementing the enumerator
pattern.

Two caveats, both stated by `rustnet capabilities`: **LINQ is eager**, not lazy,
so side effects in a predicate happen at the call rather than at consumption;
and ordering compares numbers and strings, refusing any other key type rather
than sorting it arbitrarily.

**async and await.** `Task`, `Task<T>`, `TaskCompletionSource`, `Task.Run`,
`Task.WhenAll` and the awaiter pattern are implemented, so `async` methods run —
including an exception thrown across an `await` and caught by the caller.

```csharp
static async Task<int> Chain(int n)
{
    int a = await Doubled(n);
    int b = await Doubled(a);
    return a + b;
}
```

An `async` method is not special to the runtime: Roslyn lowers it to an ordinary
struct plus calls into a *builder*, and implementing that builder is the whole of
`await`. The caveat is the same one `Thread` carries — **there is no overlap**. A
task runs to completion where it is created, so results and ordering are correct
but nothing runs in parallel.

**Reflection works on real `Type` objects.** `typeof(T)`, `GetType()`, base
types, `IsAssignableFrom`, member enumeration, `MethodInfo.Invoke`, `FieldInfo`
get and set, and `Activator.CreateInstance`. Type objects are interned one per
runtime type, so `typeof(int) == typeof(int)` is reference equality. Custom
attributes are decoded too — constructor arguments, named fields and named
properties. `typeof(T)` on an *erased* generic parameter throws rather than
answering `System.Object`.

**Methods are compiled to machine code, whatever is in them.** `rustclr-jit` is
one code generator for x86-64, AArch64 and RISC-V. Integers, `float` and
`double`, arrays, fields, structs, statics, `ref`s, boxes, casts, calls
(static, instance, virtual, interface) and `try`/`catch`/`finally` become machine
code. An instruction it has no code for -- a string concatenated, a
`List<T>` called, a delegate made -- is run by the interpreter in the middle of
the compiled method, so one such line no longer costs the method its loops. Of
the 34,811 methods in the Conformance fixture, two applications and all of
Avalonia and SkiaSharp, none is declined. Runtime-async methods are: they
suspend their frame, which only the interpreter can.

**A method whose body loops compiles on its first call**, instead of waiting for
a call count that a single long-running call would never reach. Everything else
waits for 32 calls. A method that would mostly ask the interpreter anyway stays
interpreted.

**Types are inferred, never guessed.** IL's `add` is the same opcode for an
`int` and a `double`; a pass follows what reaches each instruction, and declines
the method when it cannot. Compiled code holds heap references only as opaque
handles and reaches the fields of a heap object through a helper: the heap keeps
values in a Rust enum whose layout the language does not promise, and code that
assumed one would fail as a *wrong number*.

**Small callees are inlined through three levels**, objects that never leave
their method are replaced by their fields, and a virtual call with one possible
answer goes straight to it -- an assumption that is withdrawn, also in running
code, when a type loaded later adds another.

**Compiled code can be stopped at every loop back-edge**, for another thread's
collection and for its own allocation pressure, so a loop's memory is flat
rather than proportional to its trip count. A test runs the same loop ten times
longer and fails if the peak heap follows. Compiled calls run on the machine
stack within a budget of bytes; past it they raise `StackOverflowException`.

`rustnet jit <assembly>` says which methods compile and what each asks the
interpreter for. `rustnet run --no-jit` interprets everything and
`rustnet run --no-inline` compiles without splicing; all must print the same
bytes, and there are differential tests that assert it.
[docs/limitations.md](docs/limitations.md#what-the-native-code-generator-takes)
has the whole story.

**Advanced C# features.** 21 of 21 probed features produce identical output on
both runtimes: garbage collection, `IDisposable`/`using`, `async`/`await`,
real threading with `lock` and `Interlocked`, primary
constructors, collection expressions over arrays, extension members, P/Invoke,
pattern matching, records, LINQ, source generators and interceptors.

The remaining gaps are `Span<T>` and struct marshalling, which need generic type
arguments the runtime has erased; TPL and `await using`, which are simply
unimplemented; and unsafe pointers, which structural managed references cannot
express. Union types and closed hierarchies are not in .NET 10 at all — the
compiler parses them but the BCL types they need do not exist yet.

The full matrix, with why each row lands where it does:
[docs/advanced-features.md](docs/advanced-features.md).


**Does not work yet.** Framework generics stay erased by choice: `List<int>`
and `List<string>` are one runtime type, because every native binding is keyed
by its declaring type's name, and giving `List<int>` a name of its own would put
``List`1::Add`` out of reach. User generics are not erased — `Cell<int>` and
`Cell<string>` are two types with their own static slots. A call site naming the
*open* definition still refuses: nothing there knows the argument, so the
runtime says so rather than guessing.



The native code generator is not on-stack replacement: a method already running
cannot be swapped. Compiled frames are missing from `Exception.StackTrace`. The
AArch64 and RISC-V code runs under QEMU (Buitenzorg) and in the tests' emulator;
no physical board has run it yet.

`Monitor.Pulse` wakes every waiter rather than one. That is a weaker promise
than .NET's, which a `Wait` written in the required re-check loop already
tolerates — stated here rather than papered over.

`rustnet capabilities` prints this list from the runtime itself, so it cannot
drift from reality. Detail: [docs/limitations.md](docs/limitations.md).

---

## Targets

The metadata reader recognises x86, x64, Arm, Arm64, RISC-V 32 and RISC-V 64.
The **whole runtime builds without `std`** — `rustclr-metadata`, `rustclr-gc`,
`rustclr-core` and `rustclr-bcl` — for `thumbv7em-none-eabihf`,
`thumbv6m-none-eabi`, `riscv32imc-unknown-none-elf` and
`riscv64gc-unknown-none-elf`. `bash tests/embedded.sh` checks all sixteen
combinations.

**C# runs on a microcontroller.** On an ESP32-C3 — RISC-V, 400 KB of SRAM, no
operating system — the loader builds a type registry, RustBCL registers all 988
of its native bindings, and the interpreter executes `HelloWorld.Main`:

```
-- il interpreter --
heap budget      294912 bytes
bcl tier         full (260702 bytes needed)
native bindings  821

--- program output ---
Hello from RustCLR
42
120
--- end ---
il executed      68
calls            6
```

That capture is from the last time the board was attached; RustBCL has since
grown to 988 bindings. The count in the excerpt is what the chip actually
printed, not what a rebuild would print today.

Those three lines are byte-identical to what `dotnet HelloWorld.dll` prints on
a desktop, CRLF included, and so are the counters — 68 IL instructions and 6
calls on x86-64 and on RISC-V alike. Capture:
[ESP32-C3, executing](docs/logs/esp32c3-interpreter.log).

Three things had to change, and each is a real difference rather than a
polyfill: maps become `BTreeMap` (every key the runtime uses is already `Ord`),
`Arc` becomes `Rc` (RISC-V `imc` has no atomics extension, and the interpreter
is single-threaded on a chip anyway), and float maths comes from `libm` —
the only external dependency anywhere in the runtime, optional, and absent from
a default build. Only the filesystem was irreducible: `load_from_file` is gated
on `std`, and an assembly on a chip arrives as bytes.

**How much of RustBCL fits depends on the board.** Peak allocation is 260,702
bytes with every binding, or 192,045 with console, strings and maths only —
measured, not estimated. Each firmware picks from its heap budget, and a board
that clears neither says so in a line of text instead of dying inside the
allocator.

| Board | Core | RAM | Tier | State |
| --- | --- | ---: | --- | --- |
| [ESP32-C3](embedded/esp32-demo) | RISC-V 32 | 400 K | full | **executes IL on hardware** |
| [M5Stack Tough](embedded/esp32-demo) | Xtensa LX6 | 520 K | full | **executes IL on hardware** |
| [ESP32-WROOM-32](embedded/esp32-demo) | Xtensa LX6 | 520 K | full | same image; last flashed pre-interpreter |
| [Meadow F7](embedded/meadow-f7) | Cortex-M7 | 384 K | full | builds; last flashed pre-interpreter |
| [Maix Go K210](embedded/k210) | RISC-V 64 | 6 M | full | **runs** — executes `HelloWorld.Main`, output identical to `dotnet` |
| [Netduino 3 WiFi](embedded/stm32f4) | Cortex-M4F | 256 K | minimal | builds; never flashed — no board |
| [Pico](embedded/rp2040) | Cortex-M0+ | 256 K | minimal | builds; never flashed — no board |
| [Nucleo-F401RE](embedded/stm32f4) | Cortex-M4F | 96 K | **none** | builds; never flashed — no board |

The last row is the honest end of the range: 96 KB is below the floor by more
than half, so that board reads assemblies and collects garbage but does not run
them — and its image is 21 KB rather than 282 KB, because LTO strips an
interpreter the constant says can never be reached.

All seven share one demonstration ([embedded/demo-common](embedded/demo-common))
and `bash tests/firmware.sh` builds them. **Three architectures have run the
interpreter on hardware** — RISC-V 32, RISC-V 64 and Xtensa LX6, from the same
source file: [ESP32-C3](docs/logs/esp32c3-interpreter.log) ·
[Maix Go K210](docs/logs/maixgo-k210.log) ·
[M5Stack Tough](docs/logs/m5stack-tough.log). Earlier metadata-and-GC captures:
[Xtensa](docs/logs/esp32-wroom32.log) · [RISC-V](docs/logs/esp32c3.log) ·
[Arm](docs/logs/meadow-f7.log).

`Heap::embedded(n)` is a hard ceiling rather than a hint: allocation past it
fails instead of growing, which is the only kind of bound worth having on a
device whose RAM was budgeted up front. The `embedded` Cargo profile builds for
size.

---

## Documentation

- [Getting started](docs/getting-started.md) · [Bahasa Indonesia](docs/id/memulai.md)
- [Installation](docs/installation.md) · [Bahasa Indonesia](docs/id/instalasi.md)
- [Benchmarks](docs/benchmarks.md)
- [Advanced C# features](docs/advanced-features.md) · [Bahasa Indonesia](docs/id/fitur-lanjutan.md)
- [Architecture](docs/architecture.md)
- [The runtime in depth](docs/runtime.md)
- [CodeGen guide](docs/codegen.md) · [Bahasa Indonesia](docs/id/codegen.md)
- [Toolchain reference](docs/cli.md)
- [Writing device code](docs/device.md)
- [Templates](docs/templates.md)
- [Limitations](docs/limitations.md)
- [Roadmap](Plan.md) · [Progress](Progress.md)

---

## Contributing

The tests are the contract. `cargo test --workspace` must stay green, and the
conformance fixture must keep reporting `failures=0` on both runtimes. When you
add a runtime capability, add a check to `tests/fixtures/Conformance/Program.cs`
that fails without it.

Screenshots in this README are generated, not captured by hand:

```bash
dotnet run --project src/CodeGen -c Release -- --screenshot docs/images
```

---

## Credits

Built by **Gravicode Studios**, led by **Kang Fadhil**.

MIT licensed.

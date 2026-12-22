# Limitations

What RustCLR does not do yet, and why. Being straight about this is more useful
than a feature list — and `rustnet capabilities` prints the same information
from the runtime itself, so it cannot drift from the code.

---

## Generic type arguments are known, for user types and methods

**A user generic type gets one runtime type per closed construction.**
`Cell<int>` and `Cell<string>` are two types. They share one body — generics
are still erased for *execution*, and one compiled method serves every argument
— but each carries its own type arguments and its own static storage:

```csharp
sealed class Cell<T>
{
    public string ArgumentName() => typeof(T).Name;   // "Int32", then "String"
    public bool Accepts(object o) => o is T;          // true for 7, false for "seven"
    public T Empty() => default(T);
}

static class Tally<T> { public static int Count; }    // one slot per construction
```

All of that runs and agrees with .NET. A class type parameter is answered
through the **receiver**: `this` is an instance of `Cell<int>` or of
`Cell<string>`, and those are different runtime types carrying different
arguments.

**Framework generics stay erased, deliberately.** `List<int>` and `List<string>`
remain one runtime type. Every native binding is keyed by its declaring type's
name, so giving `List<int>` a type of its own would put `List`1::Add` out of
reach of the implementation behind it — and nothing in the collections needs `T`
at run time, because their storage is a managed array of runtime *values* and a
value already carries its own shape.

**A generic method** knows its arguments from a different source. Every call
site emits a `MethodSpec` carrying them, and each instantiation records them —
so although `M<int>` and `M<string>` share one body, the body can ask what `T`
was:

```csharp
static string NameOf<T>() => typeof(T).Name;   // "Int32", then "String"
static T Default<T>() => default(T);           // 0, then null
static bool Holds<T>(object o) => o is T;      // true for 5, false for "five"
```

All three run and agree with .NET. What makes it work is that the argument was
never lost for a method — the `MethodSpec` had it all along and the loader was
discarding it.

**What still works — nearly everything you would reach for.** The collections
and LINQ are implemented natively, and erasure costs them nothing, because their
storage is a managed array of runtime *values* and a value already carries its
own shape. One implementation serves every `T`, and a `List<int>` holds unboxed
integers.

```csharp
var totals = orders
    .Where(o => o.Paid)
    .GroupBy(o => o.Region)
    .OrderBy(g => g.Key)
    .ToDictionary(g => g.Key, g => g.Sum(o => o.Amount));
```

That runs. So do `foreach` over `IEnumerable<T>`, over a user type with an
iterator method, and over anything else that implements the enumerator pattern.
So do records, which need `EqualityComparer<T>.Default` for their generated
`Equals`.

**What breaks:** user-written generic code that needs `T` at run time. Each row
below was measured on both runtimes, not inferred.

| | |
| --- | --- |
| A framework generic — `List<int>` vs `List<string>` | One runtime type, by choice; see above |
| `GetGenericArguments()` on an **open** definition | .NET returns the type parameter `T`; this runtime has no runtime type for a parameter, so it refuses rather than return the empty array it could |

`MakeGenericType` **works.** It calls the same loader path a `TypeSpec` does and
shares its cache, so `typeof(Cell<>).MakeGenericType(typeof(int))` is the
identical instance as `typeof(Cell<int>)` — reference equality on types stays
reliable, and an object made from a type built at run time runs its methods
normally. `IsGenericType`, `IsGenericTypeDefinition`,
`ContainsGenericParameters` and `GetGenericTypeDefinition` answer alongside it.
The wrong-arity, already-closed and not-generic cases throw what .NET throws.

That row above was found by the fixture, not reasoned about: the check asserted
an open definition had no type arguments, and `dotnet` disagreed by returning
one. The runtime had been quietly answering zero.

Everything else works. `typeof(T)`, `x is T` and `default(T)` answer for both a
class type parameter (through the receiver) and a method one (through the
instantiation), and a static field belongs to its construction. A custom
`IComparer<T>` is no longer ignored either; see the sorting section below.

**The three cases needed different things.** A method instantiation only had to
record what the call site already said — the loader was parsing the arguments to
build a name and then dropping them. A type instantiation needed a runtime type
of its own per closed construction, with fresh static slots and an identity the
receiver could be asked for.

The third, a class type parameter in a **static** method, has no receiver and so
looked like it needed something new. It did not. `Tally<int>.ArgumentName()`
compiles to a `MemberRef` whose owner is the *construction*, and the loader was
already recording that — it had been added so `newobj` on a constructed generic
could know its arguments. Carrying it onto the frame is the whole change, and it
falls back to refusing when a call site genuinely names the definition.

---

## LINQ is eager, not lazy

**What happens:** every `Enumerable` operator materialises its result
immediately rather than returning an iterator that runs as it is consumed.

**What breaks:** three things, and only these three.

| | |
| --- | --- |
| Side-effect timing | A `Console.WriteLine` inside a predicate runs at the LINQ call, not at the `foreach` that consumes it |
| Infinite sequences | `Enumerable.Range(0, int.MaxValue).Where(…).First()` never returns; on .NET it stops at the first match |
| Mutating the source afterwards | The result was taken as a snapshot and does not see the change |

For everything else the results are identical, which is what the conformance
suite checks.

**Ordering** compares numbers numerically, strings ordinally, tuples field by
field and any other type by its own `CompareTo`. A type without one is *refused*
with a clear error rather than ordered arbitrarily — a silently wrong sort is
much harder to notice than a failed one.

---

## async, await and threads run, and overlap

**What happens:** `async`/`await` works. `Task`, `Task<T>`,
`TaskCompletionSource`, `Task.Run`, `Task.Delay`, `Task.WhenAll` and the awaiter
pattern are all implemented, and an async method's results, ordering and
exception propagation match .NET exactly.

`Task.Run` starts its delegate on another thread, and `await` on a pending task
suspends the async method and returns to its caller. Two tasks started and then
awaited genuinely run at once.

**What breaks:** the rows below, and they are narrower than they were.

| | |
| --- | --- |
| Awaiting tasks started earlier so they overlap | **Works** — `Task.Run` starts on another thread, so several started and then awaited run at once |
| A producer/consumer pair joined by a `TaskCompletionSource` the producer completes *later* | Works — that path genuinely suspends and resumes |
| `Parallel.For`, `Parallel.ForEach`, `Parallel.Invoke` | **Run on several threads**, one chunk each. Iteration order is not preserved, which is the contract a parallel loop already has |
| `Task.WaitAll(a, b)` written in C# | **Works, and genuinely waits.** .NET 10 lowers it through an `InlineArray2<Task>` and a `ReadOnlySpan<Task>`, so it had to learn to read a span — reading only arrays made it wait for nothing at all |
| `IAsyncDisposable` / `await using` | **Works**, including `async ValueTask DisposeAsync()`; disposal runs after the body and an `await` inside it does not reorder that |
| `ValueTask`, `ValueTask<T>` | Work. Represented by the task they stand for, so the allocation `ValueTask` exists to avoid happens anyway — everything observable is the same |
| `IAsyncEnumerable<T>` / `await foreach` | **Work**, including `yield break`, an empty sequence, and `break` out of the loop (which runs the enumerator's `DisposeAsync`) |
| Wall-clock speedup | **Yes**, from `Thread`, `Task.Run` and `Parallel.*`. Not from `await`: see below |

**What overlaps.** `Thread.Start` spawns; `Task.Run` starts its delegate on
another thread; `Parallel.For`, `ForEach` and `Invoke` split their work across
one thread per core, capped by the number of iterations. `lock` excludes and
`Interlocked` does not lose updates. **`await` suspends** — an `async` method
that awaits a pending task returns to its caller, and the thread that completes
the task runs the continuation. Each of those has a conformance check whose
answer differs if the work does not really run at once.

**Where the work starts is still what decides whether it overlaps.** `await` no
longer serialises anything, but it also does not make anything concurrent:

```csharp
var a = Task.Run(Work);   // starts now, on another thread
var b = Task.Run(Work);   // starts now, on another
await a; await b;         // both were already running: overlapped
```

```csharp
foreach (var item in items)
    await ProcessAsync(item);   // sequential, exactly as on .NET
```

The second is sequential on .NET too — that is what awaiting in a loop means.
An `async` method that never reaches `Task.Run` still runs its body on the
calling thread, which is also what .NET does until something yields.

**There is a thread pool.** `Task.Run` and `Parallel.*` queue onto one worker
per core, each holding a long-lived interpreter — copying a loader is the
expensive part of starting a managed thread, so it happens once per worker
rather than once per task. Two thousand tasks is a conformance check.
`Thread.Start` still takes a dedicated thread, which is what `Thread` means.

`Task.Delay` arms a timer and returns a pending task, so
`var d = Task.Delay(500); Work(); await d;` overlaps. One timer thread serves
every outstanding delay.

**`Monitor.Wait` and `Pulse` work**, so a producer/consumer queue built on
`lock`/`Wait`/`Pulse` runs — a conformance check moves 500 items through one.
`Wait` releases the monitor at whatever depth it was held and retakes it at that
depth, because a method that locked three deep and then waits must come back
three deep or its own `finally` blocks release a lock it no longer holds.

`Wait(obj, ms)` honours its timeout and reports whether it was pulsed, and it
comes back holding the monitor either way — a caller whose `finally` released a
lock it never retook would corrupt the count for every other thread. A negative
timeout is `Infinite`, as .NET defines it.

One narrower thing: `Pulse` wakes *every* waiter rather than one. That is a
weaker promise, and a `Wait` written in the re-check loop the API requires
already tolerates it — a spurious wake-up is always possible — whereas waking
one and picking the wrong one would not be.

**The pool grows when its workers block.** A worker that sleeps, waits on a
lock or joins a thread is a worker the pool has lost for the duration, and if
that leaves nobody able to take queued work another is started, up to a ceiling.
Thirty-two tasks that each sleep 400 ms took 1,610 ms before this and 469 ms
after — four rounds against roughly one.

That fix began as a *collector* bug: `Thread.Sleep` slept without announcing
itself blocked, so a collection had to wait out the whole sleep for it, and
several sleeping threads stalled every collection. Announcing it fixed both.

**A thread waiting on a task runs queued work while it waits.** Without that a
pool deadlocks in the familiar way — every worker blocked on a task whose job is
still in the queue behind it — and a task that awaits another task is exactly
that shape. It is also why the pool never needs to grow under load.

**The scheduler is swappable, and stealing is the default.** Each worker has a
queue of its own: it pushes and pops the back, newest first, and when that is
empty takes from a shared injector and then steals the *oldest* job from
another worker. `rustnet run --scheduler fifo` swaps in the single shared queue
the pool had before, and Conformance runs under both as a test. A submit wakes a
sleeping worker only when none is already looking for work, and a worker that
finds a job while looking wakes the next — so a burst of tasks wakes workers one
at a time, not all at once.

**The heap is sharded, so threads mostly do not meet.** With threads, the
heap is sixteen object spaces, each behind its own lock, and a thread allocates
into the shard it was given; a handle carries its shard in the low bits of its
index. Most objects are made and used by one thread — a closure, a boxed value,
a string being built — and those never touch another thread's lock. Objects
that are shared, a task another thread completes or a channel's queue, still
contend, but only on the shard they live in.

It used to be one lock for the whole heap, taken on every field access, and
more workers mostly meant more threads queueing for it:

| workload | 1 worker | 2 | 4 | 8 |
| --- | ---: | ---: | ---: | ---: |
| 100,000 `Task.Run` | 819 ms | 872 | 1,144 | 1,315 |
| fan-out of 1,000,000 tasks | 6,140 ms | 7,860 | 10,615 | 15,518 |

With shards the fan-out runs in about 2.3 s on eight workers. What crosses
shards: a **collection** takes every shard in order and marks across all of
them, since an object in one points at objects in others; an update that must
see two objects at once names them and takes their shards in ascending order,
which is what keeps two such updates from deadlocking; and **statistics** are
counted per shard and summed when asked for. The collector's view of pressure
is refreshed every 32 KB a shard allocates rather than on every allocation, so
a collection can start up to that much late per shard — at most half a
megabyte against a 4 MB trigger. A heap with a slot ceiling stays one shard,
because a ceiling is one budget; boards have no threads and are unaffected.

`GC.CollectionCount`, `GC.GetTotalAllocatedBytes` and the profiler read the
summed numbers, so they agree with each other as before.

**A governor still runs fewer workers when contention is pathological.** On
the timer thread, every 20 ms, it reads what share of heap-lock acquisitions
had to wait: above 20% it halves the number of workers allowed to run, below
10% with work waiting it raises it again, to the core count. Measured on the
sharded heap, a fan-out waits on 4–11% and is never throttled, 100,000
one-line tasks on 14–16%, and a channel ping-pong about 4%. A worker that
blocks inside a job gives its slot back, so a limit of one cannot strand the
job it is waiting on, and a tick that finds work queued and nothing finished
raises the limit whatever contention says — a job spinning on a flag another
job sets is slowed, not hung. The three Conformance checks that require two
tasks to *genuinely* run at once pass, and were what caught a version that
forgot to take the slot back.

The first governor divided contended locks by *finished jobs*, and that was
the wrong denominator: a parent spawning four thousand children finishes
nothing for a while, the ratio read as infinite, and once the heap was sharded
it throttled the fan-out to one worker for no reason (3.6 s against 2.3 s).

Idle workers also spin for 15 µs before sleeping, still counted as looking
for work, so a loop of `Task.Run` does not pay a sleep and a wake per task. A
spinning worker stays announced as blocked, so it never holds up a collection.

What is still well behind .NET is the cost of the interpreter itself, not the
lock: a channel ping-pong is a chain of dependent hops, so it is as fast as one
thread can run them, and that is about 13× .NET.

**Every thread compiles.** A pool worker or a `Thread.Start` thread gets a JIT
tier of its own, configured like the main thread's. Before, only the main
thread compiled, and 16 chunks of a million-step loop took 80 ms sequentially
but 2.6 s through `Parallel.For`; now they take about 25 ms in parallel. Each
thread compiles what it runs hot rather than sharing one tier, because a
compiled method's call table holds addresses inside its own tier, and sharing
one between threads would put a lock on every compiled call.

**`RUSTCLR_GC_STRESS=<bytes>`** makes every heap collect each time that many
bytes have been allocated. It is a diagnostic: a collection must never change
what a program prints, and collecting constantly is how a missing root stops
being rare. It found two holes in the safe-point protocol, both now fixed and
tested — a thread that blocked *after* a collection began, and a second
would-be collector parked behind the first, were each counted as stopped with
their roots published nowhere, and what they held was swept. Conformance is
byte-identical under `RUSTCLR_GC_STRESS=4096` on both schedulers.

### The concurrency types: real, and written in C#

`System.Collections.Concurrent` (`ConcurrentQueue`, `ConcurrentStack`,
`ConcurrentBag`, `ConcurrentDictionary`, `BlockingCollection`),
`System.Threading.Channels`, `SemaphoreSlim` and `ThreadLocal<T>` are
**ordinary C#**, in `crates/rustclr-bcl/managed/RustBCL.Concurrent`. RustBCL's
build compiles it with the .NET SDK and embeds the DLL. The loader *offers* it
and loads it the first time a program's references name one of its types, so
a program that uses none of them pays nothing for it.

They are C# because they are made of `lock`, `Monitor.Wait`, `Interlocked` and
`TaskCompletionSource`, which already work. Native versions would have been a
second implementation of the same semantics to keep in step. Writing them in
C# also means the conformance checks run them the same way `dotnet` runs its own.

What that costs, stated plainly:

| | |
| --- | --- |
| **Lock-based, not lock-free** | Every operation takes one monitor. Results are identical to .NET's; throughput under heavy contention is lower. Milestone 8.4 is where a native fast path replaces one the benchmarks say matters |
| `ThreadLocal<T>` keeps a value after its thread exits | Values are kept by managed thread id until `Dispose`, so a program that starts many short threads and never disposes it holds every value. .NET cleans these up as threads die |
| `Task.Status` on a pending task | Always `WaitingForActivation`. `Running` and `WaitingToRun` are not tracked separately; the final states (`RanToCompletion`, `Faulted`, `Canceled`) are exact |
| A custom `IValueTaskSource` | Its `OnCompleted` is called with a **null** continuation and the waiting task as `state`. RustBCL's own sources and every compiler-generated async iterator accept that; a hand-written source that invokes the continuation without checking it would throw |
| Building without the .NET SDK | The build warns and continues; these types are then absent, and a program that names one gets an unresolved-type error, as it did before they existed. `RUSTBCL_MANAGED_DIR` points the build at a prebuilt `RustBCL.Concurrent.dll` for machines with no SDK |
| On a board | Not included in the minimal tier, which has no collections or tasks |

Writing these exposed runtime gaps, and each was fixed rather than worked
around. They are listed in `Progress.md`. Two of them could have given wrong
answers in ordinary programs, not just in the new types:

* **Overload resolution treated a generic parameter as a wildcard.**
  `GetOrAdd(TKey, TValue)` bound to `GetOrAdd(TKey, Func<TKey, TValue>)`
  because `!1` "matched" `Func<!0, !1>`. Now an exact match, where `!1` matches
  only `!1`, is tried before the lenient one.
* **A static method on a generic type, called from inside that type, lost its
  type arguments.** `Box<T>.Check(k)` called from `Box<T>.Add` ran as
  `Box<object>`, so `k == null` was **true for an `int` 0**. A call naming an
  open construction is now closed against the calling frame first.

### Threads without `std`

The thread machinery above is the `threads` feature of `rustclr-gc`,
`rustclr-core` and `rustclr-bcl`, which `std` turns on. An embedder that has
threads but no Rust standard library -- an operating system with its own
syscalls -- enables `threads` without `std` and installs
`rustclr_thread::Hooks` at start-up: start a thread, join it, wait on a 32-bit
word with an optional timeout, wake its waiters, read a monotonic clock.
`rustclr-thread` builds `Mutex`, `Condvar`, `thread::spawn`/`Builder`/`sleep`
and `Instant` on those, with std's signatures, so the code above is the same
code in both builds. [Buitenzorg OS](https://github.com/DotNetVibeCoderz/Vibe_OS)
runs the conformance fixture this way (`checks=488 failures=0` on x86-64,
ARM64 and RISC-V). A microcontroller build turns neither feature on and keeps
the single-threaded behaviour: `Thread.Start` runs inline and every lock is a
`RefCell`.

### How the runtime runs on several threads

`Thread.Start` spawns. The machinery underneath, with tests in
`crates/rustclr-core/tests/parallel.rs` and checks in the conformance fixture:

| | |
| --- | --- |
| Several OS threads allocating into one heap | Yes — `SharedHeap` serialises on a lock |
| An object made on one thread, read on another | Yes |
| A static written on one thread, read on another | Yes — static storage is shared, everything else in a loader is copied |
| Collecting while other threads run | Yes — they stop at safe points and hand in their roots first |
| A thread blocked in `Join` or on a `lock` | Counts as stopped *and* hands over its roots |
| `lock`, `Interlocked` | Real exclusion; four threads bumping a counter reach the right number |

**The loader is copied, not shared, and that is the whole design.** A `Loader`
is finished before the first instruction runs — types registered, tokens
resolved, closed generic constructions built eagerly at load — so a copy taken
afterwards is *identical*: same `TypeId`s, same `MethodId`s, same tables. Two
threads reading their own copies behave exactly as if they shared one, and
neither pays a lock on the path that runs every instruction. That is what made
this tractable at all: `registry.ty()` is called on nearly every instruction and
hands back a reference, so putting it behind a lock would have cost far more
than the heap's did.

Static storage is the exception, and is genuinely shared behind a lock, because
`static int Total` must be one slot however many threads reach it.

The correctness condition is precise: **the copies must not diverge.** A loader
grows after load in four places: a generic construction met at run time, an
array type reflection names, an interface-dispatch stub for a native
implementation, and a generic method instantiated by a virtual call. A
`TypeId` minted on one thread means nothing on another.

An earlier version only *detected* that, on `Join`, and the check was said
never to have fired. It fired as soon as four threads used one
`ConcurrentDictionary<int, int>`. The dictionary inside it is constructed
lazily, by whichever thread gets there first, and two threads doing that
independently handed out one id for two different types.

So growth is now **serialised through a log shared by every copy.** A thread
that needs to grow takes the log's lock and replays what other threads logged
since it last looked. Then it applies its own event and logs it. Every copy
applies the same events in the same order, so the copies stay identical. A
thread that is only *behind* catches up wherever another thread's objects can
reach it: taking a lock (which every `Interlocked` operation and every
concurrent collection does), reading a static, starting a pool job, and
returning from `Join`. Each of those costs one atomic load when nothing has
grown, which is nearly always. Reading the registry still takes no lock.

The `Join` check is still there. It now looks for growth that bypassed the log,
which only loading another assembly on a worker can do.

**What is still serialised:** `Task` and `Parallel.For`. They need a scheduler
handing work to these threads and a frame stack per task, and neither is built.

**The measured cost so far**, best of five, against the same binary built before
the heap moved behind a lock:

| workload | before | after | |
| --- | --- | --- | --- |
| `alloc` | 1022 ms | 1059 ms | +4% |
| `fields` | 3021 ms | 3092 ms | +2% |
| `virtual` | 1852 ms | 1893 ms | +2% |
| `arrays` | 411 ms | 418 ms | +2% |
| `strings` | 203 ms | 222 ms | +9% |
| `calls` | 77 ms | 80 ms | *below the noise floor* |

The `calls` row is there for completeness and should not be read as +4%. That
workload runs for well under a tenth of a second, and repeating it later gave
57 ms and 93 ms on an unchanged binary — it cannot resolve a difference that
size. The rows above it run long enough to mean something, and were measured
interleaved against the pre-lock binary in one session, which is what makes
them comparable at all. See [benchmarks.md](benchmarks.md) on drift.

On a microcontroller it costs 1,732 bytes of flash and **no RAM at all** —
`bss` and `data` are byte-identical, because without `std` the lock is a
`RefCell` and the registry compiles away to nothing. An M5Stack Tough runs
`HelloWorld` with the shared heap in place, output identical to `dotnet`.

---

## Exception filters are evaluated

`catch (Exception e) when (e.Message.Contains("x"))` runs its filter during the
unwind and takes the exception when the filter returns 1, exactly as ECMA-335
III.19 describes. Filters run outermost-last in table order, the first to accept
wins, and a filter that throws declines — the exception already in flight keeps
travelling rather than being replaced by one from the code asking about it.

A filter runs in a frame of its own that shares the unwinding frame's method and
arguments and takes a copy of its locals, written back at `endfilter`. That
write-back is what makes `catch (E e) when (Log(ref buffer))` work: the `ref`
points into the filter's copy, and without it the append would vanish and the
filter would look as though it never ran.

**One narrowing remains.** A filter that throws skips the write-back, because its
locals are then in a state nothing has reasoned about.

`try`/`catch`/`finally` works alongside this, including nesting, rethrow, and
`finally` blocks running during unwind.

---

## What the native code generator takes

**What happens:** the x86-64 backend takes a good deal now — `int`, `uint`,
`long`, `ulong` and `double` arithmetic, element access to arrays of every
integer element and `double[]`, `ref` locals into array elements, allocation of
both arrays and objects, methods that *return* an object, field access, guarded devirtualisation, recursion, and
calls between compiled methods. Every benchmark row in this repository compiles
or is native.

**What it still declines**, and each for a stated reason rather than because
nobody got to it:

| | |
| --- | --- |
| Exception handling | a compiled frame cannot be unwound by the interpreter |
| Instance methods | the calling convention carries no receiver |
| `float[]` | four-byte elements would widen on every load and round on every store |
| `rem` on doubles | IEEE remainder, with no single x86 instruction since SSE replaced x87's `fprem` |
| A virtual call through an open hierarchy | another assembly could add an override — see the devirtualisation section |
| A field of a type it cannot lay out | a struct field has no one-word representation |

Everything declined runs exactly as it did before, which is what makes a partial
backend useful rather than dangerous. `rustnet jit <assembly>` prints the
decision for every method, with the reason.

```bash
rustnet jit <assembly>       # what compiles, and why the rest does not
rustnet run --no-jit …       # interpret everything; output must be identical
rustnet run --no-inline …    # compile, but splice nothing; output must match too
```

**What it is worth**, measured by running the same workload with `--no-jit` so
the comparison is the same code either way:

| Workload | interpreted | compiled | speedup |
| --- | ---: | ---: | ---: |
| `arrays` — an `int[]` passed in and walked | 18,401 ms | 205 ms | **89.8×** |
| `fields` — 3M reads and writes of an object's fields | 3,123 ms | 120 ms | **26.0×** |
| `virtual` — 2M calls through a base reference | 1,923 ms | 96 ms | **20.0×** |
| `alloc` — 300k allocations with collection pressure | 1,093 ms | 206 ms | **5.3×** |
| `kernels` — arithmetic written out longhand | 2,971 ms | 269 ms | **11.0×** |
| `inlined` — the same arithmetic via helpers | 1,629 ms | 400 ms | **4.1×** |

Several of these understate the gap rather than flattering it: the compiled
column is close to the process-start floor, so nearly all of what remains is
starting up rather than the loop. Each pair was measured in one session; they
are not all from the same run as the table in
[benchmarks.md](benchmarks.md), and should not be read against it.

`arrays` is the largest because the interpreter pays most for element access:
a handle resolution and a `Value` per element, against a bounds check and a
scaled-index load.
The `inlined` benchmark is the same arithmetic factored into small helpers:
1629 ms interpreted, 400 ms compiled, **4.1×** — of which **2.9× is the inliner
alone**, since with `--no-inline` the same run takes 1148 ms.

**Arrays compile**, as a parameter or as a local. An array of `bool`, `char`,
`sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong` or `double`
is handed to compiled code as a two-word descriptor — a data pointer and a
length — so `a[i]` becomes a bounds check and a scaled-index load rather than a
handle lookup. The *opcode* says how wide an element is and how it extends
(`ldelem.i1` sign-extends a byte, `ldelem.u1` zero-extends it), so one
descriptor shape serves every width. The `arrays` benchmark runs **89.8×
faster** compiled than interpreted, the largest gap in the suite.

**`ldelema` compiles too** — what Roslyn emits for a tuple swap
`(a[i], a[j]) = (a[j], a[i])` and for `a[i] += x`. The element's address is
bounds-checked like a load and held in a `ref` local as a raw pointer into the
array's storage, which this collector never moves. A safe point treats any
value that falls inside an allocation's storage as a reference to it, so the
array stays alive while only the `ref` holds it (conservative: a number that
merely happens to look like such an address keeps an array one loop trip
longer). A `ref` *parameter* is still declined — an interpreted caller's
managed pointer is not an address.

**Unsigned arithmetic compiles.** A `uint` is held sign-extended like every
`int32` in compiled code, which already makes unsigned compares, `>>>` and
wrapping arithmetic right. The operations that see the difference are the ones
handled specially: `div.un`/`rem.un` zero-extend `uint` operands, divide as
64-bit unsigned and narrow back (a zero divisor throws
`DivideByZeroException`); `conv.u8` zero-extends an `int32` and leaves a 64-bit
value alone; `conv.i1/u1/i2/u2` narrow with a shift pair or a mask. Both rules
need the operand width, and an operand `widths` could not follow declines the
method instead of guessing. The AArch64 and RISC-V backends take the scalar
part (`udiv`, `divu`/`remu`), and integer arrays a caller passes in (see
`LeafTier` below).

**A method may return an object** — `static Node Make(int d)` building a tree
compiles, and so does the loop calling it. The tier turns the returned handle
bits back into an object reference before the interpreter can collect. Inside
compiled code a returned object can sit somewhere no declared local names: on
the evaluation stack of `new Node { L = Make(d - 1), R = Make(d - 1) }` while
the second call runs, or in a callee's argument array. So a safe point now
describes every compiled frame in two ways: declared reference locals
precisely, and the rest of the frame — spill slots, outgoing arguments, the
callee-saved registers it pushed for its caller — **conservatively**. A word that
is a valid handle at that moment is a root, and any word keeps the call's own
allocations alive. An integer that happens to look like a handle only delays
that object's collection. The Conformance check that holds an object on a
compiled stack while the callee collects fails without the scan, which is how
the scan is known to be needed.

Classes compiled code allocates are numbered once per tier rather than per
method: a compiled callee allocates through its caller's sink, and with
per-method numbers a callee building a class its caller never named read the
wrong entry.

**One compiled method can call another.** The call is indirect, through a table
of entry addresses the runtime fills in before the caller first runs. It has to
be: a callee's address does not exist when its caller is compiled, and two
methods may call each other, so there is no order in which direct addresses
could be baked in.

Each table entry names two things — the callee's entry *and the callee's own
table* — because a callee reads its table out of the argument array its caller
builds. Getting that wrong is not a wrong answer, it is a jump through whatever
the stack happened to hold, and it was wrong twice: once by not writing the
slot at all, and once by filling tables in a way that moved them after another
table had recorded their address. Both now have tests that crash without the
fix.

Compiled calls run on the **machine stack**, which cannot be grown or unwound
the way the interpreter's frame budget can. So the runtime counts the *bytes*
those frames occupy and refuses past a budget rather than overrunning. Bytes
rather than frames is the correction that mattered: frames differ in size, so
any frame count is simultaneously too generous for a large frame and too mean
for a small one, and the count that was there before turned into a segfault the
moment frames grew.

Because managed recursion needs machine stack, the runtime reserves a large one
for managed code rather than hoping the host provided it — a megabyte, the
Windows default, is less than the interpreter's own 4096-frame budget needs, and
a program that ran interpreted must not fail compiled. An embedder calling the
interpreter directly is responsible for the same thing.

**Instance methods of classes compile** (x86-64). `this` is argument 0, a
handle like any class-typed argument, so the convention needed nothing new. A
`call` to an instance method goes through the callee table; a `callvirt` does
too when only one implementation can answer (the method is not virtual, is
`sealed`, or its class is), after a null check that raises
`NullReferenceException`; `newobj` of a class whose constructor does something
allocates, then calls the constructor with the new object as `this` -- the
object waits in the first argument's evaluation-stack slot, where a collection
inside the constructor finds it. A base-constructor call that does nothing
(`Object::.ctor` ends every chain, and it is not IL) is dropped. Instance
methods of structs stay interpreted: their `this` is a managed pointer, which
compiled code has no representation for. So does a truly virtual call whose
answers are not all constants.

What is still refused: any callee the backend would not compile — settled by
shape when the caller is compiled, since compiling the callee to find out would
not terminate when two methods call each other.

**A `double` field declines the method.** A field crosses as one 64-bit word,
and the float inference (`floats::infer`) does not model `ldfld`/`stfld`. A
body that read a `double` field therefore went through the *integer* gate, and
`(int)obj.D` converted the bit pattern: 41.9 became 858993460 (found when
lambdas -- instance methods of a closure class -- started compiling). Until the
inference follows fields, such a body runs interpreted. A negative `newarr`
length raises `OverflowException`, as interpreted; compiled code raised
`InvalidOperationException` (the allocation helper answers 0 for both).

**Pinned registers are saved at a safe point.** A local the frame keeps in
R12/R13 is not in the frame, and a local the inliner made for a spliced
callee's argument is typed `long` even when it holds a handle. The safe point
stores both registers into two reserved frame words before calling the helper,
so the conservative scan sees them.

**A field of a heap object is reached by a helper call.** This is the one place
the design was decided by what could go *wrong* rather than by what would be
fast. Compiling `ldfld` the obvious way means emitting machine code that reads a
`Value` out of a `Vec<Value>`, which requires knowing that enum's discriminant
and payload offsets. Rust promises neither without `repr`, the enum has boxed
variants, and the failure would be a **wrong number on a toolchain upgrade with
no source change** — the worst failure profile in the whole runtime. It was
refused three times on those grounds.

A call has none of that. The helper does the reading in Rust, and compiled code
sees one 64-bit word: an integer, a double's bit pattern, or a handle. `int`,
`long`, `double` and reference fields cross; a struct field has no one-word
representation and is refused.

The declared kind is **checked**, not merely used to convert, and that is worth
stating because it was wrong first. An early version accepted an integer for any
kind, which meant a reference stored as a number round-tripped perfectly through
compiled code — and was invisible to the collector, which traces a reference and
not an integer, so the chain under it would be swept while compiled code still
walked it. A mutation test caught it: the helper now refuses a shape that does
not match what the field was declared to hold.

Two smaller things fall out. An object allocated by compiled code gets its
fields' **typed zeros** rather than `Value::Null`, because a field declared
`int` must not read back as a null. And its field count is the **flattened**
one, base included, or a subclass instance would be allocated too small for the
slots its own code addresses.

**Compiled code reaches safe points, and may therefore allocate in a loop.**
This was the last structural restriction on the code generator, and it was
there for a real reason: compiled code had no place where it could be stopped,
so a collection could not run while it executed, so a loop that allocated could
exhaust the heap where the interpreter would not.

A compiled method now polls at every loop back-edge. Two things can ask it to
stop, and both are needed: another thread waiting to collect — without which a
long compiled loop would hold up a collection indefinitely — and this call's own
allocation pressure, which with a single thread is the only thing that will ever
ask.

What makes the frame describable at that point is a deliberate narrowing. The
poll goes where the **evaluation stack is empty**, which is where Roslyn puts
its back-edges, so the only slots holding anything are locals and arguments and
their kinds are known from declared types — no inference over the instruction
stream, and no way for that inference to be subtly wrong. A back-edge reached
with something still on the stack gets no safe point at all, and such a method
keeps the old rule.

Two other things fall out of the design. A `Handle` is `repr(transparent)` over
`u64` and this collector never moves an object, so a safe point only has to
*describe* the frame, never rewrite it. And because a reference or array slot
must be readable from the frame, those slots are excluded from the register
pinning that speeds up integer loops — what the collector cannot see, it
reclaims.

The property worth stating plainly, because the first attempt at this got it
wrong: **a compiled loop's memory does not grow with its trip count.** An
earlier version kept every allocation pinned for the length of the call, which
passed every correctness test and was strictly worse than refusing to compile —
a million iterations meant a million live arrays. Each safe point now releases
what the frame can no longer reach. There is a test that runs the same loop ten
times longer and fails if the peak heap follows.

**A constructor that provably does nothing is not called at all.** A class
declaring no constructor still gets one from the C# compiler: load `this`, call
`object`'s constructor, return. Running it costs two managed frames and a native
call to reach an empty body, and the fields it would leave untouched are already
at the zero the allocator gave them. Where the whole chain up to
`System.Object` does nothing, the interpreter allocates and pushes the instance
without entering a frame.

The chain is what decides, not the leaf: an empty constructor over a base that
assigns a field is *not* elided, and neither is one whose class has a field
initialiser, because that compiles into the constructor. The class constructor
still runs — eliding an instance constructor must never elide a static one.
`Loader::constructor_does_nothing` is the single rule, shared with scalar
replacement and with compiled `newobj`, which need the same assurance for the
same reason.

**A virtual call is compiled only when every answer it can give is known.**
Class-hierarchy analysis over the loaded types is normally a guess in this
runtime — `Assembly.Load` can bring in a subtype later — so it is trusted only
where that is impossible: where the declaring type is not visible outside its
own assembly and therefore cannot be derived from outside it. A `private`
nested class qualifies; a `public` one is refused even when it otherwise looks
ideal, and the test suite contains exactly such a type for the purpose of
watching it be turned down. Each override must additionally fold to a constant,
because emitting anything else would need a general calling convention between
compiled methods, which does not exist.

Where all that holds, the call becomes a helper call for the receiver's runtime
type and a chain of compares. No object memory is read, so no heap layout is
assumed; the only thing compiled code holds is a handle, an opaque 64-bit token
it cannot dereference. A null receiver throws `NullReferenceException` as it
should, and a receiver matching no guard **traps** — there is no on-stack
replacement, so a body that has already allocated cannot re-run interpreted,
and a hierarchy proof that turned out to be wrong has to report itself rather
than return a number nobody can account for.

That is a narrow capability, described narrowly on purpose. It is not "the
backend compiles virtual calls".

**Objects that never escape stop existing.** Compiled code does not read fields
out of a heap object, and deliberately never will: fields live in a `Vec<Value>`
and `Value` is a Rust enum with boxed payloads whose layout the language does
not promise, so emitting code that reads it would make that layout part of this
backend's ABI — and the failure mode would be a wrong number, not a crash.
Instead, when an object provably never leaves the method that made it, each
field becomes an ordinary local and `ldfld`/`stfld` become `ldloc`/`stloc`.

The proof is deliberately narrow, because being wrong about it is silent. The
object must be created by a `newobj` outside any loop, have a constructor that
does nothing but chain to `System.Object`'s, derive directly from `Object` with
only scalar fields, live in exactly one local, and be used *only* as the target
of `ldfld`, `stfld`, or a `dup` feeding one. Passing it to a method, returning
it, boxing it, locking on it or taking a field's address all disqualify it, and
anything the analysis cannot follow is refused rather than guessed at. An
object that escapes is reached through the field helper below instead.

That works because of an invariant worth naming: the backend declines any method
that allocates, so no collection can run while compiled code executes, and this
collector never moves an object in any case. Both would have to change together
for the pointer to go stale.

**An array created *inside* the method is still declined.** `new int[n]`
allocates, which is exactly what the invariant above forbids — so `sieve` and
`sort` in the benchmark suite, which allocate their arrays as locals, are
interpreted. That is why `arrays` was added beside them rather than instead of
them: one measures what the backend does with an array, the others measure how
often a real program hands it one it cannot take.

**A bounds failure cannot throw from compiled code**, which has no frame for the
interpreter to unwind. It writes a flag into a slot past the arguments and
returns, and the tier raises `IndexOutOfRangeException` on its behalf. Stores
that already happened stay done — the same as .NET, where the exception aborts
the method rather than rolling it back.

**What it still does not reach.** Allocation, exception handling, floating point
and object field access. `double[]` is not taken either: only `int[]`, because a
wider set means more element widths in the emitter for no more coverage of the
loops that matter.

**Inlining is branch-free, and reaches through several levels of call.** A
`call` no longer disqualifies a method: a small static callee is spliced into
its caller, which is often the difference between a real method compiling and
being declined. A callee that is *itself* built from smaller callees is
flattened before it is spliced, up to three levels deep.

That last part is not a refinement, it is the difference between the optimisation
working and not. One level handles a caller whose callees are leaves; code is
written with a helper built out of smaller helpers, and against that shape a
one-level inliner leaves the caller entirely interpreted. The `inlined`
benchmark was 3.6× .NET for exactly that reason and is 0.7× now.

What is still refused: a callee containing **any branch** — a helper with an
`if` in it is not spliced — and any instance method. Both the depth and the
size of the result are bounded, so a method cannot quietly compile to something
enormous; past the budget the splicing is abandoned and the method is compiled,
or declined, as written. `--no-inline` turns the whole thing off, and the output
must be identical either way.

**The AArch64 and RISC-V backends have a tier, `LeafTier`.** Both compile
integer methods: integer arguments, locals and result, no objects or exception
clauses, and calls only to static methods of the same shape -- recursion,
mutual recursion and calls between helpers included. Integer arrays may be
parameters and locals: the tier passes each as the same `[data, length]`
descriptor x86-64 uses, and `ldlen`, every integer `ldelem`/`stelem` width and
the bounds check (`IndexOutOfRangeException`) are compiled, and so are element
addresses (`ldelema`, then `ldind`/`stind`: a tuple swap, `a[i] += x`, a
`ref int` local). Nothing in this tier allocates -- `newarr` and objects are
still declined -- and
because its code has no safe points, no collection can run while it holds an
array's storage. Compiled code is
`fn(args, table, stack_limit)`: the argument slots plus a trap slot, a table
of (code, table) pairs for the callees, and the lowest stack address recursion
may reach (256 KiB below where the tier entered; past it the code raises
`StackOverflowException`). A callee is compiled with its caller, and a caller
whose callee the backend declines is declined too. `LeafTier::for_this_machine`
drives the backend of the running architecture: it counts calls, compiles on
the threshold-th call (or the first, when the body loops), commits the code
through `CodePage` and calls it. Buitenzorg's clrhost installs it on its ARM64
and RISC-V kernels, where it has run under QEMU against .NET's answers.
Everything outside that subset stays interpreted; the x86-64 tier remains the
richer one.

**Integer arithmetic in compiled code is .NET's on every backend.** An `int`
lives sign-extended in a 64-bit register, so `crate::widths` finds the
arithmetic on `int`s (a best-effort type walk; an operand it cannot type
leaves the instruction as it was) and the walk narrows add/sub/mul/neg/shl
back to 32 bits, takes shift counts modulo 32 and zero-extends before `>>>`.
Before every integer `div`/`rem` a zero divisor raises `DivideByZeroException`
and `MinValue / -1` raises `OverflowException`. Before this, x86-64 compiled
code let `int.MaxValue + 1` stay positive and killed the process on a division
by zero (`idiv` faults); AArch64 and RISC-V answered 0 and -1. Conformance
`JitArithmeticChecks.cs`.

**The x86-64 tier's recursion budget is the embedder's.** Compiled code counts
the stack its frames use and raises `StackOverflowException` past 16 MiB per
entry from the interpreter -- right for a desktop thread, too much for a
smaller stack, where deep recursion ran off the end instead.
`rustclr_jit::set_stack_budget(bytes)` lowers it (Buitenzorg: 1 MiB).

**Code memory is write-xor-execute.** A page is mapped readable and writable,
filled, and only then flipped to readable and executable. It is never both at
once. In an environment that forbids executable mappings outright, compilation
fails and everything is interpreted.

This is [Milestone 4](../Plan.md).


### Floating point compiles

`double` arithmetic, comparison, negation and conversion all compile:
`a + b`, `a < b`, `-a`, `(double)n` and `(int)d` on scalars.

**IL's arithmetic opcodes do not say which kind they are.** `add` is `add`
whether its operands are integers or doubles, and the difference lives in the
types that reached it. An interpreter can look at the values it holds; a
compiler cannot. So a pass walks the instruction stream keeping an abstract
stack of kinds and records, for each arithmetic instruction, which one it is —
and **declines the method** when it cannot follow the stream, rather than
picking a kind. An integer `add` emitted for a double produces a number,
silently, and the wrong one.

**Doubles need no new register class.** A slot is eight bytes and so is a
`double`, so floats travel through slots and general-purpose registers as bit
patterns; only the arithmetic moves them into xmm and straight back out. That
is why this was a type-inference problem rather than a register-allocation one.

**`double[]` compiles too**, when the array arrives as a *parameter* — a dot
product over 512 elements runs **37× faster** compiled than interpreted, with
the same answer. An eight-byte element needs no sign extension, so the load is
a plain 64-bit move where `int[]` has to widen 32 bits to 64; the bounds check
is the same one, and still throws `IndexOutOfRangeException`.

**A compiled method can allocate.** `new int[n]`, `new double[n]` and
`new bool[n]` inside a compiled method work, which is what finally makes
`matrix` and `sieve` compile — **21.5×** and **20.3×** faster, same checksums.
Both allocate their arrays as locals, and that used to disqualify them outright.

One caveat about those numbers: they are measured with `--jit-threshold 1`.
`Sieve` and `Matrix` are each called *once* by the benchmark, so at the default
threshold they never compile at all and the suite still reports the interpreted
time. The speedup is real and the tiering policy is what decides whether a given
program sees it.

Three facts make it sound, and it needs all three:

* **`Heap::alloc` does not collect.** It allocates and records pressure. A
  collection happens where the runtime asks for one — between two interpreted
  instructions, or at a compiled method's loop back-edge — never underneath an
  allocation. So an allocation can never pull the ground out from under the
  code that requested it.
* **A compiled method cannot return a reference.** Its return type must be an
  integer or a float, so every object it allocates is unreachable the moment
  the call ends and nothing has to be handed back.
* **Allocation is bounded, but by pruning rather than by refusal.** A `newarr`
  inside a loop used to be declined outright, because compiled code never
  collected and an unbounded loop would exhaust a heap the interpreter would
  not. It is allowed where the method reaches a safe point: each poll releases
  the allocations the frame can no longer reach, so memory tracks what is
  *live* rather than what has been allocated. A method that cannot poll — a
  back-edge with a non-empty evaluation stack — is still declined on the old
  rule.
* **A raw pointer into array storage stays valid.** It used to rest on "nothing
  collects during a call", which is no longer true. It now rests on two things
  that are: this collector never moves an object, and any array the frame can
  still reach is named by the safe point's frame map and therefore rooted.

A program that runs interpreted and fails compiled is the one difference this
runtime will not accept, so the bound is measured rather than argued: a test
runs the same compiled loop at ten times the trip count and fails if the peak
heap follows it.

When the heap genuinely cannot satisfy a request, compiled code takes the same
trap path a failed bounds check takes and the tier raises the exception.

**What is still declined:** any method that uses `float` at all (a `float`
parameter, local, result, constant, conversion or array). A slot holds a double,
and .NET rounds a `float` result to single precision after every operation;
compiled code that left that rounding out would answer with digits .NET does
not have, so the method stays interpreted, where the rounding is done. Also
`rem` on doubles, which is IEEE remainder and has had no single x86 instruction
since SSE replaced x87's `fprem`; `decimal`; and anything else the integer path
already declines.

**Floating point to integer saturates**, compiled and interpreted, as .NET has
done since .NET 9: `(int)1e12` is `int.MaxValue`, `(int)double.NaN` is 0,
`(long)-1e30` is `long.MinValue`. `cvttsd2si` alone answers the "integer
indefinite" value for all three, so the code generator clamps first.

### `float` is single precision

The interpreter keeps a `float` in the same eight-byte slot as a `double`, and
rounds the result of every `float` operation to single precision, as .NET does:
`0.1f * 3` is `0.3f` (`0.30000001192…`), not the unrounded `0.30000000447…`.
Which operations are `float` is decided when a method is first prepared, from
the instruction that produced each operand. `float.ToString()`, `"R"` and `"G"`
print the shortest text that reads back as the same `float`.

---

## `DateTimeOffset` keeps two offsets: UTC and the host's

A `DateTimeOffset` is one 64-bit slot, like `DateTime`: the instant as UTC
ticks, plus one bit saying whether it reads in the host's UTC offset. `UtcNow`,
`Now`, `ToLocalTime`, the Unix-time conversions, arithmetic, comparisons and
formatting (`zzz`, `o`, `K`) all behave as in .NET.

An offset that is neither zero nor the host's (`new DateTimeOffset(..., TimeSpan.FromHours(7))`
on a machine at UTC+1, or `Parse("...+07:00")`) keeps the **instant** exactly,
so comparisons, `UtcTicks` and `ToUnixTimeMilliseconds` are right. Its `Offset`
then reads as zero, so `Hour` and `ToString` show the UTC clock. Convert with
`ToOffset` only to UTC or the local offset.

`DateTime` keeps its `Kind` up to the year 9602; a later date, such as
`DateTime.MaxValue`, always reads as `Unspecified`. Local times use the host's
*current* offset, also for dates on the other side of a daylight-saving change.

---

## `decimal` is exact

`System.Decimal` is implemented as .NET defines it: a 96-bit mantissa, a scale
of 0 to 28 and a sign (`crates/rustclr-bcl/src/decimal.rs`). Arithmetic is
exact where the result fits and otherwise rounds half to even, as .NET does;
trailing zeros are kept (`1.50m + 2.5m` is `4.00`); division gives as many
digits as fit (`1m / 3m` has 28 threes); overflow and division by zero throw
`OverflowException` and `DivideByZeroException`. Conversions to and from every
numeric type, `Math.Round` with every `MidpointRounding`, `Floor`, `Ceiling`,
`Truncate`, `Abs`, `Max`, `Min`, `Sign`, parsing, `Convert.ToDecimal`, LINQ
`Sum`, `Average`, `Min`, `Max` and ordering, dictionary keys and record
equality all work on decimals.

Formatting is exact for `""`, `G`, `F`, `N` and `P`. Other formats (`C`, `E`,
custom patterns such as `"#,##0.00"`) go through `double`, which is exact to 15
significant digits. JSON numbers are read through `double` as well. The native
code generator declines methods that use `decimal`; they are interpreted.

---

## Regular expressions: .NET syntax, a backtracking matcher

`System.Text.RegularExpressions` runs on RustBCL's own engine
(`crates/rustclr-bcl/src/regex_engine.rs`), which matches over UTF-16 code
units as .NET does: `Index` and `Length` agree with .NET, and a character
outside the BMP is two units.

Supported: classes, sets with ranges, negation and subtraction, `\p{..}`
categories and the common named blocks, anchors (`^ $ \A \z \Z \b \B \G`),
capturing, non-capturing, named, atomic and lookaround groups, inline options,
greedy and lazy quantifiers, backreferences, and the options IgnoreCase,
Multiline, Singleline, ExplicitCapture, IgnorePatternWhitespace and
ECMAScript. `IsMatch`, `Match`, `NextMatch`, `Matches`, `Replace` (with `$1`,
`${name}`, `$$`, `$&`, `` $` ``, `$'` and a `MatchEvaluator`), `Split`,
`Escape`, `Unescape` and `Result` behave as in .NET.

Not supported: `RightToLeft` (refused at construction), balancing groups,
conditionals `(?(...)...)`, and `Group.Captures` beyond the last capture.
General categories come from Rust's `char` predicates plus fixed ranges:
exact for letters, case, digits and white space, close for punctuation and
symbols. A match that backtracks more than 50 million steps stops with
`InvalidOperationException` instead of hanging, where .NET would run until a
timeout you set.

---

## Sorting with your own comparer works, and is stable

`list.Sort((a, b) => ...)` and `list.Sort(myComparer)` both run. The comparator
is managed code — it can allocate, call back into the BCL, and throw — so it
cannot be handed to Rust's `sort_by`, whose comparator returns an `Ordering` and
can do none of those things. The sort is a merge sort written out, calling into
the interpreter for each comparison and propagating an exception the moment one
escapes.

**One difference from .NET, and it is worth stating.** This sort is *stable*:
equal elements keep their original order. `List<T>.Sort` on .NET is an introsort
and documents the order of equal elements as unspecified, so the two runtimes
can disagree there. A program that depends on the difference is depending on
something .NET does not promise — but it is the one place output is not
byte-identical by construction. `OrderBy`, which .NET *does* document as stable,
agrees exactly.

`Sort()` with no comparer orders numbers, strings, tuples and anything with a
`CompareTo`, and refuses the rest rather than leaving it in an arbitrary order.

---

## `Span<T>` and `Memory<T>` work

A span is a window: something to look at, an offset into it, and a length. All
three are representable here whether the thing is a **managed array**, a
**string**, or a **`stackalloc` byte range**.

**What works.** `Length`, `IsEmpty`, indexing, `Slice`, `CopyTo`, `ToArray`, the
implicit conversion from `T[]`, `AsSpan`, `AsMemory`, `Memory<T>.Span`,
`foreach`, and both collection-expression forms — `[..xs, 4]` and
`ReadOnlySpan<char> x = ['a', 'b']`, the latter through
`RuntimeHelpers.CreateSpan`. Indexing yields a *reference* to the element, so
`span[1] = 20` is visible in the array behind it, which is the point of the type
rather than a detail of it.

`Memory<T>` is the same window. The difference in .NET is that a span is a ref
struct and may not be stored in a field or held across an `await`; that is a
compile-time restriction, and Roslyn has already enforced it before any of this
runs.

**Three shapes, one type.** A span here is over an array (start counts
elements), over raw `stackalloc` bytes (start counts bytes, and the window
records how many make an element), or *is* a string — the original
representation, still what `string + char` uses:

```text
call     ReadOnlySpan<char> String::op_Implicit(string)
newobj   ReadOnlySpan<char>::.ctor(ref char)
call     string String::Concat(ReadOnlySpan<char>, ReadOnlySpan<char>)
```

A line like `text += "0123456789ABCDEF"[nibble]`, which never mentions `Span`,
failed with *no implementation for System.String::op_Implicit* before that
existed, and three of CodeGen's own templates hit it. Every accessor reads all
three shapes.

**The element width was the hard part**, and it is worth saying where it comes
from in each case. Over an array, the array knows. Over raw memory it does not
— `localloc` allocates bytes — and neither does the type, because framework
generics are erased here so that native bindings stay reachable by
declaring-type name. It comes from the **call site**: `new Span<int>(ptr, 4)`
spells `int` out in its `TypeSpec`, and the loader records the arguments of
every member reference, framework generics included. Indexing raw memory yields
a raw pointer rather than a managed reference, and the `ldind`/`stind` that
follows already knows its own width from the instruction.

**Slicing a span that stands for a string** refuses: the string is the whole
representation and there is no offset in it.

**The blob length was the one real trap.** `ReadOnlySpan<char> x = ['a', 'b']`
puts its characters in the image and calls `CreateSpan`, but metadata does not
record an RVA field's length — `InitializeArray` gets away with that because the
array it fills bounds the copy, and a span has nothing to bound it. The size is
in the name of the synthetic type Roslyn emits per distinct size,
`__StaticArrayInitTypeSize=4_Align=2`. Taking the digits after the *last* `=`
reads the alignment, and gives a two-character span a length of one.

---

## Reflection works, except for attributes

**`System.Reflection.Emit`: `DynamicMethod` + `ILGenerator`** (RustBCL.Core,
`Emit.cs`; natives in `rustclr-bcl/src/emit.rs`). `ILGenerator` writes real IL
(every opcode, labels and branches, `switch`, locals, `try`/`catch`/`filter`/
`finally`/`fault` blocks) and numbers each member it is handed; `CreateDelegate`,
`CreateDelegate<T>` and `Invoke` give the method an assembly of its own whose
tables resolve those numbers, registered as loader growth so every thread
sees it. A dynamic method may call itself or another dynamic method. On a
framework type without metadata (`string`, `Console`, `Math`),
`GetMethod(name, Type[])` returns an internal-call stub, static unless the
flags ask for instance methods; `callvirt` takes the instance form.

**`AssemblyBuilder` / `ModuleBuilder` / `TypeBuilder`** build whole classes
(and interfaces): fields (instance and static), constructors (a default one
when none is defined), a type initializer, methods with IL, properties, a base
class (a real abstract or ordinary class: `abstract`/`virtual` members are
overridden by name and signature like a class read from a file, `newslot`
starts a new slot), interfaces, `DefineMethodOverride` (the body is also
defined under the interface method's name, since interface calls bind by
name). The builders of one type share a token table, and `CreateType` hands
everything to the runtime in one step (`EmitPal.DefineType` -> the loader's
`DynamicType` growth); the type itself, its fields and its methods travel as
markers, so a method may return or `newobj` its own type. After `CreateType`
each `FieldBuilder`/`MethodBuilder`/`ConstructorBuilder` is a reflection handle
of what it defined. `new AssemblyName(text)` holds only the text.

A type that needs real metadata -- generic parameters (`DefineGenericParameters`,
`TypeBuilder.GetField/GetMethod/GetConstructor` on an instantiation, generic
methods with `MakeGenericMethod`), nesting (`DefineNestedType`), a value type
or an enum (`DefineEnum`), events (`DefineEvent`), custom attributes
(`SetCustomAttribute` on the assembly, module, type, members and parameters,
`CustomAttributeBuilder` with constructor arguments, named properties and
fields), constants (`SetConstant`), parameter names (`DefineParameter`), or
a builder type in a signature -- is written as an ECMA-335 image instead:
`EmitMeta.cs` serialises the builders, `rustclr-bcl/src/emit_image.rs` writes
the tables (TypeDef, Field, MethodDef, Param, InterfaceImpl, MemberRef,
Constant, CustomAttribute, PropertyMap/Property,
EventMap/Event, MethodSemantics, MethodImpl, TypeSpec, GenericParam,
GenericParamConstraint, MethodSpec, NestedClass, StandAloneSig, AssemblyRef)
and the method bodies, and `CreateType` loads it with `Assembly.Load` (an
assembly name of its own per image, `Name~N`) and binds the builders to what
loaded. **`PersistedAssemblyBuilder`** writes every type of its modules
together (so they may refer to each other) with `Save(Stream)` /
`Save(string)`; the image loads on .NET too. A runtime `Assembly.Load(byte[])`
is loader growth (`Growth::Image`), so every thread's copy of the registry
loads it. Not here: two types of a *run* assembly that refer to each other
before either is created, `Save` of a run assembly, `CreateTypeInfo` (null:
a `Type` is not a `TypeInfo`), explicit layout and packing sizes (accepted,
ignored), function-pointer signatures.

Not here for either: `calli` signatures, `DefineParameter`, `GetParameters` on a
`DynamicMethod`, and `call` (not `callvirt`) of an instance method on a
framework type. Conformance `EmitChecks.cs`, `EmitTypeChecks.cs`,
`EmitMetadataChecks.cs`.

**What works.** `System.Type` is a real object, interned one per runtime type,
so `typeof(T) == typeof(T)` is reference equality as .NET guarantees.

```csharp
Type t = value.GetType();
Console.WriteLine(t.Name + " : " + t.BaseType.Name);
foreach (FieldInfo f in t.GetFields()) Console.WriteLine(f.Name);
foreach (PropertyInfo p in t.GetProperties()) Console.WriteLine(p.Name + " " + p.CanWrite);
t.GetProperty("Celsius").SetValue(value, 100.0);
MethodInfo m = t.GetMethod("Compute");
Console.WriteLine(m.GetParameters().Length);
object result = m.Invoke(value, new object[] { 21 });
object made = Activator.CreateInstance(typeof(Widget));
```

All of that runs: names and namespaces, base types, the `IsValueType` /
`IsClass` / `IsInterface` / `IsEnum` / `IsArray` / `IsPrimitive` / `IsAbstract` /
`IsSealed` family, `IsAssignableFrom`, `IsInstanceOfType`, member enumeration,
`MethodInfo.Invoke`, `FieldInfo` get and set, `PropertyInfo` get and set, and
`Activator.CreateInstance`. A boxed value reports the type it holds rather than
`System.Object`.

`Type.GetConstructor(Type[])` finds a public instance constructor by its
parameter types, and `Type.EmptyTypes` is there for the parameterless one. Both
see the constructors of types in your assemblies and in the managed parts of
the class library; a type the runtime implements in Rust, such as
`StringBuilder`, reports no constructor through `GetConstructor`, though `new`
and `Activator.CreateInstance` make one.

**Properties come from metadata, not from method names.** C# compiles `p.X` to a
call to `get_X`, so nothing is needed to *run* a property — what reflection needs
is to know the accessors are halves of one member, and the loader reads
`PropertyMap` and `MethodSemantics` to find out. A method called `get_Total` is
not necessarily an accessor, and a property whose accessors were renamed still
pairs correctly.

**Parameter names come from the `Param` table**, which is separate from the
signature: a signature carries types, and only that table carries what the
author called them. A method with no rows there — a native binding, or an
assembly compiled without them — reports `arg0`, `arg1` and so on rather than
inventing a name.

**`Assembly` and `Module` enumerate.** `GetExecutingAssembly`,
`GetEntryAssembly`, `GetTypes`, `GetType(name)`, `GetName`, `Type.Assembly` and
`Type.Module` all work. `Module.Name` reports the file name with its extension,
read from the `Module` table rather than assembled from the assembly name and a
guessed suffix — .NET answers `Conformance.dll` where the assembly is
`Conformance`, and a byte-for-byte comparison notices the difference.

**`Assembly.Load` works on a host, and resolves differently from .NET.** It
searches beside the assemblies already loaded, then any path given to
`Loader::add_search_path`. .NET does not probe: it resolves through the
`AssemblyLoadContext` and the `deps.json` the SDK emits.

For the ordinary case — a project reference, so the SDK writes the dependency
into the manifest and copies the DLL next to the app — the two agree exactly.
They diverge when a DLL is simply *present* beside the app without being
referenced: .NET refuses it, and this runtime loads it.

That is the uncomfortable direction for a divergence. A program that works here
may fail on .NET, which is the opposite of the usual risk and worth saying
plainly rather than leaving to be discovered. Probing is the only mechanism
available without implementing load contexts and reading the dependency
manifest.

Without `std` the host is asked for the bytes instead
(`Host::assembly_bytes`, after the already-loaded assemblies): an embedder with
its own file system (Buitenzorg's clrhost maps a name onto `/disk`) serves it,
and one without answers `None`, which throws `FileNotFoundException`.

**Constructing a generic type at run time** is still absent, and that is
blocked by generic erasure rather than by reflection.

**Custom attributes are decoded**, including constructor arguments, named
fields and named properties:

```csharp
var mark = (MarkAttribute)typeof(Widget).GetCustomAttributes(typeof(MarkAttribute), false)[0];
Console.WriteLine(mark.Text + " " + mark.Order);
```

An argument this runtime cannot decode — an array, a `Type`, a boxed object —
omits that attribute from the result rather than building it with an invented
value. "Not found" is an answer a caller can act on; a wrong value is not.

**`typeof(T)` on a *class* type parameter throws.** A method type parameter
answers — the instantiation records its arguments. For a class parameter the
argument was erased, so
there is no type to name. The two honest options were `System.Object` — a
plausible-looking wrong answer that nobody would notice — or a clear
`NotSupportedException`. It throws, and the message says why. The same applies
to `Activator.CreateInstance<T>()`; pass the type explicitly instead.

**Not implemented:** `PropertyInfo` accessors, `MethodInfo` parameter lists,
`Assembly` and `Module` enumeration, and constructing generic types at run time.

---

## `System.IO.Compression` and `System.Formats.Tar` work in memory

`DeflateStream`, `GZipStream` (several members too), `ZLibStream`,
`ZipArchive` (read, create, update; stored and deflate entries, zip64 sizes
when reading), `ZipFile` / `ZipFileExtensions`, and `TarReader` / `TarWriter`
/ `TarFile` (V7, ustar with its name prefix, pax extended headers, GNU long
names) are RustBCL's own (`managed/RustBCL.IO`), with the DEFLATE coding and
CRC-32 / Adler-32 in Rust (`compression.rs`, miniz_oxide). Archives written by
other tools read back (the Conformance checks use files from Python's gzip,
zlib, zipfile and tarfile).

They work on whole buffers: a compressing stream compresses what was written
when it is disposed, a decompressing one inflates its whole base stream on the
first read, a zip is read from a seekable stream into memory and rewritten in
full when an `Update` archive is disposed. Not there: `BrotliStream`, encrypted
zip entries (they throw `InvalidDataException`), deflate64, sparse and
multi-volume tar entries, `TarEntry.ExtractToFile` for links and devices
(skipped), and asynchronous variants.

## `System.Drawing` and `SkiaSharp` are RustBCL's own

A program compiled against the NuGet packages `System.Drawing.Common` or
`SkiaSharp` runs unchanged: the loader claims those assembly names
(`System.Drawing.Common`, `System.Drawing.Primitives`, `System.Drawing`,
`SkiaSharp`) and supplies `RustBCL.Drawing` / `RustBCL.Skia` instead, so the
package DLLs beside the program -- and GDI+ or `libSkiaSharp` -- are never
loaded. Both draw through **`rustclr-canvas`**: tiny-skia (Skia's raster
pipeline, ported to Rust) for paths, strokes, gradients, blending, masks and
clipping, `ttf-parser` for fonts, zune-png/zune-jpeg plus our own BMP/GIF
codec. It builds with and without `std` (the `drawing` feature, on by default).

Checked: the `Graphics2D` fixture (99 checks) prints the same on .NET and on
RustCLR, and its pictures were compared with GDI+ and real SkiaSharp: text
metrics match SkiaSharp to the 1/64 pixel (`MeasureText` 32.90625, spacing
18.398438), GDI+ line height within a pixel.

| | |
| --- | --- |
| Raw pixel memory is a copy | `Bitmap.LockBits` (32bppArgb / PArgb / Rgb, 24bppRgb; any sub-rectangle) hands out the pixels in a `Marshal.AllocHGlobal` buffer that `UnlockBits` copies back when the lock allows writing; `new Bitmap(w, h, stride, format, scan0)` copies the memory in (GDI+ keeps drawing into it). `GetHbitmap`/`FromHbitmap`/`FromHicon`, `Graphics.FromHwnd/FromHdc`, `CopyFromScreen` throw `PlatformNotSupportedException` with a message naming the alternative. SkiaSharp's `GetPixels()` hands out a copy in a `Marshal` buffer that is copied back on `NotifyPixelsChanged`, and `SKSurface.Create(info, IntPtr, rowBytes)` draws into its own bitmap and copies out on `Flush`, `Dispose` or the memory owner's `NotifyPixelsChanged` -- the order SkiaSharp clients (Avalonia) follow; `Pixels`/`GetPixel`/`SetPixel`/`Bytes` work |
| Pixels are a managed `int[]` | premultiplied RGBA, R in the low byte (`Pixels`/`Px` fields, which an embedder may read to present a frame) |
| Fonts | whatever `Host::font_file(family, bold, italic)` finds: with `std`, the OS font folders; an embedder maps families to its own files. A family that is not found falls back to a sans face, never to nothing; bold and italic without a face of their own are synthesised |
| Skia path effects | all of them (dash, corner, discrete, 1D/2D path, 2D line, trim, compose, sum), on the flattened path: curves come back as short lines; discrete uses its own random sequence, so the jitter is not Skia's |
| `SKPath.Op` | union / intersect / difference / reverse difference / xor, `Simplify` and `OpBuilder`, on flattened outlines (curves become short lines, tolerance ~1/1000 of the size); results are equal as areas, their contours are not Skia's |
| Perlin noise | `CreatePerlinNoiseFractalNoise/Turbulence` are the SVG `feTurbulence` algorithm (as Skia); `ImprovedNoise` uses the same lattice |
| Shaders, filters, blenders | `CreateCompose`/`CreateBlend` shaders, table colour filters, the arithmetic blender, dilate/erode/merge/blend/matrix image filters are drawn; procedural shaders are rendered over the shape's device rectangle first |
| `SKRuntimeEffect` | SkSL shaders, colour filters and blenders run in an interpreter (`rustclr-canvas::sksl`): functions, control flow, vectors/matrices/swizzles, the common built-ins, `uniform shader` children with `.eval`. No arrays, structs, colour-filter/blender children or `sk_FragCoord`-dependent tricks beyond the coordinate; slow (per pixel, interpreted) |
| Regions | `SKRegion` is a path combined with the path operations; its rect/span/clip iterators come from the non-anti-aliased coverage, banded like Skia's |
| `SKDocument` | PDF and XPS as raster pages: each page is drawn on the raster canvas and stored as an image at twice the raster dpi -- PDF as FlateDecode with alpha as an SMask, XPS as a PNG filling a FixedPage (an OPC package of stored ZIP entries; page sizes in points become 1/96-inch units; Windows' XPS reader opens it) -- right picture, no selectable text or vectors |
| Not there | `GRContext` (no GPU: the factories return null), `SKCodec` frame-by-frame access, `SKTypeface` from a stream of a collection; multi-frame `Image.SaveAdd`; metafiles (`Metafile` loads nothing) |
| Speed | the engine is native, but every call is an interpreted call: draw with few large primitives, not per-pixel loops in C# |

### `HarfBuzzSharp`, and Avalonia on top

The loader also claims `HarfBuzzSharp`, which `RustBCL.Skia` implements:
`Face` (over a table callback: the `SKTypeface` behind it), `Font` (scale =
units per em, advances, extents, OpenType metrics), `Buffer` (UTF-16/8/32,
clusters, direction, reverse) and `Shape`: cmap glyphs, `hmtx` advances and
`kern` pair kerning, default-ignorable code points as zero-width spaces. That
is right for Latin, Greek, Cyrillic and the like; HarfBuzzSharp's `Shape`
applies no GSUB/GPOS (ligatures, Arabic joining, Indic reordering, mark
positioning).

**System.Drawing and SkiaSharp text do shape right-to-left scripts**: a
paragraph that contains Arabic, Hebrew, Syriac, Thaana or N'Ko, or any
direction control (LRM/RLM/ALM, LRE/RLE/PDF/LRO/RLO, LRI/RLI/FSI/PDI), is
run through the Unicode Bidirectional Algorithm (UAX #9, the `unicode-bidi`
crate): every character gets its level, each piece of one level between
spaces is shaped with rustybuzz (HarfBuzz's algorithm in Rust: joining
forms, ligatures such as lam-alef, GPOS mark placement -- the Qur'an's
harakat), and each line's runs are put in visual order -- so a Latin phrase
in Arabic text, a Hebrew part inside a Latin word, numbers and overrides
all land where .NET puts them. The paragraph direction is the first strong
character's (rule P2, isolates skipped); `StringFormatFlags.DirectionRightToLeft`
mirrors Near/Far as GDI+ does. Left-to-right paragraphs without any of
these keep the simple path (cmap + `kern`). Not done: Indic reordering,
mirrored brackets drawn as their mirror glyph only when the font's `rtlm`
feature does it, and a paragraph with tabs and right-to-left text is laid
out without bidi (tab stops would need the runs in logical order).
`PrivateFontCollection.AddFontFile/AddMemoryFont` register the file under
its own family name.

With these, an unmodified **Avalonia 11** (Avalonia.Base, .Controls,
.Themes.Fluent, .Headless, .Skia from NuGet) lays out, styles, shapes text,
renders and takes input on RustCLR: a headless window with
`UseHeadlessDrawing = false` gives frames identical to .NET's. The runtime
fixes it needed are pinned by `AvaloniaChecks.cs` in the Conformance fixture.
Popups (ComboBox drop-downs, menus, tooltips) are separate headless windows;
presenting them is the embedder's job.

## Unimplemented IL instructions

These are decoded and then reported as unsupported, rather than being silently
skipped:

`arglist` · `mkrefany` · `refanyval` · `refanytype` · `jmp`

Multi-dimensional arrays parse but only single-dimension zero-based arrays are
allocated and indexed.

### `localloc`, `cpblk` and `initblk` work, and so does `unsafe`

`stackalloc`, `fixed`, pointer arithmetic, comparison and dereference all run.
`Unsafe.InitBlock` and `Unsafe.CopyBlock` are bound to the same code as the
instructions they stand for.

**A pointer here is not an address.** It is a buffer on the managed heap plus a
byte offset. That is enough because C# only ever gets one from `stackalloc`,
which asks for a byte range, or from `fixed`, which pins an array — both name
memory this runtime already owns. Arithmetic moves the offset, so nothing can
be made to point at memory the runtime does not own, and the pointer *roots*
its buffer, so `stackalloc` memory outlives every reference to it rather than
dying with a stack frame. Everything a program can observe is unchanged.

This is why a raw pointer and a `ByRef` are different things. A `ByRef` is a
*path* — to a local, a field, an element — and cannot be byte-addressed or
advanced past its target. `conv.u` on one is exactly what `fixed` compiles to,
and it is the conversion that turns the path into a pointer. `conv.u` on any
other `ByRef` still refuses: a pointer to a local has no byte offset to give.

**The access width comes from the instruction, not the pointer.** `int* p` and
`byte* q` are the same value here; `*p` versus `*q` is the difference between
`ldind.i4` and `ldind.u1`. Reading the width from the buffer instead truncated
every `stackalloc int[]` write to a single byte — invisible for values below
256, and wrong for everything else.

**What still refuses:** an unaligned pointer into typed storage, a pointer into
an array of references (its elements are handles, not bytes), `cpblk` between
anything other than two byte buffers, and a `Span<T>` over `stackalloc` memory
— that last because the element width lives in `T`, and framework generics are
erased here by choice, so it cannot be known. Inferring it by dividing the
buffer size by the length would be right whenever a span covers its whole
allocation and quietly wrong otherwise.

---

## Interop constraints

**Argument count.** Up to six. Raising it means adding arms to the dispatch
table, because each arity needs its own concrete function type.

**Mixed argument kinds.** A call taking both integers and floats is refused. The
table does not model per-position ABI slots, and mis-ordering registers is
undefined behaviour — an error is strictly better than a guess.

**Strings marshal as UTF-8 `char*`.** Wide-string marshalling is not
implemented. A declaration expecting `wchar_t*` will receive the wrong encoding,
so it is refused rather than mis-encoded.

**Structs do not cross the P/Invoke boundary.** Only strings and blittable
primitives.

### `Marshal` works, but on the managed heap

`Marshal.SizeOf<T>()`, `AllocHGlobal`, `FreeHGlobal`, `StructureToPtr` and
`PtrToStructure<T>` all run for a **blittable** struct — one whose fields are
primitives at their natural widths, which is what a C# struct is by default.
A `struct { int A; short B; long C; }` round-trips with its widths intact.

Two things had to exist first, and both arrived above: a raw pointer, so there
is somewhere to put the bytes, and a generic method that knows its type
arguments, so `SizeOf<T>()` can ask what `T` is.

**`AllocHGlobal` does not allocate unmanaged memory.** It allocates a byte
buffer on the managed heap, so `FreeHGlobal` does nothing — the collector owns
the buffer and reclaims it when the last pointer to it is gone. A program that
frees correctly cannot tell the difference. One that uses memory *after*
freeing it finds it still valid here and crashes on .NET, which is the safe
direction to differ in. What it cannot do is hand that pointer to native code:
that needs a real address, and P/Invoke still takes only strings and blittable
primitives.

**A struct with a reference field is refused**, by name, rather than
marshalled. The field is a handle into the GC's table, and writing its bits
would produce a number that looks like a pointer and is not one.

---

## Embedded: the interpreter runs on hardware, within a memory budget

**C# executes on a microcontroller.** On an ESP32-C3 (RISC-V, 400 KB SRAM,
no operating system) the loader builds a type registry, RustBCL registers all
988 of its native bindings, and the interpreter runs `HelloWorld.Main`:

```
-- il interpreter --
heap budget      294912 bytes
bcl tier         full (260702 bytes needed)
native bindings  821
types registered 204

--- program output ---
Hello from RustCLR
42
120
--- end ---
exit code        0
il executed      68
calls            6
```

Those three lines are byte-identical to `dotnet HelloWorld.dll` on a desktop,
CRLF included, and so are the counters: 68 IL instructions and 6 calls on
x86-64 and on RISC-V alike. That capture is from the last time the board was attached; RustBCL has since
grown to 988 bindings. The count in the excerpt is what the chip actually
printed, not what a rebuild would print today.

Full captures of the interpreter running:
[ESP32-C3, RISC-V](logs/esp32c3-interpreter.log) ·
[M5Stack Tough, Xtensa](logs/m5stack-tough.log). Earlier metadata-and-GC
captures: [Xtensa](logs/esp32-wroom32.log) · [RISC-V](logs/esp32c3.log) ·
[Arm](logs/meadow-f7.log).

**The whole runtime builds without `std`** — `rustclr-metadata`, `rustclr-gc`,
`rustclr-core` and `rustclr-bcl`, for `thumbv7em-none-eabihf`,
`thumbv6m-none-eabi`, `riscv32imc-unknown-none-elf` and
`riscv64gc-unknown-none-elf`. `bash tests/embedded.sh` checks all sixteen
combinations. Three things had to change and each is a real difference, not a
polyfill:

* **Maps.** `HashMap` becomes `BTreeMap` without `std`. Every key the runtime
  uses — integer ids, tuples of them, names — is already `Ord`, so this costs
  an iteration order that nothing depends on, and avoids pulling a hasher onto
  a microcontroller. It is not a speed problem either: with every map swapped
  to a `BTreeMap` on the host, a call-heavy UI-shaped workload ran within
  noise of `std`'s `HashMap`. What *is* a speed problem on an embedder is the
  allocator. Emulated on the host, `linked_list_allocator` (first fit over a
  free list, as a kernel embedder uses) cost 2.4x on that workload over the
  system allocator, because the interpreter allocated on every call: an
  `UnresolvedToken` error string built eagerly by `ok_or` on every method and
  field token, a `Vec<TypeId>` built to look up each generic instantiation
  and construction, a type-argument copy per `List<T>` call, a clause list
  cloned per `leave`, and interface dispatch that searched by name and built
  binding-key strings on every call. Those are gone (dispatch is cached per
  declared method and receiver type), and allocations on that workload fell
  from ~35,000 to ~1,600 per round — under the same free-list allocator it
  went from 4.8 s to 1.3 s.
* **`Arc` becomes `Rc`.** RISC-V `imc` — the ESP32-C3's core — has no atomics
  extension, so `Arc` does not exist on that target. The interpreter is
  single-threaded on a chip, which is exactly when `Rc` is correct anyway.
* **Float maths comes from `libm`.** `core` has no `sqrt`, no `sin`, not even
  `abs` for `f64`, and `System.Math` is largely a libm. This is the only
  external dependency anywhere in the runtime, it is optional, and a default
  (`std`) build does not pull it in.

Only the filesystem was irreducible: `Loader::load_from_file` is gated on
`std`, and without it an assembly arrives as bytes.

**How much of RustBCL fits depends on the board**, and the firmware decides
from a measured number rather than a guess. Peak allocation to load the runtime
and run a program is **260,702 bytes** with every binding, or **192,045** with
console, strings and maths only. `Tier::for_budget` compares those against the
board's heap and picks; a board that clears neither says so in a line of text
instead of dying inside the allocator.

| Board | Core | RAM | Heap | Tier | State |
| --- | --- | ---: | ---: | --- | --- |
| ESP32-C3 | RISC-V 32 | 400 K | 288 K | full | **executes IL on hardware** |
| M5Stack Tough | Xtensa LX6 | 520 K | 176 K + 96 K | full | **executes IL on hardware** |
| ESP32-WROOM-32 | Xtensa LX6 | 520 K | 176 K + 96 K | full | same image; last flashed pre-interpreter |
| Meadow F7 Micro | Arm Cortex-M7 | 384 K + 128 K DTCM (stack) | 376 K | minimal | **executes IL on hardware** ([log](logs/meadow-f7-interpreter.log)) |
| Sipeed Maix Go K210 | RISC-V 64 | 6 M | 1 M | full | **runs** — `HelloWorld.Main` executes, output identical to `dotnet` |
| Netduino 3 WiFi | Arm Cortex-M4F | 192 K + 64 K CCM | 192 K | minimal | builds; never flashed — no board |
| Raspberry Pi Pico | Arm Cortex-M0+ | 256 K | 192 K | minimal | builds; never flashed — no board |
| Nucleo-F401RE | Arm Cortex-M4F | 96 K | 64 K | **none** | builds; never flashed — no board |

The first two rows have been run on hardware since the interpreter landed —
**two architectures**, RISC-V 32 and Xtensa LX6, from the same source. The rest
are builds, and are worth reading as exactly that. (The WROOM-32 runs the same
image as the M5Stack Tough, feature for feature; it has simply not been
reflashed since.)

**One board cannot run a program at all, and that is reported rather than
discovered.** The Nucleo-F401RE has 96 KB of RAM against a 192,045-byte floor.
No arrangement of that memory loads the runtime, so the firmware prints the
shortfall and carries on with the metadata reader and the collector. It also
does not pay flash for what it cannot use: `Tier::for_budget` is a `const fn`
over a constant, so LTO proves the `Full` and `Minimal` arms unreachable and
strips the loader and all 988 bindings — 21 KB of `.text` against the F427VI's
282 KB from the same source file.

**Two boards reach their tier only by using memory their part does not offer
by default**, which is the most instructive thing in that table.

The **Netduino 3 WiFi** advertises 256 KB of RAM in two pieces that are not
adjacent: 192 KB of DMA-reachable SRAM at `0x20000000`, and 64 KB of CCM at
`0x10000000` that the core can reach but DMA cannot. Giving the allocator only
the first leaves 192 KB *minus* `.data`, `.bss` and the stack — and the floor is
192,045 bytes, so a few kilobytes of statics decides it. So the roles are
swapped: `.data`, `.bss` and the stack go to CCM (this firmware does no DMA,
which is the only thing CCM cannot do), and the whole 192 KB of SRAM becomes the
heap in one unbroken piece. `cortex-m-rt`'s `link.x` hardcodes `> RAM`, so
naming CCM `RAM` is what moves them. 196,608 bytes clears the floor by 4,563 —
a real margin, but thin enough to re-measure if RustBCL grows.

The **ESP32** has the same shape of problem, and this is no longer theory: the
M5Stack Tough needed 260,702 bytes for the full binding set and its main
`dram_seg` tops out at 176 KB. Adding the second bank took it to 278,528 and it
ran. The arrangement was designed for the WROOM-32 and had never been executed
until that board was flashed. Its main `dram_seg` tops out at 176 KB — found
by bisecting until the link succeeded — which is below even the reduced binding
set. The ESP32 has a second bank of 98,768 bytes past the ROM's data and stacks
that the linker will not place ordinary statics in; `esp-alloc` accepts regions
rather than one arena, so the firmware adds both. A single allocation still
cannot span them, and the largest the runtime makes is 67,584 bytes, which
clears either.

**The heap is a static array, so the linker enforces the budget.** Asking the
C3 for 320 KB produces `.bss will not fit in region DRAM, overflowed by 13844
bytes` at link time rather than a hard fault at run time. That is the argument
for sizing it statically.

`Heap::embedded(n)` is a **hard ceiling**: `try_alloc` returns `None` when full
rather than growing past the budget. On a device whose RAM was allocated up
front, a heap that quietly grows has not been bounded at all.

**What does not run on hardware.**

| | |
| --- | --- |
| Ahead-of-time compilation | Needs Arm and RISC-V code generators that *execute*; only x86-64 does |
| The Pico, Netduino and Nucleo-F401RE | Their images build; none has been flashed, because no board was connected |
| The RISC-V and AArch64 code generators on a board | Both emit, and both have their exact bytes asserted against a disassembler; `LeafTier` runs them where an OS provides code pages (Buitenzorg). The Maix Go is now an RV64 board that could run one — what is in the way is that `rustclr-jit` is `std`-only (`cargo build -p rustclr-jit --target riscv64gc-unknown-none-elf` cannot find `std`) and that `codepage.rs` takes its executable pages from `mmap`/`VirtualAlloc`, which bare metal has neither of |

This table used to have a first row saying IL execution did not run on hardware
at all — that the chip could read an assembly and manage a heap but not execute
a method. That stopped being true when the ESP32-C3 and the M5Stack Tough ran
`HelloWorld.Main` with the whole of RustBCL. A limitations page that understates
a runtime misleads exactly as much as one that overstates it, so the row is
gone rather than softened. This is [Milestone 6](../Plan.md).

---

## Debugging

**Hooks, source lines and a debug adapter all exist.** The runtime can stop
before a chosen instruction, step into, over and out of calls, and hand a
debugger every frame's arguments, locals and evaluation stack while the program
is stopped. A debugger may also set breakpoints *while* stopped, and they take
effect on the same run. `rustnet debug` drives it from a terminal;
`rustnet debug --dap` speaks the Debug Adapter Protocol over stdin and stdout,
so VSCode and Rider can attach.

Source-line breakpoints and named locals come from the **portable PDB** the
.NET SDK writes beside the assembly — the same `BSJB` metadata format the
assembly reader already parses, with the debug tables (`Document`,
`MethodDebugInformation`, `LocalScope`, `LocalVariable`) now in the schema.

What remains is stated rather than hidden:

| | |
| --- | --- |
| No PDB, no lines | without one, breakpoints are `Method:offset` and locals are numbered — the command says so rather than offering a syntax that never matches |
| Pause stops at the next instruction of the debugged thread | a reader thread counts the editor's requests and the interpreter asks `Debugger::pause_requested` before each instruction; a `pause` becomes a stop, other requests (`setBreakpoints`, `threads`) are answered without one. A thread blocked in a native call (a socket read, `Thread.Sleep`) pauses when the call returns |
| Steps are by source line | `next`/`stepIn`/`stepOut` continue instruction by instruction until the start of a statement on another line (or the frame is left); inside a method without a PDB (the BCL) a step steps out again. A breakpoint on a method's first instruction -- the first statement of `Main` -- stops there |
| Threads stop one at a time | every thread is debugged: `Adapter::into_shared` gives `Main` a hook and sets `Interpreter::debugger_factory`, which `Interpreter::worker` calls for each thread and pool worker (its own `threadId`, `thread` started/exited events, breakpoints copied when their generation changes). A thread that stops takes the adapter; the **other threads keep running** (`allThreadsStopped: false`), and one that hits a breakpoint meanwhile waits until the first continues. A running thread's `stackTrace` is empty |
| Objects open, nothing runs | `DebugControl::inspect` (an `Inspector` over the heap and the type registry) shows an object's fields (an auto-property by its own name, through its backing field), an array's first 200 elements, a string's text, a struct, a boxed value, an exception's message; bool and char fields read as such. No getter, `ToString` or `DebuggerDisplay` runs, so a computed property is not shown, and a local of type bool or char reads as a number (locals carry no type) |
| No editor extension | the adapter (`rustclr-dap`, transport-free: `Source`/`Sink`) is a stdio DAP server under `rustnet debug --dap`; an embedder can serve it over any stream (Buitenzorg: TCP). Something has to contribute the debug type and launch it |
| `evaluate` takes C# expressions without side effects | a watch, a hover or the debug console parses a C# subset (`rustclr-dap/src/expr.rs`): names (locals, arguments, fields of `this`, statics of the frame's class, constants, type and namespace names), `.member`, `[index]`, calls, unary/binary operators with C# precedence (arithmetic with C# wrapping and shift masks, comparisons, `&&`/`\|\|` short-circuit, bitwise), `?:`, casts and string concatenation. Calls -- getters, `ToString()`, instance and static methods (`Math.Max(by, 9)`, `Program.Twice(3)`), struct methods on a boxed copy, user-defined operators (`a + b` on a struct) -- run nested on the stopped thread through `DebugCommand::Call`, breakpoints off and capped at 20 M instructions; overloads are chosen by argument fit. An exception comes back as the answer's error. Refused: assignment, `++`/`--`, `new`, `typeof`, lambdas. `bool`/`char` locals and arguments show as `true` / `'G'` |
| Debugging is interpreted-only | `rustnet debug` does not enable the JIT: compiled code has no IL offset to stop at, and a program that ran half compiled would hit breakpoints in only half its methods |

A compiler-generated local the PDB does not name is identified by its slot
number rather than given an invented one: `[3]=…` in the terminal, `local3` in
an editor's variables pane.

**The hook costs nothing when nothing is attached.** That is measured rather
than assumed: interleaved best-of-eleven against a build with the hook removed
puts it within noise. It only holds because the poll is marked cold and never
inlined — without those, the same measurement showed **8%** on the most
instruction-dense interpreted workload, because the branch and its registers
were being hoisted into the hot loop.

---

## Device libraries

**`RustNet.Hal` reaches a board, and the board is a module.** GPIO, ADC, PWM,
I2C, SPI, UART, watchdog and delay, over traits in `crates/rustclr-hal`. Which
board is underneath is decided at firmware build time, the way the collector
and the scheduler are chosen — `requirements.md` asks for exactly that, and a
peripheral wired into the interpreter would be the one place it was not
honoured. `rustnet run --board host` installs a simulator, so hardware code is
testable on a desktop.

**No board is an error.** A program that writes a pin on a machine that has
none is not doing something harmless; it is doing something that will not
happen. Every binding throws, naming what was missing and what to do about it.
Only `Board.Name` and `Board.IsPresent` answer without one, because whether
there *is* a board is the one hardware question a program running anywhere is
entitled to ask.

| | |
| --- | --- |
| Only the peripherals listed above are bound | The trait crate also describes I2S, CAN, 1-Wire, RTC, external memory, timed signals and network interfaces. They have no managed bindings yet, so a C# program cannot reach them. Cameras *are* bound — `RustNet.Media.Camera` — on the host simulator and the Maix Go's OV2640 |
| One board per interpreter | A worker thread's interpreter does not carry the board across, so a `Task.Run` that touches a pin throws. The same rule as the debugger and the profiler |
| The simulator is not a chip | Timings are not real, an ADC reads what was written to it, and an I2C bus with nothing attached NACKs. It catches "this program calls a peripheral this board does not have" and it does not catch a race with a sensor's conversion time |

### Storage

**`RustNet.IO.Storage` reads and writes whole files, and that is the shape, not
a subset.** NOR flash clears bits and cannot set them; the only way back is
erasing a whole sector. A `Stream` with `Seek` and partial writes over that
would mean read-erase-write of the surrounding sector on every write — slow,
and a power-loss window over data that was previously fine. Writes append and
the newest record wins; deletes append a tombstone.

| | |
| --- | --- |
| No handles, no seeking, no partial writes | `AppendAllText` reads, concatenates and writes a new record. Right for a log line, wrong for a megabyte |
| The store only grows until it is compacted | A superseded record still occupies its bytes. `Storage.UsedBytes` is what a program watches; compaction is not exposed yet |
| No `FileStream`, no `Path`, no `DirectoryInfo` | Directories are prefixes rather than objects. `CreateDirectory` writes an empty marker so an empty one can still be listed |
| Region 0 only | Application files live in external-memory region 0. A board with no external memory throws rather than writing to RAM that disappears at the next reset |

### Cryptography

**`System.Security.Cryptography` (managed/RustBCL.Security)** has MD5, SHA-1,
SHA-256/384/512 (`HashData`, `Create`, `ComputeHash`, `TransformBlock`),
`HMAC*`, `IncrementalHash`, `Rfc2898DeriveBytes` (PBKDF2),
`RandomNumberGenerator` (the host's `random_bytes`: `ProcessPrng` on Windows,
`/dev/urandom` elsewhere; none = it throws rather than hand out guessable
bytes), `Aes` (CBC/ECB, PKCS7/zeros/none, `CryptoStream`, transforms),
`AesGcm`, `CryptographicOperations`, **`ECDsa` on NIST P-256** (IEEE P1363
`r||s`, RFC 6979 deterministic nonces, import/export of `ECParameters`) and
**`RSA` signature verification** (PKCS#1 v1.5, SHA-1/256/384/512). All in
`rustclr-crypto`, checked against FIPS/RFC vectors (RFC 6979 A.2.5 for P-256;
an RSA signature made by Python's `cryptography`). **The big-integer
arithmetic behind ECDSA and RSA is not constant time** -- fine for verifying
public data and for a host's own keys, wrong for a server signing with a key
an attacker can time. Not there: RSA private operations (signing, decryption,
key generation), PSS, P-384/P-521, ECDH, DSA, ChaCha20-Poly1305, X.509.

**The algorithms are written out rather than depended on**, and checked against
the vectors their specifications publish: FIPS 180-4 for SHA-256 (including the
million-character case that catches a 32-bit length counter), FIPS 197 and
NIST SP 800-38A for AES-CTR, RFC 4231 for HMAC-SHA256. That is a stronger claim
than a dependency gives, and it is why four bare-metal targets build without a
vendoring step.

| | |
| --- | --- |
| No RSA, no elliptic curves | Signature verification needs bignum arithmetic, and a hand-rolled bignum with a side channel is worse than no signature check — it is a check that reports success. Secure boot therefore verifies an HMAC over a key provisioned at flash time, which is a real guarantee with a real limitation |
| No random number generator | Entropy is a property of the hardware. It comes from the board through the HAL, and a board without one says so rather than returning a counter dressed up as randomness |
| AES is counter mode only | No ECB, deliberately: equal blocks encrypt to equal ciphertext, and offering it beside CTR would be offering a foot-gun with the same shape as the safe option |
| A (key, counter) pair must never be reused | Reusing one XORs two plaintexts together and both are recoverable. Nothing here can check that — it does not know what came before — so it is stated rather than implied away |
| Not hardened against physical attack | The AES here is straightforward and table-free. It is not written to resist power analysis by somebody holding the board |
| Keys are 16 or 32 bytes | A key of another length is refused, not padded. A five-byte password stretched into a 128-bit key is a five-byte password |

### The ESP32's second RAM bank

`embedded/esp32-demo` gives the allocator 176 KB of `dram_seg` plus 96 KB
reclaimed from `dram2_seg`. **That second bank is not entirely free**, and the
boundary was inherited from the segment size rather than measured.

It holds for a small program — an M5Stack Tough ran `HelloWorld` from it — and
corrupts once RustBCL has taken its share and a program loads assemblies of its
own. On a Tough that surfaced as an `Image` whose bytes were byte-perfect and
whose stored metadata range had been overwritten between two calls; on a Core2
as `LoadProhibited`. Building with `--features one-bank` leaves the bank alone,
and the same board then reports `bcl tier none - SKIPPED` and keeps running.

So an ESP32 today reads metadata and collects garbage, and cannot execute IL
without a bank that is unsafe under load. Both M5 boards have PSRAM, which
would settle it — except `esp-alloc` documents ESP32 atomics as broken in
PSRAM, and the collector and safepoints are built on atomics.

### Deploying from the tools

`RustNet.Deploy`'s catalog builds and flashes every board this repository has
firmware for, and the Workbench and CodeGen both go through it. What it does
**not** do is put an application on a running device: the reference's tools
deploy over RNDP, a serial protocol, and this runtime's firmware does not
speak it. An application reaches a board by being compiled into the firmware
image and reflashed. `DeviceApp` is how a tool says which one; a build given
none carries the `HelloWorld.dll` beside the firmware crate, and says so.

**Three libraries at most.** `include_bytes!` needs one literal per file and
the list is written out in each firmware's `main.rs`, so a fourth is a change
to the firmware rather than a bigger number — and it is refused at build time
rather than failing to resolve a token on the board.

CodeGen keeps its own copy of the board list for its UI. Two tables drift, and
this one had: its tier thresholds were the pre-device numbers until the M5
boards were added. They are checked against each other by hand today.

### Secure boot and OTA

**The image container is verified with a MAC, not a signature.** The reference
this was ported from uses RSA PKCS#1 v1.5. RSA needs bignum arithmetic, this
workspace has no external dependencies, and a hand-rolled bignum with a timing
side channel is *worse* than no signature check — it is a check that reports
success.

| | |
| --- | --- |
| What it still gives you | Nobody without the key can produce an image the device accepts. A corrupted download, a truncated write, a man-in-the-middle on the update channel and an image built for another chip are all rejected before a byte of payload runs |
| What it does not | The verifying key is also a signing key. Extracting it from any one device lets an attacker sign images for all of them — which is exactly the property public-key cryptography has and this does not. Per-device keys narrow it to one board |
| No rollback protection | A device will accept an *older* correctly-signed image. There is no version counter in the container yet, so a downgrade attack against a fixed vulnerability is possible |
| Confirmation is the new firmware's job | An image can verify perfectly and still be broken. Only the new firmware knows whether it works, so silence for three boots is treated as failure and the old slot comes back |

### Networking

`rustclr-net` — HTTP, Modbus, a small web server — is **`std`-only**, and that
is a fact about its transport rather than an oversight: the sockets are
`std::net`, the timeouts are `std::time`, the server spawns `std::thread`. A
board reaches a network through the HAL's `netif` trait or an AT-command modem
instead. The codec a device actually needs, MQTT, is `rustclr-mqtt` — a
separate crate precisely so it builds bare-metal, and it is transport-free:
packets in, packets out, and the caller moves the bytes.

**`System.Net.Sockets` exists** (`managed/RustBCL.Net`): `Socket`, `TcpClient`,
`TcpListener`, `UdpClient`, `NetworkStream`, `Dns`, `IPAddress`/`IPEndPoint`,
over one host hook, `Host::socket(SocketOp) -> SocketReply`. With `std` it is
`std::net` (a timeout = a non-blocking poll loop; `Available` and `Poll` peek);
an embedder without `std` maps it onto its own stack (Buitenzorg: its TCP/UDP
syscalls). Not there: `SslStream` and X.509 (no TLS), `SocketAsyncEventArgs`,
raw sockets, multicast, `Select` over many sockets. The async methods are
`Task.Run` over the blocking ones.

### Graphics

One RGB565 canvas per interpreter. A 240×240 buffer is 115 KB, which on most
of these boards is the entire heap budget, so a second one would not be a
feature — it would be an out-of-memory.

| | |
| --- | --- |
| One built-in font | 8×8, ASCII only, integer scaling. Non-ASCII draws as a gap rather than a substitute glyph: a device showing `?` where a degree sign belongs is showing a wrong reading |
| No anti-aliasing, no sub-pixel positioning | Text and lines are drawn on whole pixels |
| `Present` needs a board | Drawing does not, which is what lets a UI be tested headlessly. A board with no wired panel accepts the frame and does nothing with it |
| No image decoding | `DrawImage` takes RGB565 the caller already has. There is no PNG or JPEG decoder |

### Logging on a chip with no atomics

`rustclr-diag` shares a logger, which needs mutual exclusion — and **thumbv6m
(Cortex-M0+) and rv32imc have no compare-and-swap at all**, so
`AtomicBool::compare_exchange` does not compile there and `alloc::sync::Arc` is
configured out for the same reason. Without `std` the logger therefore *tries*
its borrow and **drops the record** if the logger is busy, counting what it
dropped.

**Do not log from an interrupt handler on such a chip.** The borrow flag is a
plain cell there, so a handler that preempts a logging main loop can corrupt
it. Queue the record and log it from the main loop.

### Text encodings

**UTF-8 and ASCII, and nothing else.** Every wire format an embedded program
meets — an MQTT payload, an HTTP body, JSON, a sensor's serial protocol — is one
of those two, and .NET's remaining code-page tables are larger than the whole
heap on the boards this targets. ASCII substitutes `?` for what it cannot
encode, matching .NET, so a program that round-trips through it gets the same
answer here as there. Invalid UTF-8 decodes lossily to U+FFFD, as
`Encoding.UTF8` does by default; the strict `throwOnInvalidBytes` form is not
offered rather than being offered and quietly behaving like the lossy one.

---

## The device protocol on a board

`rustnet serve` is a full RNDP endpoint and the host tools talk to it
completely. A **board** is more limited, and differently limited per chip.

| Limitation | Why |
| --- | --- |
| On a **K210**, a program that spends its time inside native calls misses requests | The service is polled from the interpreter's instruction loop, and instructions differ by four orders of magnitude: `add` is nanoseconds, `Display.Present()` is one IL `call` costing tens of milliseconds inside a binding. Whatever arrives meanwhile has to survive in hardware until the next poll, and the K210's UARTHS FIFO is **eight bytes** — less than the nine-byte minimum frame — so a request is *truncated* rather than delayed. Measured on a Maix Go: `HelloWorld` answers every command, `Showcase` answers none, and tightening the poll interval from 4096 instructions to 256 changed nothing, which confirms the FIFO rather than the cadence. The ESP32's FIFO is 128 bytes and an M5Stack answers the same program fine. The K210 fix is interrupt-driven receive into a ring buffer, which is not written |
| `GET_LOGS` shows nothing from a program that never returns | A stored application runs against a `CaptureHost`, which buffers: the board's console belongs to the firmware, and handing it to an application would put two owners on one UART that also carries this protocol. Its output is folded into the log when it *returns*, so a program that loops forever contributes only the firmware's own start/exit events |
| An ESP32 board needs its partition table flashed | The `storage` partition is found by type in the table at `0x8000`, not assumed at an offset. A board flashed without `--partition-table partitions.csv` has no such partition, and says so rather than writing to a guessed address — the failure mode of a wrong flash offset is a firmware that overwrites itself |
| The Raspberry Pi Pico can answer but cannot store applications | Its HAL has a UART and no `extmem` window. `FLASH_APP` and `LIST_APPS` refuse by name; everything else works |
| The Maix Go can answer but has no storage window attached | `K210Board::attach_files` exists and the firmware does not call it. Attaching it means writing the board's SPI flash, which on a development board holds whatever firmware was there before — a decision for whoever owns the board, not a default |
| OTA, the debugger commands and the config store are refused by name | They need a second flash slot, a running-program hook and a settings format. An unimplemented command answering `OK` would make the Workbench show a feature that is not there |
| Opening a serial port resets a K210 booted into SRAM | `kflash -s` leaves the image in RAM only, and the FTDI bridge asserts DTR when the port opens whatever the host asks for. `SerialTransport` now clears both lines *before* opening, which is necessary but on this bridge not sufficient — so the C# client still cannot reach a Maix Go running an SRAM image |

## Cameras

`RustNet.Media.Camera` reaches an image sensor through `Board::camera()`. Two
boards implement it: the host simulator's colour-bar test sensor, and the Maix
Go's OV2640 over the K210's DVP block.

| Limitation | Why |
| --- | --- |
| A board without a sensor throws rather than returning a blank frame | Every pixel black is a *plausible* frame — a covered lens looks like that — so a bring-up check would pass on hardware with no sensor attached. `Board::camera` defaults to `NotSupported` and the binding says which board |
| The OV2640's geometry must be a multiple of 8 | The sensor's output scaler stores both sizes divided by four, and the DVP transfers eight pixels a burst. A size it cannot express would be silently truncated into a frame of the wrong stride, so it is refused with the reason |
| A capture and a display blit cannot overlap on the K210 | The eight DVP data pads are the eight the panel is driven through; whichever was routed last owns them. `capture` takes them and gives them back, so a program can capture then `Present` — but not stream both |
| A 320x240 capture needs 300 KB live at its peak | The DVP's destination buffer, and the managed `byte[]` built from it. On a Maix Go with a full BCL, eight assemblies and a 150 KB canvas, that does not fit in the 3 MB heap — `Samples/Kiosk` reaches exactly this |
| No exposure, gain, white balance or frame rate control | The bring-up tables set the sensor once. The registers exist; nothing is bound to them |

## Profiling

**`rustnet profile` samples; it does not instrument.** Every 512 IL
instructions the interpreter reads the clock, and when a sampling period has
passed it walks its own frame stack and charges the *measured* elapsed time to
what it finds. Calls are counted exactly; time is sampled.

What that buys is stated in `docs/cli.md`. What it costs:

| | |
| --- | --- |
| Wall clock, not CPU time | time blocked in a `Task.Delay`, a `Join` or a lock is charged to the method that waited. Right for "why is this slow", wrong for "what is burning the processor" |
| One thread | a thread the program starts gets its own interpreter and no profiler; its time and its allocations go unattributed, so on a threaded program the per-type table sums to less than the heap totals beside it |
| Compiled code is invisible | a compiled method executes no IL, so `rustnet profile` interprets everything unless `--jit` is given. With `--jit` a compiled method's time lands on the interpreted frame that called it and its allocations on nothing — the command says so on stderr rather than printing it quietly |
| A profile is not a benchmark | interpreting changes the absolute numbers. Use `run --stats` for speed and this for shape |
| No call graph | self and inclusive time per method, not caller/callee edges. A tree needs every sampled stack kept rather than folded into per-method counters |
| No line-level attribution | the frame knows its method, and the sample is charged there. Charging an IL offset would need the PDB the debugger reads, and a sample lands between instructions rather than on one |
| Resolution is the host clock | `Host::monotonic_nanos` on a desktop is `Instant`; a board that has only milliseconds gets milliseconds, and a run shorter than one period reports no samples rather than a made-up distribution |

**The hook costs nothing when nothing is attached.** One `Option::is_some` per
instruction, the same shape as the debugger's. Measured rather than assumed:
interleaved best-of-nine against a build with the check removed puts `fields`
— the most instruction-dense workload — at 2,478.8 ms against 2,480.3 ms
median, and `fib` at 446.3 against 433.4. Both within the run-to-run spread.

**A program's own diagnostics come from the same counters.**
`GC.GetTotalAllocatedBytes`, `GC.GetTotalMemory` and `GC.CollectionCount` read
the heap the profiler reads, so a program cannot disagree with its own profile.
Two consequences worth naming: `GC.GetAllocatedBytesForCurrentThread()` returns
the **process** total, because there is one heap and no per-thread allocation
context; and `GC.CollectionCount` ignores its generation argument, because the
default collector is not generational and `GC.MaxGeneration` returns 0.

---

## CodeGen

**Format Code** is a brace-depth reindenter, not a C# formatter. It fixes
indentation and trailing whitespace; it does not wrap lines, sort usings or
normalise spacing. Anything more needs Roslyn.

**Chat streaming** is not incremental for Claude. The tool loop needs a complete
message before it can run a tool, so the panel shows a working indicator rather
than partial text.

**Image attachments** are passed as file paths, not inlined bitmaps. Jack's
tools read from disk.

**Mobile templates** produce touch-first Avalonia layouts that run on the
desktop. Deploying to Android or iOS needs the Avalonia mobile heads added to
the project — the template says so.

---

## Real-world libraries: Akka.NET and Orleans (Milestone 8.6)

Neither runs yet. Both are in `tests/fixtures/Akka` and
`tests/fixtures/Orleans`, unmodified, with output that `dotnet` prints
deterministically — so the day either runs, the check is a diff.

What the attempt fixed on the way, each with a Conformance check:

- **NuGet package assemblies load.** The loader used to skip any reference
  named `System*` or `Microsoft.*`, to keep a self-contained publish from
  supplying a second `System.Object`. That also skipped
  `Microsoft.Extensions.Hosting`, `Microsoft.Extensions.ObjectPool` and
  `System.Configuration.ConfigurationManager` — packages, copied into `bin/`,
  that RustBCL does not and should not provide. The program's `.deps.json`
  now says which assemblies came from a package; those load, and a
  `runtimepack.*` file never does. With no `.deps.json`, the name rule stands.
- **`ArgumentNullException.ThrowIfNull`, `ArgumentException.ThrowIfNullOrEmpty`
  and `ThrowIfNullOrWhiteSpace`**, which library code calls on every argument.
- **`System.Collections.Immutable`**, the whole public API — see the next
  section. Getting it right found seven runtime bugs, each of which had been
  a wrong answer rather than an error, and each now has a check in
  `tests/fixtures/Conformance/RuntimeGapChecks.cs`:
  - a collection whose public `GetEnumerator` returns a struct — the usual
    .NET shape — read as **empty** to native LINQ, `string.Join` and
    `new List<T>(collection)`;
  - a field of a struct held in a box, reached through `this`, threw
    `NullReferenceException` before anything had written it;
  - a constant `ReadOnlySpan<int>` (`[1, 2, 3]`, and `params` spans) was read
    at `char`'s two bytes, so it had six elements: `1,0,2,0,3,0`;
  - `Cache<T>.Empty` named inside a generic *method* bound to a construction
    with no real `T`, whose `T[]` held `object` — so ints stored in it came
    back as nothing;
  - `x as T[]` in a generic method accepted any array at all;
  - `new ArgumentNullException("key").Message` read `key`, and
    `(message, paramName)` lost the parameter;
  - `IndexOutOfRangeException`'s message was not .NET's.

Where each stops, and what stands behind that:

| | stops at | what is missing behind it |
| --- | --- | --- |
| Akka.NET 1.5.75 | `ActorSystemImpl..ctor` → `ConfigurationFactory.Default`: `Assembly.GetManifestResourceStream`, reading the `reference.conf` embedded in `Akka.dll` | Past `ActorSystemSetup..cctor` now that `System.Collections.Immutable` exists — no reference to it is unresolved. `rustnet verify Akka.dll` names **246** unresolved references and **251** missing natives: manifest resources, `System.Linq.Expressions` (`Props.Create(() => new Actor())` takes an expression tree and reads its constructor), `LinkedList<T>`, `SortedSet<T>`, `SortedDictionary<,>`, `ConditionalWeakTable<,>`, `TaskScheduler`, `Threading.Timer`, `ArrayPool<T>`, sockets, X.509. (`TextReader`/`Stream` have existed since Milestone 8.7, in `managed/RustBCL.IO`.) |
| Orleans 9 (in-process silo) | `HostBuilder.Build`: `new DiagnosticListener(...)` | `UseOrleans` and `ConfigureLogging` now run. Behind `Build` is the `Microsoft.Extensions.DependencyInjection` container — constructor discovery by reflection over open generics — then Options, Configuration (environment, command line, JSON), and a console logger, which needs `Console.Out` as a `TextWriter`. `verify` names 308 unresolved references in `Orleans.Core` and 200 in `Orleans.Runtime`. |

The 109 "IL verification failed" lines `verify` prints for Akka's
dependencies are consequences, not separate problems: each is a branch
merging two stack depths because a call in between names a member that did
not resolve — `_reader?.Dispose()` over a `TextReader` that does not exist —
so its stack effect is unknown.

Running either is the surface above, built out; it is not a runtime feature
that is missing.

## Roslyn compiles C# on RustCLR

`Microsoft.CodeAnalysis.CSharp` 4.12, unmodified, parses, binds, emits and
the program `Assembly.Load(byte[])`s and runs the result: a `CSharpCompilation`
with `System.Runtime` and `System.Console` reference assemblies turns a
summing loop into a 2,560-byte DLL **identical byte for byte to the one .NET's
own Roslyn writes**, apart from the timestamp and the MVID. About 13 s on the
host (186 M IL instructions before the span search below; the interpreter, no
JIT); System.Reflection.Metadata 9 is loaded from the program's `.deps.json`.

The default (parallel) build works too, about as fast on the host. It used
to hang, for three reasons, each with a check in
`tests/fixtures/Conformance/SafePointChecks.cs`:

- **The interpreter polled for a collection only at `ret`, `newobj` and
  `newarr`.** A loop that only waits -- `while (Volatile.Read(ref f) == 0)`,
  arithmetic and a native call -- reached none of them, so a thread spinning
  for another stopped that thread's collection for good. Backward branches
  poll now (one relaxed load), fused compare-and-branch runs included.
- **A `Task.Wait` loop published every root on each yield** (`blocking`
  walks every frame and every static under the statics lock). The worker it
  waited for queued on that lock behind it. Short waits now poll the safe
  point and yield (`Interpreter::yield_briefly`); `Thread.Yield`, which
  `SpinWait` needs and which was missing, does the same.
- **Compiled code (x86-64) did not park at its back-edge poll** unless the
  method held a reference: the helper had no context to park through. A
  method with a loop or a call now always gets one, and a loop whose back-edge
  has a non-empty evaluation stack -- where a poll cannot describe the frame --
  is no longer compiled.

What it took, each with a check in
`tests/fixtures/Conformance/CompilerGapChecks.cs`:

- **`EqualityComparer<T>.Default` called `Equals(object)`** where the type
  implements `IEquatable<T>` -- also explicitly, and on a struct nested in a
  generic class; Roslyn's keys throw from `Equals(object)`.
- **A generic struct constructed in place** (`ldloca; call Seg<int>::.ctor`)
  did not know its `T`: its `new T[n]` made an `object[]`, and ints stored in
  it were lost (Roslyn's `SegmentedArray<T>`, so every `SegmentedDictionary`
  lost keys). The frame now takes `T` from the construction the call names.
- `Unsafe.ReadUnaligned` / `WriteUnaligned` through a `ref byte` (BlobBuilder),
  `MemoryMarshal.AsBytes`, `string.GetPinnableReference` (`fixed (char* p = s)`),
  pointers that round-trip through `nint` (`RawPtr::to_number`).
- `IndexOf` / `LastIndexOf` / `Contains` / `Count` of one byte or char in a
  span over a byte or char array or a string scan the storage directly --
  turning a megabyte metadata heap into values per call was 45 % of a compile.
- New: `SpinWait`, `LazyInitializer`, `StrongBox<T>`, `System.Tuple`,
  `ResourceManager` (lookups answer null, so SR classes show their keys),
  `ParallelOptions`, `Func`/`Action` up to 16 arguments, the
  `System.Reflection` attribute enums, `ImmutableCollectionsMarshal`,
  `Guid.TryWriteBytes`, `SelectMany` with a result selector, Unicode
  categories, `StringBuilder.GetChunks`, `Assembly.Load(byte[])`,
  `Assembly.EntryPoint`, `CompareTo` of the unsigned and narrow integers.
- `GCHandle.AddrOfPinnedObject` of an array of primitives or a string is the
  pointer `fixed` gives (`MetadataReference.CreateFromImage` pins the image).

## `System.Collections.Immutable`

Written in C# (`crates/rustclr-bcl/managed/RustBCL.Immutable`) under the real
type names, embedded in RustBCL, and loaded only when a program names one of
its types — as `RustBCL.Concurrent` is. Its public surface was compared with
.NET's by reflection, member for member, and matches: every type, member and
signature `System.Collections.Immutable.dll` exposes in
`System.Collections.Immutable` and `System.Linq.ImmutableArrayExtensions`.
The trees are .NET's shapes — an AVL tree by position for `ImmutableList`,
one keyed by hash code with a bucket per code for the hashed collections, two
stacks for the queue — so what a program can observe matches, order included.
`Sort` is .NET's introsort step for step, because it is unstable and which
way two equal items land is something a program prints.

What differs, and why:

| | .NET | RustCLR | why |
| --- | --- | --- | --- |
| Two keys whose **hash codes are equal** | a bucket's second item is the root of an inner tree, which `Remove` reorders | the bucket keeps insertion order | only collisions show it; matching it would mean porting a second tree for an order no program should depend on |
| `IReadOnlySet<T>` | implemented by `ImmutableHashSet` and `ImmutableSortedSet` | not implemented | RustBCL has no `IReadOnlySet<T>` for them to implement |
| non-generic `ICollection`, `IList`, `IDictionary` | implemented | not implemented | not yet needed: no library tried so far reaches an immutable collection through them, and on an immutable collection every mutating member of each throws. RustBCL has no `System.Collections.IDictionary` to implement at all |
| `IStructuralEquatable`, `IStructuralComparable` on `ImmutableArray` | implemented | not implemented | no caller found |
| a builder's version check | an enumerator over a builder that changes throws | the enumerator walks the version it started on | the builders here wrap the immutable value rather than mutate a tree in place, so there is nothing to invalidate |
| `ImmutableArray<T>.Builder.GetEnumerator` | walks the live buffer | walks a copy | same reason |

The hashed collections order by the key's hash, so their order is .NET's
exactly when the hashes are: `int`, `long`, `double`, `bool`, `char` and a
type's own `GetHashCode` all hash as .NET does (`EqualityComparer<T>.Default`
was fixed to, which it had not). A `string`'s hash is *randomised per
process* on .NET, so a string-keyed `ImmutableDictionary` has no order two
runs of `dotnet` agree on either.

## Cultures: 48 of them, and the invariant one first

`CurrentCulture` is the invariant culture until a program sets another; .NET takes the
machine's. `new CultureInfo("id-ID")` has .NET's own formats and names for the 48 cultures
in `crates/rustclr-bcl/src/cultures.txt`. Another name gets the data of its language
(`de-LU` reads as `de-DE`) or the invariant data. There is one calendar, the Gregorian, so
`th-TH` and `ar-SA` are not in the table. `CurrentCulture` belongs to the process, not to a
thread. `TimeSpan` formats, casing and comparison do not depend on the culture. Boards are
built without the `cultures` feature and have the invariant culture only.

## Sockets and cryptography are features

`System.Net.Sockets` and `System.Security.Cryptography` are the `sockets` and `crypto`
features of `rustclr-bcl`, on by default and on in the board firmware. A build with
`default-features = false` that leaves them out (the browser runtime of Rustzor, where they
are 18 KB and 65 KB of a download) binds neither: a program that names `Socket` or `SHA256`
there stops with a missing method, as for any member RustBCL does not have.

## `System.ComponentModel.DataAnnotations` validates

`RustBCL.Annotations` (C#) has the validation attributes, `ValidationContext`,
`Validator` and the display attributes, with .NET's messages; `TryValidateObject` gives the
answers .NET gives, `IValidatableObject` included.

## String comparison is ordinal

`string.Compare`, `CompareTo`, `Comparer<string>.Default` and an `OrderBy` on
strings order by UTF-16 code unit — ordinal — everywhere. .NET orders by the
current culture, which sorts `"a"` before `"B"`; ordinal puts `"B"` (66)
first. A program that sorts mixed-case strings with the default comparer
prints a different order here. Passing `StringComparer.Ordinal` (or
`StringComparison.Ordinal`) gives the same answer on both, and is what
culture-independent code should do anyway.

Culture comparison is not a small addition: it is the Unicode Collation
Algorithm with a culture's tailoring, which .NET takes from ICU. RustBCL has
no ICU and no collation tables, and a board has no room for them.

`string.CompareOrdinal` returns the sign of the difference (`-1`, `0`, `1`);
.NET returns the difference of the first unequal code units (`31` for `"a"`
against `"B"`). Code that tests `< 0` or `> 0`, which is what the contract
promises, sees no difference.

## `Console.Error` and `Console.Out`

There is no `TextWriter` in RustBCL. `Console.WriteLine` and `Console.Write`
are bound directly; `Console.Out` and `Console.Error` as objects are not, so
a program that writes to `Console.Error` — or hands `Console.Out` to
something — is not served. Library loggers reach for exactly that, which is
one of the things behind Orleans' console logger above.

## Intrinsics

A Rust native may stand in for a method that has an IL body
(`crates/rustclr-bcl/src/intrinsics.rs`). Only two do — a channel ring's
`PopFront` and `PushBack` — because only they measured as paying
(`docs/benchmarks.md`). Each declines any shape it was not written for (a
ring that must grow, a ring of structs) and the IL runs. They are skipped by
the profiler and the debugger, which see the call as a native one, and
`rustnet run --no-intrinsics` (or `RUSTCLR_INTRINSICS=0`) runs the IL instead.
Compiled code that calls such a method runs its IL, which agrees by test.

## .NET 11 and C# 15

`tests/fixtures/Net11` is the one fixture that targets `net11.0` — on purpose,
because nothing below compiles for `net10.0`. It is built with
`runtime-async=on` and prints the same bytes on `dotnet` and RustCLR, in every
mode Conformance is run in, GC stress included.

### Runtime async

With `<Features>runtime-async=on</Features>` Roslyn emits an `async` method
as a *runtime-async* method: `MethodImpl` flag `0x2000`, no state machine,
IL that returns the task's *result*, and every `await` compiled to
`AsyncHelpers.Await(task)`. The runtime, not generated code, suspends the
method. RustCLR does it in `crates/rustclr-core/src/interp/runtime_async.rs`:
the interpreter frame itself — arguments, locals, evaluation stack, program
counter — is moved off the frame stack into a heap cell, queued as the awaited
task's continuation, and pushed back onto whichever thread's stack completes
that task. The caller receives a pending `Task` built on first suspension;
a method that never suspends returns a completed one. Exceptions,
`try`/`finally` and filters across an `await`, `await` in `catch` and
`finally`, `ValueTask`, generic and recursive async methods, async lambdas
and local functions all run.

What differs, and why:

| | .NET | RustCLR | why |
| --- | --- | --- | --- |
| awaiting a **custom awaiter** (`UnsafeAwaitAwaiter<T>` on a type that is not a task) | runs | refused with an error naming the awaiter type | RustBCL's awaiters *are* their tasks; a user awaiter would need its `OnCompleted` driven by the runtime, which is not written |
| a runtime-async method in compiled code | the JIT compiles it | always interpreted | only the interpreter can suspend a frame; the code generator declines these methods by name |
| `Task.Yield()` | posts the rest of the method to the scheduler | an already-completed task, so the method carries on without suspending | RustBCL's `Task.Yield` has always been that, for state-machine `async` too; a program that yields to let other work run sees it run later than on .NET, never wrongly |
| the stack trace of an exception thrown after a resumption | includes the async callers | ends at the resumed method | the callers are not on the resumed thread's stack, and no async-stack reconstruction is kept |

A `net11.0` program's `<Main>` calls `AsyncHelpers.HandleAsyncEntryPoint`
even without runtime async; that is bound too.

### C# 15

Unions (`union Pet(Cat, Dog)`: a struct with `[Union]`, `IUnion` and a
`Value` the patterns test), labeled `break`/`continue`, and collection
expression arguments (`[with(comparer), ...]`) need nothing from a runtime
beyond what C# 14 did, and run. `IUnion`, `UnionAttribute`,
`IsClosedTypeAttribute` and `SwitchExpressionException` are defined in
`RustBCL.Core` under their real names.

### Library additions that are in

`Enumerable.FullJoin`; the tuple-returning overloads of `Join`, `LeftJoin`
and `RightJoin`; `GroupJoin` returning `IGrouping`; `Random.NextInteger<T>`
and `NextBinaryFloat<T>` (ported from dotnet/runtime, so a seeded `Random`
gives .NET's numbers — fixing this exposed that the existing `NextInt64` did
not, and now does); integer `Log10`; `DivisionRounding` with
`IBinaryInteger<T>.Divide`, `Remainder` and `DivRem`; `string` and `char`
`ToUpperOrdinal`/`ToLowerOrdinal`; `char.Equals(char, StringComparison)`; the
`char`-with-`StringComparison` and `Rune` overloads of `string`'s searches,
`Replace` and `Trim`; `RuntimeFeature.IsMultithreadingSupported` (false on a
board).

`System.Text.Rune` itself was missing from RustCLR and is now a C# struct in
`RustBCL.Core`. Its category questions (`IsLetter`, `IsDigit`, ...) and
invariant casing answer through `char` inside the Basic Multilingual Plane
and throw `NotSupportedException` outside it, because RustBCL has no Unicode
category table for the supplementary planes; `IsWhiteSpace` and
`IsControl` are exact everywhere. `string.EnumerateRunes`,
`StringBuilder`'s `Rune` methods and `string.Split(Rune, ...)` are not bound.

### Static abstract members and generic math

The `DivisionRounding` methods exist only on `IBinaryInteger<T>`, which a
program reaches through a type parameter, so landing them meant landing
*static abstract interface members* (C# 11), which had never worked:
`constrained. T call I::M` now dispatches to `T`'s implementation —
explicit, by name and shape, or the interface's own `static virtual` body.

The framework's generic-math interfaces (`INumber<T>`, `INumberBase<T>`,
`IBinaryInteger<T>` and the operator interfaces) are not defined in RustBCL.
A call through one, with `T` a primitive, goes to
`crates/rustclr-bcl/src/generic_math.rs`: the operators (checked ones
included), `Zero`/`One`/`MinValue`/`MaxValue` and the other constants,
`Abs`, `Sign`, `Max`, `Min`, `Clamp`, the `Is*` predicates, `Log2`, the bit
counts, `DivRem`, and `CreateChecked`/`CreateSaturating`/`CreateTruncating`.
With `T` a program's own type, it goes to that type's static method of the
same name and arity. A member not listed (`Parse`, `TryParse`, `Pow`,
`Sqrt` through the interface, ...) still fails as "could not resolve token",
and `decimal`, `Half`, `Int128` and `BigInteger` are not covered.

### Off on a board

All of the bindings above sit behind RustBCL's `net11` cargo feature, which
is on by default and off on every firmware: together they are about 45 KB of
code, and only the full binding tier installs them, which no board's RAM
holds — the largest, the Meadow F7, has 512 KB of SRAM against the 730,000
bytes the full tier needs. On a board a runtime-async method fails naming `AsyncHelpers.Await`,
and a call through `INumber<T>` fails as "could not resolve token".

### Not in

Decimal32/64/128, `BFloat16`, Zstandard compression, the new `Process`
APIs, the cryptography additions, the new hardware intrinsics, `System.Text.Json`
union support, the `Microsoft.Extensions.*` libraries the shared framework
now carries, `ReadOnlyMemoryStream`/`WritableMemoryStream`/`StringStream`,
`EqualityComparer<T>.Create(keySelector)`, `BitArray.PopCount` and the
`TryParsePartial` methods. None is refused silently: each fails naming the
member.

### Two older gaps the fixture found, fixed

A tuple printed as its type name (`System.ValueTuple`2`); it now prints
`(1, 2)`. Framework generics are erased, so an element whose *type* the tuple
would need to know — a `bool` or `char` in a tuple literal — prints as its
number (`(1, 99)` for `(true, 'c')`); tuples a native builds with known types
print correctly. `StringBuilder.Append(ulong)` above `long.MaxValue` printed
a negative number; it does not now. `List<T>.Capacity` still reports `Count`:
capacity is not modelled.

## How to find out for yourself

```bash
rustnet capabilities              # what the runtime implements
rustnet verify <assembly>         # what your program would hit
```

`verify` is the honest answer for any specific program: it names every framework
member referenced but not implemented, before you run anything.

For the advanced language and framework features specifically — async/await,
`Span<T>`, primary constructors, collection expressions, source generators,
threading — [advanced-features.md](advanced-features.md) has a feature-by-feature
matrix, each row produced by running a probe on both runtimes and comparing.
[Bahasa Indonesia](id/fitur-lanjutan.md).

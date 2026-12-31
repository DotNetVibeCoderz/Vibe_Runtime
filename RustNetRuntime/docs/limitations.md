# Limitations

What RustCLR does not do yet, and why. Being straight about this is more useful
than a feature list — and `rustnet capabilities` prints the same information
from the runtime itself, so it cannot drift from the code.

---

## Generic type arguments are known

**A user generic type gets one runtime type per closed construction.**
`Cell<int>` and `Cell<string>` are two types. They share one body — generics
share code for *execution*, and one compiled method serves every argument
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

**A framework generic has one implementation and remembers its arguments.**
Every native binding is keyed by its declaring type's name, so a `List<int>`
runs the methods of `` List`1 ``, and nothing in the collections needs `T` for
that: their storage holds runtime *values*, and a value already carries its own
shape. The object still says what it was made as — `list.GetType()`,
`x is List<int>`, `x is IEnumerable<string>`, a cast, the key of a
`Dictionary<Type, …>` — and what comes out of it is typed by that:
`((IList)days)[0]` is a boxed `Day`, and `(true, 'c')` prints as `(True, c)`
(`GenericArgumentChecks.cs`, `PrintedChecks.cs`).

**`x is IEnumerable<Fruit>` answers what .NET answers.** A class that is a
`List<string>`, an `IEquatable<A>` and an `IEquatable<B>` is asked about each
with its arguments, covariance and contravariance included; an `int[]` is an
`IList<int>` and no `IEnumerable<object>`, and neither is a `Dictionary`, whose
pairs are structs. An `object[]` a native made in place of a `T[]` still passes
for any: a cast that .NET allows must not fail because of who made the array.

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
and LINQ are implemented natively, and sharing code costs them nothing, because their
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
| The element type of an array of framework generics | `new List<int>[2].GetType()` prints `` List`1[] ``, and `new int?[2].GetType()` `` Nullable`1[] `` |
| The class behind an interface | `ToLookup(…).GetType()` names another internal class than .NET's; its arguments and interfaces are the same |
| `GetGenericArguments()` on an **open framework** definition | The right number of parameters, `IsGenericParameter` true, but their names are not known: `typeof(Func<>).ToString()` has no `[TResult]`. A type of the program answers in full |

`MakeGenericType` **works.** It calls the same loader path a `TypeSpec` does and
shares its cache, so `typeof(Cell<>).MakeGenericType(typeof(int))` is the
identical instance as `typeof(Cell<int>)` — reference equality on types stays
reliable, and an object made from a type built at run time runs its methods
normally. `IsGenericType`, `IsGenericTypeDefinition`,
`ContainsGenericParameters` and `GetGenericTypeDefinition` answer alongside it.
The wrong-arity, already-closed and not-generic cases throw what .NET throws.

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

## LINQ: what still differs

**LINQ is lazy**, as on .NET: an operator writes down what it was asked, and
elements are pulled one at a time when the result is read
(`crates/rustclr-bcl/src/sequence.rs`). Some 250 cases that print every call an
operator makes, to `MoveNext`, `Dispose`, a predicate or a selector, give the
same lines in the same order on both runtimes (`SequenceChecks.cs`).

What is left:

| | |
| --- | --- |
| Type names | `query.GetType()` answers ``Enumerable+Sequence`1`` for every operator, where .NET has a class for each |
| A list changed during `foreach` | Adding or removing throws "Collection was modified", as on .NET. Replacing an element (`list[0] = x`) or sorting does not: a list's enumerator remembers how many elements there were, not a version |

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

A thread costs about 0.1 MB when it starts and half a megabyte once it has
worked for a while in a large program: what is known about types and methods is
shared, and what a thread remembers for itself covers the methods it ran. (It
was 9 MB, in tables as long as the program has methods.)

A program that never starts a second thread takes no lock at all: the heap
starts *alone*, and becomes shared the moment something clones the handle to it
— a thread, a timer, a pool worker — which only the thread that owns it can do.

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

**The pool has one worker per CPU** (`DOTNET_PROCESSOR_COUNT` changes the
number, as on .NET) and starts another only when every worker waits and
something is queued or due, up to eight per CPU and at least 16. The extra ones
leave after three seconds without a job. .NET adds threads sooner, by watching
how fast work completes, so `ThreadPool.SetMinThreads` is recorded here and
has no effect. A worker costs memory of its own: its copy of what the program
loaded while it ran, its caches and its compiled code, 5 to 8 MB in the
conformance program. `ThreadPool.PendingWorkItemCount` and
`CompletedWorkItemCount` are always 0.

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
a program that uses none of them pays nothing for it. `ManualResetEventSlim`,
`CountdownEvent`, `Barrier`, `ReaderWriterLockSlim` and `PeriodicTimer` come the
same way, from `RustBCL.Extras`.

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

**What happens:** a method that has been called often enough, or whose body
loops, is compiled to machine code. One code generator serves x86-64, AArch64
and RISC-V (RV64): everything above the instruction encodings is shared
(`crates/rustclr-jit/src/translate.rs`), so the three compile the same methods.
`JitTier` is the tier for the machine the runtime was built for. On RISC-V that
depends on the target's `d` feature: with it `double` arithmetic is done by the
floating-point unit, and without it (`riscv64imac`) by calls to helpers.

**It takes almost every method there is.** Over the Conformance fixture, two
applications and the 26 assemblies of Avalonia and SkiaSharp, 34,811 methods
compile and none is declined. What it still declines:

| | |
| --- | --- |
| A runtime-async method | it parks its frame until a task completes, and only the interpreter can suspend a frame |
| `jmp`, `arglist`, `mkrefany`, `refanyval`, `refanytype` | C# does not emit them |
| A method that would mostly ask the interpreter | policy, not ability: see *The policy* below. `--jit-threshold 0` compiles these too |

A declined method runs exactly as it did before.

**Compiled does not mean every instruction is machine code.** A method is worth
compiling for its loops, arithmetic, arrays and fields, and should not be
interpreted from end to end because one line of it builds a string. So an
instruction the code generator has no code for is handed to the interpreter,
which runs *that instruction* in a frame lent to the compiled method and gives
the result back:

| Machine code | The interpreter, one instruction at a time |
| --- | --- |
| arithmetic, comparison, conversion on every integer type, `float` and `double` | calls into the framework (`List<T>`, `string`, `Console`), except those on the left |
| branches, `switch`, locals, arguments, `ref` locals and parameters | string literals the first time, `ldtoken`, `ldftn`, delegates |
| array elements of every type, `ldelema`, `new T[n]` | multi-dimensional arrays |
| fields of objects and structs, statics, `newobj` | values it cannot hold: `Span<T>`, `Nullable<T>`, framework structs, `decimal` |
| casts, `box`, `unbox.any` | whatever depends on a generic method's own type argument |
| calls between compiled methods: static, instance, virtual, interface | `throw`; exception filters |
| `Math.Max`/`Min` on integers, `Math.Abs`, `string.Length`, `s[i]` | |

`rustnet jit <assembly>` prints the decision for every method, and under each
one marked `JIT+` the instructions the interpreter runs for it.

```bash
rustnet jit <assembly>                  # what compiles, and what is asked for
rustnet jit <assembly> --arch arm64     # the same for another machine
rustnet jit <assembly> --code out.bin   # write the code, for a disassembler
rustnet run --no-jit …                  # interpret everything
rustnet run --no-inline …               # compile, but splice nothing
rustnet run --jit-threshold 0 …         # compile everything on its first call
rustnet run --loop-threshold 1 …        # take every loop over at its first turn
rustnet run --jit-arch riscv64 …        # another machine's code, emulated
                                        # (a build with --features emulate);
                                        # riscv64-soft is one without an FPU
```

All of them must print the same bytes. The Conformance fixture is run in a
dozen of those combinations.

**The policy.** A call to the interpreter costs about what the interpreter
spends on the instruction, plus the crossing. A method made mostly of such calls
gains nothing, so after compiling, the tier compares the instructions that are
the method's own (weighted by loop depth) with those it asks for, and drops the
method when it asks for more. A one-field getter is also left to the
interpreter when the interpreter calls it, because entering compiled code costs
more than the getter; a compiled caller inlines it.

### How it stays right

**Kinds are inferred, never guessed.** IL's `add` is `add` whatever it adds. A
pass follows the evaluation stack through the method and records what every slot
holds: a 32- or 64-bit integer, a native integer, `float`, `double`, a
reference, an array, a managed pointer, a struct, or something compiled code
cannot hold. Where paths meet with different kinds, each is converted to what
both can be read as before the jump. A stream it cannot follow declines the
method.

**An `int` lives sign-extended in a 64-bit register**, so arithmetic on `int`s
is narrowed back to 32 bits, shift counts are taken modulo 32 or 64, and
unsigned division, shifts and conversions zero-extend first. A zero divisor
raises `DivideByZeroException`, `MinValue / -1` `OverflowException`, and
floating point to integer saturates as .NET has done since .NET 9. A `float`
result is rounded to single precision after every operation.

**Arrays are a data pointer and a length.** `a[i]` is a bounds check and a
scaled load. The collector never moves an object, so the pointer stays good for
as long as the array is reachable, and safe points keep it reachable.

**A field of a heap object is reached by a helper call, never an inline load.**
The heap keeps values in a Rust enum whose layout the language does not promise.
Emitting code that read it would fail as a wrong number the day a compiler
reordered the variants; a call costs more and cannot be wrong that way. The
declared kind is *checked*, so a reference cannot be stored as a number and
escape the collector.

**Objects that never escape stop existing.** When an object provably never
leaves the method that made it, each field becomes a local. The proof is narrow
on purpose: `newobj` outside any loop, a constructor that only chains to
`Object`'s, scalar fields, one local, and no use but `ldfld`, `stfld` and `dup`.

**Virtual calls.** When the loaded types leave one possible override, the call
goes straight to it; otherwise the receiver's type picks the one to call. Either
is an assumption, since `Assembly.Load` can bring in another override
later: loading such a type withdraws the code that relied on it, also while that
code is running.

**Safe points.** A compiled method polls at every loop back-edge, for another
thread's collection and for its own allocation pressure. Its declared references
are described by offsets fixed at compile time; the rest of the frame is scanned
conservatively, so an integer that happens to look like a handle can keep an
object alive one collection longer. A loop's memory is flat rather than
proportional to its trip count, and a test fails if it is not.

**Exceptions.** Compiled code raises by leaving the exception in its context and
returning, and every caller looks. A `try` therefore costs nothing until
something is raised. `catch`, `finally`, `fault`, filters and `rethrow` run in
the order .NET runs them, including a `finally` that itself contains a `try`,
and filters that run before the `finally` blocks below them.

**The machine stack.** Compiled calls use it, so the runtime counts the bytes
they occupy and stops at a budget: 16 MiB below each entry from the interpreter,
or what `rustclr_jit::set_stack_budget(bytes)` says (Buitenzorg: 1 MiB). Past it
the code raises `StackOverflowException` rather than running off the end.

**Code memory is write-xor-execute.** A page is filled while writable, and then
made executable; it is never both. Where executable mappings are forbidden,
everything is interpreted.

### What differs from interpreted code

- **`rustnet profile`** interprets unless `--jit` is given, because compiled
  code executes no IL to sample.
- **`rustnet debug`** never compiles: there is no IL offset to stop at.
- **Stack traces do not differ**: `Exception.StackTrace` lists compiled calls,
  and those spliced into their callers, as it does interpreted ones. What is not
  .NET's is the parameter names of the framework's native methods, which have
  none here, and its private helpers (`System.Number.ThrowFormatException`).

A method that loops compiles before its first call. One that would mostly ask
the interpreter is left to it, but not its loops: after 1,024 turns
(`--loop-threshold`) the method is compiled from that loop on, and goes on in
the frame it has. That is not done inside a `catch` or `finally`, nor while a
debugger, a profiler or an instruction budget is attached.

### What it is worth

The same assembly, wall clock including process start (about 80 ms), best of
three on Windows x64:

| Workload | interpreted | compiled |
| --- | ---: | ---: |
| `arrays` -- an `int[]` passed in and walked | 11,981 ms | 199 ms |
| `sort` -- quicksort over 200k ints | 1,634 ms | 114 ms |
| `kernels` -- integer arithmetic in helpers that loop | 1,268 ms | 149 ms |
| `virtual` -- 2M calls through a base reference | 1,071 ms | 140 ms |
| `fields` -- 3M field reads and writes | 998 ms | 92 ms |
| `matrix` -- 120 x 120 over `double[]` | 960 ms | 95 ms |
| `sieve` -- 1M elements of `bool[]` | 936 ms | 91 ms |
| `alloc` -- 300k allocations with collection pressure | 412 ms | 192 ms |

Programs that draw and lay out rather than compute gain less, because more of
their time is the framework's: the self-tests of Buitenzorg's 47 managed
applications take 86.5 s interpreted and 30.7 s compiled.

This is [Milestone 4](../Plan.md).

### `float` is single precision

The interpreter keeps a `float` in the same eight-byte slot as a `double`, and
rounds the result of every `float` operation to single precision, as .NET does:
`0.1f * 3` is `0.3f` (`0.30000001192…`), not the unrounded `0.30000000447…`.
Which operations are `float` is decided when a method is first prepared, from
the instruction that produced each operand. `float.ToString()`, `"R"` and `"G"`
print the shortest text that reads back as the same `float`.

---

## Dates, offsets and time zones

A `DateTimeOffset` keeps the offset it was given, any of them. `DateTime` keeps
its `Kind` up to the year 9602; a later date, such as `DateTime.MaxValue`,
always reads as `Unspecified`.

`TimeZoneInfo.FindSystemTimeZoneById` knows the zones by both their names, and
their daylight-saving rules **as they are today**: no history. A date from the
years when a country kept another clock gets today's rule. Zones a program makes
itself (`CreateCustomTimeZone`) work in full.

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
significant digits. JSON numbers are read through `double` as well. In a
compiled method the interpreter does the `decimal` arithmetic.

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

A span over one variable (`new Span<int>(ref x)`,
`MemoryMarshal.CreateSpan(ref x, 1)`), over an `[InlineArray]` or a `fixed`
buffer, and over the bytes of a struct (`MemoryMarshal.AsBytes`) is a fourth:
see *A pointer here is not an address* below.

A line like `text += "0123456789ABCDEF"[nibble]`, which never mentions `Span`,
failed with *no implementation for System.String::op_Implicit* before that
existed, and three of CodeGen's own templates hit it. Every accessor reads all
three shapes.

**The element width was the hard part**, and it is worth saying where it comes
from in each case. Over an array, the array knows. Over raw memory it does not
— `localloc` allocates bytes — and neither does the type, because framework
generics share one implementation here so that native bindings stay reachable
by declaring-type name. It comes from the **call site**: `new Span<int>(ptr, 4)`
spells `int` out in its `TypeSpec`, and the loader records the arguments of
every member reference, framework generics included. Indexing raw memory yields
a raw pointer rather than a managed reference, and the `ldind`/`stind` that
follows already knows its own width from the instruction.

**The blob length was the one real trap.** `ReadOnlySpan<char> x = ['a', 'b']`
puts its characters in the image and calls `CreateSpan`, but metadata does not
record an RVA field's length — `InitializeArray` gets away with that because the
array it fills bounds the copy, and a span has nothing to bound it. The size is
in the name of the synthetic type Roslyn emits per distinct size,
`__StaticArrayInitTypeSize=4_Align=2`. Taking the digits after the *last* `=`
reads the alignment, and gives a two-character span a length of one.

---

## Reflection works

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
a `Type` is not a `TypeInfo`), `DefineInitializedData`, function-pointer
signatures.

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

**The framework is one assembly here.** `Assembly.Load("System.Collections")`
and every other name of .NET's shared framework answer it, `GetType(name)` on it
finds any type of the framework, and it calls itself `System.Private.CoreLib`,
so an assembly-qualified name written by a program reads back on .NET when the
type is one of that assembly's. `typeof(Console).Assembly == typeof(string).Assembly`
is true here and false there.

**Custom attributes are decoded**, including constructor arguments, named
fields and named properties:

```csharp
var mark = (MarkAttribute)typeof(Widget).GetCustomAttributes(typeof(MarkAttribute), false)[0];
Console.WriteLine(mark.Text + " " + mark.Order);
```

An argument this runtime cannot decode — an array, a `Type`, a boxed object —
omits that attribute from the result rather than building it with an invented
value. "Not found" is an answer a caller can act on; a wrong value is not.

**Calling through reflection** is what .NET does (`ReflectionCallChecks.cs`):
the override of the object is what runs, `ref` and `out` arguments are written
back to the array, an argument the parameter cannot hold is an
`ArgumentException` before the method runs, and what the method throws arrives
in a `TargetInvocationException` unless `BindingFlags.DoNotWrapExceptions` says
otherwise. Members, methods and parameters write themselves as .NET writes
them (`Void Out(Int32, Int32 ByRef, System.String ByRef)`), and
`GetInterfaceMap` says what runs for each method of an interface.

**The framework's own types have members too.** `typeof(List<int>).GetMethods()`
or `typeof(string).GetMethod("Split", …)` answer from a table made from .NET's
reference assemblies (`crates/rustclr-bcl/members/`, `members.txt`), cut to the
members RustBCL implements. The table is only in builds with the `net11`
feature; without it (on a board) such a type lists nothing, and
`GetMethod(name, Type[])` finds a member all the same.

**Not the same:** `GetBaseDefinition` of an override of a framework method
names the type that overrides it (`ToString` is not traced back to `Object`);
a record's `EqualityContract` does not report `[CompilerGenerated]`; the
capacity given to `new List<int>(4)` through a `ConstructorInfo` is not kept.

---

## Expression trees compile

`System.Linq.Expressions` is written in C# (`managed/RustBCL.Expressions`):
the lambdas the C# compiler turns into trees, trees built by hand with
`Expression.*`, `ExpressionVisitor`, and `ToString()` in .NET's own notation.
`Compile()` writes each lambda as a `DynamicMethod`, so a compiled expression
goes through the JIT like any other method. Closures share their variables,
`checked` arithmetic, lifted operators on `T?`, `try`/`catch`/`finally`,
`switch`, loops with `break` and `continue`, `ref` parameters and object,
collection and nested initializers all work; `ExpressionChecks.cs` runs 69
cases with the answers .NET gives. AutoMapper-style mappers, CsvHelper's record
readers and a container's factories use nothing else.

`IQueryable` is .NET's own `System.Linq.Queryable`, so a provider sees the same
tree it sees on .NET: `AsQueryable()` over a list runs it, Entity Framework Core
translates it (see *Databases*).

**What breaks:** `DebugView` and `Expression.RuntimeVariables`.

---

## `dynamic` works

The C# compiler turns every operation on a `dynamic` into a call site and leaves
the decision to `Microsoft.CSharp.RuntimeBinder`. That binder is written in C#
too (`CSharpBinder.cs`, `CSharpRules.cs`, in `managed/RustBCL.Expressions`):
members and indexers, overload resolution with named, optional and `params`
arguments, type inference, user-defined conversions and operators, compound
assignment, events, delegates, `ref` and `out`. What does not bind throws
`RuntimeBinderException` with the compiler's sentence for it. `ExpandoObject`,
`DynamicObject` and other `IDynamicMetaObjectProvider`s work, as does
`Expression.Dynamic`. `DynamicChecks.cs` compares 400 lines with what .NET prints.

**What it costs.** A site remembers what it decided for the argument types it
has met, and a method called often through it is called by generated code rather
than by reflection. An operation then takes 3 to 5 microseconds, against 50 to
100 nanoseconds on .NET, where the site itself is compiled. Fine for a script or
a JSON document; not for an inner loop.

**Not the same:** COM objects, and a class that inherits a `protected` member
from another assembly's `internal` one is judged by its declared access only.

---

## Packages known to run

Unmodified from NuGet, on .NET and here with the same output: **Newtonsoft.Json,
Humanizer, CsvHelper, YamlDotNet, Microsoft.Extensions.DependencyInjection,
Serilog** (with its console and file sinks). Each came with library members that
were missing; those are in `LibraryChecks.cs`. What those packages, Roslyn
included, still name and RustBCL does not have is a short list that
`rustnet verify` prints. A type that is only *named* there -- in an `is`, an
attribute, a signature -- is a stand-in with no members, so code around it runs;
calling one of its members says which is missing.

---

## `System.Xml`, `System.Data`, `System.Text.Json`: .NET's own library

These are not rewritten. `crates/rustclr-bcl/managed/library/library.pack` holds
.NET's own IL for them, which is MIT licensed, and RustCLR runs it: XML
(documents, readers and writers, XPath, schemas, XSLT, LINQ to XML,
`XmlSerializer`), `System.Data` (`DataSet`, `DataTable`, views, constraints and
the provider base classes), `System.Text.Json` with its source generator's
output, `TypeConverter` and descriptors, PLINQ, `System.Threading.Tasks.Dataflow`,
`System.IO.Pipelines` and trace listeners. `tools/dotnet-library` makes the pack:
it takes the assemblies of an installed .NET, folds the vectorised and
unmanaged paths out, and writes down where it did (`library.txt`).

A program that names none of these types reads none of it: an assembly of the
pack is unpacked when a method that uses one of its types is about to run.

**What it costs.** 2.3 MB in the program, which a build without the `library`
feature leaves out; a host with a file system can keep the pack in a file
instead and hand it over with `library::offer_from`. And speed: this is IL that
RustCLR compiles as it goes, so the first XSLT transform takes a noticeable
moment.

**Not there:** `XmlSerializer` works by reflection and never generates code.

---

## Databases

`System.Data` has the base classes; the client of a database is a package, as on
.NET. These run unmodified from NuGet and print what they print on .NET, against
servers on the same machine: **Npgsql 10** (PostgreSQL 18), **MySqlConnector 2.6**
(MariaDB 11.4, MySQL 8.4), **Dapper 2.1** over both, and **Entity Framework Core
10** with the Npgsql provider: creating the schema, inserts and updates in
batches, `Include` in one query and split, joins, groups, inheritance, JSON
columns, `ExecuteUpdate`, raw SQL, compiled queries, optimistic concurrency and
transactions. Pools, prepared statements, bulk copies and TLS to the server work.

**Not there:** a login through Windows (`Integrated Security`, Kerberos, NTLM:
`NegotiateAuthentication` says it is not supported). MariaDB on Windows offers
its `root` that second login after a wrong password, so the message then is about
that and not "Access denied". **Not tried:** `Microsoft.Data.SqlClient`, Oracle's
clients. SQLite's client brings a native library; see
[Interop constraints](#interop-constraints).

**What it costs.** The first query compiles a large library as it goes: a test
program with Entity Framework and PostgreSQL (a schema, a dozen queries and
updates) takes 3.1 seconds on a PC, where .NET takes 2.0.

---

## ASP.NET Core runs

The assemblies of `Microsoft.AspNetCore.App` (10.0), unmodified and beside the program as a
self-contained publish puts them: Kestrel over HTTP/1.1, routing, minimal APIs, MVC with
views, Razor Pages, Blazor, static files, antiforgery and data protection.
Every page of the four web templates of `dotnet new` comes out as on .NET.

Blazor Server is interactive: SignalR's hub over a WebSocket, compressed as a browser asks
for it (`permessage-deflate`), and rendering, events and JavaScript calls over that.
[Marbots](https://github.com/DotNetVibeCoderz/Vibe_Dev) runs unmodified so, chat with a
model and SQLite included. `System.Net.WebSockets` is .NET's own IL; the zlib it calls is
`crates/rustclr-bcl/src/zlib.rs`, over miniz_oxide. For a window smaller than 32 KiB it
starts anew each time the window is full, so such a message comes out somewhat larger
than zlib would make it.

HTTPS works, with TLS 1.2 and 1.3, and HTTP/2 over it, for Kestrel as for `HttpClient`.

Not there: HTTP/3 (`QuicConnection.IsSupported` is false) and Windows authentication
(`NegotiateAuthentication`).
Kestrel listens after about four seconds on a PC and the first request takes a few more,
since everything it touches is compiled as it goes.

---

## TLS and certificates

`SslStream`, and with it `HttpClient`, Kestrel and the database clients, speaks
**TLS 1.2 and 1.3** as client and as server: ALPN, SNI, client certificates, a
server certificate chosen per name, and the callbacks. The records and the
handshake are [rustls](https://github.com/rustls/rustls) on RustCrypto's
algorithms (`crates/rustclr-bcl/src/tls.rs`), so they are the same on every host,
one without an operating system included. Which certificate is trusted is decided
in C# the way .NET decides it (`managed/RustBCL.Secure`: `X509Chain`, then the
program's callback). `X509Certificate2` reads and writes DER, PEM and PKCS #12,
`CertificateRequest` makes certificates, `RSA`, `ECDsa` and `ECDiffieHellman`
import and export their keys.

**RustCrypto's provider for rustls is an alpha release and neither it nor this
runtime has had a security audit.** It is constant-time where RustCrypto is; the
private key operations of its RSA are known not to be (the Marvin attack,
RUSTSEC-2023-0071). For a
server that strangers reach, put a proxy in front that does the TLS.

**Not the same:**

- The trusted roots are Mozilla's, built in (`webpki-root-certs`), not the
  operating system's. A company's own authority goes into
  `X509ChainPolicy.CustomTrustStore` or the callback.
- No revocation: `X509RevocationMode.Online` finds nothing to ask and says so
  (`RevocationStatusUnknown`), as .NET does without a network.
- TLS 1.0, 1.1 and SSL 3 are refused; so are renegotiation and
  `NegotiateClientCertificateAsync`.
- NIST P-256 and P-384 only. P-521, curves given by their numbers and DSA are not
  there.
- A chain that fails names the same statuses, sometimes on another element of it
  than Windows does.

A build without the `tls` feature has the types and no handshake.

---

## The machine a program runs on

`Process` describes the running program and starts others (`Host::program`; a board starts
none), with their input, output, exit code, `Exited` and the events line by line. Those that
somebody else started are not seen, and the memory and processor time of another program are 0;
`FileSystemWatcher` looks at the folder every second or two, so a file made and deleted
between two looks is not seen; `NetworkInterface`, `PosixSignalRegistration`,
`EventSource`, `ActivitySource` and `X509Store` (in memory, empty at first) are there.
`OperatingSystem.Is...` and `RuntimeInformation` tell the system the runtime is on;
`RUSTCLR_OS=windows|linux|macos|own` makes a desktop build answer as another, and `own` as a
device does. The offset of the local time zone is today's: a date in the past has no other
daylight-saving rule.

**Certificates** (`managed/RustBCL.Secure`): reading X.509 in DER and PEM, its
extensions, names and public keys, and building a chain from what is at hand. Not there:
making certificates (`CertificateRequest`), private keys from PEM, PFX and PKCS #7 files.

**No processor intrinsics.** Every `IsSupported` of `System.Runtime.Intrinsics` and
`Vector.IsHardwareAccelerated` is false; code asks before it uses them. `Vector128<T>` and
its family are types whose operations throw. `Vector<T>`, which many libraries use without
asking, works, with 16 bytes (`managed/RustBCL.Types/Vectors.cs`), but it is slower than
the plain loop.

---

## The console

`System.Console` is a terminal's, not only a stream: colours, the cursor,
`ReadKey`, `KeyAvailable`, window size, title, `CancelKeyPress`,
`TreatControlCAsInput`, `Beep`, the standard streams with their encodings and
`IsOutputRedirected`. Spectre.Console 0.57, PrettyConsole 6 and
RazorConsole 0.7 run unchanged and print what they print on .NET.

- What a program writes and what is typed are both a terminal's own language
  (escape sequences). The C# half (`RustBCL.Members/Console.cs`) turns keys
  into `ConsoleKeyInfo` with Shift, Alt and Ctrl.
- What belongs to Windows' own console does nothing here: `SetWindowSize`,
  `SetBufferSize`, `WindowLeft`/`WindowTop`, the pitch and length of `Beep`.
  `MoveBufferArea` is not there.
- **On an embedder** (`Host::terminal`, `rustclr-core/src/terminal.rs`): the
  host answers eight questions -- which streams are a terminal, its size, the
  cursor, how keys arrive, what was typed, and the signals. The default answer
  is "there is no terminal", which a program sees as redirected streams. A host
  says what its terminal is with `rustclr_bcl::set_variable("TERM", ..)`.

## Smaller differences

- An `AsyncLocal<T>` with a change handler tells it of changes the program makes, and of
  those `ExecutionContext.Run` makes; not of each switch between threads.
- A `ValueTask` over an `IValueTaskSource` asks the source when it is made; equality of two
  `ValueTask`s is that of their tasks. `ManualResetValueTaskSourceCore` ignores
  `UseSchedulingContext`.
- `ContinueWith` on a task that is over runs in place on a thread without a context. A
  program's own `TaskScheduler` is not asked.
- `ReadOnlyCollection<T>` over a program's own `IList<T>` is a copy of it.
- `[UnsafeAccessor]` reaches the members of programs, packages and everything written in C#,
  not the fields of types implemented in Rust.
- An ambiguous call through reflection's binder takes the first match instead of throwing.

---

## Members written in C#

A member of a type that is native here (`String`, `Task`, `Encoding`,
`Assembly`) does not have to be native itself. A static class in
`RustBCL.Members` or `RustBCL.Further`, called after the type with every
character that is no letter or digit as an underscore, answers for the ones with
no native: `System_Text_Encoding.GetEncodings()`. The loader looks there before
it reports a member as missing. A public static readonly field of such a class answers for
a static field in the same way. `cargo run --example missing_members [Type...]`
lists what is still missing of .NET's reference assemblies.

---

## Files

A `FileStream` reads and writes in parts, through the host's `file_read_at`,
`file_write_at` and `file_set_length`; a host without them reads and writes the whole file
each time. Its buffer starts at the size asked for (4 KiB) and doubles while a file is read
(to 128 KiB) or written (to 64 KiB) from front to back, so what one stream has not flushed
another does not see, up to that size. Nobody is kept out: `FileShare` and `Lock` are
accepted and not enforced, and a file that is open may be deleted, moved or written by
someone else. A length is asked again before each read past what is buffered unless the file
was opened for reading without `FileShare.Write`. `File.ReadAllBytes`, `WriteAllText` and
their family still move the whole file at once.

`File.OpenHandle`, `RandomAccess` and `FileStream.SafeFileHandle` are there; a
`SafeFileHandle` holds a stream, not a number of the system's, so one made from an `IntPtr`
opens nothing, and a `FileStream` is not made from a handle. The host keeps one time of a
file, that of the last write: the creation and access times read as it, and setting them
does nothing. `File.Encrypt` and `Decrypt` are missing.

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
full when an `Update` archive is disposed. `BrotliStream`, `BrotliEncoder` and
`BrotliDecoder` are there too, over whole buffers: `Flush` on a compressing stream sends
nothing yet. Not there: encrypted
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

Checked: the `Graphics2D` fixture (131 checks) prints the same on .NET and on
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
| `SKDocument` | PDF keeps what is drawn (`RustBCL.Skia/Pdf.cs`): paths, strokes and dashes, clips, linear/radial/conical gradients, pictures at their own resolution (each stored once), layers, every blend mode except `Plus` (drawn as `SrcOver`, as Skia does), links, and text in embedded fonts cut down to the glyphs used, with their characters so it can be selected and searched. Mask and image filters, sweep gradients, noise and SkSL shaders become pictures of the area they cover, at twice the raster dpi; SkSL and arithmetic blenders are drawn as `SrcOver`. Fonts with CID-keyed CFF outlines are drawn as outlines. No PDF/A. `SKPicture` is still recorded as pixels. XPS holds one PNG per page (an OPC package of stored ZIP entries; page sizes in points become 1/96-inch units; Windows' XPS reader opens it) |
| `GRContext` | only where the host has a GPU (next section); else the factories return null, as on a computer without OpenGL. No surfaces over an OpenGL framebuffer or texture |
| Not there | `SKCodec` frame-by-frame access, `SKTypeface` from a stream of a collection; multi-frame `Image.SaveAdd`; metafiles (`Metafile` loads nothing) |
| Speed | the engine is native, but every call is an interpreted call: draw with few large primitives, not per-pixel loops in C# |

### SkiaSharp on a GPU

`SKSurface.Create(GRContext, ...)` draws with the device `Host::gpu` gives
(`rustclr_core::gpu::Gpu`): an opaque colour buffer, textures up to 512 pixels a
side, and triangles blended over the buffer. That is less than OpenGL -- there
are no shader programs -- so a drawing becomes one of two things
(`rustclr-bcl/src/gpu.rs`):

- **triangles**: rectangles, straight lines, large circles and rounded
  rectangles, in one colour or a linear gradient of opaque colours;
- **a tile**, drawn by the engine once and kept as a texture: text, small
  shapes, strokes, pictures, other gradients, blurs. The same drawing anywhere
  else on whole pixels uses the tile again; text is not even laid out again.

| | |
| --- | --- |
| Where it is used | from an opaque `Clear` of the whole surface on. Before one, and after something the GPU does not do, the canvas draws in memory until the next: blend modes other than `SrcOver`, runtime blenders, a surface that is itself transparent. Layers and image filters are drawn in memory and laid over the picture |
| Reading | `Snapshot`, `PeekPixels`, `ReadPixels` bring the picture back; `Snapshot` leaves the surface on the GPU |
| Not the same pixels | tiles are the engine's own pixels. Edges of triangles have exact coverage where the engine has 1/16 steps, and linear gradients differ by a step of 255; text sits on 1/64 pixel |
| When it pays | windows of text and rectangles. A shape of another size in every frame is drawn on the CPU as before and sent to the GPU on top of that |
| A device that gives up | the frame is drawn again on the CPU from what the surface was told since its last clear; the surface then stays there |

`RUSTCLR_GPU=software` gives `rustnet` a device that is really the CPU, slower
than the engine: to test what a program does with a `GRContext`.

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

### `localloc`, `cpblk` and `initblk` work, and so does `unsafe`

`stackalloc`, `fixed`, pointer arithmetic, comparison and dereference all run.
`Unsafe.InitBlock` and `Unsafe.CopyBlock` are bound to the same code as the
instructions they stand for.

**A pointer here is not an address.** It is a buffer on the managed heap plus a
byte offset (native code gets the address of that byte when it is called). That is enough because C# only ever gets one from `stackalloc`,
which asks for a byte range, or from `fixed`, which pins an array — both name
memory this runtime already owns. Arithmetic moves the offset, so nothing can
be made to point at memory the runtime does not own, and the pointer *roots*
its buffer, so `stackalloc` memory outlives every reference to it rather than
dying with a stack frame. Everything a program can observe is unchanged.

This is why a raw pointer and a `ByRef` are different things. A `ByRef` is a
*path* — to a local, a field, an element. `conv.u` on one is exactly what
`fixed` compiles to, and it turns the path into a pointer. When the path leads
to a variable or a field rather than an array element, the pointer is that place
and an offset into the bytes .NET would keep there: `&x`, `(byte*)&point + 4`,
a `fixed` buffer, `Unsafe.As<A, B>(ref x)` and an `[InlineArray]` all read and
write the variable itself.

**Layouts are .NET's where a program can see them.** `sizeof`,
`Marshal.OffsetOf`, `Unsafe.SizeOf` and every pointer into a struct agree on the
offsets, with `[StructLayout]`'s `Explicit`, `Pack` and `Size`: fields that
overlap are a union. A *class* with an explicit layout keeps its fields apart.

**The access width comes from the instruction, not the pointer.** `int* p` and
`byte* q` are the same value here; `*p` versus `*q` is the difference between
`ldind.i4` and `ldind.u1`. Reading the width from the buffer instead truncated
every `stackalloc int[]` write to a single byte — invisible for values below
256, and wrong for everything else.

**What still refuses:** an unaligned pointer into typed storage, a pointer into
an array of references (its elements are handles, not bytes).

---

## Interop constraints

**Arguments are put where the C ABI wants them** (`crates/rustclr-interop/src/abi.rs`):
x86-64 (Windows and System V), AArch64 and RISC-V, any number of them, whole numbers,
floating-point ones and structs of any size mixed. There is no table of signatures.

| Crosses the boundary | How |
|---|---|
| Whole numbers, `float`, `double`, `bool`, `char`, enums | By value; `[MarshalAs]` of a `bool` is honoured |
| `string`, `StringBuilder` | UTF-8, ANSI or UTF-16, as `CharSet`, `StringMarshalling` or `[MarshalAs]` says |
| Arrays of numbers, `fixed`, `Span` through `GetPinnableReference` | The address of the elements themselves; nothing is copied |
| `ref`, `out`, `in`, `&local`, `&field` | The address of a copy, written back after the call |
| Structs, by value or behind a pointer | As the C layout of what they hold, with `ByValTStr`, `ByValArray`, nested structs and strings |
| Delegates, `[UnmanagedCallersOnly]`, `delegate* unmanaged` | Native code calls back, on the thread it was called on or on one it started itself |
| `SafeHandle`, `HandleRef`, `ref`/`out SafeHandle` | The handle in it, kept alive for the call; a returned one is made with its own constructor |
| `ICustomMarshaler`, `[LibraryImport]` and its generated marshallers | Run as written |

**A library is looked for as .NET looks**: beside the assembly and the program, in the
`runtimes/<rid>/native` folders a `.deps.json` names, then where the system looks;
`NativeLibrary` and its `DllImportResolver` work; `[DefaultDllImportSearchPaths]` changes
nothing. An embedder without `std` says how to open one (`rustclr_interop::platform::set`).

**Packages whose output was compared with .NET's**, on Windows x64, interpreted, compiled
and compiled from the first call: SQLite (`Microsoft.Data.Sqlite` 10), libsodium
(`NSec.Cryptography` 25), libgit2 (`LibGit2Sharp` 0.31: commits, merges, diffs, a clone from
a folder); and, managed code that lives on pointers, `ZstdSharp.Port` 0.8,
`K4os.Compression.LZ4` 1.3 and `LiteDB` 5. The rules of the other systems' ABIs are
implemented and unit-tested, not tried with packages there.

**Not there:** functions with a variable number of arguments (`__arglist`): such a call ends
the program with "could not resolve token".

**Refused, with a message:** an array of structs pinned with `GCHandle` (pass it as an
argument instead), COM objects. A **pointer to a local variable, parameter or field** (`&x`)
works for as long as it is a pointer; written *into memory* as a number (`*(int**)p = &x`) it
has no address to give and throws `NotSupportedException`. Pointers into arrays, `stackalloc`
and native memory have one.

**Not the same:** a `SafeHandle` nobody disposes is not released, because nothing here is
finalised.

### `Marshal` works

`SizeOf`, `StructureToPtr`, `PtrToStructure`, `DestroyStructure`, `OffsetOf`, the string,
`Copy`, `Read*` and `Write*` members, `GetDelegateForFunctionPointer` and its opposite.

**`AllocHGlobal` is the system's memory once a program calls native code**, and `FreeHGlobal`
gives it back. A program that never does gets a buffer of the managed heap: its address is a
stand-in that only this runtime can turn back, and memory used *after* freeing it is still
valid here, where it crashes on .NET.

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
| Ahead-of-time compilation | Not written. The code generators it would use run on all three machines, but into pages of the running process, with addresses in them |
| The Pico, Netduino and Nucleo-F401RE | Their images build; none has been flashed, because no board was connected |
| The RISC-V and AArch64 code generators on a board | Both run: under Buitenzorg's kernels in QEMU, where the OS provides code pages, and emulated in the tests (`--features emulate`). No physical Arm or RISC-V machine has run them yet. The Maix Go is an RV64 board that could; `codepage.rs` takes its executable pages from the OS, which bare metal does not have |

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
| Objects open to their fields | `DebugControl::inspect` (an `Inspector` over the heap and the type registry) shows an object's fields (an auto-property by its own name, through its backing field), an array's first 200 elements, a string's text, a struct, a boxed value, an exception's message; bool and char read as such. A base class's fields come first. A computed property is not in the list (name it in a watch: its getter runs) |
| A type's `[DebuggerDisplay]` is what is shown | in the variables pane and as an `evaluate` answer, a class, a struct or an anonymous type with the attribute (its own or inherited) shows the text with each `{expression}` read on the object, through the same evaluator as a watch: fields, getters, method calls, operators, statics of its class. After a comma: `nq` (no quotes) and `x`/`h`/`X`/`H` (hexadecimal, `b` without `0x`); others are ignored. An object with a `ToString` of its own appears as `{text}`. An expression that fails shows why in `<...>`; a call that never returns is abandoned after 20 M instructions and the rest of that list shows plain type names. `Name =`, `Type =`, `Target =` of the attribute and `DebuggerTypeProxy` are not used; the attribute on a field, a property or an assembly is not read. `[DebuggerBrowsable(Never)]` leaves a member out of the list (it still answers by name); `RootHidden` is listed as it is |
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
syscalls). `Socket.Select` over many sockets asks each in turn. Not there: raw
sockets and multicast.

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
`GC.GetGCMemoryInfo()` gives the heap's size and the machine's memory, which
`Host::memory` says (`crates/rustclr-core/src/memory.rs`; a host may say the
total only, and one that says nothing leaves it 0).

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

`Microsoft.CodeAnalysis.CSharp` (4.12 and 5.3), unmodified, parses, binds, emits and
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

**Source generators and the Razor compiler run too**, as they come in the SDK and in their
packages: those of `System.Text.Json`, `Regex` and `LibraryImport`, `Mediator` and
`CommunityToolkit.Mvvm` were checked, and the programs print what they print on .NET.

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
| non-generic `ICollection`, `IList`, `IDictionary` | implemented | not implemented | not yet needed: no library tried so far reaches an immutable collection through them, and on an immutable collection every mutating member of each throws |
| `IStructuralEquatable`, `IStructuralComparable` on `ImmutableArray` | implemented | not implemented | no caller found |
| a builder's version check | an enumerator over a builder that changes throws | the enumerator walks the version it started on | the builders here wrap the immutable value rather than mutate a tree in place, so there is nothing to invalidate |
| `ImmutableArray<T>.Builder.GetEnumerator` | walks the live buffer | walks a copy | same reason |

The hashed collections order by the key's hash, so their order is .NET's
exactly when the hashes are: the numbers, `bool`, `char`, `decimal`, `Guid`,
`DateTime`, `TimeSpan` and a type's own `GetHashCode` all hash as .NET does. A `string`'s hash is *randomised per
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
`IBinaryInteger<T>`, `IParsable<T>`, the operator interfaces, ...) are .NET's own,
from its library pack, default bodies included. Every built-in number answers all
of their members: the primitives, `decimal`, `Half`, `Int128`, `UInt128`,
`BigInteger` and `Complex`, and a program's own type mixes with them
(`int.CreateChecked(money)`). Who answers, in this order: a native
(`crates/rustclr-bcl/src/generic_math.rs`) when every type named is a primitive;
the type's own method; the C# written for the type in `RustBCL.Further`; the C#
written for numbers in general, `RustBCL.Further.AnyNumber`; the interface's own
body. A build without the pack has no such interfaces, and a call through one is
matched by name and number of parameters.

Some 21,500 calls -- every member, for 19 types, with edge values -- were compared
with .NET 10. What differs is what .NET leaves to the processor:

- `ReciprocalEstimate` and `ReciprocalSqrtEstimate` are exact here.
- `ConvertToIntegerNative(NaN)` is 0, as on ARM; x86 gives the lowest number.
- `float.Cbrt` and `float.Asinh` round the `double` result, which is a unit in
  the last place away from .NET's for a few arguments.

`Parse` and `TryParse` of every number follow .NET's reader step by step: what each
`NumberStyles` lets through, the culture's symbols, `FormatException` against
`OverflowException`, and the text of both.

A generic method called with a primitive (`Sum<int>`) is compiled as if it had been
written for that primitive: arithmetic, comparisons, shifts, `T.Zero` and `T.One`,
`IsZero`, `IsNegative` and the `Create...` conversions between primitives are the
machine's own instructions. Three things still go through the interface, a few
hundred nanoseconds a call: the same members in a method of a generic *class*
(`Matrix<T>`), the named ones such as `T.Max` and `T.Abs`, and every member of
`decimal`, `Half`, `Int128` and `BigInteger`.

### Off on a board

All of the bindings above sit behind RustBCL's `net11` cargo feature, which
is on by default and off on every firmware: together they are about 45 KB of
code, and only the full binding tier installs them, which no board's RAM
holds — the largest, the Meadow F7, has 512 KB of SRAM against the 730,000
bytes the full tier needs. On a board a runtime-async method fails naming `AsyncHelpers.Await`,
and a call through `INumber<T>`, which has no pack to come from there, fails as
"could not resolve token".

### Not in

Decimal32/64/128, `BFloat16`, Zstandard compression, the new `Process`
APIs, the cryptography additions, the new hardware intrinsics, `System.Text.Json`
union support (the pack is .NET 10's), the `Microsoft.Extensions.*` libraries the shared framework
now carries, `ReadOnlyMemoryStream`/`WritableMemoryStream`/`StringStream`,
`EqualityComparer<T>.Create(keySelector)`, `BitArray.PopCount` and the
`TryParsePartial` methods. None is refused silently: each fails naming the
member.

### Two older gaps the fixture found, fixed

A tuple printed as its type name (`System.ValueTuple`2`); it now prints
`(1, 2)`, and `(True, c)` for `(true, 'c')`: a tuple knows the types of its
elements. `StringBuilder.Append(ulong)` above `long.MaxValue` printed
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

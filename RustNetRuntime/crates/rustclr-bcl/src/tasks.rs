//! `System.Threading.Tasks.Task` and the `async`/`await` machinery.
//!
//! An `async` method is not special to the runtime. Roslyn lowers it to an
//! ordinary struct — the *state machine* — plus calls into a *builder*:
//!
//! ```text
//! ldloca sm; call AsyncTaskMethodBuilder`1::Create(); stfld <>t__builder
//! ldloca sm; ldc.i4.m1; stfld <>1__state
//! ldloca sm; ldflda <>t__builder; ldloca sm; call Start<TStateMachine>(ref)
//! ldloca sm; ldflda <>t__builder; call get_Task(); ret
//! ```
//!
//! `Start` runs `MoveNext` immediately. `MoveNext` runs the method body until
//! it reaches an `await` whose task is not finished; there it saves its
//! position, hands the builder the awaiter and itself, and returns. When the
//! awaited task completes, the builder calls `MoveNext` again and the method
//! resumes where it left off.
//!
//! Implementing those calls is the whole of `await` support. The state machine
//! is ordinary IL that the interpreter already runs.
//!
//! # Suspension needs a heap copy
//!
//! In a release build the state machine is a **struct in the caller's local**.
//! The moment a method suspends, that local is gone — so `AwaitUnsafeOnCompleted`
//! copies the machine into a one-field heap cell and resumes it through a
//! managed pointer at that cell. This is the same device `newobj` uses to give
//! a value-type constructor something to write through, and it is why the
//! resumed machine sees its own saved fields rather than a stale copy.
//!
//! # Asynchrony is synchronous
//!
//! There is one interpreter thread, so a task runs to completion at the point
//! it is created: `Task.Run` invokes its delegate immediately, and `Task.Delay`
//! sleeps. Results, ordering and exception propagation are correct, and a
//! program that awaits several tasks and joins their results produces exactly
//! what .NET produces. What is absent is *overlap* — two tasks never make
//! progress at the same time, so code that depends on interleaving will not
//! interleave. `rustnet capabilities` says so, and so does
//! `docs/limitations.md`.
//!
//! The continuation path is real regardless: a `TaskCompletionSource` completed
//! later genuinely suspends its awaiter and resumes it on completion.

use crate::collections::{elements, field, field_handle, set_field};
use crate::support::*;
use rustclr_core::{
    ClrDelegate, ClrExceptionKind, ClrObject, ExecResult, ExecutionError, Interpreter, MethodId,
    MethodKind, TypeId, Value,
};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

const TASKS: &str = "System.Threading.Tasks";
const CS: &str = "System.Runtime.CompilerServices";

/// Task field slots.
const STATUS: usize = 0;
const RESULT: usize = 1;
const EXCEPTION: usize = 2;
const CONTINUATIONS: usize = 3;
/// The OS thread running this task's body, when `Task.Run` started one.
/// There are no OS threads without `std`, so nothing reads it there.
#[cfg(feature = "threads")]
const THREAD: usize = 4;
/// The `TaskCreationOptions` a completion source asked for.
const OPTIONS: usize = 5;
/// `TaskCreationOptions.RunContinuationsAsynchronously`.
const RUN_CONTINUATIONS_ASYNCHRONOUSLY: i32 = 64;

/// Above the options: the status a task made with `new` is said to have while
/// it is pending, plus one.
const SAID_SHIFT: i32 = 16;

const PENDING: i32 = 0;
const COMPLETED: i32 = 1;
const FAULTED: i32 = 2;
/// Cancelled: `EXCEPTION` holds the `TaskCanceledException` an `await` throws.
const CANCELED: i32 = 3;

/// A waiting-list entry that is not a suspended state machine.
///
/// The list holds state-machine cells (ordinary objects) for `await`, and
/// these — a small array whose first element says which — for the other ways
/// of waiting on a task without blocking a thread.
const ENTRY_CONTINUE_WITH: i32 = 1;
const ENTRY_WHEN_ANY: i32 = 2;
/// `[ENTRY_UNWRAP, outer]`: the outer task of `Task.Run(async () => …)` takes
/// on the inner task's outcome when it arrives.
const ENTRY_UNWRAP: i32 = 3;
/// `[ENTRY_WHEN_ALL, result, tasks, left, element]`: one entry on the lists of
/// all the tasks, counting down; `element` is the results' type, or -1.
const ENTRY_WHEN_ALL: i32 = 4;
/// `[ENTRY_CHILD, parent]`: the task was made with `AttachedToParent`.
const ENTRY_CHILD: i32 = 5;

/// `[ENTRY_ACTION, action, context, posting]`: what `TaskAwaiter.OnCompleted`
/// was given.
const ENTRY_ACTION: i32 = 6;

/// `[ENTRY_QUIET, outer]`: the outer task ends well whatever this one did.
const ENTRY_QUIET: i32 = 7;

/// `[ENTRY_START, body, state, task, options, unwrap, token]`: a task started
/// on a synchronization context.
const ENTRY_START: i32 = 8;

/// In a task's options, for what `ConfigureAwait` answers: `await` goes on in
/// its synchronization context, and `await` gives the thread up even though
/// the task is over.
const POSTS: i32 = 0x1000;
const YIELDS: i32 = 0x2000;

/// Of `TaskContinuationOptions`: run where the antecedent ended.
const EXECUTE_SYNCHRONOUSLY: i32 = 0x80000;
/// What the antecedent must not have ended as.
const NOT_ON_COMPLETED: i32 = 0x10000;
const NOT_ON_FAULTED: i32 = 0x20000;
const NOT_ON_CANCELED: i32 = 0x40000;

/// Leaks a stable key string; the native table holds it for the process life.
fn key(type_name: &str, member: &str) -> &'static str {
    Box::leak(format!("{type_name}::{member}").into_boxed_str())
}

pub fn register(interp: &mut Interpreter) {
    register_task(interp);
    register_value_task(interp);
    register_builders(interp);
    register_awaiters(interp);
    // After `register_awaiters`: the `ValueTask` awaiters it registers refuse a
    // null receiver, and these replace them with the null-tolerant versions.
    register_async_iterators(interp);
    register_completion_source(interp);
    register_parallel(interp);
    register_waits(interp);
    #[cfg(feature = "net11")]
    runtime_async::register_runtime_async(interp);
}

/// `Parallel` and `Task.WaitAll` — **sequential**, and the name is the only
/// thing about them that says otherwise.
///
/// Nothing in this runtime overlaps yet: a task runs to completion where it is
/// created and `Thread.Start` runs its body inline. `Parallel.For` is the same
/// bargain. Running the body in order, once per index, produces the answer a
/// correctly written parallel loop would produce — those are required to be
/// independent of ordering, and one that is not was already broken.
///
/// What it does *not* give is speed, and it does not pretend to: the limitation
/// is in `docs/limitations.md` and in `rustnet capabilities`, beside the same
/// statement about `Thread`. Implementing the shape without the parallelism is
/// what lets a program that uses `Parallel.For` run at all, which is the
/// difference between "slower here" and "does not run here".
/// How many threads to use for a parallel loop of `items` iterations.
///
/// One per core, capped by the work available: spawning four threads for two
/// iterations costs more than it saves, and spawning one is just the sequential
/// loop with extra steps.
#[cfg(feature = "threads")]
fn degree(items: usize) -> usize {
    let cores = rustclr_thread::thread::available_parallelism().map(|n| n.get()).unwrap_or(1);
    cores.min(items).max(1)
}

/// Runs `body` once per element of `work`, across threads.
///
/// The chunks are contiguous rather than interleaved, which is what .NET's
/// range partitioner does and keeps each thread walking memory in order.
///
/// **Ordering is not preserved, and that is the contract.** A parallel loop's
/// body has to be independent of the order its iterations run in; one that is
/// not was already wrong. What *is* preserved is that every iteration runs
/// exactly once before this returns.
#[cfg(feature = "threads")]
fn run_in_parallel(
    interp: &mut Interpreter,
    body: &Value,
    work: Vec<Vec<Value>>,
) -> ExecResult<()> {
    if work.len() <= 1 {
        // Nothing to gain, and a thread to pay for.
        for args in work {
            crate::linq::call(interp, body, &args)?;
        }
        return Ok(());
    }

    let threads = degree(work.len());
    let per = work.len().div_ceil(threads);
    let mut chunks: Vec<Vec<Vec<Value>>> = Vec::new();
    let mut rest = work;
    while !rest.is_empty() {
        let take = per.min(rest.len());
        chunks.push(rest.drain(..take).collect());
        }

    // A chunk per worker, queued on the pool. The loop waits for all of them,
    // and helps run them while it waits — so the caller's own thread is one of
    // the ones doing the work rather than idling.
    let outcome = Arc::new(Mutex::new(None));
    let remaining = Arc::new(AtomicUsize::new(chunks.len()));
    for chunk in chunks {
        let body = body.clone();
        let outcome = Arc::clone(&outcome);
        let remaining = Arc::clone(&remaining);
        interp.queue_work(Box::new(move |worker| {
            for args in chunk {
                if let Err(e) = crate::linq::call(worker, &body, &args) {
                    // .NET wraps the first failure in an `AggregateException`;
                    // this reports the failure itself, which is what the
                    // sequential version did and what a `catch` around a
                    // parallel loop on this runtime has always seen.
                    let mut slot = outcome.lock().expect("parallel outcome poisoned");
                    if slot.is_none() {
                        *slot = Some(e);
                    }
                    break;
                }
            }
            remaining.fetch_sub(1, Ordering::AcqRel);
        }));
    }

    // Every chunk finishes before this returns, failure or not: a body still
    // running after `Parallel.For` came back would be writing into a scope its
    // caller has left.
    let mut wait = Default::default();
    while remaining.load(Ordering::Acquire) > 0 {
        if interp.help_with_queued_work() {
            continue;
        }
        interp.wait_a_turn(&mut wait);
    }

    let error = outcome.lock().expect("parallel outcome poisoned").take();
    match error {
        Some(e) => Err(e),
        None => Ok(()),
    }
}

/// `Parallel.Invoke`: one thread per action.
#[cfg(all(feature = "threads", not(managed_types)))]
fn run_each_in_parallel(interp: &mut Interpreter, actions: Vec<Value>) -> ExecResult<()> {
    if actions.len() <= 1 {
        for action in actions {
            crate::linq::call(interp, &action, &[])?;
        }
        return Ok(());
    }
    let work: Vec<Vec<Value>> = actions.iter().map(|_| Vec::new()).collect();
    let _ = work;
    let outcome = Arc::new(Mutex::new(None));
    let remaining = Arc::new(AtomicUsize::new(actions.len()));
    for action in actions {
        let outcome = Arc::clone(&outcome);
        let remaining = Arc::clone(&remaining);
        interp.queue_work(Box::new(move |worker| {
            if let Err(e) = crate::linq::call(worker, &action, &[]) {
                let mut slot = outcome.lock().expect("parallel outcome poisoned");
                if slot.is_none() {
                    *slot = Some(e);
                }
            }
            remaining.fetch_sub(1, Ordering::AcqRel);
        }));
    }
    let mut wait = Default::default();
    while remaining.load(Ordering::Acquire) > 0 {
        if interp.help_with_queued_work() {
            continue;
        }
        interp.wait_a_turn(&mut wait);
    }
    let error = outcome.lock().expect("parallel outcome poisoned").take();
    match error {
        Some(e) => Err(e),
        None => Ok(()),
    }
}

/// Without `std` there is one thread, so a parallel loop is a loop.
#[cfg(not(feature = "threads"))]
fn run_in_parallel(
    interp: &mut Interpreter,
    body: &Value,
    work: Vec<Vec<Value>>,
) -> ExecResult<()> {
    for args in work {
        crate::linq::call(interp, body, &args)?;
    }
    Ok(())
}

#[cfg(all(not(feature = "threads"), not(managed_types)))]
fn run_each_in_parallel(interp: &mut Interpreter, actions: Vec<Value>) -> ExecResult<()> {
    for action in actions {
        crate::linq::call(interp, &action, &[])?;
    }
    Ok(())
}

/// The tasks a `WaitAll` / `WhenAll` argument holds.
///
/// It can be an array, or a `ReadOnlySpan<Task>` — .NET 10 lowers
/// `Task.WaitAll(a, b)` through an inline array and a span, so reading only
/// arrays here made `WaitAll` silently wait for nothing.
fn awaited_tasks(interp: &mut Interpreter, source: &Value) -> ExecResult<Vec<Value>> {
    if let Some(values) = crate::spans::values(interp, source) {
        return Ok(values);
    }
    crate::collections::sequence_values(interp, source)
}

/// `body` for 0, 1, 2 ... `parts`, across threads: what the C# `Parallel` of
/// RustBCL.Types is built on.
#[cfg(managed_types)]
pub(crate) fn run_parts(interp: &mut Interpreter, body: &Value, parts: i32) -> ExecResult<()> {
    run_in_parallel(interp, body, (0..parts).map(|n| alloc::vec![Value::I32(n)]).collect())
}

#[cfg(managed_types)]
fn register_parallel(_interp: &mut Interpreter) {}

/// The loops there are without that C#.
#[cfg(not(managed_types))]
fn register_parallel(interp: &mut Interpreter) {
    interp.loader.register_parallel_type();
    let parallel: &'static str = Box::leak(format!("{TASKS}.Parallel").into_boxed_str());

    // `Parallel.For(from, to, body)`, and the overload taking loop state.
    for member in ["For/3", "For(int,int,System.Action`1)"] {
        interp.register_native(key(parallel, member), |i, a| {
            let from = arg_i32(i, a, 0)?;
            let to = arg_i32(i, a, 1)?;
            let body = arg(i, a, 2)?;
            let work: Vec<Vec<Value>> = (from..to).map(|n| alloc::vec![Value::I32(n)]).collect();
            run_in_parallel(i, &body, work)?;
            Ok(Some(Value::Null))
        });
    }

    // `Parallel.For(from, to, options, body)`: the options only cap the
    // parallelism, which the runtime decides anyway.
    for member in ["For/4", "For(int,int,System.Threading.Tasks.ParallelOptions,System.Action`1)"] {
        interp.register_native(key(parallel, member), |i, a| {
            let from = arg_i32(i, a, 0)?;
            let to = arg_i32(i, a, 1)?;
            let body = arg(i, a, 3)?;
            let work: Vec<Vec<Value>> = (from..to).map(|n| alloc::vec![Value::I32(n)]).collect();
            run_in_parallel(i, &body, work)?;
            Ok(Some(Value::Null))
        });
    }


    // `Parallel.ForEach(source, body)`.
    interp.register_native(key(parallel, "ForEach/2"), |i, a| {
        let source = arg(i, a, 0)?;
        let items = crate::collections::sequence_values(i, &source)?;
        let body = arg(i, a, 1)?;
        let work: Vec<Vec<Value>> = items.into_iter().map(|v| alloc::vec![v]).collect();
        run_in_parallel(i, &body, work)?;
        Ok(Some(Value::Null))
    });

    // `Parallel.Invoke(params Action[])` — a different delegate per item, so
    // each chunk carries its own rather than sharing one.
    interp.register_native(key(parallel, "Invoke/1"), |i, a| {
        let source = arg(i, a, 0)?;
        let actions = crate::collections::sequence_values(i, &source)?;
        run_each_in_parallel(i, actions)?;
        Ok(None)
    });
}

/// `Task.WaitAll` and `WaitAny` without the C# of RustBCL.Types.
#[cfg(managed_types)]
fn register_waits(_interp: &mut Interpreter) {}

#[cfg(not(managed_types))]
fn register_waits(interp: &mut Interpreter) {
    // `Task.WaitAll` / `Task.WaitAny`. These genuinely wait now: a task started
    // by `Task.Run` is running on another thread, and returning before it
    // finishes would let the caller read a result that does not exist yet.
    let task: &'static str = Box::leak(format!("{TASKS}.Task").into_boxed_str());
    for member in ["WaitAll/1", "WaitAll/2"] {
        interp.register_native(key(task, member), |i, a| {
            let source = arg(i, a, 0)?;
            for value in awaited_tasks(i, &source)? {
                if let Some(h) = value.as_handle().filter(|h| !h.is_null()) {
                    settle(i, h)?;
                }
            }
            Ok(Some(Value::I32(0)))
        });
    }
    // `WaitAny` returns the index of one that finished. Waiting for the first
    // is what it means; waiting for *all* of them and reporting the first is
    // what this does, which returns the same index for a caller that then
    // inspects the tasks and takes longer for one that does not.
    interp.register_native(key(task, "WaitAny/1"), |i, a| {
        let source = arg(i, a, 0)?;
        for value in awaited_tasks(i, &source)? {
            if let Some(h) = value.as_handle().filter(|h| !h.is_null()) {
                settle(i, h)?;
            }
        }
        Ok(Some(Value::I32(0)))
    });
}

// -- the task object ---------------------------------------------------------

fn task_type(interp: &Interpreter, generic: bool) -> Option<TypeId> {
    // Literal names: this runs for every task, and building the name with
    // `format!` was an allocation per task for a string that never changes.
    let name = if generic { "System.Threading.Tasks.Task`1" } else { "System.Threading.Tasks.Task" };
    interp.loader.registry.find_type_by_name(name)
}

/// Allocates a task in the pending state.
///
/// One allocation, fields written before it is published. A fresh object's
/// fields are null, and null already means what each slot needs: `status_of`
/// reads a null status as pending, and a null waiting list as empty — the
/// list is made by the first `await`, which most tasks from `Task.Run` never
/// see. This used to be two allocations and four separate heap locks.
pub(crate) fn new_task(interp: &mut Interpreter, generic: bool) -> Handle {
    let Some(type_id) = task_type(interp, generic) else { return Handle::NULL };
    let mut object = ClrObject::new(type_id, 6);
    object.fields[STATUS] = Value::I32(PENDING);
    interp.alloc_clr_object(object)
}

/// A task already carrying its result.
pub(crate) fn completed_task(interp: &mut Interpreter, result: Value) -> Handle {
    let generic = !matches!(result, Value::Null);
    let handle = new_task(interp, generic);
    set_field(interp, handle, RESULT, result);
    set_field(interp, handle, STATUS, Value::I32(COMPLETED));
    handle
}

fn status_of(interp: &Interpreter, task: Handle) -> i32 {
    field(interp, task, STATUS).as_i32().unwrap_or(PENDING)
}

/// Marks a task finished and resumes everything waiting on it.
fn complete(interp: &mut Interpreter, task: Handle, result: Value) -> ExecResult<()> {
    if transition(interp, task, COMPLETED, result)? {
        Ok(())
    } else {
        Err(already_final())
    }
}

fn already_final() -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::InvalidOperation,
        "An attempt was made to transition a task to a final state when it had already completed.",
    )
}

/// Faults a task that is still pending; one already final is left alone.
/// Ends the task of an async method that threw: an `OperationCanceledException`
/// cancels it.
fn fail_method(interp: &mut Interpreter, task: Handle, exception: Value) -> ExecResult<()> {
    if exception.as_handle().is_some_and(|h| !h.is_null() && crate::exceptions::is_canceled(interp, h)) {
        return transition(interp, task, CANCELED, exception).map(|_| ());
    }
    fault(interp, task, exception)
}

fn fault(interp: &mut Interpreter, task: Handle, exception: Value) -> ExecResult<()> {
    transition(interp, task, FAULTED, exception).map(|_| ())
}

/// Cancels a task that is still pending. Reports whether it did.
///
/// `source` is what the exception's `CancellationToken` answers; null for none.
fn cancel(interp: &mut Interpreter, task: Handle, source: Handle) -> ExecResult<bool> {
    if status_of(interp, task) != PENDING {
        return Ok(false);
    }
    // Allocated before the lock: allocating can collect, and a collection
    // must not start while this thread holds the task lock.
    let mut error = crate::exceptions::canceled(interp, true, "A task was canceled.", source);
    let exception = interp.materialise_exception(&mut error);
    interp.with_roots(&[Value::Obj(exception)], |i| {
        transition(i, task, CANCELED, Value::Obj(exception))
    })
}

/// Moves a pending task to a final state and resumes what was waiting on it.
///
/// Answers `false`, changing nothing, when the task was already final — which
/// is what every `TrySet…` reports and what a racing completion must see.
///
/// Settling the status and taking the waiting list happen together, against
/// `add_continuation` doing its check-and-add. Otherwise a task that finishes
/// between another thread's "is it pending?" and its "then wait for it" loses
/// that continuation, and the `await` never resumes.
///
/// `task` and `payload` are rooted across the lock. Taking it can mean
/// waiting, a thread that waits is one a collection proceeds without, and a
/// payload made by the caller — a fresh `TaskCanceledException`, a result
/// object — is otherwise held only by this Rust frame.
fn transition(interp: &mut Interpreter, task: Handle, status: i32, payload: Value) -> ExecResult<bool> {
    let rooted = [Value::Obj(task), payload.clone()];
    // Under one heap lock, which is what `add_continuation` takes too: the two
    // cannot interleave, so a continuation is either added before this takes
    // the list or sees the task final and runs itself.
    let taken = interp.with_roots(&rooted, |interp| loop {
        // The task and its list may live in different shards of the heap, so
        // both are named up front and locked together. The list is read
        // before the lock and checked again under it: if `add_continuation`
        // installed one in between, this goes round again.
        let expected = field_handle(interp, task, CONTINUATIONS);
        let outcome = interp.heap.atomically(&[task, expected], |heap| {
            let object = heap.get_as_mut::<ClrObject>(task)?;
            if object.fields.get(STATUS).and_then(|v| v.as_i32()).unwrap_or(PENDING) != PENDING {
                return Some(None);
            }
            let list = object.fields[CONTINUATIONS].as_handle().unwrap_or(Handle::NULL);
            if list != expected {
                return None;
            }
            // The payload first, the status last. A reader checks the status
            // without this lock — `IsCompleted`, `settle` — and then reads the
            // result, so a status published before its result let `.Result`
            // see a finished task holding nothing: a ping-pong benchmark
            // printed 0.
            let slot = if status == COMPLETED { RESULT } else { EXCEPTION };
            object.fields[slot] = payload.clone();
            object.fields[STATUS] = Value::I32(status);
            object.fields[CONTINUATIONS] = Value::Null;
            let waiting = if list.is_null() {
                Vec::new()
            } else {
                heap.get_as::<rustclr_core::ClrArray>(list)
                    .map(|a| (0..a.len()).filter_map(|n| a.storage.get(n)).collect())
                    .unwrap_or_default()
            };
            Some(Some(waiting))
        });
        if let Some(done) = outcome {
            break done;
        }
    });
    #[cfg(feature = "threads")]
    interp.task_ended(task);
    match taken {
        // Resuming runs managed code, which may await again — so it happens
        // after the lock is released, never under it.
        Some(waiting) if !waiting.is_empty() && runs_continuations_asynchronously(interp, task) => {
            resume_elsewhere(interp, task, waiting);
            Ok(true)
        }
        Some(waiting) => {
            resume_all(interp, task, waiting)?;
            Ok(true)
        }
        None => Ok(false),
    }
}

fn runs_continuations_asynchronously(interp: &Interpreter, task: Handle) -> bool {
    field(interp, task, OPTIONS).as_i32().unwrap_or(0) & RUN_CONTINUATIONS_ASYNCHRONOUSLY != 0
}

/// Resumes the waiters on a pool worker instead of the completing thread.
///
/// What `RunContinuationsAsynchronously` asks for, and what it is for: the
/// thread that completes a source may be holding a lock, and a continuation
/// run inline would run *under* it — re-entrantly, since `Monitor` is
/// re-entrant, so the lock would exclude nothing.
#[cfg(feature = "threads")]
fn resume_elsewhere(interp: &mut Interpreter, task: Handle, waiting: Vec<Value>) {
    let mut held: Vec<Handle> = waiting.iter().filter_map(|v| v.as_handle()).filter(|h| !h.is_null()).collect();
    held.push(task);
    queue_rooted(interp, core::time::Duration::ZERO, &held, move |worker| {
        let _ = resume_all(worker, task, waiting);
    });
}

/// With one thread there is nowhere else to run them.
#[cfg(not(feature = "threads"))]
fn resume_elsewhere(interp: &mut Interpreter, task: Handle, waiting: Vec<Value>) {
    let _ = resume_all(interp, task, waiting);
}

/// An exception object of a framework type, built without throwing it.
pub(crate) fn new_exception(interp: &mut Interpreter, type_name: &str, message: &str, inner: Handle) -> Handle {
    let mut error = ExecutionError::exception(ClrExceptionKind::Managed(type_name.into()), message);
    let handle = interp.materialise_exception(&mut error);
    if !inner.is_null() {
        interp.heap.with_mut::<rustclr_core::ClrException, _>(handle, |e| e.inner = inner);
    }
    handle
}

/// `AggregateException` around a task's exceptions, as `Wait` and `Result`
/// throw.
fn aggregate(interp: &mut Interpreter, failed: &[Handle]) -> Handle {
    let &[inner] = failed else {
        return crate::runtime::aggregate_of(interp, failed);
    };
    // Either shape: a runtime-raised `ClrException`, or an object `newobj`
    // built, which keeps its message in its first field.
    let message = crate::runtime::exception_message(interp, inner);
    let text = format!("One or more errors occurred. ({message})");
    new_exception(interp, "System.AggregateException", &text, inner)
}

/// An error carrying an exception object that already exists.
fn rethrow(interp: &mut Interpreter, object: Handle) -> ExecutionError {
    let message = crate::runtime::exception_message(interp, object);
    ExecutionError::Exception {
        kind: ClrExceptionKind::Managed(interp.type_name_of(object)),
        message,
        object,
    }
}

/// Adds an entry to a pending task's waiting list.
///
/// Answers `true` when the task had already finished, in which case nothing
/// was added and the caller runs the entry itself — outside the lock, since
/// that runs managed code.
///
/// The entry is rooted across the lock, for the reason `transition` gives:
/// an `await` boxes its state machine into a fresh cell just before this, and
/// until the cell is on the task's list nothing else holds it. A collection
/// run by another thread while this one queued for the lock freed it, and the
/// method then never resumed — or resumed into whatever reused the slot.
fn add_continuation(interp: &mut Interpreter, task: Handle, entry: Value) -> bool {
    if status_of(interp, task) != PENDING {
        return true;
    }
    // A list is made outside the lock, which must not allocate, and only when
    // the task has none yet. Another thread may make one at the same moment;
    // whichever is installed first is used, and the other is garbage.
    let fresh = if field_handle(interp, task, CONTINUATIONS).is_null() {
        interp.alloc_value_array(0)
    } else {
        Handle::NULL
    };
    let rooted = [Value::Obj(task), entry.clone(), Value::Obj(fresh)];
    interp.with_roots(&rooted, |interp| loop {
        // Named up front because each may live in its own shard; see
        // `transition` for why the list is read twice.
        let expected = field_handle(interp, task, CONTINUATIONS);
        let outcome = interp.heap.atomically(&[task, expected, fresh], |heap| {
            let Some(object) = heap.get_as_mut::<ClrObject>(task) else { return Some(true) };
            if object.fields.get(STATUS).and_then(|v| v.as_i32()).unwrap_or(PENDING) != PENDING {
                return Some(true);
            }
            let current = object.fields[CONTINUATIONS].as_handle().unwrap_or(Handle::NULL);
            if current != expected {
                return None;
            }
            let list = if !current.is_null() {
                current
            } else if !fresh.is_null() {
                object.fields[CONTINUATIONS] = Value::Obj(fresh);
                fresh
            } else {
                // Pending, with no list, and none made: the list was taken by
                // a completion that then — impossibly — left the task pending.
                // Refusing to lose the entry, the caller runs it.
                return Some(true);
            };
            Some(match heap.get_as_mut::<rustclr_core::ClrArray>(list).and_then(|a| a.storage.values_mut()) {
                Some(values) => {
                    values.push(entry.clone());
                    false
                }
                None => true,
            })
        });
        if let Some(done) = outcome {
            break done;
        }
    })
}

/// Resumes everything that was waiting on `task`.
///
/// The list was taken off the task, so until each entry runs it is reachable
/// only from this Rust local — and running the first one runs managed code,
/// which can collect. Rooting the whole list for the duration is what keeps
/// the second entry alive while the first resumes.
fn resume_all(interp: &mut Interpreter, task: Handle, waiting: Vec<Value>) -> ExecResult<()> {
    if waiting.is_empty() {
        return Ok(());
    }
    let mut roots = waiting.clone();
    roots.push(Value::Obj(task));
    interp.with_roots(&roots, |i| {
        let mut first_error = None;
        for entry in waiting {
            if let Some(handle) = entry.as_handle().filter(|h| !h.is_null()) {
                // One continuation failing must not strand the others: each is
                // somebody's `await`, and skipping it hangs that method.
                if let Err(e) = run_entry(i, task, handle) {
                    first_error.get_or_insert(e);
                }
            }
        }
        match first_error {
            Some(e) => Err(e),
            None => Ok(()),
        }
    })
}

/// The synchronization context an `await` made now goes on in: the current one,
/// unless it is the plain kind, which means the pool. Null for none.
fn posting(interp: &Interpreter) -> Handle {
    let current = interp.flow.posting;
    if current.is_null() {
        return current;
    }
    let plain = interp.peek_type_of(current).is_some_and(|t| {
        let ty = interp.loader.registry.ty(t);
        ty.name == "SynchronizationContext" && ty.namespace == "System.Threading"
    });
    if plain { Handle::NULL } else { current }
}

/// As [`posting`], for what awaits a task that `ConfigureAwait` may have
/// answered: that one says so in its options.
fn posting_for(interp: &Interpreter, awaiter: Option<TypeId>, task: Option<Handle>) -> Handle {
    let here = posting(interp);
    let configured = !here.is_null() && awaiter.is_some_and(|t| interp.loader.registry.ty(t).name.contains("Configured"));
    let asked = || task.is_some_and(|t| field(interp, t, OPTIONS).as_i32().unwrap_or(0) & POSTS != 0);
    if configured && !asked() { Handle::NULL } else { here }
}

/// Where a waiting-list entry is to run: in a synchronization context, on a
/// thread that has none (null), or `None` when any thread will do.
fn wanted_place(interp: &Interpreter, entry: Handle) -> Option<Handle> {
    if let Some(place) = interp.suspended_posting(entry) {
        return Some(place);
    }
    let parts = interp.heap.with::<rustclr_core::ClrArray, _>(entry, |a| {
        let number = |n| a.storage.get(n).and_then(|v| v.as_i32()).unwrap_or(0);
        let place = |n| a.storage.get(n).and_then(|v| v.as_handle()).unwrap_or(Handle::NULL);
        match number(0) {
            ENTRY_ACTION => Some(place(3)),
            ENTRY_CONTINUE_WITH if number(3) & EXECUTE_SYNCHRONOUSLY == 0 => Some(place(6)),
            _ => None,
        }
    });
    match parts {
        Some(place) => place,
        // A suspended state machine.
        None => Some(field(interp, entry, 2).as_handle().unwrap_or(Handle::NULL)),
    }
}

/// Runs one waiting-list entry for a task that has just become final, or has
/// it run where it wants to.
fn run_entry(interp: &mut Interpreter, task: Handle, entry: Handle) -> ExecResult<()> {
    let Some(place) = wanted_place(interp, entry) else { return run_here(interp, task, entry) };
    if place == posting(interp) {
        return run_here(interp, task, entry);
    }
    if !place.is_null() {
        return post(interp, place, task, entry);
    }
    // Whoever completed the task is on a synchronization context's thread,
    // which this entry did not ask for: it must not keep that thread busy.
    #[cfg(feature = "threads")]
    {
        resume_elsewhere(interp, task, alloc::vec![Value::Obj(entry)]);
        Ok(())
    }
    #[cfg(not(feature = "threads"))]
    run_here(interp, task, entry)
}

/// Hands an entry to a synchronization context.
fn post(interp: &mut Interpreter, place: Handle, task: Handle, entry: Handle) -> ExecResult<()> {
    let roots = [Value::Obj(place), Value::Obj(task), Value::Obj(entry)];
    interp.with_roots(&roots, |i| {
        let step = i.alloc_value_array(2);
        crate::collections::with_values(i, step, |v| *v = alloc::vec![Value::Obj(task), Value::Obj(entry)]);
        async_step(i, "Post", alloc::vec![Value::Obj(place), Value::Obj(step)])
    })
}

/// A static method of RustBCL.Framework's `AsyncStep`.
fn async_step(interp: &mut Interpreter, name: &str, args: Vec<Value>) -> ExecResult<()> {
    interp.with_roots(&args.clone(), |i| crate::gaps::forward_static(i, "System.Runtime.CompilerServices.AsyncStep", name, args, false)).map(|_| ())
}

/// Runs one waiting-list entry on this thread.
fn run_here(interp: &mut Interpreter, task: Handle, entry: Handle) -> ExecResult<()> {
    // A runtime-async method parked on this task: resume it with what the
    // task produced. A fault is rethrown inside the method, as `await` does.
    if interp.is_suspended_frame(entry) {
        let outcome = result_of(interp, task);
        let resumed = interp.resume_suspended(entry, outcome);
        // The method catches the program's own exceptions into its task; what
        // comes out here is the runtime failing, and on a pool thread nothing
        // else would ever report it — `Main` would just wait forever.
        #[cfg(feature = "threads")]
        if let Err(e) = &resumed {
            interp.report_fatal(e);
        }
        return resumed;
    }
    let parts = interp.heap.with::<rustclr_core::ClrArray, _>(entry, |a| {
        (0..a.len()).filter_map(|n| a.storage.get(n)).collect::<Vec<Value>>()
    });
    let Some(parts) = parts else {
        // Not an array: a suspended state machine.
        return resume(interp, entry);
    };
    match parts.first().and_then(|v| v.as_i32()) {
        Some(ENTRY_CONTINUE_WITH) => {
            let body = parts.get(1).cloned().unwrap_or(Value::Null);
            let result = parts.get(2).and_then(|v| v.as_handle()).unwrap_or(Handle::NULL);
            // Its token was canceled meanwhile.
            if status_of(interp, result) != PENDING {
                return Ok(());
            }
            let unwanted = match status_of(interp, task) {
                FAULTED => NOT_ON_FAULTED,
                CANCELED => NOT_ON_CANCELED,
                _ => NOT_ON_COMPLETED,
            };
            let options = parts.get(3).and_then(Value::as_i32).unwrap_or(0);
            if options & unwanted != 0 {
                return cancel(interp, result, Handle::NULL).map(|_| ());
            }
            let mut given = alloc::vec![Value::Obj(task)];
            given.extend(parts.get(4).filter(|state| state.as_handle() != Some(entry)).cloned());
            let before = enter(interp, result, options);
            let context = parts.get(5).and_then(Value::as_handle).unwrap_or(Handle::NULL);
            let outcome = interp.with_flow(context, |i| invoke_delegate(i, &body, &given));
            leave(interp, before);
            match outcome {
                Ok(value) => finish(interp, result, COMPLETED, value),
                Err(e) => {
                    let exception = exception_value(interp, &e);
                    finish(interp, result, FAULTED, exception)
                }
            }
        }
        Some(ENTRY_ACTION) => {
            let action = parts.get(1).cloned().unwrap_or(Value::Null);
            let context = parts.get(2).and_then(Value::as_handle).unwrap_or(Handle::NULL);
            let ran = interp.with_flow(context, |i| invoke_delegate(i, &action, &[]));
            // Nobody holds a task to see it in.
            #[cfg(feature = "threads")]
            if let Err(e) = &ran {
                interp.report_unhandled(e);
                interp.report_fatal(e);
            }
            ran.map(|_| ())
        }
        Some(ENTRY_WHEN_ALL) => one_fewer(interp, entry),
        Some(ENTRY_CHILD) => match parts.get(1).and_then(Value::as_handle) {
            Some(parent) => child_done(interp, task, parent),
            None => Ok(()),
        },
        Some(ENTRY_UNWRAP) => {
            let outer = parts.get(1).and_then(|v| v.as_handle()).unwrap_or(Handle::NULL);
            forward_outcome(interp, task, outer)
        }
        Some(ENTRY_QUIET) => {
            let outer = parts.get(1).and_then(|v| v.as_handle()).unwrap_or(Handle::NULL);
            transition(interp, outer, COMPLETED, Value::Null).map(|_| ())
        }
        Some(ENTRY_START) => {
            let part = |n: usize| parts.get(n).cloned().unwrap_or(Value::Null);
            // An entry that holds itself there was given no state.
            let state = Some(part(2)).filter(|state| state.as_handle() != Some(entry));
            let extras = Extras { options: part(4).as_i32().unwrap_or(0), state, token: part(6), posting: Handle::NULL };
            let started = part(3).as_handle().unwrap_or(Handle::NULL);
            run_started(interp, started, &part(1), extras, part(5).as_i32() == Some(1));
            Ok(())
        }
        Some(ENTRY_WHEN_ANY) => {
            // The first of the set to finish wins; the rest find it final.
            let result = parts.get(1).and_then(|v| v.as_handle()).unwrap_or(Handle::NULL);
            let _ = transition(interp, result, COMPLETED, Value::Obj(task))?;
            Ok(())
        }
        _ => Ok(()),
    }
}


/// Calls `MoveNext` on a state machine held in a heap cell, in the execution
/// context it stopped in, which the cell holds beside it.
fn resume(interp: &mut Interpreter, cell: Handle) -> ExecResult<()> {
    let context = field(interp, cell, 1).as_handle().unwrap_or(Handle::NULL);
    interp.with_flow(context, |i| go_on(i, cell))
}

fn go_on(interp: &mut Interpreter, cell: Handle) -> ExecResult<()> {
    // The method may have been started, and its type made, on another thread.
    interp.loader.catch_up();
    let machine = interp
        .heap.with::<ClrObject, _>(cell, |o| o.fields.first().cloned()).flatten()
        .unwrap_or(Value::Null);
    let Some(type_id) = state_machine_type(interp, &machine) else {
        return Err(ExecutionError::InvalidProgram(
            "a suspended async method lost its state machine".into(),
        ));
    };
    let Some(move_next) = find_move_next(interp, type_id) else {
        return Err(ExecutionError::MissingImplementation(format!(
            "{} has no MoveNext, so the async method cannot resume",
            interp.loader.registry.ty(type_id).full_name()
        )));
    };
    // A struct machine (release builds) resumes through a pointer at the
    // cell's slot, so its own `stfld` writes land in the copy that will be
    // resumed next time. A class machine (debug builds) is its own `this`, as
    // in `start_state_machine`; a pointer to it reads every field as null.
    let this = if interp.loader.registry.ty(type_id).kind.is_value_like() {
        Value::Ref(rustclr_core::ByRef::Field { object: cell, slot: 0 })
    } else {
        machine
    };
    let outcome = interp.invoke(move_next, vec![this]);
    #[cfg(feature = "threads")]
    if let Err(e) = &outcome {
        // `MoveNext` catches the program's own exceptions and faults its
        // builder's task. What comes out of it is the runtime failing, and
        // the method's task will now never complete.
        interp.report_fatal(e);
    }
    outcome?;
    Ok(())
}

fn state_machine_type(interp: &mut Interpreter, machine: &Value) -> Option<TypeId> {
    match machine {
        Value::Struct(s) => Some(s.type_id),
        Value::Obj(h) => interp.type_of(*h),
        _ => None,
    }
}

/// A state machine implements `IAsyncStateMachine` explicitly, so `MoveNext`
/// may be emitted under a qualified name.
fn find_move_next(interp: &Interpreter, type_id: TypeId) -> Option<MethodId> {
    for t in interp.loader.registry.base_chain(type_id) {
        for m in &interp.loader.registry.ty(t).methods {
            let info = interp.loader.registry.method(*m);
            if info.signature.params.is_empty()
                && matches!(info.kind, MethodKind::Il(_))
                && (info.name == "MoveNext" || info.name.ends_with(".MoveNext"))
            {
                return Some(*m);
            }
        }
    }
    None
}

/// The task a value refers to, whatever wrapper it arrived in.
fn as_task(interp: &mut Interpreter, args: &[Value], index: usize) -> ExecResult<Handle> {
    let v = arg(interp, args, index)?;
    v.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)
}

/// Reads a finished task's value the way `await` does: a fault rethrows the
/// original exception, a cancellation throws `TaskCanceledException`.
fn result_of(interp: &mut Interpreter, task: Handle) -> ExecResult<Value> {
    observe(interp, task, false)
}

/// Reads a finished task's value the way `Wait()` and `Result` do: the
/// exception arrives wrapped in an `AggregateException`.
///
/// The two differ on .NET and code relies on the difference — a `catch
/// (AggregateException)` around `.Wait()` catches nothing if the inner
/// exception arrives bare.
fn result_of_blocking(interp: &mut Interpreter, task: Handle) -> ExecResult<Value> {
    observe(interp, task, true)
}

fn observe(interp: &mut Interpreter, task: Handle, wrapped: bool) -> ExecResult<Value> {
    settle(interp, task)?;
    // Its result may be of a type made on the thread that ran it.
    interp.loader.catch_up();
    match status_of(interp, task) {
        FAULTED | CANCELED => {
            match exceptions_of(interp, task).as_slice() {
                // Rethrow the original instance, so `catch` sees the exception
                // the failing task actually threw rather than a stand-in.
                failed if wrapped && !failed.is_empty() => {
                    // Waiting for a canceled task says so, whatever it threw.
                    let canceled = status_of(interp, task) == CANCELED && !crate::exceptions::is_task_canceled(interp, failed[0]);
                    let outer = if canceled {
                        let source = crate::exceptions::token_of(interp, failed[0]);
                        let mut error = crate::exceptions::canceled(interp, true, "A task was canceled.", source);
                        let one = interp.materialise_exception(&mut error);
                        interp.with_roots(&[Value::Obj(one)], |i| aggregate(i, &[one]))
                    } else {
                        aggregate(interp, failed)
                    };
                    Err(rethrow(interp, outer))
                }
                [object, ..] => Err(rethrow(interp, *object)),
                [] => Err(ExecutionError::exception(
                    ClrExceptionKind::InvalidOperation,
                    "A task failed without recording an exception.",
                )),
            }
        }
        COMPLETED => Ok(field(interp, task, RESULT)),
        // Nothing else can run to complete it: see the module note on
        // asynchrony being synchronous.
        _ => Err(ExecutionError::exception(
            ClrExceptionKind::InvalidOperation,
            "This task never completed. Asynchrony is synchronous on this runtime, so a task \
             awaited before anything completes it cannot make progress. See docs/limitations.md.",
        )),
    }
}

/// What `ConfigureAwait` answers: the task, which awaited as a configured one
/// goes on anywhere, or one that stands for it where `ConfigureAwaitOptions`
/// ask for more. `true` is `ContinueOnCapturedContext`.
fn configured(interp: &mut Interpreter, task: Handle, asked: i32) -> ExecResult<Handle> {
    let status = status_of(interp, task);
    let posts = asked & 1 != 0 && !posting(interp).is_null();
    let quiet = asked & 2 != 0 && status != COMPLETED;
    let yields = asked & 4 != 0;
    if !quiet && !yields && !(posts && status == PENDING) {
        return Ok(task);
    }
    interp.with_roots(&[Value::Obj(task)], |i| {
        let seen = new_task(i, !quiet);
        set_field(i, seen, OPTIONS, Value::I32(if posts { POSTS } else { 0 } | if yields { YIELDS } else { 0 }));
        i.with_roots(&[Value::Obj(seen)], |i| {
            let entry = i.alloc_value_array(2);
            let kind = if quiet { ENTRY_QUIET } else { ENTRY_UNWRAP };
            crate::collections::with_values(i, entry, |v| *v = alloc::vec![Value::I32(kind), Value::Obj(seen)]);
            match add_continuation(i, task, Value::Obj(entry)) {
                true => run_here(i, task, entry),
                false => Ok(()),
            }
        })?;
        Ok(seen)
    })
}

fn register_task(interp: &mut Interpreter) {
    for name in [format!("{TASKS}.Task"), format!("{TASKS}.Task`1")] {
        let name: &'static str = Box::leak(name.into_boxed_str());

        // The awaiter *is* the task: both are a single reference, and every
        // awaiter member here reads through it.
        interp.register_native(key(name, "GetAwaiter()"), |i, a| {
            Ok(Some(Value::Obj(as_task(i, a, 0)?)))
        });
        for member in ["ConfigureAwait(bool)", "ConfigureAwait/1"] {
            interp.register_native(key(name, member), |i, a| {
                let task = as_task(i, a, 0)?;
                let asked = arg_i32(i, a, 1)?;
                Ok(Some(Value::Obj(configured(i, task, asked)?)))
            });
        }

        interp.register_native(key(name, "get_Result()"), |i, a| {
            let task = as_task(i, a, 0)?;
            Ok(Some(result_of_blocking(i, task)?))
        });
        interp.register_native(key(name, "get_IsCompleted()"), |i, a| {
            let task = as_task(i, a, 0)?;
            Ok(Some(Value::I32((status_of(i, task) != PENDING) as i32)))
        });
        interp.register_native(key(name, "get_IsCompletedSuccessfully()"), |i, a| {
            let task = as_task(i, a, 0)?;
            Ok(Some(Value::I32((status_of(i, task) == COMPLETED) as i32)))
        });
        interp.register_native(key(name, "get_IsFaulted()"), |i, a| {
            let task = as_task(i, a, 0)?;
            Ok(Some(Value::I32((status_of(i, task) == FAULTED) as i32)))
        });
        interp.register_native(key(name, "get_IsCanceled()"), |i, a| {
            let task = as_task(i, a, 0)?;
            Ok(Some(Value::I32((status_of(i, task) == CANCELED) as i32)))
        });
        // `Exception` is the `AggregateException` for a fault and null for a
        // cancellation — a cancelled task has not *failed*.
        interp.register_native(key(name, "get_Exception()"), |i, a| {
            let task = as_task(i, a, 0)?;
            if status_of(i, task) != FAULTED {
                return Ok(Some(Value::Null));
            }
            match exceptions_of(i, task).as_slice() {
                [] => Ok(Some(Value::Null)),
                failed => Ok(Some(Value::Obj(aggregate(i, failed)))),
            }
        });
        // `TaskStatus`: RanToCompletion 5, Canceled 6, Faulted 7. A pending
        // task reports WaitingForActivation (1), which is what .NET reports for
        // a promise-style task — an `async` method or a completion source. A
        // `Task.Run` body already running would say Running (3) there.
        interp.register_native(key(name, "get_Status()"), |i, a| {
            let task = as_task(i, a, 0)?;
            Ok(Some(Value::I32(match status_of(i, task) {
                COMPLETED => 5,
                CANCELED => 6,
                FAULTED => 7,
                // One made with `new` was told what it is; see `source_of`.
                _ => match field(i, task, OPTIONS).as_i32().unwrap_or(0) >> SAID_SHIFT {
                    0 => 1,
                    said => said - 1,
                },
            })))
        });
        interp.register_native(key(name, "Wait()"), |i, a| {
            let task = as_task(i, a, 0)?;
            result_of_blocking(i, task)?;
            Ok(None)
        });
        // `Wait(milliseconds)` and `Wait(TimeSpan)` give up at the deadline
        // and say so; only a task that *finished* rethrows.
        for member in ["Wait(int)", "Wait(System.TimeSpan)"] {
            interp.register_native(key(name, member), |i, a| {
                let task = as_task(i, a, 0)?;
                let millis = timeout_millis(i, a, 1)?;
                if !settle_within(i, task, millis)? {
                    return Ok(Some(Value::I32(0)));
                }
                result_of_blocking(i, task)?;
                Ok(Some(Value::I32(1)))
            });
        }
        // `ContinueWith(Action<Task>)` and `ContinueWith(Func<Task, T>)`, plus
        // the overloads adding a token, options or scheduler — which run the
        // continuation the same way, since this runtime has one scheduler.
        for member in ["ContinueWith/1", "ContinueWith/2", "ContinueWith/3", "ContinueWith/4", "ContinueWith/5"] {
            interp.register_native(key(name, member), continue_with);
        }
    }

    // Statics. `Task.Run` invokes its delegate at once — see the module note.
    interp.register_native(key(&format!("{TASKS}.Task"), "get_CompletedTask()"), |i, _a| {
        let task = new_task(i, false);
        set_field(i, task, STATUS, Value::I32(COMPLETED));
        Ok(Some(Value::Obj(task)))
    });
    interp.register_native(key(&format!("{TASKS}.Task"), "FromResult/1"), |i, a| {
        let value = arg(i, a, 0)?;
        Ok(Some(Value::Obj(completed_task(i, value))))
    });
    // `Task.FromException(e)` and `Task.FromException<T>(e)`: one key, since
    // generic methods are erased and both take one argument.
    interp.register_native(key(&format!("{TASKS}.Task"), "FromException/1"), |i, a| {
        let exception = arg(i, a, 0)?;
        if exception.is_null() {
            return Err(ExecutionError::exception(
                ClrExceptionKind::ArgumentNull,
                "Value cannot be null. (Parameter 'exception')",
            ));
        }
        let task = new_task(i, true);
        i.with_roots(&[Value::Obj(task)], |i| fault(i, task, exception))?;
        Ok(Some(Value::Obj(task)))
    });
    // `Task.FromCanceled(token)` / `FromCanceled<T>(token)`: one key, erased.
    interp.register_native(key(&format!("{TASKS}.Task"), "FromCanceled/1"), |i, a| {
        let source = a.first().and_then(|t| t.as_handle()).unwrap_or(Handle::NULL);
        let task = new_task(i, true);
        i.with_roots(&[Value::Obj(task)], |i| cancel(i, task, source))?;
        Ok(Some(Value::Obj(task)))
    });
    // `Task.Delay` hands back a *pending* task and arms a timer, so
    // `var d = Task.Delay(500); Work(); await d;` overlaps the two. Sleeping
    // the caller here instead would make every delay a stop.
    //
    // One timer thread serves every outstanding delay; the completion runs on a
    // pool worker like any other job.
    #[cfg(feature = "threads")]
    interp.register_native(key(&format!("{TASKS}.Task"), "Delay(int)"), |i, a| {
        let ms = arg_i32(i, a, 0)?.max(0) as u64;
        let task = new_task(i, false);
        delay_then(i, ms, task);
        Ok(Some(Value::Obj(task)))
    });
    // Without threads the host's event loop is the timer; a host with none has
    // nothing to overlap with, so the delay is a sleep and the task comes back
    // finished. See `timers`.
    #[cfg(not(feature = "threads"))]
    interp.register_native(key(&format!("{TASKS}.Task"), "Delay(int)"), |i, a| {
        let ms = arg_i32(i, a, 0)?;
        let task = new_task(i, false);
        // `Timeout.Infinite` never completes.
        if ms >= 0 {
            delay_then(i, ms as u64, task);
        }
        Ok(Some(Value::Obj(task)))
    });
    interp.register_native(key(&format!("{TASKS}.Task"), "Yield()"), |i, _a| {
        let task = new_task(i, false);
        set_field(i, task, STATUS, Value::I32(COMPLETED));
        Ok(Some(Value::Obj(task)))
    });
    interp.register_native(key(&format!("{TASKS}.Task"), "Run/1"), run_delegate);
    interp.register_native(key(&format!("{TASKS}.Task"), "Run/2"), run_delegate);

    interp.register_native(key(&format!("{TASKS}.Task"), "WhenAll/1"), when_all);
    // `WhenAny` hands back a task that completes with whichever of the set
    // finishes first. It does not wait: each task gets a waiting-list entry
    // pointing at the result, and the first to finish completes it.
    for member in ["WhenAny/1", "WhenAny/2"] {
        interp.register_native(key(&format!("{TASKS}.Task"), member), |i, a| {
            let mut tasks = Vec::new();
            for n in 0..a.len() {
                let value = arg(i, a, n)?;
                match value.as_handle().filter(|h| !h.is_null()) {
                    Some(h) if is_task(i, h) => tasks.push(Value::Obj(h)),
                    // An array, a list or a span of tasks.
                    _ => tasks.extend(awaited_tasks(i, &value)?),
                }
            }
            if tasks.is_empty() {
                return Err(ExecutionError::exception(
                    ClrExceptionKind::Argument,
                    "The tasks argument contained no tasks.",
                ));
            }
            let result = new_task(i, true);
            i.with_roots(&[Value::Obj(result)], |i| {
                for t in &tasks {
                    let Some(h) = t.as_handle().filter(|h| !h.is_null()) else { continue };
                    let entry = i.alloc_value_array(2);
                    crate::collections::with_values(i, entry, |v| {
                        v[0] = Value::I32(ENTRY_WHEN_ANY);
                        v[1] = Value::Obj(result);
                    });
                    if add_continuation(i, h, Value::Obj(entry)) {
                        // Already finished: it wins, unless an earlier one did.
                        let _ = transition(i, result, COMPLETED, Value::Obj(h))?;
                        break;
                    }
                }
                Ok::<_, ExecutionError>(())
            })?;
            Ok(Some(Value::Obj(result)))
        });
    }
    for member in [
        "Delay(System.TimeSpan)",
        "Delay/1",
        "Delay(int,System.Threading.CancellationToken)",
        "Delay(System.TimeSpan,System.Threading.CancellationToken)",
        // A value type from another assembly renders as a token in a typed
        // key, so the two-argument overloads also bind by arity.
        "Delay/2",
    ] {
        interp.register_native(key(&format!("{TASKS}.Task"), member), delay_with);
    }
}

/// `Task.Delay` with a `TimeSpan` or a token.
///
/// The token is honoured: cancelling it cancels the delay at once rather than
/// at the deadline, which is what a program cancelling a wait is asking for.
fn delay_with(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let ms = timeout_millis(interp, args, 0)?;
    let token = if args.len() > 1 { arg(interp, args, 1)? } else { Value::Null };
    let task = new_task(interp, false);
    if crate::cancellation::token_is_canceled(interp, &token) {
        cancel(interp, task, token.as_handle().unwrap_or(Handle::NULL))?;
        return Ok(Some(Value::Obj(task)));
    }
    crate::cancellation::cancel_task_on(interp, &token, task)?;
    if let Some(ms) = ms {
        delay_then(interp, ms, task);
    }
    Ok(Some(Value::Obj(task)))
}

#[cfg(feature = "threads")]
pub(crate) fn delay_then(interp: &mut Interpreter, ms: u64, task: Handle) {
    queue_rooted(interp, core::time::Duration::from_millis(ms), &[task], move |worker| {
        let _ = transition(worker, task, COMPLETED, Value::Null);
    });
}

#[cfg(not(feature = "threads"))]
pub(crate) fn delay_then(interp: &mut Interpreter, ms: u64, task: Handle) {
    if ms > 0 && crate::timers::arm(interp, ms, task, crate::timers::Due::CompleteTask) {
        return;
    }
    sleep_millis(interp, ms);
    let _ = transition(interp, task, COMPLETED, Value::Null);
}

/// A delay's time has come. A delay cancelled meanwhile stays cancelled.
#[cfg(not(feature = "threads"))]
pub(crate) fn complete_delay(interp: &mut Interpreter, task: Handle) -> ExecResult<()> {
    transition(interp, task, COMPLETED, Value::Null).map(|_| ())
}

/// A timeout argument in milliseconds: an `int`, or a `TimeSpan` (ticks).
/// `None` is infinite (`-1`, `Timeout.Infinite`, `Timeout.InfiniteTimeSpan`).
fn timeout_millis(interp: &mut Interpreter, args: &[Value], index: usize) -> ExecResult<Option<u64>> {
    let value = arg(interp, args, index)?;
    // A `TimeSpan` is ticks in a 64-bit slot; an `int` is milliseconds in a
    // 32-bit one. The slot's shape says which overload this is.
    let millis = match value {
        Value::I64(ticks) => {
            if ticks < 0 {
                -1
            } else {
                ticks / 10_000
            }
        }
        other => other.as_i32().map(i64::from).unwrap_or(0),
    };
    if millis < 0 {
        return Ok(None);
    }
    Ok(Some(millis as u64))
}

/// `ContinueWith`: a new task that runs `body(antecedent)` once the
/// antecedent is final, however it got there.
/// `[ENTRY_CONTINUE_WITH, body, result, options, state or itself, context,
/// posting]`.
fn continue_with(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let antecedent = as_task(interp, args, 0)?;
    let body = arg(interp, args, 1)?;
    if body.is_null() {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'continuationAction')"));
    }
    let Extras { options, state, token, posting } = extras(interp, args, 2)?;
    let result = new_task(interp, true);
    let entry = interp.with_roots(&[Value::Obj(result), body.clone(), state.clone().unwrap_or(Value::Null)], |i| {
        let entry = i.alloc_value_array(7);
        let context = Value::Obj(i.flow.captured());
        crate::collections::with_values(i, entry, |v| {
            v[6] = Value::Obj(posting);
            v[5] = context;
            v[0] = Value::I32(ENTRY_CONTINUE_WITH);
            v[1] = body.clone();
            v[2] = Value::Obj(result);
            v[3] = Value::I32(options);
            v[4] = state.unwrap_or(Value::Obj(entry));
        });
        entry
    });
    interp.with_roots(&[Value::Obj(entry), Value::Obj(result)], |i| {
        if crate::cancellation::token_is_canceled(i, &token) {
            return cancel(i, result, token.as_handle().unwrap_or(Handle::NULL)).map(|_| ());
        }
        crate::cancellation::cancel_task_on(i, &token, result)?;
        if options & ATTACHED_TO_PARENT != 0 {
            attach(i, result);
        }
        match add_continuation(i, antecedent, Value::Obj(entry)) {
            true => run_entry(i, antecedent, entry),
            false => Ok(()),
        }
    })?;
    Ok(Some(Value::Obj(result)))
}

/// `Task.WhenAll`: a task for the end of all of them. Nothing waits here: the
/// tasks share an entry that counts them, and the last to finish settles it.
fn when_all(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let source = arg(interp, args, 0)?;
    let refuse = |kind, message: &str| Err(ExecutionError::exception(kind, message));
    if source.is_null() {
        return refuse(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'tasks')");
    }
    let tasks = awaited_tasks(interp, &source)?;
    if tasks.iter().any(Value::is_null) {
        return refuse(ClrExceptionKind::Argument, "The tasks argument included a null value. (Parameter 'tasks')");
    }
    // `WhenAll<T>` yields a `T[]`; over plain tasks there is nothing to give.
    let element = interp.current_native_method().and_then(|m| interp.loader.registry.method(m).generic_args.first().copied());
    interp.with_roots(&tasks, |i| {
        let result = new_task(i, element.is_some());
        i.with_roots(&[Value::Obj(result)], |i| {
            let all = i.alloc_value_array(0);
            crate::collections::with_values(i, all, |v| *v = tasks.clone());
            let entry = i.with_roots(&[Value::Obj(all)], |i| i.alloc_value_array(5));
            crate::collections::with_values(i, entry, |v| {
                v[0] = Value::I32(ENTRY_WHEN_ALL);
                v[1] = Value::Obj(result);
                v[2] = Value::Obj(all);
                // One more than there are, until all have the entry.
                v[3] = Value::I32(tasks.len() as i32 + 1);
                v[4] = Value::I32(element.map_or(-1, |e| e.0 as i32));
            });
            i.with_roots(&[Value::Obj(entry)], |i| {
                for task in tasks.iter().filter_map(Value::as_handle) {
                    if add_continuation(i, task, Value::Obj(entry)) {
                        one_fewer(i, entry)?;
                    }
                }
                one_fewer(i, entry)
            })
        })?;
        Ok(Some(Value::Obj(result)))
    })
}

/// One of the tasks of a [`when_all`] has finished.
fn one_fewer(interp: &mut Interpreter, entry: Handle) -> ExecResult<()> {
    let left = crate::collections::with_values(interp, entry, |v| {
        let left = v[3].as_i32().unwrap_or(0) - 1;
        v[3] = Value::I32(left);
        (left == 0).then(|| (v[1].clone(), v[2].clone(), v[4].as_i32().unwrap_or(-1)))
    });
    let Some((Value::Obj(result), Value::Obj(all), element)) = left.flatten() else { return Ok(()) };
    interp.with_roots(&[Value::Obj(result), Value::Obj(all)], |i| {
        let tasks: Vec<Handle> = crate::collections::elements(i, all).iter().filter_map(Value::as_handle).collect();
        let failed: Vec<Value> = tasks.iter().filter(|t| status_of(i, **t) == FAULTED).flat_map(|t| exceptions_of(i, *t)).map(Value::Obj).collect();
        if !failed.is_empty() {
            let payload = exceptions(i, failed);
            return transition(i, result, FAULTED, payload).map(|_| ());
        }
        if let Some(canceled) = tasks.iter().find(|t| status_of(i, **t) == CANCELED) {
            let payload = field(i, *canceled, EXCEPTION);
            return transition(i, result, CANCELED, payload).map(|_| ());
        }
        if element < 0 {
            return transition(i, result, COMPLETED, Value::Null).map(|_| ());
        }
        let results: Vec<Value> = tasks.iter().map(|t| field(i, *t, RESULT)).collect();
        let array = i.alloc_array(rustclr_core::types::TypeId(element as u32), results.len());
        i.heap.with_mut::<rustclr_core::ClrArray, _>(array, |arr| {
            for (n, v) in results.iter().enumerate() {
                arr.storage.set(n, v);
            }
        });
        transition(i, result, COMPLETED, Value::Obj(array)).map(|_| ())
    })
}

/// What a faulted task keeps for `failed`: the exception, or an array of them.
fn exceptions(interp: &mut Interpreter, failed: Vec<Value>) -> Value {
    if let [one] = failed.as_slice() {
        return one.clone();
    }
    interp.with_roots(&failed, |i| {
        let list = i.alloc_value_array(0);
        crate::collections::with_values(i, list, |v| *v = failed.clone());
        Value::Obj(list)
    })
}

/// The exceptions a faulted or canceled task has.
fn exceptions_of(interp: &Interpreter, task: Handle) -> Vec<Handle> {
    let Some(kept) = field(interp, task, EXCEPTION).as_handle().filter(|h| !h.is_null()) else { return Vec::new() };
    match interp.heap.with::<rustclr_core::ClrArray, _>(kept, |_| ()).is_some() {
        true => crate::collections::elements(interp, kept).iter().filter_map(Value::as_handle).collect(),
        false => alloc::vec![kept],
    }
}

/// `SetException(e)` and `SetException(IEnumerable<Exception>)`, one key.
fn given_exceptions(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Value> {
    let value = arg(interp, args, 1)?;
    let given = crate::runtime::exceptions_in(interp, &value)?;
    if given.is_empty() {
        return Err(ExecutionError::exception(ClrExceptionKind::Argument, "The exceptions collection was empty. (Parameter 'exceptions')"));
    }
    Ok(exceptions(interp, given.into_iter().map(Value::Obj).collect()))
}

/// Queues work for after `delay`, keeping `handles` alive until it has run.
///
/// A queued job holds its handles in a Rust closure, which no collection can
/// see — so without a pin, an object reachable only from a job still waiting
/// in the queue is swept, and the job finds a dead handle when it runs.
#[cfg(feature = "threads")]
pub(crate) fn queue_rooted(
    interp: &mut Interpreter,
    delay: core::time::Duration,
    handles: &[Handle],
    job: impl FnOnce(&mut Interpreter) + Send + 'static,
) {
    interp.heap.pin_all(handles);
    let pinned: Vec<Handle> = handles.to_vec();
    let run = Box::new(move |worker: &mut Interpreter| {
        job(worker);
        worker.heap.unpin_all(&pinned);
    });
    if delay.is_zero() {
        interp.queue_work(run);
    } else {
        interp.queue_work_after(delay, run);
    }
}

/// `Task.Run(Func<T>)` / `Task.Run(Action)`.
/// `Task.Run(() => …)` — starts the body on another thread.
///
/// The task is handed back pending, with the id of the thread running it. Every
/// way of observing a task — `Result`, `Wait`, `WaitAll`, an awaiter's
/// `IsCompleted` — settles it first, so the body has finished before anything
/// can see the answer.
///
/// This is real overlap between `Task.Run` and whatever the caller does next.
/// It is *not* `async`/`await` overlapping: an `async` method still runs its
/// body inline, and an `await` blocks rather than suspending. Starting several
/// tasks and awaiting them afterwards genuinely runs them at once; awaiting one
/// inside a loop does not.
fn run_delegate(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let body = args.first().cloned().unwrap_or(Value::Null);
    if body.is_null() {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'action')"));
    }
    // `Task.Run(body, token)` is static: its body is argument 0.
    let token = args.get(1).cloned().unwrap_or(Value::Null);
    start(interp, body, Extras { options: DENY_CHILD_ATTACH, state: None, token, posting: Handle::NULL }, true)
}

/// Of `TaskCreationOptions`.
const ATTACHED_TO_PARENT: i32 = 4;
const DENY_CHILD_ATTACH: i32 = 8;

/// What the overloads that start a body have besides it. Of the scheduler some
/// take only `FromCurrentSynchronizationContext` counts: else there is one.
pub(crate) struct Extras {
    pub options: i32,
    /// What the body is given, declared an `object`.
    pub state: Option<Value>,
    pub token: Value,
    /// The synchronization context to run on, null for the pool.
    pub posting: Handle,
}

/// Whether a place is a task scheduler's, not a synchronization context a
/// program set (`QueuedByScheduler` in RustBCL.Framework).
pub(crate) fn queues(interp: &Interpreter, place: Handle) -> bool {
    !place.is_null()
        && interp.peek_type_of(place).is_some_and(|t| {
            let ty = interp.loader.registry.ty(t);
            ty.name == "QueuedByScheduler" && ty.namespace == "System.Threading.Tasks"
        })
}

pub(crate) fn register_schedulers(interp: &mut Interpreter) {
    const SCHEDULER: &str = "System.Threading.Tasks.TaskScheduler";
    // After `SynchronizationContext`'s own field.
    const OF: usize = 1;
    interp.register_native(format!("{SCHEDULER}::Place()"), |i, _a| Ok(Some(Value::Obj(i.flow.posting))));
    interp.register_native(format!("{SCHEDULER}::Running()"), |i, _a| {
        let place = i.flow.posting;
        Ok(Some(if queues(i, place) { field(i, place, OF) } else { Value::Null }))
    });
    interp.register_native(format!("{SCHEDULER}::PlaceFor/2"), |i, a| {
        let (scheduler, queue) = (arg(i, a, 0)?, arg(i, a, 1)?);
        let Some(t) = i.loader.type_or_offer("System.Threading.Tasks.QueuedByScheduler")? else {
            return Err(ExecutionError::MissingImplementation("task schedulers need RustBCL.Framework".into()));
        };
        i.with_roots(&[scheduler.clone(), queue.clone()], |i| {
            let place = i.alloc_object(t);
            set_field(i, place, OF, scheduler.clone());
            set_field(i, place, OF + 1, queue.clone());
            Ok(Some(Value::Obj(place)))
        })
    });
}

/// Reads them from the arguments of the running native, from `first` on.
pub(crate) fn extras(interp: &mut Interpreter, args: &[Value], first: usize) -> ExecResult<Extras> {
    let mut out = Extras { options: 0, state: None, token: Value::Null, posting: Handle::NULL };
    // Without a scheduler of its own a task goes where the running one is.
    if queues(interp, interp.flow.posting) {
        out.posting = interp.flow.posting;
    }
    let factory = args.first().and_then(|v| v.as_handle()).filter(|h| !h.is_null() && interp.type_of(*h).is_some_and(|t| interp.loader.registry.ty(t).name == "TaskFactory"));
    if let Some(factory) = factory {
        if let Some(scheduler) = field(interp, factory, 0).as_handle().filter(|h| !h.is_null()) {
            out.posting = field_handle(interp, scheduler, 0);
        }
        out.token = field(interp, factory, 1);
        out.options = field(interp, factory, 2).as_i32().unwrap_or(0);
    }
    let Some(method) = interp.current_native_method().filter(|_| args.len() > first) else { return Ok(out) };
    let info = interp.loader.registry.method(method);
    let (assembly, params, this) = (info.assembly, info.signature.params.clone(), info.signature.has_this as usize);
    for (n, param) in params.iter().enumerate() {
        if n + this < first {
            continue;
        }
        let Some(ty) = interp.loader.reflect_type_sig(assembly, param) else { continue };
        let value = arg(interp, args, n + this)?;
        match interp.loader.registry.ty(ty).name.as_str() {
            "TaskContinuationOptions" | "TaskCreationOptions" => out.options = value.as_i32().unwrap_or(0),
            "CancellationToken" => out.token = value,
            "Object" => out.state = Some(value),
            "TaskScheduler" => {
                let given = value.as_handle().filter(|h| !h.is_null());
                if let Some(scheduler) = given {
                    out.posting = field_handle(interp, scheduler, 0);
                }
            }
            _ => {}
        }
    }
    Ok(out)
}

/// Starts `body` as a task: `Task.Run`, and `StartNew`, which does not unwrap
/// the task an async body answers.
pub(crate) fn start(interp: &mut Interpreter, body: Value, extras: Extras, unwrap: bool) -> ExecResult<Option<Value>> {
    let task = new_task(interp, true);
    interp.with_roots(&[Value::Obj(task)], |i| {
        if crate::cancellation::token_is_canceled(i, &extras.token) {
            return cancel(i, task, extras.token.as_handle().unwrap_or(Handle::NULL)).map(|_| ());
        }
        if extras.options & ATTACHED_TO_PARENT != 0 {
            attach(i, task);
        }
        let state = extras.state.clone().unwrap_or(Value::Null);
        if !unwrap && (!state.is_null() || extras.options != 0) {
            let given = vec![Value::Obj(task), state, Value::I32(extras.options)];
            crate::gaps::forward_static(i, "RustBCL.Members.System_Threading_Tasks_Task", "Started", given, false)?;
        }
        if !extras.posting.is_null() {
            let place = extras.posting;
            let entry = i.alloc_value_array(7);
            crate::collections::with_values(i, entry, |v| {
                *v = alloc::vec![
                    Value::I32(ENTRY_START),
                    body.clone(),
                    extras.state.clone().unwrap_or(Value::Obj(entry)),
                    Value::Obj(task),
                    Value::I32(extras.options),
                    Value::I32(unwrap as i32),
                    extras.token.clone(),
                ]
            });
            return post(i, place, task, entry);
        }
        // Queued on the pool rather than given a thread of its own. A thousand
        // tasks used to mean a thousand OS threads, each paying for a copy of
        // the loader on the way up; now they share one worker per core.
        // The task and the delegate are pinned while queued: the closure is the
        // only thing holding the delegate, and nothing a collection can see.
        #[cfg(feature = "threads")]
        {
            let mut held = alloc::vec![task];
            held.extend([Some(&body), extras.state.as_ref(), Some(&extras.token)].into_iter().flatten().filter_map(Value::as_handle).filter(|h| !h.is_null()));
            queue_rooted(i, core::time::Duration::ZERO, &held, move |worker| run_started(worker, task, &body, extras, unwrap));
        }
        // Without threads the body runs where it is created.
        #[cfg(not(feature = "threads"))]
        run_started(i, task, &body, extras, unwrap);
        Ok(())
    })?;
    Ok(Some(Value::Obj(task)))
}

/// Runs the body of a started task and gives the task its outcome.
fn run_started(interp: &mut Interpreter, task: Handle, body: &Value, extras: Extras, unwrap: bool) {
    let source = extras.token.as_handle().unwrap_or(Handle::NULL);
    let outcome = if crate::cancellation::token_is_canceled(interp, &extras.token) {
        cancel(interp, task, source).map(|_| ())
    } else {
        let given: Vec<Value> = extras.state.into_iter().collect();
        let before = enter(interp, task, extras.options);
        let result = invoke_delegate(interp, body, &given);
        leave(interp, before);
        match result {
            Ok(value) if !unwrap => finish(interp, task, COMPLETED, value),
            Ok(value) => {
                // `Task.Run(async () => ...)` hands back a task, and .NET's
                // overload unwraps it: the caller gets `Task<int>`, not
                // `Task<Task<int>>`. Completing with the inner task itself
                // would give a caller reading `Result` the task object.
                unwrap_into(interp, value, task)
            }
            // A failure inside the delegate becomes a faulted task rather than
            // escaping the worker, which is what `await` expects to observe.
            Err(e) => {
                let exception = exception_value(interp, &e);
                let of_token = !source.is_null() && exception.as_handle().is_some_and(|h| crate::exceptions::token_of(interp, h) == source);
                // Of `Task.Run(async () => ...)`, any cancellation is one.
                let any = unwrap && exception.as_handle().is_some_and(|h| crate::exceptions::is_canceled(interp, h));
                let status = if any || of_token && crate::cancellation::token_is_canceled(interp, &Value::Obj(source)) { CANCELED } else { FAULTED };
                finish(interp, task, status, exception)
            }
        }
    };
    // Nothing above this can report an error anywhere useful -- the caller is
    // elsewhere by now -- and a task that ends up neither completed nor faulted
    // would hang whoever awaits it.
    if outcome.is_err() {
        let _ = fault(interp, task, Value::Null);
    }
}

// -- a task's children --------------------------------------------------------

/// Slots of a task's family, which its `RESULT` holds while it runs: how much
/// it still waits for (its own body is one), what failed of its children, and
/// how its body ended.
const FAMILY_LEFT: usize = 0;
const FAMILY_FAILED: usize = 1;
const FAMILY_STATUS: usize = 2;
const FAMILY_PAYLOAD: usize = 3;

/// The task this thread was running, and whether it had children.
pub(crate) type Running = (Handle, bool);

/// Makes `task` the one this thread runs.
pub(crate) fn enter(interp: &mut Interpreter, task: Handle, options: i32) -> Running {
    core::mem::replace(&mut interp.running_task, (task, options & DENY_CHILD_ATTACH != 0))
}

pub(crate) fn leave(interp: &mut Interpreter, before: Running) {
    interp.running_task = before;
}

/// Makes the task just made a child of the one running, which then ends when
/// its children have.
pub(crate) fn attach(interp: &mut Interpreter, child: Handle) {
    let (parent, denied) = interp.running_task;
    if parent.is_null() || denied || status_of(interp, parent) != PENDING {
        return;
    }
    interp.with_roots(&[Value::Obj(child), Value::Obj(parent)], |i| {
        // Only the thread that runs the parent comes here.
        let mut family = field_handle(i, parent, RESULT);
        if family.is_null() {
            let failed = i.alloc_value_array(0);
            family = i.with_roots(&[Value::Obj(failed)], |i| i.alloc_value_array(4));
            crate::collections::with_values(i, family, |v| {
                v[FAMILY_LEFT] = Value::I32(1);
                v[FAMILY_FAILED] = Value::Obj(failed);
            });
            set_field(i, parent, RESULT, Value::Obj(family));
        }
        crate::collections::with_values(i, family, |v| v[FAMILY_LEFT] = Value::I32(v[FAMILY_LEFT].as_i32().unwrap_or(0) + 1));
        let entry = i.alloc_value_array(2);
        crate::collections::with_values(i, entry, |v| {
            v[0] = Value::I32(ENTRY_CHILD);
            v[1] = Value::Obj(parent);
        });
        add_continuation(i, child, Value::Obj(entry));
    });
}

/// Gives a task the outcome its body had, once its children are done too.
pub(crate) fn finish(interp: &mut Interpreter, task: Handle, status: i32, payload: Value) -> ExecResult<()> {
    let family = field_handle(interp, task, RESULT);
    if family.is_null() || status_of(interp, task) != PENDING {
        return transition(interp, task, status, payload).map(|_| ());
    }
    let left = crate::collections::with_values(interp, family, |v| {
        v[FAMILY_STATUS] = Value::I32(status);
        v[FAMILY_PAYLOAD] = payload;
        one_less(v)
    });
    if left == Some(0) { settle_family(interp, task, family) } else { Ok(()) }
}

fn one_less(family: &mut [Value]) -> i32 {
    let left = family[FAMILY_LEFT].as_i32().unwrap_or(0) - 1;
    family[FAMILY_LEFT] = Value::I32(left);
    left
}

/// A child has ended.
fn child_done(interp: &mut Interpreter, child: Handle, parent: Handle) -> ExecResult<()> {
    let family = field_handle(interp, parent, RESULT);
    interp.with_roots(&[Value::Obj(parent), Value::Obj(family)], |i| {
        if status_of(i, child) == FAULTED {
            let failed = exceptions_of(i, child);
            let failure = Value::Obj(aggregate(i, &failed));
            let list = crate::collections::with_values(i, family, |v| v[FAMILY_FAILED].as_handle()).flatten().unwrap_or(Handle::NULL);
            crate::collections::with_values(i, list, |v| v.push(failure));
        }
        let left = crate::collections::with_values(i, family, |v| one_less(v));
        if left == Some(0) { settle_family(i, parent, family) } else { Ok(()) }
    })
}

fn settle_family(interp: &mut Interpreter, task: Handle, family: Handle) -> ExecResult<()> {
    interp.with_roots(&[Value::Obj(task), Value::Obj(family)], |i| {
        let ended = elements(i, family);
        let (mut status, mut payload) = (ended[FAMILY_STATUS].as_i32().unwrap_or(COMPLETED), ended[FAMILY_PAYLOAD].clone());
        let failed = ended[FAMILY_FAILED].as_handle().map(|h| elements(i, h)).unwrap_or_default();
        if !failed.is_empty() {
            let own = if status == FAULTED { alloc::vec![payload] } else { Vec::new() };
            payload = exceptions(i, [own, failed].concat());
            status = FAULTED;
        }
        set_field(i, task, RESULT, Value::Null);
        transition(i, task, status, payload).map(|_| ())
    })
}

/// Whether the native being serviced returns nothing.
fn returns_void(interp: &Interpreter) -> bool {
    interp
        .current_native_method()
        .map(|m| interp.loader.registry.method(m).returns_void())
        .unwrap_or(false)
}

/// Settles `outer` with whatever an async delegate returned.
///
/// `Task.Run(Func<Task<T>>)` is `Unwrap`ped by .NET: the outer task takes on
/// the inner one's outcome. That used to be done by *waiting* for the inner
/// task inside the pool job, which held a worker for the inner task's whole
/// life — an actor's message loop is such a task, and lives as long as the
/// actor. Worse, a waiting thread helps with queued work, so two such waits
/// could nest on one stack with the inner one waiting for what only the
/// outer one's return would complete. That deadlocked RustNet.Concurrency's
/// fixture one run in six. Now the outer task is settled by a continuation
/// on the inner one, and the job returns at once.
fn unwrap_into(interp: &mut Interpreter, value: Value, outer: Handle) -> ExecResult<()> {
    let inner = match value.as_handle().filter(|h| !h.is_null()) {
        Some(h) if is_task(interp, h) => h,
        _ => return complete(interp, outer, value),
    };
    let entry = interp.with_roots(&[Value::Obj(inner), Value::Obj(outer)], |i| {
        let entry = i.alloc_value_array(2);
        crate::collections::with_values(i, entry, |v| {
            v[0] = Value::I32(ENTRY_UNWRAP);
            v[1] = Value::Obj(outer);
        });
        entry
    });
    let rooted = [Value::Obj(inner), Value::Obj(outer), Value::Obj(entry)];
    interp.with_roots(&rooted, |i| {
        if add_continuation(i, inner, Value::Obj(entry)) {
            // Already final: nothing will run the entry, so do it here.
            forward_outcome(i, inner, outer)
        } else {
            Ok(())
        }
    })
}

/// Gives `outer` the final state `inner` reached: its result, its fault, or
/// its cancellation, with the same payload.
fn forward_outcome(interp: &mut Interpreter, inner: Handle, outer: Handle) -> ExecResult<()> {
    let status = status_of(interp, inner);
    let payload = match status {
        COMPLETED => field(interp, inner, RESULT),
        PENDING => {
            return Err(ExecutionError::InvalidProgram(
                "a task's continuation ran while the task was still pending".into(),
            ))
        }
        _ => field(interp, inner, EXCEPTION),
    };
    transition(interp, outer, status, payload).map(|_| ())
}

/// Waits for a task's body to finish, if one is running on another thread.
///
/// Two ways to wait, because the thread's join handle belongs to whichever
/// interpreter started it: the starter joins, and anyone else watches the
/// task's own status. Both are done from inside `blocking`, so a collection
/// does not sit waiting for a thread that is itself waiting.
#[cfg(feature = "threads")]
fn settle(interp: &mut Interpreter, task: Handle) -> ExecResult<()> {
    if status_of(interp, task) != PENDING {
        return Ok(());
    }

    // A task started by `Task.Run` names the thread running it, and the thread
    // that started it can simply join.
    if let Some(id) = field(interp, task, THREAD).as_i64() {
        if interp.owns_thread(id as u64) {
            return interp.join(id as u64);
        }
    }

    // Otherwise it is completed by somebody else: a pool worker, another
    // thread, or — for the task an `async` method returns — whichever thread
    // finishes the inner task this one is suspended on.
    //
    // Waiting *helps*: a queued job runs here rather than this thread idling.
    // Without that a pool deadlocks in the classic way, every worker blocked on
    // a task whose job is still in the queue behind it.
    //
    // And it is bounded by whether anything can still complete the task. When
    // no work is outstanding and no other thread is running, nothing ever will,
    // and saying so beats hanging.
    //
    // "Nothing can complete it" has to be *persistent* before it is believed.
    // The counters it reads are sampled without a lock, and a job that has
    // been taken off the queue but has not yet completed its task leaves a
    // window where they say idle and a completion is still coming. Treating
    // one such sample as final turned a slow task into a spurious "this task
    // never completed" — rare, and only under load.
    const IDLE_SAMPLES_BEFORE_GIVING_UP: u32 = 50;
    let mut idle = 0;
    let mut wait = rustclr_core::interp::Waiting::for_task(task);
    let mut settled = false;
    while !settled {
        if status_of(interp, task) != PENDING {
            settled = true;
            break;
        }
        if let Some(fatal) = interp.fatal_error() {
            return Err(fatal);
        }
        if interp.help_with_queued_work() {
            idle = 0;
            continue;
        }
        if interp.work_may_still_arrive() {
            idle = 0;
        } else {
            idle += 1;
            if idle >= IDLE_SAMPLES_BEFORE_GIVING_UP {
                break;
            }
        }
        interp.wait_a_turn(&mut wait);
        settled = status_of(interp, task) != PENDING;
    }

    if settled {
        Ok(())
    } else {
        Err(ExecutionError::exception(
            ClrExceptionKind::InvalidOperation,
            "This task never completed, and no thread is left that could complete it.              An async method that suspends on something nothing finishes cannot make              progress. See docs/limitations.md.",
        ))
    }
}

#[cfg(not(feature = "threads"))]
fn settle(_i: &mut Interpreter, _task: Handle) -> ExecResult<()> {
    Ok(())
}

/// Waits up to `millis` (forever for `None`) for a task to become final.
/// Answers whether it did.
///
/// Unlike [`settle`] this never concludes that nothing can complete the task:
/// a bounded wait is allowed to wait for something that never happens, and
/// the answer then is `false`, not an error.
#[cfg(feature = "threads")]
fn settle_within(interp: &mut Interpreter, task: Handle, millis: Option<u64>) -> ExecResult<bool> {
    let Some(millis) = millis else {
        settle(interp, task)?;
        return Ok(true);
    };
    let deadline = rustclr_thread::time::Instant::now() + core::time::Duration::from_millis(millis);
    let mut wait = rustclr_core::interp::Waiting::for_task(task);
    wait.until = Some(deadline);
    loop {
        if status_of(interp, task) != PENDING {
            return Ok(true);
        }
        if rustclr_thread::time::Instant::now() >= deadline {
            return Ok(false);
        }
        if interp.help_with_queued_work() {
            continue;
        }
        interp.wait_a_turn(&mut wait);
    }
}

#[cfg(not(feature = "threads"))]
fn settle_within(interp: &mut Interpreter, task: Handle, _millis: Option<u64>) -> ExecResult<bool> {
    Ok(status_of(interp, task) != PENDING)
}

/// The managed exception object an error carries, if it has one.
///
/// An error without one is the runtime failing rather than the program
/// throwing, and is reported as such: the task is still faulted, so nothing
/// waits on it forever, and the failure itself stops the program.
fn exception_value(interp: &Interpreter, error: &ExecutionError) -> Value {
    match error {
        ExecutionError::Exception { object, .. } => Value::Obj(*object),
        _ => {
            #[cfg(feature = "threads")]
            interp.report_fatal(error);
            let _ = interp;
            Value::Null
        }
    }
}

pub(crate) fn invoke_delegate(
    interp: &mut Interpreter,
    delegate: &Value,
    args: &[Value],
) -> ExecResult<Value> {
    let handle = delegate
        .as_handle()
        .filter(|h| !h.is_null())
        .ok_or_else(ExecutionError::null_reference)?;
    let targets = interp
        .heap.with::<ClrDelegate, _>(handle, |d| d.targets.clone())
        .ok_or_else(ExecutionError::null_reference)?;

    let mut result = Value::Null;
    for target in targets {
        let mut call_args = Vec::with_capacity(args.len() + 1);
        if !target.receiver.is_null() {
            call_args.push(interp.delegate_receiver(&target));
        }
        call_args.extend_from_slice(args);
        result = interp.invoke_in_construction(target.method, call_args, target.construction)?.unwrap_or(Value::Null);
    }
    Ok(result)
}

// -- the builders ------------------------------------------------------------

fn register_builders(interp: &mut Interpreter) {
    for name in [
        "AsyncTaskMethodBuilder",
        "AsyncTaskMethodBuilder`1",
        "AsyncVoidMethodBuilder",
        "AsyncValueTaskMethodBuilder",
        "AsyncValueTaskMethodBuilder`1",
        "PoolingAsyncValueTaskMethodBuilder",
        "PoolingAsyncValueTaskMethodBuilder`1",
    ] {
        let full: &'static str = Box::leak(format!("{CS}.{name}").into_boxed_str());
        let generic = name.ends_with("`1");

        // `Create()` is static and returns the builder by value. The builder's
        // single slot holds the task it will complete.
        interp.register_native(key(full, "Create()"), move |i, _a| {
            let task = new_task(i, true);
            Ok(Some(Value::Obj(task)))
        });
        let _ = generic;

        interp.register_native(key(full, "get_Task()"), |i, a| Ok(Some(arg(i, a, 0)?)));

        interp.register_native(key(full, "SetResult()"), |i, a| {
            let task = as_task(i, a, 0)?;
            complete(i, task, Value::Null)?;
            Ok(None)
        });
        interp.register_native(key(full, "SetResult(!0)"), |i, a| {
            let task = as_task(i, a, 0)?;
            let value = arg(i, a, 1)?;
            complete(i, task, value)?;
            Ok(None)
        });
        interp.register_native(key(full, "SetResult/1"), |i, a| {
            let task = as_task(i, a, 0)?;
            let value = arg(i, a, 1)?;
            complete(i, task, value)?;
            Ok(None)
        });

        interp.register_native(key(full, "SetException/1"), |i, a| {
            let task = as_task(i, a, 0)?;
            let exception = arg(i, a, 1)?;
            fail_method(i, task, exception)?;
            Ok(None)
        });

        // The state machine is already reachable through the builder's task.
        interp.register_native(key(full, "SetStateMachine/1"), |_i, _a| Ok(None));

        interp.register_native(key(full, "Start/1"), start_state_machine);
        interp.register_native(key(full, "AwaitOnCompleted/2"), await_on_completed);
        interp.register_native(key(full, "AwaitUnsafeOnCompleted/2"), await_on_completed);
    }

    // Nobody holds the task of an `async void` method: its synchronization
    // context is told that it runs and that it ended, and what it throws is
    // thrown there, or on the pool where nothing catches it. The task has the
    // context for a result meanwhile.
    let void = |member: &str| key(&format!("{CS}.AsyncVoidMethodBuilder"), member);
    interp.register_native(void("Create()"), |i, _a| {
        let task = new_task(i, true);
        let place = i.flow.posting;
        if !place.is_null() {
            set_field(i, task, RESULT, Value::Obj(place));
            i.with_roots(&[Value::Obj(task)], |i| async_step(i, "Started", alloc::vec![Value::Obj(place)]))?;
        }
        Ok(Some(Value::Obj(task)))
    });
    interp.register_native(void("SetResult()"), |i, a| {
        let task = as_task(i, a, 0)?;
        let place = field(i, task, RESULT);
        complete(i, task, Value::Null)?;
        if !place.is_null() {
            async_step(i, "Ended", alloc::vec![place])?;
        }
        Ok(None)
    });
    interp.register_native(void("SetException/1"), |i, a| {
        let task = as_task(i, a, 0)?;
        let place = field(i, task, RESULT);
        let exception = arg(i, a, 1)?;
        i.with_roots(&[place.clone(), exception.clone()], |i| {
            fail_method(i, task, exception.clone())?;
            async_step(i, "Throw", alloc::vec![place.clone(), exception.clone()])
        })?;
        Ok(None)
    });
}

/// `Start<TStateMachine>(ref TStateMachine)` — runs the body until it either
/// finishes or reaches an `await` that cannot complete immediately.
fn start_state_machine(
    interp: &mut Interpreter,
    args: &[Value],
) -> ExecResult<Option<Value>> {
    let machine_ref = args.get(1).cloned().unwrap_or(Value::Null);
    let machine = match &machine_ref {
        Value::Ref(r) => interp.load_indirect_public(r.clone())?,
        other => other.clone(),
    };
    let Some(type_id) = state_machine_type(interp, &machine) else {
        return Err(ExecutionError::InvalidProgram(
            "an async method builder was started without a state machine".into(),
        ));
    };
    let Some(move_next) = find_move_next(interp, type_id) else {
        return Err(ExecutionError::MissingImplementation(format!(
            "{} has no MoveNext",
            interp.loader.registry.ty(type_id).full_name()
        )));
    };
    // An async *method*'s state machine is a struct, and the pointer has to go
    // straight through so the body's writes to its own fields land in the
    // caller's local. An async *iterator*'s is a class — it has to outlive the
    // call to be enumerated — and there `this` is the object itself. Passing a
    // pointer-to-local for one of those makes every `ldfld` in the body read
    // from the wrong thing, which shows up as a null receiver two frames later.
    let by_value = !interp.loader.registry.ty(type_id).kind.is_value_like();
    let receiver = if by_value { machine } else { machine_ref };
    // What the method makes of the execution context is its own, and that of
    // what it calls: its caller goes on in the one it had.
    let flow = interp.flow;
    let ran = interp.with_roots(&[Value::Obj(flow.context), Value::Obj(flow.posting)], |i| i.invoke(move_next, vec![receiver]));
    interp.flow = flow;
    ran?;
    Ok(None)
}

/// `AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref awaiter, ref machine)`.
///
/// Reached only when the awaited task is still pending. The machine is copied
/// to the heap — its local is about to disappear — and registered on the task.
fn await_on_completed(
    interp: &mut Interpreter,
    args: &[Value],
) -> ExecResult<Option<Value>> {
    let awaited = arg(interp, args, 1)?;
    let machine = arg(interp, args, 2)?;

    let task = match awaited.as_handle().filter(|h| !h.is_null()) {
        Some(task) if is_task(interp, task) => Some(task),
        None if !matches!(awaited, Value::Struct(_)) => return Err(ExecutionError::null_reference()),
        _ => None,
    };

    // The state machine is copied onto the heap here, which is what makes an
    // `await` a suspension: it has to outlive the frame it was a local of.
    let object_type = interp.loader.core().object;
    let awaiter = if interp.flow.posting.is_null() { None } else { crate::extras::type_arg(interp, 0) };
    let mut cell = ClrObject::new(object_type, 3);
    cell.fields[0] = machine;
    cell.fields[1] = Value::Obj(interp.flow.captured());
    // An awaiter of the program's own decides that itself.
    cell.fields[2] = Value::Obj(if task.is_some() { posting_for(interp, awaiter, task) } else { Handle::NULL });
    let cell = interp.alloc_clr_object(cell);
    let Some(task) = task else {
        let receiver = if matches!(awaited, Value::Struct(_)) { args[1].clone() } else { awaited };
        return hand_over(interp, receiver, cell);
    };

    // Checking the status and joining the queue happen together, against
    // another thread completing the task in between — see `transition`.
    let already_done = add_continuation(interp, task, Value::Obj(cell));

    // Finished before we could queue: nothing will drain the list again, so
    // the resumption is this call's to arrange.
    if already_done {
        match field_handle(interp, cell, 2) {
            place if !place.is_null() => post(interp, place, task, cell)?,
            _ => resume_lost_race(interp, cell)?,
        }
    }
    Ok(None)
}

/// Gives an awaiter that is the program's own an `Action` that goes on with
/// the machine in `cell`.
///
/// `UnsafeOnCompleted` when it has one, as `await` prefers: that one need not
/// take the execution context along, which the machine has itself.
fn hand_over(interp: &mut Interpreter, awaiter: Value, cell: Handle) -> ExecResult<Option<Value>> {
    let roots = [awaiter.clone(), Value::Obj(cell)];
    interp.with_roots(&roots, |i| {
        let next = crate::gaps::forward_static(i, "System.Runtime.CompilerServices.AsyncStep", "After", vec![Value::Obj(cell)], false)?
            .unwrap_or(Value::Null);
        let ty = match &awaiter {
            Value::Ref(r) => match i.load_indirect_public(r.clone())? {
                Value::Struct(s) => Some(s.type_id),
                _ => None,
            },
            other => other.as_handle().and_then(|h| i.type_of(h)),
        };
        let Some(ty) = ty else { return Err(ExecutionError::null_reference()) };
        let method = match named_method(i, ty, "UnsafeOnCompleted", 1) {
            Some(m) => m,
            None => named_method(i, ty, "OnCompleted", 1).ok_or_else(|| {
                ExecutionError::MissingImplementation(format!("{} has no OnCompleted", i.loader.registry.ty(ty).full_name()))
            })?,
        };
        i.with_roots(&[next.clone()], |i| i.invoke(method, vec![awaiter.clone(), next.clone()]))?;
        Ok(None)
    })
}

/// `TaskAwaiter.OnCompleted(Action)`, for a program that drives an awaiter by
/// hand. Of a task that is over the action is queued, never run at once.
fn on_completed(interp: &mut Interpreter, args: &[Value], flows: bool) -> ExecResult<Option<Value>> {
    let awaiter = interp.current_native_method().map(|m| interp.loader.registry.method(m).declaring_type);
    let task = arg(interp, args, 0)?.as_handle().filter(|h| !h.is_null());
    let action = arg(interp, args, 1)?;
    if action.is_null() {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'continuation')"));
    }
    let place = posting_for(interp, awaiter, task);
    let entry = interp.with_roots(&[action.clone()], |i| {
        let entry = i.alloc_value_array(4);
        let context = if flows { i.flow.captured() } else { Handle::NULL };
        crate::collections::with_values(i, entry, |v| {
            *v = vec![Value::I32(ENTRY_ACTION), action.clone(), Value::Obj(context), Value::Obj(place)]
        });
        entry
    });
    let over = match task {
        Some(task) => add_continuation(interp, task, Value::Obj(entry)),
        None => true,
    };
    if over {
        resume_elsewhere(interp, task.unwrap_or(Handle::NULL), vec![Value::Obj(entry)]);
    }
    Ok(None)
}

/// Resumes a machine whose task finished between `IsCompleted` and
/// `AwaitUnsafeOnCompleted`.
///
/// Queued, not run here. Running it here nests the resumed `MoveNext` inside
/// the one that is suspending, and a loop of awaits that keeps losing the race
/// keeps nesting: `await Task.Run(…)` in a loop overflowed a worker's stack at
/// random, a few thousand iterations in. .NET queues it too — a continuation
/// that could not be added runs on the thread pool, never inline.
#[cfg(feature = "threads")]
fn resume_lost_race(interp: &mut Interpreter, cell: Handle) -> ExecResult<()> {
    queue_rooted(interp, core::time::Duration::ZERO, &[cell], move |worker| {
        let _ = resume(worker, cell);
    });
    Ok(())
}

/// Without threads no other thread can finish the task in between, so this
/// is reached only by a task that was final all along; resuming here is the
/// only option, and cannot repeat without bound.
#[cfg(not(feature = "threads"))]
fn resume_lost_race(interp: &mut Interpreter, cell: Handle) -> ExecResult<()> {
    interp.with_roots(&[Value::Obj(cell)], |i| resume(i, cell))
}

// -- awaiters ----------------------------------------------------------------

fn register_awaiters(interp: &mut Interpreter) {
    for name in [
        "TaskAwaiter",
        "TaskAwaiter`1",
        "ConfiguredTaskAwaitable+ConfiguredTaskAwaiter",
        "ConfiguredTaskAwaitable`1+ConfiguredTaskAwaiter",
        "YieldAwaitable+YieldAwaiter",
        "ValueTaskAwaiter",
        "ValueTaskAwaiter`1",
        "ConfiguredValueTaskAwaitable+ConfiguredValueTaskAwaiter",
        "ConfiguredValueTaskAwaitable`1+ConfiguredValueTaskAwaiter",
    ] {
        let full: &'static str = Box::leak(format!("{CS}.{name}").into_boxed_str());

        // An awaiter's `IsCompleted` is the gate `await` branches on, and it
        // answers honestly: `false` for a task still running.
        //
        // That is what makes `await` a suspension rather than a wait. The state
        // machine goes down `AwaitUnsafeOnCompleted`, which queues it on the
        // task and returns — so the async method returns a pending task to its
        // caller, and the thread completing the task runs the continuation.
        // Answering `true` here after blocking would be correct and would make
        // every `await` sequential.
        interp.register_native(key(full, "get_IsCompleted()"), |i, a| {
            let task = as_task(i, a, 0)?;
            let yields = field(i, task, OPTIONS).as_i32().unwrap_or(0) & YIELDS != 0;
            Ok(Some(Value::I32((status_of(i, task) != PENDING && !yields) as i32)))
        });
        interp.register_native(key(full, "GetResult()"), |i, a| {
            let task = as_task(i, a, 0)?;
            let value = result_of(i, task)?;
            // A non-generic `TaskAwaiter.GetResult()` returns void, and handing
            // back a value for a void method leaves it on the evaluation stack
            // — everything the caller reads afterwards is then off by one. The
            // awaited task still has to be settled, so the work happens either
            // way and only the answer is dropped.
            if returns_void(i) {
                return Ok(None);
            }
            Ok(Some(value))
        });
        interp.register_native(key(full, "OnCompleted/1"), |i, a| on_completed(i, a, true));
        interp.register_native(key(full, "UnsafeOnCompleted/1"), |i, a| on_completed(i, a, false));
    }

    // `await Task.Yield()` always gives the thread up: what follows is queued.
    // With one thread there is nobody to give it to.
    #[cfg(feature = "threads")]
    interp.register_native(key(&format!("{CS}.YieldAwaitable+YieldAwaiter"), "get_IsCompleted()"), |_i, _a| Ok(Some(Value::I32(0))));

    // `ConfigureAwait` and `Task.Yield` hand back the same reference, so their
    // awaitables need only produce themselves.
    for name in [
        "ConfiguredTaskAwaitable",
        "ConfiguredTaskAwaitable`1",
        "YieldAwaitable",
        "ConfiguredValueTaskAwaitable",
        "ConfiguredValueTaskAwaitable`1",
    ] {
        let full: &'static str = Box::leak(format!("{CS}.{name}").into_boxed_str());
        interp.register_native(key(full, "GetAwaiter()"), |i, a| Ok(Some(arg(i, a, 0)?)));
    }
}

// -- ValueTask ---------------------------------------------------------------

/// A `ValueTask` is represented by the task it stands for.
///
/// .NET's `ValueTask` is a struct that holds *either* a result or a `Task`,
/// so that a method which usually completes synchronously need not allocate.
/// That is an allocation optimisation, and it is the one part of the type that
/// does not survive here: this runtime represents every `ValueTask` as a task,
/// so the allocation happens anyway. Everything observable — awaiting, results,
/// exceptions, `AsTask`, `IsCompleted` — is the same, and that is what a
/// program can actually tell apart.
///
/// `default(ValueTask)` is the case worth naming. A struct's default is all
/// zeroes, which arrives here as null, and in .NET it means an *already
/// successfully completed* task rather than an absent one. So null is read as
/// completed rather than refused, which is why these do not go through
/// `as_task`.
fn register_value_task(interp: &mut Interpreter) {
    /// The members that answer the value task itself; `ConfigureAwait`, the
    /// one with an argument, may answer one that stands for it.
    fn configured_value(i: &mut Interpreter, a: &[Value], task: Handle) -> ExecResult<Value> {
        if a.len() < 2 {
            return Ok(Value::Obj(task));
        }
        let asked = arg_i32(i, a, 1)? & 1;
        configured(i, task, asked).map(Value::Obj)
    }
    register_source_wait(interp);
    for name in ["ValueTask", "ValueTask`1"] {
        let full: &'static str = Box::leak(format!("{TASKS}.{name}").into_boxed_str());

        // `new ValueTask(task)` and `new ValueTask<T>(result)`. The first hands
        // back the task; the second needs a completed task carrying the value.
        // The constructor writes *through* `this`, which is a managed pointer.
        //
        // Returning the value instead would serve `newobj` and nothing else:
        // `ValueTask<int> v = new ValueTask<int>(11)` does not compile to
        // `newobj` at all. Roslyn emits `ldloca v; ldc.i4 11; call .ctor`, so
        // the only way the local ever holds anything is a write through the
        // pointer. `newobj` reads the same slot back out of its cell, so one
        // shape covers both.
        for ctor in [".ctor/1", ".ctor/2"] {
            interp.register_native(key(full, ctor), |i, a| {
                let source = arg(i, a, 1)?;
                let task = match source.as_handle().filter(|h| !h.is_null()) {
                    // `new ValueTask(task)` stands for that task.
                    Some(h) if is_task(i, h) => h,
                    // `new ValueTask<T>(source, token)` — an `IValueTaskSource`.
                    // An async iterator's `MoveNextAsync` returns this shape,
                    // with the state machine as its own source. Settled, it
                    // is read now; pending, it is waited for — see
                    // `task_for_source`.
                    Some(h) if a.len() > 2 => {
                        let token = arg(i, a, 2)?;
                        task_for_source(i, h, token)?
                    }
                    // `new ValueTask<T>(result)` wraps a value already in hand.
                    _ => {
                        let t = new_task(i, true);
                        complete(i, t, source)?;
                        t
                    }
                };
                if let Some(Value::Ref(r)) = a.first() {
                    i.store_indirect_public(r.clone(), Value::Obj(task))?;
                }
                Ok(None)
            });
        }

        // One task behind both, or neither has one (`default`). Two that were
        // made from equal results are told apart here, unlike on .NET.
        for name in ["op_Equality/2", "Equals/1"] {
            interp.register_native(key(full, name), |i, a| Ok(Some(Value::I32(same_task(i, a)? as i32))));
        }
        interp.register_native(key(full, "op_Inequality/2"), |i, a| Ok(Some(Value::I32(!same_task(i, a)? as i32))));

        interp.register_native(key(full, "get_CompletedTask()"), |i, _a| {
            let task = new_task(i, false);
            complete(i, task, Value::Null)?;
            Ok(Some(Value::Obj(task)))
        });
        interp.register_native(key(full, "FromResult/1"), |i, a| {
            let task = new_task(i, true);
            // Static: the value is the first argument, not the second.
            let value = arg(i, a, 0)?;
            complete(i, task, value)?;
            Ok(Some(Value::Obj(task)))
        });

        // The awaiter is the value task is the task. `default(ValueTask)` has
        // none and is finished, which its awaiter knows; a `Task` is asked for
        // where one has to be seen, and `default(ValueTask<T>)` has a result.
        for member in ["GetAwaiter()", "ConfigureAwait(bool)", "ConfigureAwait/1", "AsTask()", "Preserve()"] {
            if full.ends_with("`1") || member == "AsTask()" {
                interp.register_native(key(full, member), |i, a| {
                    let v = arg(i, a, 0)?;
                    if let Some(task) = v.as_handle().filter(|h| !h.is_null()) {
                        return Ok(Some(configured_value(i, a, task)?));
                    }
                    let of = i.current_type_arguments().first().copied();
                    let zero = of.map_or(Value::Null, |t| i.zero_of(t));
                    let task = new_task(i, of.is_some());
                    complete(i, task, zero)?;
                    Ok(Some(Value::Obj(task)))
                });
            } else {
                interp.register_native(key(full, member), |i, a| {
                    let v = arg(i, a, 0)?;
                    match v.as_handle().filter(|h| !h.is_null()) {
                        Some(task) => Ok(Some(configured_value(i, a, task)?)),
                        None => Ok(Some(v)),
                    }
                });
            }
        }

        interp.register_native(key(full, "get_IsCompleted()"), |i, a| {
            Ok(Some(Value::I32(completed_or_default(i, a)? as i32)))
        });
        interp.register_native(key(full, "get_IsCompletedSuccessfully()"), |i, a| {
            Ok(Some(Value::I32(match value_task_handle(i, a)? {
                Some(t) => (status_of(i, t) == COMPLETED) as i32,
                None => 1,
            })))
        });
        interp.register_native(key(full, "get_IsFaulted()"), |i, a| {
            match value_task_handle(i, a)? {
                Some(t) => Ok(Some(Value::I32((status_of(i, t) == FAULTED) as i32))),
                None => Ok(Some(Value::I32(0))),
            }
        });
        interp.register_native(key(full, "get_IsCanceled()"), |i, a| {
            match value_task_handle(i, a)? {
                Some(t) => Ok(Some(Value::I32((status_of(i, t) == CANCELED) as i32))),
                None => Ok(Some(Value::I32(0))),
            }
        });
        interp.register_native(key(full, "get_Result()"), |i, a| match value_task_handle(i, a)? {
            Some(t) => result_of(i, t),
            None => Ok(i.current_type_arguments().first().copied().map_or(Value::Null, |t| i.zero_of(t))),
        }
        .map(Some));
    }
}

/// Calls `IValueTaskSource<T>.GetResult(token)` on an object.
///
/// The method is found on the object's own type by name and arity. An async
/// iterator implements the interface *explicitly*, so the name carries the
/// interface prefix — matching the suffix covers both spellings.
fn call_get_result(
    interp: &mut Interpreter,
    source: Handle,
    token: Value,
) -> ExecResult<Value> {
    let Some(ty) = interp.type_of(source) else {
        return Err(ExecutionError::null_reference());
    };
    let method = interp
        .loader
        .registry
        .base_chain(ty)
        .into_iter()
        .flat_map(|t| interp.loader.registry.ty(t).methods.clone())
        .find(|m| {
            let info = interp.loader.registry.method(*m);
            (info.name == "GetResult" || info.name.ends_with(".GetResult"))
                && info.signature.params.len() == 1
        })
        .ok_or_else(|| {
            ExecutionError::MissingImplementation(
                "a ValueTask source without GetResult(short)".into(),
            )
        })?;
    Ok(interp
        .invoke(method, alloc::vec![Value::Obj(source), token])?
        .unwrap_or(Value::Null))
}

/// Whether a handle names a `Task` rather than a result being wrapped.
fn is_task(interp: &mut Interpreter, handle: Handle) -> bool {
    let Some(actual) = interp.type_of(handle) else { return false };
    [task_type(interp, false), task_type(interp, true)]
        .into_iter()
        .flatten()
        .any(|t| t == actual)
}

/// The task behind a value task, or `None` for `default(ValueTask)`.
fn value_task_handle(
    interp: &mut Interpreter,
    args: &[Value],
) -> ExecResult<Option<Handle>> {
    let v = arg(interp, args, 0)?;
    Ok(v.as_handle().filter(|h| !h.is_null()))
}

/// Whether the first two arguments, value tasks, stand for one task.
fn same_task(i: &mut Interpreter, a: &[Value]) -> ExecResult<bool> {
    let x = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null());
    let y = arg(i, a, 1)?.as_handle().filter(|h| !h.is_null());
    Ok(x == y)
}

/// `default(ValueTask)` is a completed task, so an absent one reads as done.
fn completed_or_default(interp: &mut Interpreter, args: &[Value]) -> ExecResult<bool> {
    Ok(match value_task_handle(interp, args)? {
        Some(t) => status_of(interp, t) != PENDING,
        None => true,
    })
}

// -- async iterators ---------------------------------------------------------

const SOURCES: &str = "System.Threading.Tasks.Sources";

#[cfg(feature = "threads")]
use core::sync::atomic::{AtomicUsize, Ordering};
#[cfg(feature = "threads")]
use rustclr_thread::sync::{Arc, Mutex};

/// Slots of `ManualResetValueTaskSourceCore<T>`.
const PROMISE_RESULT: usize = 0;
/// `ValueTaskSourceStatus`: 0 pending, 1 succeeded, 2 faulted.
const PROMISE_HAS_RESULT: usize = 1;
/// (continuation, state) pairs waiting for the promise.
const PROMISE_WAITERS: usize = 2;

/// How often it was reset: a value task of an earlier round is refused.
const PROMISE_VERSION: usize = 3;
/// `RunContinuationsAsynchronously`.
const PROMISE_ELSEWHERE: usize = 4;

const PROMISE_PENDING: i32 = 0;
const PROMISE_SUCCEEDED: i32 = 1;
const PROMISE_FAULTED: i32 = 2;

/// `async IAsyncEnumerable<T>` and the `await foreach` that consumes it.
///
/// The compiler lowers an async iterator into a state machine that implements
/// `IAsyncEnumerable<T>`, `IAsyncEnumerator<T>` and `IValueTaskSource<bool>`
/// itself — all in IL, all of which this runtime already executes. Two pieces
/// are the runtime's to supply: the builder that drives `MoveNext`, and the
/// promise `MoveNextAsync` hands back.
///
/// The promise is usually settled by the time `MoveNextAsync` returns — the
/// body ran to its next `yield return` — and then the value task is built
/// already complete. But an iterator that awaits something slow (a channel
/// with nothing in it yet) suspends *inside* `MoveNextAsync`, and the promise
/// is genuinely pending. Then the value task is a pending task registered as a
/// waiter, and settling the promise completes it.
fn register_async_iterators(interp: &mut Interpreter) {
    let builder: &'static str =
        Box::leak(format!("{CS}.AsyncIteratorMethodBuilder").into_boxed_str());

    // The builder holds nothing this runtime needs; a task stands in so that
    // `AwaitOnCompleted` can share the ordinary async path.
    interp.register_native(key(builder, "Create()"), |i, _a| {
        Ok(Some(Value::Obj(new_task(i, false))))
    });
    interp.register_native(key(builder, "MoveNext/1"), start_state_machine);
    interp.register_native(key(builder, "Complete()"), |_i, _a| Ok(None));
    interp.register_native(key(builder, "AwaitOnCompleted/2"), await_on_completed);
    interp.register_native(key(builder, "AwaitUnsafeOnCompleted/2"), await_on_completed);

    let promise: &'static str =
        Box::leak(format!("{SOURCES}.ManualResetValueTaskSourceCore`1").into_boxed_str());

    interp.register_native(key(promise, "SetResult(!0)"), |i, a| {
        let cell = promise_cell(i, a)?;
        let value = arg(i, a, 1)?;
        settle_promise(i, cell, PROMISE_SUCCEEDED, value)?;
        Ok(None)
    });
    interp.register_native(key(promise, "SetException/1"), |i, a| {
        let cell = promise_cell(i, a)?;
        let exception = arg(i, a, 1)?;
        settle_promise(i, cell, PROMISE_FAULTED, exception)?;
        Ok(None)
    });
    interp.register_native(key(promise, "get_RunContinuationsAsynchronously()"), |i, a| {
        let cell = promise_cell(i, a)?;
        Ok(Some(Value::I32(field(i, cell, PROMISE_ELSEWHERE).as_i32().unwrap_or(0))))
    });
    interp.register_native(key(promise, "set_RunContinuationsAsynchronously/1"), |i, a| {
        let cell = promise_cell(i, a)?;
        let on = arg_i32(i, a, 1)?;
        set_field(i, cell, PROMISE_ELSEWHERE, Value::I32(on));
        Ok(None)
    });
    interp.register_native(key(promise, "GetResult/1"), |i, a| {
        let cell = promise_cell(i, a)?;
        of_this_round(i, cell, a)?;
        if field(i, cell, PROMISE_HAS_RESULT).as_i32().unwrap_or(PROMISE_PENDING) == PROMISE_PENDING {
            return Err(not_now());
        }
        let value = field(i, cell, PROMISE_RESULT);
        if field(i, cell, PROMISE_HAS_RESULT).as_i32() == Some(PROMISE_FAULTED) {
            if let Some(object) = value.as_handle().filter(|h| !h.is_null()) {
                return Err(rethrow(i, object));
            }
        }
        Ok(Some(value))
    });
    interp.register_native(key(promise, "GetStatus/1"), |i, a| {
        let cell = promise_cell(i, a)?;
        of_this_round(i, cell, a)?;
        let status = field(i, cell, PROMISE_HAS_RESULT).as_i32().unwrap_or(PROMISE_PENDING);
        Ok(Some(Value::I32(status)))
    });
    // `OnCompleted(continuation, state, token, flags)`. The runtime's own
    // value tasks register with no continuation and their pending task as the
    // state; anything else registers a delegate, called with the state.
    interp.register_native(key(promise, "OnCompleted/4"), |i, a| {
        let cell = promise_cell(i, a)?;
        let continuation = arg(i, a, 1)?;
        let state = arg(i, a, 2)?;
        let token = arg_i32(i, a, 3)?;
        if token as i16 != version_of(i, cell) as i16 {
            return Err(not_now());
        }
        // ValueTaskSourceOnCompletedFlags.FlowExecutionContext.
        let context = if arg_i32(i, a, 4)? & 2 != 0 { i.flow.captured() } else { Handle::NULL };
        let settled = i.interlocked(|i| {
            if field(i, cell, PROMISE_HAS_RESULT).as_i32().unwrap_or(0) != PROMISE_PENDING {
                return true;
            }
            let list = match field(i, cell, PROMISE_WAITERS).as_handle().filter(|h| !h.is_null()) {
                Some(h) => h,
                None => {
                    let h = i.alloc_value_array(0);
                    set_field(i, cell, PROMISE_WAITERS, Value::Obj(h));
                    h
                }
            };
            crate::collections::push_value(i, list, continuation.clone());
            crate::collections::push_value(i, list, state.clone());
            crate::collections::push_value(i, list, Value::Obj(context));
            false
        });
        if settled {
            // Never under the caller: it is still registering.
            match continuation.is_null() {
                true => wake_promise_waiter(i, cell, &continuation, &state, context)?,
                false => wake_elsewhere(i, cell, vec![continuation, state, Value::Obj(context)]),
            }
        }
        Ok(None)
    });
    interp.register_native(key(promise, "Reset()"), |i, a| {
        let cell = promise_cell(i, a)?;
        set_field(i, cell, PROMISE_RESULT, Value::Null);
        set_field(i, cell, PROMISE_HAS_RESULT, Value::I32(PROMISE_PENDING));
        set_field(i, cell, PROMISE_WAITERS, Value::Null);
        let next = (version_of(i, cell) as i16).wrapping_add(1);
        set_field(i, cell, PROMISE_VERSION, Value::I32(next as i32));
        Ok(None)
    });
    interp.register_native(key(promise, "get_Version()"), |i, a| {
        let cell = promise_cell(i, a)?;
        Ok(Some(Value::I32(version_of(i, cell))))
    });

    // The `ValueTask` awaiters, registered *after* the shared awaiter loop so
    // these win. The shared ones refuse a null receiver, which is right for a
    // `TaskAwaiter` and wrong here: `default(ValueTask)` is all zeroes, and an
    // async iterator's `DisposeAsync` returns exactly that once the enumeration
    // has finished. Refusing it ends every `await foreach` with a null
    // reference at the closing brace.
    for name in [
        "ValueTaskAwaiter",
        "ValueTaskAwaiter`1",
        "ConfiguredValueTaskAwaitable+ConfiguredValueTaskAwaiter",
        "ConfiguredValueTaskAwaitable`1+ConfiguredValueTaskAwaiter",
    ] {
        let full: &'static str = Box::leak(format!("{CS}.{name}").into_boxed_str());
        interp.register_native(key(full, "get_IsCompleted()"), |i, a| {
            Ok(Some(Value::I32(completed_or_default(i, a)? as i32)))
        });
        interp.register_native(key(full, "GetResult()"), |i, a| {
            let value = match value_task_handle(i, a)? {
                Some(t) => result_of(i, t)?,
                None => Value::Null,
            };
            // `ValueTaskAwaiter.GetResult()` is void. Answering it with a null
            // left one value on the caller's evaluation stack per `await` —
            // a producer looping on `await writer.WriteAsync(i)` had 14,000
            // of them after 40,000 writes, and every root scan walked them.
            if returns_void(i) {
                return Ok(None);
            }
            Ok(Some(value))
        });
    }
}

fn version_of(interp: &Interpreter, cell: Handle) -> i32 {
    field(interp, cell, PROMISE_VERSION).as_i32().unwrap_or(0)
}

fn not_now() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::InvalidOperation, "Operation is not valid due to the current state of the object.")
}

/// Refuses the token of a value task made before the last `Reset`.
fn of_this_round(interp: &mut Interpreter, cell: Handle, args: &[Value]) -> ExecResult<()> {
    let token = arg_i32(interp, args, 1)?;
    if token as i16 != version_of(interp, cell) as i16 {
        return Err(not_now());
    }
    Ok(())
}

/// Wakes waiters on the pool: `[continuation, state, context]` each.
#[cfg(feature = "threads")]
fn wake_elsewhere(interp: &mut Interpreter, cell: Handle, waiting: Vec<Value>) {
    let mut held: Vec<Handle> = waiting.iter().filter_map(|v| v.as_handle()).filter(|h| !h.is_null()).collect();
    held.push(cell);
    queue_rooted(interp, core::time::Duration::ZERO, &held, move |worker| {
        if let Err(e) = wake_all(worker, cell, &waiting) {
            worker.report_unhandled(&e);
            worker.report_fatal(&e);
        }
    });
}

#[cfg(not(feature = "threads"))]
fn wake_elsewhere(interp: &mut Interpreter, cell: Handle, waiting: Vec<Value>) {
    let _ = wake_all(interp, cell, &waiting);
}

fn wake_all(interp: &mut Interpreter, cell: Handle, waiting: &[Value]) -> ExecResult<()> {
    interp.with_roots(waiting, |i| {
        for one in waiting.chunks(3) {
            if let [continuation, state, context] = one {
                wake_promise_waiter(i, cell, continuation, state, context.as_handle().unwrap_or(Handle::NULL))?;
            }
        }
        Ok(())
    })
}

/// Settles a promise and wakes whoever registered while it was pending.
fn settle_promise(interp: &mut Interpreter, cell: Handle, status: i32, payload: Value) -> ExecResult<()> {
    // Rooted across the lock, as in `transition`.
    let rooted = [Value::Obj(cell), payload.clone()];
    let waiting = interp.with_roots(&rooted, |interp| interp.interlocked(|i| {
        if field(i, cell, PROMISE_HAS_RESULT).as_i32().unwrap_or(PROMISE_PENDING) != PROMISE_PENDING {
            return None;
        }
        set_field(i, cell, PROMISE_RESULT, payload);
        set_field(i, cell, PROMISE_HAS_RESULT, Value::I32(status));
        let list = field(i, cell, PROMISE_WAITERS).as_handle().filter(|h| !h.is_null());
        set_field(i, cell, PROMISE_WAITERS, Value::Null);
        Some(list.map(|h| elements(i, h)).unwrap_or_default())
    }));
    let Some(waiting) = waiting else { return Err(not_now()) };
    if waiting.is_empty() {
        return Ok(());
    }
    if field(interp, cell, PROMISE_ELSEWHERE).as_i32().unwrap_or(0) != 0 {
        wake_elsewhere(interp, cell, waiting);
        return Ok(());
    }
    wake_all(interp, cell, &waiting)
}

/// Hands a settled promise's outcome to one waiter.
fn wake_promise_waiter(interp: &mut Interpreter, cell: Handle, continuation: &Value, state: &Value, context: Handle) -> ExecResult<()> {
    if continuation.as_handle().filter(|h| !h.is_null()).is_some() {
        // A delegate: `Action<object>`, called with its state.
        interp.with_flow(context, |i| invoke_delegate(i, continuation, &[state.clone()]))?;
        return Ok(());
    }
    let Some(task) = state.as_handle().filter(|h| !h.is_null()) else { return Ok(()) };
    let value = field(interp, cell, PROMISE_RESULT);
    if field(interp, cell, PROMISE_HAS_RESULT).as_i32() == Some(PROMISE_FAULTED) {
        fault(interp, task, value)
    } else {
        transition(interp, task, COMPLETED, value).map(|_| ())
    }
}

/// Calls a method of a value-task source by name and arity.
///
/// The compiler implements `IValueTaskSource` *explicitly* on an async
/// iterator, so the name carries the interface prefix — matching the suffix
/// covers both spellings.
fn call_source(
    interp: &mut Interpreter,
    source: Handle,
    name: &str,
    args: Vec<Value>,
) -> ExecResult<Option<Value>> {
    let Some(method) = source_method(interp, source, name, args.len())? else { return Ok(None) };
    let mut call = alloc::vec![Value::Obj(source)];
    call.extend(args);
    interp.invoke(method, call)
}

/// The source's implementation of `name`, explicit or not.
///
/// Separate from [`call_source`] because `OnCompleted` returns `void`: a call
/// that ran and a method that does not exist both come back as `None`, and
/// treating the first as the second refused every pending source.
fn source_method(
    interp: &mut Interpreter,
    source: Handle,
    name: &str,
    arity: usize,
) -> ExecResult<Option<rustclr_core::MethodId>> {
    let Some(ty) = interp.type_of(source) else {
        return Err(ExecutionError::null_reference());
    };
    Ok(named_method(interp, ty, name, arity))
}

/// A type's method of that name, whether it implements an interface's
/// explicitly or not.
fn named_method(interp: &Interpreter, ty: TypeId, name: &str, arity: usize) -> Option<MethodId> {
    let suffix = format!(".{name}");
    interp
        .loader
        .registry
        .base_chain(ty)
        .into_iter()
        .flat_map(|t| interp.loader.registry.ty(t).methods.clone())
        .find(|m| {
            let info = interp.loader.registry.method(*m);
            (info.name == name || info.name.ends_with(&suffix)) && info.signature.params.len() == arity
        })
}

/// The value task for `new ValueTask<T>(source, token)`.
///
/// Settled sources become a finished task now. A pending one becomes a
/// pending task, registered on the source so settling it completes the task.
fn task_for_source(interp: &mut Interpreter, source: Handle, token: Value) -> ExecResult<Handle> {
    let status = call_source(interp, source, "GetStatus", alloc::vec![token.clone()])?
        .and_then(|v| v.as_i32())
        .unwrap_or(PROMISE_SUCCEEDED);
    let task = new_task(interp, true);
    interp.with_roots(&[Value::Obj(task), Value::Obj(source)], |i| {
        if status == PROMISE_PENDING {
            if source_method(i, source, "OnCompleted", 4)?.is_none() {
                return Err(ExecutionError::MissingImplementation(
                    "a pending ValueTask source without OnCompleted".into(),
                ));
            }
            // An async iterator is its own source, and its promise knows this
            // runtime's tasks. Any other gets a delegate, as `await` gives it.
            let own = i.type_of(source).is_some_and(|t| i.loader.registry.ty(t).name.contains(">d__"));
            let (then, state) = match own {
                true => (Value::Null, Value::Obj(task)),
                false => {
                    let state = i.alloc_value_array(3);
                    crate::collections::with_values(i, state, |v| *v = alloc::vec![Value::Obj(task), Value::Obj(source), token.clone()]);
                    let state = Value::Obj(state);
                    let then = i.with_roots(&[state.clone()], |i| {
                        crate::gaps::forward_static(i, "System.Threading.Tasks.Sources.SourceWait", "get_Then", Vec::new(), false)
                    })?;
                    (then.unwrap_or(Value::Null), state)
                }
            };
            i.with_roots(&[then.clone(), state.clone()], |i| {
                call_source(i, source, "OnCompleted", alloc::vec![then.clone(), state.clone(), token.clone(), Value::I32(0)])
            })?;
            return Ok(());
        }
        settle_from_source(i, task, source, token.clone())
    })?;
    Ok(task)
}

/// Gives a value task's task what its source ended with.
fn settle_from_source(interp: &mut Interpreter, task: Handle, source: Handle, token: Value) -> ExecResult<()> {
    match call_get_result(interp, source, token) {
        Ok(value) => transition(interp, task, COMPLETED, value).map(|_| ()),
        Err(e) => {
            let exception = exception_value(interp, &e);
            let Some(object) = exception.as_handle().filter(|h| !h.is_null()) else { return Err(e) };
            let canceled = crate::exceptions::is_canceled(interp, object);
            transition(interp, task, if canceled { CANCELED } else { FAULTED }, exception).map(|_| ())
        }
    }
}

fn register_source_wait(interp: &mut Interpreter) {
    // What a synchronization context calls: `[task, entry]`, see `post`.
    interp.register_native("System.Runtime.CompilerServices.AsyncStep::Go/1", |i, a| {
        let step = arg_handle(i, a, 0)?;
        let parts = elements(i, step);
        let part = |n: usize| parts.get(n).and_then(Value::as_handle).unwrap_or(Handle::NULL);
        run_here(i, part(0), part(1))?;
        Ok(None)
    });
    interp.register_native("System.Runtime.CompilerServices.AsyncStep::Resume/1", |i, a| {
        let cell = arg_handle(i, a, 0)?;
        resume(i, cell)?;
        Ok(None)
    });
    interp.register_native("System.Threading.Tasks.Sources.SourceWait::Finish/1", |i, a| {
        let state = arg_handle(i, a, 0)?;
        let parts = elements(i, state);
        let (Some(task), Some(source), Some(token)) = (parts.first().and_then(Value::as_handle), parts.get(1).and_then(Value::as_handle), parts.get(2)) else {
            return Err(ExecutionError::null_reference());
        };
        settle_from_source(i, task, source, token.clone())?;
        Ok(None)
    });
}

/// The storage behind a `ManualResetValueTaskSourceCore<T>` field.
///
/// The core is a struct living in a field of the state machine, reached by
/// `ldflda`, so `this` is a managed pointer. Its default is all zeroes, which
/// arrives as null — so the first access allocates the storage and writes it
/// back through the pointer, exactly as the interpolated string handler does.
fn promise_cell(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Handle> {
    if let Some(h) = arg(interp, args, 0)?.as_handle().filter(|h| !h.is_null()) {
        return Ok(h);
    }
    let Some(type_id) = interp
        .loader
        .registry
        .find_type_by_name(&format!("{SOURCES}.ManualResetValueTaskSourceCore`1"))
    else {
        return Err(ExecutionError::MissingImplementation(
            "ManualResetValueTaskSourceCore is not registered".into(),
        ));
    };
    let cell = interp.alloc_object(type_id);
    set_field(interp, cell, PROMISE_HAS_RESULT, Value::I32(0));
    match args.first() {
        Some(Value::Ref(r)) => {
            interp.store_indirect_public(r.clone(), Value::Obj(cell))?;
            Ok(cell)
        }
        // Passed by value, so the allocation could not be written back and
        // every later call would get a fresh one. Refuse rather than lose it.
        _ => Err(ExecutionError::InvalidProgram(
            "a ValueTask source must be reached by reference".into(),
        )),
    }
}

/// A completion source for a task a program made with `new`: what finishes it
/// when its body, which RustBCL.Members keeps, has run.
pub(crate) fn source_of(interp: &mut Interpreter, task: Handle) -> ExecResult<Handle> {
    interp.heap.with_mut::<ClrObject, _>(task, |o| {
        o.fields.resize(6, Value::Null);
        o.fields[STATUS] = Value::I32(PENDING);
    });
    let name = format!("{TASKS}.TaskCompletionSource`1");
    let Some(type_id) = interp.loader.registry.find_type_by_name(&name) else {
        return Err(ExecutionError::MissingImplementation(name));
    };
    let source = interp.with_roots(&[Value::Obj(task)], |i| i.alloc_object(type_id));
    set_field(interp, source, 0, Value::Obj(task));
    Ok(source)
}

/// What a pending task's `Status` is.
pub(crate) fn say_status(interp: &mut Interpreter, task: Handle, status: i32) {
    let options = field(interp, task, OPTIONS).as_i32().unwrap_or(0) & 0xFFFF;
    set_field(interp, task, OPTIONS, Value::I32(options | (status + 1) << SAID_SHIFT));
}

// -- TaskCompletionSource ----------------------------------------------------

fn register_completion_source(interp: &mut Interpreter) {
    for name in ["TaskCompletionSource", "TaskCompletionSource`1"] {
        let full: &'static str = Box::leak(format!("{TASKS}.{name}").into_boxed_str());

        // `new TaskCompletionSource()`, `(TaskCreationOptions)`, `(object
        // state)` and `(state, options)`. Only the options change behaviour,
        // and an `int` argument is how they arrive.
        for ctor in [".ctor()", ".ctor/0", ".ctor/1", ".ctor/2"] {
            interp.register_native(key(full, ctor), |i, a| {
                let this = arg_handle(i, a, 0)?;
                let task = new_task(i, true);
                let options = a
                    .iter()
                    .skip(1)
                    .filter_map(|v| match v {
                        Value::I32(n) => Some(*n),
                        _ => None,
                    })
                    .last()
                    .unwrap_or(0);
                set_field(i, task, OPTIONS, Value::I32(options));
                set_field(i, this, 0, Value::Obj(task));
                Ok(None)
            });
        }
        interp.register_native(key(full, "get_Task()"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            Ok(Some(field(i, this, 0)))
        });
        interp.register_native(key(full, "SetResult/1"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let task = field_handle(i, this, 0);
            let value = arg(i, a, 1)?;
            complete(i, task, value)?;
            Ok(None)
        });
        interp.register_native(key(full, "SetResult()"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let task = field_handle(i, this, 0);
            complete(i, task, Value::Null)?;
            Ok(None)
        });
        // The `TrySet…` family is one atomic step: two threads racing to
        // complete the same source get one `true` between them.
        interp.register_native(key(full, "TrySetResult/1"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let task = field_handle(i, this, 0);
            let value = arg(i, a, 1)?;
            Ok(Some(Value::I32(transition(i, task, COMPLETED, value)? as i32)))
        });
        interp.register_native(key(full, "TrySetException/1"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let task = field_handle(i, this, 0);
            let exception = given_exceptions(i, a)?;
            Ok(Some(Value::I32(transition(i, task, FAULTED, exception)? as i32)))
        });
        interp.register_native(key(full, "TrySetResult()"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let task = field_handle(i, this, 0);
            Ok(Some(Value::I32(transition(i, task, COMPLETED, Value::Null)? as i32)))
        });
        for member in ["TrySetCanceled()", "TrySetCanceled/1"] {
            interp.register_native(key(full, member), |i, a| {
                let this = arg_handle(i, a, 0)?;
                let task = field_handle(i, this, 0);
                let source = a.get(1).and_then(|t| t.as_handle()).unwrap_or(Handle::NULL);
                Ok(Some(Value::I32(cancel(i, task, source)? as i32)))
            });
        }
        for member in ["SetCanceled()", "SetCanceled/1"] {
            interp.register_native(key(full, member), |i, a| {
                let this = arg_handle(i, a, 0)?;
                let task = field_handle(i, this, 0);
                let source = a.get(1).and_then(|t| t.as_handle()).unwrap_or(Handle::NULL);
                if cancel(i, task, source)? {
                    Ok(None)
                } else {
                    Err(already_final())
                }
            });
        }
        interp.register_native(key(full, "SetException/1"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let task = field_handle(i, this, 0);
            let exception = given_exceptions(i, a)?;
            if transition(i, task, FAULTED, exception)? {
                Ok(None)
            } else {
                Err(already_final())
            }
        });
    }
}

/// Completes `task` as cancelled. For `cancellation`, which owns the tokens.
pub(crate) fn cancel_task(interp: &mut Interpreter, task: Handle, source: Handle) -> ExecResult<bool> {
    cancel(interp, task, source)
}

// -- runtime async (.NET 11) -------------------------------------------------

/// .NET 11's runtime async: the hooks `interp::runtime_async` calls and the
/// `AsyncHelpers` natives. Behind the `net11` feature, which boards leave off
/// to fit their flash; there a runtime-async method fails naming
/// `AsyncHelpers.Await` rather than running.
#[cfg(feature = "net11")]
mod runtime_async {
    use super::*;

    /// The task side of runtime async; the frame side is in
    /// `rustclr-core/src/interp/runtime_async.rs`, which explains the model.
    ///
    /// A runtime-async method has no builder, so these are what a builder did:
    /// make the task, complete or fault it, and put a waiter on another task's
    /// list. What waits is a parked frame rather than a state machine, and
    /// `run_entry` knows the difference.
    pub(super) fn register_runtime_async(interp: &mut Interpreter) {
        interp.set_async_runtime(rustclr_core::AsyncRuntime {
            pending: async_pending,
            complete: async_complete,
            fault: async_fault,
            await_on: async_await_on,
        });

        const HELPERS: &str = "System.Runtime.CompilerServices.AsyncHelpers";

        // `AsyncHelpers.Await(Task)`, `Await<T>(Task<T>)` and the `ValueTask` and
        // `ConfigureAwait` shapes — all of which are a task handle here. A finished
        // task answers now; a running one parks the calling method.
        interp.register_native(key(HELPERS, "Await/1"), |i, a| {
            let wants_result = !returns_void(i);
            let task = match arg(i, a, 0)?.as_handle() {
                Some(h) if !h.is_null() => h,
                // `default(ValueTask)` is a completed task.
                _ => return Ok(wants_result.then_some(Value::Null)),
            };
            if status_of(i, task) != PENDING {
                let value = result_of(i, task)?;
                return Ok(wants_result.then_some(value));
            }
            i.await_posts = awaits_here(i, task);
            Err(ExecutionError::Suspend { waiter: Value::Obj(task), wants_result })
        });

        // `await` on an awaiter whose `IsCompleted` said no: the compiler calls
        // `GetResult` itself once the method resumes, so nothing is pushed.
        for name in ["AwaitAwaiter/1", "UnsafeAwaitAwaiter/1"] {
            interp.register_native(key(HELPERS, name), |i, a| {
                let awaiter = arg(i, a, 0)?;
                match awaiter.as_handle().filter(|h| !h.is_null()) {
                    Some(h) if is_task(i, h) => {
                        let kind = crate::extras::type_arg(i, 0);
                        let yields = cfg!(feature = "threads") && kind.is_some_and(|t| i.loader.registry.ty(t).name.ends_with("YieldAwaiter"));
                        if status_of(i, h) != PENDING && !yields {
                            return Ok(None);
                        }
                        i.await_posts = !posting_for(i, kind, Some(h)).is_null();
                        Err(ExecutionError::Suspend { waiter: Value::Obj(h), wants_result: false })
                    }
                    // A program's own awaiter would have to be handed an `Action`
                    // that resumes the frame, and RustCLR has no delegate whose
                    // target is a native. Refused rather than run wrongly.
                    _ => {
                        let name = match &awaiter {
                            Value::Struct(s) => i.loader.registry.ty(s.type_id).full_name(),
                            Value::Obj(h) => i.type_of(*h).map(|t| i.loader.registry.ty(t).full_name()).unwrap_or_default(),
                            _ => String::from("?"),
                        };
                        Err(ExecutionError::Unsupported(format!(
                            "runtime async: awaiting a custom awaiter ({name}) that is not a task"
                        )))
                    }
                }
            });
        }

        // `static async Task Main` compiles (on .NET 11) to a `<Main>` that calls
        // this with the task `Main` returned: wait for it, and rethrow its
        // exception unwrapped, as `GetAwaiter().GetResult()` does.
        interp.register_native(key(HELPERS, "HandleAsyncEntryPoint/1"), |i, a| {
            let task = as_task(i, a, 0)?;
            let value = result_of(i, task)?;
            Ok((!returns_void(i)).then_some(value))
        });
    }

    /// Whether `AsyncHelpers.Await` of this task goes on in the synchronization
    /// context: its parameter says whether that is a configured one.
    fn awaits_here(interp: &mut Interpreter, task: Handle) -> bool {
        if interp.flow.posting.is_null() {
            return false;
        }
        let given = interp.current_native_method().and_then(|m| {
            let info = interp.loader.registry.method(m);
            let (assembly, param) = (info.assembly, info.signature.params.first()?.clone());
            interp.loader.reflect_type_sig(assembly, &param)
        });
        !posting_for(interp, given, Some(task)).is_null()
    }

    fn async_returns_value(interp: &Interpreter, method: MethodId) -> bool {
        interp.loader.registry.method(method).runtime_async_returns_value()
    }

    fn async_pending(interp: &mut Interpreter, method: MethodId) -> ExecResult<Handle> {
        let generic = async_returns_value(interp, method);
        Ok(new_task(interp, generic))
    }

    fn async_complete(interp: &mut Interpreter, method: MethodId, task: Handle, value: Option<Value>) -> ExecResult<Value> {
        let value = value.unwrap_or(Value::Null);
        if task.is_null() {
            // Finished without suspending: nobody can be waiting yet, so the task
            // is made final directly.
            let generic = async_returns_value(interp, method);
            let fresh = new_task(interp, generic);
            set_field(interp, fresh, RESULT, value);
            set_field(interp, fresh, STATUS, Value::I32(COMPLETED));
            return Ok(Value::Obj(fresh));
        }
        complete(interp, task, value)?;
        Ok(Value::Obj(task))
    }

    fn async_fault(interp: &mut Interpreter, method: MethodId, task: Handle, exception: Handle) -> ExecResult<Value> {
        let task = if task.is_null() {
            let generic = async_returns_value(interp, method);
            new_task(interp, generic)
        } else {
            task
        };
        let roots = [Value::Obj(task)];
        interp.with_roots(&roots, |i| fail_method(i, task, Value::Obj(exception)))?;
        Ok(Value::Obj(task))
    }

    fn async_await_on(interp: &mut Interpreter, waiter: Value, cell: Handle) -> ExecResult<()> {
        let Some(task) = waiter.as_handle().filter(|h| !h.is_null()) else {
            return Err(ExecutionError::null_reference());
        };
        if add_continuation(interp, task, Value::Obj(cell)) {
            // Finished between the check and the queueing.
            match interp.suspended_posting(cell).filter(|place| !place.is_null()) {
                Some(place) => post(interp, place, task, cell)?,
                None => resume_frame_lost_race(interp, task, cell)?,
            }
        }
        Ok(())
    }

    /// As `resume_lost_race`, for a parked frame: queued, never nested.
    #[cfg(feature = "threads")]
    fn resume_frame_lost_race(interp: &mut Interpreter, task: Handle, cell: Handle) -> ExecResult<()> {
        queue_rooted(interp, core::time::Duration::ZERO, &[task, cell], move |worker| {
            let outcome = result_of(worker, task);
            if let Err(e) = worker.resume_suspended(cell, outcome) {
                worker.report_fatal(&e);
            }
        });
        Ok(())
    }

    #[cfg(not(feature = "threads"))]
    fn resume_frame_lost_race(interp: &mut Interpreter, task: Handle, cell: Handle) -> ExecResult<()> {
        interp.with_roots(&[Value::Obj(task), Value::Obj(cell)], |i| {
            let outcome = result_of(i, task);
            i.resume_suspended(cell, outcome)
        })
    }
}

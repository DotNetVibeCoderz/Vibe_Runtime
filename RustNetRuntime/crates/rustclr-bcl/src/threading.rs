//! `System.Threading` and a few reflection-adjacent members.
//!
//! # Threads are real
//!
//! `Thread.Start` spawns an OS thread and `Join` waits for it. The thread gets
//! a *worker* interpreter: the same heap, the same static storage, the same
//! native bindings, its own frame stack. It allocates into the same object
//! graph, a collection stops it, and what it writes to a static is what the
//! starting thread reads.
//!
//! That works because a `Loader` is finished before anything runs, so a worker
//! can have an identical copy rather than share one behind a lock — see
//! [`rustclr_core::loader::Loader`]. Static storage is the exception and is
//! genuinely shared, because `static int Total` must be one slot.
//!
//! Waiting is done inside `Interpreter::blocking`, so a collection on the
//! thread being waited for does not wait for the waiter in turn.
//!
//! # What is still serialised
//!
//! `Task` and `Parallel.For`. An `async` method still completes where it is
//! created and a parallel loop still iterates in order; only `Thread` spawns.
//! `Monitor` therefore has real work to do now — `lock` genuinely excludes —
//! while a task-based program sees no overlap at all.

use crate::support::*;
#[allow(unused_imports)]
use crate::prelude::*;
use rustclr_core::metadata::TypeSig;
use rustclr_core::types::Primitive;
use rustclr_core::value::RawPtr;
use rustclr_core::{
    ByRef, ClrDelegate, ClrObject, ExecResult, ExecutionError, Interpreter, Value, ClrExceptionKind};

pub fn register(interp: &mut Interpreter) {
    register_thread(interp);
    register_monitor(interp);
    register_interlocked(interp);
    register_interlocked_rest(interp);
    register_volatile(interp);
    register_type(interp);
}

// ── Thread ───────────────────────────────────────────────────────────────────

fn register_thread(interp: &mut Interpreter) {
    // `new Thread(ThreadStart)` stores the delegate on the instance.
    interp.register_native("System.Threading.Thread::.ctor/1", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let body = arg(i, a, 1)?;
        i.heap.with_mut::<ClrObject, _>(this, |object| {
            if object.fields.is_empty() {
                object.fields.push(body);
            } else {
                object.fields[0] = body;
            }
        });
        Ok(None)
    });
    interp.register_native("System.Threading.Thread::.ctor/2", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let body = arg(i, a, 1)?;
        i.heap.with_mut::<ClrObject, _>(this, |object| {
            if object.fields.is_empty() {
                object.fields.push(body);
            } else {
                object.fields[0] = body;
            }
        });
        Ok(None)
    });

    interp.register_native("System.Threading.Thread::Start()", start_thread);
    interp.register_native("System.Threading.Thread::Start/0", start_thread);
    interp.register_native("System.Threading.Thread::Start/1", start_thread);

    interp.register_native("System.Threading.Thread::Join()", join_thread);
    interp.register_native("System.Threading.Thread::Join/0", join_thread);
    interp.register_native("System.Threading.Thread::Join(int)", |_i, _a| {
        Ok(Some(Value::I32(1)))
    });
    interp.register_native("System.Threading.Thread::get_IsAlive()", |_i, _a| {
        Ok(Some(Value::I32(0)))
    });
    interp.register_native("System.Threading.Thread::set_IsBackground(bool)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let on = arg(i, a, 1)?.as_i32().unwrap_or(0) != 0;
        set_thread_slot(i, this, BACKGROUND, Value::I32(on as i32));
        Ok(None)
    });
    interp.register_native("System.Threading.Thread::set_Name(string)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let name = arg(i, a, 1)?;
        set_thread_slot(i, this, NAME, name);
        Ok(None)
    });

    // `Thread.CurrentThread`: one object per thread, the same one every time,
    // because code compares them (a UI dispatcher checks that it is called
    // on the thread it was created on). A thread started from a `Thread`
    // object answers with that object.
    interp.register_native("System.Threading.Thread::get_CurrentThread()", |i, _a| current_thread(i));
    interp.register_native("System.Threading.Thread::get_ManagedThreadId()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let id = thread_slot(i, this, MANAGED_ID);
        if let Value::I32(n) = id {
            return Ok(Some(Value::I32(n)));
        }
        // A thread that never ran has no OS id yet; give it a distinct one.
        static NEXT: core::sync::atomic::AtomicI32 = core::sync::atomic::AtomicI32::new(100_000);
        #[cfg(target_has_atomic = "32")]
        let n = NEXT.fetch_add(1, core::sync::atomic::Ordering::Relaxed);
        // A core without compare-and-swap (Cortex-M0, RV32IMC) runs one thread,
        // so a load and a store cannot race.
        #[cfg(not(target_has_atomic = "32"))]
        let n = {
            let n = NEXT.load(core::sync::atomic::Ordering::Relaxed);
            NEXT.store(n + 1, core::sync::atomic::Ordering::Relaxed);
            n
        };
        set_thread_slot(i, this, MANAGED_ID, Value::I32(n));
        Ok(Some(Value::I32(n)))
    });
    interp.register_native("System.Threading.Thread::get_Name()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(thread_slot(i, this, NAME)))
    });
    interp.register_native("System.Threading.Thread::get_IsBackground()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(Value::I32(matches!(thread_slot(i, this, BACKGROUND), Value::I32(1)) as i32)))
    });
    // Only a thread itself can be asked: a pool's thread has a `Thread` object
    // once it has said `Thread.CurrentThread`.
    interp.register_native("System.Threading.Thread::get_IsThreadPoolThread()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(Value::I32(matches!(thread_slot(i, this, POOLED), Value::I32(1)) as i32)))
    });

    interp.register_native("System.Threading.ThreadPool::get_ThreadCount()", |i, _a| {
        #[cfg(feature = "threads")]
        return Ok(Some(Value::I32(i.pool_threads() as i32)));
        #[cfg(not(feature = "threads"))]
        {
            let _ = i;
            Ok(Some(Value::I32(0)))
        }
    });
    interp.register_native("System.Threading.ThreadPool::QueueUserWorkItem/1", |i, a| queue_user_work(i, a));
    interp.register_native("System.Threading.ThreadPool::QueueUserWorkItem/2", |i, a| queue_user_work(i, a));
    interp.register_native("System.Threading.ThreadPool::QueueUserWorkItem/3", |i, a| queue_user_work(i, a));
    interp.register_native("System.Threading.ThreadPool::UnsafeQueueUserWorkItem/3", |i, a| {
        i.with_flow(rustclr_gc::Handle::NULL, |i| queue_user_work(i, a))
    });
    // The execution context of this thread, as RustBCL.Framework's
    // ExecutionContext keeps it.
    interp.register_native("System.Threading.ExecutionContext::get_Now()", |i, _a| Ok(Some(Value::Obj(i.flow.context))));
    interp.register_native("System.Threading.ExecutionContext::IsFlowSuppressed()", |i, _a| Ok(Some(Value::I32(i.flow.suppressed as i32))));
    interp.register_native("System.Threading.ExecutionContext::Switch/2", |i, a| {
        let context = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        let suppressed = arg(i, a, 1)?.as_i32().unwrap_or(0) != 0;
        i.flow = rustclr_core::Flow { context, suppressed, ..i.flow };
        Ok(None)
    });
    interp.register_native("System.Threading.SynchronizationContext::get_Current()", |i, _a| {
        let place = if crate::tasks::queues(i, i.flow.posting) { rustclr_gc::Handle::NULL } else { i.flow.posting };
        Ok(Some(Value::Obj(place)))
    });
    crate::tasks::register_schedulers(interp);
    interp.register_native("System.Threading.SynchronizationContext::SetSynchronizationContext/1", |i, a| {
        i.flow.posting = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        Ok(None)
    });
}

/// Slots on a `Thread` object beyond the delegate (0) and the OS id (1).
const MANAGED_ID: usize = 2;
const NAME: usize = 3;
const BACKGROUND: usize = 4;
const POOLED: usize = 5;
const CURRENT_THREAD: &str = "rustclr_bcl::threading::current_thread";

fn thread_slot(i: &mut Interpreter, this: rustclr_gc::Handle, slot: usize) -> Value {
    i.heap
        .with::<ClrObject, _>(this, |o| o.fields.get(slot).cloned())
        .flatten()
        .unwrap_or(Value::Null)
}

fn set_thread_slot(i: &mut Interpreter, this: rustclr_gc::Handle, slot: usize, value: Value) {
    i.heap.with_mut::<ClrObject, _>(this, |o| {
        while o.fields.len() <= slot {
            o.fields.push(Value::Null);
        }
        o.fields[slot] = value;
    });
}

/// This interpreter's `Thread` object. Each OS thread runs its own
/// interpreter, so the per-interpreter state is per thread.
fn current_thread(i: &mut Interpreter) -> ExecResult<Option<Value>> {
    if let Some(h) = i.native_state.get(CURRENT_THREAD).and_then(|b| b.downcast_ref::<rustclr_gc::Handle>()).copied() {
        return Ok(Some(Value::Obj(h)));
    }
    let Some(ty) = i.loader.registry.find_type_by_name("System.Threading.Thread") else {
        return Ok(Some(Value::Null));
    };
    let h = i.alloc_object(ty);
    set_thread_slot(i, h, MANAGED_ID, Value::I32(crate::runtime::managed_thread_id()));
    #[cfg(feature = "threads")]
    if i.pool_worker_index().is_some() {
        set_thread_slot(i, h, POOLED, Value::I32(1));
        set_thread_slot(i, h, BACKGROUND, Value::I32(1));
    }
    adopt_thread(i, h);
    Ok(Some(Value::Obj(h)))
}

/// `ThreadPool.QueueUserWorkItem(callback[, state[, preferLocal]])`: on the
/// pool, or here and now where there are no threads. Nobody holds a task to
/// look at, so an exception that leaves the callback ends the program.
fn queue_user_work(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let callback = arg(i, a, 0)?;
    let Some(delegate) = callback.as_handle().filter(|h| !h.is_null()) else {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'callBack')"));
    };
    let state = if a.len() > 1 { arg(i, a, 1)? } else { Value::Null };
    #[cfg(feature = "threads")]
    {
        let mut held = vec![delegate];
        state.trace_handles(&mut held);
        crate::tasks::queue_rooted(i, core::time::Duration::ZERO, &held, move |worker| {
            if let Err(e) = invoke_delegate(worker, callback, Some(state)) {
                worker.report_unhandled(&e);
            }
        });
    }
    #[cfg(not(feature = "threads"))]
    {
        let _ = delegate;
        invoke_delegate(i, callback, Some(state))?;
    }
    Ok(Some(Value::I32(1)))
}

/// Makes `h` this interpreter's `Thread.CurrentThread`.
fn adopt_thread(i: &mut Interpreter, h: rustclr_gc::Handle) {
    i.heap.pin(h);
    i.native_state.insert(CURRENT_THREAD, alloc::boxed::Box::new(h));
}

/// Runs the thread body synchronously; see this module's note on serialisation.
/// The slot on a `Thread` holding the id of the OS thread it started.
/// Unused without `std`, where `Thread.Start` runs the body synchronously.
#[cfg(feature = "threads")]
const THREAD_ID: usize = 1;

/// `Thread.Start()` — spawns.
#[cfg(feature = "threads")]
fn start_thread(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let this = arg_handle(interp, args, 0)?;
    let body = interp
        .heap
        .with::<ClrObject, _>(this, |o| o.fields.first().cloned())
        .flatten()
        .unwrap_or(Value::Null);
    let parameter = if args.len() > 1 { Some(arg(interp, args, 1)?) } else { None };

    let context = interp.flow.captured();
    if !context.is_null() {
        interp.heap.pin(context);
    }
    let started = interp.spawn(interp.new_host(), move |worker| {
        worker.flow = rustclr_core::Flow { context, ..Default::default() };
        if !context.is_null() {
            worker.heap.unpin(context);
        }
        set_thread_slot(worker, this, MANAGED_ID, Value::I32(crate::runtime::managed_thread_id()));
        adopt_thread(worker, this);
        invoke_delegate(worker, body, parameter).map(|_| ())
    });
    if started.is_err() && !context.is_null() {
        interp.heap.unpin(context);
    }
    let id = started?;

    // The id goes on the instance so `Join` can find the thread again. The
    // delegate is slot zero, so this is slot one.
    interp.heap.with_mut::<ClrObject, _>(this, |o| {
        while o.fields.len() <= THREAD_ID {
            o.fields.push(Value::Null);
        }
        o.fields[THREAD_ID] = Value::I64(id as i64);
    });
    Ok(None)
}

/// Without `std` there is nothing to spawn onto, so the body runs inline.
#[cfg(not(feature = "threads"))]
fn start_thread(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    run_thread_body(interp, args)
}

#[cfg(feature = "threads")]
fn join_thread(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let this = arg_handle(interp, args, 0)?;
    let id = interp
        .heap
        .with::<ClrObject, _>(this, |o| o.fields.get(THREAD_ID).cloned())
        .flatten()
        .and_then(|v| v.as_i64());
    if let Some(id) = id {
        interp.join(id as u64)?;
    }
    Ok(None)
}

#[cfg(not(feature = "threads"))]
fn join_thread(_i: &mut Interpreter, _a: &[Value]) -> ExecResult<Option<Value>> {
    Ok(None)
}

#[allow(dead_code)]
fn run_thread_body(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let this = arg_handle(interp, args, 0)?;
    let body = interp
        .heap.with::<ClrObject, _>(this, |o| o.fields.first().cloned()).flatten()
        .unwrap_or(Value::Null);

    // A parameterised start passes its argument through.
    let parameter = if args.len() > 1 { Some(arg(interp, args, 1)?) } else { None };
    invoke_delegate(interp, body, parameter)?;
    Ok(None)
}

/// Calls a delegate value with an optional single argument.
fn invoke_delegate(
    interp: &mut Interpreter,
    delegate: Value,
    parameter: Option<Value>,
) -> ExecResult<Option<Value>> {
    let Some(handle) = delegate.as_handle().filter(|h| !h.is_null()) else {
        return Err(ExecutionError::null_reference());
    };
    let targets = interp
        .heap.with::<ClrDelegate, _>(handle, |d| d.targets.clone())
        .ok_or_else(ExecutionError::null_reference)?;

    let mut result = None;
    for target in targets {
        let mut call_args = Vec::with_capacity(2);
        if !target.receiver.is_null() {
            call_args.push(interp.delegate_receiver(&target));
        }
        // Pass the state argument only when the target expects one.
        if let Some(value) = parameter.clone() {
            let expects = interp.loader.registry.method(target.method).signature.params.len();
            if expects > 0 {
                call_args.push(value);
            }
        }
        result = interp.invoke_in_construction(target.method, call_args, target.construction)?;
    }
    Ok(result)
}

// ── Monitor ──────────────────────────────────────────────────────────────────

/// What `Exit`, `Wait` and `Pulse` say to a thread that has not entered.
fn not_held() -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::Managed("System.Threading.SynchronizationLockException".into()),
        "Object synchronization method was called from an unsynchronized block of code.",
    )
}

fn register_monitor(interp: &mut Interpreter) {
    // `lock (x) { … }` compiles to Enter(x, ref taken) / Exit(x) in a finally.
    // The `taken` flag has to be set or the generated `finally` skips the Exit.
    //
    // These genuinely exclude now. While threads were serialised a no-op was
    // harmless; with `Thread.Start` spawning, a lock that excludes nothing is a
    // data race in the user's program — `lock (gate) counter++` on two threads
    // gave 1,863 of 2,000 the first time it was tried.
    interp.register_native("System.Threading.Monitor::Enter(object,bool&)", |i, a| {
        let object = arg_handle(i, a, 0)?;
        i.monitor_enter(object);
        if let Some(Value::Ref(target)) = a.get(1) {
            let slot: ByRef = target.clone();
            i.store_indirect_public(slot, Value::I32(1))?;
        }
        Ok(None)
    });
    for member in ["Enter(object)", "Enter/1"] {
        interp.register_native(key_monitor(member), |i, a| {
            let object = arg_handle(i, a, 0)?;
            i.monitor_enter(object);
            Ok(None)
        });
    }
    for member in ["Exit(object)", "Exit/1"] {
        interp.register_native(key_monitor(member), |i, a| {
            let object = arg_handle(i, a, 0)?;
            if i.monitor_exit(object) { Ok(None) } else { Err(not_held()) }
        });
    }
    // `Monitor.Wait` releases the lock, waits for a pulse, and retakes it at the
    // depth it had. That is what a producer/consumer queue is built from, and
    // what `lock`/`Wait`/`Pulse` means in C#.
    for member in ["Wait(object)", "Wait/1", "Wait(object,int)", "Wait/2"] {
        interp.register_native(key_monitor(member), |i, a| {
            let object = arg_handle(i, a, 0)?;
            // The overload taking a timeout reports whether it was pulsed
            // before the time ran out. A negative timeout is `Infinite`.
            // Static, so argument 0 is the object and argument 1 the timeout:
            // two arguments in total, not three.
            let timeout = match a.len() > 1 {
                true => match arg_i32(i, a, 1)? {
                    ms if ms < 0 => None,
                    ms => Some(core::time::Duration::from_millis(ms as u64)),
                },
                false => None,
            };
            match i.monitor_wait(object, timeout) {
                rustclr_core::monitor::Wait::Pulsed => Ok(Some(Value::I32(1))),
                rustclr_core::monitor::Wait::TimedOut => Ok(Some(Value::I32(0))),
                rustclr_core::monitor::Wait::NotHeld => Err(not_held()),
            }
        });
    }
    for member in ["Pulse(object)", "Pulse/1", "PulseAll(object)", "PulseAll/1"] {
        interp.register_native(key_monitor(member), |i, a| {
            let object = arg_handle(i, a, 0)?;
            if !i.monitor_held(object) {
                return Err(not_held());
            }
            i.monitor_pulse(object);
            Ok(None)
        });
    }
    interp.register_native("System.Threading.Monitor::IsEntered(object)", |i, a| {
        let object = arg_handle(i, a, 0)?;
        Ok(Some(Value::I32(i.monitor_held(object) as i32)))
    });
}

// ── Interlocked ──────────────────────────────────────────────────────────────

/// A key on `System.Threading.Monitor`.
fn key_monitor(member: &str) -> &'static str {
    alloc::boxed::Box::leak(
        alloc::format!("System.Threading.Monitor::{member}").into_boxed_str(),
    )
}

fn register_volatile(interp: &mut Interpreter) {
    // Every slot two threads can both reach — the heap, static storage — is
    // behind a lock here, so a plain read already sees what a `Volatile.Read`
    // is asking for. These exist so the members resolve, not because they add
    // ordering the runtime was missing.
    for member in ["Read/1", "Read(int&)"] {
        interp.register_native(key_volatile(member), |i, a| {
            let read = Place::of(i, a)?.load(i)?;
            // An object another thread put there may be of a type made there.
            i.loader.catch_up();
            Ok(Some(read))
        });
    }
    for member in ["Write/2", "Write(int&,int)"] {
        interp.register_native(key_volatile(member), |i, a| {
            let value = arg(i, a, 1)?;
            Place::of(i, a)?.store(i, value)?;
            Ok(None)
        });
    }
}

fn key_volatile(member: &str) -> &'static str {
    alloc::boxed::Box::leak(
        alloc::format!("System.Threading.Volatile::{member}").into_boxed_str(),
    )
}

fn register_interlocked(interp: &mut Interpreter) {
    interp.register_native("System.Threading.Interlocked::Add(int&,int)", |i, a| {
        atomic_update(i, a, |current, operand| current.wrapping_add(operand))
    });
    interp.register_native("System.Threading.Interlocked::Increment(int&)", |i, a| {
        atomic_update_by(i, a, 1)
    });
    interp.register_native("System.Threading.Interlocked::Decrement(int&)", |i, a| {
        atomic_update_by(i, a, -1)
    });
    interp.register_native("System.Threading.Interlocked::Exchange(int&,int)", |i, a| {
        let place = Place::of(i, a)?;
        let replacement = arg_i32(i, a, 1)?;
        i.interlocked(|i| {
            let previous = place.load(i)?.as_i32().unwrap_or(0);
            place.store(i, Value::I32(replacement))?;
            Ok(Some(Value::I32(previous)))
        })
    });
}

/// The rest of `Interlocked`: `long`, `double` and reference overloads,
/// `CompareExchange`, `Read`, `And` and `Or`.
///
/// Keyed by arity, so they serve every overload the typed `int` keys above do
/// not. Each works on whatever shape the slot holds — `I32`, `I64`, `F64`, a
/// reference — because the slot's value already carries its type.
fn register_interlocked_rest(interp: &mut Interpreter) {
    const I: &str = "System.Threading.Interlocked::";
    let k = |m: &str| -> &'static str { Box::leak(format!("{I}{m}").into_boxed_str()) };
    interp.register_native(k("Increment/1"), |i, a| add_to(i, a, Value::I32(1)));
    interp.register_native(k("Decrement/1"), |i, a| add_to(i, a, Value::I32(-1)));
    interp.register_native(k("Add/2"), |i, a| {
        let operand = arg(i, a, 1)?;
        add_to(i, a, operand)
    });
    interp.register_native(k("Exchange/2"), |i, a| {
        let place = Place::of(i, a)?;
        let replacement = arg(i, a, 1)?;
        i.interlocked(|i| {
            let previous = place.load(i)?;
            place.store(i, replacement)?;
            Ok(Some(previous))
        })
    });
    interp.register_native(k("CompareExchange/3"), |i, a| {
        let place = Place::of(i, a)?;
        let replacement = arg(i, a, 1)?;
        let comparand = arg(i, a, 2)?;
        i.interlocked(|i| {
            let current = place.load(i)?;
            if same(&current, &comparand) {
                place.store(i, replacement)?;
            }
            Ok(Some(current))
        })
    });
    interp.register_native(k("Read/1"), |i, a| {
        let place = Place::of(i, a)?;
        i.interlocked(|i| Ok(Some(place.load(i)?)))
    });
    interp.register_native(k("And/2"), |i, a| bitwise(i, a, false));
    interp.register_native(k("Or/2"), |i, a| bitwise(i, a, true));
    interp.register_native(k("MemoryBarrier()"), |_i, _a| Ok(None));
}

/// `Interlocked.And` / `Or`, which return the slot's *original* value.
fn bitwise(interp: &mut Interpreter, args: &[Value], or: bool) -> ExecResult<Option<Value>> {
    let place = Place::of(interp, args)?;
    let operand = arg(interp, args, 1)?;
    interp.interlocked(|i| {
        let current = place.load(i)?;
        let updated = match &current {
            Value::I64(x) => {
                let y = operand.as_i64().unwrap_or(0);
                Value::I64(if or { x | y } else { x & y })
            }
            x => {
                let (x, y) = (x.as_i32().unwrap_or(0), operand.as_i32().unwrap_or(0));
                Value::I32(if or { x | y } else { x & y })
            }
        };
        place.store(i, updated)?;
        Ok(Some(current))
    })
}

/// What the `ref` of an atomic operation names: a slot of this runtime's, or
/// for `ref *p` the number a pointer leads to.
enum Place {
    Slot(ByRef),
    At(RawPtr, Primitive),
}

impl Place {
    fn of(i: &Interpreter, args: &[Value]) -> ExecResult<Self> {
        match args.first() {
            Some(Value::Ref(slot)) => Ok(Self::Slot(slot.clone())),
            Some(v) => {
                let Some(p) = i.as_raw_pointer(v).filter(|p| !p.is_null()) else { return Err(ExecutionError::null_reference()) };
                let Some(kind) = pointed_to(i) else {
                    return Err(ExecutionError::Unsupported("an atomic operation on what a pointer leads to, of a type that is no number".into()));
                };
                Ok(Self::At(p, kind))
            }
            None => Err(ExecutionError::null_reference()),
        }
    }

    fn load(&self, i: &mut Interpreter) -> ExecResult<Value> {
        match self {
            Self::Slot(slot) => i.load_indirect_public(slot.clone()),
            Self::At(p, kind) => i.read_pointer_as(*p, *kind),
        }
    }

    fn store(&self, i: &mut Interpreter, value: Value) -> ExecResult<()> {
        match self {
            Self::Slot(slot) => i.store_indirect_public(slot.clone(), value),
            Self::At(p, kind) => i.write_pointer_as(*p, value, *kind),
        }
    }
}

/// The type of the first parameter's target in the overload being called: a
/// pointer itself does not say what it points to.
fn pointed_to(i: &Interpreter) -> Option<Primitive> {
    let method = i.loader.registry.method(i.current_native_method()?);
    let TypeSig::ByRef(inner) = method.signature.params.first()?.unwrap_modifiers() else { return None };
    Some(match inner.unwrap_modifiers() {
        TypeSig::Boolean => Primitive::Boolean,
        TypeSig::Char => Primitive::Char,
        TypeSig::I1 => Primitive::SByte,
        TypeSig::U1 => Primitive::Byte,
        TypeSig::I2 => Primitive::Int16,
        TypeSig::U2 => Primitive::UInt16,
        TypeSig::I4 => Primitive::Int32,
        TypeSig::U4 => Primitive::UInt32,
        TypeSig::I8 => Primitive::Int64,
        TypeSig::U8 => Primitive::UInt64,
        TypeSig::R4 => Primitive::Single,
        TypeSig::R8 => Primitive::Double,
        TypeSig::IntPtr => Primitive::IntPtr,
        TypeSig::UIntPtr => Primitive::UIntPtr,
        TypeSig::MVar(n) => {
            let ty = *i.method_arguments().get(*n as usize)?;
            i.loader.registry.ty(ty).primitive.or_else(|| i.loader.enum_storage(ty))?
        }
        _ => return None,
    })
}

/// `Interlocked.Add`/`Increment`/`Decrement` on an `int` or a `long` slot,
/// returning the new value with the slot's own width.
fn add_to(interp: &mut Interpreter, args: &[Value], operand: Value) -> ExecResult<Option<Value>> {
    let place = Place::of(interp, args)?;
    interp.interlocked(|i| {
        let current = place.load(i)?;
        let updated = match current {
            Value::I64(x) => Value::I64(x.wrapping_add(operand.as_i64().unwrap_or(0))),
            other => match operand {
                // A `long` operand on a slot that was never written (null).
                Value::I64(y) => Value::I64(other.as_i64().unwrap_or(0).wrapping_add(y)),
                y => Value::I32(other.as_i32().unwrap_or(0).wrapping_add(y.as_i32().unwrap_or(0))),
            },
        };
        place.store(i, updated.clone())?;
        Ok(Some(updated))
    })
}

/// The comparison `CompareExchange` makes: numeric equality for numbers (by
/// bits for floating point, as the hardware instruction compares), identity
/// for references.
fn same(a: &Value, b: &Value) -> bool {
    match (a, b) {
        (Value::I32(x), Value::I32(y)) => x == y,
        (Value::I64(x) | Value::NativeInt(x), Value::I64(y) | Value::NativeInt(y)) => x == y,
        (Value::F(x), Value::F(y)) => x.to_bits() == y.to_bits(),
        (Value::Null, Value::Null) => true,
        (Value::Null, Value::Obj(h)) | (Value::Obj(h), Value::Null) => h.is_null(),
        (Value::Obj(x), Value::Obj(y)) => x == y,
        // A slot never written holds null, which is the zero of every type.
        (Value::Null, other) | (other, Value::Null) => {
            other.as_i64() == Some(0) || matches!(other, Value::F(f) if *f == 0.0)
        }
        (x, y) => x == y,
    }
}

fn atomic_update(
    interp: &mut Interpreter,
    args: &[Value],
    combine: fn(i32, i32) -> i32,
) -> ExecResult<Option<Value>> {
    let place = Place::of(interp, args)?;
    let operand = arg_i32(interp, args, 1)?;
    // Read, combine and write with no other thread inside an interlocked
    // operation. Each of those three steps takes a lock of its own, so without
    // this two threads interleave between them and an update is lost — which
    // is precisely what `Interlocked` exists to prevent.
    interp.interlocked(|i| {
        let current = place.load(i)?.as_i32().unwrap_or(0);
        let updated = combine(current, operand);
        place.store(i, Value::I32(updated))?;
        Ok(Some(Value::I32(updated)))
    })
}

fn atomic_update_by(
    interp: &mut Interpreter,
    args: &[Value],
    delta: i32,
) -> ExecResult<Option<Value>> {
    let place = Place::of(interp, args)?;
    // Gated for the same reason `atomic_update` is: the read and the write are
    // separate locks, and two threads that interleave between them lose an
    // increment. This one was missed the first time, and four threads bumping
    // a counter 5,000 times each reached 18,828 of 20,000.
    interp.interlocked(|i| {
        let updated = place.load(i)?.as_i32().unwrap_or(0).wrapping_add(delta);
        place.store(i, Value::I32(updated))?;
        Ok(Some(Value::I32(updated)))
    })
}

// ── Type handles ─────────────────────────────────────────────────────────────

fn register_type(interp: &mut Interpreter) {
    // `typeof(T)` becomes `ldtoken T; call Type.GetTypeFromHandle`. The token is
    // carried through as-is, which is enough for the identity comparisons
    // records generate — but not for anything that inspects the type.
    interp.register_native("System.Type::GetTypeFromHandle/1", |i, a| {
        Ok(Some(arg(i, a, 0)?))
    });
    interp.register_native("System.Type::op_Equality/2", |i, a| {
        let left = arg(i, a, 0)?;
        let right = arg(i, a, 1)?;
        Ok(Some(Value::I32((left.as_i64() == right.as_i64()) as i32)))
    });
    interp.register_native("System.Type::op_Inequality/2", |i, a| {
        let left = arg(i, a, 0)?;
        let right = arg(i, a, 1)?;
        Ok(Some(Value::I32((left.as_i64() != right.as_i64()) as i32)))
    });

}


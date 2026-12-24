//! Runtime async (.NET 11): `async` methods with no state machine.
//!
//! With `<Features>runtime-async=on</Features>` Roslyn stops lowering an
//! `async` method to a state machine. The method is flagged `cil managed
//! async` (`MethodImplOptions.Async`, `0x2000`), its IL returns the task's
//! *result* — `ldarg.0; ldc.i4.2; mul; ret` for a `Task<int>` — and each
//! `await` is a call:
//!
//! ```text
//! call  Task<int> Program::Callee(int32)
//! call  !!0 AsyncHelpers::Await<int32>(Task<!!0>)
//! ```
//!
//! What a state machine did with fields, the runtime now does with the frame:
//!
//! * **`ret`** from such a frame hands its caller a *task* carrying the value —
//!   a fresh completed one, or, if the method suspended earlier, the one its
//!   caller already holds, now completed.
//! * **An exception escaping it** faults that task instead of unwinding into
//!   the caller, exactly as a state machine's `SetException` did.
//! * **`AsyncHelpers.Await` on a task still running** parks the frame: it is
//!   taken off the frame stack whole, put in a heap cell the collector traces,
//!   and registered on the awaited task. The caller receives the pending task.
//!   When the awaited task finishes, whichever thread finishes it pushes the
//!   frame back with the awaited value — or throws the awaited exception *in*
//!   it, so the method's own `try` sees it — and runs it on.
//!
//! Only ever **one** frame is parked. `Await` is called from the async
//! method's own body, so nothing above that frame is live when it suspends;
//! the frames below are its callers, and they carry on with the task. That is
//! why this needs no stack switching, and why it works in the interpreter on a
//! board as well as on a thread pool.
//!
//! The task's layout belongs to RustBCL, so the core asks it through
//! [`AsyncRuntime`] to make, complete, fault and wait on tasks. Nothing here
//! knows what a task looks like.

use super::*;
use crate::gc::{GcObject, Tracer};
use core::any::Any;

/// How the task library makes and completes tasks for runtime-async methods.
///
/// Plain function pointers, so a worker thread's interpreter copies it.
#[derive(Clone, Copy)]
pub struct AsyncRuntime {
    /// A pending task for `method` to complete later: it is suspending for the
    /// first time and its caller needs something to hold.
    pub pending: fn(&mut Interpreter, MethodId) -> ExecResult<Handle>,
    /// `method` returned `value`. Completes `task` — or, when it is null
    /// because the method never suspended, makes an already completed one —
    /// and answers what the caller receives.
    pub complete: fn(&mut Interpreter, MethodId, Handle, Option<Value>) -> ExecResult<Value>,
    /// An exception escaped `method`: faults (or cancels) `task`, made fresh
    /// when null, and answers what the caller receives.
    pub fault: fn(&mut Interpreter, MethodId, Handle, Handle) -> ExecResult<Value>,
    /// Arranges for the suspended frame in `cell` to be resumed, through
    /// [`Interpreter::resume_suspended`], once `waiter` has finished.
    pub await_on: fn(&mut Interpreter, Value, Handle) -> ExecResult<()>,
}

/// A runtime-async frame parked on a task. Lives on the heap so that the
/// collector traces what the frame holds while nothing else refers to it but
/// the awaited task's waiting list.
pub struct SuspendedFrame {
    frame: Option<Frame>,
    wants_result: bool,
    /// The execution context it was parked in, and goes on in.
    flow: Handle,
    /// The synchronization context it goes on in, null for anywhere.
    posting: Handle,
}

impl GcObject for SuspendedFrame {
    fn trace(&self, tracer: &mut Tracer) {
        let Some(frame) = &self.frame else { return };
        let mut handles = Vec::new();
        handles.extend([self.flow, self.posting].into_iter().filter(|h| !h.is_null()));
        for v in frame.args.iter().chain(&frame.locals).chain(&frame.stack) {
            v.trace_handles(&mut handles);
        }
        if !frame.async_task.is_null() {
            handles.push(frame.async_task);
        }
        if let Some(pending) = frame.pending_newobj {
            handles.push(pending);
        }
        // Suspended inside a `catch` or `finally`: the exception it is for.
        frame.exceptions(&mut handles);
        tracer.edges(handles);
    }

    fn size_hint(&self) -> usize {
        let slots = self.frame.as_ref().map_or(0, |f| f.args.len() + f.locals.len() + f.stack.len());
        64 + slots * core::mem::size_of::<Value>()
    }

    fn type_name(&self) -> &str {
        "suspended async method"
    }

    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

impl Interpreter {
    /// Installs the task library's side of runtime async.
    pub fn set_async_runtime(&mut self, runtime: AsyncRuntime) {
        self.async_runtime = Some(runtime);
    }

    /// Whether `handle` is a parked runtime-async frame — what a task's
    /// waiting list holds for a runtime-async `await`.
    pub fn is_suspended_frame(&self, handle: Handle) -> bool {
        self.heap.with::<SuspendedFrame, _>(handle, |_| ()).is_some()
    }

    fn async_runtime(&self) -> ExecResult<AsyncRuntime> {
        self.async_runtime.ok_or_else(|| {
            ExecutionError::MissingImplementation(
                "a runtime-async method (MethodImplOptions.Async) needs the task library, which is not installed".into(),
            )
        })
    }

    /// `ret` from a runtime-async frame: the task its caller receives.
    pub(super) fn finish_async(&mut self, method: MethodId, task: Handle, value: Option<Value>) -> ExecResult<Value> {
        let runtime = self.async_runtime()?;
        // The frame is gone, so the value and the task live only here until
        // the task holds them.
        let mut roots: Vec<Value> = value.iter().cloned().collect();
        if !task.is_null() {
            roots.push(Value::Obj(task));
        }
        self.with_roots(&roots, |i| (runtime.complete)(i, method, task, value))
    }

    /// An exception left a runtime-async frame: the faulted task its caller
    /// receives.
    pub(super) fn fault_async(&mut self, method: MethodId, task: Handle, exception: Handle) -> ExecResult<Value> {
        let runtime = self.async_runtime()?;
        let mut roots = vec![Value::Obj(exception)];
        if !task.is_null() {
            roots.push(Value::Obj(task));
        }
        self.with_roots(&roots, |i| (runtime.fault)(i, method, task, exception))
    }

    /// Parks the top frame on `waiter` and hands its caller the pending task.
    ///
    /// Answers `Some(task)` when the frame was the bottom of the current
    /// invocation, so the task is that invocation's result, as `ret` would be.
    pub(super) fn suspend_top(&mut self, waiter: Value, wants_result: bool) -> ExecResult<Option<Value>> {
        let Some(top) = self.frames.last() else {
            return Err(ExecutionError::InvalidProgram("AsyncHelpers.Await with no method running".into()));
        };
        if !top.code.runtime_async || top.is_filter {
            // .NET's runtime refuses this too: only a method compiled as
            // runtime-async has a continuation to capture.
            return Err(ExecutionError::exception(
                ClrExceptionKind::InvalidOperation,
                "AsyncHelpers.Await may only be called from a method compiled with runtime async (MethodImplOptions.Async).",
            ));
        }
        let runtime = self.async_runtime()?;
        let method = top.method;

        // Everything that allocates happens while the frame is still on the
        // stack, where its values are roots.
        let waiter_root = [waiter.clone()];
        let mut task = top.async_task;
        if task.is_null() {
            task = self.with_roots(&waiter_root, |i| (runtime.pending)(i, method))?;
            if let Some(f) = self.frames.last_mut() {
                f.async_task = task;
            }
        }
        let cell = self.with_roots(&waiter_root, |i| {
            let flow = i.flow.captured();
            let posting = if core::mem::take(&mut i.await_posts) { i.flow.posting } else { Handle::NULL };
            i.heap.alloc(SuspendedFrame { frame: None, wants_result, flow, posting })
        });

        let mut frame = self.frames.pop();
        self.heap.with_mut::<SuspendedFrame, _>(cell, |c| c.frame = frame.take());

        let roots = [Value::Obj(cell), Value::Obj(task), waiter.clone()];
        self.with_roots(&roots, |i| (runtime.await_on)(i, waiter, cell))?;

        // The caller gets the pending task, just as if the method had returned.
        let value = Value::Obj(task);
        if self.frames.len() <= self.frame_floor {
            return Ok(Some(value));
        }
        match self.frames.last_mut() {
            Some(caller) => {
                caller.stack.push(value);
                Ok(None)
            }
            None => Ok(Some(value)),
        }
    }

    /// The synchronization context the frame parked in `cell` goes on in, null
    /// for anywhere; `None` when `cell` is no parked frame.
    pub fn suspended_posting(&self, cell: Handle) -> Option<Handle> {
        self.heap.with::<SuspendedFrame, _>(cell, |c| c.posting)
    }

    /// Resumes the frame parked in `cell`, on this thread, and runs it until
    /// it returns or parks again.
    ///
    /// `outcome` is what the await produced: its value, or the exception it
    /// rethrows, which is raised *inside* the resumed method so that the
    /// method's own `catch` and `finally` see it.
    pub fn resume_suspended(&mut self, cell: Handle, outcome: ExecResult<Value>) -> ExecResult<()> {
        let taken = self.heap.with_mut::<SuspendedFrame, _>(cell, |c| (c.frame.take(), c.wants_result, c.flow));
        let Some((Some(mut frame), wants_result, flow)) = taken else {
            return Err(ExecutionError::InvalidProgram(
                "a suspended async method was resumed twice, or was never suspended".into(),
            ));
        };
        // The frame may have been parked by another thread, whose compiled
        // code this one does not share, and whose frame ids are its own.
        frame.code = match self.code_cache.get(frame.method.index()) {
            Some(Some(c)) => CodeRef(Arc::as_ptr(c)),
            _ => CodeRef(Arc::as_ptr(&self.compile(frame.method)?)),
        };
        frame.id = self.next_frame_id;
        self.next_frame_id = self.next_frame_id.wrapping_add(1).max(1);

        let base = self.frames.len();
        let previous_floor = core::mem::replace(&mut self.frame_floor, base);
        self.frames.push(frame);
        let result = self.with_flow(flow, |i| i.run_resumed(base, outcome, wants_result));
        self.frame_floor = previous_floor;
        if result.is_err() {
            self.frames.truncate(base);
        }
        result
    }

    fn run_resumed(&mut self, base: usize, outcome: ExecResult<Value>, wants_result: bool) -> ExecResult<()> {
        match outcome {
            Ok(value) => {
                if wants_result {
                    if let Some(f) = self.frames.last_mut() {
                        f.stack.push(value);
                    }
                }
            }
            Err(e) if e.is_managed_exception() => {
                if self.dispatch_exception(e, base)?.is_some() {
                    // Not caught: the method's task is faulted, and done.
                    return Ok(());
                }
            }
            Err(e) => return Err(e),
        }
        self.run_until(base).map(|_| ())
    }
}

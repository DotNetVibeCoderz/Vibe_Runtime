//! Exception dispatch: two-pass unwinding with `finally` support.
//!
//! `try`/`catch`/`finally` in IL is not structured control flow — it is a table
//! of offset ranges plus the `leave` and `endfinally` instructions. This module
//! implements the state machine that connects them:
//!
//! * `leave` queues every `finally` between the current position and the
//!   target, then runs them in order before branching.
//! * A thrown exception searches each frame for a matching `catch`, running any
//!   intervening `finally` blocks as the stack unwinds.
//! * `endfinally` advances that queue, either running the next `finally`,
//!   branching to the pending `leave` target, or resuming propagation.

use super::*;

#[allow(unused_imports)]
use crate::prelude::*;

impl Interpreter {
    /// Turns a thrown object into a propagating error.
    pub fn exception_from_handle(&mut self, handle: Handle) -> ExecutionError {
        let type_name = self.type_name_of(handle);
        // the runtime's own exceptions are ClrException; `new MyException("..")`
        // is a plain object whose first field (System.Exception's) holds the
        // message -- without reading it, every unhandled or traced exception a
        // program threw itself printed an empty message
        let message = match self.heap.with::<ClrException, _>(handle, |e| e.message.clone()) {
            Some(m) => m,
            None => match self.heap.with::<crate::ClrObject, _>(handle, |o| o.fields.first().cloned()) {
                Some(Some(Value::Obj(text))) if !text.is_null() => self.string_value(text).unwrap_or_default(),
                _ => String::new(),
            },
        };
        ExecutionError::Exception {
            kind: ClrExceptionKind::Managed(type_name),
            message,
            object: handle,
        }
    }

    /// Allocates the managed object for an exception raised by the runtime.
    pub fn materialise_exception(&mut self, error: &mut ExecutionError) -> Handle {
        let ExecutionError::Exception { kind, message, object } = error else {
            return Handle::NULL;
        };
        if !object.is_null() && self.heap.is_valid(*object) {
            let object = *object;
            self.extend_trace(object);
            return object;
        }
        // One of the rarer exceptions may be in an assembly nothing needed yet.
        let type_id = self
            .loader
            .type_or_offer(kind.type_name())
            .ok()
            .flatten()
            .unwrap_or_else(|| self.loader.core().exception);
        let handle = self.alloc_counted(type_id, ClrException {
            type_id,
            message: message.clone(),
            inner: Handle::NULL,
            stack_trace: Default::default(),
            more: Handle::NULL,
        });
        *object = handle;
        self.begin_trace(handle);
        #[cfg(feature = "std")]
        if super::trace_throw_from_environment() {
            std::eprintln!("[raised] {error}");
            for line in self.stack_trace() {
                std::eprintln!("{line}");
            }
        }
        handle
    }

    /// Propagates an exception, unwinding frames until a handler is found.
    ///
    /// Returns `Ok(())` when a handler (or a `finally`) took control, so the
    /// caller should keep stepping. Returns `Err` when the exception escaped
    /// past `base_depth`.
    /// Dispatches an exception, keeping its object alive while it happens.
    ///
    /// The object lives in a Rust local for the whole of the search below, and
    /// a filter is *managed code* that can allocate and therefore collect. So
    /// it is registered as a root for the duration and released afterwards —
    /// on every path, which is why this wrapper exists rather than a push and
    /// a pop around a body full of `?`.
    pub(super) fn dispatch_exception(
        &mut self,
        error: ExecutionError,
        base_depth: usize,
    ) -> ExecResult<Option<Value>> {
        let depth = self.dispatching.len();
        let outcome = self.dispatch_exception_inner(error, base_depth);
        self.dispatching.truncate(depth);
        outcome
    }

    fn dispatch_exception_inner(
        &mut self,
        mut error: ExecutionError,
        base_depth: usize,
    ) -> ExecResult<Option<Value>> {
        let exception_object = self.materialise_exception(&mut error);
        self.dispatching.push(exception_object);
        let exception_type = self.type_of(exception_object);

        while self.frames.len() > base_depth {
            let offset = self.frame_ref().executing_offset();
            let clauses = if self.frame_ref().passed_through {
                Vec::new()
            } else {
                self.frame_ref().code.exception_clauses.clone()
            };

            // Innermost clauses come first in the table, which is the order a
            // handler search must respect.
            let mut catch_target = None;
            let mut finallies = Vec::new();

            for clause in &clauses {
                if !clause.try_contains(offset) {
                    continue;
                }
                match clause.kind {
                    HandlerKind::Catch(type_token) => {
                        if catch_target.is_none()
                            && self.catch_matches(type_token, exception_type)?
                        {
                            catch_target = Some(clause.handler_offset);
                        }
                    }
                    HandlerKind::Filter(filter_offset) => {
                        // A filter is managed code that runs *during* the
                        // unwind, before any frame below is discarded — which
                        // is the whole reason `catch when` can inspect state
                        // that a catch block would arrive too late to see.
                        if catch_target.is_none()
                            && self.run_filter(filter_offset, exception_object)?
                        {
                            catch_target = Some(clause.handler_offset);
                        }
                    }
                    HandlerKind::Finally | HandlerKind::Fault => {
                        // A finally already executing for this exception must
                        // not run again.
                        if !clause.handler_contains(offset) {
                            finallies.push(clause.handler_offset);
                        }
                    }
                }
                if catch_target.is_some() {
                    break;
                }
            }

            if catch_target.is_some() {
                self.end_trace(exception_object, self.steps().len());
            }

            if !finallies.is_empty() {
                // Run the finally blocks first; propagation resumes afterwards.
                let first = finallies.remove(0);
                let frame = self.frame();
                frame.settle_handlers(first);
                frame.unwinds.push(Unwind {
                    running: first,
                    pending: finallies,
                    resume: catch_target.unwrap_or(PROPAGATE),
                    exception: Some(Box::new(error)),
                });
                frame.stack.clear();
                self.branch_to(first)?;
                return Ok(None);
            }

            if let Some(handler) = catch_target {
                let frame = self.frame();
                frame.settle_handlers(handler);
                frame.handling.push((handler, Box::new(error)));
                // A catch handler starts with just the exception on the stack.
                frame.stack.clear();
                frame.stack.push(Value::Obj(exception_object));
                self.branch_to(handler)?;
                return Ok(None);
            }

            if self.frame_ref().code.runtime_async && !self.frame_ref().is_filter {
                self.end_trace(exception_object, self.steps().len());
            }
            let popped = self.frames.pop();
            // A runtime-async method catches nothing more, so the exception
            // becomes its task's — and its caller sees a returned task, not a
            // throw. `exception_object` is in `dispatching`, so it is rooted.
            if let Some(f) = popped.filter(|f| f.code.runtime_async && !f.is_filter) {
                let value = self.fault_async(f.method, f.async_task, exception_object)?;
                if self.frames.len() > base_depth && self.frames.len() > self.frame_floor {
                    if let Some(caller) = self.frames.last_mut() {
                        caller.stack.push(value);
                    }
                    return Ok(None);
                }
                return Ok(Some(value));
            }
        }

        Err(error)
    }

    /// Runs the filter block at IL offset `offset` of the method hosted at
    /// `at`, which has to be the last frame. See [`Self::host_enter`].
    pub fn host_filter(&mut self, at: usize, offset: u32, exception: Handle) -> bool {
        debug_assert_eq!(self.frames.len(), at + 1);
        self.run_filter(offset, exception).unwrap_or(false)
    }

    /// Runs a filter block and reports whether it selected its handler.
    ///
    /// ECMA-335 III.19: the filter starts with the exception on the evaluation
    /// stack and ends at `endfilter`, which leaves an `int32` —
    /// `exception_execute_handler` (1) to take the exception, anything else to
    /// keep searching.
    ///
    /// The filter runs in a frame of its own rather than by rewinding the
    /// current one. It shares the method and the arguments, and takes a copy of
    /// the locals which `endfilter` writes back — so a filter both reads and
    /// writes the frame it is unwinding, which is what the spec says and what
    /// `catch (E e) when (Log(ref buffer))` depends on. A filter that throws
    /// skips the write-back, because its locals are then in an unknown state.
    ///
    /// A filter that throws is contained here: the spec says such an exception
    /// is swallowed and the filter treated as declining, and letting it escape
    /// would replace the exception being dispatched with one from the code
    /// asking about it.
    fn run_filter(&mut self, filter_offset: u32, exception: Handle) -> ExecResult<bool> {
        if self.frames.len() >= self.limits.max_frames {
            // Out of stack while unwinding. Declining is the safe answer: it
            // keeps the original exception travelling.
            return Ok(false);
        }

        let base = self.frames.len();
        let template = self.frame_ref();
        let mut frame = Frame {
            method: template.method,
            assembly: template.assembly,
            id: self.next_frame_id,
            code: template.code.clone(),
            args: template.args.clone(),
            locals: template.locals.clone(),
            stack: Vec::with_capacity(4),
            pc: 0,
            unwinds: Vec::new(),
            handling: Vec::new(),
            passed_through: false,
            turns_left: 0,
            constrained: None,
            // A filter runs in the frame it is filtering for, so it answers
            // `!N` from the same construction that frame does.
            construction: template.construction,
            pending_newobj: None,
            pending_newobj_is_cell: false,
            is_filter: true,
            async_task: Handle::NULL,
            hosted: false,
        };
        self.next_frame_id = self.next_frame_id.wrapping_add(1).max(1);
        frame.stack.push(Value::Obj(exception));
        self.frames.push(frame);

        // Position at the filter, then run it to its `endfilter`. The floor
        // makes that `endfilter` hand its value back here instead of pushing it
        // onto the frame underneath.
        if self.branch_to(filter_offset).is_err() {
            self.frames.truncate(base);
            return Ok(false);
        }

        let previous_floor = core::mem::replace(&mut self.frame_floor, base);
        let outcome = self.run_until(base);
        self.frame_floor = previous_floor;
        self.frames.truncate(base);

        match outcome {
            Ok(Some(value)) => Ok(value.as_i32().unwrap_or(0) == 1),
            Ok(None) => Ok(false),
            // Per the spec, an exception escaping a filter means the filter
            // declines; the exception already in flight keeps going.
            Err(_) => Ok(false),
        }
    }

    /// Whether a `catch` clause's type token matches the thrown exception.
    fn catch_matches(&mut self, type_token: Token, thrown: Option<TypeId>) -> ExecResult<bool> {
        // A null token catches everything, as does a handler for System.Object.
        if type_token.is_null() {
            return Ok(true);
        }
        let Some(thrown) = thrown else { return Ok(true) };

        let assembly = self.frame_ref().assembly;
        let Some(handler_type) = self
            .loader
            .resolve_type_token(self.loader.assembly(assembly), type_token)
        else {
            // An unresolvable catch type cannot be proven to match, and
            // swallowing the exception would be worse than letting it escape.
            return Ok(false);
        };

        if handler_type == self.loader.core().object || handler_type == self.loader.core().exception
        {
            return Ok(true);
        }
        Ok(self.loader.registry.is_assignable_to(thrown, handler_type))
    }

    /// `leave` / `leave.s`: exits a protected region, running its `finally`
    /// blocks on the way out.
    pub(super) fn do_leave(&mut self, target: u32) -> ExecResult<StepOutcome> {
        let offset = self.frame_ref().executing_offset();

        // Every finally whose try region we are leaving, innermost first.
        // Read in place: every `foreach` leaves a try, and cloning the clause
        // list here was an allocation per loop. One `finally` needs no list.
        let frame = self.frame();
        let mut leaving = frame.code.exception_clauses.iter().filter(|c| {
            matches!(c.kind, HandlerKind::Finally) && c.try_contains(offset) && !c.try_contains(target)
        });
        let first = leaving.next().map(|c| c.handler_offset);
        let pending: Vec<u32> = leaving.map(|c| c.handler_offset).collect();

        // `leave` empties the evaluation stack (III.3.55).
        frame.stack.clear();
        // Leaving a catch handler ends its exception's handling.
        frame.settle_handlers(first.unwrap_or(target));
        if let Some(running) = first {
            frame.unwinds.push(Unwind { running, pending, resume: target, exception: None });
        }
        self.branch_to(first.unwrap_or(target))?;
        Ok(StepOutcome::Continue)
    }

    /// `endfinally`: advance the queued-finally state machine.
    pub(super) fn do_endfinally(&mut self) -> ExecResult<StepOutcome> {
        let frame = self.frame();
        let Some(mut unwind) = frame.unwinds.pop() else {
            // `endfinally` outside a protected region: fall through rather
            // than abort, matching how the CLR treats a stray handler exit.
            return Ok(StepOutcome::Continue);
        };
        if !unwind.pending.is_empty() {
            let next = unwind.pending.remove(0);
            frame.stack.clear();
            frame.settle_handlers(next);
            unwind.running = next;
            frame.unwinds.push(unwind);
            self.branch_to(next)?;
            return Ok(StepOutcome::Continue);
        }
        if unwind.resume == PROPAGATE {
            frame.passed_through = true;
            return match unwind.exception {
                Some(e) => Err(*e),
                None => Ok(StepOutcome::Continue),
            };
        }
        frame.stack.clear();
        frame.settle_handlers(unwind.resume);
        // A finally that ran on the way to a catch hands control there.
        if let Some(e) = unwind.exception {
            if let ExecutionError::Exception { object, .. } = e.as_ref() {
                frame.stack.push(Value::Obj(*object));
            }
            frame.handling.push((unwind.resume, e));
        }
        self.branch_to(unwind.resume)?;
        Ok(StepOutcome::Continue)
    }
}

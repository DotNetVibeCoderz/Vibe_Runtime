//! Instructions compiled code hands to the interpreter.
//!
//! IL has far more in it than a code generator this size has encodings for:
//! strings, delegates, boxing, the framework's native half, `Nullable<T>`,
//! `Span<T>`. None of that is where a program spends its arithmetic, and a
//! method should not have to be interpreted from end to end because one line of
//! it builds a string.
//!
//! So an instruction the walk has no code for becomes a [`Callout`]: compiled
//! code puts the operands in its outgoing array, calls [`interpret`], and gets
//! the result back in a register. The instruction runs in a frame of the
//! method's own -- the *hosted* frame, made the first time one is needed -- so
//! everything it can ask of its frame is what it would have been.
//!
//! # Values compiled code cannot hold
//!
//! The hosted frame is also where values live that have no representation in a
//! register ([`crate::sigs::OPAQUE`]). Variables of such a type are the frame's
//! own variables. On the evaluation stack each depth has a *home*, a slot past
//! the frame's variables; nothing in a register says it is there, because the
//! types already do. A variable whose address the interpreter is given lives in
//! the frame too, whatever its type, so that the address is a real one.
//!
//! # What this costs and what it buys
//!
//! A callout costs about what the interpreter spends on the instruction, plus
//! the crossing. The instructions around it cost a fraction of what they did.

use crate::alloc::{self, AllocSink, FrameRecord, KIND_OPAQUE};
#[allow(unused_imports)]
use crate::prelude::*;
use core::cell::OnceCell;
use crate::trace::fail;
use rustclr_core::{ExecResult, Interpreter, MethodId, NativeSite, TypeId, Value};
use rustclr_metadata::Token;

/// How the hosted frame of one compiled method is made.
#[derive(Debug)]
pub struct Host {
    pub method: MethodId,
    /// The arguments the frame has to hold, by kind; `None` for one nothing
    /// will look for there. Only read when compiled code makes the frame: one
    /// the tier makes gets the arguments as they came.
    pub args: Vec<Option<i64>>,
    /// The starting values of the locals added to the method's own, which are
    /// the caller's copies of inlined methods' variables.
    pub added: Vec<Value>,
    /// Where stack depth zero has its home among the frame's locals.
    pub homes: usize,
    /// How many homes there are. The last is where an opaque result is left.
    pub depth: usize,
    /// If methods were spliced into this one, what each position means. In any
    /// other a position is an IL offset.
    pub places: crate::trace::Places,
}

impl Host {
    /// Makes a frame. Answers where it is.
    pub fn enter(
        &self,
        interp: &mut Interpreter,
        args: Vec<Value>,
        construction: Option<TypeId>,
    ) -> ExecResult<usize> {
        let at = interp.host_enter(self.method, args, construction)?;
        self.furnish(interp, at);
        Ok(at)
    }

    /// Takes over the top frame, which the interpreter ran until now. Answers
    /// where it is.
    pub fn adopt(&self, interp: &mut Interpreter) -> usize {
        let at = interp.host_adopt();
        self.furnish(interp, at);
        at
    }

    fn furnish(&self, interp: &mut Interpreter, at: usize) {
        let locals = &mut interp.host(at).locals;
        locals.extend(self.added.iter().cloned());
        debug_assert_eq!(locals.len(), self.homes);
        locals.resize(self.homes + self.depth, Value::Null);
    }

    /// Where an opaque result is among the frame's locals.
    pub fn result(&self) -> usize {
        self.homes + self.depth - 1
    }
}

/// A variable of a hosted frame.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Loc {
    Arg(usize),
    /// A local, or a home.
    Local(usize),
}

/// What compiled code wants done in the hosted frame.
#[derive(Debug, Clone, PartialEq)]
pub enum Work {
    /// Run one instruction of the method.
    Run {
        /// Where it is in the method as it was written.
        offset: u32,
        constrained: Option<Token>,
        /// How each operand crosses, deepest first; [`KIND_OPAQUE`] for one
        /// that is already in the frame.
        operands: Vec<i64>,
        /// The home of the first operand, and of an opaque result.
        home: usize,
        result: Option<i64>,
        /// Whether it is a conditional branch. The answer is then whether it
        /// was taken.
        branches: bool,
    },
    /// Call a method: what [`Work::Run`] does for a call of the frame's own.
    Call {
        method: MethodId,
        /// Whether the receiver decides which method it is.
        is_virtual: bool,
        /// As for [`Work::Run`].
        operands: Vec<i64>,
        home: usize,
        result: Option<i64>,
        /// Whether `this` is a word of its own in front of the operands: the
        /// object made for a constructor.
        made: bool,
    },
    /// Nothing, but have a frame.
    Enter,
    /// Read a variable as a word, or as a struct's words.
    Load { from: Loc, kind: i64 },
    /// Write a word, or the struct at an address, to a variable.
    Store { to: Loc, kind: i64 },
    Copy { from: Loc, to: Loc },
    /// Leave a managed pointer to a variable in a home.
    Address { of: Loc, to: usize },
}

/// One place in compiled code that asks for something to be done in the hosted
/// frame. The code names it by address.
#[derive(Debug)]
pub struct Callout {
    pub host: Arc<Host>,
    pub work: Work,
    /// The position of the instruction.
    pub at: u32,
    /// Where things are in the compiled frame, in bytes from its bottom: the
    /// operand words, the word that says where the hosted frame is, and room
    /// for a struct result.
    pub words: i32,
    pub slot: i32,
    pub out: i32,
    /// The native half the instruction calls, once somebody has looked, if that
    /// is what it does.
    pub site: OnceCell<Option<NativeSite>>,
    /// Whether the frame goes away again at once. A method that only turns to
    /// the interpreter when a call does not work out has no other use for one,
    /// and does not look for one on its way out.
    pub passing: bool,
}

/// The machine stack an instruction may need below the compiled frame that asks
/// for it: the interpreter's own frames, a native, a compiled method below.
const MARGIN: i64 = 96 << 10;

/// Does what `callout` says.
///
/// # Safety
///
/// Called by emitted code only. `sink` is the running call's, `record` the
/// calling frame's, `callout` one of the running method's own and `arguments`
/// its argument array.
pub unsafe extern "C" fn interpret(
    sink: *mut AllocSink,
    record: *const FrameRecord,
    callout: *const Callout,
    arguments: *const i64,
) -> i64 {
    // SAFETY: the caller's promise. `sink` is only ever used through the
    // pointer here, because running an instruction can come back to it.
    unsafe {
        let callout = &*callout;
        let answer = perform(sink, record, callout, arguments);
        if callout.passing {
            let slot = ((*record).bottom + callout.slot as i64) as *mut i64;
            if *slot != 0 {
                (*(*sink).interp).host_leave(*slot as usize - 1);
                *slot = 0;
            }
        }
        answer
    }
}

/// [`interpret`], leaving the hosted frame where it is.
unsafe fn perform(
    sink: *mut AllocSink,
    record: *const FrameRecord,
    callout: &Callout,
    arguments: *const i64,
) -> i64 {
    // SAFETY: as in `interpret`.
    unsafe {
        let interp = (*sink).interp;
        let bottom = (*record).bottom;
        let words = (bottom + callout.words as i64) as *const i64;
        let slot = (bottom + callout.slot as i64) as *mut i64;
        let out = bottom + callout.out as i64;
        (*sink).record = record;
        (*sink).callout = callout;

        if *slot == 0 {
            let mut args = (*interp).argument_vec();
            for (i, kind) in callout.host.args.iter().enumerate() {
                args.push(kind.map_or(Value::Null, |kind| (*sink).leave_value(*arguments.add(i), kind)));
            }
            match callout.host.enter(&mut *interp, args, None) {
                Ok(at) => *slot = at as i64 + 1,
                // Whoever only wants a frame asks because something was raised,
                // and that is what goes on.
                Err(_) if callout.work == Work::Enter => return 0,
                Err(e) => return fail(sink, e),
            }
        }
        let at = *slot as usize - 1;

        let variable = |loc: Loc| -> &mut Value {
            let frame = (*interp).host(at);
            match loc {
                Loc::Arg(n) => &mut frame.args[n],
                Loc::Local(n) => &mut frame.locals[n],
            }
        };
        match &callout.work {
            Work::Enter => 0,
            Work::Load { from, kind } => {
                let value = variable(*from).clone();
                (*sink).enter_value(Some(value), *kind, out)
            }
            Work::Store { to, kind } => {
                *variable(*to) = (*sink).leave_value(*words, *kind);
                0
            }
            Work::Copy { from, to } => {
                let value = variable(*from).clone();
                *variable(*to) = value;
                0
            }
            Work::Address { of, to } => {
                let frame = (*interp).host(at);
                let pointer = match *of {
                    Loc::Arg(n) => rustclr_core::ByRef::Arg { frame: frame.id, index: n as _ },
                    Loc::Local(n) => rustclr_core::ByRef::Local { frame: frame.id, index: n as _ },
                };
                frame.locals[*to] = Value::Ref(pointer);
                0
            }
            Work::Call { method, is_virtual, operands, home, result, made } => {
                let here = 0u8;
                if (*sink).machine_stack_low(&here as *const u8 as i64, MARGIN) {
                    return fail(sink, crate::eh::raised(alloc::TRAP_STACK, &mut *sink));
                }
                let mut taken = (*interp).argument_vec();
                if *made {
                    taken.push((*sink).leave_value(*words, alloc::KIND_REF));
                }
                for (i, kind) in operands.iter().enumerate() {
                    taken.push(if *kind == KIND_OPAQUE {
                        core::mem::replace(variable(Loc::Local(home + i)), Value::Null)
                    } else {
                        (*sink).leave_value(*words.add(*made as usize + i), *kind)
                    });
                }
                let target = match taken.first() {
                    Some(Value::Obj(receiver)) if *is_virtual && !receiver.is_null() => {
                        (*interp).resolve_virtual_target(*receiver, *method)
                    }
                    _ => Ok(*method),
                };
                let ran = target.and_then(|method| (*interp).invoke(method, taken));
                if !settle(sink) {
                    return 0;
                }
                match (ran, result) {
                    (Err(e), _) => fail(sink, e),
                    (Ok(_), None) => 0,
                    (Ok(value), Some(KIND_OPAQUE)) => {
                        *variable(Loc::Local(*home)) = value.unwrap_or(Value::Null);
                        0
                    }
                    (Ok(value), Some(kind)) => (*sink).enter_value(value, *kind, out),
                }
            }
            Work::Run { offset, constrained, operands, home, result, branches } => {
                let here = 0u8;
                if (*sink).machine_stack_low(&here as *const u8 as i64, MARGIN) {
                    return fail(sink, crate::eh::raised(alloc::TRAP_STACK, &mut *sink));
                }
                let deliver = |value: Option<Value>| match result {
                    None => 0,
                    Some(KIND_OPAQUE) => {
                        *variable(Loc::Local(*home)) = value.unwrap_or(Value::Null);
                        0
                    }
                    Some(kind) => (*sink).enter_value(value, *kind, out),
                };
                let mut taken = (*interp).argument_vec();
                for (i, kind) in operands.iter().enumerate() {
                    taken.push(if *kind == KIND_OPAQUE {
                        core::mem::replace(variable(Loc::Local(home + i)), Value::Null)
                    } else {
                        (*sink).leave_value(*words.add(i), *kind)
                    });
                }
                if constrained.is_none() {
                    if let Some(site) = callout.site.get_or_init(|| (*interp).native_site(at, *offset)) {
                        match (*interp).host_native(at, site, taken) {
                            Ok(answer) => {
                                if !settle(sink) {
                                    return 0;
                                }
                                return match answer {
                                    Err(e) => fail(sink, e),
                                    Ok(value) => deliver(value),
                                };
                            }
                            Err(back) => taken = back,
                        }
                    }
                }
                (*interp).host(at).stack.append(&mut taken);
                (*interp).recycle(taken);
                let ran = (*interp).host_run(at, *offset, *constrained);
                if !settle(sink) {
                    return 0;
                }
                let stack = &mut (*interp).host(at).stack;
                let value = stack.pop();
                stack.clear();
                match ran {
                    Err(e) => fail(sink, e),
                    Ok(next) if *branches => !next as i64,
                    Ok(_) => deliver(value),
                }
            }
        }
    }
}

/// Takes in what the interpreter may have done besides what it was asked for.
/// `false`, with the trap set, if the program has ended.
///
/// # Safety
///
/// `sink` is the running call's.
pub(crate) unsafe fn settle(sink: *mut AllocSink) -> bool {
    // SAFETY: the caller's promise.
    unsafe {
        let interp = (*sink).interp;
        // It may have allocated, and nothing in a compiled loop collects but
        // the loop's own safe point.
        (*sink).note_pressure();
        let types = (*interp).loader.registry.growth();
        if types != (*sink).types_seen {
            (*sink).types_seen = types;
            let (tier, recheck) = (*sink).tier;
            recheck(tier, &(*interp).loader);
        }
        let ended = (*interp).exit_code().is_some();
        if ended {
            (*sink).trap = alloc::TRAP_EXIT;
        }
        !ended
    }
}

/// Drops the hosted frame a method made, on its way out.
///
/// # Safety
///
/// As for [`interpret`]; `slot` is what the frame's word for it holds, not zero.
pub unsafe extern "C" fn leave(sink: *mut AllocSink, slot: i64) -> i64 {
    // SAFETY: the caller's promise.
    unsafe { (*(*sink).interp).host_leave(slot as usize - 1) };
    0
}

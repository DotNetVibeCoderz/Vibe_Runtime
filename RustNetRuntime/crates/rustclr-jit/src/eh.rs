//! `try`, `catch` and `finally` in compiled code.
//!
//! Compiled code raises by leaving a number in the sink and returning
//! ([`AllocSink::trap`]), and every caller looks at it. So a protected region
//! costs nothing until something is raised: the only difference it makes is
//! *where* the instructions inside it go when the number is there. Outside any
//! region that is the way out of the method; inside one it is a landing pad,
//! which asks [`catch`] for the first clause that applies and jumps to its
//! handler.
//!
//! # `finally`
//!
//! A `finally` block is entered from a pad, and from every `leave` that crosses
//! it, and has to go back to wherever that was. Each keeps two words in the
//! frame: the exception being propagated, and a number for what comes next --
//! zero to go on propagating it, or one of the places a `leave` was going.
//! `leave` fills in the whole chain before it starts, so the blocks run one
//! after another without anyone counting them.
//!
//! # Filters
//!
//! `catch when` has code that runs before the `finally` blocks between it and
//! the exception do. It is the interpreter that runs it, in the method's hosted
//! frame ([`crate::host`]), where the variables it uses are for that reason
//! kept. All that might apply are asked when the exception first gets to the
//! method, and what each one said waits in the second word of its clause until
//! the search gets there.

use crate::alloc::{self, AllocSink, FrameRecord};
use crate::kinds::K;
use crate::host::Host;
#[allow(unused_imports)]
use crate::prelude::*;
use rustclr_core::gc::Handle;
use rustclr_core::metadata::{ExceptionClause, HandlerKind};
use rustclr_core::opcode::{Instruction, Op};
use rustclr_core::{ClrExceptionKind, ExecutionError, LoadedAssembly, Loader, TypeId};

/// What a clause does with an exception.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Handles {
    /// Catches whatever is assignable to this.
    Type(TypeId),
    Everything,
    /// A type nothing loaded can be: it cannot be proven to match, and
    /// swallowing the exception would be worse than letting it go.
    Nothing,
    /// Whatever the filter at this offset of the method, as it was written,
    /// says yes to.
    Filter(u32),
    /// `finally`, or `fault`, which only runs for an exception.
    Always,
}

/// One entry of a method's exception table, by the offsets of its instructions
/// as they are compiled.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Clause {
    pub handles: Handles,
    /// Whether a `leave` runs it: a `finally`, but not a `fault`.
    pub finally: bool,
    pub protects: (u32, u32),
    pub handler: (u32, u32),
    /// Where its filter is, which ends where the handler starts.
    pub filter: Option<u32>,
}

impl Clause {
    pub fn covers(&self, offset: u32) -> bool {
        (self.protects.0..self.protects.1).contains(&offset)
    }

    pub fn handler_covers(&self, offset: u32) -> bool {
        (self.handler.0..self.handler.1).contains(&offset)
    }
}

/// A method's clauses, innermost first as the table has them. `moved` says
/// where the instruction at an original offset went.
pub fn clauses(
    loader: &Loader,
    assembly: &LoadedAssembly,
    table: &[ExceptionClause],
    moved: impl Fn(u32) -> Option<u32>,
) -> Result<Vec<Clause>, String> {
    let at = |offset: u32| moved(offset).ok_or_else(|| "an exception clause between two instructions".to_string());
    table
        .iter()
        .map(|c| {
            let handles = match c.kind {
                HandlerKind::Filter(offset) => Handles::Filter(offset),
                HandlerKind::Finally | HandlerKind::Fault => Handles::Always,
                HandlerKind::Catch(token) if token.is_null() => Handles::Everything,
                HandlerKind::Catch(token) => match loader.resolve_type_token(assembly, token) {
                    None => Handles::Nothing,
                    Some(ty) if ty == loader.core().object || ty == loader.core().exception => Handles::Everything,
                    Some(ty) => Handles::Type(ty),
                },
            };
            Ok(Clause {
                handles,
                finally: matches!(c.kind, HandlerKind::Finally),
                protects: (at(c.try_offset)?, at(c.try_offset + c.try_length)?),
                handler: (at(c.handler_offset)?, at(c.handler_offset + c.handler_length)?),
                filter: match c.kind {
                    HandlerKind::Filter(offset) => Some(at(offset)?),
                    _ => None,
                },
            })
        })
        .collect()
}

/// The same clauses for the stack-depth analysis.
pub fn for_analysis(clauses: &[Clause]) -> Vec<ExceptionClause> {
    clauses
        .iter()
        .map(|c| ExceptionClause {
            kind: match c.handles {
                Handles::Always => HandlerKind::Finally,
                _ => HandlerKind::Catch(rustclr_metadata::Token::NULL),
            },
            try_offset: c.protects.0,
            try_length: c.protects.1 - c.protects.0,
            handler_offset: c.handler.0,
            handler_length: c.handler.1 - c.handler.0,
        })
        .collect()
}

/// Where each handler starts and what it finds on the stack.
pub fn entries(clauses: &[Clause]) -> Vec<(u32, Option<K>)> {
    clauses.iter().map(|c| (c.handler.0, (c.handles != Handles::Always).then_some(K::Ref))).collect()
}

/// Everything the walk works out about a method's clauses before it starts.
#[derive(Debug, Default)]
pub struct Regions {
    pub clauses: Vec<Clause>,
    /// The clauses that apply in each distinct region; the first is the empty
    /// one, outside them all.
    pub pads: Vec<Pad>,
    /// Where each `finally` may go on to when it is done, by the number that
    /// says so, less one.
    pub onward: Vec<Vec<u32>>,
}

/// Which clauses an exception raised somewhere is offered to, in order.
#[derive(Debug, Default, Clone, PartialEq)]
pub struct Pad {
    pub clauses: Vec<(usize, Handles)>,
}

/// A [`Pad`], as emitted code names it.
#[derive(Debug)]
pub struct Landing {
    pub pad: Pad,
    pub host: Arc<Host>,
}

impl Regions {
    pub fn new(clauses: Vec<Clause>, instructions: &[Instruction], reachable: impl Fn(u32) -> bool) -> Self {
        let mut r = Regions { onward: vec![Vec::new(); clauses.len()], clauses, pads: vec![Pad::default()] };
        if r.clauses.is_empty() {
            return r;
        }
        for ins in instructions.iter().filter(|i| reachable(i.offset)) {
            let pad = r.applying(ins.offset);
            if !r.pads.contains(&pad) {
                r.pads.push(pad);
            }
            if let (Op::Leave | Op::LeaveS, Some(to)) = (ins.op, ins.operand.as_target()) {
                for (clause, next) in r.crossed(ins.offset, to) {
                    if !r.onward[clause].contains(&next) {
                        r.onward[clause].push(next);
                    }
                }
            }
        }
        r
    }

    fn applying(&self, offset: u32) -> Pad {
        Pad {
            clauses: self
                .clauses
                .iter()
                .enumerate()
                .filter(|(_, c)| c.covers(offset))
                .map(|(i, c)| (i, c.handles))
                .collect(),
        }
    }

    /// The number of the pad for an instruction.
    pub fn pad(&self, offset: u32) -> u32 {
        if self.clauses.is_empty() {
            return 0;
        }
        let pad = self.applying(offset);
        self.pads.iter().position(|p| *p == pad).unwrap_or(0) as u32
    }

    /// The `finally` clauses a `leave` runs, innermost first, each with where
    /// it goes on to: the next one's handler, and at last the target.
    pub fn crossed(&self, from: u32, to: u32) -> Vec<(usize, u32)> {
        let run: Vec<usize> = self
            .clauses
            .iter()
            .enumerate()
            .filter(|(_, c)| c.finally && c.covers(from) && !c.covers(to))
            .map(|(i, _)| i)
            .collect();
        let next = run.iter().skip(1).map(|c| self.clauses[*c].handler.0).chain([to]);
        run.iter().copied().zip(next).collect()
    }

    /// The innermost clause whose handler an instruction is in; a `catch` for
    /// `rethrow`, one of the others for `endfinally`.
    pub fn handling(&self, offset: u32, catches: bool) -> Option<usize> {
        self.clauses.iter().position(|c| c.handler_covers(offset) && (c.handles != Handles::Always) == catches)
    }
}

/// What a filter said, until its clause's turn comes.
const TAKES: i64 = 1;
const PASSES: i64 = 2;

/// Finds the clause that takes what was just raised. `words` are the frame's
/// two words a clause, and get the exception. Answers the clause's number plus
/// one, or zero if the exception goes on to the caller.
///
/// `hosted` is where the hosted frame is, plus one, if the pad has filters and
/// there is a frame to run them in, and `record` is the compiled frame's.
///
/// # Safety
///
/// Called by emitted code only: `sink` is the running call's, `pad` one of the
/// running method's.
pub unsafe extern "C" fn catch(
    sink: *mut AllocSink,
    pad: *const Landing,
    words: *mut i64,
    hosted: i64,
    record: *const FrameRecord,
) -> i64 {
    // SAFETY: the caller's promise. A filter is managed code, so `sink` is only
    // used through the pointer.
    unsafe {
        let trap = (*sink).trap;
        if trap == alloc::TRAP_EXIT {
            return 0;
        }
        let mut error = raised(trap, &mut *sink);
        if !error.is_managed_exception() {
            return crate::trace::fail(sink, error);
        }
        (*sink).stop_at(Arc::as_ptr(&(*pad).host), crate::trace::SOMEWHERE, record);
        let interp = (*sink).interp;
        let exception = (*interp).materialise_exception(&mut error);
        let bits = exception.to_bits() as i64;
        let thrown = (*interp).type_of(exception);
        let catches = |handles: &Handles| match handles {
            Handles::Always | Handles::Everything => true,
            Handles::Nothing | Handles::Filter(_) => false,
            Handles::Type(ty) => thrown.is_none_or(|t| (*interp).loader.registry.is_assignable_to(t, *ty)),
        };

        if hosted != 0 {
            (*sink).record = record;
            (*sink).trap = 0;
            for (clause, handles) in &(*pad).pad.clauses {
                let (what, said) = (words.add(2 * clause), words.add(2 * clause + 1));
                match handles {
                    Handles::Always => continue,
                    Handles::Filter(offset) => {
                        if *what != bits || *said == 0 {
                            // Where a collection finds it, too.
                            *what = bits;
                            let takes = (*interp).host_filter(hosted as usize - 1, *offset, exception);
                            *said = if takes { TAKES } else { PASSES };
                        }
                        if *said == TAKES {
                            break;
                        }
                    }
                    other if catches(other) => break,
                    _ => {}
                }
            }
            if !crate::host::settle(sink) {
                return 0;
            }
        }

        for (clause, handles) in &(*pad).pad.clauses {
            let (what, said) = (words.add(2 * clause), words.add(2 * clause + 1));
            let takes = match handles {
                Handles::Filter(_) => *what == bits && *said == TAKES,
                other => catches(other),
            };
            if takes || matches!(handles, Handles::Filter(_)) {
                // For a `finally`, what comes next, until a `leave` says
                // otherwise; for a filter, that it has had its say.
                *said = 0;
            }
            if takes {
                if *handles != Handles::Always {
                    (*interp).end_trace(exception, (*interp).steps().len());
                }
                *what = bits;
                (*sink).trap = 0;
                return *clause as i64 + 1;
            }
        }
        crate::trace::fail(sink, error)
    }
}

/// Raises a caught exception again: `rethrow`, and the end of a `finally` that
/// an exception was passing through, for which there is no `host`.
///
/// # Safety
///
/// As for [`catch`]; `host` is the running method's.
pub unsafe extern "C" fn raise_again(
    sink: *mut AllocSink,
    exception: i64,
    host: *const Host,
    record: *const FrameRecord,
) -> i64 {
    // SAFETY: the caller's promise.
    unsafe {
        let exception = Handle::from_bits(exception as u64);
        if !host.is_null() {
            (*sink).stop_at(host, crate::trace::SOMEWHERE, record);
            (*(*sink).interp).resume_trace(exception);
        }
        let error = (*(*sink).interp).exception_from_handle(exception);
        crate::trace::fail(sink, error)
    }
}

/// The exception a trap stands for, worded as .NET words it.
pub fn raised(trap: i64, sink: &mut AllocSink) -> ExecutionError {
    let exception = |kind, message: &str| ExecutionError::exception(kind, message);
    match trap {
        alloc::TRAP_INDEX => ExecutionError::index_out_of_range(0, 0),
        alloc::TRAP_NULL => ExecutionError::null_reference(),
        alloc::TRAP_DIVIDE_BY_ZERO => ExecutionError::divide_by_zero(),
        alloc::TRAP_OVERFLOW => ExecutionError::overflow(),
        alloc::TRAP_CAST => {
            let (from, to) = sink.failed_cast();
            ExecutionError::invalid_cast(&from, &to)
        }
        alloc::TRAP_MEMORY => exception(
            ClrExceptionKind::OutOfMemory,
            "Insufficient memory to continue the execution of the program.",
        ),
        // The interpreter raises the same exception at its own frame budget,
        // so a program sees one answer either way.
        alloc::TRAP_STACK | alloc::TRAP_DEEP => exception(
            ClrExceptionKind::StackOverflow,
            "Compiled recursion exceeded the depth this runtime allows.",
        ),
        alloc::TRAP_PENDING => match sink.pending.take() {
            Some(error) => error,
            None => exception(ClrExceptionKind::InvalidOperation, "Compiled code lost the exception it raised."),
        },
        // The rest are this crate's mistakes rather than the program's, and say
        // so: borrowing another trap's message would send a reader looking for
        // a bug that is not there.
        alloc::TRAP_DISPATCH => exception(
            ClrExceptionKind::InvalidOperation,
            "A virtual call met a receiver type that was not loaded when its caller was compiled.",
        ),
        alloc::TRAP_SHAPE => exception(
            ClrExceptionKind::InvalidOperation,
            "Compiled code read a field or an array whose shape it did not expect.",
        ),
        other => ExecutionError::exception(
            ClrExceptionKind::InvalidOperation,
            format!("compiled code raised an unrecognised trap ({other})"),
        ),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use rustclr_core::opcode::Operand;

    fn clause(handles: Handles, protects: (u32, u32), handler: (u32, u32)) -> Clause {
        Clause { handles, finally: handles == Handles::Always, protects, handler, filter: None }
    }

    fn leave(offset: u32, to: u32) -> Instruction {
        Instruction { offset, length: 1, op: Op::Leave, operand: Operand::Target(to) }
    }

    /// `try { try { leave 9 } finally { } } finally { } 9:`
    #[test]
    fn a_leave_runs_every_finally_it_crosses_in_order() {
        let table = vec![clause(Handles::Always, (0, 2), (2, 4)), clause(Handles::Always, (0, 4), (4, 6))];
        let r = Regions::new(table, &[leave(0, 9), leave(1, 9)], |_| true);
        assert_eq!(r.crossed(0, 9), vec![(0, 4), (1, 9)]);
        assert_eq!(r.crossed(5, 9), vec![], "from outside both");
        assert_eq!(r.onward, vec![vec![4], vec![9]], "each place once");
    }

    #[test]
    fn an_exception_meets_the_innermost_clause_first() {
        let table = vec![
            clause(Handles::Everything, (1, 2), (2, 3)),
            clause(Handles::Always, (0, 4), (4, 6)),
        ];
        let stream: Vec<Instruction> = (0..7).map(|i| leave(i, 9)).collect();
        let r = Regions::new(table, &stream, |_| true);
        assert_eq!(r.pad(6), 0, "outside");
        assert_eq!(r.pads[r.pad(1) as usize].clauses.len(), 2);
        assert_eq!(r.pads[r.pad(2) as usize].clauses, vec![(1, Handles::Always)], "a handler is not protected by itself");
        assert_eq!(r.pad(0), r.pad(3));
        assert_eq!((r.handling(2, true), r.handling(4, false), r.handling(4, true)), (Some(0), Some(1), None));
    }
}

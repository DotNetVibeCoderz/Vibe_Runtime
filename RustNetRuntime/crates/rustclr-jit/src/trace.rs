//! Which calls compiled frames stand for, and where each has got to.
//!
//! A compiled frame does not say which method it belongs to: that would be a
//! store in every call for the sake of the few that end in an exception. What
//! it does hold is where it returns to. Each method keeps a list of the calls
//! in its code, so a return address names the caller and the instruction that
//! made the call, and the frames' links lead from each to the next.
//!
//! The innermost frame returns nowhere yet. It says where it is when it calls
//! the interpreter ([`crate::host`]) or raises an exception ([`raise`]).

use crate::alloc::{self, AllocSink, FrameRecord};
use crate::host::Host;
#[allow(unused_imports)]
use crate::prelude::*;
use core::cell::OnceCell;
use rustclr_core::trace::Step;
use rustclr_core::{ExecutionError, MethodId};

/// An instruction of a method that was spliced into another, or of that other.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Place {
    pub method: MethodId,
    pub offset: u32,
    /// The place of the call this method was spliced in for; [`NOWHERE`] in
    /// the method that was compiled.
    pub caller: u32,
}

pub const NOWHERE: u32 = u32::MAX;

/// The position of the method itself, wherever in it.
pub const SOMEWHERE: u32 = (1 << 27) - 1;

/// What each position in a method stands for, once its code is there.
#[derive(Debug, Default)]
pub struct Places(OnceCell<Box<[Place]>>);

// SAFETY: written once, by the thread that compiles the method, before anyone
// else has it.
unsafe impl Sync for Places {}

impl Places {
    pub(crate) fn set(&self, places: Vec<Place>) {
        let _ = self.0.set(places.into_boxed_slice());
    }
}

/// The code of one method, and the calls in it: how far into it each returns
/// to, and the position of the instruction that made it.
pub struct CodeRange {
    pub host: Arc<Host>,
    pub returns: Vec<(u32, u32)>,
}

/// Where a compiled frame is that is not calling another compiled one.
#[derive(Clone, Copy)]
pub(crate) struct Here {
    pub host: *const Host,
    pub at: u32,
    pub parent: *const FrameRecord,
    /// Where the frame returns to.
    pub from: i64,
}

impl Here {
    pub const NOWHERE: Here = Here { host: core::ptr::null(), at: 0, parent: core::ptr::null(), from: 0 };
}

impl Host {
    /// The calls position `at` is inside, innermost first: more than one where
    /// methods were spliced.
    fn steps(&self, at: u32, out: &mut Vec<Step>) {
        match self.places.0.get() {
            _ if at == SOMEWHERE => out.push((self.method, 0)),
            None => out.push((self.method, at)),
            Some(places) => {
                let mut next = at;
                while let Some(place) = places.get(next as usize) {
                    out.push((place.method, place.offset));
                    next = place.caller;
                }
            }
        }
    }
}

impl AllocSink {
    /// Notes where the frame of `record` is.
    ///
    /// # Safety
    ///
    /// `record` is the innermost frame's, and `host` its method's.
    pub(crate) unsafe fn stop_at(&mut self, host: *const Host, at: u32, record: *const FrameRecord) {
        // SAFETY: the caller's promise.
        self.here = unsafe { Here { host, at, parent: (*record).parent, from: self.returns_to(record) } };
        self.callout = core::ptr::null();
    }

    /// Where the frame of `record` returns to.
    unsafe fn returns_to(&self, record: *const FrameRecord) -> i64 {
        // SAFETY: the caller's promise; the platform's own calling sequence or
        // the prologue put it there.
        unsafe { *(((*record).bottom + (*record).bytes + self.link) as *const i64) }
    }
}

/// [`rustclr_core::NativeActivation::trace`].
///
/// # Safety
///
/// `context` is a running call's sink, and compiled code is not running.
pub(crate) unsafe fn activation(context: *const (), out: &mut Vec<Step>) {
    // SAFETY: the caller's promise. Every record is a frame's that is still
    // there, and a range is only forgotten once nothing runs in it.
    unsafe {
        let sink = context as *const AllocSink;
        let callout = (*sink).callout;
        let mut here = match callout.is_null() {
            true => (*sink).here,
            false => {
                let record = (*sink).record;
                let host = Arc::as_ptr(&(*callout).host);
                Here { host, at: (*callout).at, parent: (*record).parent, from: (*sink).returns_to(record) }
            }
        };
        if here.host.is_null() {
            return;
        }
        (*here.host).steps(here.at, out);
        let code = &(*(*sink).tables()).code;
        while !here.parent.is_null() {
            let Some((start, range)) = code.range(..=here.from as usize).next_back() else { return };
            let into = (here.from as usize - start) as u32;
            let Ok(call) = range.returns.binary_search_by_key(&into, |r| r.0) else { return };
            range.host.steps(range.returns[call].1, out);
            here.from = (*sink).returns_to(here.parent);
            here.parent = (*here.parent).parent;
        }
    }
}

/// How [`raise`] is told what happened and where, in one word.
pub(crate) fn raised_at(trap: i64, at: u32) -> i64 {
    (at as i64) << 4 | trap
}

/// Makes a trap the exception it stands for, while the frames that led to it
/// are all still there. `what` is [`raised_at`]; a trap of zero is one a helper
/// has recorded.
///
/// # Safety
///
/// Called by emitted code only: `sink` is the running call's, `host` the
/// running method's, `parent` its caller's record and `from` where it returns
/// to.
pub unsafe extern "C" fn raise(
    sink: *mut AllocSink,
    what: i64,
    host: *const Host,
    parent: *const FrameRecord,
    from: i64,
) -> i64 {
    // SAFETY: the caller's promise.
    unsafe {
        let trap = match what & 15 {
            0 => (*sink).trap,
            trap => trap,
        };
        if trap == alloc::TRAP_EXIT {
            return 0;
        }
        (*sink).here = Here { host, at: (what >> 4) as u32, parent, from };
        (*sink).callout = core::ptr::null();
        let error = crate::eh::raised(trap, &mut *sink);
        fail(sink, error)
    }
}

/// Records why a helper could not do what it was asked, for [`raise`] to make
/// an exception of. Answers what a failed helper answers.
///
/// # Safety
///
/// `sink` is the running call's.
pub(crate) unsafe fn note(sink: *mut AllocSink, error: ExecutionError) -> i64 {
    // SAFETY: the caller's promise.
    unsafe {
        (*sink).pending = Some(error);
        (*sink).trap = alloc::TRAP_PENDING;
    }
    0
}

/// Records why the interpreter stopped. Answers what a failed helper answers.
///
/// # Safety
///
/// `sink` is the running call's, and it knows where the innermost frame is.
pub(crate) unsafe fn fail(sink: *mut AllocSink, mut error: ExecutionError) -> i64 {
    // SAFETY: the caller's promise.
    unsafe {
        // Before any frame is gone: it is what the stack trace lists.
        (*(*sink).interp).materialise_exception(&mut error);
        note(sink, error)
    }
}

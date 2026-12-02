//! Timers for a runtime without threads: the host's event loop is the clock.
//!
//! With the `threads` feature a delay is a job on the pool's timer. Without it
//! there are two cases. On a board nothing else is running, so a delay sleeps.
//! In a browser the thread belongs to the page, and sleeping on it freezes the
//! tab, so the host is asked to come back later
//! ([`Host::arm_timer`](rustclr_core::Host::arm_timer)) and the task stays
//! pending until [`fire`].

use rustclr_core::{ExecResult, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

const STATE: &str = "rustclr_bcl::timers";

/// What happens to the object a timer holds when it fires.
#[derive(Clone, Copy, PartialEq)]
pub(crate) enum Due {
    /// A `Task.Delay` task completes.
    CompleteTask,
    /// A `CancellationTokenSource` is cancelled.
    CancelSource,
}

#[derive(Default)]
struct Timers {
    next: u32,
    armed: Vec<(u32, Handle, Due)>,
}

fn timers(i: &mut Interpreter) -> &mut Timers {
    i.native_state
        .entry(STATE)
        .or_insert_with(|| Box::new(Timers::default()))
        .downcast_mut::<Timers>()
        .expect("the timer table is this module's own")
}

/// Arms a timer that holds `target` until it fires. False if the host has no
/// event loop, in which case nothing was armed.
pub(crate) fn arm(i: &mut Interpreter, millis: u64, target: Handle, due: Due) -> bool {
    let table = timers(i);
    table.next = table.next.wrapping_add(1);
    let ticket = table.next;
    if !i.host.arm_timer(ticket, millis) {
        return false;
    }
    // The object may be reachable only from this table until then.
    i.heap.pin(target);
    timers(i).armed.push((ticket, target, due));
    true
}

/// Forgets the timer on `target`; its ticket does nothing when it comes due.
pub(crate) fn disarm(i: &mut Interpreter, target: Handle) {
    let table = timers(i);
    let before = table.armed.len();
    table.armed.retain(|(_, h, _)| *h != target);
    if table.armed.len() != before {
        i.heap.unpin(target);
    }
}

/// The host's side of [`Host::arm_timer`](rustclr_core::Host::arm_timer): the
/// time has passed. Runs whatever was waiting for it.
pub fn fire(i: &mut Interpreter, ticket: u32) -> ExecResult<()> {
    let table = timers(i);
    let Some(at) = table.armed.iter().position(|(t, _, _)| *t == ticket) else {
        return Ok(());
    };
    let (_, target, due) = table.armed.remove(at);
    i.with_roots(&[Value::Obj(target)], |i| {
        i.heap.unpin(target);
        match due {
            Due::CompleteTask => crate::tasks::complete_delay(i, target),
            Due::CancelSource => crate::cancellation::cancel(i, target),
        }
    })
}

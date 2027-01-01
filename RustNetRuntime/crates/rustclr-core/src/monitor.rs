//! `lock (x)`, and the mutual exclusion behind it.
//!
//! Once `Thread.Start` spawns a real OS thread, a `Monitor` that does nothing
//! stops being a harmless simplification and becomes a data race in the user's
//! program. `lock (gate) counter++` on two threads gave 1,863 instead of 2,000
//! the first time threads were real — both threads reached the same static,
//! which was the point, and neither excluded the other, which was not.
//!
//! # Shape
//!
//! One registry per runtime, keyed by the object being locked. Each entry
//! records who owns it and how deep — `lock` is re-entrant in C#, and a method
//! that locks an object it already holds must not deadlock against itself.
//!
//! # Waiting is a safe point
//!
//! A thread blocked on a monitor holds no reference into the heap and cannot
//! reach a poll, so it announces itself blocked for the duration. Without that,
//! a collection would wait for a thread that is itself waiting for a lock the
//! collector's thread holds — which is a deadlock with two participants and no
//! cycle either of them can see.

use crate::prelude::*;

#[cfg(feature = "threads")]
use rustclr_thread::sync::{Arc, Condvar, Mutex};
#[cfg(feature = "threads")]
use rustclr_thread::thread::ThreadId;

use rustclr_gc::Handle;

#[cfg(feature = "threads")]
#[derive(Default)]
struct State {
    /// Owner and recursion depth, by locked object.
    held: HashMap<u64, (ThreadId, usize)>,
    /// The objects some thread is in `Monitor.Wait` on.
    waited: HashMap<u64, Waited>,
}

/// An object in `Monitor.Wait`.
#[cfg(feature = "threads")]
#[derive(Default)]
struct Waited {
    threads: usize,
    /// How many times it was pulsed since the first of them came.
    ///
    /// A counter rather than a flag: a waiter records the value it saw before
    /// releasing the lock and waits for it to move. A flag would be missed by
    /// a waiter that had not yet reached the wait when the pulse arrived, and
    /// consumed twice by two that had.
    pulses: u64,
}

/// How a [`Monitors::wait`] ended.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Wait {
    /// Woken by a pulse, and holding the monitor again.
    Pulsed,
    /// The timeout passed. Still holding the monitor, as `Monitor.Wait`
    /// guarantees whether or not it was pulsed.
    TimedOut,
    /// The caller did not hold the monitor. .NET reports this as
    /// `SynchronizationLockException`.
    NotHeld,
}

/// Whether a deadline has passed. `None` never has.
#[cfg(feature = "threads")]
fn timed_out(deadline: Option<rustclr_thread::time::Instant>) -> bool {
    deadline.is_some_and(|at| rustclr_thread::time::Instant::now() >= at)
}

/// The monitors of one runtime.
#[cfg(feature = "threads")]
#[derive(Clone, Default)]
pub struct Monitors {
    inner: Arc<Inner>,
}

#[cfg(feature = "threads")]
#[derive(Default)]
struct Inner {
    state: Mutex<State>,
    /// Where threads wait for a monitor to become free or to be pulsed, by
    /// object. With one place for all of them, every `lock` that ended woke
    /// every thread in `Monitor.Wait`, whatever it waited for.
    released: [Condvar; 32],
}

#[cfg(feature = "threads")]
impl Inner {
    fn released(&self, key: u64) -> &Condvar {
        let spread = key.wrapping_mul(0x9E37_79B9_7F4A_7C15) >> 59;
        &self.released[spread as usize]
    }
}

#[cfg(feature = "threads")]
impl Monitors {
    /// Takes the monitor on `object`, waiting if another thread holds it.
    ///
    /// `blocked` is called around the wait, so the collector counts this thread
    /// as stopped while it cannot poll. It is a closure rather than a guard
    /// because the caller owns the mutator registry and this module does not.
    pub fn enter(&self, object: Handle, blocked: &mut dyn FnMut(&mut dyn FnMut())) {
        let me = rustclr_thread::thread::current().id();
        let key = object.to_bits();

        // The fast path: uncontended, or already ours.
        {
            let mut state = self.lock();
            match state.held.get_mut(&key) {
                None => {
                    state.held.insert(key, (me, 1));
                    return;
                }
                Some((owner, depth)) if *owner == me => {
                    *depth += 1;
                    return;
                }
                Some(_) => {}
            }
        }

        // Contended. Everything from here is done while announced as blocked.
        blocked(&mut || {
            let mut state = self.lock();
            loop {
                match state.held.get_mut(&key) {
                    None => {
                        state.held.insert(key, (me, 1));
                        return;
                    }
                    Some((owner, depth)) if *owner == me => {
                        *depth += 1;
                        return;
                    }
                    Some(_) => {
                        state = self
                            .inner
                            .released(key)
                            .wait(state)
                            .expect("the monitor registry is poisoned");
                    }
                }
            }
        });
    }

    /// Releases one level of the monitor on `object`.
    ///
    /// Exiting a monitor this thread does not hold is ignored rather than
    /// refused: the generated `finally` of a `lock` runs even on paths where
    /// `Enter` never completed, and throwing there would replace the real
    /// exception with a misleading one.
    /// Whether this thread held it.
    pub fn exit(&self, object: Handle) -> bool {
        let me = rustclr_thread::thread::current().id();
        let mut state = self.lock();
        let key = object.to_bits();
        let Some((owner, depth)) = state.held.get_mut(&key) else { return false };
        if *owner != me {
            return false;
        }
        *depth -= 1;
        if *depth == 0 {
            state.held.remove(&key);
            drop(state);
            self.inner.released(key).notify_all();
        }
        true
    }

    /// Whether this thread holds the monitor, for `Pulse` and diagnostics.
    pub fn holds(&self, object: Handle) -> bool {
        let me = rustclr_thread::thread::current().id();
        self.lock()
            .held
            .get(&object.to_bits())
            .is_some_and(|(owner, _)| *owner == me)
    }

    /// `Monitor.Wait` — releases the monitor, waits to be pulsed, retakes it.
    ///
    /// The recursion depth is preserved across the wait: a method that locked
    /// an object three times deep and then waits must come back three deep, or
    /// its own `finally` blocks release a lock it no longer holds.
    ///
    /// Returns `false` if this thread does not hold the monitor, which .NET
    /// reports as `SynchronizationLockException`.
    pub fn wait(
        &self,
        object: Handle,
        timeout: Option<core::time::Duration>,
        blocked: &mut dyn FnMut(&mut dyn FnMut()),
    ) -> Wait {
        let me = rustclr_thread::thread::current().id();
        let key = object.to_bits();

        // Release fully, remembering how deep we were.
        // The pulse count is read in the same critical section that releases
        // the monitor. Reading it later (it used to be read once the waiter
        // re-took the registry lock) lost a pulse: in between, another thread
        // could enter the monitor, Pulse and exit, the waiter then took the
        // already-raised count as its baseline and waited for ever -- seen as
        // a Thread.Join that never returned on a single CPU, where the
        // embedder hands the processor to the woken thread right away.
        let (depth, seen) = {
            let mut state = self.lock();
            match state.held.get(&key) {
                Some((owner, depth)) if *owner == me => {
                    let depth = *depth;
                    state.held.remove(&key);
                    let waited = state.waited.entry(key).or_default();
                    waited.threads += 1;
                    (depth, waited.pulses)
                }
                _ => return Wait::NotHeld,
            }
        };
        self.inner.released(key).notify_all();

        let deadline = timeout.map(|t| rustclr_thread::time::Instant::now() + t);
        let mut pulsed = false;
        blocked(&mut || {
            let mut state = self.lock();
            loop {
                let woken = state.waited.get(&key).is_some_and(|w| w.pulses > seen);
                // The monitor has to be free before returning, pulsed or not:
                // `Wait` is defined to come back holding it, and a timeout does
                // not change that. A caller whose `finally` releases a lock it
                // never retook would corrupt the count for everyone.
                if (woken || timed_out(deadline)) && !state.held.contains_key(&key) {
                    state.held.insert(key, (me, depth));
                    if let Some(waited) = state.waited.get_mut(&key) {
                        waited.threads -= 1;
                        if waited.threads == 0 {
                            state.waited.remove(&key);
                        }
                    }
                    pulsed = woken;
                    return;
                }
                state = match deadline {
                    Some(at) => {
                        let left = at.saturating_duration_since(rustclr_thread::time::Instant::now());
                        // A floor, so a thread that has timed out still wakes to
                        // notice the monitor becoming free.
                        let left = left.max(core::time::Duration::from_millis(1));
                        self.inner
                            .released(key)
                            .wait_timeout(state, left)
                            .expect("the monitor registry is poisoned")
                            .0
                    }
                    None => self
                        .inner
                        .released(key)
                        .wait(state)
                        .expect("the monitor registry is poisoned"),
                };
            }
        });
        if pulsed {
            Wait::Pulsed
        } else {
            Wait::TimedOut
        }
    }

    /// `Monitor.Pulse` / `PulseAll` — lets waiters re-check.
    ///
    /// Both do the same thing here. `Pulse` is documented to release one
    /// waiter, and releasing all of them is a *weaker* promise that every
    /// correctly written `Monitor.Wait` already tolerates, because a waiter has
    /// to re-check its condition in a loop — a spurious wake-up is always
    /// possible. Waking one and picking the wrong one would not be.
    pub fn pulse(&self, object: Handle) {
        let key = object.to_bits();
        let mut state = self.lock();
        let Some(waited) = state.waited.get_mut(&key) else { return };
        waited.pulses += 1;
        drop(state);
        self.inner.released(key).notify_all();
    }

    fn lock(&self) -> rustclr_thread::sync::MutexGuard<'_, State> {
        self.inner.state.lock().expect("the monitor registry is poisoned")
    }
}

/// Without `std` there is one thread, so a monitor has nothing to exclude.
///
/// It still counts, because `lock` is re-entrant and the count is what tells
/// a nested `Exit` not to release too early.
#[cfg(not(feature = "threads"))]
#[derive(Clone, Default)]
pub struct Monitors {
    inner: alloc::rc::Rc<core::cell::RefCell<HashMap<u64, usize>>>,
}

#[cfg(not(feature = "threads"))]
impl Monitors {
    pub fn enter(&self, object: Handle, _blocked: &mut dyn FnMut(&mut dyn FnMut())) {
        *self.inner.borrow_mut().entry(object.to_bits()).or_insert(0) += 1;
    }

    pub fn exit(&self, object: Handle) -> bool {
        let mut held = self.inner.borrow_mut();
        let Some(depth) = held.get_mut(&object.to_bits()) else { return false };
        *depth -= 1;
        if *depth == 0 {
            held.remove(&object.to_bits());
        }
        true
    }

    pub fn holds(&self, object: Handle) -> bool {
        self.inner.borrow().contains_key(&object.to_bits())
    }

    /// One thread, so a wait can never be pulsed: nothing else runs to do it.
    /// Reporting a timeout beats blocking forever.
    pub fn wait(
        &self,
        object: Handle,
        _timeout: Option<core::time::Duration>,
        _blocked: &mut dyn FnMut(&mut dyn FnMut()),
    ) -> Wait {
        if self.holds(object) {
            Wait::TimedOut
        } else {
            Wait::NotHeld
        }
    }

    pub fn pulse(&self, _object: Handle) {}
}

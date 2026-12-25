//! What belongs to the thread that asks: whether it is in native code now,
//! and `Marshal`'s two last errors.

use crate::Away;
use core::sync::atomic::AtomicBool;

/// Whether a program set a `DllImportResolver`.
pub(crate) static PROGRAM_RESOLVES: AtomicBool = AtomicBool::new(false);

#[cfg(feature = "std")]
mod kept {
    use super::Away;
    use core::cell::Cell;

    std::thread_local! {
        static AWAY: Cell<*mut Away> = const { Cell::new(core::ptr::null_mut()) };
        /// `GetLastSystemError` and `GetLastPInvokeError`.
        static ERRORS: Cell<(i32, i32)> = const { Cell::new((0, 0)) };
    }

    pub fn get() -> *mut Away {
        AWAY.get()
    }

    pub fn set(away: *mut Away) -> *mut Away {
        AWAY.replace(away)
    }

    pub fn errors() -> (i32, i32) {
        ERRORS.get()
    }

    pub fn set_errors(system: i32, invoke: i32) {
        ERRORS.set((system, invoke));
    }
}

/// Without `std` there are no thread-local variables: a table by thread.
#[cfg(not(feature = "std"))]
mod kept {
    use super::Away;
    use alloc::collections::BTreeMap;
    use rustclr_thread::sync::Mutex;

    #[derive(Clone, Copy)]
    struct Kept {
        /// A `*mut Away`.
        away: usize,
        errors: (i32, i32),
    }

    const NOTHING: Kept = Kept { away: 0, errors: (0, 0) };

    static THREADS: Mutex<BTreeMap<u64, Kept>> = Mutex::new(BTreeMap::new());

    fn mine<R>(f: impl FnOnce(&mut Kept) -> R) -> R {
        let me = rustclr_thread::thread::current().id().as_u64();
        let mut threads = THREADS.lock().unwrap_or_else(|e| e.into_inner());
        let mut kept = threads.get(&me).copied().unwrap_or(NOTHING);
        let out = f(&mut kept);
        // Threads come and go, and most have nothing to keep.
        match kept.away == 0 && kept.errors == (0, 0) {
            true => drop(threads.remove(&me)),
            false => drop(threads.insert(me, kept)),
        }
        out
    }

    pub fn get() -> *mut Away {
        mine(|k| k.away) as *mut Away
    }

    pub fn set(away: *mut Away) -> *mut Away {
        mine(|k| core::mem::replace(&mut k.away, away as usize)) as *mut Away
    }

    pub fn errors() -> (i32, i32) {
        mine(|k| k.errors)
    }

    pub fn set_errors(system: i32, invoke: i32) {
        mine(|k| k.errors = (system, invoke));
    }
}

pub(crate) use kept::{errors, get, set, set_errors};

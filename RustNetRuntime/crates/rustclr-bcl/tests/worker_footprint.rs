//! What a thread of a running program costs in memory.
//!
//! Every pool worker and every `Thread.Start` thread gets a copy of the
//! loader (`Interpreter::worker`). The registry's entries and the loaded
//! assemblies are shared between the copies (copy on write); when they were
//! owned, a worker cost ~8 MiB at load for Conformance -- ~25 MiB once the
//! program had run -- and its sixteen pool workers ran Buitenzorg's 512 MiB
//! test machines out of memory. The lists of those entries are shared too, a
//! page at a time (`rowmap::Entries`), which leaves about 100 KiB.

use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicIsize, Ordering};

use rustclr_core::{CaptureHost, Interpreter};

struct Counting;
static LIVE: AtomicIsize = AtomicIsize::new(0);

unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        LIVE.fetch_add(layout.size() as isize, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        LIVE.fetch_sub(layout.size() as isize, Ordering::Relaxed);
        unsafe { System.dealloc(ptr, layout) }
    }
}

#[global_allocator]
static ALLOCATOR: Counting = Counting;

const FIXTURE: &str = concat!(
    env!("CARGO_MANIFEST_DIR"),
    "/../../tests/fixtures/Conformance/bin/Release/net10.0/Conformance.dll"
);

#[test]
fn a_worker_shares_the_registry_and_the_assemblies() {
    if !std::path::Path::new(FIXTURE).exists() {
        eprintln!("skipping: the Conformance fixture is not built");
        return;
    }
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    interp.loader.load_from_file(FIXTURE).expect("the fixture loads");
    let before = LIVE.load(Ordering::Relaxed);
    let workers: Vec<Interpreter> = (0..4).map(|_| interp.worker(Box::new(CaptureHost::new()))).collect();
    let each = (LIVE.load(Ordering::Relaxed) - before) / workers.len() as isize;
    eprintln!("a worker costs {} KiB", each / 1024);
    assert!(each < 512 * 1024, "a worker costs {} KiB: the loader copy is deep again", each / 1024);
}

//! What a copy of an array takes at once.
//!
//! A `Value` is 24 bytes. `ImmutableArray.CreateRange(bytes)` went through a
//! `List<byte>` and a vector of its values, so a copy of four million bytes
//! took 200 MiB at once. Roslyn makes one of every library a program is
//! compiled against, and on Buitenzorg, whose heap is 768 MiB, that ended the
//! compiler now and then: whether there was a hole of 96 MiB left depended on
//! what had been freed before.

use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering::Relaxed};

use rustclr_core::{CaptureHost, Interpreter, MethodId, Value};

struct Counting;
static LIVE: AtomicUsize = AtomicUsize::new(0);
static PEAK: AtomicUsize = AtomicUsize::new(0);

unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        PEAK.fetch_max(LIVE.fetch_add(layout.size(), Relaxed) + layout.size(), Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        LIVE.fetch_sub(layout.size(), Relaxed);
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
fn a_copy_takes_what_its_elements_weigh() {
    if !std::path::Path::new(FIXTURE).exists() {
        eprintln!("skipping: conformance fixture not built");
        return;
    }
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    interp.loader.load_from_file(FIXTURE).expect("fixture loads");
    // (method, elements, what it answers, most bytes an element may take). The
    // list keeps values, 24 bytes each and up to twice that while it grows.
    let copies = [
        ("CopyRangeOfBytes", 1 << 20, (1 << 20) + 7, 6),
        ("CopyToArrayOfBytes", 1 << 20, (1 << 20) + 7, 6),
        ("CopyInsertedBytes", 1 << 20, (1 << 20) + 8, 6),
        ("CopyListOfShorts", 1 << 16, 1 << 16, 80),
    ];
    for (name, count, answer, most) in copies {
        let method = (0..interp.loader.registry.method_count())
            .map(|n| MethodId(n as u32))
            .find(|m| interp.loader.registry.method(*m).name == name)
            .unwrap_or_else(|| panic!("the fixture declares {name}"));
        // Once for what is loaded and compiled on the way.
        interp.invoke(method, vec![Value::I32(8)]).expect("runs");
        interp.force_collect();
        let before = LIVE.load(Relaxed);
        PEAK.store(before, Relaxed);
        assert_eq!(interp.invoke(method, vec![Value::I32(count)]).expect("runs"), Some(Value::I32(answer)), "{name}");
        let each = (PEAK.load(Relaxed) - before) as f64 / count as f64;
        eprintln!("{name}: {each:.1} bytes an element at once");
        assert!(each < most as f64, "{name} takes {each:.1} bytes an element at once, at most {most} expected");
    }
}

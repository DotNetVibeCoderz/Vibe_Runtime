//! One-field getters and setters run without a frame (`Interpreter::enter`).
//!
//! The Conformance fixture reaches them through a class, a struct local, a
//! struct array element, a struct field of a class and a null receiver; it
//! must pass with the fast path taken, and the fast path must be taken.

mod common;

use rustclr_core::{CaptureHost, Interpreter};

const FIXTURE: &str = concat!(env!("CARGO_MANIFEST_DIR"), "/../../tests/fixtures/Conformance/bin/Release/net10.0/Conformance.dll");

#[test]
fn conformance_passes_with_frameless_accessors() {
    if !std::path::Path::new(FIXTURE).exists() {
        eprintln!("skipping: conformance fixture not built");
        return;
    }
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    let id = interp.loader.load_from_file(FIXTURE).expect("fixture loads");
    common::run_with_room(&mut interp, id).expect("the fixture runs");
    let out = interp.captured_output().unwrap_or_default();
    assert!(out.contains("failures=0"), "conformance failed:\n{}", out.lines().filter(|l| l.starts_with("FAIL")).collect::<Vec<_>>().join("\n"));
    assert!(interp.stats.trivial_calls > 1000, "the accessor fast path was not taken ({} calls)", interp.stats.trivial_calls);
}

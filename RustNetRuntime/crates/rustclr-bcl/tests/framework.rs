//! Runs the passages of `tests/fixtures/Framework`: programs over the wide
//! parts of the framework (XML, data sets, JSON, tasks, layouts, text) whose
//! output was recorded on the reference .NET runtime.
//!
//! The fixture compares every line itself and prints `FAIL <passage>, line n`
//! where one differs, then `checks=N failures=M`.

#![cfg(feature = "library")]

use rustclr_core::{CaptureHost, Interpreter};

const FIXTURE: &str =
    concat!(env!("CARGO_MANIFEST_DIR"), "/../../tests/fixtures/Framework/bin/Release/net10.0/Framework.dll");

#[test]
fn every_passage_prints_what_dotnet_prints() {
    if !std::path::Path::new(FIXTURE).exists() {
        eprintln!("skipping: framework fixture not built");
        return;
    }
    // The certificates of the TLS passages are only valid from 2026 on.
    let today = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_millis() as i64;
    let mut host = CaptureHost::new();
    host.today = Some(today);
    let mut interp = Interpreter::with_host(Box::new(host));
    rustclr_bcl::install(&mut interp);
    rustclr_interop::install(&mut interp);
    let assembly = interp.loader.load_from_file(FIXTURE).expect("fixture loads");
    let ended = interp.run_entry_point(assembly).map(|_| ()).map_err(|e| e.to_string());
    let output = interp.captured_output().unwrap_or_default();
    assert!(ended.is_ok(), "the fixture stopped: {ended:?}\n--- output so far ---\n{output}");

    let failures: Vec<&str> = output.lines().filter(|l| l.starts_with("FAIL ")).collect();
    assert!(failures.is_empty(), "{} lines differ from .NET:\n{}", failures.len(), failures.join("\n"));

    let summary = output.lines().find(|l| l.starts_with("checks=")).expect("the program prints a summary line");
    assert!(summary.trim_end().ends_with("failures=0"), "summary was {summary:?}");
    // Guards against a program that stopped early and reports a hollow pass.
    let count: usize = summary.trim_start_matches("checks=").split(' ').next().and_then(|n| n.parse().ok()).unwrap_or(0);
    assert!(count >= 900, "only {count} checks ran; expected the full suite");
}

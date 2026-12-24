//! Runs the System.Drawing.Common + SkiaSharp fixture on RustCLR.
//!
//! The fixture is built against the real NuGet packages, whose DLLs sit
//! beside it: the loader must leave them alone (RustBCL claims the assembly
//! names) and bind every type to RustBCL.Drawing / RustBCL.Skia. Each check
//! compares pixels, measurements or values with what GDI+ and libSkiaSharp
//! give for the same calls; on Windows `dotnet Graphics2D.dll` prints the
//! same `failed=0`.

#![cfg(feature = "drawing")]

use rustclr_core::{CaptureHost, Interpreter};

const FIXTURE: &str = concat!(
    env!("CARGO_MANIFEST_DIR"),
    "/../../tests/fixtures/Graphics2D/bin/Release/net10.0/Graphics2D.dll"
);

#[test]
fn system_drawing_and_skiasharp_checks_pass() {
    checks_pass(CaptureHost::new());
}

/// The same with a GPU: surfaces with a `GRContext` are drawn by it, and
/// compared with what the engine draws.
#[test]
fn checks_pass_with_a_gpu() {
    let mut host = CaptureHost::new();
    host.gpu = Some(Box::new(rustclr_core::gpu::Soft::new()));
    host.args = vec!["gpu".to_string()];
    checks_pass(host);
}

fn checks_pass(host: CaptureHost) {
    if !std::path::Path::new(FIXTURE).exists() {
        eprintln!("skipping: Graphics2D fixture not built (dotnet build -c Release tests/fixtures/Graphics2D)");
        return;
    }
    let mut interp = Interpreter::with_host(Box::new(host));
    rustclr_bcl::install(&mut interp);
    let assembly = interp.loader.load_from_file(FIXTURE).expect("fixture loads");
    // Neither package's own DLL may have been loaded.
    for a in interp.loader.assemblies() {
        let name = a.name.as_str();
        assert!(name != "SkiaSharp" && name != "System.Drawing.Common", "the package assembly {name} was loaded");
    }
    if let Err(e) = interp.run_entry_point(assembly) {
        panic!("Graphics2D failed: {e}\n{}", interp.captured_output().unwrap_or_default());
    }
    let output = interp.captured_output().unwrap_or_default();
    let fails: Vec<&str> = output.lines().filter(|l| l.starts_with("FAIL ")).collect();
    assert!(fails.is_empty(), "{} checks failed:\n{}", fails.len(), fails.join("\n"));
    assert!(output.contains("failed=0"), "no summary line:\n{output}");
}

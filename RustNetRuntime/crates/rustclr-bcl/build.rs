//! Builds the parts of RustBCL written in C# and embeds them.
//!
//! Five projects live under `managed/`:
//!
//! * `RustBCL.Concurrent` — `System.Collections.Concurrent`,
//!   `System.Threading.Channels`, `SemaphoreSlim` and `ThreadLocal<T>`;
//! * `RustBCL.Core` — `DateOnly`, `TimeOnly`, `Version` and
//!   `GetCustomAttribute<T>`;
//! * `RustBCL.Immutable` — `System.Collections.Immutable`;
//! * `RustBCL.ObjectModel` — `Collection<T>`, `ObservableCollection<T>` and
//!   the interfaces a view model announces its changes through;
//! * `RustBCL.IO` — `System.IO` streams: `Stream`, `MemoryStream`,
//!   `BinaryReader`/`BinaryWriter`, `TextReader`/`TextWriter` and the string
//!   and stream readers and writers.
//!
//! With the `managed` feature on, each is compiled with the .NET SDK and its
//! path set in an environment variable for `include_bytes!`, with a cfg saying
//! it is there.
//!
//! Without an SDK the build still succeeds: it warns, and the runtime runs
//! without those types — a program that names one reports it as unresolved,
//! which is what it did before they existed. `RUSTBCL_MANAGED_DIR` points at a
//! directory holding the prebuilt DLLs instead, for a machine (a CI
//! cross-build, say) that has no SDK.

use std::path::{Path, PathBuf};
use std::process::Command;

/// (project, the env var naming its DLL, the cfg set when it is embedded, what is lost without it)
const PROJECTS: &[(&str, &str, &str, &str)] = &[
    (
        "RustBCL.Concurrent",
        "RUSTBCL_CONCURRENT_DLL",
        "managed_bcl",
        "System.Collections.Concurrent and System.Threading.Channels",
    ),
    (
        "RustBCL.Immutable",
        "RUSTBCL_IMMUTABLE_DLL",
        "managed_immutable",
        "System.Collections.Immutable",
    ),
    (
        "RustBCL.Core",
        "RUSTBCL_CORE_DLL",
        "managed_core",
        "DateOnly, TimeOnly, Version and GetCustomAttribute<T>",
    ),
    (
        "RustBCL.ObjectModel",
        "RUSTBCL_OBJECTMODEL_DLL",
        "managed_objectmodel",
        "ObservableCollection and INotifyPropertyChanged",
    ),
    (
        "RustBCL.IO",
        "RUSTBCL_IO_DLL",
        "managed_io",
        "System.IO streams (MemoryStream, BinaryReader/Writer, StreamReader/Writer)",
    ),
];

fn main() {
    for (_, _, cfg, _) in PROJECTS {
        println!("cargo::rustc-check-cfg=cfg({cfg})");
    }
    println!("cargo:rerun-if-env-changed=RUSTBCL_MANAGED_DIR");
    if std::env::var_os("CARGO_FEATURE_MANAGED").is_none() {
        return;
    }

    let manifest = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").unwrap());
    for (name, env, cfg, lost) in PROJECTS {
        let project = manifest.join("managed").join(name);
        // The directory too: a file *added* to it is not one of the files
        // listed last time, and would otherwise not be compiled in.
        println!("cargo:rerun-if-changed={}", project.display());
        for entry in std::fs::read_dir(&project).into_iter().flatten().flatten() {
            let path = entry.path();
            if matches!(path.extension().and_then(|e| e.to_str()), Some("cs" | "csproj")) {
                println!("cargo:rerun-if-changed={}", path.display());
            }
        }

        match prebuilt(name).or_else(|| build(&project, name)) {
            Some(dll) => {
                println!("cargo:rustc-env={env}={}", dll.display());
                println!("cargo:rustc-cfg={cfg}");
            }
            None => println!(
                "cargo:warning={name} was not built (no .NET SDK on PATH and no RUSTBCL_MANAGED_DIR): \
                 {lost} will be unavailable"
            ),
        }
    }
}

fn prebuilt(name: &str) -> Option<PathBuf> {
    let dir = std::env::var_os("RUSTBCL_MANAGED_DIR")?;
    let dll = Path::new(&dir).join(format!("{name}.dll"));
    dll.is_file().then_some(dll)
}

fn build(project: &Path, name: &str) -> Option<PathBuf> {
    // One output directory per project: a shared one would let the second
    // build's cleanup race the first's output.
    let out = PathBuf::from(std::env::var("OUT_DIR").ok()?).join("managed").join(name);
    let status = Command::new("dotnet")
        .arg("build")
        .arg(project.join(format!("{name}.csproj")))
        .args(["-c", "Release", "--nologo", "-v", "q", "-o"])
        .arg(&out)
        .status()
        .ok()?;
    if !status.success() {
        println!("cargo:warning=dotnet build of {name} failed");
        return None;
    }
    let dll = out.join(format!("{name}.dll"));
    dll.is_file().then_some(dll)
}

//! Builds the parts of RustBCL written in C# and embeds them.
//!
//! Eleven projects live under `managed/`:
//!
//! * `RustBCL.Concurrent` — `System.Collections.Concurrent`,
//!   `System.Threading.Channels`, `SemaphoreSlim` and `ThreadLocal<T>`;
//! * `RustBCL.Core` — `DateOnly`, `TimeOnly`, `Version` and
//!   `GetCustomAttribute<T>`;
//! * `RustBCL.Immutable` — `System.Collections.Immutable`;
//! * `RustBCL.Reflection` — the `System.Reflection` attribute enums;
//! * `RustBCL.Annotations` — `System.ComponentModel.DataAnnotations`: the
//!   validation attributes, `ValidationContext` and `Validator`, with .NET's
//!   messages;
//! * `RustBCL.ObjectModel` — `Collection<T>`, `ObservableCollection<T>` and
//!   the interfaces a view model announces its changes through;
//! * `RustBCL.Net` — `System.Net.Sockets`, `IPAddress` and `Dns` over the
//!   host's socket hook;
//! * `RustBCL.Security` — `System.Security.Cryptography` over rustclr-crypto;
//! * `RustBCL.Drawing` — `System.Drawing` (Primitives and Common) over the
//!   rustclr-canvas engine (feature `drawing`);
//! * `RustBCL.Skia` — the SkiaSharp API (namespace `SkiaSharp`) over the same
//!   engine (feature `drawing`);
//! * `RustBCL.IO` — `System.IO` streams: `Stream`, `MemoryStream`,
//!   `BinaryReader`/`BinaryWriter`, `TextReader`/`TextWriter` and the string
//!   and stream readers and writers;
//! * `RustBCL.Framework` — System.Numerics, weak references, synchronization
//!   contexts, timers, wait handles, `Progress<T>` and the remaining
//!   collections a UI toolkit needs (feature `drawing`);
//! * `RustBCL.Expressions` — expression trees, compiled to dynamic methods,
//!   and what `dynamic` is made of;
//! * `RustBCL.Extras` — what packages from NuGet ask for beyond that, and the
//!   wait primitives (`Barrier`, `CountdownEvent`, `ReaderWriterLockSlim`, ...).
//!
//! With the `managed` feature on, each is compiled with the .NET SDK and its
//! path set in an environment variable for `include_bytes!`, with a cfg saying
//! it is there.
//!
//! Without an SDK the committed copies in `managed/prebuilt/` are embedded
//! instead, so an embedder (Buitenzorg's clrhost, a CI cross-build) does not
//! need .NET to build RustCLR. Each copy carries a `.sources` file holding a
//! hash of the C# it was built from; when the sources have moved on the build
//! warns that the copy is stale (and still uses it). With an SDK present the
//! project is compiled as before, and `RUSTBCL_UPDATE_PREBUILT=1` writes the
//! fresh DLL and hash back into `managed/prebuilt/` — run that after editing
//! the C#, and commit the result. `RUSTBCL_MANAGED_DIR` still points at a
//! directory of DLLs to use in preference to both.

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
        "RustBCL.Reflection",
        "RUSTBCL_REFLECTION_DLL",
        "managed_reflection",
        "the System.Reflection attribute enums (TypeAttributes, MethodAttributes, ...)",
    ),
    (
        "RustBCL.Core",
        "RUSTBCL_CORE_DLL",
        "managed_core",
        "DateOnly, TimeOnly, Version and GetCustomAttribute<T>",
    ),
    (
        "RustBCL.Annotations",
        "RUSTBCL_ANNOTATIONS_DLL",
        "managed_annotations",
        "System.ComponentModel.DataAnnotations (validation attributes, ValidationContext, Validator)",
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
    (
        "RustBCL.Net",
        "RUSTBCL_NET_DLL",
        "managed_net",
        "System.Net.Sockets (Socket, TcpClient, TcpListener, NetworkStream, UdpClient) and Dns",
    ),
    (
        "RustBCL.Security",
        "RUSTBCL_SECURITY_DLL",
        "managed_security",
        "System.Security.Cryptography (hashes, HMAC, AES, AES-GCM, PBKDF2, RandomNumberGenerator)",
    ),
    (
        "RustBCL.Drawing",
        "RUSTBCL_DRAWING_DLL",
        "managed_drawing",
        "System.Drawing (Color, Rectangle, Bitmap, Graphics, Pen, Brush, Font, GraphicsPath, Matrix)",
    ),
    (
        "RustBCL.Skia",
        "RUSTBCL_SKIA_DLL",
        "managed_skia",
        "SkiaSharp (SKCanvas, SKPaint, SKPath, SKBitmap, SKSurface, SKShader, SKFont)",
    ),
    (
        "RustBCL.Framework",
        "RUSTBCL_FRAMEWORK_DLL",
        "managed_framework",
        "System.Numerics vectors and matrices, WeakReference, ConditionalWeakTable, SynchronizationContext, Timer, wait handles, LinkedList, SortedList, GCHandle, FileInfo, Hashtable, ArraySegment, LocalDataStoreSlot",
    ),
    (
        "RustBCL.Extras",
        "RUSTBCL_EXTRAS_DLL",
        "managed_extras",
        "BigInteger, TimeZoneInfo, ArrayList, serialization, event sources and what else NuGet packages name",
    ),
    (
        "RustBCL.Machine",
        "RUSTBCL_MACHINE_DLL",
        "managed_machine",
        "FileSystemWatcher, Process, PosixSignalRegistration and event counters",
    ),
    (
        "RustBCL.Secure",
        "RUSTBCL_SECURE_DLL",
        "managed_secure",
        "X509Certificate2, X509Chain, SslStream, its options and what else System.Net.Security has",
    ),
    (
        "RustBCL.Expressions",
        "RUSTBCL_EXPRESSIONS_DLL",
        "managed_expressions",
        "System.Linq.Expressions: expression trees, their visitor, and Compile()",
    ),
    (
        "RustBCL.Members",
        "RUSTBCL_MEMBERS_DLL",
        "managed_members",
        "the members of int, Math, Convert, TimeSpan, List and other framework types that have no native",
    ),
    (
        "RustBCL.Types",
        "RUSTBCL_TYPES_DLL",
        "managed_types",
        "Int128, Half, SearchValues, Utf8Parser, Lock, Parallel with loop state and the framework's smaller enums, delegates and exceptions",
    ),
];

/// Projects that need the `drawing` feature (and its native engine).
const NEEDS_DRAWING: &[&str] = &["RustBCL.Drawing", "RustBCL.Skia", "RustBCL.Framework"];

fn main() {
    for (_, _, cfg, _) in PROJECTS {
        println!("cargo::rustc-check-cfg=cfg({cfg})");
    }
    println!("cargo::rustc-check-cfg=cfg(managed_library)");
    println!("cargo:rerun-if-env-changed=RUSTBCL_MANAGED_DIR");
    println!("cargo:rerun-if-env-changed=RUSTBCL_UPDATE_PREBUILT");
    if std::env::var_os("CARGO_FEATURE_MANAGED").is_none() {
        return;
    }

    let manifest = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").unwrap());
    if std::env::var_os("CARGO_FEATURE_LIBRARY").is_some() {
        let pack = manifest.join("managed/library/library.pack");
        println!("cargo:rerun-if-changed={}", pack.display());
        if pack.is_file() {
            println!("cargo:rustc-env=RUSTBCL_LIBRARY_PACK={}", pack.display());
            println!("cargo:rustc-cfg=managed_library");
        }
    }
    let drawing = std::env::var_os("CARGO_FEATURE_DRAWING").is_some();
    let sockets = std::env::var_os("CARGO_FEATURE_SOCKETS").is_some();
    let crypto = std::env::var_os("CARGO_FEATURE_CRYPTO").is_some();
    for (name, env, cfg, lost) in PROJECTS {
        // The C# half of a family is no use without its natives.
        if NEEDS_DRAWING.contains(name) && !drawing
            || *name == "RustBCL.Net" && !sockets
            || *name == "RustBCL.Security" && !crypto
        {
            continue;
        }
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

        let hash = sources_hash(&project);
        let built = prebuilt(name).or_else(|| build(&project, name).inspect(|dll| update_committed(&manifest, name, dll, hash)));
        match built.or_else(|| committed(&manifest, name, hash)) {
            Some(dll) => {
                println!("cargo:rustc-env={env}={}", dll.display());
                println!("cargo:rustc-cfg={cfg}");
            }
            None => println!(
                "cargo:warning={name} was not built (no .NET SDK on PATH, no RUSTBCL_MANAGED_DIR and no \
                 managed/prebuilt copy): {lost} will be unavailable"
            ),
        }
    }
}

/// FNV-1a over the project's `.cs`/`.csproj` files, by sorted name, with
/// line endings normalised (a Windows checkout must hash like a Linux one).
fn sources_hash(project: &Path) -> u64 {
    let mut files: Vec<PathBuf> = std::fs::read_dir(project)
        .into_iter()
        .flatten()
        .flatten()
        .map(|e| e.path())
        .filter(|p| matches!(p.extension().and_then(|e| e.to_str()), Some("cs" | "csproj")))
        .collect();
    files.sort();
    let mut h: u64 = 0xcbf2_9ce4_8422_2325;
    let mut eat = |b: u8| {
        h ^= b as u64;
        h = h.wrapping_mul(0x0000_0100_0000_01b3);
    };
    for f in files {
        for b in f.file_name().unwrap_or_default().to_string_lossy().bytes() {
            eat(b);
        }
        eat(0);
        for b in std::fs::read(&f).unwrap_or_default() {
            if b != b'\r' {
                eat(b);
            }
        }
        eat(0);
    }
    h
}

/// The copy committed in `managed/prebuilt/`.
fn committed(manifest: &Path, name: &str, hash: u64) -> Option<PathBuf> {
    let dir = manifest.join("managed").join("prebuilt");
    let dll = dir.join(format!("{name}.dll"));
    if !dll.is_file() {
        return None;
    }
    let recorded = std::fs::read_to_string(dir.join(format!("{name}.sources"))).unwrap_or_default();
    if recorded.trim() != format!("{hash:016x}") {
        println!(
            "cargo:warning={name}: no .NET SDK, using managed/prebuilt/{name}.dll, which is older than its \
             C# sources (rebuild with an SDK and RUSTBCL_UPDATE_PREBUILT=1)"
        );
    }
    Some(dll)
}

fn update_committed(manifest: &Path, name: &str, dll: &Path, hash: u64) {
    if std::env::var_os("RUSTBCL_UPDATE_PREBUILT").is_none() {
        return;
    }
    let dir = manifest.join("managed").join("prebuilt");
    let _ = std::fs::create_dir_all(&dir);
    let _ = std::fs::copy(dll, dir.join(format!("{name}.dll")));
    let _ = std::fs::write(dir.join(format!("{name}.sources")), format!("{hash:016x}\n"));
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

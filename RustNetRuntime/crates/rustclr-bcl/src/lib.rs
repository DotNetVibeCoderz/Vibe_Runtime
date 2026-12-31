//! # rustclr-bcl
//!
//! RustBCL: the base class library, implemented in Rust rather than managed
//! code.
//!
//! A C# program compiled against the real .NET reference assemblies emits
//! `MemberRef`s into `System.Runtime` — `System.Console::WriteLine(string)`,
//! `System.String::Concat(string, string)`, and so on. Those references carry
//! no implementation. RustCLR's loader turns each one into an internal-call
//! stub keyed by a canonical name, and this crate supplies the function behind
//! that key.
//!
//! The consequence is that the *contract* C# was compiled against is preserved
//! exactly, while the implementation underneath is Rust. That is what makes
//! "C# with a Rust runtime" work without recompiling user code.
//!
//! ```no_run
//! let mut interp = rustclr_core::Interpreter::new();
//! rustclr_bcl::install(&mut interp);
//! // `Console.WriteLine` now resolves.
//! ```

#![cfg_attr(not(feature = "std"), no_std)]

extern crate alloc;

/// The owned types every module here needs, from whichever crate provides them.
pub(crate) mod prelude {
    #[cfg(not(feature = "std"))]
    #[allow(unused_imports)]
    pub(crate) use alloc::{
        borrow::ToOwned,
        boxed::Box,
        collections::BTreeMap as HashMap,
        format,
        string::{String, ToString},
        vec,
        vec::Vec,
    };
    #[cfg(feature = "std")]
    #[allow(unused_imports)]
    pub(crate) use std::{
        borrow::ToOwned,
        boxed::Box,
        collections::HashMap,
        format,
        string::{String, ToString},
        vec,
        vec::Vec,
    };
}

/// Float maths, from `std` or from `libm`.
///
/// `System.Math` is largely a libm, and `core` has none of it — no `sqrt`, no
/// `sin`, not even `abs` for `f64`. On a host these forward to the standard
/// library's intrinsics; without `std` they forward to `libm`, which computes
/// the same values in software. A board with no FPU pays for that in cycles,
/// not in accuracy.
#[allow(dead_code)]
pub(crate) mod fmath {
    macro_rules! unary {
        ($($name:ident),* $(,)?) => {$(
            #[cfg(feature = "std")]
            #[inline]
            pub fn $name(x: f64) -> f64 { f64::$name(x) }
        )*};
    }
    unary!(sqrt, sin, cos, tan, asin, acos, atan, exp, log10, log2, floor, ceil, trunc, cbrt, round);

    #[cfg(feature = "std")]
    #[inline]
    pub fn ln(x: f64) -> f64 { f64::ln(x) }
    #[cfg(feature = "std")]
    #[inline]
    pub fn abs(x: f64) -> f64 { f64::abs(x) }
    #[cfg(feature = "std")]
    #[inline]
    pub fn powf(x: f64, y: f64) -> f64 { f64::powf(x, y) }
    #[cfg(feature = "std")]
    #[inline]
    pub fn atan2(y: f64, x: f64) -> f64 { f64::atan2(y, x) }

    #[cfg(not(feature = "std"))]
    pub use libm::{
        acos, asin, atan, atan2, cbrt, ceil, cos, exp, floor, log10, log2, pow as powf, round, sin,
        sqrt, tan, trunc,
    };
    #[cfg(not(feature = "std"))]
    pub use libm::{fabs as abs, log as ln};

    #[cfg(feature = "std")]
    unary!(sinh, cosh, tanh);
    #[cfg(feature = "std")]
    #[inline]
    pub fn fma(x: f64, y: f64, z: f64) -> f64 { f64::mul_add(x, y, z) }
    // `std` has formulas of its own for these; .NET asks the C library.
    #[cfg(feature = "std")]
    mod c {
        unsafe extern "C" {
            pub fn asinh(x: f64) -> f64;
            pub fn acosh(x: f64) -> f64;
            pub fn atanh(x: f64) -> f64;
        }
    }
    #[cfg(feature = "std")]
    pub fn asinh(x: f64) -> f64 { unsafe { c::asinh(x) } }
    #[cfg(feature = "std")]
    pub fn acosh(x: f64) -> f64 { unsafe { c::acosh(x) } }
    #[cfg(feature = "std")]
    pub fn atanh(x: f64) -> f64 { unsafe { c::atanh(x) } }
    #[cfg(not(feature = "std"))]
    pub use libm::{acosh, asinh, atanh, cosh, fma, sinh, tanh};

    /// The fractional part, which `libm` spells `modf` and returns as a pair.
    #[inline]
    pub fn fract(x: f64) -> f64 {
        x - trunc(x)
    }

    /// The two `f32` operations `format_single` needs.
    ///
    /// Only these two: widening to `f64` and back is exact for both, so there
    /// is no reason for a parallel `f32` shim beyond what is used.
    #[inline]
    pub fn trunc_f32(x: f32) -> f32 {
        trunc(x as f64) as f32
    }
    #[inline]
    pub fn abs_f32(x: f32) -> f32 {
        abs(x as f64) as f32
    }

    /// `x` raised to an integer power. Present because `f64::powi` has no
    /// `libm` equivalent — libm is a C library and C has no `powi`.
    #[inline]
    pub fn powi(x: f64, n: i32) -> f64 {
        powf(x, n as f64)
    }
}

mod array_copy;
mod attribute_data;
mod codes;
mod parsing;
pub mod collections;
#[cfg_attr(not(feature = "cultures"), path = "culture_none.rs")]
pub mod culture;
mod datetime;
mod encoding;
mod equality;
mod exceptions;
mod linq_keys;
mod sequence;
mod table;
#[cfg(feature = "net11")]
mod net11;
#[cfg(feature = "net11")]
mod generic_math;
pub mod format;
pub mod extras;
#[doc(hidden)]
pub mod members;
mod stand_ins;
pub use stand_ins::set_variable;
#[cfg(feature = "managed")]
pub mod library;
pub mod graphics;
pub mod media;
pub mod net;
pub mod hal;
pub mod security;
pub mod programs;
#[cfg(feature = "sockets")]
pub mod sockets;
pub mod terminal;
#[cfg(feature = "crypto")]
mod cryptography;
#[cfg(feature = "managed")]
mod publickey;
#[cfg(feature = "tls")]
mod tls;
#[cfg(feature = "tls")]
mod pbe;
#[cfg(feature = "drawing")]
mod drawing;
#[cfg(feature = "drawing")]
mod gpu;
pub mod storage;
pub mod console;
pub mod interpolation;
pub mod intrinsics;
pub mod linq;
pub mod marshal;
pub mod numerics;
mod vectors;
pub mod ranges;
pub mod reflection;
pub mod decimal;
pub mod regex;
pub mod regex_engine;
pub mod runtime;
pub mod spans;
pub mod strings;
pub mod tasks;
#[cfg(not(feature = "threads"))]
pub mod timers;
pub mod threading;
mod uri;
pub mod cancellation;
pub mod paths;
pub mod platform;
pub mod files;
pub mod support;
mod builder;
mod compat;
mod events;
#[cfg(managed_types)]
mod types;
mod gaps;
mod html;
mod compiler;
mod memory;
mod emit;
mod emit_image;
#[cfg(feature = "managed")]
mod brotli;
#[cfg(feature = "managed")]
mod compression;
#[cfg(all(feature = "managed", feature = "threads"))]
mod zlib;

use rustclr_core::Interpreter;

#[allow(unused_imports)]
use crate::prelude::*;

/// Registers every native BCL implementation on an interpreter.
pub fn install(interp: &mut Interpreter) {
    runtime::register(interp);
    runtime::register_concurrency_exceptions(interp);
    console::register(interp);
    interpolation::register(interp);
    ranges::register(interp);
    strings::register(interp);
    spans::register(interp);
    spans::register_searches(interp);
    marshal::register(interp);
    numerics::register(interp);
    vectors::register(interp);
    threading::register(interp);
    collections::register(interp);
    linq::register(interp);
    tasks::register(interp);
    reflection::register(interp);
    uri::register(interp);
    encoding::register(interp);
    hal::register(interp);
    storage::register(interp);
    security::register(interp);
    graphics::register(interp);
    media::register(interp);
    regex::register(interp);
    // Last, so its corrections replace the older bindings with the same key.
    extras::register(interp);
    extras::register_surrogates(interp);
    cancellation::register(interp);
    exceptions::register(interp);
    // After extras: its `Math.Round/2` and friends dispatch decimal and double.
    decimal::register(interp);
    // What .NET 11 added, and generic math through the framework's
    // interfaces: the `net11` feature, which a board's firmware leaves off.
    #[cfg(feature = "net11")]
    net11::register(interp);
    #[cfg(feature = "net11")]
    generic_math::register(interp);
    intrinsics::register(interp);
    // Members a UI toolkit (Avalonia) needed; last among the general sets.
    gaps::register(interp);
    platform::register(interp);
    builder::register(interp);
    compat::register(interp);
    attribute_data::register(interp);
    events::register(interp);
    stand_ins::register(interp);
    terminal::register(interp);
    #[cfg(managed_types)]
    types::register(interp);
    compiler::register(interp);
    memory::register(interp);
    emit::register(interp);
    emit_image::register(interp);
    #[cfg(feature = "managed")]
    compression::register(interp);
    #[cfg(all(feature = "managed", feature = "threads"))]
    zlib::register(interp);
    #[cfg(feature = "managed")]
    brotli::register(interp);
    // System.Net.Sockets: natives over Host::socket, so they are bound on
    // every tier that has the feature; a host without a network answers
    // OperationNotSupported.
    programs::register(interp);
    #[cfg(feature = "sockets")]
    sockets::register(interp);
    // System.Security.Cryptography over rustclr-crypto (pure Rust, no_std).
    #[cfg(feature = "crypto")]
    cryptography::register(interp);
    #[cfg(feature = "managed")]
    publickey::register(interp);
    #[cfg(feature = "tls")]
    tls::register(interp);
    // System.Drawing and SkiaSharp over rustclr-canvas.
    #[cfg(feature = "drawing")]
    drawing::register(interp);
    #[cfg(feature = "drawing")]
    gpu::register(interp);
    #[cfg(feature = "std")]
    net::register(interp);
    // On a board there are no sockets, but there may well be a radio, and
    // `register_offline` is what binds `Wifi` to the HAL's network interface.
    // Without this line the *full* tier had no networking at all while the
    // minimal tier did — a bigger binding set with fewer bindings in it, which
    // is how a Maix Go running `WifiCheck` died on `Wifi.Connect`.
    #[cfg(not(feature = "std"))]
    net::register_offline(interp);
    offer_managed(interp);
}

/// `RustBCL.Concurrent.dll`: the C# half of RustBCL, embedded by the build
/// script. See `managed/RustBCL.Concurrent`.
#[cfg(managed_bcl)]
pub static CONCURRENT: &[u8] = include_bytes!(env!("RUSTBCL_CONCURRENT_DLL"));

/// `RustBCL.Immutable.dll`: `System.Collections.Immutable`, in C#. See
/// `managed/RustBCL.Immutable`.
#[cfg(managed_immutable)]
pub static IMMUTABLE: &[u8] = include_bytes!(env!("RUSTBCL_IMMUTABLE_DLL"));

/// `RustBCL.Reflection.dll`: the `System.Reflection` attribute enums
/// (`TypeAttributes`, `MethodAttributes`, ...), in C#. See
/// `managed/RustBCL.Reflection`.
#[cfg(managed_reflection)]
pub static REFLECTION: &[u8] = include_bytes!(env!("RUSTBCL_REFLECTION_DLL"));

/// `RustBCL.IO.dll`: the `System.IO` streams, in C#. See `managed/RustBCL.IO`.
#[cfg(managed_io)]
pub static IO: &[u8] = include_bytes!(env!("RUSTBCL_IO_DLL"));

/// `RustBCL.Net.dll`: `System.Net` and `System.Net.Sockets`, in C#, over
/// [`rustclr_core::Host::socket`]. See `managed/RustBCL.Net`.
#[cfg(managed_net)]
pub static NET: &[u8] = include_bytes!(env!("RUSTBCL_NET_DLL"));

/// `RustBCL.Security.dll`: `System.Security.Cryptography`, in C#, over
/// rustclr-crypto. See `managed/RustBCL.Security`.
#[cfg(managed_security)]
pub static SECURITY: &[u8] = include_bytes!(env!("RUSTBCL_SECURITY_DLL"));

/// `RustBCL.Drawing.dll`: `System.Drawing` over rustclr-canvas. See
/// `managed/RustBCL.Drawing`.
#[cfg(managed_drawing)]
pub static DRAWING: &[u8] = include_bytes!(env!("RUSTBCL_DRAWING_DLL"));

/// `RustBCL.Skia.dll`: the SkiaSharp API over rustclr-canvas. See
/// `managed/RustBCL.Skia`.
#[cfg(managed_skia)]
pub static SKIA: &[u8] = include_bytes!(env!("RUSTBCL_SKIA_DLL"));

/// `RustBCL.Members.dll`: members of the framework's own types that have no
/// native.
#[cfg(managed_members)]
pub static MEMBERS: &[u8] = include_bytes!(env!("RUSTBCL_MEMBERS_DLL"));

/// `RustBCL.Types.dll`: Int128, Half, SearchValues, Parallel and the
/// framework's smaller enums, delegates and exceptions.
#[cfg(managed_types)]
pub static TYPES: &[u8] = include_bytes!(env!("RUSTBCL_TYPES_DLL"));

/// `RustBCL.Extras.dll`: BigInteger, TimeZoneInfo and what else NuGet packages
/// name.
#[cfg(managed_extras)]
pub static EXTRAS: &[u8] = include_bytes!(env!("RUSTBCL_EXTRAS_DLL"));

/// `RustBCL.Machine.dll`: folders that are watched, the process, signals and
/// event counters, in C#. See `managed/RustBCL.Machine`.
#[cfg(managed_machine)]
pub static MACHINE: &[u8] = include_bytes!(env!("RUSTBCL_MACHINE_DLL"));

/// `RustBCL.Secure.dll`: certificates and TLS streams, in C#. See
/// `managed/RustBCL.Secure`.
#[cfg(managed_secure)]
pub static SECURE: &[u8] = include_bytes!(env!("RUSTBCL_SECURE_DLL"));

/// `RustBCL.Expressions.dll`: System.Linq.Expressions, compiled to dynamic
/// methods.
#[cfg(managed_expressions)]
pub static EXPRESSIONS: &[u8] = include_bytes!(env!("RUSTBCL_EXPRESSIONS_DLL"));

/// `RustBCL.Framework.dll`: System.Numerics, weak references,
/// synchronization contexts, timers and the remaining collections a UI
/// toolkit needs, in C#. See `managed/RustBCL.Framework`.
#[cfg(managed_framework)]
pub static FRAMEWORK: &[u8] = include_bytes!(env!("RUSTBCL_FRAMEWORK_DLL"));

/// `RustBCL.Core.dll`: `DateOnly`, `TimeOnly`, `Version` and the typed half of
/// custom attributes, in C#. See `managed/RustBCL.Core`.
#[cfg(managed_core)]
pub static CORE: &[u8] = include_bytes!(env!("RUSTBCL_CORE_DLL"));

/// `RustBCL.Annotations.dll`: `System.ComponentModel.DataAnnotations`, in C#.
/// See `managed/RustBCL.Annotations`.
#[cfg(managed_annotations)]
pub static ANNOTATIONS: &[u8] = include_bytes!(env!("RUSTBCL_ANNOTATIONS_DLL"));

/// `RustBCL.ObjectModel.dll`: `ObservableCollection<T>`,
/// `INotifyPropertyChanged` and their like, in C#. See
/// `managed/RustBCL.ObjectModel`.
#[cfg(managed_objectmodel)]
pub static OBJECT_MODEL: &[u8] = include_bytes!(env!("RUSTBCL_OBJECTMODEL_DLL"));

/// Offers the managed framework assemblies to the loader.
///
/// Offered, not loaded: the loader brings one in only when an assembly names
/// a type it defines, so a program that never touches a channel never pays
/// for the types.
pub fn offer_managed(interp: &mut Interpreter) {
    // A failure is only reachable if the C# defines a type RustBCL also
    // supplies natively, which is a build of this crate that cannot be right.
    #[cfg(managed_bcl)]
    if let Err(e) = interp.loader.offer_framework_assembly(CONCURRENT) {
        panic!("RustBCL.Concurrent cannot be offered: {e}");
    }
    #[cfg(managed_immutable)]
    if let Err(e) = interp.loader.offer_framework_assembly(IMMUTABLE) {
        panic!("RustBCL.Immutable cannot be offered: {e}");
    }
    #[cfg(managed_reflection)]
    if let Err(e) = interp.loader.offer_framework_assembly(REFLECTION) {
        panic!("RustBCL.Reflection cannot be offered: {e}");
    }
    #[cfg(managed_io)]
    if let Err(e) = interp.loader.offer_framework_assembly(IO) {
        panic!("RustBCL.IO cannot be offered: {e}");
    }
    #[cfg(managed_net)]
    if let Err(e) = interp.loader.offer_framework_assembly(NET) {
        panic!("RustBCL.Net cannot be offered: {e}");
    }
    #[cfg(managed_security)]
    if let Err(e) = interp.loader.offer_framework_assembly(SECURITY) {
        panic!("RustBCL.Security cannot be offered: {e}");
    }
    // These two stand in for NuGet packages, whose files sit beside a program
    // that references them: the names are claimed so the loader does not load
    // the real System.Drawing.Common.dll (GDI+) or SkiaSharp.dll (libSkiaSharp).
    #[cfg(managed_drawing)]
    {
        if let Err(e) = interp.loader.offer_framework_assembly(DRAWING) {
            panic!("RustBCL.Drawing cannot be offered: {e}");
        }
        for name in ["System.Drawing.Common", "System.Drawing.Primitives", "System.Drawing"] {
            interp.loader.supply_assembly_name(name);
        }
    }
    #[cfg(managed_skia)]
    {
        if let Err(e) = interp.loader.offer_framework_assembly(SKIA) {
            panic!("RustBCL.Skia cannot be offered: {e}");
        }
        // HarfBuzzSharp (text shaping, used by Avalonia.Skia) lives in the same
        // assembly as SkiaSharp.
        for name in ["SkiaSharp", "HarfBuzzSharp"] {
            interp.loader.supply_assembly_name(name);
        }
    }
    #[cfg(managed_framework)]
    if let Err(e) = interp.loader.offer_framework_assembly(FRAMEWORK) {
        panic!("RustBCL.Framework cannot be offered: {e}");
    }
    #[cfg(managed_members)]
    if let Err(e) = interp.loader.offer_framework_assembly(MEMBERS) {
        panic!("RustBCL.Members cannot be offered: {e}");
    }
    #[cfg(managed_types)]
    if let Err(e) = interp.loader.offer_framework_assembly(TYPES) {
        panic!("RustBCL.Types cannot be offered: {e}");
    }
    #[cfg(managed_extras)]
    if let Err(e) = interp.loader.offer_framework_assembly(EXTRAS) {
        panic!("RustBCL.Extras cannot be offered: {e}");
    }
    #[cfg(managed_machine)]
    if let Err(e) = interp.loader.offer_framework_assembly(MACHINE) {
        panic!("RustBCL.Machine cannot be offered: {e}");
    }
    #[cfg(managed_secure)]
    if let Err(e) = interp.loader.offer_framework_assembly(SECURE) {
        panic!("RustBCL.Secure cannot be offered: {e}");
    }
    #[cfg(managed_expressions)]
    if let Err(e) = interp.loader.offer_framework_assembly(EXPRESSIONS) {
        panic!("RustBCL.Expressions cannot be offered: {e}");
    }
    #[cfg(managed_core)]
    if let Err(e) = interp.loader.offer_framework_assembly(CORE) {
        panic!("RustBCL.Core cannot be offered: {e}");
    }
    #[cfg(managed_annotations)]
    if let Err(e) = interp.loader.offer_framework_assembly(ANNOTATIONS) {
        panic!("RustBCL.Annotations cannot be offered: {e}");
    }
    #[cfg(managed_objectmodel)]
    if let Err(e) = interp.loader.offer_framework_assembly(OBJECT_MODEL) {
        panic!("RustBCL.ObjectModel cannot be offered: {e}");
    }
    #[cfg(managed_library)]
    library::offer(interp);
    #[cfg(not(any(managed_bcl, managed_immutable, managed_io, managed_objectmodel, managed_annotations, managed_core, managed_net, managed_security, managed_drawing, managed_skia, managed_framework, managed_extras, managed_expressions, managed_reflection, managed_members, managed_types)))]
    let _ = interp;
}

/// Registers the bindings a console program needs, and no more.
///
/// `Console`, `String`, `Math`, interpolated strings and the object/runtime
/// basics — 314 bindings against [`install`]'s 826. No generic collections, no
/// LINQ, no reflection, no tasks.
///
/// This exists for boards that cannot hold the whole binding table. Registering
/// all of RustBCL costs 260,702 bytes of peak allocation and this subset costs
/// 192,045, which on a part with 192 KB of RAM is the difference between
/// running a program and not running one.
///
/// It is also what `rustnet run --bcl minimal` installs, so a program can be
/// checked against a small board's limits on a desktop, before it is flashed.
pub fn install_minimal(interp: &mut Interpreter) {
    runtime::register(interp);
    console::register(interp);
    interpolation::register(interp);
    strings::register(interp);
    spans::register(interp);
    marshal::register(interp);
    numerics::register(interp);
    // The HAL is in the minimal set on purpose: a 192 KB board is exactly
    // where a program is most likely to want a pin and least likely to want
    // LINQ. Twenty-odd bindings, and without them the small tier could read an
    // assembly but not do the one thing the board exists for.
    hal::register(interp);
    #[cfg(not(feature = "std"))]
    net::register_offline(interp);
}

/// The number of native bindings [`install`] provides.
pub fn binding_count() -> usize {
    let mut probe = Interpreter::with_host(Box::new(rustclr_core::CaptureHost::new()));
    install(&mut probe);
    probe.native_count()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn install_registers_the_methods_hello_world_needs() {
        let mut interp = Interpreter::with_host(Box::new(rustclr_core::CaptureHost::new()));
        install(&mut interp);

        for key in [
            "System.Console::WriteLine(string)",
            "System.Console::WriteLine(int)",
            "System.Object::.ctor()",
            "System.String::Concat(string,string)",
            "System.Math::Sqrt(double)",
            "System.Int32::Parse/1",
        ] {
            assert!(interp.has_native(key), "missing native binding: {key}");
        }
    }

    #[test]
    fn installing_twice_is_idempotent() {
        let mut interp = Interpreter::with_host(Box::new(rustclr_core::CaptureHost::new()));
        install(&mut interp);
        let first = interp.native_count();
        install(&mut interp);
        assert_eq!(interp.native_count(), first);
    }
}

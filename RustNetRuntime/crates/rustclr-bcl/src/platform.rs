//! Which system and which processor the program runs on: `OperatingSystem`,
//! `RuntimeInformation`, `Environment.OSVersion`.

use rustclr_core::{ExecResult, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;

pub const WINDOWS: i32 = 0;
pub const LINUX: i32 = 1;
pub const MACOS: i32 = 2;
/// A device's own system, a board, a browser: none that .NET has a name for.
pub const OWN: i32 = 3;

/// The system. `RUSTCLR_OS=own` makes a desktop answer as a device does, which
/// is how a program for one is tried out.
pub fn system() -> i32 {
    #[cfg(feature = "std")]
    {
        static SAID: std::sync::OnceLock<Option<i32>> = std::sync::OnceLock::new();
        let said = SAID.get_or_init(|| match std::env::var("RUSTCLR_OS").ok()?.as_str() {
            "windows" => Some(WINDOWS),
            "linux" => Some(LINUX),
            "macos" => Some(MACOS),
            "own" => Some(OWN),
            _ => None,
        });
        if let Some(said) = said {
            return *said;
        }
    }
    match () {
        _ if cfg!(windows) => WINDOWS,
        _ if cfg!(target_os = "linux") => LINUX,
        _ if cfg!(target_os = "macos") => MACOS,
        _ => OWN,
    }
}

/// `System.Runtime.InteropServices.Architecture`.
fn machine() -> i32 {
    match () {
        _ if cfg!(target_arch = "x86") => 0,
        _ if cfg!(target_arch = "x86_64") => 1,
        _ if cfg!(target_arch = "arm") => 2,
        _ if cfg!(target_arch = "aarch64") => 3,
        _ if cfg!(target_arch = "wasm32") => 4,
        _ if cfg!(target_arch = "riscv64") => 9,
        _ => 1,
    }
}

/// The version of the system: on Windows its real one, which it only tells
/// this function.
fn version() -> [u32; 4] {
    #[cfg(all(windows, feature = "std"))]
    if system() == WINDOWS {
        #[repr(C)]
        struct Info {
            size: u32,
            major: u32,
            minor: u32,
            build: u32,
            platform: u32,
            pack: [u16; 128],
        }
        #[link(name = "ntdll")]
        unsafe extern "system" {
            fn RtlGetVersion(info: *mut Info) -> i32;
        }
        let mut info = Info { size: core::mem::size_of::<Info>() as u32, major: 0, minor: 0, build: 0, platform: 0, pack: [0; 128] };
        // SAFETY: the structure is the one it fills, and says its size.
        if unsafe { RtlGetVersion(&mut info) } == 0 {
            return [info.major, info.minor, info.build, 0];
        }
    }
    match system() {
        WINDOWS => [10, 0, 19045, 0],
        MACOS => [14, 0, 0, 0],
        _ => [6, 0, 0, 0],
    }
}

fn is_named(name: &str) -> bool {
    match system() {
        WINDOWS => name.eq_ignore_ascii_case("windows"),
        LINUX => name.eq_ignore_ascii_case("linux"),
        MACOS => name.eq_ignore_ascii_case("macos") || name.eq_ignore_ascii_case("osx"),
        _ => cfg!(target_arch = "wasm32") && name.eq_ignore_ascii_case("browser"),
    }
}

/// Whether the version is at least what the arguments from `first` on say.
fn at_least(i: &mut Interpreter, a: &[Value], first: usize) -> ExecResult<bool> {
    let ours = version();
    for (n, own) in ours.iter().enumerate() {
        let asked = if first + n < a.len() { arg_i32(i, a, first + n)? } else { 0 };
        if *own as i64 != asked as i64 {
            return Ok(*own as i64 > asked as i64);
        }
    }
    Ok(true)
}

fn yes(is: bool) -> ExecResult<Option<Value>> {
    Ok(Some(Value::I32(is as i32)))
}

pub fn register(interp: &mut Interpreter) {
    interp.register_native("System.OperatingSystem::IsWindows()", |_, _| yes(system() == WINDOWS));
    interp.register_native("System.OperatingSystem::IsLinux()", |_, _| yes(system() == LINUX));
    interp.register_native("System.OperatingSystem::IsMacOS()", |_, _| yes(system() == MACOS));
    interp.register_native("System.OperatingSystem::IsBrowser()", |_, _| yes(is_named("browser")));
    interp.register_native("System.OperatingSystem::IsOSPlatform(string)", |i, a| {
        let name = arg_string(i, a, 0)?;
        yes(is_named(&name))
    });
    for member in ["IsOSPlatformVersionAtLeast/2", "IsOSPlatformVersionAtLeast/3", "IsOSPlatformVersionAtLeast/4", "IsOSPlatformVersionAtLeast/5"] {
        interp.register_native(format!("System.OperatingSystem::{member}"), |i, a| {
            let name = arg_string(i, a, 0)?;
            let new = at_least(i, a, 1)?;
            yes(is_named(&name) && new)
        });
    }
    for member in ["IsWindowsVersionAtLeast/1", "IsWindowsVersionAtLeast/2", "IsWindowsVersionAtLeast/3", "IsWindowsVersionAtLeast/4"] {
        interp.register_native(format!("System.OperatingSystem::{member}"), |i, a| {
            let new = at_least(i, a, 0)?;
            yes(system() == WINDOWS && new)
        });
    }
    for member in ["IsMacOSVersionAtLeast/1", "IsMacOSVersionAtLeast/2", "IsMacOSVersionAtLeast/3"] {
        interp.register_native(format!("System.OperatingSystem::{member}"), |i, a| {
            let new = at_least(i, a, 0)?;
            yes(system() == MACOS && new)
        });
    }
    for member in [
        "IsAndroid()", "IsIOS()", "IsTvOS()", "IsMacCatalyst()", "IsFreeBSD()", "IsWatchOS()", "IsWasi()",
        "IsAndroidVersionAtLeast/1", "IsAndroidVersionAtLeast/2", "IsAndroidVersionAtLeast/3", "IsAndroidVersionAtLeast/4",
        "IsIOSVersionAtLeast/1", "IsIOSVersionAtLeast/2", "IsIOSVersionAtLeast/3",
    ] {
        interp.register_native(format!("System.OperatingSystem::{member}"), |_, _| yes(false));
    }
    interp.register_native("RustBCL.Members.Known::System()", |_, _| Ok(Some(Value::I32(system()))));
    interp.register_native("RustBCL.Members.Known::Release()", |i, _| {
        let [a, b, c, d] = version();
        Ok(Some(string_value(i, &format!("{a}.{b}.{c}.{d}"))))
    });
    interp.register_native("System.Runtime.InteropServices.RuntimeInformation::System()", |_, _| Ok(Some(Value::I32(system()))));
    interp.register_native("System.Runtime.InteropServices.RuntimeInformation::Machine()", |_, _| Ok(Some(Value::I32(machine()))));
}

//! # rustclr-interop
//!
//! The Interop Bridge: P/Invoke from managed code into native libraries.
//!
//! Two guarantees shape this crate:
//!
//! * **Unsupported shapes are refused, not guessed.** Calling a C function
//!   whose signature is only known at runtime is inherently unsafe. What a
//!   declaration says is turned into registers ([`call`]) by the rules of the
//!   platform's C ABI ([`marshal`]); a type those do not cover is an error.
//! * **`unsafe` is confined here.** It appears in the platform loader and in
//!   the call itself.

pub mod call;
pub mod library;
pub mod marshal;

pub use call::{Call, Slot};
pub use library::{LoadError, NativeLibrary, Symbol};
pub use marshal::{bring_back, marshal_argument, Declared, Marshalled, Text};

use rustclr_core::metadata::TypeSig;
use rustclr_core::{ClrExceptionKind, ExecutionError, Interpreter, MethodKind, Value};
use std::cell::Cell;
use std::collections::HashMap;
use std::sync::Mutex;

/// Resolves and invokes native entry points on behalf of the runtime.
#[derive(Default)]
pub struct PInvokeBridge {
    libraries: HashMap<String, NativeLibrary>,
    /// Names that failed to load, so a repeat call fails fast.
    failed: HashMap<String, LoadError>,
    pub calls: u64,
}

impl PInvokeBridge {
    pub fn new() -> Self {
        Self::default()
    }

    /// Loads a library, caching both successes and failures.
    pub fn library(&mut self, name: &str) -> Result<&mut NativeLibrary, LoadError> {
        if let Some(e) = self.failed.get(name) {
            return Err(e.clone());
        }
        if !self.libraries.contains_key(name) {
            match NativeLibrary::open(name) {
                Ok(lib) => {
                    self.libraries.insert(name.to_string(), lib);
                }
                Err(e) => {
                    self.failed.insert(name.to_string(), e.clone());
                    return Err(e);
                }
            }
        }
        Ok(self.libraries.get_mut(name).expect("just inserted"))
    }

    pub fn loaded_count(&self) -> usize {
        self.libraries.len()
    }

    /// Resolves `library!entry_point` to an address.
    pub fn resolve(&mut self, library: &str, entry_point: &str, wide: bool) -> Result<Symbol, LoadError> {
        self.library(library)?.symbol(entry_point, wide)
    }
}

/// Makes the native methods a program declares callable, whichever assembly
/// declares them and whenever that is loaded. A host that answers one itself
/// registers it as `pinvoke:<library>!<entry>`, and goes before.
pub fn install(interp: &mut Interpreter) {
    install_errors(interp);
    interp.register_native("pinvoke:*", dispatch_pinvoke);
}

/// The libraries of the process. They stay loaded, as in .NET: a pointer or a
/// function of one may be anywhere.
static BRIDGE: Mutex<Option<PInvokeBridge>> = Mutex::new(None);

fn with_bridge<R>(f: impl FnOnce(&mut PInvokeBridge) -> R) -> R {
    f(BRIDGE.lock().unwrap_or_else(|e| e.into_inner()).get_or_insert_with(PInvokeBridge::new))
}

/// Number of libraries that are open.
pub fn loaded_library_count() -> usize {
    with_bridge(|b| b.loaded_count())
}

std::thread_local! {
    /// `Marshal.GetLastSystemError` and `GetLastPInvokeError` of this thread.
    static LAST_SYSTEM: Cell<i32> = const { Cell::new(0) };
    static LAST_INVOKE: Cell<i32> = const { Cell::new(0) };
}

/// `Marshal`'s last errors: what the system says right after a call, before
/// this runtime itself asks the system for anything.
fn install_errors(interp: &mut Interpreter) {
    const MARSHAL: &str = "System.Runtime.InteropServices.Marshal::";
    for name in ["GetLastPInvokeError/0", "GetLastWin32Error/0"] {
        interp.register_native(format!("{MARSHAL}{name}"), |_, _| Ok(Some(Value::I32(LAST_INVOKE.get()))));
    }
    interp.register_native(format!("{MARSHAL}GetLastSystemError/0"), |_, _| Ok(Some(Value::I32(LAST_SYSTEM.get()))));
    interp.register_native(format!("{MARSHAL}SetLastPInvokeError/1"), |_, a| {
        LAST_INVOKE.set(a.first().and_then(|v| v.as_i32()).unwrap_or(0));
        Ok(None)
    });
    interp.register_native(format!("{MARSHAL}SetLastSystemError/1"), |_, a| {
        LAST_SYSTEM.set(a.first().and_then(|v| v.as_i32()).unwrap_or(0));
        Ok(None)
    });
}

#[cfg(windows)]
mod system_error {
    unsafe extern "system" {
        fn GetLastError() -> u32;
        fn SetLastError(code: u32);
    }
    pub fn get() -> i32 {
        unsafe { GetLastError() as i32 }
    }
    pub fn set(code: i32) {
        unsafe { SetLastError(code as u32) }
    }
}

#[cfg(not(windows))]
mod system_error {
    unsafe extern "C" {
        #[cfg_attr(any(target_os = "macos", target_os = "ios"), link_name = "__error")]
        #[cfg_attr(not(any(target_os = "macos", target_os = "ios")), link_name = "__errno_location")]
        fn errno() -> *mut i32;
    }
    pub fn get() -> i32 {
        unsafe { *errno() }
    }
    pub fn set(code: i32) {
        unsafe { *errno() = code }
    }
}

/// The handler registered for every P/Invoke declaration.
fn dispatch_pinvoke(
    interp: &mut Interpreter,
    args: &[Value],
) -> Result<Option<Value>, ExecutionError> {
    // The runtime records which declaration is executing, so recover the
    // library and entry point from its metadata.
    let Some(method) = interp.current_native_method() else {
        return Err(ExecutionError::Unsupported(
            "P/Invoke dispatch was reached outside a native declaration".into(),
        ));
    };
    let info = interp.loader.registry.method_shared(method);
    let MethodKind::PInvoke { library, entry_point, flags, marshal } = &info.kind else {
        return Err(ExecutionError::Unsupported(
            "the dispatching method is not a P/Invoke declaration".into(),
        ));
    };

    // The library and entry point first, as .NET binds them before it looks
    // at the arguments: a missing library is DllNotFoundException whatever
    // the call passes. Code that falls back when a native library is absent
    // (`catch (DllNotFoundException)`) relies on that, and an argument this
    // bridge cannot marshal used to mask it as an "unsupported" error.
    let symbol = with_bridge(|b| {
        b.calls += 1;
        b.resolve(library, entry_point, Text::of(*flags, 0) == Text::Utf16)
    })
    .map_err(|e| match e {
        LoadError::LibraryNotFound(l) => ExecutionError::exception(ClrExceptionKind::DllNotFound, format!("Unable to load DLL '{l}'.")),
        other => ExecutionError::exception(ClrExceptionKind::EntryPointNotFound, other.to_string()),
    })?;

    rustclr_core::value::allow_native_memory();
    let declared = |n: usize, sig| {
        let marshal = marshal.get(n).copied().unwrap_or(0);
        Declared { sig, assembly: info.assembly, text: Text::of(*flags, marshal), marshal }
    };
    let mut given = Vec::with_capacity(args.len());
    for (n, a) in args.iter().enumerate() {
        let sig = info.signature.params.get(n).unwrap_or(&TypeSig::Object);
        given.push(marshal_argument(interp, &declared(n + 1, sig), a)?);
    }

    let mut on_stack = Vec::new();
    let slots: Vec<Slot> = given.iter().map(|m| m.slot).collect();
    let mut call = Call::with(symbol, &slots, &mut on_stack);
    system_error::set(LAST_SYSTEM.get());
    // SAFETY: the registers were filled from the managed signature the
    // developer declared. A wrong declaration is undefined behaviour in .NET
    // too. The buffers whose addresses were handed out are held by `args`,
    // which are roots, and by `given`.
    unsafe { call.make() };
    LAST_SYSTEM.set(system_error::get());
    if flags & 0x40 != 0 {
        LAST_INVOKE.set(LAST_SYSTEM.get());
    }

    bring_back(interp, given)?;
    // SAFETY: the declaration says what comes back.
    unsafe { marshal::result(interp, &declared(0, &info.signature.return_type), call.int_result, call.float_result) }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_missing_library_is_cached_as_a_failure() {
        let mut bridge = PInvokeBridge::new();
        assert!(bridge.library("no-such-library-abc").is_err());
        assert!(bridge.library("no-such-library-abc").is_err());
        assert_eq!(bridge.loaded_count(), 0);
    }

    #[cfg(windows)]
    #[test]
    fn a_real_native_function_can_be_called() {
        let mut bridge = PInvokeBridge::new();
        let symbol = bridge
            .resolve("kernel32.dll", "GetCurrentProcessId", false)
            .expect("kernel32 export resolves");
        let mut call = Call::with(symbol, &[], &mut Vec::new());
        unsafe { call.make() };
        assert_eq!(call.int_result as u32, std::process::id(), "P/Invoke returned the real PID");
    }
}

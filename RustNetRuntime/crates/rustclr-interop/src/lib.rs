//! # rustclr-interop
//!
//! The Interop Bridge: P/Invoke from managed code into native libraries, and
//! calls from them back into managed code.
//!
//! Two guarantees shape this crate:
//!
//! * **Unsupported shapes are refused, not guessed.** Calling a C function
//!   whose signature is only known at runtime is inherently unsafe. What a
//!   declaration says is turned into registers ([`call`]) by the rules of the
//!   platform's C ABI ([`abi`]); a type those do not cover is an error.
//! * **`unsafe` is confined here.** It appears in the platform's table of
//!   functions, in the call itself, and where native code calls back.
//!
//! It needs no `std`: a system that has libraries of its own says how to open
//! them ([`platform::set`]).

#![cfg_attr(not(feature = "std"), no_std)]

extern crate alloc;

pub mod abi;
pub mod call;
pub mod callback;
mod here;
pub mod library;
pub mod marshal;
pub mod platform;

pub use call::{Call, Slot};
pub use library::Symbol;
pub use platform::Platform;

use alloc::boxed::Box;
use alloc::collections::BTreeMap;
use alloc::format;
use alloc::string::String;
use alloc::sync::Arc;
use alloc::vec;

use marshal::{Plan, Said};
use rustclr_core::nativeform::NativeBridge;
use rustclr_core::{AssemblyId, ClrBox, ClrDelegate, ClrExceptionKind, DelegateTarget, ExecResult, ExecutionError, Interpreter, MethodId, MethodKind, Primitive, TypeId, Value};
use rustclr_gc::Handle;
use rustclr_metadata::MethodSig;

/// What a thread has worked out about the declarations it called.
#[derive(Default)]
struct Known {
    plans: BTreeMap<MethodId, Arc<Plan>>,
    functions: BTreeMap<MethodId, Symbol>,
}

const KNOWN: &str = "interop";

fn known(interp: &mut Interpreter) -> &mut Known {
    let state = interp.native_state.entry(KNOWN).or_insert_with(|| Box::new(Known::default()));
    state.downcast_mut().expect("nobody else uses this name")
}

/// Makes the native methods a program declares callable, whichever assembly
/// declares them and whenever that is loaded. A host that answers one itself
/// registers it as `pinvoke:<library>!<entry>`, and goes before.
pub fn install(interp: &mut Interpreter) {
    let Some(platform) = platform::get().filter(|_| call::AVAILABLE) else { return };
    interp.bridge = Some(NativeBridge {
        call: call_address,
        entry: |i, method| function_of_method(i, method).map(Value::NativeInt),
        function_of: function_of_delegate,
        delegate_of,
        allocate: platform.allocate,
        release: platform.release,
        resize: platform.resize,
    });
    install_errors(interp);
    install_libraries(interp);
    interp.register_native(THROUGH, call_delegate);
    interp.register_native("pinvoke:*", dispatch_pinvoke);
}

/// Number of libraries that are open.
pub fn loaded_library_count() -> usize {
    library::open_count()
}

const NO_PLATFORM: &str = "native code cannot be called here";

fn platform() -> ExecResult<&'static Platform> {
    platform::get().ok_or_else(|| ExecutionError::Unsupported(NO_PLATFORM.into()))
}

// -- calling out -------------------------------------------------------------

/// A thread that is in native code now.
pub(crate) struct Away {
    pub interp: *mut Interpreter,
    pub platform: &'static Platform,
    /// While it is there a collection does not wait for it.
    pub guard: Option<rustclr_gc::safepoint::Blocked>,
    /// What a function of the program threw while native code called it.
    pub thrown: Option<ExecutionError>,
}

/// Makes the call, and keeps the system's error for `Marshal`.
///
/// # Safety
///
/// What [`Call::make`] asks for.
pub(crate) unsafe fn call_out(interp: &mut Interpreter, platform: &Platform, call: &mut Call, keep_error: bool) -> ExecResult<()> {
    let _ = platform;
    let platform = self::platform()?;
    let mut away = Away { interp, platform, guard: None, thrown: None };
    let away: *mut Away = &mut away;
    let outer = here::set(away);
    // SAFETY: `away` lives to the end of this function, and until the guard
    // is dropped only `callback::called` uses the interpreter, which drops it
    // first.
    unsafe {
        let interp = (*away).interp;
        (platform.set_error)(here::errors().0);
        (*away).guard = Some((*interp).leave());
        call.make();
        let error = (platform.error)();
        drop((*away).guard.take());
        here::set(outer);
        let invoke = if keep_error { error } else { here::errors().1 };
        here::set_errors(error, invoke);
        match (*away).thrown.take() {
            Some(e) => Err(e),
            None => Ok(()),
        }
    }
}

/// How the method `m` is called: what its declaration says, worked out once.
fn plan_of(interp: &mut Interpreter, m: MethodId) -> ExecResult<Arc<Plan>> {
    if let Some(plan) = known(interp).plans.get(&m) {
        return Ok(plan.clone());
    }
    let registry = &interp.loader.registry;
    let info = registry.method_shared(m);
    let declaring = registry.ty(info.declaring_type);
    // What an array says about its parameters is said where it is declared.
    let own = info.token.table() == Some(rustclr_metadata::TableId::MethodDef);
    let native = interp.loader.native_declarations(info.assembly);
    let wide = match &info.kind {
        MethodKind::PInvoke { flags, .. } => wide_by(*flags),
        _ => native.is_some_and(|n| n.wide_delegates.contains(&declaring.token.row())),
    };
    let said = Said { assembly: info.assembly, method: own.then(|| info.token.row()), wide, of: &declaring.generic_args };
    let mut plan = Plan::new(interp, &info.signature, &said)?;
    if matches!(info.kind, MethodKind::PInvoke { .. }) && info.impl_flags & PRESERVE_SIG == 0 {
        plan = plan.with_checked_result()?;
    }
    let plan = Arc::new(plan);
    known(interp).plans.insert(m, plan.clone());
    Ok(plan)
}

/// `[DllImport(PreserveSig = true)]`, which is what it is unless it says no.
const PRESERVE_SIG: u16 = 0x80;

/// Whether a declaration's `CharSet` is UTF-16.
fn wide_by(flags: u16) -> bool {
    match flags & 6 {
        4 => true,
        6 => cfg!(windows),
        _ => false,
    }
}

/// The handler registered for every P/Invoke declaration.
fn dispatch_pinvoke(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let platform = platform()?;
    // The runtime records which declaration is executing, so recover the
    // library and entry point from its metadata.
    let Some(method) = interp.current_native_method() else {
        return Err(ExecutionError::Unsupported("P/Invoke dispatch was reached outside a native declaration".into()));
    };
    let info = interp.loader.registry.method_shared(method);
    let MethodKind::PInvoke { library, entry_point, flags } = &info.kind else {
        return Err(ExecutionError::Unsupported("the dispatching method is not a P/Invoke declaration".into()));
    };

    // The library and entry point first, as .NET binds them before it looks
    // at the arguments: a missing library is DllNotFoundException whatever
    // the call passes. Code that falls back when a native library is absent
    // (`catch (DllNotFoundException)`) relies on that, and an argument this
    // bridge cannot marshal used to mask it as an "unsupported" error.
    let function = match known(interp).functions.get(&method) {
        Some(function) => *function,
        None => {
            let function = bind(interp, platform, info.assembly, library, entry_point, *flags)?;
            known(interp).functions.insert(method, function);
            function
        }
    };
    let plan = plan_of(interp, method)?;
    // SAFETY: the registers were filled from the managed signature the
    // developer declared. A wrong declaration is undefined behaviour in .NET
    // too. The buffers whose addresses were handed out are held by `args`,
    // which are roots.
    unsafe { marshal::call(interp, platform, &plan, function, args, flags & 0x40 != 0) }
}

fn bind(interp: &mut Interpreter, platform: &Platform, assembly: AssemblyId, library: &str, entry_point: &str, flags: u16) -> ExecResult<Symbol> {
    let opened = match resolved_by_program(interp, assembly, library)? {
        0 => library::find(interp, platform, Some(assembly), library),
        opened => opened,
    };
    if opened == 0 {
        return Err(ExecutionError::exception(ClrExceptionKind::DllNotFound, not_found(library)));
    }
    match library::function(platform, opened, entry_point, wide_by(flags), flags & 1 != 0) {
        0 => Err(ExecutionError::exception(ClrExceptionKind::EntryPointNotFound, format!("Unable to find an entry point named '{entry_point}' in DLL '{library}'."))),
        function => Ok(function),
    }
}

fn not_found(library: &str) -> String {
    match cfg!(windows) {
        true => format!("Unable to load DLL '{library}' or one of its dependencies: The specified module could not be found. (0x8007007E)"),
        false => format!("Unable to load shared library '{library}' or one of its dependencies. {}", library::why(library).unwrap_or_default()).trim_end().into(),
    }
}

/// `calli` on an address, with the signature of the call.
fn call_address(interp: &mut Interpreter, assembly: AssemblyId, sig: &MethodSig, target: i64, args: &[Value]) -> ExecResult<Option<Value>> {
    let platform = platform()?;
    let plan = Plan::new(interp, sig, &Said { assembly, method: None, wide: false, of: &[] })?;
    // SAFETY: the program says that this is such a function.
    unsafe { marshal::call(interp, platform, &plan, target as usize, args, false) }
}

// -- functions for native code -----------------------------------------------

fn function_of_method(interp: &mut Interpreter, method: MethodId) -> ExecResult<i64> {
    callback::function(interp, Handle::NULL, method, |i| plan_of(i, method))
}

fn invoke_of(interp: &Interpreter, delegate: TypeId) -> ExecResult<MethodId> {
    let registry = &interp.loader.registry;
    let found = registry.ty(delegate).methods.iter().copied().find(|m| registry.method(*m).name == "Invoke");
    found.ok_or_else(|| marshal::refused("a delegate without an Invoke method"))
}

fn function_of_delegate(interp: &mut Interpreter, delegate: Handle) -> ExecResult<i64> {
    // One that calls native code already is that code.
    let target = interp.heap.with::<ClrDelegate, _>(delegate, |d| (d.type_id, d.targets.first().copied()));
    let Some((of, target)) = target else { return Err(marshal::refused("this delegate")) };
    if let Some(target) = target {
        if interp.loader.registry.method(target.method).qualified_name == THROUGH {
            let at = interp.heap.with::<ClrBox, _>(target.receiver, |b| b.value.as_i64()).flatten();
            return Ok(at.unwrap_or(0));
        }
    }
    let invoke = invoke_of(interp, of)?;
    callback::function(interp, delegate, invoke, |i| plan_of(i, invoke))
}

/// What a delegate made from an address calls.
const THROUGH: &str = "RustCLR.Interop::Through";

fn delegate_of(interp: &mut Interpreter, address: i64, of: TypeId) -> ExecResult<Value> {
    if address == 0 {
        return Ok(Value::Null);
    }
    if let Some(delegate) = callback::delegate_at(interp, address) {
        if interp.type_of(delegate) == Some(of) {
            return Ok(Value::Obj(delegate));
        }
    }
    let invoke = invoke_of(interp, of)?;
    let info = interp.loader.registry.method_shared(invoke);
    let method = interp.loader.intern_internal_call(of, "Through", info.signature.clone(), THROUGH.into(), info.assembly);
    let number = interp.loader.primitive_type(Primitive::IntPtr);
    let receiver = interp.box_value(number, Value::NativeInt(address));
    interp.stats.allocations += 1;
    let made = interp.heap.alloc(ClrDelegate { type_id: of, shown: TypeId::INVALID, targets: vec![DelegateTarget { receiver, method, construction: None }] });
    Ok(Value::Obj(made))
}

/// `Invoke` of such a delegate: the box with the address, and the arguments.
fn call_delegate(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let platform = platform()?;
    let method = interp.current_native_method().ok_or_else(ExecutionError::null_reference)?;
    let target = match args.first() {
        Some(Value::Obj(h)) => interp.heap.with::<ClrBox, _>(*h, |b| b.value.as_i64()).flatten().unwrap_or(0),
        Some(v) => v.as_i64().unwrap_or(0),
        None => 0,
    };
    let of = interp.loader.registry.method(method).declaring_type;
    let invoke = invoke_of(interp, of)?;
    let plan = plan_of(interp, invoke)?;
    // SAFETY: the program says that this is such a function.
    unsafe { marshal::call(interp, platform, &plan, target as usize, &args[1..], false) }
}

// -- Marshal and NativeLibrary -------------------------------------------------

/// `Marshal`'s last errors: what the system says right after a call, before
/// this runtime itself asks the system for anything.
fn install_errors(interp: &mut Interpreter) {
    const MARSHAL: &str = "System.Runtime.InteropServices.Marshal::";
    fn given(a: &[Value]) -> i32 {
        a.first().and_then(|v| v.as_i32()).unwrap_or(0)
    }
    for name in ["GetLastPInvokeError/0", "GetLastWin32Error/0"] {
        interp.register_native(format!("{MARSHAL}{name}"), |_, _| Ok(Some(Value::I32(here::errors().1))));
    }
    interp.register_native(format!("{MARSHAL}GetLastSystemError/0"), |_, _| Ok(Some(Value::I32(here::errors().0))));
    interp.register_native(format!("{MARSHAL}SetLastPInvokeError/1"), |_, a| {
        here::set_errors(here::errors().0, given(a));
        Ok(None)
    });
    interp.register_native(format!("{MARSHAL}SetLastSystemError/1"), |_, a| {
        here::set_errors(given(a), here::errors().1);
        Ok(None)
    });
}

const NATIVE_LIBRARY: &str = "System.Runtime.InteropServices.NativeLibrary";

/// Asks the program's own resolver, if it set one, for a library.
fn resolved_by_program(interp: &mut Interpreter, assembly: AssemblyId, library: &str) -> ExecResult<usize> {
    if !here::PROGRAM_RESOLVES.load(core::sync::atomic::Ordering::Relaxed) {
        return Ok(0);
    }
    let registry = &interp.loader.registry;
    let resolve = registry.find_type_by_name(NATIVE_LIBRARY).and_then(|t| registry.ty(t).methods.iter().copied().find(|m| registry.method(*m).name == "Resolve"));
    let Some(resolve) = resolve else { return Ok(0) };
    let name = Value::Obj(interp.alloc_string(library));
    let found = interp.invoke(resolve, vec![name, Value::I32(assembly.index() as i32)])?.unwrap_or(Value::Null);
    Ok(interp.in_an_integer(found).as_i64().unwrap_or(0) as usize)
}

/// The natives behind `NativeLibrary`, whose C# part is in RustBCL.
fn install_libraries(interp: &mut Interpreter) {
    fn text(i: &Interpreter, a: &[Value], n: usize) -> String {
        a.get(n).and_then(|v| v.as_handle()).and_then(|h| i.string_value(h)).unwrap_or_default()
    }
    fn number(i: &Interpreter, a: &[Value], n: usize) -> i64 {
        a.get(n).cloned().and_then(|v| i.in_an_integer(v).as_i64()).unwrap_or(0)
    }
    let mut native = |name: &str, f: rustclr_core::NativeFn| interp.register_native(format!("{NATIVE_LIBRARY}::{name}"), f);
    // Of an assembly, or a path as it is when that is -1.
    native("Open/2", |i, a| {
        let (name, from) = (text(i, a, 0), number(i, a, 1));
        let platform = platform()?;
        let library = match usize::try_from(from) {
            Ok(from) => library::find(i, platform, Some(AssemblyId(from as u32)), &name),
            Err(_) => (platform.open)(&name),
        };
        Ok(Some(Value::NativeInt(library as i64)))
    });
    native("Symbol/2", |i, a| {
        let (library, name) = (number(i, a, 0) as usize, text(i, a, 1));
        Ok(Some(Value::NativeInt((platform()?.symbol)(library, &name) as i64)))
    });
    native("Close/1", |i, a| {
        let library = number(i, a, 0) as usize;
        if library != 0 {
            (platform()?.close)(library);
        }
        Ok(None)
    });
    native("Resolves/0", |_, _| {
        here::PROGRAM_RESOLVES.store(true, core::sync::atomic::Ordering::Relaxed);
        Ok(None)
    });
    native("Missing/1", |i, a| {
        let name = text(i, a, 0);
        let message = not_found(&name);
        Ok(Some(Value::Obj(i.alloc_string(&message))))
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    use alloc::vec::Vec;

    #[cfg(any(windows, unix))]
    #[test]
    fn a_real_native_function_can_be_called() {
        let p = platform::get().expect("a platform");
        let (library, name) = if cfg!(windows) { ("kernel32.dll", "GetCurrentProcessId") } else { ("libc.so.6", "getpid") };
        let function = library::function(p, (p.open)(library), name, false, false);
        let mut stack = Vec::new();
        let mut call = Call::with(function, None, &[], &mut stack);
        unsafe { call.make() };
        assert_eq!(call.int_results[0] as u32, std::process::id(), "P/Invoke returned the real PID");
    }

    #[cfg(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "riscv64"))]
    #[test]
    fn a_function_nobody_has_answers_zero() {
        // Through the first, and the last: the way to the common part and
        // back, with the registers a caller expects untouched.
        for at in [0, callback::COUNT - 1] {
            let f: extern "C" fn(i64, f64, i64) -> i64 = unsafe { core::mem::transmute(callback::function_for_test(at)) };
            assert_eq!(f(1, 2.0, 3), 0);
        }
    }
}

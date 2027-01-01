#![cfg_attr(not(feature = "std"), no_std)]
//! # rustclr-jit
//!
//! The compilation seam between IL and native code.
//!
//! RustCLR executes IL through an interpreter today. This crate defines the
//! interface a JIT or AOT backend plugs into, and implements the analysis every
//! backend needs first: [`verify`] computes basic blocks, per-instruction stack
//! depth and the properties that decide whether a method is compilable or
//! inlinable.
//!
//! The tiering model is deliberate. [`Tier::Interpreted`] is always available;
//! a backend advertises which methods it can take by answering
//! [`Compiler::can_compile`], and the runtime falls back for the rest. That
//! means a partial backend is useful immediately rather than all-or-nothing.
//!
//! # Status
//!
//! [`X64Backend`], [`Arm64Backend`] and [`RiscVBackend`] emit machine code into
//! write-xor-execute pages. All three compile the same methods, because
//! everything above the instruction encodings is shared ([`translate`]):
//! arithmetic, arrays, objects, structs, statics, boxes, exception handling,
//! and calls -- direct, virtual and through interfaces -- between compiled
//! methods.
//!
//! An instruction they have no code for (a string built, a delegate made, a
//! call into the framework's native half) is run by the interpreter in the
//! middle of the compiled method ([`host`]). Whole methods are declined only
//! when they suspend, or use the few opcodes C# does not emit. [`JitTier`]
//! applies the machine's own backend after a method has been called enough
//! times to be worth compiling.

extern crate alloc as alloc_crate;

/// The owned types every module needs, from `std` or from `alloc`. Without
/// `std` the hash maps and sets are B-trees (every key here is a small `Ord`
/// id), as in rustclr-core.
#[allow(unused_imports)]
pub(crate) mod prelude {
    pub(crate) use alloc_crate::{
        borrow::ToOwned,
        boxed::Box,
        collections::{BTreeMap, BTreeSet},
        format,
        string::{String, ToString},
        sync::Arc,
        vec,
        vec::Vec,
    };
    #[cfg(not(feature = "std"))]
    pub(crate) use alloc_crate::collections::{BTreeMap as HashMap, BTreeSet as HashSet};
    #[cfg(feature = "std")]
    pub(crate) use std::collections::{HashMap, HashSet};
}
#[allow(unused_imports)]
use crate::prelude::*;

pub mod alloc;
pub mod code;
pub mod compile;
pub mod devirt;
pub mod dispatch;
pub mod eh;
pub mod escape;
pub mod aarch64;
pub mod codepage;
#[cfg(feature = "emulate")]
pub mod emulate;
pub mod host;
pub mod inline;
pub mod kinds;
pub mod numbers;
pub mod plan;
pub mod riscv64;
pub mod sigs;
pub mod trace;
pub mod tier;
pub mod translate;
pub mod verify;

static STACK_BUDGET: core::sync::atomic::AtomicUsize = core::sync::atomic::AtomicUsize::new(16 * 1024 * 1024);

/// How many bytes of machine stack compiled recursion may use below each entry
/// from the interpreter before it raises `StackOverflowException`. The default
/// (16 MiB) suits a desktop thread; an embedder whose threads have less stack
/// than that must lower it, or deep recursion runs off the stack instead
/// (Buitenzorg's clrhost: a 16 MiB interpreter stack, 2 MiB per worker thread).
pub fn set_stack_budget(bytes: usize) {
    STACK_BUDGET.store(bytes, core::sync::atomic::Ordering::Relaxed);
}

/// Hears of compiled code: where it starts, how many bytes it has, and the
/// method it is of.
pub type CodeListener = fn(usize, usize, &str);

static CODE_LISTENER: core::sync::atomic::AtomicUsize = core::sync::atomic::AtomicUsize::new(0);

/// Tells `listener` of every method from now on whose code is ready. A native
/// profiler sees addresses only; this is how it learns their names.
pub fn set_code_listener(listener: CodeListener) {
    CODE_LISTENER.store(listener as usize, core::sync::atomic::Ordering::Release);
}

pub(crate) fn code_listener() -> Option<CodeListener> {
    match CODE_LISTENER.load(core::sync::atomic::Ordering::Acquire) {
        0 => None,
        // SAFETY: `set_code_listener` put it there.
        f => Some(unsafe { core::mem::transmute::<usize, CodeListener>(f) }),
    }
}

pub(crate) fn stack_budget() -> usize {
    STACK_BUDGET.load(core::sync::atomic::Ordering::Relaxed)
}
pub mod x64;

pub use codepage::{CodePage, CodePageError};
pub use verify::{analyse, MethodAnalysis, VerifyError, UNRESOLVED_CALL};
pub use compile::{Arch, Jit, NativeBody};

/// The code generator for each machine. Any of them can compile on any host;
/// only the host's own, or an emulated one, can run what comes out.
pub type X64Backend = Jit<x64::X64>;
pub type Arm64Backend = Jit<aarch64::Arm64>;
pub type RiscVBackend = Jit<riscv64::RiscV64>;

/// The tier for the machine this was built for.
#[cfg(not(any(target_arch = "aarch64", target_arch = "riscv64")))]
pub type JitTier = tier::NativeCodeTier<x64::X64>;
#[cfg(target_arch = "aarch64")]
pub type JitTier = tier::NativeCodeTier<aarch64::Arm64>;
#[cfg(all(target_arch = "riscv64", target_feature = "d"))]
pub type JitTier = tier::NativeCodeTier<riscv64::RiscV64>;
#[cfg(all(target_arch = "riscv64", not(target_feature = "d")))]
pub type JitTier = tier::NativeCodeTier<riscv64::RiscV64Soft>;

use rustclr_core::{Loader, MethodId, MethodKind, TypeRegistry};

/// How a method is executed.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Tier {
    /// Executed instruction by instruction.
    Interpreted,
    /// Compiled on first call.
    Jit,
    /// Compiled ahead of time and loaded from the image.
    Aot,
}

/// The result of compiling one method.
#[derive(Debug)]
pub struct CompiledCode {
    pub method: MethodId,
    pub tier: Tier,
    /// Emitted machine code, empty for the interpreted tier.
    pub bytes: Vec<u8>,
    pub analysis: MethodAnalysis,
    /// The methods this body calls, in the order its code indexes them.
    ///
    /// The tier turns these into entry addresses before the body first runs.
    pub call_table: Vec<MethodId>,
    /// What running the code takes. `None` for the interpreted tier.
    pub native: Option<NativeBody>,
}

/// Why a method could not be compiled by a backend.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum CompileError {
    /// The method has no IL to compile.
    NoBody,
    /// The IL did not verify.
    Invalid(VerifyError),
    /// The backend does not implement something the method uses.
    Unsupported(String),
    /// A branch could not reach its target in its short form.
    TooFar,
}

impl core::fmt::Display for CompileError {
    fn fmt(&self, f: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        match self {
            Self::NoBody => write!(f, "method has no IL body"),
            Self::Invalid(e) => write!(f, "IL verification failed: {e}"),
            Self::Unsupported(what) => write!(f, "backend does not support {what}"),
            Self::TooFar => write!(f, "a branch does not reach its target"),
        }
    }
}

#[cfg(feature = "std")]
impl std::error::Error for CompileError {}

/// A code generator for the runtime.
pub trait Compiler: Send {
    fn name(&self) -> &'static str;

    fn tier(&self) -> Tier;

    /// Whether this backend can take the method. Returning `false` is normal:
    /// the runtime falls back to the interpreter.
    fn can_compile(&self, registry: &TypeRegistry, method: MethodId) -> bool;

    /// Analyses or compiles the method.
    ///
    /// The loader is needed, not just the registry: computing the stack effect
    /// of a `call` means resolving its token, and tokens are only meaningful
    /// relative to the assembly that emitted them.
    fn compile(
        &mut self,
        loader: &Loader,
        method: MethodId,
    ) -> Result<CompiledCode, CompileError>;
}

/// The always-available tier: analyse the method, then let the interpreter run
/// it. Useful on its own as a verification pass.
#[derive(Debug, Default)]
pub struct InterpreterTier {
    pub methods_analysed: usize,
}

impl InterpreterTier {
    pub fn new() -> Self {
        Self::default()
    }
}

impl Compiler for InterpreterTier {
    fn name(&self) -> &'static str {
        "interpreter"
    }

    fn tier(&self) -> Tier {
        Tier::Interpreted
    }

    fn can_compile(&self, registry: &TypeRegistry, method: MethodId) -> bool {
        matches!(registry.method(method).kind, MethodKind::Il(_))
    }

    fn compile(
        &mut self,
        loader: &Loader,
        method: MethodId,
    ) -> Result<CompiledCode, CompileError> {
        let registry = &loader.registry;
        let info = registry.method(method);
        let MethodKind::Il(body) = &info.kind else {
            return Err(CompileError::NoBody);
        };
        if info.is_runtime_async() {
            return Err(CompileError::Unsupported("a runtime-async method returns a task only the interpreter makes".into()));
        }
        let returns_value = !info.returns_void();
        let assembly = loader.assembly(info.assembly);

        let instructions =
            rustclr_core::opcode::decode_all(&body.il).map_err(|e| {
                CompileError::Unsupported(format!("undecodable IL: {e}"))
            })?;

        let analysis = analyse(
            &instructions,
            body.max_stack,
            &body.exception_clauses,
            |ins| call_stack_delta(loader, assembly, returns_value, ins),
        )
        .map_err(CompileError::Invalid)?;

        self.methods_analysed += 1;
        Ok(CompiledCode {
            method,
            tier: Tier::Interpreted,
            bytes: Vec::new(),
            analysis,
            call_table: Vec::new(),
            native: None,
        })
    }
}

/// Net stack effect of a signature-dependent instruction.
///
/// This has to be exact. An approximation makes the verifier report problems
/// that are not there — and a verifier that cries wolf is worse than none,
/// because people stop reading it.
pub(crate) fn call_stack_delta(
    loader: &Loader,
    assembly: &rustclr_core::LoadedAssembly,
    enclosing_returns_value: bool,
    ins: &rustclr_core::opcode::Instruction,
) -> i32 {
    use rustclr_core::opcode::Op;

    match ins.op {
        // `ret` pops the return value only when the *enclosing* method has one.
        Op::Ret => {
            if enclosing_returns_value {
                -1
            } else {
                0
            }
        }
        Op::Jmp => 0,
        Op::Calli => {
            let site = ins.operand.as_token().and_then(|t| loader.call_site_signature(assembly, t));
            let Some(site) = site else { return verify::UNRESOLVED_CALL };
            let returns = !matches!(site.return_type.unwrap_modifiers(), rustclr_metadata::TypeSig::Void);
            // And the pointer.
            returns as i32 - site.params.len() as i32 - site.has_this as i32 - 1
        }
        Op::Call | Op::Callvirt | Op::Newobj => {
            let Some(token) = ins.operand.as_token() else { return 0 };
            let Some(callee) = loader.resolve_method_token(assembly, token) else {
                if let Some((pops, pushes)) = loader.unresolved_call(assembly.id, token, ins.op == Op::Newobj) {
                    return pushes as i32 - pops as i32;
                }
                // Reported separately as an unresolved member. Signal it so the
                // analysis stops trusting the running depth rather than
                // inventing a stack error on top of a resolution failure.
                return verify::UNRESOLVED_CALL;
            };
            let info = loader.registry.method(callee);

            if ins.op == Op::Newobj {
                // Pops the constructor arguments but not `this`; pushes the
                // new instance.
                return 1 - info.signature.params.len() as i32;
            }

            let popped = info.arg_count() as i32;
            let pushed = if info.returns_void() { 0 } else { 1 };
            pushed - popped
        }
        _ => 0,
    }
}

/// Verifies every IL method the loader knows about, returning the failures.
///
/// This is what `rustnet verify` runs.
pub fn verify_all(loader: &Loader) -> Vec<(MethodId, CompileError)> {
    let mut tier = InterpreterTier::new();
    let mut failures = Vec::new();
    let methods: Vec<MethodId> = loader
        .registry
        .iter_methods()
        .filter(|m| matches!(m.kind, MethodKind::Il(_)))
        .map(|m| m.id)
        .collect();

    for method in methods {
        if let Err(e) = tier.compile(loader, method) {
            failures.push((method, e));
        }
    }
    failures
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_interpreter_tier_reports_itself_honestly() {
        let tier = InterpreterTier::new();
        assert_eq!(tier.tier(), Tier::Interpreted);
        assert_eq!(tier.name(), "interpreter");
    }

    #[test]
    fn compile_errors_render_usefully() {
        let e = CompileError::Invalid(VerifyError::FallsOffTheEnd);
        assert!(e.to_string().contains("verification failed"));
    }
}

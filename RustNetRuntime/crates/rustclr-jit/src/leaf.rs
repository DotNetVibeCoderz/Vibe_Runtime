//! A tier for the AArch64 and RISC-V backends.
//!
//! Those backends compile *leaf* methods -- integer arguments, locals and
//! result, no calls, no objects, no exception clauses (see
//! [`crate::translate::shape_is_compilable`]) -- into a function of one
//! pointer argument (the argument slots) returning one integer register.
//! [`LeafTier`] runs them: it counts calls, compiles a method on its
//! [`JitTier::threshold`](crate::JitTier)th call (or the first, when its body
//! loops), commits the code to an executable page and calls it. A method the
//! backend declines is remembered and costs a bit test from then on.
//!
//! The backend is the one for the machine this runs on; on any other machine
//! `for_this_machine` returns `None`. It is the x86-64 tier's
//! policy without its object model, call tables and safe points, because the
//! code it runs has none of those.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::{CodePage, Compiler};
use rustclr_core::gc::{Handle, SharedHeap};
use rustclr_core::{ExecResult, Loader, MethodId, NativeTier, Value};

struct Leaf {
    page: CodePage,
    arg_count: usize,
    returns_value: bool,
}

/// Interpret first, run hot leaf methods as machine code.
pub struct LeafTier {
    backend: Box<dyn Compiler>,
    name: &'static str,
    pub threshold: u32,
    counts: HashMap<MethodId, u32>,
    compiled: HashMap<MethodId, Leaf>,
    declined_bits: Vec<u64>,
    /// Calls that ran compiled code.
    pub native_calls: u64,
}

impl LeafTier {
    /// The tier for this machine's architecture: AArch64 or RISC-V 64;
    /// `None` elsewhere (x86-64 has [`crate::JitTier`]).
    pub fn for_this_machine(threshold: u32) -> Option<Self> {
        #[cfg(target_arch = "aarch64")]
        {
            return Some(Self::with_backend(Box::new(crate::Arm64Backend::new()), "aarch64 baseline (leaf methods)", threshold));
        }
        #[cfg(target_arch = "riscv64")]
        {
            return Some(Self::with_backend(Box::new(crate::RiscVBackend::new()), "riscv64 baseline (leaf methods)", threshold));
        }
        #[allow(unreachable_code)]
        {
            let _ = threshold;
            None
        }
    }

    pub fn with_backend(backend: Box<dyn Compiler>, name: &'static str, threshold: u32) -> Self {
        Self { backend, name, threshold, counts: HashMap::new(), compiled: HashMap::new(), declined_bits: Vec::new(), native_calls: 0 }
    }

    pub fn compiled_count(&self) -> usize {
        self.compiled.len()
    }

    fn declined(&self, m: MethodId) -> bool {
        self.declined_bits.get(m.index() / 64).is_some_and(|w| w & (1 << (m.index() % 64)) != 0)
    }

    fn decline(&mut self, m: MethodId) {
        let (word, bit) = (m.index() / 64, m.index() % 64);
        if self.declined_bits.len() <= word {
            self.declined_bits.resize(word + 1, 0);
        }
        self.declined_bits[word] |= 1 << bit;
    }

    fn loops(loader: &Loader, m: MethodId) -> bool {
        let rustclr_core::MethodKind::Il(body) = &loader.registry.method(m).kind else { return false };
        rustclr_core::opcode::decode_all(&body.il)
            .map(|ins| ins.iter().any(|i| i.operand.as_target().is_some_and(|t| t <= i.offset)))
            .unwrap_or(false)
    }

    /// Compiles `method` now. `false` = declined (it stays interpreted).
    pub fn compile_now(&mut self, loader: &Loader, method: MethodId) -> bool {
        if self.compiled.contains_key(&method) {
            return true;
        }
        if self.declined(method) || !self.backend.can_compile(&loader.registry, method) {
            self.decline(method);
            return false;
        }
        let code = match self.backend.compile(loader, method) {
            Ok(c) if !c.bytes.is_empty() && c.call_table.is_empty() && c.object_shapes.is_empty() => c,
            _ => {
                self.decline(method);
                return false;
            }
        };
        let Ok(page) = CodePage::commit(&code.bytes) else {
            self.decline(method);
            return false;
        };
        let info = loader.registry.method(method);
        self.compiled.insert(method, Leaf { page, arg_count: info.signature.params.len(), returns_value: !info.returns_void() });
        true
    }
}

impl NativeTier for LeafTier {
    fn name(&self) -> &'static str {
        self.name
    }

    fn skips(&self, method: MethodId) -> bool {
        self.declined(method)
    }

    fn stats(&self) -> (usize, usize) {
        (self.compiled.len(), self.compiled.values().map(|l| l.page.len()).sum())
    }

    fn fork(&self) -> Option<Box<dyn NativeTier>> {
        Self::for_this_machine(self.threshold).map(|t| Box::new(t) as Box<dyn NativeTier>)
    }

    fn try_execute(
        &mut self,
        loader: &Loader,
        _heap: &SharedHeap,
        method: MethodId,
        args: &[Value],
        _mutators: &rustclr_core::gc::safepoint::Mutators,
        _roots: &mut dyn FnMut() -> Vec<Handle>,
    ) -> Option<ExecResult<Option<Value>>> {
        if self.declined(method) {
            return None;
        }
        if !self.compiled.contains_key(&method) {
            let count = self.counts.entry(method).or_insert(0);
            *count += 1;
            if *count < self.threshold.max(1) && !Self::loops(loader, method) {
                return None;
            }
            if !self.compile_now(loader, method) {
                return None;
            }
        }
        let leaf = self.compiled.get(&method)?;
        if args.len() != leaf.arg_count {
            return None;
        }
        let mut slots = [0i64; 16];
        let mut heap_slots;
        let slots: &mut [i64] = if args.len() <= 16 {
            &mut slots[..args.len().max(1)]
        } else {
            heap_slots = vec![0i64; args.len()];
            &mut heap_slots
        };
        for (s, a) in slots.iter_mut().zip(args) {
            *s = crate::tier::as_i64(a)?;
        }
        // SAFETY: the backends emit exactly `extern "C" fn(*const i64) -> i64`
        // reading `arg_count` slots, and the page was made executable (and
        // its instruction cache synchronised) by `CodePage::commit`.
        let f: extern "C" fn(*const i64) -> i64 = unsafe { core::mem::transmute(leaf.page.as_ptr()) };
        let raw = f(slots.as_ptr());
        let returns_value = leaf.returns_value;
        self.native_calls += 1;
        if !returns_value {
            return Some(Ok(None));
        }
        Some(Ok(Some(crate::tier::widen(&loader.registry.method(method).signature.return_type, raw))))
    }
}

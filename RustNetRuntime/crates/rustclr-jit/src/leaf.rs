//! A tier for the AArch64 and RISC-V backends.
//!
//! Those backends compile integer methods -- integer arguments, locals and
//! result, no objects, no exception clauses, calls only to static methods of
//! the same shape, itself included (see [`shape`]) -- into
//! `fn(args, table, stack_limit) -> i64`: `args` is the argument slots plus
//! one trap slot past them, `table` holds a (code, table) pair per callee,
//! and `stack_limit` is the lowest stack address recursion may reach (past
//! it the code reports [`TRAP_STACK_OVERFLOW`]). A callee is compiled with
//! its caller; a caller whose callee the backend declines is declined too.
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

/// What the AArch64 and RISC-V backends compile: integer arguments, locals and
/// result, no objects, no exception clauses, and calls only to static methods
/// of the same shape (itself included).
pub fn shape(registry: &rustclr_core::TypeRegistry, method: MethodId) -> bool {
    let info = registry.method(method);
    let rustclr_core::MethodKind::Il(body) = &info.kind else { return false };
    if !body.exception_clauses.is_empty() || info.signature.has_this || info.is_runtime_async() {
        return false;
    }
    if !crate::translate::integer_sig(&info.signature.return_type) && !info.returns_void() {
        return false;
    }
    // An integer array is fine as a parameter or a local: compiled code gets
    // a `[data, length]` descriptor the tier made. Nothing here allocates one,
    // so a local can only ever hold an array that came in as an argument.
    let slot_ok = |t: &rustclr_metadata::TypeSig| crate::translate::integer_sig(t) || crate::translate::is_integer_array(t);
    // A `ref int` local holds an element address (`ldelema`), which stays
    // good for the call: nothing can collect while this tier's code runs.
    if !info.signature.params.iter().all(slot_ok)
        || !body.locals.iter().all(|l| slot_ok(l) || crate::translate::is_integer_byref(l))
    {
        return false;
    }
    let Ok(instructions) = rustclr_core::opcode::decode_all(&body.il) else { return false };
    instructions.iter().all(|i| {
        crate::translate::is_supported(i.op)
            || i.op == rustclr_core::opcode::Op::Call
            || i.op == rustclr_core::opcode::Op::Ldlen
            || i.op == rustclr_core::opcode::Op::Ldelema
            || crate::translate::element_of(i.op).is_some()
    })
}



/// Everything a backend needs to emit `method`: the decoded body, its
/// analysis, the walk's plan (self-calls, calls through the table, `int`
/// widths) and the callees in table order.
pub(crate) struct Prepared {
    pub instructions: Vec<rustclr_core::opcode::Instruction>,
    pub analysis: crate::MethodAnalysis,
    pub plan: crate::translate::Plan,
    pub callees: Vec<MethodId>,
    pub locals: usize,
    pub arg_count: usize,
    pub returns_value: bool,
    pub widest: usize,
}

pub(crate) fn prepare(loader: &Loader, method: MethodId) -> Result<Prepared, crate::CompileError> {
    use crate::CompileError;
    let info = loader.registry.method(method);
    let rustclr_core::MethodKind::Il(body) = &info.kind else { return Err(CompileError::NoBody) };
    if !shape(&loader.registry, method) {
        return Err(CompileError::Unsupported("this method's shape is outside the baseline backend".into()));
    }
    let instructions = rustclr_core::opcode::decode_all(&body.il).map_err(|e| CompileError::Unsupported(format!("undecodable IL: {e}")))?;
    let returns_value = !info.returns_void();
    let assembly = info.assembly;
    let analysis = crate::analyse(&instructions, body.max_stack, &body.exception_clauses, |ins| {
        crate::call_stack_delta(loader, loader.assembly(assembly), returns_value, ins)
    })
    .map_err(CompileError::Invalid)?;
    let self_calls = crate::translate::self_calls(loader, assembly, method, &instructions)
        .ok_or_else(|| CompileError::Unsupported("a call whose target does not resolve".into()))?;
    let targets = crate::translate::call_targets(loader, assembly, method, &instructions, |m| shape(&loader.registry, m))
        .ok_or_else(|| CompileError::Unsupported("a call to a method this backend cannot compile".into()))?;
    let call_returns: BTreeMap<u32, bool> = targets
        .sites
        .keys()
        .map(|offset| {
            let returns = instructions
                .iter()
                .find(|i| i.offset == *offset)
                .and_then(|i| i.operand.as_token())
                .and_then(|t| loader.resolve_method_token(loader.assembly(assembly), t))
                .map(|m| !loader.registry.method(m).returns_void())
                .unwrap_or(false);
            (*offset, returns)
        })
        .collect();
    let widths = crate::widths::infer(&instructions, &analysis, &info.signature.params, &body.locals);
    let elema_widths = crate::translate::elema_widths(loader, assembly, &instructions)
        .ok_or_else(|| CompileError::Unsupported("ldelema of an element type this tier cannot address".into()))?;
    let arg_count = info.arg_count();
    let widest = targets.widest.max(if self_calls.is_empty() { 0 } else { arg_count });
    let plan = crate::translate::Plan {
        self_calls,
        arg_count,
        returns_value,
        call_sites: targets.sites,
        nop_calls: targets.nops,
        call_returns,
        widths,
        elema_widths,
        ..Default::default()
    };
    Ok(Prepared { instructions, analysis, plan, callees: targets.table, locals: body.locals.len(), arg_count, returns_value, widest })
}

/// Trap code for compiled recursion that went past the stack limit; the
/// x86-64 tier uses the same number.
pub const TRAP_STACK_OVERFLOW: i64 = 3;

/// How much of the thread's stack compiled recursion may use below the point
/// the tier enters compiled code.
const STACK_BUDGET: usize = 256 * 1024;

struct Leaf {
    page: CodePage,
    arg_count: usize,
    returns_value: bool,
    callees: Vec<MethodId>,
    /// (code, table) per callee; filled once every callee is compiled.
    table: Box<[usize]>,
    ready: bool,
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
            Ok(c) if !c.bytes.is_empty() && c.object_shapes.is_empty() => c,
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
        let callees = code.call_table;
        let table = vec![0usize; 2 * callees.len()].into_boxed_slice();
        self.compiled.insert(
            method,
            Leaf { page, arg_count: info.signature.params.len(), returns_value: !info.returns_void(), callees: callees.clone(), table, ready: false },
        );
        // Its callees too: a call from compiled code cannot fall back to the
        // interpreter. One already being compiled (a cycle) is in `compiled`.
        for callee in callees {
            if !self.compile_now(loader, callee) {
                self.compiled.remove(&method);
                self.decline(method);
                return false;
            }
        }
        true
    }

    /// Fills the call tables of `method` and of everything it can reach.
    /// `false` when something it calls is not compiled after all.
    fn make_ready(&mut self, method: MethodId) -> bool {
        let mut pending = vec![method];
        let mut seen = BTreeSet::new();
        while let Some(m) = pending.pop() {
            if !seen.insert(m) {
                continue;
            }
            let Some(leaf) = self.compiled.get(&m) else { return false };
            if leaf.ready {
                continue;
            }
            let callees = leaf.callees.clone();
            let mut entries = Vec::with_capacity(2 * callees.len());
            for c in &callees {
                let Some(target) = self.compiled.get(c) else { return false };
                entries.push(target.page.as_ptr() as usize);
                entries.push(target.table.as_ptr() as usize);
                pending.push(*c);
            }
            let leaf = self.compiled.get_mut(&m).expect("present");
            leaf.table.copy_from_slice(&entries);
        }
        for m in seen {
            if let Some(leaf) = self.compiled.get_mut(&m) {
                leaf.ready = true;
            }
        }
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
        heap: &SharedHeap,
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
        if !self.compiled.get(&method)?.ready && !self.make_ready(method) {
            self.compiled.remove(&method);
            self.decline(method);
            return None;
        }
        let leaf = self.compiled.get(&method)?;
        if args.len() != leaf.arg_count {
            return None;
        }
        // The arguments, then the trap slot.
        let mut slots = [0i64; 17];
        let mut heap_slots;
        let slots: &mut [i64] = if args.len() < 17 {
            &mut slots[..args.len() + 1]
        } else {
            heap_slots = vec![0i64; args.len() + 1];
            &mut heap_slots
        };
        // An array argument becomes a descriptor, kept alive past the call.
        // Nothing can collect while compiled code runs here -- this tier has
        // no safe points, so a collection waits for the call to return -- so
        // the storage stays where the descriptor says.
        let mut descriptors: Vec<[i64; 2]> = Vec::new();
        for a in args {
            if let rustclr_core::Value::Obj(handle) = a {
                descriptors.push(crate::tier::int_array_descriptor(heap, *handle)?);
            }
        }
        let mut next = 0;
        for (s, a) in slots.iter_mut().zip(args) {
            *s = match a {
                rustclr_core::Value::Obj(_) => {
                    next += 1;
                    descriptors[next - 1].as_ptr() as i64
                }
                _ => crate::tier::as_i64(a)?,
            };
        }
        let here = 0u8;
        let limit = (&here as *const u8 as usize).saturating_sub(STACK_BUDGET);
        // SAFETY: the backends emit exactly
        // `extern "C" fn(*mut i64, *const usize, usize) -> i64`, reading
        // `arg_count` slots and writing at most the trap slot after them; the
        // table was filled by `make_ready` with the code and tables of
        // compiled methods, which stay alive as long as this tier; the pages
        // were made executable (and their instruction caches synchronised)
        // by `CodePage::commit`.
        let f: extern "C" fn(*mut i64, *const usize, usize) -> i64 = unsafe { core::mem::transmute(leaf.page.as_ptr()) };
        let raw = f(slots.as_mut_ptr(), leaf.table.as_ptr(), limit);
        match slots[leaf.arg_count] {
            0 => {}
            1 => {
                return Some(Err(rustclr_core::ExecutionError::exception(
                    rustclr_core::ClrExceptionKind::IndexOutOfRange,
                    "Index was outside the bounds of the array.",
                )))
            }
            crate::translate::TRAP_DIVIDE_BY_ZERO => return Some(Err(crate::tier::divide_by_zero())),
            crate::translate::TRAP_OVERFLOW => return Some(Err(crate::tier::arithmetic_overflow())),
            TRAP_STACK_OVERFLOW => {
                return Some(Err(rustclr_core::ExecutionError::exception(
                    rustclr_core::ClrExceptionKind::StackOverflow,
                    "Compiled recursion exceeded the depth this runtime allows.",
                )))
            }
            other => {
                return Some(Err(rustclr_core::ExecutionError::exception(
                    rustclr_core::ClrExceptionKind::InvalidOperation,
                    format!("compiled code raised an unrecognised trap ({other})"),
                )))
            }
        }
        let returns_value = leaf.returns_value;
        self.native_calls += 1;
        if !returns_value {
            return Some(Ok(None));
        }
        Some(Ok(Some(crate::tier::widen(&loader.registry.method(method).signature.return_type, raw))))
    }
}

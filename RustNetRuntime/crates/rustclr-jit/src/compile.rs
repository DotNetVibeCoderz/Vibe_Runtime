//! From a method to machine code, for whichever machine.
//!
//! The passes, in order: decode, inline small callees, retire objects that
//! never escape, verify the stack, look up what the metadata instructions mean
//! ([`crate::plan`]), work out what every stack slot holds ([`crate::kinds`]),
//! and walk the result once ([`crate::translate`]). Any of them may decline,
//! with a reason; the method is then interpreted, which is always correct.
//!
//! Some of what they find out changes what an earlier one should have done: a
//! variable whose address the interpreter needs has to live where the
//! interpreter can reach it, and a callee it has to run part of cannot be
//! inlined. Then the passes run again, knowing that.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::alloc::{Site, Tables, KIND_REF};
use crate::dispatch::{Assumption, Hierarchy};
use crate::eh::{self, Landing, Regions};
use crate::host::{Callout, Host};
use crate::inline::Origin;
use crate::kinds::{self, arg_index, local_index, Body, Kinds, Stop, Variables, K};
use crate::plan::{self, Context, Shared};
use crate::sigs::{Bound, Types, OPAQUE};
use crate::translate::{self, Backend, Plan};
use crate::verify::{analyse_from, MethodAnalysis};
use crate::{CompileError, CompiledCode, Compiler, Tier};
use core::cell::UnsafeCell;
use core::marker::PhantomData;
use rustclr_core::opcode::{decode_all, Instruction, Op};
use rustclr_core::{Loader, MethodId, MethodKind, TypeId, TypeKind, TypeRegistry, Value};
use rustclr_metadata::{Token, TypeSig};

/// A machine this crate generates code for.
pub trait Arch: Backend + 'static {
    const NAME: &'static str;

    /// Whether this process can execute what the backend emits.
    fn runnable() -> bool;

    /// The stack compiled code entered from here would run on: about where it
    /// is now, and the lowest address it may reach. `None` for the one this
    /// function itself is running on.
    fn own_stack() -> Option<(i64, i64)> {
        None
    }

    /// Runs compiled code at `entry` on an argument array.
    ///
    /// # Safety
    ///
    /// `entry` must be code this backend emitted, and `words` the array its
    /// method expects: the arguments and [`translate::TAIL`] words of context.
    unsafe fn run(entry: *const u8, words: *mut i64) -> i64;
}

/// What the tier has to know about a compiled method besides its bytes.
#[derive(Debug)]
pub struct NativeBody {
    /// Its arguments, `this` first, and result, resolved. If it is entered in a
    /// loop, its locals follow the arguments; one that nothing will read there,
    /// or that stays where it is, is [`OPAQUE`].
    pub args: Vec<TypeSig>,
    pub ret: TypeSig,
    /// The dispatch tables the code names by address.
    pub sites: Vec<Box<Site>>,
    /// Likewise what it has the interpreter do, and its landing pads.
    pub callouts: Vec<Box<Callout>>,
    pub pads: Vec<Box<Landing>>,
    /// The calls in its code: where each returns to, and its position.
    pub returns: Vec<(u32, u32)>,
    /// The string literals it has met, by handle.
    pub cells: Box<[i64]>,
    /// How the frame the interpreter lends it is made.
    pub host: Arc<Host>,
    /// Whether only the tier can enter it: an argument or the result is a value
    /// compiled code cannot pass.
    pub entry_only: bool,
    /// Types whose static constructors run before it does.
    pub inits: Vec<TypeId>,
    /// The callees that have to be compiled before it runs.
    pub must: BTreeSet<MethodId>,
    /// What it takes for granted about virtual calls.
    pub assumptions: Vec<Assumption>,
    /// Whether it may read or write a field of a heap object, or a static.
    pub touches_fields: bool,
    /// Roughly how often it executes an instruction itself, and how often it
    /// has the interpreter do something.
    pub work: (u64, u64),
    /// What it leaves to the interpreter: where, and why.
    pub given: Vec<(u32, String)>,
}

/// Compiles methods to machine code for `A`.
pub struct Jit<A> {
    /// Splice small callees into their callers. On by default: without it a
    /// property access costs a call. Off is for telling an inliner bug from a
    /// code generator bug.
    pub inline: bool,
    /// Turn the fields of an object that never escapes into locals.
    pub scalarise: bool,
    /// Resolve virtual calls against the loaded types; off, the interpreter
    /// makes them.
    pub devirtualise: bool,
    pub methods_compiled: usize,
    pub bytes_emitted: usize,
    /// How many objects stopped existing.
    pub objects_scalarised: usize,
    /// Also read by the helpers, which compiled code calls while nobody holds a
    /// borrow of this.
    tables: Box<UnsafeCell<Tables>>,
    pub(crate) hierarchy: Hierarchy,
    /// Methods compiled code cannot call.
    pub(crate) refused: HashSet<MethodId>,
    /// Methods not to splice into others.
    apart: HashSet<MethodId>,
    arch: PhantomData<fn() -> A>,
}

impl<A: Arch> Default for Jit<A> {
    fn default() -> Self {
        Self::new()
    }
}

impl<A: Arch> Jit<A> {
    pub fn new() -> Self {
        Self {
            inline: true,
            scalarise: true,
            devirtualise: true,
            methods_compiled: 0,
            bytes_emitted: 0,
            objects_scalarised: 0,
            tables: Box::new(UnsafeCell::new(Tables::default())),
            hierarchy: Hierarchy::default(),
            refused: HashSet::new(),
            apart: HashSet::new(),
            arch: PhantomData,
        }
    }

    /// Where the tables are, for as long as this exists.
    pub(crate) fn tables(&self) -> *mut Tables {
        self.tables.get()
    }
}

/// Why a method has to be compiled again, or not at all.
enum Again {
    /// This callee has something in it only the interpreter can run.
    Apart(MethodId),
    /// Compiled code cannot call the method, so neither can the method itself.
    Alone,
    /// The generic arithmetic called here works on what only the interpreter
    /// understands; anywhere, for all that is known, when it is not said where.
    Called(Option<u32>),
    Never(CompileError),
}

impl From<String> for Again {
    fn from(why: String) -> Self {
        Again::Never(CompileError::Unsupported(why))
    }
}

impl<A: Arch> Compiler for Jit<A> {
    fn name(&self) -> &'static str {
        A::NAME
    }

    fn tier(&self) -> Tier {
        Tier::Jit
    }

    /// The questions that need no decoding. [`Self::compile`] has the last word.
    fn can_compile(&self, registry: &TypeRegistry, method: MethodId) -> bool {
        let info = registry.method(method);
        A::runnable() && matches!(info.kind, MethodKind::Il(_)) && !info.is_runtime_async()
    }

    fn compile(&mut self, loader: &Loader, method: MethodId) -> Result<CompiledCode, CompileError> {
        self.compile_at(loader, method, None)
    }
}

impl<A: Arch> Jit<A> {
    /// Compiles `method` to be entered at `entry`, the first instruction of a
    /// loop, with the arguments and locals it has there; or from its start.
    pub fn compile_at(
        &mut self,
        loader: &Loader,
        method: MethodId,
        entry: Option<u32>,
    ) -> Result<CompiledCode, CompileError> {
        let mut alone = false;
        let mut kept = crate::numbers::Kept::default();
        loop {
            match self.attempt(loader, method, entry, alone, &kept) {
                Ok(code) => {
                    self.methods_compiled += 1;
                    self.bytes_emitted += code.bytes.len();
                    return Ok(code);
                }
                Err(Again::Never(e)) => return Err(e),
                Err(Again::Alone) => alone = true,
                Err(Again::Called(Some(at))) => {
                    kept.calls.insert(at);
                }
                Err(Again::Called(None)) => kept.all = true,
                Err(Again::Apart(callee)) => {
                    self.apart.insert(callee);
                }
            }
        }
    }

    fn attempt(
        &mut self,
        loader: &Loader,
        method: MethodId,
        entry: Option<u32>,
        alone: bool,
        kept: &crate::numbers::Kept,
    ) -> Result<CompiledCode, Again> {
        let info = loader.registry.method(method);
        let MethodKind::Il(body) = &info.kind else {
            return Err(Again::Never(CompileError::NoBody));
        };
        if info.is_runtime_async() {
            return Err("a runtime-async method, which returns a task only the interpreter makes".to_string().into());
        }
        let assembly = loader.assembly(info.assembly);
        let mut instructions = decode_all(&body.il).map_err(|e| format!("undecodable IL: {e}"))?;
        let mut numbers = BTreeMap::new();
        if let Some(lowered) = crate::numbers::lower(loader, method, &instructions, kept) {
            instructions = lowered.instructions;
            numbers = lowered.calls;
        }

        // SAFETY: compiled code is not running a helper, or this would not be
        // running, and nobody else keeps a reference.
        let tables = unsafe { &mut *self.tables.get() };
        let own = Bound { owner: &[], method: &info.generic_args };
        let args = tables.types.args(loader, info);
        let ret = tables.types.ret(loader, info);
        let mut locals: Vec<TypeSig> =
            body.locals.iter().map(|sig| tables.types.resolve_in(loader, info.assembly, sig, own)).collect();
        let own_locals = locals.len();
        let mut inits: Vec<TypeId> = Vec::new();
        let mut origins: Option<Vec<Origin>> = None;
        let mut trail = None;
        let mut moved: Option<HashMap<u32, u32>> = None;

        if self.inline {
            let spliced = crate::inline::inline_calls(loader, method, &instructions, &mut tables.types, &self.apart);
            if let Some(inlined) = spliced {
                instructions = inlined.instructions;
                locals.extend(inlined.extra_locals);
                inits = inlined.inits;
                origins = Some(inlined.origins);
                trail = Some((inlined.placed, inlined.places));
                moved = Some(inlined.moved);
            }
        }
        let clauses = eh::clauses(loader, assembly, &body.exception_clauses, |at| match &moved {
            Some(moved) => moved.get(&at).copied(),
            None => Some(at),
        })?;
        let entry = match (entry, &moved) {
            (Some(at), Some(moved)) => {
                Some(*moved.get(&at).ok_or_else(|| "a loop that is not where it was".to_string())?)
            }
            (at, _) => at,
        };
        // After inlining, which can turn an object handed to a callee into one
        // that never leaves the method. Those of a loop under way exist.
        let mut retired = 0;
        if self.scalarise && clauses.is_empty() && entry.is_none() {
            let flat = crate::escape::scalarise(loader, method, &instructions, locals.len(), &mut tables.types);
            if let Some(flat) = flat {
                instructions = flat.instructions;
                locals.extend(flat.extra_locals);
                retired = flat.objects;
            }
        }

        // Splicing deepens the stack past what the header declares; the frame
        // is sized from what this measures.
        let depth = body.max_stack.saturating_add(64);
        let analysis = analyse_from(entry.unwrap_or(0), &instructions, depth, &eh::for_analysis(&clauses), |ins| {
            crate::call_stack_delta(loader, assembly, ret != TypeSig::Void, ins)
        })
        .map_err(|e| Again::Never(CompileError::Invalid(e)))?;

        let origin = |at: u32| match &origins {
            Some(all) => all[at as usize],
            None => Origin::Own(at),
        };
        let bound = |at: u32| matches!(origin(at), Origin::Spliced(_));

        let mut shared = Shared {
            types: &mut tables.types,
            classes: &mut tables.classes,
            hierarchy: &mut self.hierarchy,
            refused: &self.refused,
            devirtualise: self.devirtualise,
        };
        let context = Context { bound: &bound, alone, whole: entry.is_none() };
        let planned = plan::plan(loader, method, &instructions, &analysis, &mut shared, &context)?;

        // What `!0` is in a static method of a generic type, or a method of a
        // generic struct, is up to the call site, and only the tier hears it.
        let owner = loader.registry.ty(info.declaring_type);
        let generic = owner.generic_param_count != 0 || !owner.generic_args.is_empty();
        let told_by_call_site = generic && (!info.signature.has_this || owner.kind == TypeKind::ValueType);

        let mut variables = Variables { args, locals, ..Default::default() };
        // What a filter sees has to be where the interpreter runs it.
        let filtered = clauses.iter().any(|c| c.filter.is_some());
        for ins in &instructions {
            let asks = |c: &eh::Clause| c.filter.is_some_and(|from| (from..c.handler.0).contains(&ins.offset));
            if clauses.iter().any(asks) {
                variables.hosted_args.extend(arg_index(ins));
                variables.hosted_locals.extend(local_index(ins));
            }
        }
        let mut live = BTreeSet::new();
        if let Some(entry) = entry {
            live = live_at(entry, &instructions, &clauses, own_locals);
            // The interpreter's pointers lead into its frame, where compiled
            // code cannot follow them, and so do the variables stay that they
            // may point at.
            let pointer = |n: &usize| match &variables.locals[*n] {
                TypeSig::ByRef(_) => true,
                sig => *sig == OPAQUE,
            };
            if live.iter().any(pointer) {
                variables.hosted_locals.extend(live.iter().filter(|n| matches!(variables.locals[**n], TypeSig::ByRef(_))));
                for ins in &instructions {
                    if matches!(ins.op, Op::Ldloca | Op::LdlocaS) {
                        variables.hosted_locals.extend(local_index(ins).filter(|n| *n < own_locals));
                    } else if matches!(ins.op, Op::Ldarga | Op::LdargaS) {
                        variables.hosted_args.extend(arg_index(ins));
                    }
                }
            }
        }
        let handlers = eh::entries(&clauses);
        let (kinds, hosted, entry_only) = loop {
            let found = kinds::infer(&Body {
                instructions: &instructions,
                analysis: &analysis,
                variables: &variables,
                ret: &ret,
                effects: &planned.effects,
                handlers: &handlers,
                bound: &bound,
            });
            match found {
                Ok(kinds) => {
                    let called = |at: &u32| match origin(*at) {
                        Origin::Own(at) => numbers.get(&at).copied(),
                        Origin::Spliced(_) => None,
                    };
                    if let Some(at) = kinds.given.keys().find_map(called) {
                        return Err(Again::Called(Some(at)));
                    }
                    let hosted = filtered
                        || entry.is_some()
                        || ret == OPAQUE
                        || variables.args.contains(&OPAQUE)
                        || !kinds.given.is_empty()
                        || reached(&instructions, &analysis).any(|ins| {
                            arg_index(ins).is_some_and(|n| variables.is_hosted(true, n))
                                || local_index(ins).is_some_and(|n| variables.is_hosted(false, n))
                        });
                    let entry_only = ret == OPAQUE
                        || entry.is_some()
                        || hosted && told_by_call_site
                        || variables.args.iter().enumerate().any(|(n, sig)| match sig {
                            TypeSig::ByRef(_) => variables.hosted_args.contains(&n),
                            sig => *sig == OPAQUE,
                        });
                    // Compiled code gets a copy behind a reference, and the
                    // interpreter the reference itself. One call cannot have
                    // both: they may lead to the same place.
                    let copied: Vec<usize> = match entry_only {
                        true => (0..variables.args.len())
                            .filter(|n| matches!(variables.args[*n], TypeSig::ByRef(_)))
                            .filter(|n| !variables.hosted_args.contains(n))
                            .collect(),
                        false => Vec::new(),
                    };
                    if copied.is_empty() {
                        break (kinds, hosted, entry_only);
                    }
                    variables.hosted_args.extend(copied);
                }
                Err(Stop::Expose(src)) => {
                    if !variables.expose(src) {
                        return Err("a pointer the interpreter needs and cannot follow".to_string().into());
                    }
                }
                Err(Stop::Bound(at, why)) => {
                    return Err(match origin(at) {
                        Origin::Spliced(callee) => Again::Apart(callee),
                        Origin::Own(_) => why.into(),
                    })
                }
                // Every slot only ever becomes something wider, so this ends.
                Err(Stop::Settle(at, depth, k)) => {
                    variables.settled.insert((at, depth), k);
                }
                Err(Stop::Decline(_)) if !numbers.is_empty() => return Err(Again::Called(None)),
                Err(Stop::Decline(why)) => return Err(why.into()),
            }
        };
        if entry_only && planned.recurses {
            return Err(Again::Alone);
        }

        let safepoints = translate::safepoints(
            &instructions,
            &analysis,
            planned.allocates || !kinds.given.is_empty(),
            planned.widest.is_some(),
        )
        .ok_or_else(|| "a loop entered with values on the evaluation stack".to_string())?;

        let types = &tables.types;
        let host = Arc::new(Host {
            method,
            args: variables
                .args
                .iter()
                .enumerate()
                .map(|(n, sig)| match sig {
                    // The type arguments of a generic class are its object's.
                    TypeSig::Object if n == 0 && generic && info.signature.has_this => Some(KIND_REF),
                    sig => variables.hosted_args.contains(&n).then(|| crate::alloc::kind_of(sig)).flatten(),
                })
                .collect(),
            added: variables.locals[own_locals..].iter().map(|sig| zero(types, sig)).collect(),
            homes: variables.locals.len(),
            depth: analysis.max_stack_observed as usize + 1,
            places: Default::default(),
        });
        let regions = Regions::new(clauses, &instructions, |at| analysis.depth_at.contains_key(&at));
        let pads: Vec<Box<Landing>> =
            regions.pads.iter().map(|pad| Box::new(Landing { pad: pad.clone(), host: Arc::clone(&host) })).collect();
        let mut cells = vec![0i64; planned.literals.len()].into_boxed_slice();
        let plan = Plan {
            instructions: &instructions,
            analysis: &analysis,
            kinds: &kinds,
            actions: &planned.actions,
            safepoints: &safepoints,
            variables: &variables,
            ret: &ret,
            words: &|sig| types.struct_words(sig),
            widest: planned.widest,
            sites: &planned.sites,
            regions: &regions,
            pads: &pads,
            host: &host,
            hosted,
            entry_only,
            entry: entry.map(|at| (at, own_locals)),
            live: &live,
            origin: &|at| match origin(at) {
                Origin::Own(offset) => offset,
                Origin::Spliced(_) => unreachable!("`kinds` gives none of these to the interpreter"),
            },
            trail: trail.as_ref(),
            spliced: &bound,
            named: &planned.named,
            constrained: &planned.constrained,
            assembly: info.assembly.0 as i64,
            literals: &planned.literals,
            cells: cells.as_mut_ptr(),
        };
        // A method is only as long as it has to be for its branches to need
        // the long form, and few are.
        let emitted = match translate::translate::<A>(&plan, false) {
            Err(CompileError::TooFar) => translate::translate::<A>(&plan, true),
            other => other,
        }
        .map_err(Again::Never)?;

        if trail.is_some() {
            host.places.set(emitted.places);
        }

        // Of a loop under way, only what it does from here on matters.
        let within = entry.map_or((0, u32::MAX), |at| {
            let back = instructions.iter().filter(|i| kinds::targets(i).contains(&at)).map(|i| i.offset);
            (at, back.max().unwrap_or(at))
        });
        let work = work(&instructions, &analysis, &kinds, &variables, within);
        let given = kinds
            .given
            .iter()
            .map(|(at, g)| {
                let offset = if let Origin::Own(offset) = origin(*at) { offset } else { *at };
                (offset, g.why.clone())
            })
            .collect();
        inits.extend(planned.inits);
        inits.sort_unstable();
        inits.dedup();
        self.objects_scalarised += retired;
        let mut args = variables.args.clone();
        if entry.is_some() {
            args.extend((0..own_locals).map(|n| match live.contains(&n) && !variables.is_hosted(false, n) {
                true => variables.locals[n].clone(),
                false => OPAQUE,
            }));
        }
        Ok(CompiledCode {
            method,
            tier: Tier::Jit,
            bytes: emitted.bytes,
            native: Some(NativeBody {
                args,
                ret,
                sites: planned.sites,
                callouts: emitted.callouts,
                pads,
                returns: emitted.returns,
                cells,
                host,
                entry_only,
                inits,
                must: planned.must,
                assumptions: planned.assumptions,
                // Whoever else runs may do anything.
                touches_fields: planned.touches_fields || !kinds.given.is_empty() || !planned.table.is_empty(),
                work,
                given,
            }),
            analysis,
            call_table: planned.table,
        })
    }
}

fn reached<'a>(
    instructions: &'a [Instruction],
    analysis: &'a MethodAnalysis,
) -> impl Iterator<Item = &'a Instruction> {
    instructions.iter().filter(|i| analysis.depth_at.contains_key(&i.offset))
}

/// What a variable of this type starts out as in a hosted frame.
fn zero(types: &Types, sig: &TypeSig) -> Value {
    match sig {
        TypeSig::ValueType(Token(layout)) => {
            types.rebuild(*layout, &vec![0; types.layouts[*layout as usize].words])
        }
        TypeSig::ByRef(_) => Value::Null,
        sig => crate::tier::widen(sig, 0),
    }
}

/// The first `count` locals whose value at `entry` something may still look at.
fn live_at(entry: u32, instructions: &[Instruction], clauses: &[eh::Clause], count: usize) -> BTreeSet<usize> {
    let index: HashMap<u32, usize> = instructions.iter().enumerate().map(|(i, ins)| (ins.offset, i)).collect();
    // A handler can be got to from anywhere in its block.
    let starts: Vec<u32> = core::iter::once(entry)
        .chain(clauses.iter().flat_map(|c| [Some(c.handler.0), c.filter]).flatten())
        .collect();
    let mut live = BTreeSet::new();
    let mentioned: BTreeSet<usize> = instructions.iter().filter_map(local_index).filter(|n| *n < count).collect();
    for n in mentioned {
        let mut seen = vec![false; instructions.len()];
        let mut next: Vec<usize> = starts.iter().filter_map(|at| index.get(at).copied()).collect();
        while let Some(i) = next.pop() {
            if core::mem::replace(&mut seen[i], true) {
                continue;
            }
            let ins = &instructions[i];
            if local_index(ins) == Some(n) {
                if matches!(ins.op, Op::Stloc | Op::StlocS | Op::Stloc0 | Op::Stloc1 | Op::Stloc2 | Op::Stloc3) {
                    continue;
                }
                live.insert(n);
                break;
            }
            next.extend(kinds::targets(ins).iter().filter_map(|at| index.get(at).copied()));
            if !matches!(ins.op, Op::Br | Op::BrS | Op::Leave | Op::LeaveS | Op::Ret | Op::Throw | Op::Rethrow)
                && i + 1 < instructions.len()
            {
                next.push(i + 1);
            }
        }
    }
    live
}

/// How the work of a method divides: what it does itself and what it has the
/// interpreter do. An instruction in a loop counts for eight outside it, per
/// loop.
fn work(
    instructions: &[Instruction],
    analysis: &MethodAnalysis,
    kinds: &Kinds,
    variables: &Variables,
    (first, last): (u32, u32),
) -> (u64, u64) {
    let mut loops: Vec<(u32, u32)> = Vec::new();
    for ins in instructions {
        loops.extend(kinds::targets(ins).into_iter().filter(|t| *t <= ins.offset).map(|t| (t, ins.offset)));
    }
    let (mut own, mut asked) = (0u64, 0u64);
    for ins in reached(instructions, analysis).filter(|i| (first..=last).contains(&i.offset)) {
        let depth = loops.iter().filter(|(from, to)| (*from..=*to).contains(&ins.offset)).count();
        let weight = 1u64 << (3 * depth.min(8));
        let hosted = arg_index(ins).is_some_and(|n| variables.is_hosted(true, n))
            || local_index(ins).is_some_and(|n| variables.is_hosted(false, n))
            || kinds.given.contains_key(&ins.offset)
            || kinds.top.get(&ins.offset) == Some(&K::Opaque);
        *(if hosted { &mut asked } else { &mut own }) += weight;
    }
    (own, asked)
}

//! Inlining: a call to a small method becomes the method.
//!
//! A call between compiled methods costs an argument array, a table lookup and
//! two trips through a prologue. For `int Scale(int x) => x * 3`, or a property
//! that returns a field, that is many times the work the method does, and C#
//! is written out of such methods.
//!
//! # Branch-free callees, and a full renumber
//!
//! Only callees containing **no branches** are spliced, so nothing inside the
//! inlined body needs its targets fixed up. That is a real restriction — a
//! helper with an `if` in it is not inlined — but it buys a transformation
//! whose correctness is easy to see, which for a compiler is worth more than
//! reach.
//!
//! The *caller's* offsets do have to move, because splicing changes the length
//! of everything after the call site. Rather than compute new byte offsets,
//! the whole stream is renumbered one instruction per offset: instruction `i`
//! sits at offset `i` with length 1. Branch targets are then remapped through
//! a table from each surviving caller instruction's old offset to its new
//! index. This works because every consumer downstream — the stack-depth
//! analysis, the label map, the branch fixups — treats offsets purely as
//! identifiers, never as byte positions.
//!
//! An earlier attempt gave spliced instructions offsets in a high range instead
//! and left the caller's alone. It was wrong: the depth analysis reaches an
//! instruction's successor as `offset + length`, so the splice boundary broke
//! the chain and the depth map came back sparse, which the translator then read
//! as a depth of zero.
//!
//! # Arguments become locals
//!
//! At the call site the arguments are already on the evaluation stack, in
//! order. They are popped into fresh locals — last argument first, since the
//! stack yields them in reverse — and the callee's `ldarg.N` is rewritten to
//! read the local that received argument `N`. The callee's own locals are
//! remapped to fresh ones above those, and its trailing `ret` is dropped: the
//! value it would have returned is simply left on the stack, which is where the
//! caller expects it.
//!
//! # What an instance method owes its caller
//!
//! `callvirt` on null throws before the method runs. A property getter throws
//! the same exception a moment later, reading its field, and nobody can tell
//! the difference — provided nothing else happened in between. So an instance
//! method is spliced only when the first thing it does that could be observed
//! is to touch a field of `this`.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::sigs::{Bound, Types, OPAQUE};
use crate::trace::{Place, NOWHERE};
use rustclr_core::opcode::{decode_all, Instruction, Op, Operand};
use rustclr_core::{AssemblyId, CctorState, Loader, MethodId, MethodKind, TypeId, TypeKind};
use rustclr_metadata::TypeSig;

/// The result of inlining: a rewritten instruction stream and the locals it
/// needs beyond the caller's own.
pub struct Inlined {
    pub instructions: Vec<Instruction>,
    /// Local slots appended for inlined arguments and bodies, resolved.
    pub extra_locals: Vec<TypeSig>,
    /// The types whose methods were spliced in, which have static constructors
    /// a call would have run.
    pub inits: Vec<TypeId>,
    /// How many call sites were replaced.
    pub sites: usize,
    /// Where each instruction came from, in order.
    pub origins: Vec<Origin>,
    /// The same in full: a place for each, in `places`.
    pub placed: Vec<u32>,
    pub places: Vec<Place>,
    /// Where the instruction at each of the caller's offsets went.
    pub moved: HashMap<u32, u32>,
}

/// Where an instruction came from.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Origin {
    /// The method itself, at this offset.
    Own(u32),
    /// A call of this method, which it replaced.
    Spliced(MethodId),
}

/// How many times a *callee* may itself be flattened before it is spliced.
///
/// Zero is the original inliner: a caller whose callees are leaves. That is not
/// how code is written — a helper is built out of smaller helpers — and with
/// zero the caller of such a helper pays for every call in it, which is what
/// made the `inlined` benchmark 3.6× .NET. Three is enough for the ordinary
/// shapes and bounds the recursion for a method that calls itself; the size
/// budgets below stop it paying for depth with code.
const MAX_INLINE_DEPTH: u32 = 3;

/// Instructions a *flattened* callee may reach before it is refused.
///
/// A leaf keeps the tighter `is_inline_candidate` budget it always had. This
/// is the allowance for a callee that had to have its own calls spliced in
/// first, which legitimately produces a longer body — trading size for the
/// call, which is the whole point — but not without limit.
const MAX_FLATTENED_INSTRUCTIONS: usize = 96;

/// Instructions a caller may reach once everything has been spliced into it.
///
/// Each individual splice is bounded above, but a caller with many call sites
/// multiplies that bound. This is the ceiling on the result, so a method cannot
/// quietly compile to something enormous: past it the splicing is abandoned and
/// the method is compiled — or declined — as it was written.
const MAX_INLINED_CALLER_INSTRUCTIONS: usize = 4096;

/// Rewrites `instructions`, splicing in every call this can safely inline.
///
/// Returns `None` when nothing was inlined, so a caller can keep the original
/// stream rather than paying for a copy. `apart` are the methods not to splice:
/// those with an instruction only the interpreter can run, which it can only do
/// in a frame of their own.
pub fn inline_calls(
    loader: &Loader,
    caller: MethodId,
    instructions: &[Instruction],
    types: &mut Types,
    apart: &HashSet<MethodId>,
) -> Option<Inlined> {
    inline_within(loader, caller, instructions, types, apart, MAX_INLINE_DEPTH)
}

fn inline_within(
    loader: &Loader,
    caller: MethodId,
    instructions: &[Instruction],
    types: &mut Types,
    apart: &HashSet<MethodId>,
    fuel: u32,
) -> Option<Inlined> {
    let info = loader.registry.method(caller);
    let MethodKind::Il(body) = &info.kind else { return None };
    let assembly = loader.assembly(info.assembly);

    let mut out: Vec<Instruction> = Vec::with_capacity(instructions.len());
    // `from[i]` is the old offset of the caller instruction that produced
    // `out[i]`, or `None` for an instruction spliced in from a callee. Only
    // the former can be a branch target.
    let mut from: Vec<Option<u32>> = Vec::with_capacity(instructions.len());
    let mut extra_locals: Vec<TypeSig> = Vec::new();
    let mut inits: Vec<TypeId> = Vec::new();
    let mut sites = 0;
    let mut origins: Vec<Origin> = Vec::with_capacity(instructions.len());
    let mut placed: Vec<u32> = Vec::with_capacity(instructions.len());
    let mut places: Vec<Place> = Vec::with_capacity(instructions.len());
    // The type a `constrained.` prefix names says how to make the call after it.
    let mut constrained = false;

    for ins in instructions {
        let plain = !core::mem::replace(&mut constrained, ins.op == Op::Constrained);
        let inlinable = if plain && matches!(ins.op, Op::Call | Op::Callvirt) {
            ins.operand
                .as_token()
                .filter(|t| !loader.is_open(info.assembly, *t))
                .and_then(|t| loader.resolve_method_token(assembly, t))
                .filter(|target| !apart.contains(target))
                .and_then(|target| {
                    Some((target, candidate(loader, target, info.assembly, ins.op, types, apart, fuel)?))
                })
        } else {
            None
        };

        let here = places.len() as u32;
        places.push(Place { method: caller, offset: ins.offset, caller: NOWHERE });
        let Some((target, callee)) = inlinable else {
            placed.push(here);
            from.push(Some(ins.offset));
            origins.push(Origin::Own(ins.offset));
            out.push(ins.clone());
            continue;
        };

        // Fresh locals: one per argument, then one per local the callee has.
        let arg_base = body.locals.len() + extra_locals.len();
        let local_base = arg_base + callee.args.len();
        let arg_count = callee.args.len();
        extra_locals.extend(callee.args);
        extra_locals.extend(callee.locals);
        inits.extend(callee.inits);

        // A branch may target the call itself, so the first instruction that
        // replaces it inherits its offset for the remap table.
        let mut provenance = Some(ins.offset);

        // Where its own places go, if methods were spliced into it.
        let within = places.len() as u32;
        if let Some((_, all)) = &callee.trail {
            places.extend(all.iter().map(|p| Place {
                caller: if p.caller == NOWHERE { here } else { within + p.caller },
                ..*p
            }));
        }

        // The stack yields the arguments in reverse, so store the last first.
        for index in (0..arg_count).rev() {
            placed.push(here);
            from.push(provenance.take());
            out.push(spliced(Op::Stloc, Operand::Var((arg_base + index) as u32)));
        }

        for body_ins in &callee.body {
            // The trailing `ret` is dropped: whatever it would have returned is
            // already on the stack, which is where the caller wants it.
            if body_ins.op == Op::Ret {
                continue;
            }
            let (op, operand) = remap(body_ins, arg_base, local_base);
            placed.push(match &callee.trail {
                Some((placed, _)) => within + placed.get(body_ins.offset as usize).copied().unwrap_or(0),
                None => {
                    places.push(Place { method: target, offset: body_ins.offset, caller: here });
                    places.len() as u32 - 1
                }
            });
            from.push(provenance.take());
            out.push(spliced(op, operand));
        }

        // A callee of no arguments whose body is a bare `ret` splices to
        // nothing at all, which would strand a branch that targeted the call.
        if let Some(offset) = provenance {
            from.push(Some(offset));
            placed.push(here);
            out.push(spliced(Op::Nop, Operand::None));
        }
        origins.resize(out.len(), Origin::Spliced(target));
        sites += 1;
    }

    if sites == 0 || out.len() > MAX_INLINED_CALLER_INSTRUCTIONS {
        return None;
    }

    let moved = renumber(&mut out, &from, instructions);
    Some(Inlined { instructions: out, extra_locals, inits, sites, origins, placed, places, moved })
}

/// Renumbers the stream one instruction per offset and remaps branch targets.
///
/// Offsets stop meaning byte positions here. Nothing downstream depends on
/// their being byte positions — they are identifiers for `depth_at`, for the
/// label map and for branch fixups — but they must stay dense and ordered,
/// because the depth analysis walks to a successor as `offset + length`.
/// Answers where each old offset went.
fn renumber(out: &mut [Instruction], from: &[Option<u32>], original: &[Instruction]) -> HashMap<u32, u32> {
    let mut map: HashMap<u32, u32> = HashMap::new();
    for (index, old) in from.iter().enumerate() {
        if let Some(old) = old {
            // `entry` rather than `insert`: the first output instruction for a
            // given old offset is the one a branch should land on.
            map.entry(*old).or_insert(index as u32);
        }
    }
    // A `leave` or a forward branch may target the byte just past the last
    // instruction, which is the method's end rather than any instruction.
    let old_end = original.last().map_or(0, |i| i.next_offset());
    map.insert(old_end, out.len() as u32);

    for (index, ins) in out.iter_mut().enumerate() {
        ins.offset = index as u32;
        ins.length = 1;
        match &mut ins.operand {
            Operand::Target(t) => {
                if let Some(&new) = map.get(t) {
                    *t = new;
                }
            }
            Operand::Targets(ts) => {
                for t in ts.iter_mut() {
                    if let Some(&new) = map.get(t) {
                        *t = new;
                    }
                }
            }
            _ => {}
        }
    }
    map
}

/// Builds a spliced instruction. Its offset is assigned by [`renumber`].
fn spliced(op: Op, operand: Operand) -> Instruction {
    Instruction { offset: 0, length: 1, op, operand }
}

/// A callee that may be spliced, decoded and checked.
struct Candidate {
    body: Vec<Instruction>,
    args: Vec<TypeSig>,
    locals: Vec<TypeSig>,
    inits: Vec<TypeId>,
    /// [`Inlined::placed`] and [`Inlined::places`], if something was spliced
    /// into it.
    trail: Option<(Vec<u32>, Vec<Place>)>,
}

/// Whether a method can be inlined here, and its body if so.
fn candidate(
    loader: &Loader,
    method: MethodId,
    into: AssemblyId,
    call: Op,
    types: &mut Types,
    apart: &HashSet<MethodId>,
    fuel: u32,
) -> Option<Candidate> {
    let info = loader.registry.method(method);
    let MethodKind::Il(body) = &info.kind else { return None };
    // Splicing a runtime-async body would hand the caller its raw result
    // where the caller expects a task.
    if info.is_runtime_async() || !body.exception_clauses.is_empty() {
        return None;
    }
    if call == Op::Callvirt && crate::dispatch::is_overridable(loader, method) {
        return None;
    }
    // Which construction's static constructor would run is not something the
    // shared body knows.
    let owner = loader.registry.ty(info.declaring_type);
    if owner.cctor.is_some() && (owner.generic_param_count != 0 || !owner.generic_args.is_empty()) {
        return None;
    }

    // Judged before it is decoded in full: most callees are too big, and this
    // question is asked at every call site.
    if body.il.len() > 32 && fuel == 0 {
        return None;
    }
    let mut instructions = decode_all(&body.il).ok()?;
    if let Some(lowered) = crate::numbers::lower(loader, method, &instructions, &Default::default()) {
        instructions = lowered.instructions;
    }
    let bound = Bound { owner: &[], method: &info.generic_args };
    let args = types.args(loader, info);
    let mut locals: Vec<TypeSig> = body.locals.iter().map(|l| types.resolve_in(loader, info.assembly, l, bound)).collect();
    if args.iter().chain(&locals).any(|a| *a == OPAQUE) || types.ret(loader, info) == OPAQUE {
        return None;
    }
    // A call would have run the static constructor first.
    let mut inits: Vec<TypeId> = Vec::new();
    match owner.cctor_state {
        _ if owner.cctor.is_none() => {}
        CctorState::Done | CctorState::Running => {}
        CctorState::NotRun if owner.before_field_init => inits.push(info.declaring_type),
        _ => return None,
    }

    // A callee built out of smaller callees is flattened before it is judged.
    // Without this the inliner is one level deep, and a helper that calls two
    // other helpers — the ordinary way arithmetic gets factored — is called.
    let mut trail = None;
    let has_calls = instructions.iter().any(|i| matches!(i.op, Op::Call | Op::Callvirt));
    if has_calls {
        if fuel == 0 || instructions.len() > MAX_FLATTENED_INSTRUCTIONS {
            return None;
        }
        let flattened = inline_within(loader, method, &instructions, types, apart, fuel - 1)?;
        if flattened.instructions.len() > MAX_FLATTENED_INSTRUCTIONS {
            return None;
        }
        locals.extend(flattened.extra_locals);
        inits.extend(flattened.inits);
        instructions = flattened.instructions;
        trail = Some((flattened.placed, flattened.places));
    } else if body.il.len() > 32 {
        // A flattened body is bounded above; a leaf keeps the budget of
        // [`crate::MethodAnalysis::is_inline_candidate`].
        return None;
    }

    // Branch-free, so nothing inside needs its offsets renumbered and nothing
    // outside can name an instruction within it -- and one `ret`, at the end,
    // or dropping it would change the control flow rather than just the frame.
    let (last, rest) = instructions.split_last()?;
    if last.op != Op::Ret || !rest.iter().all(|i| splices(i, info.assembly == into)) {
        return None;
    }
    if info.signature.has_this
        && loader.registry.ty(info.declaring_type).kind != TypeKind::ValueType
        && call == Op::Callvirt
        && !touches_this_first(&instructions)
    {
        return None;
    }
    let body = zero_locals_read_first(instructions, &locals)?;
    Some(Candidate { body, args, locals, inits, trail })
}

/// Whether an instruction means the same in the caller's stream, once its
/// arguments and locals are renumbered. A token only does in the assembly that
/// wrote it.
fn splices(ins: &Instruction, same_assembly: bool) -> bool {
    use Op::*;
    match ins.op {
        Ldfld | Ldflda | Stfld | Ldsfld | Stsfld | Newobj | Newarr | Ldelema | Initobj | Ldobj | Stobj | Isinst
        | Castclass => same_assembly,
        // Calls that survived flattening, and everything the backend has no
        // code for: the caller would be declined for the callee's sake.
        op => !is_branch(op) && op != Ret && ins.operand.as_token().is_none() && !matches!(op, Throw | Rethrow | Tail | Constrained | Volatile),
    }
}

/// Whether the first thing a body does that a caller could notice is to touch a
/// field of `this`, which throws on null exactly as the call would have.
fn touches_this_first(instructions: &[Instruction]) -> bool {
    use Op::*;
    // For each stack slot, whether it is `this`.
    let mut stack: Vec<bool> = Vec::new();
    for ins in instructions {
        match ins.op {
            Nop => {}
            Ldarg0 => stack.push(true),
            Ldarg1 | Ldarg2 | Ldarg3 | LdargS | Ldarg | LdcI4M1 | LdcI40 | LdcI41 | LdcI42 | LdcI43 | LdcI44
            | LdcI45 | LdcI46 | LdcI47 | LdcI48 | LdcI4S | LdcI4 | LdcI8 | LdcR8 | Ldnull => stack.push(false),
            // Arithmetic that cannot fault. The result is never `this`.
            Add | Sub | Mul | And | Or | Xor | Shl | Shr | ShrUn | Ceq | Cgt | CgtUn | Clt | CltUn => {
                stack.pop();
                stack.pop();
                stack.push(false);
            }
            ConvI1 | ConvI2 | ConvI4 | ConvI8 | ConvU1 | ConvU2 | ConvU4 | ConvU8 | ConvR8 | Neg | Not => {}
            Ldfld => return stack.last() == Some(&true),
            Stfld => return stack.len() >= 2 && stack[stack.len() - 2],
            _ => return false,
        }
    }
    false
}

/// Makes a body independent of what its locals held before.
///
/// Every local of a method starts at zero, and the caller's prologue zeroes the
/// ones added for an inlined body -- once, where the body may run many times.
/// C# never reads a local it has not assigned, but other compilers do, so a
/// local whose first access is a read is cleared at the top of the body.
fn zero_locals_read_first(instructions: Vec<Instruction>, locals: &[TypeSig]) -> Option<Vec<Instruction>> {
    let mut seen: BTreeSet<usize> = BTreeSet::new();
    let mut clears = Vec::new();
    for ins in &instructions {
        let Some(n) = crate::kinds::local_index(ins) else { continue };
        if !seen.insert(n) {
            continue;
        }
        if matches!(ins.op, Op::Stloc0 | Op::Stloc1 | Op::Stloc2 | Op::Stloc3 | Op::StlocS | Op::Stloc) {
            continue;
        }
        let zero = match locals.get(n)? {
            TypeSig::I8 | TypeSig::U8 => spliced(Op::LdcI8, Operand::I64(0)),
            TypeSig::R4 | TypeSig::R8 => spliced(Op::LdcR8, Operand::F64(0.0)),
            TypeSig::Object | TypeSig::SzArray(_) => spliced(Op::Ldnull, Operand::None),
            // A struct is cleared through its address, by a token this has no
            // way to write -- unless that is what the body is about to do.
            TypeSig::ValueType(_) => continue_if_cleared(&instructions, ins)?,
            _ => spliced(Op::LdcI40, Operand::None),
        };
        if zero.op != Op::Nop {
            clears.push(zero);
            clears.push(spliced(Op::Stloc, Operand::Var(n as u32)));
        }
    }
    clears.extend(instructions);
    Some(clears)
}

/// A no-op when the instruction after a struct's `ldloca` writes all of it.
fn continue_if_cleared(instructions: &[Instruction], at: &Instruction) -> Option<Instruction> {
    let next = instructions.iter().skip_while(|i| i.offset != at.offset).nth(1)?;
    let whole = matches!(at.op, Op::LdlocaS | Op::Ldloca) && next.op == Op::Initobj;
    whole.then(|| spliced(Op::Nop, Operand::None))
}

fn is_branch(op: Op) -> bool {
    use Op::*;
    matches!(
        op,
        Br | BrS
            | Brtrue
            | BrtrueS
            | Brfalse
            | BrfalseS
            | Beq
            | BeqS
            | BneUn
            | BneUnS
            | Bge
            | BgeS
            | Bgt
            | BgtS
            | Ble
            | BleS
            | Blt
            | BltS
            | BgeUn
            | BgeUnS
            | BgtUn
            | BgtUnS
            | BleUn
            | BleUnS
            | BltUn
            | BltUnS
            | Switch
            | Leave
            | LeaveS
    )
}

/// Rewrites one callee instruction into the caller's local numbering.
fn remap(ins: &Instruction, arg_base: usize, local_base: usize) -> (Op, Operand) {
    use Op::*;
    let (n, address, store) = match (crate::kinds::arg_index(ins), crate::kinds::local_index(ins)) {
        (Some(n), _) => {
            (arg_base + n, matches!(ins.op, LdargaS | Ldarga), matches!(ins.op, StargS | Starg))
        }
        (_, Some(n)) => (
            local_base + n,
            matches!(ins.op, LdlocaS | Ldloca),
            matches!(ins.op, Stloc0 | Stloc1 | Stloc2 | Stloc3 | StlocS | Stloc),
        ),
        _ => return (ins.op, ins.operand.clone()),
    };
    let op = if address {
        Ldloca
    } else if store {
        Stloc
    } else {
        Ldloc
    };
    (op, Operand::Var(n as u32))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn at(offset: u32, length: u32, op: Op, operand: Operand) -> Instruction {
        Instruction { offset, length, op, operand }
    }

    #[test]
    fn renumbering_keeps_offsets_dense_and_contiguous() {
        // The depth analysis reaches a successor as `offset + length`, so a gap
        // anywhere in the stream silently truncates the walk.
        let original = vec![at(0, 1, Op::LdcI40, Operand::None), at(1, 5, Op::Ret, Operand::None)];
        let mut out = vec![
            spliced(Op::LdcI40, Operand::None),
            spliced(Op::Nop, Operand::None),
            spliced(Op::Ret, Operand::None),
        ];
        renumber(&mut out, &[Some(0), None, Some(1)], &original);
        for (i, ins) in out.iter().enumerate() {
            assert_eq!(ins.offset, i as u32);
            assert_eq!(ins.next_offset(), i as u32 + 1);
        }
    }

    #[test]
    fn a_branch_over_a_splice_still_lands_on_its_target() {
        // Caller: `br 4; ...; ret@4`. Splicing an extra instruction before the
        // target moves it, and the branch has to move with it.
        let original = vec![
            at(0, 2, Op::BrS, Operand::Target(4)),
            at(2, 1, Op::LdcI40, Operand::None),
            at(4, 1, Op::Ret, Operand::None),
        ];
        let mut out = vec![
            at(0, 2, Op::BrS, Operand::Target(4)),
            at(2, 1, Op::LdcI40, Operand::None),
            spliced(Op::Nop, Operand::None),
            at(4, 1, Op::Ret, Operand::None),
        ];
        renumber(&mut out, &[Some(0), Some(2), None, Some(4)], &original);
        assert_eq!(out[0].operand, Operand::Target(3), "the branch must follow its target");
    }

    #[test]
    fn a_branch_to_the_end_of_the_method_is_remapped_too() {
        // Targeting one past the last instruction is legal and means "fall out
        // of the method"; it is not the offset of any instruction.
        let original = vec![at(0, 2, Op::BrS, Operand::Target(3)), at(2, 1, Op::Ret, Operand::None)];
        let mut out = vec![
            at(0, 2, Op::BrS, Operand::Target(3)),
            spliced(Op::Nop, Operand::None),
            at(2, 1, Op::Ret, Operand::None),
        ];
        renumber(&mut out, &[Some(0), None, Some(2)], &original);
        assert_eq!(out[0].operand, Operand::Target(3), "end-of-method is the new length");
    }

    #[test]
    fn branches_are_recognised_so_they_are_never_spliced() {
        assert!(is_branch(Op::BrS));
        assert!(is_branch(Op::BltS));
        assert!(is_branch(Op::Switch));
        assert!(!is_branch(Op::Add));
        assert!(!is_branch(Op::Ret));
    }

    #[test]
    fn arguments_and_locals_are_remapped_to_distinct_slots() {
        let ins = Instruction { offset: 0, length: 1, op: Op::Ldarg1, operand: Operand::None };
        assert_eq!(remap(&ins, 4, 9), (Op::Ldloc, Operand::Var(5)));

        let ins = Instruction { offset: 0, length: 1, op: Op::Stloc2, operand: Operand::None };
        assert_eq!(remap(&ins, 4, 9), (Op::Stloc, Operand::Var(11)));

        // Anything else passes through untouched.
        let ins = Instruction { offset: 0, length: 1, op: Op::Mul, operand: Operand::None };
        assert_eq!(remap(&ins, 4, 9), (Op::Mul, Operand::None));
    }

    fn body(il: &[u8]) -> Vec<Instruction> {
        decode_all(il).unwrap()
    }

    #[test]
    fn only_a_body_that_faults_on_null_by_itself_stands_in_for_the_null_check() {
        // ldarg.0; ldfld; ret -- a getter
        assert!(touches_this_first(&body(&[0x02, 0x7B, 1, 0, 0, 4, 0x2A])));
        // ldarg.0; ldarg.1; ldc.i4.1; add; stfld; ret -- a setter
        assert!(touches_this_first(&body(&[0x02, 0x03, 0x17, 0x58, 0x7D, 1, 0, 0, 4, 0x2A])));
        // ldc.i4.3; ret -- would answer for null
        assert!(!touches_this_first(&body(&[0x19, 0x2A])));
        // ldarg.1; ldfld; ret -- faults, but on another object
        assert!(!touches_this_first(&body(&[0x03, 0x7B, 1, 0, 0, 4, 0x2A])));
        // ldc.i4.1; stsfld; ldarg.0; ldfld; ret -- after something visible
        assert!(!touches_this_first(&body(&[0x17, 0x80, 1, 0, 0, 4, 0x02, 0x7B, 1, 0, 0, 4, 0x2A])));
    }

    #[test]
    fn a_local_read_before_it_is_written_is_cleared_each_time() {
        // ldloc.0; ldc.i4.1; add; stloc.0; ldloc.0; ret
        let read_first = zero_locals_read_first(body(&[0x06, 0x17, 0x58, 0x0A, 0x06, 0x2A]), &[TypeSig::I4]).unwrap();
        assert_eq!((read_first[0].op, read_first[1].op), (Op::LdcI40, Op::Stloc));
        // ldc.i4.1; stloc.0; ldloc.0; ret
        let written_first = zero_locals_read_first(body(&[0x17, 0x0A, 0x06, 0x2A]), &[TypeSig::I4]).unwrap();
        assert_eq!(written_first[0].op, Op::LdcI41);
    }
}

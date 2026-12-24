//! The architecture-independent half of code generation.
//!
//! Three machines encode very different bytes, but they all do the same *walk*:
//! IL is a stack machine, the verifier already knows the evaluation-stack depth
//! at every instruction, so each stack slot has a statically known home and
//! every opcode becomes "read these slots, compute, write that slot".
//!
//! So a [`Backend`] here is a small thing: moves, arithmetic, branches, and two
//! ways to call. Everything built out of those -- bounds checks, field access,
//! allocation, calls between compiled methods, safe points, struct copies -- is
//! written once, below. That is what lets the x86-64 backend, which every test
//! machine can run, prove the translation the other two use, and it is why a
//! construct is never compiled on one machine and declined on another.
//!
//! # The calling convention
//!
//! A compiled method takes one pointer, to an array of 64-bit words: its
//! arguments, then [`TAIL`] words of context at the offsets below. One incoming
//! parameter means the same shape under every platform's convention. The result
//! comes back in the platform's result register, except a struct, which goes to
//! the area the caller names.
//!
//! What a slot holds is described in [`crate::sigs`].
//!
//! # The frame
//!
//! Offsets are from the frame's lowest address, so a struct's words ascend as
//! they do everywhere else. From the bottom:
//!
//! ```text
//!   what the platform wants free below a call
//!   outgoing arguments and context
//!   this frame's record, linking it to its caller's
//!   where a safe point puts the callee-saved registers
//!   the hosted frame's number, and two words for every exception clause
//!   struct values produced by instructions
//!   struct locals
//!   scratch, scalar locals, spilled stack slots
//!   pinned registers the caller wants back
//!   the backend's own saved registers
//! ```

#[allow(unused_imports)]
use crate::prelude::*;
use crate::alloc::{self, FrameRecord, Site};
use crate::code::{Code, Label};
use crate::eh::{self, Handles, Landing, Regions};
use crate::host::{self, Callout, Host, Loc, Work};
use crate::kinds::{self, arg_index, local_index, Given, Kinds, Variables, K};
use crate::trace::{self, Place as Spot, NOWHERE, SOMEWHERE};
use crate::verify::MethodAnalysis;
use crate::CompileError;
use rustclr_core::opcode::{Instruction, Op, Operand};
use rustclr_metadata::{Token, TypeSig};

pub type Reg = u8;

/// Context words after the arguments: the sink, the caller's frame record,
/// the call table, and where a struct result goes.
pub const TAIL: usize = 4;
pub const TAIL_SINK: usize = 0;
pub const TAIL_PARENT: usize = 1;
pub const TAIL_TABLE: usize = 2;
pub const TAIL_RESULT: usize = 3;

/// Scratch words in the frame, for operands on their way into a call. The last
/// two are the backend's, for floating point it has no unit for.
const SCRATCH: usize = 4;

/// The largest frame, in bytes. Every machine here can address this much from
/// the stack pointer, and it stays well inside the margin the stack check
/// leaves below its limit.
const MAX_FRAME: i32 = 16 * 1024;

/// A two-operand integer operation.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum BinOp {
    Add,
    Sub,
    Mul,
    Div,
    Rem,
    And,
    Or,
    Xor,
    Shl,
    /// Arithmetic right shift.
    Shr,
    /// Logical right shift.
    ShrUn,
    /// Unsigned 64-bit division. The walk zero-extends `uint` operands first
    /// and narrows the result back, so a backend only ever divides 64 bits.
    DivUn,
    RemUn,
}

/// The width and extension of a memory access. A `uint` is read as
/// [`Elem::I4`]: compiled code keeps every 32-bit value sign-extended.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Elem {
    I1,
    U1,
    I2,
    U2,
    I4,
    I8,
}

impl Elem {
    /// Bytes per element.
    pub fn width(self) -> u8 {
        match self {
            Elem::I1 | Elem::U1 => 1,
            Elem::I2 | Elem::U2 => 2,
            Elem::I4 => 4,
            Elem::I8 => 8,
        }
    }

    /// How a slot of this resolved type reads back after something wrote it
    /// through a pointer, which only touches the bytes the type has.
    pub fn of(sig: &TypeSig) -> Elem {
        match sig {
            TypeSig::Boolean | TypeSig::U1 => Elem::U1,
            TypeSig::I1 => Elem::I1,
            TypeSig::Char | TypeSig::U2 => Elem::U2,
            TypeSig::I2 => Elem::I2,
            TypeSig::I4 | TypeSig::U4 => Elem::I4,
            _ => Elem::I8,
        }
    }
}

/// A one-operand integer operation.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum UnOp {
    Neg,
    Not,
    /// Truncate to 32 bits and sign-extend back, which is what `conv.i4` means
    /// for the evaluation stack.
    SignExtend32,
}

/// A comparison.
///
/// The unsigned forms do double duty on doubles, as they do in IL: `clt.un` is
/// "less, or unordered", where `clt` is false for a NaN.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Cond {
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    Below,
    BelowOrEqual,
    Above,
    AboveOrEqual,
}

/// The natives compiled code does itself; see [`Action::Pure`].
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Pure {
    /// The first operand if it compares so to the second, or else that.
    Pick(Cond),
    /// Of an `int`, or of a `long`.
    Abs { int: bool },
    AbsFloat,
    Length,
    Char,
}

/// What an address is relative to.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Base {
    /// The frame's lowest address.
    Frame,
    /// The argument array.
    Args,
    Reg(Reg),
}

/// An argument to a runtime helper.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Arg {
    Imm(i64),
    /// The word at a frame offset.
    Frame(i32),
    /// The address of a frame offset.
    Address(i32),
    /// The word at an index of the argument array.
    Incoming(usize),
}

/// Between a `float` and the double compiled code keeps it as.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Width {
    /// The double nearest a `float`.
    Round,
    /// The bits of a `float` to a double.
    Widen,
    /// Back to the bits of one.
    Narrow,
}

/// What a machine must be able to do.
///
/// Registers are the backend's own numbers; the walk only passes back what the
/// constants here gave it. A temporary survives everything except a call and
/// the operations that say otherwise.
pub trait Backend: Sized {
    /// Scratch registers. Division and remainder may clobber the third.
    const TEMPS: [Reg; 5];
    /// Callee-saved registers for the shallowest evaluation-stack slots.
    const CACHED: &'static [Reg];
    /// Callee-saved registers for a method's busiest locals and arguments.
    const PINS: &'static [Reg];
    /// Where a call leaves its result.
    const RESULT: Reg;
    /// Words at the top of the frame for registers [`Self::prologue`] saves
    /// itself: the argument pointer, the return address, [`Self::CACHED`].
    const SAVED: usize;
    /// Words the platform wants free at the bottom of the frame at a call.
    const CALL_AREA: usize;
    /// Where the address a frame returns to is, from the frame's top.
    const LINK: i32;

    /// `long` asks for conditional branches that reach the whole method, on a
    /// machine whose short ones do not.
    fn new(frame: Frame, long: bool) -> Self;
    fn frame(&self) -> &Frame;
    fn code(&mut self) -> &mut Code;
    fn finish(self) -> Result<Vec<u8>, CompileError>;

    /// Makes the frame, saves the registers the body uses, and takes the
    /// argument pointer.
    fn prologue(&mut self);
    /// Undoes [`Self::prologue`] and returns what is in [`Self::RESULT`].
    fn epilogue(&mut self);

    fn mov(&mut self, dst: Reg, src: Reg);
    fn imm(&mut self, dst: Reg, value: i64);
    fn load(&mut self, dst: Reg, base: Base, offset: i32, elem: Elem);
    fn store(&mut self, base: Base, offset: i32, src: Reg, elem: Elem);
    /// `dst = base + offset`.
    fn address(&mut self, dst: Reg, base: Base, offset: i32);
    /// `dst = [data + index * width]`, extended.
    fn element_load(&mut self, dst: Reg, data: Reg, index: Reg, elem: Elem);
    fn element_store(&mut self, data: Reg, index: Reg, src: Reg, elem: Elem);
    /// `dst = data + index * width`.
    fn element_address(&mut self, dst: Reg, data: Reg, index: Reg, width: u8);

    fn binop(&mut self, op: BinOp, dst: Reg, lhs: Reg, rhs: Reg);
    fn unop(&mut self, op: UnOp, dst: Reg, src: Reg);
    /// `dst = lhs <cond> rhs`, as 0 or 1.
    fn compare(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg);

    fn jump(&mut self, to: Label);
    fn jump_if(&mut self, cond: Cond, lhs: Reg, rhs: Reg, to: Label);
    fn jump_zero(&mut self, src: Reg, non_zero: bool, to: Label);
    /// Jumps when the stack pointer is below `limit`.
    fn jump_if_stack_below(&mut self, limit: Reg, to: Label);

    // Doubles travel as bit patterns in general-purpose registers.
    fn float_binop(&mut self, op: BinOp, dst: Reg, lhs: Reg, rhs: Reg);
    fn float_compare(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg);
    fn float_jump_if(&mut self, cond: Cond, lhs: Reg, rhs: Reg, to: Label);
    fn int_to_float(&mut self, dst: Reg, src: Reg);
    fn float_width(&mut self, how: Width, dst: Reg, src: Reg);
    /// Truncating and saturating, NaN as zero; to 64 bits when `wide`.
    fn float_to_int(&mut self, dst: Reg, src: Reg, wide: bool);

    /// Calls a runtime helper, leaving its answer in [`Self::RESULT`].
    fn call_helper(&mut self, helper: usize, args: &[Arg]);
    /// Calls compiled code at the address in `target`, or this method itself,
    /// passing the outgoing argument array.
    fn call_code(&mut self, target: Option<Reg>);
}

/// Where a slot of the frame is, in bytes from the bottom. See the module
/// documentation for the order.
#[derive(Debug, Clone, Default)]
pub struct Frame {
    pub bytes: i32,
    /// How many of [`Backend::CACHED`] the body uses.
    pub cached: usize,
    /// How many of [`Backend::PINS`], from the first.
    pub pinned: usize,
    pub pin_save: i32,
    pub scratch: i32,
    outgoing: i32,
    record: i32,
    keep: i32,
    /// Two words: where the hosted frame is ([`crate::host`]), and the address
    /// of the argument array on its way to a helper.
    host: i32,
    /// Two words for each exception clause ([`crate::eh`]).
    clauses: i32,
    /// Where the areas of struct-producing instructions begin.
    areas: i32,
    spills: i32,
}

impl Frame {
    /// Where the argument array for a call is built.
    pub fn outgoing(&self) -> i32 {
        self.outgoing
    }
}

/// Where a compiled call goes.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Callee {
    Itself,
    /// An entry of the call table the tier fills in before the method runs:
    /// the callee's address did not exist when this was emitted, and two
    /// methods may call each other.
    Table(usize),
}

/// A field, static or result on its way in or out of a slot.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Place {
    /// One of `alloc::KIND_*`.
    pub kind: i64,
    /// Words, when it is a struct.
    pub words: Option<usize>,
}

/// What to emit for an instruction whose meaning is in metadata. Worked out
/// once, before anything is emitted, by [`crate::plan`].
#[derive(Debug, Clone, PartialEq)]
pub enum Action {
    /// Its operands are dropped: a base constructor that does nothing.
    Nothing,
    LoadField { slot: usize, place: Place },
    StoreField { slot: usize, place: Place },
    LoadStatic { field: i64, place: Place },
    StoreStatic { field: i64, place: Place },
    /// To and from a box of the type `ty`.
    Box { ty: i64, kind: i64 },
    Unbox { ty: i64, kind: i64 },
    /// A native half that is a few instructions.
    Pure(Pure),
    /// A field of a struct, at a word offset from the address on the stack.
    LoadWord { word: usize, elem: Elem, place: Place },
    StoreWord { word: usize, place: Place },
    WordAddress { word: usize },
    LoadObject { words: usize },
    StoreObject { words: usize },
    Clear { words: usize },
    Call { callee: Callee, args: usize, returns: Option<Place>, null_check: bool },
    /// A call whose target the receiver's type decides, through a [`Site`].
    Virtual { site: usize, args: usize, returns: Option<Place> },
    /// A virtual call whose every answer is a constant.
    Constant { cases: crate::devirt::Cases },
    /// `newobj` of a struct: its constructor, on a zeroed area.
    NewStruct { callee: Callee, args: usize, words: usize },
    /// `newobj` of a class, and its constructor unless that does nothing.
    NewObject { class: i64, constructor: Option<(Callee, usize)> },
    NewArray { kind: i64 },
    ElementAddress { width: u8 },
    /// `isinst`, or `castclass` when it `must` succeed.
    Cast { ty: i64, must: bool },
    /// `ldstr`, through a cell of the method's.
    Literal { cell: usize },
}

/// A local or an argument.
#[derive(Debug, Clone, Copy, PartialEq)]
enum Slot {
    Pinned(Reg),
    /// A word of the frame or the argument array, and how it reads back.
    Word(Base, i32, Elem),
    /// A struct's words.
    Area(i32, usize),
    /// An argument word holding the address of a struct nobody writes.
    Shared(i32),
    /// A variable of the hosted frame, and what reading it gives.
    Hosted(Loc, K),
}

/// Everything the walk needs to know about a method.
pub struct Plan<'a> {
    pub instructions: &'a [Instruction],
    pub analysis: &'a MethodAnalysis,
    pub kinds: &'a Kinds,
    pub actions: &'a BTreeMap<u32, Action>,
    /// Where a collection may stop the body.
    pub safepoints: &'a BTreeSet<u32>,
    pub variables: &'a Variables,
    pub ret: &'a TypeSig,
    /// Words of the struct a resolved type names, if it names one.
    pub words: &'a dyn Fn(&TypeSig) -> Option<usize>,
    /// The most arguments any callee takes; `None` when nothing is called.
    pub widest: Option<usize>,
    /// The dispatch tables, whose addresses go into the code.
    pub sites: &'a [Box<Site>],
    pub regions: &'a Regions,
    /// The same, for the pads.
    pub pads: &'a [Box<Landing>],
    /// How the frame the interpreter lends this method is made, and whether
    /// the method keeps one: one that only turns to the interpreter when a call
    /// does not work out makes one each time.
    pub host: &'a Arc<Host>,
    pub hosted: bool,
    /// Whether the tier makes the frame, because some argument has no word.
    pub entry_only: bool,
    /// For a method that is entered in the middle: where, and how many of its
    /// locals follow the arguments. Those in `live` with the values they have
    /// there; nothing looks at the others again.
    pub entry: Option<(u32, usize)>,
    pub live: &'a BTreeSet<usize>,
    /// Where an instruction is in the method as it was written.
    pub origin: &'a dyn Fn(u32) -> u32,
    /// Whether it came from another method, and what calls that did call.
    pub spliced: &'a dyn Fn(u32) -> bool,
    pub named: &'a BTreeMap<u32, (rustclr_core::MethodId, bool)>,
    /// If methods were spliced into it, which place each instruction has.
    pub trail: Option<&'a (Vec<u32>, Vec<Spot>)>,
    pub constrained: &'a BTreeMap<u32, Token>,
    /// The assembly its literals are in, their tokens, and a cell for each.
    pub assembly: i64,
    pub literals: &'a [Token],
    pub cells: *const i64,
}

/// A method's code, and what it names by address.
pub struct Emitted {
    pub bytes: Vec<u8>,
    pub callouts: Vec<Box<Callout>>,
    /// See [`trace::CodeRange`] and [`Host::places`].
    pub returns: Vec<(u32, u32)>,
    pub places: Vec<Spot>,
}

/// Emits a method.
pub fn translate<B: Backend>(plan: &Plan<'_>, long: bool) -> Result<Emitted, CompileError> {
    let (frame, locals, args) = lay_out::<B>(plan)?;
    // From a size each to an address each, in the order `lay_out` counted them.
    let mut areas = struct_temps(plan);
    let mut at = frame.areas;
    for area in areas.values_mut() {
        at += 8 * core::mem::replace(area, at);
    }
    let mut w = Walk {
        n: plan.variables.args.len() + plan.entry.map_or(0, |(_, locals)| locals),
        areas,
        b: B::new(frame, long),
        locals,
        args,
        plan,
        cold: Vec::new(),
        callouts: Vec::new(),
        pad: 0,
        at: SOMEWHERE,
        returns: Vec::new(),
        places: Vec::new(),
        spots: HashMap::new(),
    };
    w.b.code().bind(Label::Start);
    w.enter();
    if let Some((at, _)) = plan.entry {
        w.b.jump(Label::Il(at));
    }
    for (i, ins) in plan.instructions.iter().enumerate() {
        w.b.code().bind(Label::Il(ins.offset));
        // Nothing reaches it, so the verifier has no depth for it and there is
        // nothing to emit.
        let Some(&depth) = plan.analysis.depth_at.get(&ins.offset) else { continue };
        if depth < 0 {
            return Err(CompileError::Unsupported("a negative evaluation-stack depth".into()));
        }
        w.pad = plan.regions.pad(ins.offset);
        w.at = ins.offset;
        if plan.safepoints.contains(&ins.offset) {
            w.safepoint();
        }
        w.agree(plan.kinds.before.get(&ins.offset));
        w.one(ins, plan.instructions.get(i + 1), depth as usize)?;
        w.agree(plan.kinds.after.get(&ins.offset));
    }
    w.leave();
    Ok(Emitted { bytes: w.b.finish()?, callouts: w.callouts, returns: w.returns, places: w.places })
}

/// Whether the walk needs a frame record: something below this frame, or in
/// it, may collect.
fn records(plan: &Plan<'_>) -> bool {
    plan.widest.is_some() || !plan.safepoints.is_empty() || plan.hosted || !plan.kinds.calls.is_empty()
        // A landing pad says where it is.
        || !plan.regions.clauses.is_empty()
}

/// Whether this read of a variable leaves its hosted frame's value somewhere:
/// a struct's words need room.
fn hosted_struct(plan: &Plan<'_>, is_arg: bool, n: usize) -> Option<usize> {
    if !plan.variables.is_hosted(is_arg, n) {
        return None;
    }
    let sigs = if is_arg { &plan.variables.args } else { &plan.variables.locals };
    sigs.get(n).and_then(plan.words)
}

/// Words of the struct a stack slot holds, if it does.
fn words_of(plan: &Plan<'_>, k: Option<K>) -> Option<usize> {
    match k {
        Some(K::St(layout)) => (plan.words)(&TypeSig::ValueType(Token(layout))),
        _ => None,
    }
}

/// Words the instruction at each offset needs for the struct it produces.
fn struct_temps(plan: &Plan<'_>) -> BTreeMap<(u32, usize), i32> {
    let mut out = BTreeMap::new();
    let written = rewritten_args(plan);
    for (i, ins) in plan.instructions.iter().enumerate() {
        if !plan.analysis.depth_at.contains_key(&ins.offset) {
            continue;
        }
        let given = plan.kinds.given.get(&ins.offset);
        // One area for whatever the instruction leaves behind and one for each
        // struct it reads out of the hosted frame first.
        for (n, k) in plan.kinds.from_home.get(&ins.offset).into_iter().flatten() {
            if let Some(words) = words_of(plan, Some(*k)) {
                out.insert((ins.offset, n + 1), words as i32);
            }
        }
        let words = match plan.actions.get(&ins.offset).filter(|_| given.is_none()) {
            _ if given.is_some() => words_of(plan, given.and_then(|g| g.push)),
            Some(
                Action::LoadField { place, .. } | Action::LoadStatic { place, .. } | Action::LoadWord { place, .. },
            ) => place.words,
            Some(Action::Call { returns, .. } | Action::Virtual { returns, .. }) => returns.and_then(|p| p.words),
            Some(Action::LoadObject { words } | Action::NewStruct { words, .. }) => Some(*words),
            Some(_) => None,
            None => match ins.op {
                Op::Ldloc0 | Op::Ldloc1 | Op::Ldloc2 | Op::Ldloc3 | Op::LdlocS | Op::Ldloc => {
                    local_index(ins).and_then(|n| match hosted_struct(plan, false, n) {
                        None => plan
                            .variables
                            .locals
                            .get(n)
                            .and_then(plan.words)
                            .filter(|_| !consumed_at_once(plan, plan.instructions.get(i + 1))),
                        words => words,
                    })
                }
                Op::Ldarg0 | Op::Ldarg1 | Op::Ldarg2 | Op::Ldarg3 | Op::LdargS | Op::Ldarg => {
                    arg_index(ins).and_then(|n| match hosted_struct(plan, true, n) {
                        None => plan
                            .variables
                            .args
                            .get(n)
                            .and_then(plan.words)
                            .filter(|_| written.contains(&n))
                            .filter(|_| !consumed_at_once(plan, plan.instructions.get(i + 1))),
                        words => words,
                    })
                }
                _ => None,
            },
        };
        if let Some(words) = words {
            out.insert((ins.offset, 0), words as i32);
        }
    }
    out
}

/// Whether the next instruction takes the struct just pushed straight off the
/// stack, before anything can write the variable it came from -- so its address
/// will do, and no copy is made. That is most `ldloc`s of a struct: a field is
/// read, or the whole of it assigned.
fn consumed_at_once(plan: &Plan<'_>, next: Option<&Instruction>) -> bool {
    use Op::*;
    next.is_some_and(|n| {
        !plan.analysis.block_leaders.contains(&n.offset)
            && matches!(n.op, Ldfld | Stfld | Stobj | Ret | Stloc0 | Stloc1 | Stloc2 | Stloc3 | StlocS | Stloc | Stsfld)
    })
}

/// Arguments the body assigns to or takes the address of.
fn rewritten_args(plan: &Plan<'_>) -> BTreeSet<usize> {
    plan.instructions
        .iter()
        .filter(|i| matches!(i.op, Op::StargS | Op::Starg | Op::LdargaS | Op::Ldarga))
        .filter_map(arg_index)
        .collect()
}

/// The arguments and locals worth a register, busiest first.
///
/// An access inside a loop counts for eight outside one, per loop around it.
/// Anything whose address is taken stays in memory, as does a struct.
fn pins(plan: &Plan<'_>, most: usize) -> Vec<(bool, usize)> {
    let mut loops: Vec<(u32, u32)> = Vec::new();
    for ins in plan.instructions {
        loops.extend(kinds::targets(ins).into_iter().filter(|t| *t <= ins.offset).map(|t| (t, ins.offset)));
    }
    let mut weight: BTreeMap<(bool, usize), u64> = BTreeMap::new();
    let mut exposed: BTreeSet<(bool, usize)> = BTreeSet::new();
    for ins in plan.instructions.iter().filter(|i| plan.analysis.depth_at.contains_key(&i.offset)) {
        let slot = match (arg_index(ins), local_index(ins)) {
            (Some(n), _) => (true, n),
            (_, Some(n)) => (false, n),
            _ => continue,
        };
        if matches!(ins.op, Op::LdargaS | Op::Ldarga | Op::LdlocaS | Op::Ldloca) {
            exposed.insert(slot);
        }
        let depth = loops.iter().filter(|(from, to)| (*from..=*to).contains(&ins.offset)).count();
        *weight.entry(slot).or_default() += 1 << (3 * depth.min(8));
    }
    let mut ranked: Vec<((bool, usize), u64)> = weight
        .into_iter()
        .filter(|((is_arg, n), uses)| {
            let sig = if *is_arg { plan.variables.args.get(*n) } else { plan.variables.locals.get(*n) };
            // Saving and restoring the register costs two accesses.
            *uses > 2
                && !exposed.contains(&(*is_arg, *n))
                && !plan.variables.is_hosted(*is_arg, *n)
                && sig.is_some_and(|s| (plan.words)(s).is_none())
        })
        .collect();
    // Stable, and the map is ordered, so equal input gives equal code.
    ranked.sort_by(|a, b| b.1.cmp(&a.1));
    ranked.truncate(most);
    ranked.into_iter().map(|(slot, _)| slot).collect()
}

/// Decides where everything lives.
fn lay_out<B: Backend>(plan: &Plan<'_>) -> Result<(Frame, Vec<Slot>, Vec<Slot>), CompileError> {
    let max_stack = plan.analysis.max_stack_observed as usize;
    let pins = pins(plan, B::PINS.len());
    let pinned = |slot: (bool, usize)| pins.iter().position(|p| *p == slot).map(|i| Slot::Pinned(B::PINS[i]));
    let mut f = Frame { cached: max_stack.min(B::CACHED.len()), pinned: pins.len(), ..Default::default() };

    let mut at = B::CALL_AREA as i32 * 8;
    let mut take = |words: usize| {
        let here = at;
        at += 8 * words as i32;
        here
    };
    let handed = plan.kinds.given.values().chain(plan.kinds.calls.values());
    let widest_given = handed.map(|g| g.operands.len()).max().unwrap_or(0);
    f.outgoing = take(plan.widest.map_or(0, |n| n + TAIL).max(widest_given));
    f.record = take(if records(plan) { core::mem::size_of::<FrameRecord>() / 8 } else { 0 });
    f.keep = take(if records(plan) { B::CACHED.len() + B::PINS.len() } else { 0 });
    f.host = take(if records(plan) { 2 } else { 0 });
    f.clauses = take(2 * plan.regions.clauses.len());
    f.areas = take(struct_temps(plan).values().sum::<i32>() as usize);

    let variables = plan.variables;
    let hosted = |is_arg: bool, n: usize| {
        let loc = if is_arg { Loc::Arg(n) } else { Loc::Local(n) };
        variables.is_hosted(is_arg, n).then(|| Slot::Hosted(loc, variables.read(is_arg, n)))
    };
    let mut locals = vec![Slot::Area(0, 0); variables.locals.len()];
    for (n, sig) in variables.locals.iter().enumerate() {
        if let Some(slot) = hosted(false, n) {
            locals[n] = slot;
        } else if let Some(words) = (plan.words)(sig) {
            locals[n] = Slot::Area(take(words), words);
        }
    }
    // A struct argument is the caller's; one this body writes gets its own.
    let written = rewritten_args(plan);
    let args = variables
        .args
        .iter()
        .enumerate()
        .map(|(n, sig)| match (plan.words)(sig) {
            _ if variables.is_hosted(true, n) => hosted(true, n).expect("just asked"),
            Some(words) if written.contains(&n) => Slot::Area(take(words), words),
            Some(_) => Slot::Shared(8 * n as i32),
            None => pinned((true, n)).unwrap_or(Slot::Word(Base::Args, 8 * n as i32, Elem::of(sig))),
        })
        .collect();
    f.scratch = take(SCRATCH);
    for (n, sig) in variables.locals.iter().enumerate() {
        if (plan.words)(sig).is_none() && !variables.is_hosted(false, n) {
            locals[n] = pinned((false, n)).unwrap_or_else(|| Slot::Word(Base::Frame, take(1), Elem::of(sig)));
        }
    }
    f.spills = take(max_stack - f.cached);
    f.pin_save = take(f.pinned);
    take(B::SAVED);
    f.bytes = (at + 15) & !15;
    if f.bytes > MAX_FRAME {
        return Err(CompileError::Unsupported("a frame larger than the backend makes".into()));
    }
    Ok((f, locals, args))
}

struct Walk<'a, B: Backend> {
    b: B,
    plan: &'a Plan<'a>,
    /// Arguments this method takes, and locals it is given; the context words
    /// follow them.
    n: usize,
    locals: Vec<Slot>,
    args: Vec<Slot>,
    /// Where each instruction that produces a struct puts it; and, counted from
    /// one, each struct it reads out of the hosted frame.
    areas: BTreeMap<(u32, usize), i32>,
    /// What is still to be emitted out of the way.
    cold: Vec<Cold>,
    callouts: Vec<Box<Callout>>,
    /// The region the current instruction is in.
    pad: u32,
    /// The current instruction.
    at: u32,
    returns: Vec<(u32, u32)>,
    /// Those of the plan's places something in the code refers to, and which
    /// each became.
    places: Vec<Spot>,
    spots: HashMap<u32, u32>,
}

/// Code that rarely runs, emitted after the method.
enum Cold {
    /// The slow half of a safe point: where it starts and where it goes back.
    Collect { slow: Label, back: Label },
    /// A call that compiled code could not make, or a trap one left.
    Call {
        /// Where the call goes when it cannot be made.
        instead: Label,
        /// Where it goes when it has returned with a trap.
        trapped: Label,
        back: Label,
        pad: u32,
        at: u32,
        retry: Option<Retry>,
    },
}

/// How the interpreter makes a call instead.
struct Retry {
    work: Work,
    /// The operands, and where a struct result goes, in the frame.
    words: i32,
    out: Option<i32>,
    /// The stack slot the result belongs in, for a call whose own result is
    /// not what the instruction leaves.
    push: Option<usize>,
}

impl<B: Backend> Walk<'_, B> {
    const T0: Reg = B::TEMPS[0];
    const T1: Reg = B::TEMPS[1];
    const T2: Reg = B::TEMPS[2];
    const T3: Reg = B::TEMPS[3];

    // -- the evaluation stack ----------------------------------------------

    /// The register holding stack slot `depth`: its own, or `temp` loaded from
    /// the frame. Only to be read, unless the instruction consumes the slot.
    fn pop(&mut self, depth: usize, temp: Reg) -> Reg {
        match B::CACHED.get(depth) {
            Some(r) => *r,
            None => {
                let at = self.spill(depth);
                self.b.load(temp, Base::Frame, at, Elem::I8);
                temp
            }
        }
    }

    /// Where to compute what goes into stack slot `depth`. [`Self::push`]
    /// completes it.
    fn target(&self, depth: usize) -> Reg {
        B::CACHED.get(depth).copied().unwrap_or(Self::T0)
    }

    /// Puts `src` in stack slot `depth`.
    fn push(&mut self, depth: usize, src: Reg) {
        match B::CACHED.get(depth) {
            Some(r) => self.b.mov(*r, src),
            None => {
                let at = self.spill(depth);
                self.b.store(Base::Frame, at, src, Elem::I8);
            }
        }
    }

    fn spill(&self, depth: usize) -> i32 {
        self.b.frame().spills + 8 * (depth - B::CACHED.len()) as i32
    }

    fn scratch(&self, n: i32) -> i32 {
        self.b.frame().scratch + 8 * n
    }

    // -- the context -------------------------------------------------------

    fn incoming(&self, tail: usize) -> i32 {
        8 * (self.n + tail) as i32
    }

    fn sink(&self) -> Arg {
        Arg::Incoming(self.n + TAIL_SINK)
    }

    fn load_sink(&mut self, dst: Reg) {
        let at = self.incoming(TAIL_SINK);
        self.b.load(dst, Base::Args, at, Elem::I8);
    }

    // -- in and out --------------------------------------------------------

    fn enter(&mut self) {
        let (t0, t1) = (Self::T0, Self::T1);
        self.b.prologue();
        let frame = self.b.frame().clone();
        // A body that calls can recurse, and compiled recursion runs on the
        // machine's stack: past the limit it raises StackOverflowException
        // rather than run off the end.
        // Before that, what the way out looks at.
        if self.plan.hosted {
            if self.plan.entry_only {
                self.load_sink(t1);
                self.b.load(t0, Base::Reg(t1), alloc::SINK_ENTRY, Elem::I8);
            } else {
                self.b.imm(t0, 0);
            }
            self.b.store(Base::Frame, frame.host, t0, Elem::I8);
        }
        if self.plan.widest.is_some() || self.plan.hosted {
            self.load_sink(t1);
            self.b.load(t1, Base::Reg(t1), alloc::SINK_LIMIT, Elem::I8);
            self.b.jump_if_stack_below(t1, Label::Deep);
        }
        if records(self.plan) {
            let parent = self.incoming(TAIL_PARENT);
            self.b.load(t0, Base::Args, parent, Elem::I8);
            self.b.store(Base::Frame, frame.record, t0, Elem::I8);
            self.b.address(t0, Base::Frame, 0);
            self.b.store(Base::Frame, frame.record + 8, t0, Elem::I8);
            self.b.imm(t0, frame.bytes as i64);
            self.b.store(Base::Frame, frame.record + 16, t0, Elem::I8);
        }
        // Pinned arguments come from the array; an argument struct this body
        // writes is copied, because the original is the caller's.
        for (n, slot) in self.args.clone().into_iter().enumerate() {
            match slot {
                Slot::Pinned(r) => self.b.load(r, Base::Args, 8 * n as i32, Elem::I8),
                Slot::Area(at, words) => {
                    self.b.load(t0, Base::Args, 8 * n as i32, Elem::I8);
                    self.copy(Base::Frame, at, Base::Reg(t0), 0, words);
                }
                _ => {}
            }
        }
        // Every local starts at zero, or where the interpreter had got to.
        let given = self.args.len()..self.n;
        let mut zeroed = false;
        for (n, slot) in self.locals.clone().into_iter().enumerate() {
            if let Some(n) = given.clone().nth(n).filter(|_| self.plan.live.contains(&n)) {
                let from = 8 * n as i32;
                match slot {
                    Slot::Pinned(r) => self.b.load(r, Base::Args, from, Elem::I8),
                    Slot::Area(at, words) => {
                        self.b.load(Self::T1, Base::Args, from, Elem::I8);
                        self.copy(Base::Frame, at, Base::Reg(Self::T1), 0, words);
                        zeroed = false;
                    }
                    Slot::Word(_, at, _) => {
                        self.b.load(Self::T1, Base::Args, from, Elem::I8);
                        self.b.store(Base::Frame, at, Self::T1, Elem::I8);
                    }
                    Slot::Hosted(..) => {}
                    Slot::Shared(_) => unreachable!("a local is this frame's own"),
                }
                continue;
            }
            let words = match slot {
                Slot::Pinned(r) => {
                    self.b.imm(r, 0);
                    continue;
                }
                Slot::Area(at, words) => at..at + 8 * words as i32,
                Slot::Word(_, at, _) => at..at + 8,
                Slot::Hosted(..) => continue,
                Slot::Shared(_) => unreachable!("a local is this frame's own"),
            };
            if !zeroed {
                self.b.imm(t0, 0);
                zeroed = true;
            }
            for at in words.step_by(8) {
                self.b.store(Base::Frame, at, t0, Elem::I8);
            }
        }
    }

    /// Everything the body jumps to and never falls into.
    fn leave(&mut self) {
        // In this order, because each kind of code jumps to the next ones.
        for cold in core::mem::take(&mut self.cold) {
            match cold {
                Cold::Collect { slow, back } => {
                    self.b.code().bind(slow);
                    self.keep_registers();
                    let (sink, record) = (self.sink(), self.b.frame().record);
                    self.b.call_helper(alloc::safepoint as *const () as usize, &[sink, Arg::Address(record)]);
                    self.b.jump(back);
                }
                Cold::Call { instead, trapped, back, pad, at, retry } => {
                    (self.pad, self.at) = (pad, at);
                    self.failed_call(instead, trapped, back, retry);
                }
            }
        }
        self.at = SOMEWHERE;
        let pads = self.plan.regions.pads.len().max(1) as u32;
        for pad in (1..pads).rev() {
            self.landing(pad);
        }
        for (code, pad, at) in self.b.code().traps() {
            self.b.code().bind(Label::Trap(code, pad, at));
            let position = self.position(at);
            self.b.imm(Self::T0, trace::raised_at(code, position));
            self.b.jump(Label::Raise(pad));
        }
        for pad in 0..pads {
            if self.b.code().leads_to(Label::Raise(pad)) {
                self.raise(pad);
            }
        }
        if self.b.code().leads_to(Label::Deep) {
            self.b.code().bind(Label::Deep);
            self.b.imm(Self::T0, alloc::TRAP_DEEP);
            self.load_sink(Self::T1);
            self.b.store(Base::Reg(Self::T1), alloc::SINK_TRAP, Self::T0, Elem::I8);
        }
        self.b.code().bind(Label::Leave(0));
        self.b.imm(B::RESULT, 0);
        self.exit();
    }

    /// Where the stubs of a region's traps meet, each with what happened and
    /// where in the first temporary.
    fn raise(&mut self, pad: u32) {
        let x = self.scratch(0);
        self.b.code().bind(Label::Raise(pad));
        self.b.store(Base::Frame, x, Self::T0, Elem::I8);
        let args = [
            self.sink(),
            Arg::Frame(x),
            Arg::Imm(Arc::as_ptr(self.plan.host) as i64),
            Arg::Incoming(self.n + TAIL_PARENT),
            Arg::Frame(self.b.frame().bytes + B::LINK),
        ];
        self.b.call_helper(trace::raise as *const () as usize, &args);
        self.b.jump(Label::Leave(pad));
    }

    /// The position of an instruction: its offset, or where it was spliced
    /// from and into, its place among those the method keeps.
    fn position(&mut self, at: u32) -> u32 {
        let Some((placed, places)) = self.plan.trail.filter(|_| at != SOMEWHERE) else { return at };
        self.spot(placed[at as usize], places)
    }

    fn spot(&mut self, place: u32, places: &[Spot]) -> u32 {
        if place == NOWHERE {
            return NOWHERE;
        }
        if let Some(known) = self.spots.get(&place) {
            return *known;
        }
        let caller = self.spot(places[place as usize].caller, places);
        let new = self.places.len() as u32;
        self.places.push(Spot { caller, ..places[place as usize] });
        self.spots.insert(place, new);
        new
    }

    /// Returns what is in the result register, once the hosted frame is gone.
    fn exit(&mut self) {
        // One the tier made it also takes away: the result may be in it.
        if self.plan.hosted && !self.plan.entry_only {
            let (slot, x) = (self.b.frame().host, self.scratch(0));
            let gone = self.b.code().fresh();
            self.b.load(Self::T1, Base::Frame, slot, Elem::I8);
            self.b.jump_zero(Self::T1, false, gone);
            self.b.store(Base::Frame, x, B::RESULT, Elem::I8);
            let sink = self.sink();
            self.b.call_helper(host::leave as *const () as usize, &[sink, Arg::Frame(slot)]);
            self.b.load(B::RESULT, Base::Frame, x, Elem::I8);
            self.b.code().bind(gone);
        }
        self.b.epilogue();
    }

    /// What is only in a register has to be in the frame to be seen by a
    /// collection. All of them, not just this method's: a caller's reference
    /// may sit in one no frame below it needed to save.
    fn keep_registers(&mut self) {
        let keep = self.b.frame().keep;
        for (i, r) in B::CACHED.iter().chain(B::PINS).enumerate() {
            self.b.store(Base::Frame, keep + 8 * i as i32, *r, Elem::I8);
        }
    }

    /// A call that did not happen. The interpreter makes it instead if it can;
    /// a trap from a call that did happen just goes on.
    fn failed_call(&mut self, instead: Label, trapped: Label, back: Label, retry: Option<Retry>) {
        let (t0, t1) = (Self::T0, Self::T1);
        self.b.code().bind(trapped);
        self.load_sink(t1);
        self.b.load(t0, Base::Reg(t1), alloc::SINK_TRAP, Elem::I8);
        self.b.imm(t1, alloc::TRAP_DEEP);
        self.b.jump_if(Cond::NotEqual, t0, t1, Label::Leave(self.pad));
        let Some(retry) = retry else {
            // Not for whoever called this method to try again: it has run.
            self.b.jump(self.trap(alloc::TRAP_STACK));
            self.b.code().bind(instead);
            self.b.jump(self.trap(alloc::TRAP_DISPATCH));
            return;
        };
        self.load_sink(t1);
        self.b.imm(t0, 0);
        self.b.store(Base::Reg(t1), alloc::SINK_TRAP, t0, Elem::I8);
        self.b.code().bind(instead);
        self.ask(retry.work, retry.words, retry.out);
        if let Some(depth) = retry.push {
            self.push(depth, B::RESULT);
        }
        self.b.jump(back);
    }

    /// The landing pad of a region.
    fn landing(&mut self, number: u32) {
        let (t0, t1) = (Self::T0, Self::T1);
        let clauses = self.b.frame().clauses;
        let pad = &*self.plan.pads[number as usize];
        self.b.code().bind(Label::Leave(number));
        let filters = pad.pad.clauses.iter().any(|(_, h)| matches!(h, Handles::Filter(_)));
        let record = Arg::Address(self.b.frame().record);
        let hosted = if filters {
            self.keep_registers();
            self.ask_unchecked(Work::Enter, 0, None);
            Arg::Frame(self.b.frame().host)
        } else {
            Arg::Imm(0)
        };
        self.b.address(t0, Base::Frame, clauses);
        let x = self.scratch(0);
        self.b.store(Base::Frame, x, t0, Elem::I8);
        let sink = self.sink();
        let address = pad as *const Landing as i64;
        self.b.call_helper(eh::catch as *const () as usize, &[sink, Arg::Imm(address), Arg::Frame(x), hosted, record]);
        for (clause, handles) in &pad.pad.clauses {
            let next = self.b.code().fresh();
            self.b.imm(t1, *clause as i64 + 1);
            self.b.jump_if(Cond::NotEqual, B::RESULT, t1, next);
            if *handles != Handles::Always {
                self.b.load(t0, Base::Frame, clauses + 16 * *clause as i32, Elem::I8);
                self.push(0, t0);
            }
            self.b.jump(Label::Il(self.plan.regions.clauses[*clause].handler.0));
            self.b.code().bind(next);
        }
        self.b.jump(Label::Leave(0));
    }

    /// Where the current instruction raises `code`.
    fn trap(&self, code: i64) -> Label {
        Label::Trap(code, self.pad, self.at)
    }

    /// Where it goes with a trap that is already recorded.
    fn out(&self) -> Label {
        Label::Leave(self.pad)
    }

    /// Where it goes when a helper has recorded one, but no exception yet.
    fn told(&self) -> Label {
        self.trap(0)
    }

    /// Goes on unless a helper recorded a trap.
    fn check_trap(&mut self) {
        self.check(self.told());
    }

    fn check(&mut self, out: Label) {
        let t1 = Self::T1;
        self.load_sink(t1);
        self.b.load(t1, Base::Reg(t1), alloc::SINK_TRAP, Elem::I8);
        self.b.jump_zero(t1, true, out);
    }

    // -- the interpreter ----------------------------------------------------

    /// Has `work` done in the hosted frame, leaving the answer in the result
    /// register. `words` is where the operands are and `out` where a struct
    /// goes.
    fn ask(&mut self, work: Work, words: i32, out: Option<i32>) {
        self.ask_unchecked(work, words, out);
        self.check(self.out());
    }

    fn ask_unchecked(&mut self, work: Work, words: i32, out: Option<i32>) {
        let frame = self.b.frame().clone();
        // The rest runs nothing that could collect.
        if matches!(work, Work::Run { .. } | Work::Call { .. }) {
            self.keep_registers();
        }
        let passing = !self.plan.hosted;
        if passing {
            self.b.imm(Self::T0, 0);
            self.b.store(Base::Frame, frame.host, Self::T0, Elem::I8);
        }
        let callout = Box::new(Callout {
            host: Arc::clone(self.plan.host),
            work,
            at: self.position(self.at),
            words,
            slot: frame.host,
            out: out.unwrap_or(0),
            passing,
            site: Default::default(),
        });
        let address = &*callout as *const Callout as i64;
        self.callouts.push(callout);
        self.b.address(Self::T0, Base::Args, 0);
        self.b.store(Base::Frame, frame.host + 8, Self::T0, Elem::I8);
        let sink = self.sink();
        self.b.call_helper(
            host::interpret as *const () as usize,
            &[sink, Arg::Address(frame.record), Arg::Imm(address), Arg::Frame(frame.host + 8)],
        );
    }

    /// The local that is stack slot `depth`'s home in the hosted frame.
    fn home(&self, depth: usize) -> usize {
        self.plan.host.homes + depth
    }

    /// The work of running an instruction whose first operand is in stack slot
    /// `base`.
    fn run(&self, ins: &Instruction, given: &Given, base: usize) -> Work {
        Work::Run {
            offset: (self.plan.origin)(ins.offset),
            constrained: self.plan.constrained.get(&ins.offset).copied(),
            operands: given.operands.iter().map(|k| crossing(*k)).collect(),
            home: self.home(base),
            result: given.push.map(crossing),
            branches: !kinds::targets(ins).is_empty(),
        }
    }

    /// An instruction the interpreter runs.
    fn give(&mut self, ins: &Instruction, given: &Given, depth: usize) {
        let base = depth - given.operands.len();
        let outgoing = self.b.frame().outgoing;
        for (i, k) in given.operands.iter().enumerate() {
            if *k != K::Opaque {
                let r = self.pop(base + i, Self::T0);
                self.b.store(Base::Frame, outgoing + 8 * i as i32, r, Elem::I8);
            }
        }
        let work = self.run(ins, given, base);
        let area = self.area(ins);
        self.ask(work, outgoing, area);
        match kinds::targets(ins).first() {
            Some(to) => self.b.jump_zero(B::RESULT, true, Label::Il(*to)),
            None if given.push.is_some_and(|k| k != K::Opaque) => self.push(base, B::RESULT),
            None => {}
        }
    }

    /// How the interpreter makes the call at `ins` instead, if it can: `first`
    /// is how many words into the outgoing array its operands start.
    fn retry(&self, ins: &Instruction, depth: usize, first: usize, push: bool) -> Option<Retry> {
        let given = self.plan.kinds.calls.get(&ins.offset)?;
        let base = depth - given.operands.len();
        let outgoing = self.b.frame().outgoing;
        let out = self.area(ins);
        if let Some(&(method, is_virtual)) = self.plan.named.get(&ins.offset) {
            // The object is there already, and on the stack.
            let made = push;
            let work = Work::Call {
                method,
                is_virtual,
                operands: given.operands.iter().map(|k| crossing(*k)).collect(),
                home: self.home(base),
                result: if made { None } else { given.push.map(crossing) },
                made,
            };
            return Some(Retry { work, words: outgoing, out, push: None });
        }
        // A struct's constructor, which has to be compiled.
        if (self.plan.spliced)(ins.offset) {
            return None;
        }
        Some(Retry {
            work: self.run(ins, given, base),
            words: outgoing + 8 * first as i32,
            out,
            push: push.then_some(base),
        })
    }

    /// Puts a stack slot's value, `k`, in a variable of the hosted frame.
    fn store_hosted(&mut self, to: Loc, k: K, depth: usize) {
        if k == K::Opaque {
            let from = Loc::Local(self.home(depth));
            return self.ask(Work::Copy { from, to }, 0, None);
        }
        let r = self.pop(depth, Self::T0);
        let x = self.scratch(0);
        self.b.store(Base::Frame, x, r, Elem::I8);
        self.ask(Work::Store { to, kind: crossing(k) }, x, None);
    }

    /// Turns stack slots into what all paths to somewhere agreed on.
    fn agree(&mut self, how: Option<&Vec<(usize, K, K)>>) {
        for &(depth, from, to) in how.into_iter().flatten() {
            match (from, to) {
                (_, K::Opaque) => self.store_hosted(Loc::Local(self.home(depth)), from, depth),
                (K::Arr(..), K::Ref) => self.array_to_handle(depth),
                // The same word.
                _ => {}
            }
        }
    }

    fn pure(&mut self, pure: Pure, depth: usize) {
        let (t0, t1) = (Self::T0, Self::T1);
        match pure {
            Pure::Pick(first_if) => {
                let b = self.pop(depth - 1, t1);
                let a = self.pop(depth - 2, t0);
                let done = self.b.code().fresh();
                self.push(depth - 2, a);
                self.b.jump_if(first_if, a, b, done);
                self.push(depth - 2, b);
                self.b.code().bind(done);
            }
            Pure::Abs { int } => {
                let a = self.pop(depth - 1, t0);
                let done = self.b.code().fresh();
                self.b.imm(t1, 0);
                self.b.jump_if(Cond::GreaterOrEqual, a, t1, done);
                self.b.unop(UnOp::Neg, a, a);
                if int {
                    self.b.unop(UnOp::SignExtend32, a, a);
                }
                // There is no positive `int.MinValue`.
                self.b.jump_if(Cond::Less, a, t1, self.trap(alloc::TRAP_OVERFLOW));
                self.push(depth - 1, a);
                self.b.code().bind(done);
            }
            Pure::AbsFloat => {
                let a = self.pop(depth - 1, t0);
                self.b.imm(t1, i64::MAX);
                self.b.binop(BinOp::And, a, a, t1);
                self.push(depth - 1, a);
            }
            Pure::Length | Pure::Char => {
                let x = self.scratch(0);
                let at = depth - 1 - (pure == Pure::Char) as usize;
                let string = self.pop(at, t0);
                self.b.jump_zero(string, false, self.trap(alloc::TRAP_NULL));
                self.b.store(Base::Frame, x, string, Elem::I8);
                let sink = self.sink();
                if pure == Pure::Length {
                    self.b.call_helper(alloc::string_length as *const () as usize, &[sink, Arg::Frame(x)]);
                } else {
                    let index = self.pop(depth - 1, t0);
                    self.b.store(Base::Frame, x + 8, index, Elem::I8);
                    let args = [sink, Arg::Frame(x), Arg::Frame(x + 8)];
                    self.b.call_helper(alloc::string_char as *const () as usize, &args);
                    self.check_trap();
                }
                self.push(at, B::RESULT);
            }
        }
    }

    /// Two words decide whether to stop, and either will do: another thread is
    /// waiting to collect, or this call allocated enough to want to itself. A
    /// stale read of the first is caught the next time round.
    fn safepoint(&mut self) {
        let (t0, t1) = (Self::T0, Self::T1);
        let (slow, back) = (self.b.code().fresh(), self.b.code().fresh());
        self.load_sink(t0);
        self.b.load(t1, Base::Reg(t0), alloc::SINK_STOP, Elem::I8);
        self.b.load(t1, Base::Reg(t1), 0, Elem::I8);
        self.b.jump_zero(t1, true, slow);
        self.b.load(t1, Base::Reg(t0), alloc::SINK_PRESSURE, Elem::I8);
        self.b.jump_zero(t1, true, slow);
        self.b.code().bind(back);
        self.cold.push(Cold::Collect { slow, back });
    }

    // -- building blocks ---------------------------------------------------

    /// Copies `words` words. Clobbers the fourth temporary only.
    fn copy(&mut self, to: Base, to_offset: i32, from: Base, from_offset: i32, words: usize) {
        for i in 0..words as i32 {
            self.b.load(Self::T3, from, from_offset + 8 * i, Elem::I8);
            self.b.store(to, to_offset + 8 * i, Self::T3, Elem::I8);
        }
    }

    /// Turns the array in stack slot `depth` into the handle behind it.
    fn array_to_handle(&mut self, depth: usize) {
        let r = self.pop(depth, Self::T0);
        let null = self.b.code().fresh();
        self.b.jump_zero(r, false, null);
        self.b.load(r, Base::Reg(r), alloc::DESC_HANDLE, Elem::I8);
        self.b.code().bind(null);
        self.push(depth, r);
    }

    /// Pops an array and an index, checks them, and leaves the element data in
    /// the fourth temporary. Answers the index's register.
    fn element(&mut self, array: usize) -> Reg {
        let descriptor = self.pop(array, Self::T0);
        let index = self.pop(array + 1, Self::T1);
        self.b.jump_zero(descriptor, false, self.trap(alloc::TRAP_NULL));
        self.b.load(Self::T3, Base::Reg(descriptor), alloc::DESC_LENGTH, Elem::I8);
        // Unsigned, so a negative index fails the same test.
        self.b.jump_if(Cond::AboveOrEqual, index, Self::T3, self.trap(alloc::TRAP_INDEX));
        self.b.load(Self::T3, Base::Reg(descriptor), alloc::DESC_DATA, Elem::I8);
        index
    }

    /// Calls compiled code whose `n` arguments are in the outgoing array.
    /// `result` is where a struct answer goes, and `retry` what to do when the
    /// callee is not compiled, or finds no room to run.
    fn call(&mut self, callee: Target, n: usize, result: Option<i32>, retry: Option<Retry>) {
        let (t1, t2) = (Self::T1, Self::T2);
        let frame = self.b.frame().clone();
        let tail = |i: usize| frame.outgoing + 8 * (n + i) as i32;
        let (instead, trapped, back) = (self.b.code().fresh(), self.b.code().fresh(), self.b.code().fresh());
        self.load_sink(t2);
        self.b.store(Base::Frame, tail(TAIL_SINK), t2, Elem::I8);
        self.b.address(t2, Base::Frame, frame.record);
        self.b.store(Base::Frame, tail(TAIL_PARENT), t2, Elem::I8);
        if let Some(area) = result {
            self.b.address(t2, Base::Frame, area);
            self.b.store(Base::Frame, tail(TAIL_RESULT), t2, Elem::I8);
        }
        let table = self.incoming(TAIL_TABLE);
        let target = match callee {
            Target::Known(Callee::Itself) => {
                self.b.load(t2, Base::Args, table, Elem::I8);
                self.b.store(Base::Frame, tail(TAIL_TABLE), t2, Elem::I8);
                None
            }
            // An entry is the callee's address and its own table's; zero while
            // it is not compiled.
            Target::Known(Callee::Table(i)) => {
                self.b.load(t1, Base::Args, table, Elem::I8);
                self.b.load(t2, Base::Reg(t1), 16 * i as i32 + 8, Elem::I8);
                self.b.store(Base::Frame, tail(TAIL_TABLE), t2, Elem::I8);
                self.b.load(t1, Base::Reg(t1), 16 * i as i32, Elem::I8);
                self.b.jump_zero(t1, false, instead);
                Some(t1)
            }
            Target::Entry(at) => {
                self.b.load(t1, Base::Frame, at, Elem::I8);
                self.b.jump_zero(t1, false, instead);
                self.b.load(t2, Base::Reg(t1), 8, Elem::I8);
                self.b.store(Base::Frame, tail(TAIL_TABLE), t2, Elem::I8);
                self.b.load(t1, Base::Reg(t1), 0, Elem::I8);
                self.b.jump_zero(t1, false, instead);
                Some(t1)
            }
        };
        self.b.call_code(target);
        let position = self.position(self.at);
        self.returns.push((self.b.code().bytes.len() as u32, position));
        // A trap raised below ends this method too.
        self.load_sink(t1);
        self.b.load(t1, Base::Reg(t1), alloc::SINK_TRAP, Elem::I8);
        self.b.jump_zero(t1, true, trapped);
        self.b.code().bind(back);
        self.cold.push(Cold::Call { instead, trapped, back, pad: self.pad, at: self.at, retry });
    }

    /// Moves the top `n` stack slots to the outgoing array, `first` words in.
    fn pass(&mut self, depth: usize, n: usize, first: usize) {
        let outgoing = self.b.frame().outgoing;
        for i in 0..n {
            let r = self.pop(depth - n + i, Self::T0);
            self.b.store(Base::Frame, outgoing + 8 * (first + i) as i32, r, Elem::I8);
        }
    }

    /// Pushes what a call returned: its result register, or for a struct the
    /// address of the area it filled.
    fn push_result(&mut self, at: usize, returns: Option<Place>, area: Option<i32>) {
        match (returns, area) {
            (Some(_), Some(area)) => {
                let r = self.target(at);
                self.b.address(r, Base::Frame, area);
                self.push(at, r);
            }
            (Some(_), None) => self.push(at, B::RESULT),
            (None, _) => {}
        }
    }

    fn area(&self, ins: &Instruction) -> Option<i32> {
        self.areas.get(&(ins.offset, 0)).copied()
    }

    fn pass_word(&mut self, index: usize, r: Reg) {
        let at = self.b.frame().outgoing + 8 * index as i32;
        self.b.store(Base::Frame, at, r, Elem::I8);
    }

    // -- one instruction ---------------------------------------------------

    fn one(&mut self, ins: &Instruction, next: Option<&Instruction>, depth: usize) -> Result<(), CompileError> {
        use Op::*;
        let (t0, t1, t2, t3) = (Self::T0, Self::T1, Self::T2, Self::T3);
        let at = ins.offset;
        let float = self.plan.kinds.is_float_op(at);
        let int32 = self.plan.kinds.is_int32(at);

        if let Some(given) = self.plan.kinds.given.get(&at) {
            self.give(ins, given, depth);
            return Ok(());
        }
        for (n, k) in self.plan.kinds.from_home.get(&at).into_iter().flatten() {
            let slot = depth - 1 - n;
            let from = Loc::Local(self.home(slot));
            let area = self.areas.get(&(at, n + 1)).copied();
            self.ask(Work::Load { from, kind: crossing(*k) }, 0, area);
            self.push(slot, B::RESULT);
        }
        for n in self.plan.kinds.to_handle.get(&at).into_iter().flatten() {
            self.array_to_handle(depth - 1 - n);
        }
        for (n, k) in self.plan.kinds.to_array.get(&at).into_iter().flatten() {
            self.handle_to_array(depth - 1 - n, crossing(*k));
            self.check_trap();
        }
        let top = self.plan.kinds.top.get(&at).copied();
        if let Some(action) = self.plan.actions.get(&at) {
            return self.act(ins, action, depth);
        }

        match ins.op {
            Nop | Break | Pop | Readonly | Volatile | Unaligned | Tail | Constrained => {}

            Ldarg0 | Ldarg1 | Ldarg2 | Ldarg3 | LdargS | Ldarg => {
                let slot = self.args[arg_index(ins).expect("an argument")];
                self.read(ins, next, slot, depth);
            }
            Ldloc0 | Ldloc1 | Ldloc2 | Ldloc3 | LdlocS | Ldloc => {
                let slot = self.locals[local_index(ins).expect("a local")];
                self.read(ins, next, slot, depth);
            }
            StargS | Starg => {
                let slot = self.args[arg_index(ins).expect("an argument")];
                self.write(slot, depth - 1, top);
            }
            Stloc0 | Stloc1 | Stloc2 | Stloc3 | StlocS | Stloc => {
                let slot = self.locals[local_index(ins).expect("a local")];
                self.write(slot, depth - 1, top);
            }
            LdlocaS | Ldloca | LdargaS | Ldarga => {
                let slot = match local_index(ins) {
                    Some(n) => self.locals[n],
                    None => self.args[arg_index(ins).expect("an argument")],
                };
                let r = self.target(depth);
                match slot {
                    Slot::Hosted(of, _) => {
                        self.ask(Work::Address { of, to: self.home(depth) }, 0, None);
                        return Ok(());
                    }
                    Slot::Word(base, offset, _) => self.b.address(r, base, offset),
                    Slot::Area(offset, _) => self.b.address(r, Base::Frame, offset),
                    // `pins` and `lay_out` both looked for this instruction.
                    Slot::Pinned(_) | Slot::Shared(_) => {
                        return Err(CompileError::Unsupported("the address of a slot that has none".into()))
                    }
                }
                self.push(depth, r);
            }

            LdcI4M1 | LdcI40 | LdcI41 | LdcI42 | LdcI43 | LdcI44 | LdcI45 | LdcI46 | LdcI47 | LdcI48 | LdcI4S
            | LdcI4 | LdcI8 | LdcR4 | LdcR8 | Ldnull => {
                let r = self.target(depth);
                self.b.imm(r, constant(ins)?);
                self.push(depth, r);
            }

            Add | Sub | Mul | Div | Rem | And | Or | Xor | Shl | Shr | ShrUn => {
                let op = match ins.op {
                    Add => BinOp::Add,
                    Sub => BinOp::Sub,
                    Mul => BinOp::Mul,
                    Div => BinOp::Div,
                    Rem => BinOp::Rem,
                    And => BinOp::And,
                    Or => BinOp::Or,
                    Xor => BinOp::Xor,
                    Shl => BinOp::Shl,
                    Shr => BinOp::Shr,
                    _ => BinOp::ShrUn,
                };
                // In place: the result's slot is the first operand's.
                let a = self.pop(depth - 2, t0);
                let b = self.pop(depth - 1, t1);
                if float {
                    if op == BinOp::Rem {
                        let (x, y) = (self.scratch(0), self.scratch(1));
                        self.b.store(Base::Frame, x, a, Elem::I8);
                        self.b.store(Base::Frame, y, b, Elem::I8);
                        self.b.call_helper(alloc::float_rem as *const () as usize, &[Arg::Frame(x), Arg::Frame(y)]);
                        self.push(depth - 2, B::RESULT);
                        return Ok(());
                    }
                    self.b.float_binop(op, a, a, b);
                    if self.plan.kinds.is_single(at) {
                        self.b.float_width(Width::Round, a, a);
                    }
                } else {
                    // `int`s are kept sign-extended: arithmetic that can leave
                    // the 32-bit range is narrowed back, a shift count is taken
                    // modulo 32, and `>>>` shifts the 32-bit pattern.
                    match op {
                        BinOp::Div | BinOp::Rem => self.check_quotient(a, b, int32),
                        BinOp::Shl | BinOp::Shr | BinOp::ShrUn if int32 => {
                            self.b.imm(t2, 31);
                            self.b.binop(BinOp::And, b, b, t2);
                            if op == BinOp::ShrUn {
                                self.zero_extend(a);
                            }
                        }
                        _ => {}
                    }
                    self.b.binop(op, a, a, b);
                    if int32 && matches!(op, BinOp::Add | BinOp::Sub | BinOp::Mul | BinOp::Shl | BinOp::ShrUn) {
                        self.b.unop(UnOp::SignExtend32, a, a);
                    }
                }
                self.push(depth - 2, a);
            }

            DivUn | RemUn => {
                let a = self.pop(depth - 2, t0);
                let b = self.pop(depth - 1, t1);
                if int32 {
                    self.zero_extend(a);
                    self.zero_extend(b);
                }
                self.b.jump_zero(b, false, self.trap(alloc::TRAP_DIVIDE_BY_ZERO));
                self.b.binop(if ins.op == DivUn { BinOp::DivUn } else { BinOp::RemUn }, a, a, b);
                if int32 {
                    self.b.unop(UnOp::SignExtend32, a, a);
                }
                self.push(depth - 2, a);
            }

            // `kinds` only lets these through on `int`s, whose exact answer
            // always fits 64 bits.
            AddOvf | SubOvf | MulOvf | AddOvfUn | SubOvfUn | MulOvfUn => {
                let a = self.pop(depth - 2, t0);
                let b = self.pop(depth - 1, t1);
                let unsigned = matches!(ins.op, AddOvfUn | SubOvfUn | MulOvfUn);
                if unsigned {
                    self.zero_extend(a);
                    self.zero_extend(b);
                }
                let op = match ins.op {
                    AddOvf | AddOvfUn => BinOp::Add,
                    SubOvf | SubOvfUn => BinOp::Sub,
                    _ => BinOp::Mul,
                };
                self.b.binop(op, a, a, b);
                if unsigned {
                    // Read as signed, only the product of two large numbers is
                    // negative without having gone below zero, and it is over
                    // the limit all the same.
                    self.check_range(a, 0, u32::MAX as i64);
                    self.b.unop(UnOp::SignExtend32, a, a);
                } else {
                    self.check_range(a, i32::MIN as i64, i32::MAX as i64);
                }
                self.push(depth - 2, a);
            }
            ConvOvfI1 | ConvOvfI2 | ConvOvfI4 | ConvOvfU1 | ConvOvfU2 | ConvOvfU4 | ConvOvfI1Un | ConvOvfI2Un
            | ConvOvfI4Un | ConvOvfU1Un | ConvOvfU2Un | ConvOvfU4Un | ConvOvfU8 | ConvOvfU | ConvOvfI8Un
            | ConvOvfU8Un | ConvOvfIUn | ConvOvfUUn => {
                let a = self.pop(depth - 1, t0);
                let unsigned = matches!(
                    ins.op,
                    ConvOvfI1Un
                        | ConvOvfI2Un
                        | ConvOvfI4Un
                        | ConvOvfU1Un
                        | ConvOvfU2Un
                        | ConvOvfU4Un
                        | ConvOvfI8Un
                        | ConvOvfU8Un
                        | ConvOvfIUn
                        | ConvOvfUUn
                );
                if unsigned && int32 {
                    self.zero_extend(a);
                }
                let (low, high) = match ins.op {
                    ConvOvfI1 => (i8::MIN as i64, i8::MAX as i64),
                    ConvOvfI2 => (i16::MIN as i64, i16::MAX as i64),
                    ConvOvfI4 => (i32::MIN as i64, i32::MAX as i64),
                    ConvOvfI1Un => (0, i8::MAX as i64),
                    ConvOvfI2Un => (0, i16::MAX as i64),
                    ConvOvfI4Un => (0, i32::MAX as i64),
                    ConvOvfU1 | ConvOvfU1Un => (0, u8::MAX as i64),
                    ConvOvfU2 | ConvOvfU2Un => (0, u16::MAX as i64),
                    ConvOvfU4 | ConvOvfU4Un => (0, u32::MAX as i64),
                    // Unsigned to unsigned always fits.
                    ConvOvfU8Un | ConvOvfUUn => (i64::MIN, i64::MAX),
                    // A `ulong` past `long.MaxValue` reads as negative here,
                    // and so does the negative number that is no `ulong`.
                    _ => (0, i64::MAX),
                };
                if (low, high) != (i64::MIN, i64::MAX) {
                    self.check_range(a, low, high);
                }
                if matches!(ins.op, ConvOvfU4 | ConvOvfU4Un) {
                    self.b.unop(UnOp::SignExtend32, a, a);
                }
                self.push(depth - 1, a);
            }

            Neg | Not => {
                let a = self.pop(depth - 1, t0);
                if float {
                    // Flip the sign bit: `0.0 - x` gets negative zero wrong.
                    self.b.imm(t1, i64::MIN);
                    self.b.binop(BinOp::Xor, a, a, t1);
                } else {
                    self.b.unop(if ins.op == Neg { UnOp::Neg } else { UnOp::Not }, a, a);
                    if int32 && ins.op == Neg {
                        self.b.unop(UnOp::SignExtend32, a, a);
                    }
                }
                self.push(depth - 1, a);
            }

            // From an `int` this zero-extends -- `(ulong)x` of a `uint` -- and
            // a 64-bit value is already what it asks for.
            ConvU8 | ConvU => {
                if int32 {
                    let a = self.pop(depth - 1, t0);
                    self.zero_extend(a);
                    self.push(depth - 1, a);
                }
            }
            // Every `int` is already sign-extended.
            ConvI8 | ConvI | ConvOvfI | ConvOvfI8 => {
                if float {
                    let a = self.pop(depth - 1, t0);
                    self.b.float_to_int(a, a, true);
                    self.push(depth - 1, a);
                }
            }
            ConvI4 | ConvU4 | ConvI1 | ConvI2 | ConvU1 | ConvU2 => {
                let a = self.pop(depth - 1, t0);
                if float {
                    // `(uint)3e9` does not fit a signed 32-bit conversion.
                    self.b.float_to_int(a, a, ins.op == ConvU4);
                    if ins.op == ConvU4 {
                        self.clamp(a, 0, u32::MAX as i64);
                    }
                }
                match ins.op {
                    ConvU1 | ConvU2 => {
                        self.b.imm(t2, if ins.op == ConvU1 { 0xFF } else { 0xFFFF });
                        self.b.binop(BinOp::And, a, a, t2);
                    }
                    ConvI1 | ConvI2 => {
                        let bits = if ins.op == ConvI1 { 56 } else { 48 };
                        self.b.imm(t1, bits);
                        self.b.binop(BinOp::Shl, a, a, t1);
                        self.b.imm(t1, bits);
                        self.b.binop(BinOp::Shr, a, a, t1);
                    }
                    _ => self.b.unop(UnOp::SignExtend32, a, a),
                }
                self.push(depth - 1, a);
            }
            ConvR4 | ConvR8 | ConvRUn => {
                if float {
                    let a = self.pop(depth - 1, t0);
                    if ins.op == ConvRUn {
                        self.zero_extend(a);
                    }
                    self.b.int_to_float(a, a);
                    self.push(depth - 1, a);
                }
                if ins.op == ConvR4 {
                    self.convert(depth - 1, Width::Round);
                }
            }

            Dup if top == Some(K::Opaque) => {
                let (from, to) = (Loc::Local(self.home(depth - 1)), Loc::Local(self.home(depth)));
                self.ask(Work::Copy { from, to }, 0, None);
            }
            Dup => {
                let a = self.pop(depth - 1, t0);
                self.push(depth, a);
            }

            Ceq | Cgt | CgtUn | Clt | CltUn => {
                let cond = match ins.op {
                    Ceq => Cond::Equal,
                    Cgt => Cond::Greater,
                    CgtUn => Cond::Above,
                    Clt => Cond::Less,
                    _ => Cond::Below,
                };
                let a = self.pop(depth - 2, t0);
                let b = self.pop(depth - 1, t1);
                let r = self.target(depth - 2);
                if float {
                    self.b.float_compare(cond, r, a, b);
                } else {
                    self.b.compare(cond, r, a, b);
                }
                self.push(depth - 2, r);
            }

            Br | BrS => self.b.jump(Label::Il(target(ins)?)),
            Brtrue | BrtrueS | Brfalse | BrfalseS => {
                let a = self.pop(depth - 1, t0);
                self.b.jump_zero(a, matches!(ins.op, Brtrue | BrtrueS), Label::Il(target(ins)?));
            }
            Beq | BeqS | BneUn | BneUnS | Bge | BgeS | Bgt | BgtS | Ble | BleS | Blt | BltS | BgeUn | BgeUnS
            | BgtUn | BgtUnS | BleUn | BleUnS | BltUn | BltUnS => {
                let cond = match ins.op {
                    Beq | BeqS => Cond::Equal,
                    BneUn | BneUnS => Cond::NotEqual,
                    Bge | BgeS => Cond::GreaterOrEqual,
                    Bgt | BgtS => Cond::Greater,
                    Ble | BleS => Cond::LessOrEqual,
                    Blt | BltS => Cond::Less,
                    BgeUn | BgeUnS => Cond::AboveOrEqual,
                    BgtUn | BgtUnS => Cond::Above,
                    BleUn | BleUnS => Cond::BelowOrEqual,
                    _ => Cond::Below,
                };
                let a = self.pop(depth - 2, t0);
                let b = self.pop(depth - 1, t1);
                let to = Label::Il(target(ins)?);
                if float {
                    self.b.float_jump_if(cond, a, b, to);
                } else {
                    self.b.jump_if(cond, a, b, to);
                }
            }
            // A value past the end falls through, and so does a negative one:
            // neither equals any case.
            Switch => {
                let a = self.pop(depth - 1, t0);
                for (n, to) in kinds::targets(ins).into_iter().enumerate() {
                    self.b.imm(t1, n as i64);
                    self.b.jump_if(Cond::Equal, a, t1, Label::Il(to));
                }
            }

            Ret if kinds::kind_of(self.plan.ret) == K::Opaque && !matches!(self.plan.ret, TypeSig::Void) => {
                let to = Loc::Local(self.plan.host.result());
                self.store_hosted(to, top.expect("noted with the return"), depth - 1);
                self.exit();
            }
            Ret => {
                if !matches!(self.plan.ret, TypeSig::Void) {
                    let a = self.pop(depth - 1, t0);
                    match (self.plan.words)(self.plan.ret) {
                        Some(words) => {
                            let result = self.incoming(TAIL_RESULT);
                            self.b.load(t1, Base::Args, result, Elem::I8);
                            self.copy(Base::Reg(t1), 0, Base::Reg(a), 0, words);
                        }
                        None => self.b.mov(B::RESULT, a),
                    }
                }
                self.exit();
            }

            Leave | LeaveS => {
                let to = target(ins)?;
                let clauses = self.b.frame().clauses;
                let crossed = self.plan.regions.crossed(at, to);
                for (clause, next) in &crossed {
                    let id = self.plan.regions.onward[*clause].iter().position(|n| n == next);
                    let id = id.expect("`Regions::new` saw this instruction") as i64 + 1;
                    self.b.imm(t0, id);
                    self.b.store(Base::Frame, clauses + 16 * *clause as i32 + 8, t0, Elem::I8);
                }
                let first = crossed.first().map_or(to, |(clause, _)| self.plan.regions.clauses[*clause].handler.0);
                self.b.jump(Label::Il(first));
            }
            Endfinally | Rethrow => {
                let clause = self.plan.regions.handling(at, ins.op == Rethrow);
                let clause = clause.ok_or_else(|| {
                    CompileError::Unsupported(format!("`{}` outside a handler", ins.op.name()))
                })?;
                let words = self.b.frame().clauses + 16 * clause as i32;
                if ins.op == Endfinally {
                    self.b.load(t0, Base::Frame, words + 8, Elem::I8);
                    for (i, next) in self.plan.regions.onward[clause].iter().enumerate() {
                        self.b.imm(t1, i as i64 + 1);
                        self.b.jump_if(Cond::Equal, t0, t1, Label::Il(*next));
                    }
                }
                let host = if ins.op == Rethrow { Arc::as_ptr(self.plan.host) as i64 } else { 0 };
                let record = Arg::Address(self.b.frame().record);
                let args = [self.sink(), Arg::Frame(words), Arg::Imm(host), record];
                self.b.call_helper(eh::raise_again as *const () as usize, &args);
                self.b.jump(self.out());
            }

            Ldlen => {
                let a = self.pop(depth - 1, t0);
                self.b.jump_zero(a, false, self.trap(alloc::TRAP_NULL));
                self.b.load(a, Base::Reg(a), alloc::DESC_LENGTH, Elem::I8);
                self.push(depth - 1, a);
            }
            LdelemI1 | LdelemU1 | LdelemI2 | LdelemU2 | LdelemI4 | LdelemU4 | LdelemI8 | LdelemR4 | LdelemR8
            | LdelemRef => {
                let index = self.element(depth - 2);
                let r = self.target(depth - 2);
                self.b.element_load(r, t3, index, element_of(ins.op));
                self.push(depth - 2, r);
                if ins.op == LdelemR4 {
                    self.convert(depth - 2, Width::Widen);
                }
                if let Some(k) = self.plan.kinds.from_handle.get(&at) {
                    self.handle_to_array(depth - 2, crossing(*k));
                }
            }
            StelemI1 | StelemI2 | StelemI4 | StelemI8 | StelemR4 | StelemR8 | StelemRef => {
                if ins.op == StelemR4 {
                    self.convert(depth - 1, Width::Narrow);
                }
                let index = self.element(depth - 3);
                let value = self.pop(depth - 1, t2);
                self.b.element_store(t3, index, value, element_of(ins.op));
            }
            LdindI1 | LdindU1 | LdindI2 | LdindU2 | LdindI4 | LdindU4 | LdindI8 | LdindR8 => {
                let a = self.pop(depth - 1, t0);
                self.b.load(a, Base::Reg(a), 0, element_of(ins.op));
                self.push(depth - 1, a);
            }
            StindI1 | StindI2 | StindI4 | StindI8 | StindR8 => {
                let a = self.pop(depth - 2, t0);
                let v = self.pop(depth - 1, t1);
                self.b.store(Base::Reg(a), 0, v, element_of(ins.op));
            }

            other => return Err(CompileError::Unsupported(format!("`{}`", other.name()))),
        }
        Ok(())
    }

    /// Between a `float`'s bits and the double it is worked on as.
    fn convert(&mut self, depth: usize, how: Width) {
        let r = self.pop(depth, Self::T0);
        self.b.float_width(how, r, r);
        self.push(depth, r);
    }

    /// `ldloc` and `ldarg`.
    fn read(&mut self, ins: &Instruction, next: Option<&Instruction>, slot: Slot, depth: usize) {
        let r = self.target(depth);
        match slot {
            Slot::Hosted(from, K::Opaque) => {
                let to = Loc::Local(self.home(depth));
                return self.ask(Work::Copy { from, to }, 0, None);
            }
            Slot::Hosted(from, k) => {
                let area = self.area(ins);
                self.ask(Work::Load { from, kind: crossing(k) }, 0, area);
                return self.push(depth, B::RESULT);
            }
            Slot::Pinned(from) => return self.push(depth, from),
            Slot::Word(base, at, elem) => self.b.load(r, base, at, elem),
            Slot::Shared(at) => self.b.load(r, Base::Args, at, Elem::I8),
            Slot::Area(from, words) => {
                let at = match self.area(ins) {
                    // A copy: the variable may change before this value is used.
                    Some(to) => {
                        self.copy(Base::Frame, to, Base::Frame, from, words);
                        to
                    }
                    None => {
                        debug_assert!(consumed_at_once(self.plan, next));
                        from
                    }
                };
                self.b.address(r, Base::Frame, at);
            }
        }
        self.push(depth, r);
    }

    /// `stloc` and `starg`. `top` is what is stored, where that has to be said.
    fn write(&mut self, slot: Slot, depth: usize, top: Option<K>) {
        if let Slot::Hosted(to, k) = slot {
            // A typed variable's value was made that type on the way.
            let k = if k == K::Opaque { top.expect("noted with the store") } else { k };
            return self.store_hosted(to, k, depth);
        }
        let r = self.pop(depth, Self::T0);
        match slot {
            Slot::Hosted(..) => unreachable!("dealt with above"),
            Slot::Pinned(to) => self.b.mov(to, r),
            Slot::Word(base, at, _) => self.b.store(base, at, r, Elem::I8),
            Slot::Area(at, words) => self.copy(Base::Frame, at, Base::Reg(r), 0, words),
            Slot::Shared(_) => unreachable!("`lay_out` gives an argument that is written its own words"),
        }
    }

    /// Keeps the low 32 bits. Clobbers the third temporary.
    fn zero_extend(&mut self, r: Reg) {
        self.b.imm(Self::T2, 0xFFFF_FFFF);
        self.b.binop(BinOp::And, r, r, Self::T2);
    }

    /// Brings `r` into a range. Clobbers the second temporary.
    fn clamp(&mut self, r: Reg, low: i64, high: i64) {
        for (bound, inside) in [(low, Cond::GreaterOrEqual), (high, Cond::LessOrEqual)] {
            let fine = self.b.code().fresh();
            self.b.imm(Self::T1, bound);
            self.b.jump_if(inside, r, Self::T1, fine);
            self.b.mov(r, Self::T1);
            self.b.code().bind(fine);
        }
    }

    /// Traps when `r` is outside a range. Clobbers the second temporary.
    fn check_range(&mut self, r: Reg, low: i64, high: i64) {
        for (bound, outside) in [(low, Cond::Less), (high, Cond::Greater)] {
            self.b.imm(Self::T1, bound);
            self.b.jump_if(outside, r, Self::T1, self.trap(alloc::TRAP_OVERFLOW));
        }
    }

    /// Traps on what a signed division cannot answer: a zero divisor, and the
    /// most negative number divided by -1. One machine here faults on both and
    /// the other two make something up.
    fn check_quotient(&mut self, lhs: Reg, rhs: Reg, int32: bool) {
        let t2 = Self::T2;
        self.b.jump_zero(rhs, false, self.trap(alloc::TRAP_DIVIDE_BY_ZERO));
        let fine = self.b.code().fresh();
        self.b.imm(t2, -1);
        self.b.jump_if(Cond::NotEqual, rhs, t2, fine);
        self.b.imm(t2, if int32 { i32::MIN as i64 } else { i64::MIN });
        self.b.jump_if(Cond::Equal, lhs, t2, self.trap(alloc::TRAP_OVERFLOW));
        self.b.code().bind(fine);
    }

    /// A helper that could not read a struct answers with no address, which
    /// nothing may follow.
    fn check_struct(&mut self, place: &Place) {
        if place.words.is_some() {
            self.b.jump_zero(B::RESULT, false, self.told());
        }
    }

    fn handle_to_array(&mut self, depth: usize, kind: i64) {
        let r = self.pop(depth, Self::T0);
        let x = self.scratch(0);
        self.b.store(Base::Frame, x, r, Elem::I8);
        let sink = self.sink();
        self.b.call_helper(alloc::array_of as *const () as usize, &[sink, Arg::Frame(x), Arg::Imm(kind)]);
        self.push(depth, B::RESULT);
    }

    /// Emits an instruction whose meaning came from metadata.
    fn act(&mut self, ins: &Instruction, action: &Action, depth: usize) -> Result<(), CompileError> {
        let (t0, t1, t2) = (Self::T0, Self::T1, Self::T2);
        let sink = self.sink();
        let area = self.area(ins);
        // Where a helper that produces a struct puts it.
        let out = area.map_or(Arg::Imm(0), Arg::Address);
        let (x, y) = (self.scratch(0), self.scratch(1));
        match action {
            Action::Nothing => {}

            Action::LoadField { slot, place } => {
                let receiver = self.pop(depth - 1, t0);
                self.b.jump_zero(receiver, false, self.trap(alloc::TRAP_NULL));
                self.b.store(Base::Frame, x, receiver, Elem::I8);
                self.b.call_helper(
                    alloc::field_load as *const () as usize,
                    &[sink, Arg::Frame(x), Arg::Imm(*slot as i64), Arg::Imm(place.kind), out],
                );
                self.check_struct(place);
                self.push(depth - 1, B::RESULT);
            }
            Action::StoreField { slot, place } => {
                let receiver = self.pop(depth - 2, t0);
                let value = self.pop(depth - 1, t1);
                self.b.jump_zero(receiver, false, self.trap(alloc::TRAP_NULL));
                self.b.store(Base::Frame, x, receiver, Elem::I8);
                self.b.store(Base::Frame, y, value, Elem::I8);
                self.b.call_helper(
                    alloc::field_store as *const () as usize,
                    &[sink, Arg::Frame(x), Arg::Imm(*slot as i64), Arg::Imm(place.kind), Arg::Frame(y)],
                );
            }
            Action::LoadStatic { field, place } => {
                self.b.call_helper(
                    alloc::static_load as *const () as usize,
                    &[sink, Arg::Imm(*field), Arg::Imm(place.kind), out],
                );
                self.check_struct(place);
                self.push(depth, B::RESULT);
            }
            Action::StoreStatic { field, place } => {
                let value = self.pop(depth - 1, t0);
                self.b.store(Base::Frame, x, value, Elem::I8);
                self.b.call_helper(
                    alloc::static_store as *const () as usize,
                    &[sink, Arg::Imm(*field), Arg::Imm(place.kind), Arg::Frame(x)],
                );
            }

            // The address on the stack is a struct's, whether the program had
            // its value or a pointer to it.
            Action::LoadWord { word, elem, place } => {
                let from = self.pop(depth - 1, t0);
                let r = self.target(depth - 1);
                match (place.words, area) {
                    (Some(words), Some(to)) => {
                        self.copy(Base::Frame, to, Base::Reg(from), 8 * *word as i32, words);
                        self.b.address(r, Base::Frame, to);
                    }
                    _ => self.b.load(r, Base::Reg(from), 8 * *word as i32, *elem),
                }
                self.push(depth - 1, r);
                // A struct keeps an array as its handle.
                if alloc::is_array(place.kind) {
                    self.handle_to_array(depth - 1, place.kind);
                }
            }
            Action::StoreWord { word, place } => {
                if alloc::is_array(place.kind) {
                    self.array_to_handle(depth - 1);
                }
                let to = self.pop(depth - 2, t0);
                let value = self.pop(depth - 1, t1);
                match place.words {
                    Some(words) => self.copy(Base::Reg(to), 8 * *word as i32, Base::Reg(value), 0, words),
                    None => self.b.store(Base::Reg(to), 8 * *word as i32, value, Elem::I8),
                }
            }
            Action::WordAddress { word } => {
                let from = self.pop(depth - 1, t0);
                let r = self.target(depth - 1);
                self.b.address(r, Base::Reg(from), 8 * *word as i32);
                self.push(depth - 1, r);
            }
            Action::LoadObject { words } => {
                let from = self.pop(depth - 1, t0);
                let to = area.expect("a struct has an area");
                self.copy(Base::Frame, to, Base::Reg(from), 0, *words);
                let r = self.target(depth - 1);
                self.b.address(r, Base::Frame, to);
                self.push(depth - 1, r);
            }
            Action::StoreObject { words } => {
                let to = self.pop(depth - 2, t0);
                let from = self.pop(depth - 1, t1);
                self.copy(Base::Reg(to), 0, Base::Reg(from), 0, *words);
            }
            Action::Clear { words } => {
                let to = self.pop(depth - 1, t0);
                self.b.imm(t1, 0);
                for i in 0..*words as i32 {
                    self.b.store(Base::Reg(to), 8 * i, t1, Elem::I8);
                }
            }

            Action::Call { callee, args, returns, null_check } => {
                if *null_check {
                    let receiver = self.pop(depth - args, t0);
                    self.b.jump_zero(receiver, false, self.trap(alloc::TRAP_NULL));
                }
                self.pass(depth, *args, 0);
                let retry = self.retry(ins, depth, 0, false);
                self.call(Target::Known(*callee), *args, area, retry);
                self.push_result(depth - args, *returns, area);
            }
            Action::Literal { cell } => {
                let r = self.target(depth);
                let known = self.b.code().fresh();
                // SAFETY: `cells` has one for each literal.
                let address = unsafe { self.plan.cells.add(*cell) } as i64;
                self.b.imm(r, address);
                self.b.load(r, Base::Reg(r), 0, Elem::I8);
                self.push(depth, r);
                self.b.jump_zero(r, true, known);
                let token = Arg::Imm(self.plan.literals[*cell].0 as i64);
                let assembly = Arg::Imm(self.plan.assembly);
                self.b.call_helper(
                    alloc::literal as *const () as usize,
                    &[sink, assembly, token, Arg::Imm(address)],
                );
                self.b.jump_zero(B::RESULT, false, self.told());
                self.push(depth, B::RESULT);
                self.b.code().bind(known);
            }
            Action::Virtual { site, args, returns } => {
                let receiver = self.pop(depth - args, t0);
                self.b.jump_zero(receiver, false, self.trap(alloc::TRAP_NULL));
                self.b.store(Base::Frame, x, receiver, Elem::I8);
                self.pass(depth, *args, 0);
                let table = Arg::Incoming(self.n + TAIL_TABLE);
                let site = &*self.plan.sites[*site] as *const Site as i64;
                self.b.call_helper(
                    alloc::dispatch as *const () as usize,
                    &[sink, Arg::Frame(x), Arg::Imm(site), table],
                );
                self.b.store(Base::Frame, x, B::RESULT, Elem::I8);
                let retry = self.retry(ins, depth, 0, false);
                self.call(Target::Entry(x), *args, area, retry);
                self.push_result(depth - args, *returns, area);
            }
            Action::Constant { cases } => {
                let receiver = self.pop(depth - 1, t0);
                self.b.jump_zero(receiver, false, self.trap(alloc::TRAP_NULL));
                self.b.store(Base::Frame, x, receiver, Elem::I8);
                self.b.call_helper(alloc::type_of as *const () as usize, &[sink, Arg::Frame(x)]);
                self.b.mov(t1, B::RESULT);
                let r = self.target(depth - 1);
                let done = self.b.code().fresh();
                for (ty, value) in cases {
                    self.b.imm(r, *value);
                    self.b.imm(t2, *ty);
                    self.b.jump_if(Cond::Equal, t1, t2, done);
                }
                // A type loaded since. The interpreter knows what it answers.
                if let Some(retry) = self.retry(ins, depth, 0, false) {
                    let outgoing = self.b.frame().outgoing;
                    self.b.load(t0, Base::Frame, x, Elem::I8);
                    self.b.store(Base::Frame, outgoing, t0, Elem::I8);
                    self.ask(retry.work, retry.words, None);
                    self.b.mov(r, B::RESULT);
                } else {
                    self.b.jump(self.trap(alloc::TRAP_DISPATCH));
                }
                self.b.code().bind(done);
                self.push(depth - 1, r);
            }

            Action::NewStruct { callee, args, words } => {
                let n = args - 1;
                let to = area.expect("a struct has an area");
                self.pass(depth, n, 1);
                self.b.imm(t0, 0);
                for i in 0..*words as i32 {
                    self.b.store(Base::Frame, to + 8 * i, t0, Elem::I8);
                }
                self.b.address(t0, Base::Frame, to);
                self.pass_word(0, t0);
                let retry = self.retry(ins, depth, 1, false);
                self.call(Target::Known(*callee), *args, None, retry);
                let r = self.target(depth - n);
                self.b.address(r, Base::Frame, to);
                self.push(depth - n, r);
            }
            Action::NewObject { class, constructor } => {
                // The arguments go first: the object takes the first one's
                // stack slot, which is where `newobj` leaves it, and which
                // keeps it in this frame while its constructor runs.
                let n = constructor.map_or(0, |(_, args)| args - 1);
                self.pass(depth, n, 1);
                self.b.call_helper(alloc::alloc_object as *const () as usize, &[sink, Arg::Imm(*class)]);
                self.b.jump_zero(B::RESULT, false, self.told());
                if constructor.is_some() {
                    self.pass_word(0, B::RESULT);
                }
                self.push(depth - n, B::RESULT);
                if let Some((callee, args)) = constructor {
                    let retry = self.retry(ins, depth, 1, true);
                    self.call(Target::Known(*callee), *args, None, retry);
                }
            }
            Action::NewArray { kind } => {
                let length = self.pop(depth - 1, t0);
                // The program's mistake, not the heap's.
                self.b.imm(t1, 0);
                self.b.jump_if(Cond::Less, length, t1, self.trap(alloc::TRAP_OVERFLOW));
                self.b.store(Base::Frame, x, length, Elem::I8);
                self.b.call_helper(
                    alloc::alloc_array as *const () as usize,
                    &[sink, Arg::Imm(*kind), Arg::Frame(x)],
                );
                self.b.jump_zero(B::RESULT, false, self.told());
                self.push(depth - 1, B::RESULT);
            }
            Action::Pure(pure) => self.pure(*pure, depth),
            Action::Box { ty, kind } | Action::Unbox { ty, kind } => {
                let value = self.pop(depth - 1, t0);
                self.b.store(Base::Frame, x, value, Elem::I8);
                let makes = matches!(action, Action::Box { .. });
                let helper = if makes { alloc::make_box as *const () } else { alloc::open_box as *const () };
                self.b.call_helper(helper as usize, &[sink, Arg::Frame(x), Arg::Imm(*kind), Arg::Imm(*ty)]);
                if !makes {
                    self.check_trap();
                }
                self.push(depth - 1, B::RESULT);
            }
            Action::Cast { ty, must } => {
                let object = self.pop(depth - 1, t0);
                self.b.store(Base::Frame, x, object, Elem::I8);
                self.b.call_helper(
                    alloc::is_instance as *const () as usize,
                    &[sink, Arg::Frame(x), Arg::Imm(*ty)],
                );
                // Null casts to anything and is an instance of nothing, which
                // comes to the same answer.
                if *must {
                    let fine = self.b.code().fresh();
                    self.b.jump_zero(B::RESULT, true, fine);
                    self.b.load(t1, Base::Frame, x, Elem::I8);
                    self.b.jump_zero(t1, true, self.trap(alloc::TRAP_CAST));
                    self.b.code().bind(fine);
                }
                self.push(depth - 1, B::RESULT);
            }
            Action::ElementAddress { width } => {
                let index = self.element(depth - 2);
                let r = self.target(depth - 2);
                self.b.element_address(r, Self::T3, index, *width);
                self.push(depth - 2, r);
            }
        }
        Ok(())
    }
}

/// Where [`Walk::call`] goes.
#[derive(Clone, Copy)]
enum Target {
    Known(Callee),
    /// The call-table entry whose address is at a frame offset.
    Entry(i32),
}

/// How a stack slot's value crosses to the interpreter and back.
fn crossing(k: K) -> i64 {
    match k {
        K::I32 => alloc::KIND_I4,
        K::I64 => alloc::KIND_I8,
        K::N => alloc::KIND_NATIVE,
        K::F | K::S => alloc::KIND_R8,
        K::Ref | K::Null => alloc::KIND_REF,
        K::Arr(0, of) => alloc::KIND_ARRAY + of as i64,
        // Its elements are arrays, which are references.
        K::Arr(..) => alloc::KIND_ARRAY,
        K::St(layout) => alloc::KIND_STRUCT + layout as i64,
        // `kinds` never lets an address of ours across.
        K::Opaque | K::Addr(_) => alloc::KIND_OPAQUE,
    }
}

/// The access an array or pointer opcode performs.
fn element_of(op: Op) -> Elem {
    match op {
        Op::LdelemI1 | Op::LdindI1 => Elem::I1,
        Op::LdelemU1 | Op::LdindU1 | Op::StelemI1 | Op::StindI1 => Elem::U1,
        Op::LdelemI2 | Op::LdindI2 => Elem::I2,
        Op::LdelemU2 | Op::LdindU2 | Op::StelemI2 | Op::StindI2 => Elem::U2,
        // A `float`'s bits, on the way to and from [`Walk::convert`].
        Op::LdelemI4 | Op::LdelemU4 | Op::LdindI4 | Op::LdindU4 | Op::StelemI4 | Op::StindI4 | Op::LdelemR4
        | Op::StelemR4 => Elem::I4,
        // A double and a handle are eight bytes, moved as they are.
        _ => Elem::I8,
    }
}

/// The value a constant instruction pushes. A double is its bit pattern, and
/// null is the zero handle.
fn constant(ins: &Instruction) -> Result<i64, CompileError> {
    use Op::*;
    Ok(match (ins.op, &ins.operand) {
        (LdcI4M1, _) => -1,
        (LdcI40 | Ldnull, _) => 0,
        (LdcI41, _) => 1,
        (LdcI42, _) => 2,
        (LdcI43, _) => 3,
        (LdcI44, _) => 4,
        (LdcI45, _) => 5,
        (LdcI46, _) => 6,
        (LdcI47, _) => 7,
        (LdcI48, _) => 8,
        (LdcI4S | LdcI4, operand) if operand.as_i32().is_some() => operand.as_i32().unwrap_or(0) as i64,
        (LdcI8, Operand::I64(v)) => *v,
        (LdcR4 | LdcR8, Operand::F64(v)) => v.to_bits() as i64,
        _ => return Err(CompileError::Unsupported("a constant without a value".into())),
    })
}

fn target(ins: &Instruction) -> Result<u32, CompileError> {
    ins.operand.as_target().ok_or_else(|| CompileError::Unsupported("a branch without a target".into()))
}

/// Where a method can stop for a collection, and `None` if some loop cannot.
///
/// At the top of every loop, because a loop is the only way a compiled method
/// can keep another thread waiting; and at the start of a method that both
/// allocates and calls, because recursion allocates without a loop. A loop
/// entered with values on the evaluation stack is declined: C# compilers never
/// write one, and a struct value's area could be reused under it.
pub fn safepoints(
    instructions: &[Instruction],
    analysis: &MethodAnalysis,
    allocates: bool,
    calls: bool,
) -> Option<BTreeSet<u32>> {
    let mut sites = BTreeSet::new();
    for ins in instructions.iter().filter(|i| analysis.depth_at.contains_key(&i.offset)) {
        for target in kinds::targets(ins).into_iter().filter(|t| *t <= ins.offset) {
            if analysis.depth_at.get(&target).copied().unwrap_or(0) != 0 {
                return None;
            }
            sites.insert(target);
        }
    }
    if allocates && calls {
        sites.extend(instructions.first().map(|i| i.offset));
    }
    Some(sites)
}

//! What every evaluation-stack slot holds, instruction by instruction.
//!
//! IL does not say what an instruction works on: `add` is one opcode for `int`,
//! `long` and `double`, and `stloc` moves a handle and an array descriptor
//! alike. The types that *reached* the instruction decide, and this pass
//! recovers them with one walk over the stream.
//!
//! It answers four questions the walk that emits code has to ask:
//!
//! * is this arithmetic on doubles ([`Kinds::is_float_op`])?
//! * is it on `int`s, whose results are narrowed back to 32 bits
//!   ([`Kinds::is_int32`]) -- `int.MaxValue + 1` is `int.MinValue`, and a hash
//!   kept as `h * 31 + c` in a 64-bit register comes out different?
//! * is it known to be on 64-bit values ([`Kinds::is_int64`]), which unsigned
//!   division and `conv.u8` must know rather than assume?
//! * is an array being handed to something that expects an object
//!   ([`Kinds::to_handle`])? An array is a descriptor's address in compiled code
//!   and a handle everywhere else, and C# writes no conversion between them:
//!   `object o = numbers` is a bare `ldloc`, `stloc`.
//!
//! * is this instruction one compiled code can do at all, on these operands
//!   ([`Kinds::given`])? What it cannot is the interpreter's.
//!
//! # It does not guess
//!
//! Every way of being wrong here is silent: a double's bit pattern added as an
//! integer is a number, and a descriptor's address used as a handle names some
//! other object. So an opcode this does not model, or one that meets operands
//! it does not take, is given to the interpreter, which looks at the values
//! themselves; and two paths that disagree are an error, and the method is
//! interpreted. This pass replaced two that each followed part of the story and
//! left the rest unknown, and what they left unknown is where the wrong answers
//! were -- `A * B / 7` on two `int` fields was computed in 64 bits, because
//! neither knew what `ldfld` pushes.
//!
//! # Addresses the interpreter sees
//!
//! A managed pointer is a machine address in compiled code and a path to a
//! variable in the interpreter. Handing one over would mean copying what it
//! points at and copying it back, and the two could come apart in between. So
//! it never happens: when an instruction for the interpreter takes the address
//! of a variable, the variable itself moves to the hosted frame
//! ([`Stop::Expose`]), and the question is asked again.

#[allow(unused_imports)]
use crate::alloc;
use crate::prelude::*;
use crate::verify::MethodAnalysis;
use rustclr_core::opcode::{Instruction, Op, Operand};
use rustclr_metadata::{Token, TypeSig};

/// Where a managed pointer came from.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum Src {
    /// The address of this local, or the reference it holds.
    Local(usize),
    Arg(usize),
    /// Made by the instruction here.
    At(u32),
    /// One of several.
    Unclear,
}

/// What a slot holds.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum K {
    I32,
    I64,
    /// A native int: the same word as an `I64`, but the runtime's native halves
    /// take one where they do not take the other.
    N,
    /// A double.
    F,
    /// A `float`: a double that has been rounded, as in the interpreter.
    /// Arithmetic on it rounds again.
    S,
    /// A handle.
    Ref,
    /// The null constant: a handle or an array, whichever it meets.
    Null,
    /// The address of an array's descriptor, how many levels of array are
    /// inside it -- `int[]` is zero, `int[][]` one -- and what is in the
    /// innermost, as [`alloc::element_code`] has it.
    Arr(u8, u8),
    /// A managed pointer to something compiled code holds.
    Addr(Src),
    /// A struct value: the address of words with this layout.
    St(u32),
    /// A value only the interpreter can look inside, at this stack depth's
    /// home in the hosted frame.
    Opaque,
}

/// The stack effect of an instruction whose types come from metadata rather
/// than from its opcode: a call, a field access, anything naming a type.
#[derive(Debug, Clone, Default)]
pub struct Effect {
    /// What it pops, deepest first.
    pub pops: Vec<TypeSig>,
    pub push: Option<TypeSig>,
    /// Why the interpreter has to do it whatever the operands are, if it does.
    pub given: Option<String>,
}

/// An instruction the interpreter runs for compiled code.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Given {
    /// Its operands, deepest first.
    pub operands: Vec<K>,
    pub push: Option<K>,
    /// What stood in the way of compiling it.
    pub why: String,
}

/// Why [`infer`] stopped.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Stop {
    /// The interpreter is shown an address of this, so it has to live in the
    /// hosted frame -- or, if an instruction made it, the interpreter has to
    /// run that instruction too. Asking again with it there gets further.
    Expose(Src),
    /// The interpreter would have to run the instruction here, for this reason,
    /// and cannot: see [`Body::bound`].
    Bound(u32, String),
    /// Paths that meet here leave different things in this stack slot, all of
    /// which can be made into this. Asking again with that settled gets
    /// further.
    Settle(u32, usize, K),
    /// The method stays interpreted.
    Decline(String),
}

/// The variables of a method, as declared, and which of them live in the
/// hosted frame although compiled code could hold them.
#[derive(Debug, Default, Clone)]
pub struct Variables {
    pub args: Vec<TypeSig>,
    pub locals: Vec<TypeSig>,
    pub hosted_args: BTreeSet<usize>,
    pub hosted_locals: BTreeSet<usize>,
    /// Instructions whose result the interpreter is shown an address in.
    pub given: BTreeSet<u32>,
    /// What a stack slot holds where paths meet, by offset and depth, where
    /// they do not agree by themselves ([`Stop::Settle`]).
    pub settled: BTreeMap<(u32, usize), K>,
}

impl Variables {
    /// Moves what [`Stop::Expose`] names. `false` if that is not possible.
    pub fn expose(&mut self, src: Src) -> bool {
        match src {
            Src::Local(n) => self.hosted_locals.insert(n),
            Src::Arg(n) => self.hosted_args.insert(n),
            Src::At(offset) => self.given.insert(offset),
            Src::Unclear => false,
        }
    }

    pub fn is_hosted(&self, is_arg: bool, n: usize) -> bool {
        let (sigs, hosted) =
            if is_arg { (&self.args, &self.hosted_args) } else { (&self.locals, &self.hosted_locals) };
        hosted.contains(&n) || sigs.get(n).is_none_or(|s| kind_of(s) == K::Opaque)
    }

    /// What reading a variable pushes.
    pub(crate) fn read(&self, is_arg: bool, n: usize) -> K {
        let sigs = if is_arg { &self.args } else { &self.locals };
        let hosted = if is_arg { &self.hosted_args } else { &self.hosted_locals };
        match sigs.get(n).map_or(K::Opaque, kind_of) {
            K::Addr(_) if hosted.contains(&n) => K::Opaque,
            K::Addr(_) => K::Addr(if is_arg { Src::Arg(n) } else { Src::Local(n) }),
            k => k,
        }
    }
}

/// What [`infer`] found, by IL offset.
#[derive(Debug, Default, Clone)]
pub struct Kinds {
    float_ops: BTreeSet<u32>,
    single_ops: BTreeSet<u32>,
    int32_ops: BTreeSet<u32>,
    int64_ops: BTreeSet<u32>,
    /// Operands to turn from a descriptor into a handle before the
    /// instruction runs, counted down from the top of the stack.
    pub to_handle: BTreeMap<u32, Vec<usize>>,
    /// `ldelem.ref`s that read an array out of an array. Elements are handles,
    /// so what comes out has to become a descriptor.
    pub from_handle: BTreeMap<u32, K>,
    /// The other way about: operands that are handles where an array is wanted,
    /// because the type they were given said less than the program knows.
    pub to_array: BTreeMap<u32, Vec<(usize, K)>>,
    /// Operands to read out of their homes before the instruction runs, counted
    /// down from the top of the stack, and what they are read as.
    pub from_home: BTreeMap<u32, Vec<(usize, K)>>,
    /// Stack slots to convert before a branch, or after an instruction that
    /// falls into a place other paths reach: the slot, what it holds and what
    /// everybody agreed on there.
    pub before: BTreeMap<u32, Vec<(usize, K, K)>>,
    pub after: BTreeMap<u32, Vec<(usize, K, K)>>,
    /// What the interpreter does.
    pub given: BTreeMap<u32, Given>,
    /// What an instruction that stores into the hosted frame stores, and what
    /// a `dup` copies.
    pub top: BTreeMap<u32, K>,
    /// The operands and result of every call compiled code makes, in case the
    /// interpreter has to make it after all.
    pub calls: BTreeMap<u32, Given>,
}

impl Kinds {
    /// Whether the instruction at `offset` works on doubles.
    pub fn is_float_op(&self, offset: u32) -> bool {
        self.float_ops.contains(&offset)
    }

    /// Whether that instruction's result is a `float`.
    pub fn is_single(&self, offset: u32) -> bool {
        self.single_ops.contains(&offset)
    }

    /// Whether the integer instruction at `offset` works on `int`s.
    pub fn is_int32(&self, offset: u32) -> bool {
        self.int32_ops.contains(&offset)
    }

    /// Whether the instruction at `offset` works on 64-bit integers.
    pub fn is_int64(&self, offset: u32) -> bool {
        self.int64_ops.contains(&offset)
    }
}

/// What a resolved signature puts in a slot; see [`crate::sigs`]. The source of
/// a managed pointer is not something a signature knows.
pub fn kind_of(sig: &TypeSig) -> K {
    use TypeSig as T;
    match sig {
        T::Boolean | T::Char | T::I1 | T::U1 | T::I2 | T::U2 | T::I4 | T::U4 => K::I32,
        T::I8 | T::U8 => K::I64,
        T::R4 => K::S,
        T::R8 => K::F,
        T::Object => K::Ref,
        T::SzArray(inner) => match kind_of(inner) {
            K::Arr(depth, of) => K::Arr(depth.saturating_add(1), of),
            _ => K::Arr(0, alloc::element_code(inner)),
        },
        T::ByRef(_) => K::Addr(Src::Unclear),
        T::ValueType(Token(n)) => K::St(*n),
        _ => K::Opaque,
    }
}

/// What a value has to become on its way into a place of another kind.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Fit {
    AsIs,
    /// An array where an object is wanted.
    ToHandle,
    /// The opposite.
    ToArray,
}

/// How a value moves into a place of kind `to`; `None` when it does not fit.
fn fits(from: K, to: K) -> Option<Fit> {
    match (from, to) {
        (a, b) if a == b => Some(Fit::AsIs),
        (K::Addr(_), K::Addr(_)) => Some(Fit::AsIs),
        // `int` where a native int is wanted: every `int` here is already
        // sign-extended to 64 bits, which is what the conversion would do.
        (K::I32 | K::I64 | K::N, K::I64 | K::N) => Some(Fit::AsIs),
        // Rounding is what `conv.r4` is for.
        (K::F | K::S, K::F | K::S) => Some(Fit::AsIs),
        (K::Null, K::Ref | K::Arr(..)) => Some(Fit::AsIs),
        (K::Arr(..), K::Ref) => Some(Fit::ToHandle),
        (K::Ref, K::Arr(..)) => Some(Fit::ToArray),
        // `object[] o = jagged`: the same descriptor, whose elements are now
        // just objects. An `int[]` and a `uint[]` are one type to the runtime.
        (K::Arr(a, _), K::Arr(b, _)) if a >= b => Some(Fit::AsIs),
        // A field of a struct is read through its address or off its value.
        (K::St(_), K::Addr(_)) => Some(Fit::AsIs),
        _ => None,
    }
}

/// What two paths meeting at one instruction agree on.
fn join(a: K, b: K) -> Option<K> {
    match (a, b) {
        (a, b) if a == b => Some(a),
        (K::Null, x @ (K::Ref | K::Arr(..))) | (x @ (K::Ref | K::Arr(..)), K::Null) => Some(x),
        (K::Arr(a, _), K::Arr(b, _)) if a == b => Some(K::Arr(a, 0)),
        (K::Addr(_), K::Addr(_)) => Some(K::Addr(Src::Unclear)),
        (K::F | K::S, K::F | K::S) => Some(K::F),
        (K::I64 | K::N, K::I64 | K::N) => Some(K::N),
        _ => None,
    }
}

/// What both can be turned into, if [`join`] finds no common ground: C#'s
/// `list ?? Array.Empty<object>()` is an object on one path and an array on the
/// other, and nothing in the IL says so.
fn common(a: K, b: K) -> Option<K> {
    match (a, b) {
        (K::Addr(_), _) | (_, K::Addr(_)) => None,
        (K::Opaque, _) | (_, K::Opaque) => Some(K::Opaque),
        (K::Arr(..) | K::Ref, K::Arr(..) | K::Ref) => Some(K::Ref),
        (K::I32 | K::I64 | K::N, K::I32 | K::I64 | K::N) => Some(wider(a, b)),
        _ => None,
    }
}

/// What integer arithmetic on two kinds, not both `int`, makes.
fn wider(a: K, b: K) -> K {
    if a == K::N || b == K::N { K::N } else { K::I64 }
}

type Stack = Vec<K>;

/// A method as [`infer`] sees it.
pub struct Body<'a> {
    pub instructions: &'a [Instruction],
    pub analysis: &'a MethodAnalysis,
    pub variables: &'a Variables,
    pub ret: &'a TypeSig,
    pub effects: &'a BTreeMap<u32, Effect>,
    /// Where exception handlers start, and what is on the stack there.
    pub handlers: &'a [(u32, Option<K>)],
    /// Whether the interpreter cannot run an instruction outside its method's
    /// own frame: one that came out of an inlined method, whose tokens and
    /// variables are not this method's.
    pub bound: &'a dyn Fn(u32) -> bool,
}

/// Follows the instructions, whose signatures are already resolved.
pub fn infer(body: &Body<'_>) -> Result<Kinds, Stop> {
    let mut out = Kinds::default();
    let mut stack: Stack = Vec::new();
    let mut at_target: BTreeMap<u32, Stack> =
        body.handlers.iter().map(|(at, k)| (*at, k.iter().copied().collect())).collect();
    let mut falls_in = true;

    let joined: BTreeSet<u32> = body.instructions.iter().flat_map(targets).collect();

    for (i, ins) in body.instructions.iter().enumerate() {
        // Dead code: nothing reaches it and nothing is emitted for it.
        let Some(&depth) = body.analysis.depth_at.get(&ins.offset) else {
            falls_in = false;
            continue;
        };
        if let Some(arriving) = at_target.get(&ins.offset) {
            stack = if falls_in { merge(&stack, arriving, ins.offset)? } else { arriving.clone() };
        } else if !falls_in {
            stack = Vec::new();
        }
        if stack.len() != depth.max(0) as usize {
            return Err(Stop::Decline(format!("a stack this pass cannot follow at IL_{:04X}", ins.offset)));
        }
        let is_joined = joined.contains(&ins.offset);
        if is_joined {
            // For a branch back to here.
            at_target.insert(ins.offset, stack.clone());
        }

        let dropped = body.instructions.get(i + 1).is_some_and(|n| n.op == Op::Pop && !joined.contains(&n.offset));
        let mut s = Step { ins, body, out: &mut out, stack: stack.clone(), falls_in: true, dropped };
        let effect = body.effects.get(&ins.offset);
        let native = match effect.and_then(|e| e.given.clone()) {
            Some(why) => Err(Stop::Decline(why)),
            None if body.variables.given.contains(&ins.offset) => {
                Err(Stop::Decline(format!("a pointer `{}` makes for the interpreter", ins.op.name())))
            }
            None => s.native(effect),
        };
        match native {
            Ok(()) => {}
            Err(stop @ (Stop::Expose(_) | Stop::Bound(..) | Stop::Settle(..))) => return Err(stop),
            Err(Stop::Decline(why)) => {
                // What the attempt noted about it is not so.
                s.forget();
                s.stack.clone_from(&stack);
                s.give(effect, why)?;
            }
        }
        (falls_in, stack) = (s.falls_in, s.stack);
        let targets = targets(ins);
        for target in &targets {
            agree(body, *target, &mut stack, out.before.entry(ins.offset).or_default())?;
        }
        // What falls into the next instruction is made ready behind this one,
        // or, if that has already branched, before it.
        if let Some(next) = body.instructions.get(i + 1).filter(|n| falls_in && joined.contains(&n.offset)) {
            let place = if targets.is_empty() { &mut out.after } else { &mut out.before };
            agree(body, next.offset, &mut stack, place.entry(ins.offset).or_default())?;
        }
        for target in targets {
            let arriving = match at_target.get(&target) {
                // What was said about the code there, on the way to here, was
                // said about that stack.
                Some(seen) if target <= ins.offset => {
                    let both = merge(seen, &stack, target)?;
                    if let Some(d) = (0..both.len()).find(|d| both[*d] != seen[*d]) {
                        return Err(Stop::Settle(target, d, both[d]));
                    }
                    both
                }
                Some(existing) => merge(existing, &stack, target)?,
                None => stack.clone(),
            };
            at_target.insert(target, arriving);
        }
    }
    Ok(out)
}

/// Turns what is on the stack into what was settled on at `target`, noting how.
fn agree(body: &Body<'_>, target: u32, stack: &mut Stack, how: &mut Vec<(usize, K, K)>) -> Result<(), Stop> {
    let settled = &body.variables.settled;
    for (&(_, d), &to) in settled.range((target, 0)..=(target, usize::MAX)) {
        let Some(from) = stack.get_mut(d).filter(|from| **from != to) else { continue };
        match (*from, to) {
            (K::Addr(src), _) => return Err(Stop::Expose(src)),
            _ if join(*from, to).or_else(|| common(*from, to)) == Some(to) => {}
            _ => {
                let wider = join(*from, to).or_else(|| common(*from, to));
                let wider = wider.ok_or_else(|| disagree(target))?;
                return Err(Stop::Settle(target, d, wider));
            }
        }
        how.push((d, *from, to));
        *from = to;
    }
    Ok(())
}

fn disagree(at: u32) -> Stop {
    Stop::Decline(format!("two paths that leave different types on the stack at IL_{at:04X}"))
}

/// The stacks of two paths that meet at `at`.
fn merge(a: &Stack, b: &Stack, at: u32) -> Result<Stack, Stop> {
    if a.len() != b.len() {
        return Err(disagree(at));
    }
    let mut out = Stack::with_capacity(a.len());
    for (d, (&x, &y)) in a.iter().zip(b).enumerate() {
        out.push(match join(x, y) {
            Some(k) => k,
            None => {
                return Err(match (x, y) {
                    // The interpreter made one of them and compiled code the other.
                    (K::Addr(src), K::Opaque) | (K::Opaque, K::Addr(src)) => Stop::Expose(src),
                    _ => common(x, y).map_or_else(|| disagree(at), |k| Stop::Settle(at, d, k)),
                })
            }
        });
    }
    Ok(out)
}

/// One instruction being worked out.
struct Step<'a, 'b> {
    ins: &'a Instruction,
    body: &'a Body<'a>,
    out: &'b mut Kinds,
    stack: Stack,
    /// Whether control reaches the next instruction.
    falls_in: bool,
    /// Whether the next instruction does nothing but drop what this one leaves.
    dropped: bool,
}

impl Step<'_, '_> {
    fn odd(&self) -> Stop {
        Stop::Decline(format!(
            "`{}` on operands of a type it does not take, at IL_{:04X}",
            self.ins.op.name(),
            self.ins.offset
        ))
    }

    fn pop(&mut self) -> Result<K, Stop> {
        self.stack.pop().ok_or_else(|| self.odd())
    }

    fn push(&mut self, k: K) {
        self.stack.push(k);
    }

    /// Pops a value bound for a place of kind `to`, `n` slots from the top.
    fn move_to(&mut self, to: K, n: usize) -> Result<(), Stop> {
        let at = self.ins.offset;
        let from = self.pop()?;
        match (from, to) {
            // Whoever stores it knows what it stores.
            (K::Addr(src), K::Opaque) => return Err(Stop::Expose(src)),
            (_, K::Opaque) => {
                self.out.top.insert(at, from);
            }
            (K::Opaque, K::Addr(_)) => return Err(self.odd()),
            (K::Opaque, _) => self.out.from_home.entry(at).or_default().push((n, to)),
            _ => match fits(from, to).ok_or_else(|| self.odd())? {
                Fit::AsIs => {}
                Fit::ToHandle => self.out.to_handle.entry(at).or_default().push(n),
                Fit::ToArray => self.out.to_array.entry(at).or_default().push((n, to)),
            },
        }
        Ok(())
    }

    /// Pops an index or a count, which may be an `int` or a native int.
    fn integer(&mut self, n: usize) -> Result<(), Stop> {
        match self.stack.last() {
            Some(K::I32 | K::I64 | K::N) => {
                self.stack.pop();
                Ok(())
            }
            _ => self.move_to(K::I64, n),
        }
    }

    fn forget(&mut self) {
        let at = self.ins.offset;
        let out = &mut *self.out;
        out.float_ops.remove(&at);
        out.single_ops.remove(&at);
        out.int32_ops.remove(&at);
        out.int64_ops.remove(&at);
        out.to_handle.remove(&at);
        out.from_handle.remove(&at);
        out.to_array.remove(&at);
        out.from_home.remove(&at);
        out.top.remove(&at);
        out.calls.remove(&at);
    }

    /// Leaves the instruction to the interpreter. `why` is what stood in the
    /// way of compiling it.
    fn give(&mut self, effect: Option<&Effect>, why: String) -> Result<(), Stop> {
        let at = self.ins.offset;
        if (self.body.bound)(at) {
            return Err(Stop::Bound(at, why));
        }
        let pops = match effect {
            Some(e) => e.pops.len(),
            None => match crate::verify::stack_effect(self.ins.op) {
                Some((pops, _)) => pops as usize,
                None => return Err(Stop::Decline(why)),
            },
        };
        let from = self.stack.len().checked_sub(pops).ok_or_else(|| self.odd())?;
        let operands = self.stack.split_off(from);
        for k in &operands {
            if let K::Addr(src) = k {
                return Err(Stop::Expose(*src));
            }
        }
        let push = match effect {
            Some(e) => e.push.as_ref().map(|sig| match kind_of(sig) {
                // A pointer the interpreter makes is one of its own.
                K::Addr(_) => K::Opaque,
                k => k,
            }),
            None => self.given_result(&operands).map_err(|()| Stop::Decline(why.clone()))?,
        };
        // Nobody looks at a result that is dropped at once, and then it need not
        // be what it should: `ldind.u1; pop` only asks whether there is anything
        // to point at.
        let push = if self.dropped { push.map(|_| K::Opaque) } else { push };
        self.stack.extend(push);
        if matches!(self.ins.op, Op::Throw) {
            self.falls_in = false;
        }
        self.out.given.insert(at, Given { operands, push, why });
        Ok(())
    }

    /// What an instruction without metadata of its own leaves on the stack when
    /// the interpreter runs it. `Err` for what it cannot run for us.
    fn given_result(&self, operands: &[K]) -> Result<Option<K>, ()> {
        use Op::*;
        Ok(match self.ins.op {
            Add | Sub | Mul | Div | Rem | DivUn | RemUn | And | Or | Xor | Shl | Shr | ShrUn | AddOvf | SubOvf
            | MulOvf | AddOvfUn | SubOvfUn | MulOvfUn | Neg | Not | Ckfinite => {
                // A shift takes its type from what is shifted.
                let decide = if matches!(self.ins.op, Shl | Shr | ShrUn) { &operands[..1] } else { operands };
                Some(match decide {
                    all if all.contains(&K::Opaque) => K::Opaque,
                    all if all.iter().all(|k| *k == K::S) => K::S,
                    all if all.iter().all(|k| matches!(k, K::F | K::S)) => K::F,
                    all if all.iter().all(|k| *k == K::I32) => K::I32,
                    all if all.iter().all(|k| matches!(k, K::I32 | K::I64 | K::N)) => {
                        if all.contains(&K::N) { K::N } else { K::I64 }
                    }
                    _ => K::Opaque,
                })
            }
            Ceq | Cgt | CgtUn | Clt | CltUn => Some(K::I32),
            ConvI1 | ConvI2 | ConvI4 | ConvU1 | ConvU2 | ConvU4 | ConvOvfI1 | ConvOvfI2 | ConvOvfI4 | ConvOvfU1
            | ConvOvfU2 | ConvOvfU4 | ConvOvfI1Un | ConvOvfI2Un | ConvOvfI4Un | ConvOvfU1Un | ConvOvfU2Un
            | ConvOvfU4Un => Some(K::I32),
            ConvI8 | ConvU8 | ConvOvfI8 | ConvOvfU8 | ConvOvfI8Un | ConvOvfU8Un => Some(K::I64),
            // Of a pointer this is a pointer still.
            ConvI | ConvU | ConvOvfI | ConvOvfU | ConvOvfIUn | ConvOvfUUn => {
                Some(if operands == [K::Opaque] { K::Opaque } else { K::N })
            }
            ConvR4 | LdindR4 | LdelemR4 => Some(K::S),
            ConvR8 | ConvRUn => Some(K::F),
            Ldlen => Some(K::N),
            LdindI1 | LdindU1 | LdindI2 | LdindU2 | LdindI4 | LdindU4 | LdelemI1 | LdelemU1 | LdelemI2 | LdelemU2
            | LdelemI4 | LdelemU4 => Some(K::I32),
            LdindI8 | LdelemI8 => Some(K::I64),
            LdindR8 | LdelemR8 => Some(K::F),
            // Nothing here says whether it is an array.
            LdindRef | LdelemRef | LdindI | LdelemI | Localloc => Some(K::Opaque),
            StindRef | StindI | StindI1 | StindI2 | StindI4 | StindI8 | StindR4 | StindR8 | StelemI | StelemI1
            | StelemI2 | StelemI4 | StelemI8 | StelemR4 | StelemR8 | StelemRef | Cpblk | Initblk | Throw => None,
            Beq | BeqS | BneUn | BneUnS | Bge | BgeS | Bgt | BgtS | Ble | BleS | Blt | BltS | BgeUn | BgeUnS
            | BgtUn | BgtUnS | BleUn | BleUnS | BltUn | BltUnS | Brtrue | BrtrueS | Brfalse | BrfalseS => None,
            _ => return Err(()),
        })
    }

    /// Works the instruction out as one compiled code does itself.
    fn native(&mut self, effect: Option<&Effect>) -> Result<(), Stop> {
        use Op::*;
        let ins = self.ins;
        let at = ins.offset;
        let variables = self.body.variables;

        // Whatever metadata describes, metadata decides.
        if let Some(effect) = effect {
            let from = self.stack.len().checked_sub(effect.pops.len()).ok_or_else(|| self.odd())?;
            let operands = self.stack[from..].to_vec();
            for (n, sig) in effect.pops.iter().rev().enumerate() {
                self.move_to(kind_of(sig), n)?;
            }
            // What the operands are once they have been moved.
            let passed: Vec<K> = effect.pops.iter().map(kind_of).collect();
            let push = effect.push.as_ref().map(|sig| match kind_of(sig) {
                K::Addr(_) => K::Addr(match operands.first() {
                    // A field of a struct is part of whatever the struct is.
                    Some(K::Addr(src)) => *src,
                    _ => Src::At(at),
                }),
                k => k,
            });
            self.stack.extend(push);
            // The interpreter can make the call instead, unless it would have
            // to follow an address of ours or read tokens that are not its
            // frame's.
            if matches!(ins.op, Call | Callvirt | Newobj)
                && !passed.iter().any(|k| matches!(k, K::Addr(_)))
                && !(self.body.bound)(at)
            {
                self.out.calls.insert(at, Given { operands: passed, push, why: String::new() });
            }
            return Ok(());
        }

        match ins.op {
            Nop | Break | Readonly | Volatile | Unaligned | Tail | Constrained => {}

            LdcI4M1 | LdcI40 | LdcI41 | LdcI42 | LdcI43 | LdcI44 | LdcI45 | LdcI46 | LdcI47 | LdcI48 | LdcI4S
            | LdcI4 => self.push(K::I32),
            LdcI8 => self.push(K::I64),
            LdcR4 => self.push(K::S),
            LdcR8 => self.push(K::F),
            Ldnull => self.push(K::Null),

            Ldarg0 | Ldarg1 | Ldarg2 | Ldarg3 | LdargS | Ldarg => {
                let n = arg_index(ins).ok_or_else(|| self.odd())?;
                self.push(variables.read(true, n));
            }
            Ldloc0 | Ldloc1 | Ldloc2 | Ldloc3 | LdlocS | Ldloc => {
                let n = local_index(ins).ok_or_else(|| self.odd())?;
                self.push(variables.read(false, n));
            }
            StargS | Starg | Stloc0 | Stloc1 | Stloc2 | Stloc3 | StlocS | Stloc => {
                let (is_arg, n) = match (arg_index(ins), local_index(ins)) {
                    (Some(n), _) => (true, n),
                    (_, Some(n)) => (false, n),
                    _ => return Err(self.odd()),
                };
                let to = variables.read(is_arg, n);
                // A reference compiled code was given and one it was not
                // cannot share a variable.
                if self.stack.last() == Some(&K::Opaque) {
                    if let K::Addr(src) = to {
                        return Err(Stop::Expose(src));
                    }
                }
                // Known even when no conversion is needed: a store into the
                // hosted frame has to say what it stores.
                if let Some(from) = self.stack.last().filter(|_| variables.is_hosted(is_arg, n)) {
                    self.out.top.insert(at, *from);
                }
                self.move_to(to, 0)?;
            }
            LdlocaS | Ldloca | LdargaS | Ldarga => {
                let (is_arg, n) = match (arg_index(ins), local_index(ins)) {
                    (Some(n), _) => (true, n),
                    (_, Some(n)) => (false, n),
                    _ => return Err(self.odd()),
                };
                self.push(if variables.is_hosted(is_arg, n) {
                    K::Opaque
                } else {
                    K::Addr(if is_arg { Src::Arg(n) } else { Src::Local(n) })
                });
            }

            Dup => {
                let top = self.pop()?;
                self.out.top.insert(at, top);
                self.push(top);
                self.push(top);
            }
            Pop => {
                self.pop()?;
            }

            Add | Sub | Mul | Div | Rem | DivUn | RemUn => {
                let (b, a) = (self.pop()?, self.pop()?);
                let k = match (a, b) {
                    (K::F | K::S, K::F | K::S) if !matches!(ins.op, DivUn | RemUn) => {
                        self.out.float_ops.insert(at);
                        if b == K::S {
                            self.out.single_ops.insert(at);
                        }
                        b
                    }
                    (K::I32, K::I32) => {
                        self.out.int32_ops.insert(at);
                        K::I32
                    }
                    (K::I64 | K::N | K::I32, K::I64 | K::N | K::I32) => {
                        self.out.int64_ops.insert(at);
                        wider(a, b)
                    }
                    _ => return Err(self.odd()),
                };
                self.push(k);
            }
            And | Or | Xor => {
                let (b, a) = (self.pop()?, self.pop()?);
                self.push(match (a, b) {
                    (K::I32, K::I32) => K::I32,
                    (K::I64 | K::N | K::I32, K::I64 | K::N | K::I32) => wider(a, b),
                    _ => return Err(self.odd()),
                });
            }
            Shl | Shr | ShrUn => {
                self.integer(0)?;
                match self.stack.last() {
                    Some(K::I32) => {
                        self.out.int32_ops.insert(at);
                    }
                    Some(K::I64 | K::N) => {}
                    _ => return Err(self.odd()),
                }
            }
            Neg | Not => match self.stack.last() {
                Some(K::I32) => {
                    self.out.int32_ops.insert(at);
                }
                Some(K::I64 | K::N) => {}
                Some(K::F | K::S) if ins.op == Neg => {
                    self.out.float_ops.insert(at);
                }
                _ => return Err(self.odd()),
            },

            ConvI1 | ConvI2 | ConvI4 | ConvU1 | ConvU2 | ConvU4 | ConvI8 | ConvU8 | ConvI | ConvU => {
                match self.pop()? {
                    K::F | K::S if matches!(ins.op, ConvU8 | ConvU) => return Err(self.odd()),
                    K::F | K::S => {
                        self.out.float_ops.insert(at);
                    }
                    K::I32 => {
                        self.out.int32_ops.insert(at);
                    }
                    K::I64 | K::N => {
                        self.out.int64_ops.insert(at);
                    }
                    _ => return Err(self.odd()),
                }
                self.push(match ins.op {
                    ConvI | ConvU => K::N,
                    ConvI8 | ConvU8 => K::I64,
                    _ => K::I32,
                });
            }
            // Of an integer only: a double could overflow, and an unsigned
            // source spells itself with the `.un` forms.
            ConvOvfI | ConvOvfI8 => match self.pop()? {
                K::I32 | K::I64 | K::N => self.push(if ins.op == ConvOvfI { K::N } else { K::I64 }),
                _ => return Err(self.odd()),
            },
            ConvR4 | ConvR8 => {
                match self.pop()? {
                    // Marked when it converts; a double is already one.
                    K::I32 | K::I64 | K::N => {
                        self.out.float_ops.insert(at);
                    }
                    K::F | K::S => {}
                    _ => return Err(self.odd()),
                }
                self.push(if ins.op == ConvR4 { K::S } else { K::F });
            }
            // Of a `uint`, which a signed conversion of 64 bits gets right; a
            // `ulong` past `long.MaxValue` it would not.
            ConvRUn => {
                if self.pop()? != K::I32 {
                    return Err(self.odd());
                }
                self.out.float_ops.insert(at);
                self.push(K::F);
            }
            // Checked arithmetic on `int`s: done in 64 bits and compared. There
            // is nothing wider to do it on `long`s in.
            AddOvf | SubOvf | MulOvf | AddOvfUn | SubOvfUn | MulOvfUn => {
                if (self.pop()?, self.pop()?) != (K::I32, K::I32) {
                    return Err(self.odd());
                }
                self.push(K::I32);
            }
            ConvOvfI1 | ConvOvfI2 | ConvOvfI4 | ConvOvfU1 | ConvOvfU2 | ConvOvfU4 | ConvOvfI1Un | ConvOvfI2Un
            | ConvOvfI4Un | ConvOvfU1Un | ConvOvfU2Un | ConvOvfU4Un | ConvOvfU8 | ConvOvfU | ConvOvfI8Un
            | ConvOvfU8Un | ConvOvfIUn | ConvOvfUUn => {
                match self.pop()? {
                    K::I32 => {
                        self.out.int32_ops.insert(at);
                    }
                    K::I64 | K::N => {}
                    _ => return Err(self.odd()),
                }
                self.push(match ins.op {
                    ConvOvfU8 | ConvOvfI8Un | ConvOvfU8Un => K::I64,
                    ConvOvfU | ConvOvfIUn | ConvOvfUUn => K::N,
                    _ => K::I32,
                });
            }

            Ceq | Cgt | CgtUn | Clt | CltUn => {
                self.compare()?;
                self.push(K::I32);
            }
            Beq | BeqS | BneUn | BneUnS | Bge | BgeS | Bgt | BgtS | Ble | BleS | Blt | BltS | BgeUn | BgeUnS
            | BgtUn | BgtUnS | BleUn | BleUnS | BltUn | BltUnS => self.compare()?,
            Brtrue | BrtrueS | Brfalse | BrfalseS => {
                if !matches!(self.pop()?, K::I32 | K::I64 | K::N | K::Ref | K::Null | K::Arr(..)) {
                    return Err(self.odd());
                }
            }
            Switch => self.move_to(K::I32, 0)?,
            Br | BrS => self.falls_in = false,
            Ret => {
                if !matches!(self.body.ret, TypeSig::Void) {
                    self.move_to(kind_of(self.body.ret), 0)?;
                }
                self.falls_in = false;
            }

            // -- exceptions ------------------------------------------------
            Rethrow | Endfinally => self.falls_in = false,
            // Whatever was on the stack is gone.
            Leave | LeaveS => {
                self.stack.clear();
                self.falls_in = false;
            }

            Ldlen => {
                if !matches!(self.pop()?, K::Arr(..) | K::Null) {
                    return Err(self.odd());
                }
                self.push(K::N);
            }
            LdelemI1 | LdelemU1 | LdelemI2 | LdelemU2 | LdelemI4 | LdelemU4 | LdelemI8 | LdelemR4 | LdelemR8
            | LdelemRef => {
                self.integer(0)?;
                let inside = match self.pop()? {
                    K::Arr(depth, of) => (depth, of),
                    K::Null => (0, 0),
                    _ => return Err(self.odd()),
                };
                let k = match ins.op {
                    LdelemI8 => K::I64,
                    LdelemR4 => K::S,
                    LdelemR8 => K::F,
                    LdelemRef if inside.0 > 0 => {
                        let k = K::Arr(inside.0 - 1, inside.1);
                        self.out.from_handle.insert(at, k);
                        k
                    }
                    LdelemRef => K::Ref,
                    _ => K::I32,
                };
                self.push(k);
            }
            StelemI1 | StelemI2 | StelemI4 | StelemI8 | StelemR4 | StelemR8 | StelemRef => {
                self.move_to(
                    match ins.op {
                        StelemI8 => K::I64,
                        StelemR4 | StelemR8 => K::F,
                        StelemRef => K::Ref,
                        _ => K::I32,
                    },
                    0,
                )?;
                self.integer(1)?;
                if !matches!(self.pop()?, K::Arr(..) | K::Null) {
                    return Err(self.odd());
                }
            }
            LdindI1 | LdindU1 | LdindI2 | LdindU2 | LdindI4 | LdindU4 | LdindI8 | LdindR8 => {
                if !matches!(self.pop()?, K::Addr(_)) {
                    return Err(self.odd());
                }
                self.push(match ins.op {
                    LdindI8 => K::I64,
                    LdindR8 => K::F,
                    _ => K::I32,
                });
            }
            StindI1 | StindI2 | StindI4 | StindI8 | StindR8 => {
                self.move_to(
                    match ins.op {
                        StindI8 => K::I64,
                        StindR8 => K::F,
                        _ => K::I32,
                    },
                    0,
                )?;
                if !matches!(self.pop()?, K::Addr(_)) {
                    return Err(self.odd());
                }
            }

            other => return Err(Stop::Decline(format!("`{}`", other.name()))),
        }
        Ok(())
    }

    fn compare(&mut self) -> Result<(), Stop> {
        let at = self.ins.offset;
        let (b, a) = (self.pop()?, self.pop()?);
        match (a, b) {
            (K::F | K::S, K::F | K::S) => {
                self.out.float_ops.insert(at);
            }
            (K::I32 | K::I64 | K::N, K::I32 | K::I64 | K::N) => {}
            (K::Ref | K::Null, K::Ref | K::Null) | (K::Arr(..) | K::Null, K::Arr(..) | K::Null) => {}
            (K::Addr(_), K::Addr(_)) => {}
            // One side is a descriptor and the other a handle to what may be
            // the same array.
            (K::Arr(..), K::Ref) => self.out.to_handle.entry(at).or_default().push(1),
            (K::Ref, K::Arr(..)) => self.out.to_handle.entry(at).or_default().push(0),
            _ => return Err(self.odd()),
        }
        Ok(())
    }
}

/// Every offset an instruction can branch to.
pub fn targets(ins: &Instruction) -> Vec<u32> {
    match &ins.operand {
        Operand::Target(t) => vec![*t],
        Operand::Targets(ts) => ts.clone(),
        _ => Vec::new(),
    }
}

pub(crate) fn arg_index(ins: &Instruction) -> Option<usize> {
    Some(match ins.op {
        Op::Ldarg0 => 0,
        Op::Ldarg1 => 1,
        Op::Ldarg2 => 2,
        Op::Ldarg3 => 3,
        Op::LdargS | Op::Ldarg | Op::StargS | Op::Starg | Op::LdargaS | Op::Ldarga => ins.operand.as_var()? as usize,
        _ => return None,
    })
}

pub(crate) fn local_index(ins: &Instruction) -> Option<usize> {
    Some(match ins.op {
        Op::Ldloc0 | Op::Stloc0 => 0,
        Op::Ldloc1 | Op::Stloc1 => 1,
        Op::Ldloc2 | Op::Stloc2 => 2,
        Op::Ldloc3 | Op::Stloc3 => 3,
        Op::LdlocS | Op::Ldloc | Op::StlocS | Op::Stloc | Op::LdlocaS | Op::Ldloca => ins.operand.as_var()? as usize,
        _ => return None,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use rustclr_core::opcode::decode_all;

    const INT: TypeSig = TypeSig::I4;
    const LONG: TypeSig = TypeSig::I8;
    const DBL: TypeSig = TypeSig::R8;

    fn attempt(
        il: &[u8],
        variables: &Variables,
        ret: TypeSig,
        effects: &BTreeMap<u32, Effect>,
        bound: bool,
    ) -> Result<Kinds, Stop> {
        let ins = decode_all(il).unwrap();
        let analysis = crate::verify::analyse(&ins, 8, &[], |i| match effects.get(&i.offset) {
            Some(e) => e.push.is_some() as i32 - e.pops.len() as i32,
            None => -((i.op == Op::Ret && ret != TypeSig::Void) as i32),
        })
        .unwrap();
        infer(&Body {
            instructions: &ins,
            analysis: &analysis,
            variables,
            ret: &ret,
            effects,
            handlers: &[],
            bound: &|_| bound,
        })
    }

    fn try_infer(
        il: &[u8],
        params: &[TypeSig],
        locals: &[TypeSig],
        ret: TypeSig,
        effects: &BTreeMap<u32, Effect>,
    ) -> Result<Kinds, String> {
        let variables = Variables { args: params.to_vec(), locals: locals.to_vec(), ..Default::default() };
        attempt(il, &variables, ret, effects, false).map_err(|stop| format!("{stop:?}"))
    }

    fn follow(il: &[u8], params: &[TypeSig], locals: &[TypeSig], ret: TypeSig) -> Result<Kinds, String> {
        try_infer(il, params, locals, ret, &BTreeMap::new())
    }

    /// `ldarg.0; ldarg.1; add; ret`
    const ADD: [u8; 4] = [0x02, 0x03, 0x58, 0x2A];

    #[test]
    fn the_operands_decide_what_add_means() {
        let ints = follow(&ADD, &[INT, INT], &[], INT).unwrap();
        assert!(ints.is_int32(2) && !ints.is_float_op(2) && !ints.is_int64(2));
        let longs = follow(&ADD, &[LONG, LONG], &[], LONG).unwrap();
        assert!(longs.is_int64(2) && !longs.is_int32(2));
        let doubles = follow(&ADD, &[DBL, DBL], &[], DBL).unwrap();
        assert!(doubles.is_float_op(2) && !doubles.is_int32(2));
    }

    #[test]
    fn what_compiled_code_cannot_do_is_left_to_the_interpreter() {
        // ldarg.0; ldarg.1; add; pop; ret
        let add = [0x02, 0x03, 0x58, 0x26, 0x2A];
        let k = follow(&add, &[INT, DBL], &[], TypeSig::Void).unwrap();
        assert_eq!(k.given[&2].operands, [K::I32, K::F]);
        assert_eq!(k.given[&2].push, Some(K::Opaque), "nobody says what comes out");
        assert!(!k.is_int32(2) && !k.is_float_op(2), "and what the attempt noted is gone");
        let k = follow(&add, &[TypeSig::Object, INT], &[], TypeSig::Void).unwrap();
        assert!(k.given.contains_key(&2), "arithmetic on a handle");
    }

    /// An instruction spliced in from another method means something else in
    /// this one's frame.
    #[test]
    fn a_spliced_instruction_is_not_given_to_the_interpreter() {
        let variables = Variables { args: vec![INT, DBL], ..Default::default() };
        // ldarg.0; ldarg.1; add; pop; ret
        let add = [0x02, 0x03, 0x58, 0x26, 0x2A];
        let stop = attempt(&add, &variables, TypeSig::Void, &BTreeMap::new(), true).unwrap_err();
        assert!(matches!(stop, Stop::Bound(2, _)));
    }

    /// The interpreter cannot write through the address of a stack slot of
    /// ours, so the variable has to move to where it can.
    #[test]
    fn a_variable_the_interpreter_points_at_moves() {
        // ldloca.s 0; call; ret
        let il = [0x12, 0x00, 0x28, 0, 0, 0, 0x06, 0x2A];
        let given = Some("a native method".to_string());
        let effect = Effect { pops: vec![TypeSig::ByRef(Box::new(INT))], push: None, given };
        let effects = BTreeMap::from([(2, effect)]);
        let mut variables = Variables { locals: vec![INT], ..Default::default() };
        let stop = attempt(&il, &variables, TypeSig::Void, &effects, false).unwrap_err();
        let Stop::Expose(src) = stop else { panic!("{stop:?}") };
        assert_eq!(src, Src::Local(0));
        assert!(variables.expose(src) && !variables.expose(src), "once is enough");
        let k = attempt(&il, &variables, TypeSig::Void, &effects, false).unwrap();
        assert_eq!(k.given[&2].operands, [K::Opaque]);
    }

    /// `ldfld` and a call push what their signature says. Leaving that unknown
    /// is what computed `A * B / 7` on `int` fields in 64 bits.
    #[test]
    fn what_metadata_pushes_is_known() {
        // ldarg.0; call; ldarg.0; call; mul; ret
        let il = [0x02, 0x28, 0, 0, 0, 0x06, 0x02, 0x28, 0, 0, 0, 0x06, 0x5A, 0x2A];
        let with = |push: TypeSig| {
            let e = Effect { pops: vec![TypeSig::Object], push: Some(push.clone()), given: None };
            try_infer(&il, &[TypeSig::Object], &[], push, &BTreeMap::from([(1, e.clone()), (7, e)])).unwrap()
        };
        assert!(with(INT).is_int32(12));
        assert!(with(LONG).is_int64(12));
        assert!(with(DBL).is_float_op(12));
    }

    #[test]
    fn an_opcode_nobody_looked_up_is_not_guessed_at() {
        // ldstr "..."; pop; ret
        let k = follow(&[0x72, 1, 0, 0, 0x70, 0x26, 0x2A], &[], &[], TypeSig::Void);
        assert!(k.map_or(true, |k| k.given.contains_key(&0)));
    }

    #[test]
    fn conversions_know_their_source() {
        // ldarg.0; conv.r8; ret
        assert!(follow(&[0x02, 0x6C, 0x2A], &[INT], &[], DBL).unwrap().is_float_op(1));
        assert!(!follow(&[0x02, 0x6C, 0x2A], &[DBL], &[], DBL).unwrap().is_float_op(1), "already a double");
        // ldarg.0; conv.u8; ret
        assert!(follow(&[0x02, 0x6E, 0x2A], &[TypeSig::U4], &[], LONG).unwrap().is_int32(1));
        assert!(follow(&[0x02, 0x6E, 0x2A], &[LONG], &[], LONG).unwrap().is_int64(1));
        // ldarg.0; conv.u8; pop; ret
        let k = follow(&[0x02, 0x6E, 0x26, 0x2A], &[DBL], &[], TypeSig::Void).unwrap();
        assert!(k.given.contains_key(&1), "no machine agrees with another about this one");
    }

    #[test]
    fn a_shift_takes_its_width_from_the_value_not_the_count() {
        // ldarg.0; ldarg.1; shl; ret
        let il = [0x02, 0x03, 0x62, 0x2A];
        assert!(follow(&il, &[INT, INT], &[], INT).unwrap().is_int32(2));
        assert!(!follow(&il, &[LONG, INT], &[], LONG).unwrap().is_int32(2));
    }

    /// `object o = array` has no conversion in IL, and the two are different
    /// words here.
    #[test]
    fn an_array_becoming_an_object_is_converted() {
        let ints = TypeSig::SzArray(Box::new(INT));
        // ldarg.0; stloc.0; ldloc.0; ret
        let il = [0x02, 0x0A, 0x06, 0x2A];
        let k = follow(&il, &[ints.clone()], &[TypeSig::Object], TypeSig::Object).unwrap();
        assert_eq!(k.to_handle, BTreeMap::from([(1, vec![0])]), "at the store, and only there");
        let k = follow(&il, &[ints.clone()], &[ints.clone()], TypeSig::Object).unwrap();
        assert_eq!(k.to_handle, BTreeMap::from([(3, vec![0])]), "at the return");
        let k = follow(&il, &[TypeSig::Object], &[ints], TypeSig::Object).unwrap();
        assert_eq!(k.to_array, BTreeMap::from([(1, vec![(0, K::Arr(0, 1))])]), "and back");
    }

    /// The elements of a jagged array are arrays, and come out as handles.
    #[test]
    fn an_array_out_of_an_array_is_converted_the_other_way() {
        let jagged = TypeSig::SzArray(Box::new(TypeSig::SzArray(Box::new(INT))));
        // ldarg.0; ldc.i4.0; ldelem.ref; ldc.i4.0; ldelem.i4; ret
        let il = [0x02, 0x16, 0x9A, 0x16, 0x94, 0x2A];
        let k = follow(&il, &[jagged], &[], INT).unwrap();
        assert_eq!(k.from_handle, BTreeMap::from([(2, K::Arr(0, 1))]));
        let objects = TypeSig::SzArray(Box::new(TypeSig::Object));
        let k = follow(&il, &[objects], &[], INT).unwrap();
        assert!(k.from_handle.is_empty() && k.given.contains_key(&4), "an object is not an array without a cast");
    }

    #[test]
    fn paths_that_disagree_are_declined() {
        // ldarg.0; brtrue.s +3; ldarg.1; br.s +1; ldarg.2; pop; ret
        let il = [0x02, 0x2D, 0x03, 0x03, 0x2B, 0x01, 0x04, 0x26, 0x2A];
        assert!(follow(&il, &[INT, INT, INT], &[], TypeSig::Void).is_ok());
        assert!(follow(&il, &[INT, INT, DBL], &[], TypeSig::Void).is_err());
    }
}

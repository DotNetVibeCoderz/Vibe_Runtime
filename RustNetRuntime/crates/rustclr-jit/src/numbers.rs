//! Generic math, once `T` is a number the machine has.
//!
//! `s += xs[i]` over a `T : INumber<T>` is written as a call of
//! `IAdditionOperators<T,T,T>.op_Addition` through a `constrained.` prefix, and
//! the element as an `ldelem !!T`. In `Sum<int>` that is `add` and `ldelem.i4`,
//! and this says so before anything else looks at the body: the rest of the
//! backend never hears of the interface.
//!
//! Only the method's own type parameters are looked at, whose arguments are
//! part of which method it is. What `!0` of a class is, is up to the call.
//!
//! A replaced call keeps its place. The instructions it becomes take offsets
//! inside it (there are eleven bytes to share), and the one that can fault has
//! the call's own, which is where the interpreter would have been.
//!
//! The interpreter still has the call. So where it turns out that an operand
//! is something only it understands -- the `T` a `List<T>` hands out -- the
//! call has to stay one: [`Lowered::calls`] says which it was, and the method
//! is compiled again with that one left alone.

#[allow(unused_imports)]
use crate::prelude::*;
use rustclr_core::opcode::{Instruction, Op, Operand};
use rustclr_core::{AssemblyId, Loader, MethodId, Primitive, TypeId, TypeKind};
use rustclr_metadata::{TableId, Token, TypeSig};

#[derive(Clone, Copy, PartialEq)]
struct Number(Primitive);

impl Number {
    fn is_float(self) -> bool {
        matches!(self.0, Primitive::Single | Primitive::Double)
    }

    fn signed(self) -> bool {
        use Primitive::*;
        matches!(self.0, SByte | Int16 | Int32 | Int64 | IntPtr)
    }

    /// Bits, where a pointer is as wide as the widest.
    fn bits(self) -> u32 {
        use Primitive::*;
        match self.0 {
            SByte | Byte => 8,
            Int16 | UInt16 | Char => 16,
            Int32 | UInt32 | Single => 32,
            _ => 64,
        }
    }

    /// What brings a result back into the type, if the operation can leave it.
    fn wrap(self) -> Option<Op> {
        use Primitive::*;
        Some(match self.0 {
            SByte => Op::ConvI1,
            Byte => Op::ConvU1,
            Int16 => Op::ConvI2,
            UInt16 | Char => Op::ConvU2,
            Single => Op::ConvR4,
            _ => return None,
        })
    }

    /// What makes one of an integer that is on the stack.
    fn from_integer(self) -> Op {
        use Primitive::*;
        match self.0 {
            SByte => Op::ConvI1,
            Byte => Op::ConvU1,
            Int16 => Op::ConvI2,
            UInt16 | Char => Op::ConvU2,
            Int32 => Op::ConvI4,
            UInt32 => Op::ConvU4,
            Int64 => Op::ConvI8,
            UInt64 => Op::ConvU8,
            Single => Op::ConvR4,
            Double => Op::ConvR8,
            IntPtr => Op::ConvI,
            _ => Op::ConvU,
        }
    }

    /// The same, or an `OverflowException`. `un` reads the integer as unsigned.
    fn from_integer_checked(self, un: bool) -> Option<Op> {
        use Primitive::*;
        Some(match (self.0, un) {
            (SByte, false) => Op::ConvOvfI1,
            (Byte, false) => Op::ConvOvfU1,
            (Int16, false) => Op::ConvOvfI2,
            (UInt16 | Char, false) => Op::ConvOvfU2,
            (Int32, false) => Op::ConvOvfI4,
            (UInt32, false) => Op::ConvOvfU4,
            (Int64, false) => Op::ConvOvfI8,
            (UInt64, false) => Op::ConvOvfU8,
            (SByte, true) => Op::ConvOvfI1Un,
            (Byte, true) => Op::ConvOvfU1Un,
            (Int16, true) => Op::ConvOvfI2Un,
            (UInt16 | Char, true) => Op::ConvOvfU2Un,
            (Int32, true) => Op::ConvOvfI4Un,
            (UInt32, true) => Op::ConvOvfU4Un,
            (Int64, true) => Op::ConvOvfI8Un,
            (UInt64, true) => Op::ConvOvfU8Un,
            _ => return None,
        })
    }

    fn load_element(self) -> Op {
        use Primitive::*;
        match self.0 {
            SByte => Op::LdelemI1,
            Byte => Op::LdelemU1,
            Int16 => Op::LdelemI2,
            UInt16 | Char => Op::LdelemU2,
            Int32 => Op::LdelemI4,
            UInt32 => Op::LdelemU4,
            Int64 | UInt64 => Op::LdelemI8,
            Single => Op::LdelemR4,
            Double => Op::LdelemR8,
            _ => Op::LdelemI,
        }
    }

    fn store_element(self) -> Op {
        use Primitive::*;
        match self.0 {
            SByte | Byte => Op::StelemI1,
            Int16 | UInt16 | Char => Op::StelemI2,
            Int32 | UInt32 => Op::StelemI4,
            Int64 | UInt64 => Op::StelemI8,
            Single => Op::StelemR4,
            Double => Op::StelemR8,
            _ => Op::StelemI,
        }
    }
}

/// Which calls stay calls.
#[derive(Default)]
pub struct Kept {
    pub calls: BTreeSet<u32>,
    pub all: bool,
}

pub struct Lowered {
    pub instructions: Vec<Instruction>,
    /// For each instruction that is part of what was a call, where that began.
    pub calls: BTreeMap<u32, u32>,
}

/// The body with the arithmetic on its own type parameters written out, or
/// `None` when it has none.
pub fn lower(loader: &Loader, method: MethodId, instructions: &[Instruction], kept: &Kept) -> Option<Lowered> {
    let info = loader.registry.method(method);
    if info.generic_args.is_empty() || kept.all {
        return None;
    }
    let body = Body { loader, assembly: info.assembly, args: &info.generic_args };
    if !info.generic_args.iter().any(|t| body.number(*t).is_some()) {
        return None;
    }
    let mut out = Vec::with_capacity(instructions.len() + 8);
    let mut calls = BTreeMap::new();
    let mut changed = false;
    let mut i = 0;
    while i < instructions.len() {
        let ins = &instructions[i];
        let token = ins.operand.as_token();
        match (ins.op, token) {
            (Op::Constrained, Some(of)) if !kept.calls.contains(&ins.offset) => {
                let call = instructions.get(i + 1).filter(|c| c.op == Op::Call);
                if let Some((call, ops)) = call.and_then(|c| Some((c, body.member(of, c.operand.as_token()?)?))) {
                    let from = out.len();
                    spread(&mut out, ins.offset, call.offset, call.next_offset(), ops);
                    calls.extend(out[from..].iter().map(|part| (part.offset, ins.offset)));
                    changed = true;
                    i += 2;
                    continue;
                }
                out.push(ins.clone());
            }
            (Op::Ldelem | Op::Stelem, Some(of)) => match body.parameter(of) {
                Some(n) => {
                    let op = if ins.op == Op::Ldelem { n.load_element() } else { n.store_element() };
                    out.push(Instruction { offset: ins.offset, length: ins.length, op, operand: Operand::None });
                    changed = true;
                }
                None => out.push(ins.clone()),
            },
            _ => out.push(ins.clone()),
        }
        i += 1;
    }
    changed.then_some(Lowered { instructions: out, calls })
}

/// What a member becomes: what goes before the instruction that can fault,
/// that one, and what goes after it.
struct Ops {
    before: Vec<(Op, Operand)>,
    main: (Op, Operand),
    after: Vec<(Op, Operand)>,
}

fn one(op: Op) -> Ops {
    Ops { before: Vec::new(), main: (op, Operand::None), after: Vec::new() }
}

impl Ops {
    fn before(mut self, ops: &[(Op, Operand)]) -> Ops {
        self.before.extend_from_slice(ops);
        self
    }

    fn then(mut self, ops: impl IntoIterator<Item = Op>) -> Ops {
        self.after.extend(ops.into_iter().map(|op| (op, Operand::None)));
        self
    }
}

/// Lays the instructions out over the bytes of the prefix (`from..call`) and
/// of the call (`call..end`), without a gap.
fn spread(out: &mut Vec<Instruction>, from: u32, call: u32, end: u32, ops: Ops) {
    let mut lay = |ops: Vec<(Op, Operand)>, from: u32, to: u32| {
        let last = ops.len() as u32 - 1;
        for (n, (op, operand)) in ops.into_iter().enumerate() {
            let offset = from + n as u32;
            let length = if n as u32 == last { to - offset } else { 1 };
            out.push(Instruction { offset, length, op, operand });
        }
    };
    let before = if ops.before.is_empty() { vec![(Op::Nop, Operand::None)] } else { ops.before };
    lay(before, from, call);
    let mut rest = vec![ops.main];
    rest.extend(ops.after);
    lay(rest, call, end);
}

struct Body<'a> {
    loader: &'a Loader,
    assembly: AssemblyId,
    args: &'a [TypeId],
}

impl Body<'_> {
    fn number(&self, ty: TypeId) -> Option<Number> {
        let info = self.loader.registry.ty(ty);
        let p = info.primitive.filter(|_| info.kind == TypeKind::Primitive)?;
        (!matches!(p, Primitive::Boolean | Primitive::Void)).then_some(Number(p))
    }

    /// The number a type parameter of the method stands for.
    fn parameter(&self, token: Token) -> Option<Number> {
        if token.table() != Some(TableId::TypeSpec) {
            return None;
        }
        self.written(self.loader.assembly(self.assembly).type_specs.get(&token.row())?)
    }

    /// The number a signature written in the body says.
    fn written(&self, sig: &TypeSig) -> Option<Number> {
        Some(Number(match sig.unwrap_modifiers() {
            TypeSig::MVar(n) => return self.number(*self.args.get(*n as usize)?),
            TypeSig::Char => Primitive::Char,
            TypeSig::I1 => Primitive::SByte,
            TypeSig::U1 => Primitive::Byte,
            TypeSig::I2 => Primitive::Int16,
            TypeSig::U2 => Primitive::UInt16,
            TypeSig::I4 => Primitive::Int32,
            TypeSig::U4 => Primitive::UInt32,
            TypeSig::I8 => Primitive::Int64,
            TypeSig::U8 => Primitive::UInt64,
            TypeSig::R4 => Primitive::Single,
            TypeSig::R8 => Primitive::Double,
            TypeSig::IntPtr => Primitive::IntPtr,
            TypeSig::UIntPtr => Primitive::UIntPtr,
            _ => return None,
        }))
    }

    /// A static member of a numeric interface: its name, how many arguments it
    /// takes, and the number it is made for (`T.CreateChecked<TOther>`).
    fn named(&self, token: Token) -> Option<(&str, usize, Option<Number>)> {
        let user = self.loader.assembly(self.assembly);
        if let Some(method) = self.loader.resolve_method_token(user, token) {
            let info = self.loader.registry.method(method);
            let owner = self.loader.registry.ty(info.declaring_type);
            if owner.kind != TypeKind::Interface || owner.namespace != "System.Numerics" || info.signature.has_this {
                return None;
            }
            let from = match token.table() {
                Some(TableId::MethodSpec) => match user.method_spec_open.get(&token.row()) {
                    Some((_, args)) => args.first().and_then(|sig| self.written(sig)),
                    None => info.generic_args.first().and_then(|t| self.number(*t)),
                },
                _ => None,
            };
            return Some((&info.name, info.signature.params.len(), from));
        }
        // The interface itself need not be loaded.
        let (row, from) = match token.table()? {
            TableId::MemberRef => (token.row(), None),
            TableId::MethodSpec => {
                let (row, args) = user.unresolved_method_specs.get(&token.row())?;
                (*row, args.first().and_then(|sig| self.written(sig)))
            }
            _ => return None,
        };
        let (name, arity, _, has_this) = user.unresolved_method_shapes.get(&row)?;
        (!has_this).then_some((name.as_str(), *arity, from))
    }

    fn member(&self, constrained: Token, call: Token) -> Option<Ops> {
        let t = self.parameter(constrained)?;
        let (name, arity, from) = self.named(call)?;
        let float = t.is_float();
        let signs = |signed: Op, unsigned: Op| if float || t.signed() { signed } else { unsigned };
        let zero = (Op::LdcI40, Operand::None);
        let not = |op: Op| one(op).then([Op::LdcI40, Op::Ceq]);
        // The largest or smallest one: no conversion, as it is loaded so wide.
        let constant = |v: i64| match t.0 {
            Primitive::Single => one(Op::ConvR4).before(&[(Op::LdcI4, Operand::I32(v as i32))]),
            Primitive::Double => one(Op::ConvR8).before(&[(Op::LdcI4, Operand::I32(v as i32))]),
            _ => one(t.from_integer()).before(&[(Op::LdcI4, Operand::I32(v as i32))]),
        };
        let checked = |signed: Op, unsigned: Op, plain: Op| match t.bits() {
            _ if float => Some(one(plain).then(t.wrap())),
            32 | 64 => Some(one(if t.signed() { signed } else { unsigned })),
            _ => None,
        };
        Some(match (name, arity) {
            ("get_Zero" | "get_AdditiveIdentity", 0) => constant(0),
            ("get_One" | "get_MultiplicativeIdentity", 0) => constant(1),
            ("op_Addition", 2) => one(Op::Add).then(t.wrap()),
            ("op_Subtraction", 2) => one(Op::Sub).then(t.wrap()),
            ("op_Multiply", 2) => one(Op::Mul).then(t.wrap()),
            ("op_Division", 2) => one(signs(Op::Div, Op::DivUn)).then(t.wrap()),
            ("op_Modulus", 2) => one(signs(Op::Rem, Op::RemUn)).then(t.wrap()),
            ("op_CheckedAddition", 2) => checked(Op::AddOvf, Op::AddOvfUn, Op::Add)?,
            ("op_CheckedSubtraction", 2) => checked(Op::SubOvf, Op::SubOvfUn, Op::Sub)?,
            ("op_CheckedMultiply", 2) => checked(Op::MulOvf, Op::MulOvfUn, Op::Mul)?,
            ("op_CheckedDivision", 2) if float || t.bits() >= 32 => one(signs(Op::Div, Op::DivUn)).then(t.wrap()),
            ("op_BitwiseAnd", 2) if !float => one(Op::And),
            ("op_BitwiseOr", 2) if !float => one(Op::Or),
            ("op_ExclusiveOr", 2) if !float => one(Op::Xor),
            ("op_OnesComplement", 1) if !float => one(Op::Not).then(t.wrap()),
            ("op_UnaryNegation", 1) => one(Op::Neg).then(t.wrap()),
            ("op_UnaryPlus", 1) => one(Op::Nop),
            // The count wraps where C# would have masked it.
            ("op_LeftShift" | "op_RightShift" | "op_UnsignedRightShift", 2) if !float && t.bits() >= 32 => {
                let op = match name {
                    "op_LeftShift" => Op::Shl,
                    "op_RightShift" => signs(Op::Shr, Op::ShrUn),
                    _ => Op::ShrUn,
                };
                one(op).before(&[(Op::LdcI4, Operand::I32(t.bits() as i32 - 1)), (Op::And, Operand::None)])
            }
            ("op_Increment" | "op_Decrement", 1) => {
                let op = if name == "op_Increment" { Op::Add } else { Op::Sub };
                one(op).before(&[(Op::LdcI41, Operand::None), (t.from_integer(), Operand::None)]).then(t.wrap())
            }
            ("op_Equality", 2) => one(Op::Ceq),
            ("op_Inequality", 2) => not(Op::Ceq),
            ("op_LessThan", 2) => one(signs(Op::Clt, Op::CltUn)),
            ("op_GreaterThan", 2) => one(signs(Op::Cgt, Op::CgtUn)),
            // Of a NaN neither is true, so the opposite is asked the other way.
            ("op_LessThanOrEqual", 2) => not(if float { Op::CgtUn } else { signs(Op::Cgt, Op::CgtUn) }),
            ("op_GreaterThanOrEqual", 2) => not(if float { Op::CltUn } else { signs(Op::Clt, Op::CltUn) }),
            ("IsZero", 1) if !float => one(Op::Ceq).before(&[zero, (t.from_integer(), Operand::None)]),
            ("IsNegative", 1) if !float && t.signed() => {
                one(Op::Clt).before(&[zero, (t.from_integer(), Operand::None)])
            }
            ("CreateChecked" | "CreateTruncating" | "CreateSaturating", 1) => {
                let from = from?;
                if from == t {
                    one(Op::Nop)
                } else if from.is_float() {
                    // Whether a fraction fits is another question.
                    if !float {
                        return None;
                    }
                    one(t.from_integer())
                } else if float {
                    match (from.signed(), from.bits()) {
                        (false, 32 | 64) => one(Op::ConvRUn).then([t.from_integer()]),
                        _ => one(t.from_integer()),
                    }
                } else if t.bits() > from.bits() && (t.signed() || !from.signed()) && from.bits() < 64 {
                    // Every value has its like. An unsigned one is not to be
                    // read as negative on the way.
                    match (from.signed(), t.bits()) {
                        (false, 64) => one(Op::ConvU8).then(native(t)),
                        (true, 64) => one(Op::ConvI8).then(native(t)),
                        _ => one(t.from_integer()),
                    }
                } else if name == "CreateTruncating" {
                    match (from.signed(), from.bits(), t.bits()) {
                        (true, ..=32, 64) => one(Op::ConvI8).then([t.from_integer()]),
                        _ => one(t.from_integer()),
                    }
                } else if name == "CreateChecked" {
                    one(t.from_integer_checked(!from.signed())?)
                } else {
                    return None;
                }
            }
            _ => return None,
        })
    }
}

/// `native int` is its own kind on the stack, though as wide as an `int64`.
fn native(t: Number) -> Option<Op> {
    matches!(t.0, Primitive::IntPtr | Primitive::UIntPtr).then(|| t.from_integer())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_replaced_call_covers_the_bytes_it_had() {
        let mut out = Vec::new();
        spread(&mut out, 10, 16, 21, one(Op::Cgt).then([Op::LdcI40, Op::Ceq]));
        let laid: Vec<_> = out.iter().map(|i| (i.op, i.offset, i.next_offset())).collect();
        assert_eq!(laid, [(Op::Nop, 10, 16), (Op::Cgt, 16, 17), (Op::LdcI40, 17, 18), (Op::Ceq, 18, 21)]);
    }

    #[test]
    fn what_can_fault_is_where_the_call_was() {
        let mut out = Vec::new();
        let shift = one(Op::Shl).before(&[(Op::LdcI4, Operand::I32(31)), (Op::And, Operand::None)]);
        spread(&mut out, 0, 6, 11, shift);
        let laid: Vec<_> = out.iter().map(|i| (i.op, i.offset, i.next_offset())).collect();
        assert_eq!(laid, [(Op::LdcI4, 0, 1), (Op::And, 1, 6), (Op::Shl, 6, 11)]);
    }
}

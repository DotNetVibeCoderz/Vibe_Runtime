//! Generic math on the primitive types: what `T.Zero`, `a + b` and
//! `T.CreateChecked(x)` do when `T` is `int`, `double` or another primitive
//! (C# 11, `System.Numerics.INumber<T>` and its family).
//!
//! The interfaces live in the framework and RustBCL does not define them, so
//! a reference to `INumberBase<T>::get_Zero` cannot bind. The interpreter
//! routes `constrained. T call` on such a reference here, under the key
//! `GenericMath::{member}/{arity}`, with `T` as type argument 0 (and a
//! generic method's own arguments after it). See
//! `Interpreter::static_member_of_unloaded_interface`.
//!
//! Each answer is the one .NET gives for that primitive: integer arithmetic
//! wraps unless the operator is `checked`, division by zero throws, and the
//! floating types follow IEEE 754 and `Math.Max`'s NaN rule. A member not
//! listed here is not guessed at: the call fails as it did before, naming the
//! member.

use crate::ranges::tuple_of;
use crate::support::*;
use rustclr_core::types::Primitive as P;
use crate::fmath::fract;
use rustclr_core::{ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;

#[derive(Clone, Copy, PartialEq)]
enum Kind {
    Int { signed: bool, bits: u32 },
    F32,
    F64,
}

impl Kind {
    fn of(i: &Interpreter, index: usize) -> ExecResult<Kind> {
        let p = crate::extras::type_arg(i, index).and_then(|t| i.loader.registry.ty(t).primitive);
        Ok(match p {
            Some(P::SByte) => Kind::Int { signed: true, bits: 8 },
            Some(P::Byte) => Kind::Int { signed: false, bits: 8 },
            Some(P::Int16) => Kind::Int { signed: true, bits: 16 },
            Some(P::UInt16) | Some(P::Char) => Kind::Int { signed: false, bits: 16 },
            Some(P::Int32) => Kind::Int { signed: true, bits: 32 },
            Some(P::UInt32) => Kind::Int { signed: false, bits: 32 },
            Some(P::Int64) | Some(P::IntPtr) => Kind::Int { signed: true, bits: 64 },
            Some(P::UInt64) | Some(P::UIntPtr) => Kind::Int { signed: false, bits: 64 },
            Some(P::Single) => Kind::F32,
            Some(P::Double) => Kind::F64,
            _ => {
                let name = crate::extras::type_arg(i, index).map(|t| i.loader.registry.ty(t).full_name()).unwrap_or_default();
                return Err(ExecutionError::Unsupported(format!("generic math on {name} is not implemented")));
            }
        })
    }

    fn min(self) -> i128 {
        match self {
            Kind::Int { signed: true, bits } => -(1i128 << (bits - 1)),
            _ => 0,
        }
    }
    fn max(self) -> i128 {
        match self {
            Kind::Int { signed: true, bits } => (1i128 << (bits - 1)) - 1,
            Kind::Int { signed: false, bits } => (1i128 << bits) - 1,
            _ => 0,
        }
    }
    fn wrap(self, v: i128) -> i128 {
        let Kind::Int { signed, bits } = self else { return v };
        let m = v & ((1i128 << bits) - 1);
        if signed && m >> (bits - 1) == 1 { m - (1i128 << bits) } else { m }
    }
    fn int(self, v: i128) -> Value {
        let v = self.wrap(v);
        match self {
            Kind::Int { bits, .. } if bits <= 32 => Value::I32(v as i64 as i32),
            Kind::Int { .. } => Value::I64(v as i64),
            Kind::F32 => Value::F(v as f32 as f64),
            Kind::F64 => Value::F(v as f64),
        }
    }
    fn float(self, v: f64) -> Value {
        match self {
            Kind::F32 => Value::F(v as f32 as f64),
            _ => Value::F(v),
        }
    }
    fn read_int(self, v: &Value) -> i128 {
        let raw = match v {
            Value::I32(x) => *x as i64,
            Value::I64(x) | Value::NativeInt(x) => *x,
            Value::F(f) => *f as i64,
            _ => 0,
        };
        self.wrap(raw as i128)
    }
    fn read_f(v: &Value) -> f64 {
        match v {
            Value::F(f) => *f,
            Value::I32(x) => *x as f64,
            Value::I64(x) | Value::NativeInt(x) => *x as f64,
            _ => 0.0,
        }
    }
    fn is_int(self) -> bool {
        matches!(self, Kind::Int { .. })
    }
    /// A checked integer result, or `OverflowException`.
    fn checked(self, v: i128) -> ExecResult<Value> {
        if v < self.min() || v > self.max() {
            return Err(overflow());
        }
        Ok(self.int(v))
    }
}

/// A quotient and a remainder, of the type asked about.
fn pair(i: &mut Interpreter, a: Value, b: Value) -> ExecResult<Option<Value>> {
    let of: Vec<_> = crate::extras::type_arg(i, 0).into_iter().flat_map(|t| [t, t]).collect();
    tuple_of(i, &of, a, b)
}

fn overflow() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::Overflow, "Arithmetic operation resulted in an overflow.")
}

fn divide_by_zero() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::DivideByZero, "Attempted to divide by zero.")
}

fn boolean(b: bool) -> ExecResult<Option<Value>> {
    Ok(Some(Value::I32(b as i32)))
}

macro_rules! natives {
    ($interp:expr, $($key:literal => $f:expr,)*) => {
        $($interp.register_native(concat!("GenericMath::", $key), $f);)*
    };
}

pub(crate) fn register(interp: &mut Interpreter) {
    natives! { interp,
        "get_Zero/0" => |i, _| constant(i, 0, 0.0),
        "get_AdditiveIdentity/0" => |i, _| constant(i, 0, 0.0),
        "get_One/0" => |i, _| constant(i, 1, 1.0),
        "get_MultiplicativeIdentity/0" => |i, _| constant(i, 1, 1.0),
        "get_NegativeOne/0" => |i, _| constant(i, -1, -1.0),
        "get_AllBitsSet/0" => |i, _| constant(i, -1, f64::from_bits(u64::MAX)),
        "get_Radix/0" => |_, _| Ok(Some(Value::I32(2))),
        "get_MinValue/0" => |i, _| {
            let k = Kind::of(i, 0)?;
            Ok(Some(match k {
                Kind::F32 => Value::F(f32::MIN as f64),
                Kind::F64 => Value::F(f64::MIN),
                _ => k.int(k.min()),
            }))
        },
        "get_MaxValue/0" => |i, _| {
            let k = Kind::of(i, 0)?;
            Ok(Some(match k {
                Kind::F32 => Value::F(f32::MAX as f64),
                Kind::F64 => Value::F(f64::MAX),
                _ => k.int(k.max()),
            }))
        },
        "get_Epsilon/0" => |i, _| float_constant(i, f32::from_bits(1) as f64, f64::from_bits(1)),
        "get_NaN/0" => |i, _| float_constant(i, f64::NAN, f64::NAN),
        "get_PositiveInfinity/0" => |i, _| float_constant(i, f64::INFINITY, f64::INFINITY),
        "get_NegativeInfinity/0" => |i, _| float_constant(i, f64::NEG_INFINITY, f64::NEG_INFINITY),
        "get_NegativeZero/0" => |i, _| float_constant(i, -0.0, -0.0),
        "get_Pi/0" => |i, _| float_constant(i, core::f32::consts::PI as f64, core::f64::consts::PI),
        "get_E/0" => |i, _| float_constant(i, core::f32::consts::E as f64, core::f64::consts::E),
        "get_Tau/0" => |i, _| float_constant(i, core::f32::consts::TAU as f64, core::f64::consts::TAU),

        "op_Addition/2" => |i, a| arith(i, a, Op::Add, false),
        "op_Subtraction/2" => |i, a| arith(i, a, Op::Sub, false),
        "op_Multiply/2" => |i, a| arith(i, a, Op::Mul, false),
        "op_Division/2" => |i, a| arith(i, a, Op::Div, false),
        "op_Modulus/2" => |i, a| arith(i, a, Op::Rem, false),
        "op_CheckedAddition/2" => |i, a| arith(i, a, Op::Add, true),
        "op_CheckedSubtraction/2" => |i, a| arith(i, a, Op::Sub, true),
        "op_CheckedMultiply/2" => |i, a| arith(i, a, Op::Mul, true),
        "op_CheckedDivision/2" => |i, a| arith(i, a, Op::Div, true),
        "op_BitwiseAnd/2" => |i, a| bits(i, a, |x, y| x & y),
        "op_BitwiseOr/2" => |i, a| bits(i, a, |x, y| x | y),
        "op_ExclusiveOr/2" => |i, a| bits(i, a, |x, y| x ^ y),
        "op_LeftShift/2" => |i, a| shift(i, a, Shift::Left),
        "op_RightShift/2" => |i, a| shift(i, a, Shift::Right),
        "op_UnsignedRightShift/2" => |i, a| shift(i, a, Shift::Unsigned),
        "op_Equality/2" => |i, a| compare(i, a, |o| o == Some(core::cmp::Ordering::Equal)),
        "op_Inequality/2" => |i, a| compare(i, a, |o| o != Some(core::cmp::Ordering::Equal)),
        "op_LessThan/2" => |i, a| compare(i, a, |o| o == Some(core::cmp::Ordering::Less)),
        "op_LessThanOrEqual/2" => |i, a| compare(i, a, |o| matches!(o, Some(core::cmp::Ordering::Less | core::cmp::Ordering::Equal))),
        "op_GreaterThan/2" => |i, a| compare(i, a, |o| o == Some(core::cmp::Ordering::Greater)),
        "op_GreaterThanOrEqual/2" => |i, a| compare(i, a, |o| matches!(o, Some(core::cmp::Ordering::Greater | core::cmp::Ordering::Equal))),
        "Max/2" => |i, a| extreme(i, a, true),
        "Min/2" => |i, a| extreme(i, a, false),
        "Clamp/3" => |i, a| {
            let k = Kind::of(i, 0)?;
            let (v, lo, hi) = (arg(i, a, 0)?, arg(i, a, 1)?, arg(i, a, 2)?);
            if k.is_int() {
                let (v, lo, hi) = (k.read_int(&v), k.read_int(&lo), k.read_int(&hi));
                if lo > hi {
                    if crate::extras::type_arg(i, 0).is_some_and(|t| i.loader.registry.ty(t).primitive == Some(P::Char)) {
                        let c = |x: i128| String::from(char::from_u32(x as u32).unwrap_or('\u{fffd}'));
                        return Err(ExecutionError::exception(ClrExceptionKind::Argument, &format!("'{}' cannot be greater than {}.", c(lo), c(hi))));
                    }
                    return Err(clamp_error(&k.int(lo), &k.int(hi)));
                }
                return Ok(Some(k.int(v.clamp(lo, hi))));
            }
            let (v, lo, hi) = (Kind::read_f(&v), Kind::read_f(&lo), Kind::read_f(&hi));
            match crate::numerics::clamp_f64(v, lo, hi) {
                Some(c) => Ok(Some(k.float(c))),
                None => Err(clamp_error(&k.float(lo), &k.float(hi))),
            }
        },

        "op_UnaryNegation/1" => |i, a| unary(i, a, Unary::Negate, false),
        "op_CheckedUnaryNegation/1" => |i, a| unary(i, a, Unary::Negate, true),
        "op_UnaryPlus/1" => |i, a| Ok(Some(arg(i, a, 0)?)),
        "op_Increment/1" => |i, a| unary(i, a, Unary::Increment, false),
        "op_CheckedIncrement/1" => |i, a| unary(i, a, Unary::Increment, true),
        "op_Decrement/1" => |i, a| unary(i, a, Unary::Decrement, false),
        "op_CheckedDecrement/1" => |i, a| unary(i, a, Unary::Decrement, true),
        "op_OnesComplement/1" => |i, a| {
            let k = Kind::of(i, 0)?;
            if !k.is_int() {
                let v = arg(i, a, 0)?;
                return Ok(Some(from_pattern(k, !pattern(k, &v))));
            }
            let v = k.read_int(&arg(i, a, 0)?);
            Ok(Some(k.int(!v)))
        },
        "Abs/1" => |i, a| {
            let k = Kind::of(i, 0)?;
            let v = arg(i, a, 0)?;
            if !k.is_int() {
                return Ok(Some(k.float(crate::fmath::abs(Kind::read_f(&v)))));
            }
            let v = k.read_int(&v);
            if v == k.min() && k.min() < 0 {
                return Err(ExecutionError::exception(ClrExceptionKind::Overflow, "Negating the minimum value of a twos complement number is invalid."));
            }
            Ok(Some(k.int(v.abs())))
        },
        "Sign/1" => |i, a| {
            let k = Kind::of(i, 0)?;
            let v = arg(i, a, 0)?;
            if k.is_int() {
                return Ok(Some(Value::I32(k.read_int(&v).signum() as i32)));
            }
            let f = Kind::read_f(&v);
            if f.is_nan() {
                return Err(ExecutionError::exception(ClrExceptionKind::Arithmetic, "Function does not accept floating point Not-a-Number values."));
            }
            Ok(Some(Value::I32(if f > 0.0 { 1 } else if f < 0.0 { -1 } else { 0 })))
        },
        "IsZero/1" => |i, a| predicate(i, a, |v| v == 0, |f| f == 0.0),
        "IsNegative/1" => |i, a| predicate(i, a, |v| v < 0, |f| f.is_sign_negative()),
        "IsPositive/1" => |i, a| predicate(i, a, |v| v >= 0, |f| f.is_sign_positive()),
        "IsEvenInteger/1" => |i, a| predicate(i, a, |v| v % 2 == 0, |f| fract(f) == 0.0 && fract(f / 2.0) == 0.0),
        "IsOddInteger/1" => |i, a| predicate(i, a, |v| v % 2 != 0, |f| fract(f) == 0.0 && fract(f / 2.0) != 0.0),
        "IsInteger/1" => |i, a| predicate(i, a, |_| true, |f| f.is_finite() && fract(f) == 0.0),
        "IsNaN/1" => |i, a| predicate(i, a, |_| false, f64::is_nan),
        "IsInfinity/1" => |i, a| predicate(i, a, |_| false, f64::is_infinite),
        "IsFinite/1" => |i, a| predicate(i, a, |_| true, f64::is_finite),
        "IsPow2/1" => |i, a| predicate(i, a, |v| v > 0 && (v & (v - 1)) == 0, |f| f > 0.0 && f.is_finite() && fract(crate::fmath::log2(f)) == 0.0),
        "Log2/1" => |i, a| {
            let k = Kind::of(i, 0)?;
            let v = arg(i, a, 0)?;
            if !k.is_int() {
                return Ok(Some(k.float(crate::fmath::log2(Kind::read_f(&v)))));
            }
            let n = k.read_int(&v);
            if n < 0 {
                return Err(ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, "Non-negative number required. (Parameter 'value')"));
            }
            Ok(Some(k.int(if n == 0 { 0 } else { (127 - (n as u128).leading_zeros()) as i128 })))
        },
        "PopCount/1" => |i, a| bit_count(i, a, BitCount::Pop),
        "LeadingZeroCount/1" => |i, a| bit_count(i, a, BitCount::Leading),
        "TrailingZeroCount/1" => |i, a| bit_count(i, a, BitCount::Trailing),
        "DivRem/2" => |i, a| {
            let k = Kind::of(i, 0)?;
            let (x, y) = (k.read_int(&arg(i, a, 0)?), k.read_int(&arg(i, a, 1)?));
            if y == 0 {
                return Err(divide_by_zero());
            }
            if let Kind::Int { signed: true, bits } = k {
                if bits >= 32 && y == -1 && x == k.min() {
                    return Err(overflow());
                }
            }
            pair(i, k.int(x / y), k.int(x % y))
        },
        "Divide/3" => |i, a| {
            let (q, _, shape) = crate::net11::divide(i, a)?;
            Ok(Some(shape.value(q)))
        },
        "Remainder/3" => |i, a| {
            let (_, r, shape) = crate::net11::divide(i, a)?;
            Ok(Some(shape.value(r)))
        },
        "DivRem/3" => |i, a| {
            let (q, r, shape) = crate::net11::divide(i, a)?;
            pair(i, shape.value(q), shape.value(r))
        },
        "CreateChecked/1" => |i, a| create(i, a, Create::Checked),
        "CreateSaturating/1" => |i, a| create(i, a, Create::Saturating),
        "CreateTruncating/1" => |i, a| create(i, a, Create::Truncating),
    }
}

fn constant(i: &mut Interpreter, int: i128, float: f64) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    Ok(Some(if k.is_int() { k.int(int) } else { k.float(float) }))
}

fn float_constant(i: &mut Interpreter, single: f64, double: f64) -> ExecResult<Option<Value>> {
    match Kind::of(i, 0)? {
        Kind::F32 => Ok(Some(Value::F(single))),
        Kind::F64 => Ok(Some(Value::F(double))),
        _ => Err(ExecutionError::Unsupported("a floating-point constant on an integer type".into())),
    }
}

#[derive(Clone, Copy)]
enum Op {
    Add,
    Sub,
    Mul,
    Div,
    Rem,
}

fn arith(i: &mut Interpreter, a: &[Value], op: Op, checked: bool) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
    if !k.is_int() {
        let (x, y) = (Kind::read_f(&x), Kind::read_f(&y));
        let r = match op {
            Op::Add => x + y,
            Op::Sub => x - y,
            Op::Mul => x * y,
            Op::Div => x / y,
            Op::Rem => x % y,
        };
        return Ok(Some(k.float(r)));
    }
    let (x, y) = (k.read_int(&x), k.read_int(&y));
    let r = match op {
        Op::Add => x + y,
        Op::Sub => x - y,
        // 64 x 64 bits fits in i128 for every operand pair.
        Op::Mul => x.wrapping_mul(y),
        Op::Div | Op::Rem => {
            if y == 0 {
                return Err(divide_by_zero());
            }
            // `int.MinValue / -1` traps in hardware; narrower types were
            // widened to `int` first and simply wrap.
            if let Kind::Int { signed: true, bits } = k {
                if bits >= 32 && y == -1 && x == k.min() {
                    return Err(overflow());
                }
            }
            if matches!(op, Op::Div) { x / y } else { x % y }
        }
    };
    Ok(Some(if checked { k.checked(r)? } else { k.int(r) }))
}

/// The bits of a floating-point number, and one of these bits.
fn pattern(k: Kind, v: &Value) -> i128 {
    let f = Kind::read_f(v);
    if k == Kind::F32 { (f as f32).to_bits() as i128 } else { f.to_bits() as i128 }
}

fn from_pattern(k: Kind, bits: i128) -> Value {
    Value::F(if k == Kind::F32 { f32::from_bits(bits as u32) as f64 } else { f64::from_bits(bits as u64) })
}

fn bits(i: &mut Interpreter, a: &[Value], f: fn(i128, i128) -> i128) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    if !k.is_int() {
        let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
        return Ok(Some(from_pattern(k, f(pattern(k, &x), pattern(k, &y)))));
    }
    let (x, y) = (k.read_int(&arg(i, a, 0)?), k.read_int(&arg(i, a, 1)?));
    Ok(Some(k.int(f(x, y))))
}

enum Shift {
    Left,
    Right,
    Unsigned,
}

fn shift(i: &mut Interpreter, a: &[Value], how: Shift) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    let Kind::Int { bits, .. } = k else {
        return Err(ExecutionError::Unsupported("a shift on a floating type".into()));
    };
    let x = k.read_int(&arg(i, a, 0)?);
    let n = (arg_i32(i, a, 1)? as u32) & (bits - 1);
    let mask = (1i128 << bits) - 1;
    Ok(Some(k.int(match how {
        Shift::Left => x << n,
        Shift::Right => x >> n,
        Shift::Unsigned => (x & mask) >> n,
    })))
}

fn compare(i: &mut Interpreter, a: &[Value], test: fn(Option<core::cmp::Ordering>) -> bool) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
    let ordering = if k.is_int() {
        Some(k.read_int(&x).cmp(&k.read_int(&y)))
    } else {
        Kind::read_f(&x).partial_cmp(&Kind::read_f(&y))
    };
    boolean(test(ordering))
}

fn extreme(i: &mut Interpreter, a: &[Value], max: bool) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
    if k.is_int() {
        let (x, y) = (k.read_int(&x), k.read_int(&y));
        return Ok(Some(k.int(if max { x.max(y) } else { x.min(y) })));
    }
    let (x, y) = (Kind::read_f(&x), Kind::read_f(&y));
    Ok(Some(k.float(if max { crate::numerics::max_f64(x, y) } else { crate::numerics::min_f64(x, y) })))
}

fn clamp_error(lo: &Value, hi: &Value) -> ExecutionError {
    let show = |v: &Value| match v {
        Value::I32(x) => format!("{x}"),
        Value::I64(x) | Value::NativeInt(x) => format!("{x}"),
        Value::F(f) => format!("{f}"),
        _ => String::new(),
    };
    ExecutionError::exception(
        ClrExceptionKind::Argument,
        &format!("'{}' cannot be greater than {}.", show(lo), show(hi)),
    )
}

enum Unary {
    Negate,
    Increment,
    Decrement,
}

fn unary(i: &mut Interpreter, a: &[Value], op: Unary, checked: bool) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    let v = arg(i, a, 0)?;
    if !k.is_int() {
        let f = Kind::read_f(&v);
        return Ok(Some(k.float(match op {
            Unary::Negate => -f,
            Unary::Increment => f + 1.0,
            Unary::Decrement => f - 1.0,
        })));
    }
    let x = k.read_int(&v);
    let r = match op {
        Unary::Negate => -x,
        Unary::Increment => x + 1,
        Unary::Decrement => x - 1,
    };
    Ok(Some(if checked { k.checked(r)? } else { k.int(r) }))
}

fn predicate(i: &mut Interpreter, a: &[Value], int: fn(i128) -> bool, float: fn(f64) -> bool) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    let v = arg(i, a, 0)?;
    boolean(if k.is_int() { int(k.read_int(&v)) } else { float(Kind::read_f(&v)) })
}

enum BitCount {
    Pop,
    Leading,
    Trailing,
}

fn bit_count(i: &mut Interpreter, a: &[Value], which: BitCount) -> ExecResult<Option<Value>> {
    let k = Kind::of(i, 0)?;
    let Kind::Int { bits, .. } = k else {
        return Err(ExecutionError::Unsupported("a bit count on a floating type".into()));
    };
    let x = (k.read_int(&arg(i, a, 0)?) & ((1i128 << bits) - 1)) as u128;
    let n = match which {
        BitCount::Pop => x.count_ones(),
        BitCount::Leading => x.leading_zeros() - (128 - bits),
        BitCount::Trailing => x.trailing_zeros().min(bits),
    };
    Ok(Some(k.int(n as i128)))
}

enum Create {
    Checked,
    Saturating,
    Truncating,
}

/// `T.CreateChecked<TOther>(value)` and its two siblings: `T` is type
/// argument 0, `TOther` type argument 1.
fn create(i: &mut Interpreter, a: &[Value], how: Create) -> ExecResult<Option<Value>> {
    let target = Kind::of(i, 0)?;
    let source = Kind::of(i, 1)?;
    let v = arg(i, a, 0)?;
    if !target.is_int() {
        let f = if source.is_int() { source.read_int(&v) as f64 } else { Kind::read_f(&v) };
        return Ok(Some(target.float(f)));
    }
    if source.is_int() {
        let n = source.read_int(&v);
        return Ok(Some(match how {
            Create::Checked => target.checked(n)?,
            Create::Saturating => target.int(n.clamp(target.min(), target.max())),
            Create::Truncating => target.int(n),
        }));
    }
    let f = Kind::read_f(&v);
    if let Create::Checked = how {
        let t = crate::fmath::trunc(f);
        if f.is_nan() || t < target.min() as f64 || t > target.max() as f64 {
            return Err(overflow());
        }
        return Ok(Some(target.int(t as i128)));
    }
    // Saturating, and since .NET 9 truncating too: a float converts to an
    // integer by clamping, NaN becoming zero.
    if f.is_nan() {
        return Ok(Some(target.int(0)));
    }
    let t = crate::fmath::trunc(f);
    Ok(Some(if t <= target.min() as f64 {
        target.int(target.min())
    } else if t >= target.max() as f64 {
        target.int(target.max())
    } else {
        target.int(t as i128)
    }))
}

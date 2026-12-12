//! APIs .NET 11 added to types RustBCL already has: integer `Log10`,
//! division with a `DivisionRounding` (called from `generic_math.rs`), and `Random.NextInteger<T>` /
//! `NextBinaryFloat<T>` (in `runtime.rs`, beside the generator they draw from).
//!
//! Registered by the full install only — nothing a console-only board needs.

use crate::support::*;
use rustclr_core::types::Primitive as P;
use rustclr_core::{ExecResult, ExecutionError, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;

pub(crate) fn register(interp: &mut Interpreter) {
    crate::runtime::register_random_generic(interp);
    register_log10(interp);
}

/// `T.Log10(value)`: the number of decimal digits less one, `0` for zero,
/// and `ArgumentOutOfRangeException` for a negative value — a logarithm of a
/// negative number is not an integer to round, so .NET refuses rather than
/// answer.
fn register_log10(interp: &mut Interpreter) {
    for (ty, param) in [
        ("SByte", "sbyte"),
        ("Byte", "byte"),
        ("Int16", "short"),
        ("UInt16", "ushort"),
        ("Int32", "int"),
        ("UInt32", "uint"),
        ("Int64", "long"),
        ("UInt64", "ulong"),
        ("IntPtr", "nint"),
        ("UIntPtr", "nuint"),
    ] {
        let unsigned = param.starts_with('u') || param == "byte" || param == "nuint";
        let f: rustclr_core::NativeFn = if unsigned {
            |i, a| {
                let v = arg(i, a, 0)?;
                // An unsigned 32-bit value arrives sign-extended in an i32.
                let n = match &v {
                    Value::I32(x) => *x as u32 as u64,
                    other => other.as_i64().unwrap_or(0) as u64,
                };
                Ok(Some(log10_value(&v, n)))
            }
        } else {
            |i, a| {
                let v = arg(i, a, 0)?;
                let n = v.as_i64().or_else(|| v.as_i32().map(i64::from)).unwrap_or(0);
                if n < 0 {
                    return Err(ExecutionError::exception(
                        rustclr_core::ClrExceptionKind::ArgumentOutOfRange,
                        "Non-negative number required. (Parameter 'value')",
                    ));
                }
                Ok(Some(log10_value(&v, n as u64)))
            }
        };
        interp.register_native(crate::extras::k(format!("System.{ty}::Log10({param})")), f);
    }
}

fn log10_value(input: &Value, n: u64) -> Value {
    let digits = if n == 0 { 0 } else { n.ilog10() as i64 };
    match input {
        Value::I64(_) => Value::I64(digits),
        _ => Value::I32(digits as i32),
    }
}

/// `DivisionRounding`, in .NET 11's numbering.
const TRUNCATE: i32 = 0;
const FLOOR: i32 = 1;
const CEILING: i32 = 2;
const AWAY_FROM_ZERO: i32 = 3;
const EUCLIDEAN: i32 = 4;

/// An integer type's signedness and width, for wrapping a result into it.
#[derive(Clone, Copy)]
pub(crate) struct Shape {
    signed: bool,
    bits: u32,
}

impl Shape {
    fn read(&self, v: &Value) -> i128 {
        let raw = v.as_i64().or_else(|| v.as_i32().map(i64::from)).unwrap_or(0) as i128;
        self.wrap(raw)
    }
    fn wrap(&self, v: i128) -> i128 {
        let m = v & ((1i128 << self.bits) - 1);
        if self.signed && m >> (self.bits - 1) == 1 {
            m - (1i128 << self.bits)
        } else {
            m
        }
    }
    pub(crate) fn value(&self, v: i128) -> Value {
        let v = self.wrap(v);
        if self.bits <= 32 {
            Value::I32(v as i64 as i32)
        } else {
            Value::I64(v as i64)
        }
    }
}

/// `IBinaryInteger<T>.Divide`, `Remainder` and `DivRem` with a rounding, as
/// the interface's default implementations compute them: truncate, then
/// adjust when the remainder is nonzero. Reached through generic math
/// (`GenericMath::Divide/3` and its siblings in `generic_math.rs`), since a
/// program can only name these through a type parameter.
pub(crate) fn divide(i: &mut Interpreter, a: &[Value]) -> ExecResult<(i128, i128, Shape)> {
    let primitive = crate::extras::type_arg(i, 0).and_then(|t| i.loader.registry.ty(t).primitive);
    let shape = match primitive {
        Some(P::SByte) => Shape { signed: true, bits: 8 },
        Some(P::Byte) => Shape { signed: false, bits: 8 },
        Some(P::Int16) => Shape { signed: true, bits: 16 },
        Some(P::UInt16) | Some(P::Char) => Shape { signed: false, bits: 16 },
        Some(P::Int32) => Shape { signed: true, bits: 32 },
        Some(P::UInt32) => Shape { signed: false, bits: 32 },
        Some(P::Int64) | Some(P::IntPtr) => Shape { signed: true, bits: 64 },
        Some(P::UInt64) | Some(P::UIntPtr) => Shape { signed: false, bits: 64 },
        _ => {
            return Err(ExecutionError::Unsupported(
                "IBinaryInteger.Divide/Remainder/DivRem with a DivisionRounding: implemented for the primitive integer types only".into(),
            ))
        }
    };
    let (left, right) = (shape.read(&arg(i, a, 0)?), shape.read(&arg(i, a, 1)?));
    let mode = arg_i32(i, a, 2)?;
    if right == 0 {
        return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::DivideByZero, "Attempted to divide by zero."));
    }
    // `MinValue / -1` overflows in `T`, exactly as the `div` instruction does.
    if shape.signed && right == -1 && left == -(1i128 << (shape.bits - 1)) {
        return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::Overflow, "Arithmetic operation resulted in an overflow."));
    }
    let (mut q, mut r) = (left / right, left % right);
    if r != 0 {
        let positive = |v: i128| v >= 0;
        match mode {
            TRUNCATE => {}
            FLOOR => {
                if positive(left) != positive(right) {
                    q -= 1;
                    r += right;
                }
            }
            CEILING => {
                if positive(left) == positive(right) {
                    q += 1;
                    r -= right;
                }
            }
            AWAY_FROM_ZERO => {
                if positive(left) != positive(right) {
                    q -= 1;
                    r += right;
                } else {
                    q += 1;
                    r -= right;
                }
            }
            EUCLIDEAN => {
                if !positive(left) {
                    if positive(right) {
                        q -= 1;
                        r += right;
                    } else {
                        q += 1;
                        r -= right;
                    }
                }
            }
            _ => {
                return Err(ExecutionError::exception(
                    rustclr_core::ClrExceptionKind::ArgumentOutOfRange,
                    "Specified argument was out of the range of valid values. (Parameter 'mode')",
                ))
            }
        }
    }
    Ok((q, r, shape))
}

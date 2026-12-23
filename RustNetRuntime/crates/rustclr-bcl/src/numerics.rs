//! `System.Math`, `System.Convert` and the primitive value types.

use crate::support::*;
use rustclr_core::{ByRef, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;

pub fn register(interp: &mut Interpreter) {
    register_math(interp);
    register_convert(interp);
    register_primitives(interp);
}

/// `Math.Max` / `Math.Min`: a NaN on either side is the answer, and `-0.0` is
/// less than `0.0`. Rust's `max` and `min` drop the NaN.
pub(crate) fn max_f64(x: f64, y: f64) -> f64 {
    if x.is_nan() || (x == y && !x.is_sign_negative()) || x > y { x } else { y }
}
pub(crate) fn min_f64(x: f64, y: f64) -> f64 {
    if x.is_nan() || (x == y && x.is_sign_negative()) || x < y { x } else { y }
}

/// `Math.Clamp` on floating values; `None` when `min > max`.
pub(crate) fn clamp_f64(v: f64, lo: f64, hi: f64) -> Option<f64> {
    if lo > hi {
        return None;
    }
    Some(if v < lo { lo } else if v > hi { hi } else { v })
}

pub(crate) fn bad_clamp(lo: &str, hi: &str) -> rustclr_core::ExecutionError {
    rustclr_core::ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, bad_clamp_message(lo, hi))
}

pub fn bad_clamp_message(lo: &str, hi: &str) -> String {
    format!("'{lo}' cannot be greater than {hi}.")
}

/// The elementary functions by number, for a compiled tier: it has to get the
/// bits the interpreter gets, so it calls the same code. `None` for a number
/// that is not one.
pub fn elementary(op: u32, x: f64, y: f64) -> Option<f64> {
    use crate::fmath as m;
    Some(match op {
        0 => m::sin(x),
        1 => m::cos(x),
        2 => m::tan(x),
        3 => m::asin(x),
        4 => m::acos(x),
        5 => m::atan(x),
        6 => m::exp(x),
        7 => m::ln(x),
        8 => m::log10(x),
        9 => m::log2(x),
        10 => m::cbrt(x),
        11 => round_half_even(x, 0),
        20 => m::powf(x, y),
        21 => m::atan2(x, y),
        22 => x % y,
        23 => m::ln(x) / m::ln(y),
        _ => return None,
    })
}

fn register_math(interp: &mut Interpreter) {
    macro_rules! unary_f64 {
        ($key:literal, $f:expr) => {
            interp.register_native($key, |i, a| {
                let x = arg_f64(i, a, 0)?;
                let f: fn(f64) -> f64 = $f;
                Ok(Some(Value::F(f(x))))
            });
        };
    }

    unary_f64!("System.Math::Sqrt(double)", crate::fmath::sqrt);
    unary_f64!("System.Math::Sin(double)", crate::fmath::sin);
    unary_f64!("System.Math::Cos(double)", crate::fmath::cos);
    unary_f64!("System.Math::Tan(double)", crate::fmath::tan);
    unary_f64!("System.Math::Asin(double)", crate::fmath::asin);
    unary_f64!("System.Math::Acos(double)", crate::fmath::acos);
    unary_f64!("System.Math::Atan(double)", crate::fmath::atan);
    unary_f64!("System.Math::Exp(double)", crate::fmath::exp);
    unary_f64!("System.Math::Log(double)", crate::fmath::ln);
    unary_f64!("System.Math::Log10(double)", crate::fmath::log10);
    unary_f64!("System.Math::Log2(double)", crate::fmath::log2);
    unary_f64!("System.Math::Floor(double)", crate::fmath::floor);
    unary_f64!("System.Math::Ceiling(double)", crate::fmath::ceil);
    unary_f64!("System.Math::Truncate(double)", crate::fmath::trunc);
    unary_f64!("System.Math::Cbrt(double)", crate::fmath::cbrt);
    unary_f64!("System.Math::Sinh(double)", crate::fmath::sinh);
    unary_f64!("System.Math::Cosh(double)", crate::fmath::cosh);
    unary_f64!("System.Math::Tanh(double)", crate::fmath::tanh);
    unary_f64!("System.Math::Asinh(double)", crate::fmath::asinh);
    unary_f64!("System.Math::Acosh(double)", crate::fmath::acosh);
    unary_f64!("System.Math::Atanh(double)", crate::fmath::atanh);
    interp.register_native("System.Math::FusedMultiplyAdd(double,double,double)", |i, a| {
        Ok(Some(Value::F(crate::fmath::fma(arg_f64(i, a, 0)?, arg_f64(i, a, 1)?, arg_f64(i, a, 2)?))))
    });
    // The product of two floats is exact in a double.
    interp.register_native("System.MathF::FusedMultiplyAdd(float,float,float)", |i, a| {
        let product = arg_f64(i, a, 0)? as f32 as f64 * arg_f64(i, a, 1)? as f32 as f64;
        Ok(Some(Value::F((product + arg_f64(i, a, 2)? as f32 as f64) as f32 as f64)))
    });

    // `MathF`: the same functions on `float`. The evaluation stack holds every
    // float as an f64; each result is rounded through f32, as `conv.r4` would.
    macro_rules! unary_f32 {
        ($key:literal, $f:expr) => {
            interp.register_native($key, |i, a| {
                let x = arg_f64(i, a, 0)? as f32 as f64;
                let f: fn(f64) -> f64 = $f;
                Ok(Some(Value::F(f(x) as f32 as f64)))
            });
        };
    }
    unary_f32!("System.MathF::Sqrt(float)", crate::fmath::sqrt);
    unary_f32!("System.MathF::Sin(float)", crate::fmath::sin);
    unary_f32!("System.MathF::Cos(float)", crate::fmath::cos);
    unary_f32!("System.MathF::Tan(float)", crate::fmath::tan);
    unary_f32!("System.MathF::Asin(float)", crate::fmath::asin);
    unary_f32!("System.MathF::Acos(float)", crate::fmath::acos);
    unary_f32!("System.MathF::Atan(float)", crate::fmath::atan);
    unary_f32!("System.MathF::Exp(float)", crate::fmath::exp);
    unary_f32!("System.MathF::Log(float)", crate::fmath::ln);
    unary_f32!("System.MathF::Log10(float)", crate::fmath::log10);
    unary_f32!("System.MathF::Log2(float)", crate::fmath::log2);
    unary_f32!("System.MathF::Floor(float)", crate::fmath::floor);
    unary_f32!("System.MathF::Ceiling(float)", crate::fmath::ceil);
    unary_f32!("System.MathF::Truncate(float)", crate::fmath::trunc);
    unary_f32!("System.MathF::Cbrt(float)", crate::fmath::cbrt);
    unary_f32!("System.MathF::Sinh(float)", crate::fmath::sinh);
    unary_f32!("System.MathF::Cosh(float)", crate::fmath::cosh);
    unary_f32!("System.MathF::Tanh(float)", crate::fmath::tanh);
    unary_f32!("System.MathF::Asinh(float)", crate::fmath::asinh);
    unary_f32!("System.MathF::Acosh(float)", crate::fmath::acosh);
    unary_f32!("System.MathF::Atanh(float)", crate::fmath::atanh);
    unary_f32!("System.MathF::Abs(float)", crate::fmath::abs);
    unary_f32!("System.Math::Abs(float)", crate::fmath::abs);
    interp.register_native("System.MathF::Round(float)", |i, a| {
        Ok(Some(Value::F(round_half_even(arg_f64(i, a, 0)? as f32 as f64, 0) as f32 as f64)))
    });
    macro_rules! binary_f32 {
        ($key:literal, $f:expr) => {
            interp.register_native($key, |i, a| {
                let x = arg_f64(i, a, 0)? as f32 as f64;
                let y = arg_f64(i, a, 1)? as f32 as f64;
                let f: fn(f64, f64) -> f64 = $f;
                Ok(Some(Value::F(f(x, y) as f32 as f64)))
            });
        };
    }
    binary_f32!("System.MathF::Pow(float,float)", crate::fmath::powf);
    binary_f32!("System.MathF::Atan2(float,float)", crate::fmath::atan2);
    binary_f32!("System.MathF::Min(float,float)", min_f64);
    binary_f32!("System.MathF::Max(float,float)", max_f64);
    binary_f32!("System.Math::Min(float,float)", min_f64);
    binary_f32!("System.Math::Max(float,float)", max_f64);
    for key in ["System.MathF::Sign(float)", "System.Math::Sign(float)"] {
        interp.register_native(key, |i, a| {
            let x = arg_f64(i, a, 0)?;
            Ok(Some(Value::I32(if x > 0.0 { 1 } else if x < 0.0 { -1 } else { 0 })))
        });
    }
    interp.register_native("System.Math::Clamp(float,float,float)", |i, a| {
        let (x, lo, hi) = (arg_f64(i, a, 0)?, arg_f64(i, a, 1)?, arg_f64(i, a, 2)?);
        match clamp_f64(x, lo, hi) {
            Some(v) => Ok(Some(Value::F(v as f32 as f64))),
            None => Err(bad_clamp(&format_single(lo as f32), &format_single(hi as f32))),
        }
    });

    interp.register_native("System.Math::Abs(int)", |i, a| {
        let x = arg_i32(i, a, 0)?;
        // `Math.Abs(int.MinValue)` throws rather than wrapping.
        match x.checked_abs() {
            Some(v) => Ok(Some(Value::I32(v))),
            None => Err(rustclr_core::ExecutionError::overflow()),
        }
    });
    interp.register_native("System.Math::Abs(long)", |i, a| {
        let x = arg_i64(i, a, 0)?;
        match x.checked_abs() {
            Some(v) => Ok(Some(Value::I64(v))),
            None => Err(rustclr_core::ExecutionError::overflow()),
        }
    });
    interp.register_native("System.Math::Abs(double)", |i, a| {
        Ok(Some(Value::F(crate::fmath::abs(arg_f64(i, a, 0)?))))
    });

    interp.register_native("System.Math::Max(int,int)", |i, a| {
        Ok(Some(Value::I32(arg_i32(i, a, 0)?.max(arg_i32(i, a, 1)?))))
    });
    interp.register_native("System.Math::Min(int,int)", |i, a| {
        Ok(Some(Value::I32(arg_i32(i, a, 0)?.min(arg_i32(i, a, 1)?))))
    });
    interp.register_native("System.Math::Max(long,long)", |i, a| {
        Ok(Some(Value::I64(arg_i64(i, a, 0)?.max(arg_i64(i, a, 1)?))))
    });
    interp.register_native("System.Math::Min(long,long)", |i, a| {
        Ok(Some(Value::I64(arg_i64(i, a, 0)?.min(arg_i64(i, a, 1)?))))
    });
    interp.register_native("System.Math::Max(double,double)", |i, a| {
        Ok(Some(Value::F(max_f64(arg_f64(i, a, 0)?, arg_f64(i, a, 1)?))))
    });
    interp.register_native("System.Math::Min(double,double)", |i, a| {
        Ok(Some(Value::F(min_f64(arg_f64(i, a, 0)?, arg_f64(i, a, 1)?))))
    });
    interp.register_native("System.Math::Pow(double,double)", |i, a| {
        Ok(Some(Value::F(crate::fmath::powf(arg_f64(i, a, 0)?, arg_f64(i, a, 1)?))))
    });
    interp.register_native("System.Math::Atan2(double,double)", |i, a| {
        Ok(Some(Value::F(crate::fmath::atan2(arg_f64(i, a, 0)?, arg_f64(i, a, 1)?))))
    });
    interp.register_native("System.Math::Sign(int)", |i, a| {
        Ok(Some(Value::I32(arg_i32(i, a, 0)?.signum())))
    });
    interp.register_native("System.Math::Sign(double)", |i, a| {
        let x = arg_f64(i, a, 0)?;
        Ok(Some(Value::I32(if x > 0.0 {
            1
        } else if x < 0.0 {
            -1
        } else {
            0
        })))
    });
    interp.register_native("System.Math::Round(double)", |i, a| {
        // .NET rounds half to even by default; Rust's `round` rounds half away
        // from zero, so this is spelled out rather than delegated.
        Ok(Some(Value::F(round_half_even(arg_f64(i, a, 0)?, 0))))
    });
    interp.register_native("System.Math::Round(double,int)", |i, a| {
        let x = arg_f64(i, a, 0)?;
        let digits = arg_i32(i, a, 1)?.clamp(0, 15) as u32;
        Ok(Some(Value::F(round_half_even(x, digits))))
    });
}

fn register_convert(interp: &mut Interpreter) {
    interp.register_native("System.Convert::ToInt32(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        parse_i32(&s).map(|v| Some(Value::I32(v)))
    });
    interp.register_native("System.Convert::ToInt32(double)", |i, a| {
        Ok(Some(Value::I32(round_half_even(arg_f64(i, a, 0)?, 0) as i32)))
    });
    // A boxed number (an enum among them) converts by value; only text is
    // parsed. Formatting first turned a boxed enum into its *name*.
    interp.register_native("System.Convert::ToInt32(object)", |i, a| {
        let v = arg(i, a, 0)?;
        let v = crate::extras::unbox_value(i, &v);
        match v {
            Value::Null => Ok(Some(Value::I32(0))),
            Value::I32(n) => Ok(Some(Value::I32(n))),
            Value::I64(n) => Ok(Some(Value::I32(n as i32))),
            Value::F(x) => Ok(Some(Value::I32(round_half_even(x, 0) as i32))),
            other => {
                let text = display(i, &other);
                parse_i32(&text).map(|v| Some(Value::I32(v)))
            }
        }
    });
    interp.register_native("System.Convert::ToInt64(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        s.trim().parse::<i64>().map(|v| Some(Value::I64(v))).map_err(|_| bad_format(&s))
    });
    interp.register_native("System.Convert::ToDouble(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        crate::format::parse_number(&crate::culture::typed(&s, true)).map(|v| Some(Value::F(v))).ok_or_else(|| bad_format(&s))
    });
    interp.register_native("System.Convert::ToBoolean(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        Ok(Some(Value::I32(s.trim().eq_ignore_ascii_case("true") as i32)))
    });
    interp.register_native("System.Convert::ToString(int)", |i, a| {
        let v = arg_i32(i, a, 0)?;
        Ok(Some(string_value(i, &v.to_string())))
    });
    interp.register_native("System.Convert::ToString(double)", |i, a| {
        let v = arg_f64(i, a, 0)?;
        Ok(Some(string_value(i, &crate::culture::plain(format_double(v)))))
    });
    for name in ["System.Convert::ToString(object)", "System.Convert::ToString/2"] {
        interp.register_native(name, |i, a| {
            let v = arg(i, a, 0)?;
            let _culture = crate::culture::scope(i, a);
            let s = display(i, &v);
            Ok(Some(string_value(i, &s)))
        });
    }
}

fn register_primitives(interp: &mut Interpreter) {
    // -- ToString ---------------------------------------------------------
    for ty in ["Int32", "Int16", "SByte", "Byte", "UInt16"] {
        interp.register_native(
            Box::leak(format!("System.{ty}::ToString()").into_boxed_str()) as &str,
            |i, a| {
                let v = arg_i32(i, a, 0)?;
                Ok(Some(string_value(i, &crate::culture::plain(v.to_string()))))
            },
        );
    }
    interp.register_native("System.UInt32::ToString()", |i, a| {
        let v = arg_i32(i, a, 0)? as u32;
        Ok(Some(string_value(i, &v.to_string())))
    });
    interp.register_native("System.Int64::ToString()", |i, a| {
        let v = arg_i64(i, a, 0)?;
        Ok(Some(string_value(i, &crate::culture::plain(v.to_string()))))
    });
    interp.register_native("System.UInt64::ToString()", |i, a| {
        let v = arg_i64(i, a, 0)? as u64;
        Ok(Some(string_value(i, &v.to_string())))
    });
    interp.register_native("System.Double::ToString()", |i, a| {
        let v = arg_f64(i, a, 0)?;
        Ok(Some(string_value(i, &crate::culture::plain(format_double(v)))))
    });
    interp.register_native("System.Single::ToString()", |i, a| {
        let v = arg_f64(i, a, 0)? as f32;
        Ok(Some(string_value(i, &crate::culture::plain(format_single(v)))))
    });
    interp.register_native("System.Boolean::ToString()", |i, a| {
        let v = arg_bool(i, a, 0)?;
        Ok(Some(string_value(i, if v { "True" } else { "False" })))
    });

    // -- Parse / TryParse -------------------------------------------------
    interp.register_native("System.Int32::Parse(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        parse_i32(&s).map(|v| Some(Value::I32(v)))
    });
    interp.register_native("System.Int64::Parse(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        s.trim().parse::<i64>().map(|v| Some(Value::I64(v))).map_err(|_| bad_format(&s))
    });
    interp.register_native("System.Double::Parse(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        crate::format::parse_number(&crate::culture::typed(&s, true)).map(|v| Some(Value::F(v))).ok_or_else(|| bad_format(&s))
    });

    // `TryParse` writes through an `out` parameter, which arrives as a `&`.
    interp.register_native("System.Int32::TryParse(string,int&)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let parsed = crate::culture::typed(&s, false).trim().parse::<i32>().ok();
        write_out_param(i, a, 1, Value::I32(parsed.unwrap_or(0)))?;
        Ok(Some(Value::I32(parsed.is_some() as i32)))
    });
    interp.register_native("System.Int64::TryParse(string,long&)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let parsed = crate::culture::typed(&s, false).trim().parse::<i64>().ok();
        write_out_param(i, a, 1, Value::I64(parsed.unwrap_or(0)))?;
        Ok(Some(Value::I32(parsed.is_some() as i32)))
    });
    interp.register_native("System.Double::TryParse(string,double&)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let parsed = crate::format::parse_number(&crate::culture::typed(&s, true));
        write_out_param(i, a, 1, Value::F(parsed.unwrap_or(0.0)))?;
        Ok(Some(Value::I32(parsed.is_some() as i32)))
    });

    // -- Equals / GetHashCode / CompareTo ---------------------------------
    interp.register_native("System.Int32::Equals(object)", equals_boxed::<0>);
    interp.register_native("System.Int64::Equals(object)", equals_boxed::<1>);
    interp.register_native("System.Double::Equals(object)", equals_boxed::<2>);
    interp.register_native("System.Boolean::Equals(object)", equals_boxed::<3>);
    interp.register_native("System.Char::Equals(object)", equals_boxed::<4>);
    crate::codes::register(interp);
    interp.register_native("System.Boolean::CompareTo(bool)", |i, a| {
        Ok(Some(Value::I32(arg_i32(i, a, 0)? - arg_i32(i, a, 1)?)))
    });
    interp.register_native("System.Int32::CompareTo(int)", |i, a| {
        let x = arg_i32(i, a, 0)?;
        let y = arg_i32(i, a, 1)?;
        Ok(Some(Value::I32(match x.cmp(&y) {
            core::cmp::Ordering::Less => -1,
            core::cmp::Ordering::Equal => 0,
            core::cmp::Ordering::Greater => 1,
        })))
    });
}

const BOXED: [&str; 12] = [
    "System.Int32", "System.Int64", "System.Double", "System.Boolean", "System.Char", "System.Byte",
    "System.SByte", "System.Int16", "System.UInt16", "System.UInt32", "System.UInt64", "System.Single",
];

/// `x.Equals(object)` of the primitive `BOXED[T]`: true only for a box of that
/// very type holding the same value. Either side may arrive as its box.
pub(crate) fn equals_boxed<const T: usize>(i: &mut Interpreter, a: &[Value]) -> rustclr_core::ExecResult<Option<Value>> {
    let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
    let open = |v: &Value| match v {
        Value::Obj(h) => i.heap.with::<rustclr_core::ClrBox, _>(*h, |b| (Some(b.type_id), b.value.clone())),
        other => Some((None, other.clone())),
    };
    let (Some((_, x)), Some((ty, y))) = (open(&x), open(&y)) else { return Ok(Some(Value::I32(0))) };
    let same_type = ty.map(|t| i.loader.registry.ty(t).full_name() == BOXED[T]).unwrap_or(true);
    let nan = matches!((&x, &y), (Value::F(x), Value::F(y)) if x.is_nan() && y.is_nan());
    Ok(Some(Value::I32((same_type && (nan || numeric_equal(&x, &y))) as i32)))
}

/// Writes to an `out`/`ref` parameter.
pub(crate) fn write_out_param(
    interp: &mut Interpreter,
    args: &[Value],
    index: usize,
    value: Value,
) -> rustclr_core::ExecResult<()> {
    if let Some(Value::Ref(r)) = args.get(index) {
        let target: ByRef = r.clone();
        interp.store_indirect_public(target, value)?;
    }
    Ok(())
}

fn numeric_equal(a: &Value, b: &Value) -> bool {
    match (a, b) {
        (Value::F(x), Value::F(y)) => x == y,
        _ => a.as_i64() == b.as_i64(),
    }
}

/// `NumberStyles.AllowHexSpecifier` and `NumberStyles.AllowThousands`.
const HEX: i32 = 0x200;
const THOUSANDS: i32 = 0x40;
/// `NumberStyles.Integer`, what the overloads without styles use.
const INTEGER: i32 = 7;

/// A string argument, or a span of characters standing for one.
fn text_arg(i: &mut Interpreter, a: &[Value], n: usize) -> rustclr_core::ExecResult<String> {
    let v = arg(i, a, n)?;
    if let Some(h) = v.as_handle().filter(|h| !h.is_null()) {
        if let Some(s) = i.heap.with::<rustclr_core::ClrString, _>(h, |s| s.to_rust_string()) {
            return Ok(s);
        }
    }
    if let Some(chars) = crate::spans::values(i, &v) {
        let units: Vec<u16> = chars.iter().map(|c| c.as_i32().unwrap_or(0) as u16).collect();
        return Ok(String::from_utf16_lossy(&units));
    }
    Ok(String::new())
}

/// The styles argument when argument `n` is one (an enum arrives as an int), else `Integer`.
fn styles_arg(i: &mut Interpreter, a: &[Value], n: usize) -> i32 {
    match a.get(n).map(|_| arg(i, a, n)) {
        Some(Ok(Value::I32(s))) => s,
        _ => INTEGER,
    }
}

/// Parses with the subset of `NumberStyles` an app meets: hex digits (which
/// wrap like .NET's, so `FFFFFFFF` is -1), thousands separators, white space and a sign.
fn parse_styled(text: &str, styles: i32, wide: bool, lenient: bool) -> Option<i64> {
    let local = if styles & HEX != 0 { String::from(text) } else { crate::culture::typed(text, lenient || styles & THOUSANDS != 0) };
    let t = local.trim();
    if styles & HEX != 0 {
        if t.is_empty() || t.len() > if wide { 16 } else { 8 } {
            return None;
        }
        let v = u64::from_str_radix(t, 16).ok()?;
        return Some(if wide { v as i64 } else { v as u32 as i32 as i64 });
    }
    let plain = if lenient || styles & THOUSANDS != 0 { t.replace(',', "") } else { String::from(t) };
    if wide { plain.parse::<i64>().ok() } else { plain.parse::<i32>().ok().map(i64::from) }
}

fn number(v: i64, wide: bool) -> Value {
    if wide { Value::I64(v) } else { Value::I32(v as i32) }
}

/// `Parse` in every shape; it has always let thousands separators through.
pub(crate) fn parse_styled_native(i: &mut Interpreter, a: &[Value], wide: bool) -> rustclr_core::ExecResult<Option<Value>> {
    let text = text_arg(i, a, 0)?;
    let styles = styles_arg(i, a, 1);
    let _culture = crate::culture::scope(i, a);
    parse_styled(&text, styles, wide, true).map(|v| Some(number(v, wide))).ok_or_else(|| bad_format(&text))
}

/// `TryParse` in every shape; the out parameter is always the last argument.
pub(crate) fn try_parse_styled_native(i: &mut Interpreter, a: &[Value], wide: bool) -> rustclr_core::ExecResult<Option<Value>> {
    let text = text_arg(i, a, 0)?;
    let out = a.len() - 1;
    let styles = if a.len() == 4 { styles_arg(i, a, 1) } else { INTEGER };
    let _culture = crate::culture::scope(i, a);
    let parsed = parse_styled(&text, styles, wide, false);
    write_out_param(i, a, out, number(parsed.unwrap_or(0), wide))?;
    Ok(Some(Value::I32(parsed.is_some() as i32)))
}

/// The type the running native belongs to, where one function serves several.
pub(crate) fn declaring_name(i: &Interpreter) -> String {
    i.current_native_method()
        .map(|m| {
            let declaring = i.loader.registry.method(m).declaring_type;
            i.loader.registry.ty(declaring).full_name()
        })
        .unwrap_or_default()
}

/// The small and the unsigned integers, which have a range of their own:
/// `byte.Parse("300")` overflows. A `ulong` travels as the bits of an `i64`.
fn parse_in_range(i: &mut Interpreter, text: &str, styles: i32) -> Result<Value, bool> {
    let (low, high, digits): (i128, i128, usize) = match declaring_name(i).as_str() {
        "System.SByte" => (i8::MIN as i128, i8::MAX as i128, 2),
        "System.Byte" => (0, u8::MAX as i128, 2),
        "System.Int16" => (i16::MIN as i128, i16::MAX as i128, 4),
        "System.UInt16" => (0, u16::MAX as i128, 4),
        "System.UInt32" => (0, u32::MAX as i128, 8),
        _ => (0, u64::MAX as i128, 16),
    };
    let local = if styles & HEX != 0 { String::from(text) } else { crate::culture::typed(text, styles & THOUSANDS != 0) };
    let t = local.trim();
    let value = if styles & HEX != 0 {
        if t.is_empty() || t.len() > digits {
            return Err(!t.is_empty());
        }
        let raw = u64::from_str_radix(t, 16).map_err(|_| false)? as i128;
        // A signed type takes the bits: `FF` is an sbyte of -1.
        if raw > high { raw - (1i128 << (digits * 4)) } else { raw }
    } else {
        let plain = if styles & THOUSANDS != 0 { t.replace(',', "") } else { String::from(t) };
        let digits_only = plain.trim_start_matches(['+', '-']);
        let shaped = !digits_only.is_empty() && digits_only.bytes().all(|b| b.is_ascii_digit());
        plain.parse::<i128>().map_err(|_| shaped)?
    };
    if value < low || value > high {
        return Err(true);
    }
    Ok(if digits == 16 { Value::I64(value as u64 as i64) } else { Value::I32(value as i64 as i32) })
}

pub(crate) fn parse_ranged(i: &mut Interpreter, a: &[Value]) -> rustclr_core::ExecResult<Option<Value>> {
    let text = text_arg(i, a, 0)?;
    let styles = styles_arg(i, a, 1);
    let _culture = crate::culture::scope(i, a);
    match parse_in_range(i, &text, styles) {
        Ok(v) => Ok(Some(v)),
        Err(true) => Err(rustclr_core::ExecutionError::exception(
            rustclr_core::ClrExceptionKind::Overflow,
            "Value was either too large or too small for the type.",
        )),
        Err(false) => Err(bad_format(&text)),
    }
}

pub(crate) fn try_parse_ranged(i: &mut Interpreter, a: &[Value]) -> rustclr_core::ExecResult<Option<Value>> {
    let text = text_arg(i, a, 0)?;
    let styles = if a.len() == 4 { styles_arg(i, a, 1) } else { INTEGER };
    let _culture = crate::culture::scope(i, a);
    let wide = declaring_name(i) == "System.UInt64";
    let parsed = parse_in_range(i, &text, styles).ok();
    let ok = parsed.is_some();
    write_out_param(i, a, a.len() - 1, parsed.unwrap_or(number(0, wide)))?;
    Ok(Some(Value::I32(ok as i32)))
}

fn parse_i32(s: &str) -> rustclr_core::ExecResult<i32> {
    s.trim().parse::<i32>().map_err(|_| bad_format(s))
}

/// Banker's rounding, which is what `Math.Round` uses by default.
fn round_half_even(x: f64, digits: u32) -> f64 {
    let factor = crate::fmath::powi(10f64, digits as i32);
    let scaled = x * factor;
    let floor = crate::fmath::floor(scaled);
    let diff = scaled - floor;

    let rounded = if crate::fmath::abs(diff - 0.5) < f64::EPSILON {
        // Exactly halfway: pick the even neighbour.
        if (floor as i64) % 2 == 0 { floor } else { floor + 1.0 }
    } else {
        crate::fmath::round(scaled)
    };
    rounded / factor
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn round_uses_bankers_rounding_like_dotnet() {
        assert_eq!(round_half_even(2.5, 0), 2.0);
        assert_eq!(round_half_even(3.5, 0), 4.0);
        assert_eq!(round_half_even(-2.5, 0), -2.0);
        assert_eq!(round_half_even(2.4, 0), 2.0);
        assert_eq!(round_half_even(2.6, 0), 3.0);
    }

    #[test]
    fn round_honours_a_digit_count() {
        assert!(crate::fmath::abs(round_half_even(3.14159, 2) - 3.14) < 1e-12);
    }

    #[test]
    fn doubles_print_without_a_redundant_fraction() {
        assert_eq!(format_double(42.0), "42");
        assert_eq!(format_double(0.5), "0.5");
        assert_eq!(format_double(f64::NAN), "NaN");
    }
}

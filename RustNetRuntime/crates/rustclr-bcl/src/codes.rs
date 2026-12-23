//! `GetHashCode` of the built-in value types: the numbers .NET answers, which
//! a program may have printed or stored whatever the documentation says.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;
use rustclr_core::{ExecResult, Interpreter, Value};

fn folded(v: i64) -> i32 {
    v as i32 ^ (v >> 32) as i32
}

/// A decimal's: without the zeros its scale ends in, so `1.5m` and `1.50m`
/// answer the same.
fn of_decimal(v: &Value) -> i32 {
    let mut d = crate::decimal::decode(v);
    if d.mant == 0 {
        return 0;
    }
    while d.scale > 0 && d.mant % 10 == 0 {
        d.mant /= 10;
        d.scale -= 1;
    }
    let flags = d.scale << 16 | (d.neg as u32) << 31;
    (flags ^ (d.mant >> 64) as u32 ^ (d.mant >> 32) as u32 ^ d.mant as u32) as i32
}

/// The hash code of `v`, a value of the type called `name`; `None` for a type
/// that is not one of these.
pub(crate) fn code(i: &Interpreter, name: &str, v: &Value) -> Option<i32> {
    let float = || v.as_f64().unwrap_or(0.0);
    Some(match name {
        "System.Int32" | "System.UInt32" | "System.Int16" | "System.UInt16" | "System.SByte" | "System.Byte" => v.as_i64()? as i32,
        "System.Int64" | "System.UInt64" | "System.IntPtr" | "System.UIntPtr" | "System.TimeSpan" | "System.DateTime" => folded(v.as_i64()?),
        "System.Char" => {
            let c = v.as_i32()?;
            c | c << 16
        }
        "System.Boolean" => v.is_truthy() as i32,
        // Both zeros answer alike, and every NaN.
        "System.Single" => match float() {
            f if f == 0.0 => 0,
            f if f.is_nan() => 0x7F80_0000,
            f => (f as f32).to_bits() as i32,
        },
        "System.Double" => match float() {
            f if f == 0.0 => 0,
            f if f.is_nan() => 0x7FF0_0000,
            f => folded(f.to_bits() as i64),
        },
        "System.Decimal" => of_decimal(v),
        "System.Guid" => {
            let image = crate::gaps::guid_image(i, v);
            image.chunks_exact(4).fold(0, |all, b| all ^ i32::from_le_bytes([b[0], b[1], b[2], b[3]]))
        }
        _ => return None,
    })
}

fn native(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let v = match a.first() {
        Some(Value::Ref(r)) => i.load_indirect_public(r.clone())?,
        _ => arg(i, a, 0)?,
    };
    let of = i.current_native_method().map(|m| i.loader.registry.method(m).declaring_type);
    let code = of.and_then(|t| code(i, &i.loader.registry.ty(t).full_name(), &v));
    Ok(Some(Value::I32(match code {
        Some(code) => code,
        None => crate::equality::hash(i, &v)? as i32,
    })))
}

pub(crate) fn register(interp: &mut Interpreter) {
    for ty in ["Int32", "UInt32", "Int16", "UInt16", "SByte", "Byte", "Int64", "UInt64", "IntPtr", "UIntPtr", "TimeSpan", "Char", "Boolean", "Single", "Double", "Decimal", "Guid"] {
        interp.register_native(format!("System.{ty}::GetHashCode()"), native);
    }
}

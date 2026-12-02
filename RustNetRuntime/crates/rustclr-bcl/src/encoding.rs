//! The rest of `System.Text.Encoding`, for the full library.
//!
//! `strings` gives every tier UTF-8 and ASCII over strings and byte arrays.
//! This adds UTF-16 and Latin-1, spans and character arrays, and the members
//! that name an encoding. Other code pages are refused by `GetEncoding`, as
//! .NET refuses them without the code page package.

use crate::extras::k;
use crate::support::*;
use rustclr_core::{ClrArray, ClrExceptionKind, ClrObject, ClrString, ExecResult, ExecutionError, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;

const UTF8: i32 = 65001;
const ASCII: i32 = 20127;
const UTF16: i32 = 1200;
const UTF16_BE: i32 = 1201;
const LATIN1: i32 = 28591;

/// Code pages with the names `GetEncoding` takes; the first is the `WebName`.
const NAMES: [(i32, &[&str]); 5] = [
    (UTF8, &["utf-8", "utf8"]),
    (ASCII, &["us-ascii", "ascii"]),
    (UTF16, &["utf-16", "utf-16le", "unicode"]),
    (UTF16_BE, &["utf-16be", "unicodefffe"]),
    (LATIN1, &["iso-8859-1", "latin1"]),
];

fn instance(i: &mut Interpreter, code_page: i32) -> ExecResult<Option<Value>> {
    let Some(ty) = i.loader.registry.find_type_by_name("System.Text.Encoding") else {
        return Err(ExecutionError::exception(ClrExceptionKind::TypeLoad, "System.Text.Encoding is not registered"));
    };
    let h = i.alloc_object(ty);
    i.heap.with_mut::<ClrObject, _>(h, |o| {
        o.fields.resize(o.fields.len().max(1), Value::Null);
        o.fields[0] = Value::I32(code_page);
    });
    Ok(Some(Value::Obj(h)))
}

fn code_page(i: &mut Interpreter, a: &[Value]) -> i32 {
    let h = a.first().and_then(|v| v.as_handle()).unwrap_or_default();
    i.heap.with::<ClrObject, _>(h, |o| o.fields.first().and_then(|v| v.as_i32())).flatten().filter(|p| *p != 0).unwrap_or(UTF8)
}

fn encode(code_page: i32, units: &[u16]) -> Vec<u8> {
    match code_page {
        UTF16 => units.iter().flat_map(|u| u.to_le_bytes()).collect(),
        UTF16_BE => units.iter().flat_map(|u| u.to_be_bytes()).collect(),
        // One `?` for each character that has no place, a pair counting once.
        ASCII | LATIN1 => char::decode_utf16(units.iter().copied())
            .map(|c| c.map(|c| c as u32).unwrap_or(u32::MAX))
            .map(|c| if c < if code_page == ASCII { 0x80 } else { 0x100 } { c as u8 } else { b'?' })
            .collect(),
        _ => String::from_utf16_lossy(units).into_bytes(),
    }
}

fn decode(code_page: i32, bytes: &[u8]) -> Vec<u16> {
    let wide = |join: fn([u8; 2]) -> u16| {
        let mut units: Vec<u16> = bytes.chunks_exact(2).map(|b| join([b[0], b[1]])).collect();
        if bytes.len() % 2 == 1 {
            units.push(0xFFFD);
        }
        units
    };
    match code_page {
        UTF16 => wide(u16::from_le_bytes),
        UTF16_BE => wide(u16::from_be_bytes),
        ASCII => bytes.iter().map(|b| if *b < 0x80 { *b as u16 } else { b'?' as u16 }).collect(),
        LATIN1 => bytes.iter().map(|b| *b as u16).collect(),
        _ => String::from_utf8_lossy(bytes).encode_utf16().collect(),
    }
}

/// The items of a string, array or span argument, as integers, narrowed to
/// the (index, count) that follow it where the call has them.
fn run(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Vec<i32>> {
    let v = arg(i, a, n)?;
    let h = v.as_handle().filter(|h| !h.is_null());
    let units = h.and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.units.iter().map(|u| *u as i32).collect::<Vec<_>>()));
    let items = match (units, h) {
        (Some(units), _) => units,
        (None, Some(h)) => {
            let values = match i.heap.with::<ClrArray, _>(h, |_| ()) {
                Some(_) => crate::support::array_values(i, h),
                None => crate::spans::values(i, &v).unwrap_or_default(),
            };
            values.iter().map(|v| v.as_i32().unwrap_or(0)).collect()
        }
        // A default span is empty; a null array or string is refused below.
        (None, None) => Vec::new(),
    };
    if a.len() == n + 3 {
        let (start, count) = (arg_i32(i, a, n + 1)?, arg_i32(i, a, n + 2)?);
        if start < 0 || count < 0 || start as usize + count as usize > items.len() {
            return Err(ExecutionError::exception(
                ClrExceptionKind::ArgumentOutOfRange,
                "Index and count must refer to a location within the buffer.",
            ));
        }
        return Ok(items[start as usize..(start + count) as usize].to_vec());
    }
    Ok(items)
}

fn encoded(i: &mut Interpreter, a: &[Value]) -> ExecResult<Vec<u8>> {
    let page = code_page(i, a);
    let units: Vec<u16> = run(i, a, 1)?.into_iter().map(|u| u as u16).collect();
    Ok(encode(page, &units))
}

fn decoded(i: &mut Interpreter, a: &[Value]) -> ExecResult<Vec<u16>> {
    let page = code_page(i, a);
    let bytes: Vec<u8> = run(i, a, 1)?.into_iter().map(|b| b as u8).collect();
    Ok(decode(page, &bytes))
}

/// `Equals(object)` of the primitives the minimal tier leaves out.
fn register_boxed_equals(interp: &mut Interpreter) {
    use crate::numerics::equals_boxed;
    interp.register_native("System.Byte::Equals(object)", equals_boxed::<5>);
    interp.register_native("System.SByte::Equals(object)", equals_boxed::<6>);
    interp.register_native("System.Int16::Equals(object)", equals_boxed::<7>);
    interp.register_native("System.UInt16::Equals(object)", equals_boxed::<8>);
    interp.register_native("System.UInt32::Equals(object)", equals_boxed::<9>);
    interp.register_native("System.UInt64::Equals(object)", equals_boxed::<10>);
    interp.register_native("System.Single::Equals(object)", equals_boxed::<11>);
    // The typed overloads, `IEquatable<T>` among them.
    interp.register_native("System.Int32::Equals/1", equals_boxed::<0>);
    interp.register_native("System.Int64::Equals/1", equals_boxed::<1>);
    interp.register_native("System.Double::Equals/1", equals_boxed::<2>);
    interp.register_native("System.Boolean::Equals/1", equals_boxed::<3>);
    interp.register_native("System.Char::Equals/1", equals_boxed::<4>);
    interp.register_native("System.Byte::Equals/1", equals_boxed::<5>);
    interp.register_native("System.SByte::Equals/1", equals_boxed::<6>);
    interp.register_native("System.Int16::Equals/1", equals_boxed::<7>);
    interp.register_native("System.UInt16::Equals/1", equals_boxed::<8>);
    interp.register_native("System.UInt32::Equals/1", equals_boxed::<9>);
    interp.register_native("System.UInt64::Equals/1", equals_boxed::<10>);
    interp.register_native("System.Single::Equals/1", equals_boxed::<11>);
}

/// `List<T>.CopyTo` and `string.CopyTo`.
fn register_copies(interp: &mut Interpreter) {
    fn copy(i: &mut Interpreter, items: &[Value], from: i32, target: Value, at: i32, count: i32) -> ExecResult<Option<Value>> {
        let Some(target) = target.as_handle().filter(|h| !h.is_null()) else {
            return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'destinationArray')"));
        };
        let room = i.heap.with::<ClrArray, _>(target, |a| a.len()).unwrap_or(0) as i64;
        if from < 0 || at < 0 || count < 0 {
            return Err(ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, "Non-negative number required."));
        }
        if from as i64 + count as i64 > items.len() as i64 || at as i64 + count as i64 > room {
            return Err(ExecutionError::exception(
                ClrExceptionKind::Argument,
                "Destination array was not long enough. Check the destination index, length, and the array's lower bounds. (Parameter 'destinationArray')",
            ));
        }
        i.heap.with_mut::<ClrArray, _>(target, |a| {
            for n in 0..count as usize {
                a.storage.set(at as usize + n, &items[from as usize + n]);
            }
        });
        Ok(None)
    }
    fn list(i: &mut Interpreter, a: &[Value]) -> ExecResult<Vec<Value>> {
        let this = arg_handle(i, a, 0)?;
        let items = crate::collections::list_items(i, this);
        Ok(crate::collections::elements(i, items))
    }
    interp.register_native("System.Collections.Generic.List`1::CopyTo/1", |i, a| {
        let items = list(i, a)?;
        let target = arg(i, a, 1)?;
        copy(i, &items, 0, target, 0, items.len() as i32)
    });
    interp.register_native("System.Collections.Generic.List`1::CopyTo/2", |i, a| {
        let items = list(i, a)?;
        let (target, at) = (arg(i, a, 1)?, arg_i32(i, a, 2)?);
        copy(i, &items, 0, target, at, items.len() as i32)
    });
    interp.register_native("System.Collections.Generic.List`1::CopyTo/4", |i, a| {
        let items = list(i, a)?;
        let (from, target, at, count) = (arg_i32(i, a, 1)?, arg(i, a, 2)?, arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
        copy(i, &items, from, target, at, count)
    });
    interp.register_native("System.String::CopyTo/4", |i, a| {
        let items: Vec<Value> = run(i, &a[..1], 0)?.into_iter().map(Value::I32).collect();
        let (from, target, at, count) = (arg_i32(i, a, 1)?, arg(i, a, 2)?, arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
        copy(i, &items, from, target, at, count)
    });
}

pub(crate) fn register(interp: &mut Interpreter) {
    register_boxed_equals(interp);
    register_copies(interp);
    let key = |m: &str| k(format!("System.Text.Encoding::{m}"));
    interp.register_native(key("get_Unicode()"), |i, _| instance(i, UTF16));
    interp.register_native(key("get_BigEndianUnicode()"), |i, _| instance(i, UTF16_BE));
    interp.register_native(key("get_Latin1()"), |i, _| instance(i, LATIN1));
    interp.register_native(key("get_Default()"), |i, _| instance(i, UTF8));
    interp.register_native(key("GetEncoding(int)"), |i, a| {
        let page = arg_i32(i, a, 0)?;
        if !NAMES.iter().any(|(p, _)| *p == page) {
            return Err(ExecutionError::exception(
                ClrExceptionKind::Managed("System.NotSupportedException".into()),
                format!("No data is available for encoding {page}."),
            ));
        }
        instance(i, page)
    });
    interp.register_native(key("GetEncoding(string)"), |i, a| {
        let name = arg_string(i, a, 0)?;
        let wanted = name.trim().to_ascii_lowercase();
        match NAMES.iter().find(|(_, names)| names.contains(&wanted.as_str())) {
            Some((page, _)) => instance(i, *page),
            None => Err(ExecutionError::exception(
                ClrExceptionKind::Argument,
                format!("'{name}' is not a supported encoding name. (Parameter 'name')"),
            )),
        }
    });
    for name in ["get_WebName()", "get_HeaderName()", "get_BodyName()"] {
        interp.register_native(key(name), |i, a| {
            let page = code_page(i, a);
            let name = NAMES.iter().find(|(p, _)| *p == page).map(|(_, n)| n[0]).unwrap_or("utf-8");
            Ok(Some(string_value(i, name)))
        });
    }
    // Typed keys are tried first, so these replace the ones of `strings` too.
    for name in ["GetBytes(string)", "GetBytes/1", "GetBytes/3"] {
        interp.register_native(key(name), |i, a| {
            let bytes = encoded(i, a)?;
            Ok(Some(Value::Obj(byte_array(i, &bytes))))
        });
    }
    for name in ["GetString(byte[])", "GetString(byte[],int,int)", "GetString/1"] {
        interp.register_native(key(name), |i, a| {
            let units = decoded(i, a)?;
            Ok(Some(Value::Obj(i.alloc_clr_string(ClrString { units }))))
        });
    }
    for name in ["GetByteCount(string)", "GetByteCount/1"] {
        interp.register_native(key(name), |i, a| Ok(Some(Value::I32(encoded(i, a)?.len() as i32))));
    }
    interp.register_native(key("GetCharCount/1"), |i, a| Ok(Some(Value::I32(decoded(i, a)?.len() as i32))));
    for name in ["GetChars/1", "GetChars/3"] {
        interp.register_native(key(name), |i, a| {
            let units = decoded(i, a)?;
            let char_type = i.loader.primitive_type(rustclr_core::Primitive::Char);
            let array = i.alloc_array(char_type, units.len());
            i.heap.with_mut::<ClrArray, _>(array, |x| {
                for (n, u) in units.iter().enumerate() {
                    x.storage.set(n, &Value::I32(*u as i32));
                }
            });
            Ok(Some(Value::Obj(array)))
        });
    }
    // `GetPreamble`: the byte order mark, which UTF-8 has too.
    interp.register_native(key("GetPreamble()"), |i, a| {
        let mark: &[u8] = match code_page(i, a) {
            UTF8 => &[0xEF, 0xBB, 0xBF],
            UTF16 => &[0xFF, 0xFE],
            UTF16_BE => &[0xFE, 0xFF],
            _ => &[],
        };
        Ok(Some(Value::Obj(byte_array(i, mark))))
    });
    // `new UTF8Encoding(...)`: the mark is the caller's to write, and invalid
    // bytes become U+FFFD whatever the second argument says.
    for name in [".ctor()", ".ctor/1", ".ctor/2"] {
        interp.register_native(k(format!("System.Text.UTF8Encoding::{name}")), |i, a| {
            let h = arg_handle(i, a, 0)?;
            i.heap.with_mut::<ClrObject, _>(h, |o| {
                if let Some(first) = o.fields.first_mut() {
                    *first = Value::I32(UTF8);
                }
            });
            Ok(None)
        });
    }
}

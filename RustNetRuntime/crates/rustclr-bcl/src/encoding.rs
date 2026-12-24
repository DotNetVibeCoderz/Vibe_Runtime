//! The rest of `System.Text.Encoding`, for the full library.
//!
//! `strings` gives every tier UTF-8 and ASCII over strings and byte arrays.
//! This adds UTF-16 and Latin-1, spans and character arrays, and the members
//! that name an encoding. Other code pages are refused by `GetEncoding`, as
//! .NET refuses them without the code page package.

use crate::extras::k;
use crate::support::*;
use rustclr_core::objects::ArrayStorage;
use rustclr_core::{ClrArray, ClrExceptionKind, ClrObject, ClrString, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

const UTF8: i32 = 65001;
const ASCII: i32 = 20127;
const UTF16: i32 = 1200;
const UTF16_BE: i32 = 1201;
const LATIN1: i32 = 28591;
const UTF32: i32 = 12000;
const UTF32_BE: i32 = 12001;

/// Code pages with the names `GetEncoding` takes; the first is the `WebName`.
const NAMES: [(i32, &[&str]); 7] = [
    (UTF8, &["utf-8", "utf8"]),
    (ASCII, &["us-ascii", "ascii"]),
    (UTF16, &["utf-16", "utf-16le", "unicode"]),
    (UTF16_BE, &["utf-16BE", "unicodefffe"]),
    (LATIN1, &["iso-8859-1", "latin1"]),
    (UTF32, &["utf-32", "utf-32le"]),
    (UTF32_BE, &["utf-32BE"]),
];

/// An encoding object's fields: the code page, how it was made, and what it
/// does with text or bytes it has no answer for (null is the replacement).
const PAGE: usize = 0;
const HOW: usize = 1;
const ENCODER: usize = 2;
const DECODER: usize = 3;

/// `new UTF8Encoding(false)`: no byte order mark.
const NO_MARK: i32 = 1;
/// A clone, whose fallbacks may be set.
const WRITABLE: i32 = 2;

fn instance(i: &mut Interpreter, code_page: i32) -> ExecResult<Option<Value>> {
    // `Encoding.Unicode is UnicodeEncoding` holds, as `UTF8Encoding` does.
    let own = match code_page {
        UTF8 => "System.Text.UTF8Encoding",
        UTF16 | UTF16_BE => "System.Text.UnicodeEncoding",
        ASCII => "System.Text.ASCIIEncoding",
        UTF32 | UTF32_BE => "System.Text.UTF32Encoding",
        _ => "System.Text.Encoding",
    };
    let registry = &i.loader.registry;
    let Some(ty) = registry.find_type_by_name(own).or_else(|| registry.find_type_by_name("System.Text.Encoding")) else {
        return Err(ExecutionError::exception(ClrExceptionKind::TypeLoad, "System.Text.Encoding is not registered"));
    };
    let h = i.alloc_object(ty);
    set(i, h, PAGE, Value::I32(code_page));
    Ok(Some(Value::Obj(h)))
}

fn set(i: &mut Interpreter, h: Handle, slot: usize, v: Value) {
    i.heap.with_mut::<ClrObject, _>(h, |o| {
        if o.fields.len() <= slot {
            o.fields.resize(DECODER + 1, Value::Null);
        }
        o.fields[slot] = v;
    });
}

fn get(i: &Interpreter, h: Handle, slot: usize) -> Value {
    i.heap.with::<ClrObject, _>(h, |o| o.fields.get(slot).cloned()).flatten().unwrap_or(Value::Null)
}

fn code_page(i: &mut Interpreter, a: &[Value]) -> i32 {
    let h = a.first().and_then(|v| v.as_handle()).unwrap_or_default();
    get(i, h, PAGE).as_i32().filter(|p| *p != 0).unwrap_or(UTF8)
}

fn how(i: &Interpreter, h: Handle) -> i32 {
    get(i, h, HOW).as_i32().unwrap_or(0)
}

fn encode(code_page: i32, units: &[u16]) -> Vec<u8> {
    let points = |write: fn(u32) -> [u8; 4]| char::decode_utf16(units.iter().copied()).flat_map(|c| write(c.unwrap_or('\u{FFFD}') as u32)).collect();
    // UTF-16 has no byte pair for half of a surrogate pair either.
    let wide = |write: fn(u16) -> [u8; 2]| {
        let mut both = [0u16; 2];
        char::decode_utf16(units.iter().copied()).flat_map(|c| c.unwrap_or('\u{FFFD}').encode_utf16(&mut both).iter().flat_map(|u| write(*u)).collect::<Vec<u8>>()).collect()
    };
    match code_page {
        UTF16 => wide(u16::to_le_bytes),
        UTF16_BE => wide(u16::to_be_bytes),
        UTF32 => points(u32::to_le_bytes),
        UTF32_BE => points(u32::to_be_bytes),
        // One `?` for each character that has no place, a pair counting once.
        ASCII | LATIN1 => char::decode_utf16(units.iter().copied())
            .map(|c| c.map(|c| c as u32).unwrap_or(u32::MAX))
            .map(|c| if c < limit(code_page) { c as u8 } else { b'?' })
            .collect(),
        _ => String::from_utf16_lossy(units).into_bytes(),
    }
}

/// The first character number a one-byte encoding has no byte for.
fn limit(code_page: i32) -> u32 {
    match code_page {
        ASCII => 0x80,
        LATIN1 => 0x100,
        _ => u32::MAX,
    }
}

fn decode(code_page: i32, bytes: &[u8]) -> Vec<u16> {
    let wide = |join: fn([u8; 2]) -> u16| {
        let units = bytes.chunks_exact(2).map(|b| join([b[0], b[1]]));
        let mut text: Vec<u16> = Vec::with_capacity(bytes.len() / 2 + 1);
        for c in char::decode_utf16(units) {
            text.extend_from_slice(c.unwrap_or('\u{FFFD}').encode_utf16(&mut [0; 2]));
        }
        if bytes.len() % 2 == 1 {
            text.push(0xFFFD);
        }
        text
    };
    let points = |read: fn([u8; 4]) -> u32| {
        let text: String = bytes.chunks(4).map(|b| b.try_into().ok().and_then(|b| char::from_u32(read(b))).unwrap_or('\u{FFFD}')).collect();
        text.encode_utf16().collect()
    };
    match code_page {
        UTF16 => wide(u16::from_le_bytes),
        UTF16_BE => wide(u16::from_be_bytes),
        UTF32 => points(u32::from_le_bytes),
        UTF32_BE => points(u32::from_be_bytes),
        ASCII => bytes.iter().map(|b| if *b < 0x80 { *b as u16 } else { b'?' as u16 }).collect(),
        LATIN1 => bytes.iter().map(|b| *b as u16).collect(),
        _ => String::from_utf8_lossy(bytes).encode_utf16().collect(),
    }
}

/// The first thing from `from` on that `code_page` cannot write: where, and
/// how many units it takes.
pub(crate) fn unfit(code_page: i32, units: &[u16], from: usize) -> Option<(usize, usize)> {
    let mut at = from;
    for c in char::decode_utf16(units[from.min(units.len())..].iter().copied()) {
        let size = c.as_ref().map_or(1, |c| c.len_utf16());
        if c.map_or(true, |c| c as u32 >= limit(code_page)) {
            return Some((at, size));
        }
        at += size;
    }
    None
}

/// The first bytes from `from` on that are no text in `code_page`.
pub(crate) fn invalid(code_page: i32, bytes: &[u8], from: usize) -> Option<(usize, usize)> {
    let rest = &bytes[from.min(bytes.len())..];
    let wide = |join: fn([u8; 2]) -> u16| {
        let mut at = 0;
        for c in char::decode_utf16(rest.chunks_exact(2).map(|b| join([b[0], b[1]]))) {
            match c {
                Ok(c) => at += 2 * c.len_utf16(),
                Err(_) => return Some((at, 2)),
            }
        }
        (rest.len() % 2 == 1).then_some((rest.len() - 1, 1))
    };
    let points = |read: fn([u8; 4]) -> u32| {
        let bad = rest.chunks(4).position(|b| b.try_into().ok().and_then(|b| char::from_u32(read(b))).is_none())?;
        Some((bad * 4, 4.min(rest.len() - bad * 4)))
    };
    let found = match code_page {
        UTF16 => wide(u16::from_le_bytes),
        UTF16_BE => wide(u16::from_be_bytes),
        UTF32 => points(u32::from_le_bytes),
        UTF32_BE => points(u32::from_be_bytes),
        ASCII => rest.iter().position(|b| *b >= 0x80).map(|at| (at, 1)),
        LATIN1 => None,
        _ => core::str::from_utf8(rest).err().map(|e| (e.valid_up_to(), e.error_len().unwrap_or(rest.len() - e.valid_up_to()))),
    };
    found.map(|(at, size)| (from + at, size))
}

/// The (index, count) that follow argument `n`, where the call has them.
fn narrowed<T: Clone>(i: &mut Interpreter, a: &[Value], n: usize, items: Vec<T>) -> ExecResult<Vec<T>> {
    if a.len() != n + 3 {
        return Ok(items);
    }
    let (start, count) = (arg_i32(i, a, n + 1)?, arg_i32(i, a, n + 2)?);
    if start < 0 || count < 0 || start as usize + count as usize > items.len() {
        return Err(ExecutionError::exception(
            ClrExceptionKind::ArgumentOutOfRange,
            "Index and count must refer to a location within the buffer.",
        ));
    }
    Ok(items[start as usize..(start + count) as usize].to_vec())
}

/// Argument `n`, which may be a span: an array or a string in one is read
/// where it is. A null one of those is refused, a default span is empty.
fn run<T: Clone>(i: &mut Interpreter, a: &[Value], n: usize, name: &str, array: fn(&ArrayStorage) -> Option<&[T]>, text: fn(&[u16]) -> Option<&[T]>, number: fn(i32) -> T) -> ExecResult<Vec<T>> {
    let v = arg(i, a, n)?;
    let Some(h) = v.as_handle().filter(|h| !h.is_null()) else {
        let span = i.current_native_method().is_some_and(|m| matches!(i.loader.registry.method(m).signature.params.get(n - 1).map(|p| p.unwrap_modifiers()), Some(rustclr_core::metadata::TypeSig::GenericInst { .. })));
        if span {
            return Ok(Vec::new());
        }
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, format!("Value cannot be null. (Parameter '{name}')")));
    };
    if let Some(items) = i.heap.with::<ClrString, _>(h, |s| text(&s.units).map(|t| t.to_vec())).flatten() {
        return narrowed(i, a, n, items);
    }
    let (source, start, length) = crate::spans::window_of(i, a, n)?;
    if let crate::spans::Source::Array(of) = source {
        let part = i.heap.with::<ClrArray, _>(of, |x| array(&x.storage).and_then(|s| s.get(start as usize..(start + length) as usize)).map(|s| s.to_vec()));
        if let Some(items) = part.flatten() {
            return narrowed(i, a, n, items);
        }
    }
    let values = match i.heap.with::<ClrArray, _>(h, |_| ()) {
        Some(_) => crate::support::array_values(i, h),
        None => crate::spans::values(i, &v).unwrap_or_default(),
    };
    let items = values.iter().map(|v| number(v.as_i32().unwrap_or(0))).collect();
    narrowed(i, a, n, items)
}

fn units_at(i: &mut Interpreter, a: &[Value], n: usize, name: &str) -> ExecResult<Vec<u16>> {
    fn chars(s: &ArrayStorage) -> Option<&[u16]> {
        match s {
            ArrayStorage::Char(v) | ArrayStorage::U16(v) => Some(v),
            _ => None,
        }
    }
    run(i, a, n, name, chars, |t| Some(t), |v| v as u16)
}

fn bytes_at(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Vec<u8>> {
    fn bytes(s: &ArrayStorage) -> Option<&[u8]> {
        match s {
            ArrayStorage::U8(v) => Some(v),
            _ => None,
        }
    }
    run(i, a, n, "bytes", bytes, |_| None, |v| v as u8)
}

/// Whether a class of the program's own does the conversion: it overrides both
/// `count` and `convert`. One that only builds on `UTF8Encoding` does not, and
/// asking it would lead back here.
fn own_class(i: &mut Interpreter, a: &[Value], count: &str, convert: &str) -> bool {
    let mut at = i.type_of(a.first().and_then(|v| v.as_handle()).unwrap_or_default());
    let registry = &i.loader.registry;
    let (mut counts, mut converts) = (false, false);
    while let Some(ty) = at.filter(|t| t.is_valid()).map(|t| registry.ty(t)).filter(|t| t.assembly.index() != 0) {
        for m in ty.methods.iter().map(|m| registry.method(*m)) {
            counts |= m.name == count && m.signature.params.len() == 3;
            converts |= m.name == convert && m.signature.params.len() == 5;
        }
        at = ty.base;
    }
    counts && converts
}

fn char_array(i: &mut Interpreter, units: &[u16]) -> Value {
    let char_type = i.loader.primitive_type(rustclr_core::Primitive::Char);
    let array = i.alloc_array(char_type, units.len());
    i.heap.with_mut::<ClrArray, _>(array, |x| {
        if let ArrayStorage::Char(v) = &mut x.storage {
            v.copy_from_slice(units);
        } else {
            for (n, u) in units.iter().enumerate() {
                x.storage.set(n, &Value::I32(*u as i32));
            }
        }
    });
    Value::Obj(array)
}

fn encoded(i: &mut Interpreter, a: &[Value]) -> ExecResult<Vec<u8>> {
    let name = if a.len() == 2 && a[1].as_handle().is_some_and(|h| h.is_null()) { "s" } else { "chars" };
    let units = units_at(i, a, 1, name)?;
    let page = code_page(i, a);
    let this = a[0].as_handle().unwrap_or_default();
    let fallback = get(i, this, ENCODER);
    let by = if own_class(i, a, "GetByteCount", "GetBytes") {
        a[0].clone()
    } else if fallback.as_handle().is_some_and(|h| !h.is_null()) && unfit(page, &units, 0).is_some() {
        fallback
    } else {
        return Ok(encode(page, &units));
    };
    let chars = char_array(i, &units);
    let made = crate::gaps::forward_static(i, "RustBCL.Further.Fallbacks", "Encode", vec![Value::I32(page), chars, by], false)?;
    let made = made.and_then(|v| v.as_handle()).unwrap_or_default();
    Ok(i.heap.with::<ClrArray, _>(made, |x| if let ArrayStorage::U8(b) = &x.storage { b.to_vec() } else { Vec::new() }).unwrap_or_default())
}

fn decoded(i: &mut Interpreter, a: &[Value]) -> ExecResult<Vec<u16>> {
    let bytes = bytes_at(i, a, 1)?;
    let page = code_page(i, a);
    let this = a[0].as_handle().unwrap_or_default();
    let fallback = get(i, this, DECODER);
    let by = if own_class(i, a, "GetCharCount", "GetChars") {
        a[0].clone()
    } else if fallback.as_handle().is_some_and(|h| !h.is_null()) && invalid(page, &bytes, 0).is_some() {
        fallback
    } else {
        return Ok(decode(page, &bytes));
    };
    let array = Value::Obj(byte_array(i, &bytes));
    let made = crate::gaps::forward_static(i, "RustBCL.Further.Fallbacks", "Decode", vec![Value::I32(page), array, by], false)?;
    let made = made.and_then(|v| v.as_handle()).unwrap_or_default();
    Ok(i.heap.with::<ClrArray, _>(made, |x| if let ArrayStorage::Char(b) = &x.storage { b.to_vec() } else { Vec::new() }).unwrap_or_default())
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
        let text = arg_handle(i, a, 0)?;
        let items = i.heap.with::<ClrString, _>(text, |s| s.units.iter().map(|u| Value::I32(*u as i32)).collect::<Vec<_>>()).ok_or_else(ExecutionError::null_reference)?;
        let (from, target, at, count) = (arg_i32(i, a, 1)?, arg(i, a, 2)?, arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
        copy(i, &items, from, target, at, count)
    });
}

pub(crate) fn register(interp: &mut Interpreter) {
    register_boxed_equals(interp);
    register_copies(interp);
    let key = |m: &str| k(format!("System.Text.Encoding::{m}"));
    interp.register_native(key("get_UTF8()"), |i, _| instance(i, UTF8));
    interp.register_native(key("get_ASCII()"), |i, _| instance(i, ASCII));
    interp.register_native(key("get_UTF32()"), |i, _| instance(i, UTF32));
    interp.register_native(key("RegisterProvider/1"), |_i, _a| Ok(None));
    interp.register_native(key("get_EncodingName()"), |i, a| {
        let name = match code_page(i, a) {
            ASCII => "US-ASCII",
            UTF16 => "Unicode",
            UTF16_BE => "Unicode (Big-Endian)",
            LATIN1 => "Western European (ISO)",
            UTF32 => "Unicode (UTF-32)",
            UTF32_BE => "Unicode (UTF-32 Big-Endian)",
            _ => "Unicode (UTF-8)",
        };
        Ok(Some(string_value(i, name)))
    });
    interp.register_native(key("get_IsSingleByte()"), |i, a| Ok(Some(Value::I32(matches!(code_page(i, a), ASCII | LATIN1) as i32))));
    // The most there could be, half a pair left over from before included.
    interp.register_native(key("GetMaxByteCount(int)"), |i, a| {
        let n = arg_i32(i, a, 1)? + 1;
        Ok(Some(Value::I32(n * match code_page(i, a) { UTF8 => 3, UTF16 | UTF16_BE => 2, UTF32 | UTF32_BE => 4, _ => 1 })))
    });
    interp.register_native(key("GetMaxCharCount(int)"), |i, a| {
        let n = arg_i32(i, a, 1)?;
        Ok(Some(Value::I32(match code_page(i, a) { UTF8 => n + 1, UTF16 | UTF16_BE => (n >> 1) + (n & 1) + 1, UTF32 | UTF32_BE => n / 2 + 2, _ => n })))
    });
    // Into the caller's array, or a span.
    for (name, bytes) in [("GetBytes", true), ("GetChars", false)] {
        let into: [(&str, rustclr_core::NativeFn); 2] = if bytes {
            [("/5", |i, a| into_array(i, a, true)), ("/2", |i, a| into_span(i, a, true))]
        } else {
            [("/5", |i, a| into_array(i, a, false)), ("/2", |i, a| into_span(i, a, false))]
        };
        for (shape, f) in into {
            interp.register_native(key(&format!("{name}{shape}")), f);
        }
    }
    interp.register_native(key("GetByteCount/3"), |i, a| Ok(Some(Value::I32(encoded(i, a)?.len() as i32))));
    interp.register_native(key("GetCharCount/3"), |i, a| Ok(Some(Value::I32(decoded(i, a)?.len() as i32))));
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
        match NAMES.iter().find(|(_, names)| names.iter().any(|n| n.eq_ignore_ascii_case(&wanted))) {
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
            Ok(Some(char_array(i, &units)))
        });
    }
    // `GetPreamble`: the byte order mark, unless it was made without one.
    interp.register_native(key("GetPreamble()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let mark: &[u8] = match code_page(i, a) {
            _ if how(i, this) & NO_MARK != 0 || own_class(i, a, "GetByteCount", "GetBytes") => &[],
            UTF8 => &[0xEF, 0xBB, 0xBF],
            UTF16 => &[0xFF, 0xFE],
            UTF16_BE => &[0xFE, 0xFF],
            UTF32 => &[0xFF, 0xFE, 0, 0],
            UTF32_BE => &[0, 0, 0xFE, 0xFF],
            _ => &[],
        };
        Ok(Some(Value::Obj(byte_array(i, mark))))
    });
    interp.register_native(key("get_IsReadOnly()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(Value::I32((how(i, this) & WRITABLE == 0) as i32)))
    });
    interp.register_native(key("Clone()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let ty = i.type_of(this).ok_or_else(ExecutionError::null_reference)?;
        let copy = i.alloc_object(ty);
        let fields = i.heap.with::<ClrObject, _>(this, |o| o.fields.clone()).unwrap_or_default();
        i.heap.with_mut::<ClrObject, _>(copy, |o| o.fields = fields);
        let how = how(i, this) | WRITABLE;
        set(i, copy, HOW, Value::I32(how));
        Ok(Some(Value::Obj(copy)))
    });
    #[cfg(managed_types)]
    register_fallbacks(interp);
    // A program's own encoding: `: base(codePage)`, 0 when it names none.
    for ctor in ["System.Text.Encoding::.ctor()", "System.Text.Encoding::.ctor/1", "System.Text.Encoding::.ctor/3"] {
        interp.register_native(ctor, |i, a| {
            let h = arg_handle(i, a, 0)?;
            let page = if a.len() > 1 { arg_i32(i, a, 1)? } else { 0 };
            set(i, h, PAGE, Value::I32(page));
            if a.len() > 3 {
                let (encoder, decoder) = (arg(i, a, 2)?, arg(i, a, 3)?);
                set(i, h, ENCODER, encoder);
                set(i, h, DECODER, decoder);
            }
            Ok(None)
        });
    }
    // (mark, throw): `new UTF8Encoding()` writes no mark, the others do.
    interp.register_native("System.Text.UTF8Encoding::.ctor()", |i, a| constructed(i, a, UTF8, false, false));
    interp.register_native("System.Text.UTF8Encoding::.ctor/1", |i, a| {
        let mark = arg_bool(i, a, 1)?;
        constructed(i, a, UTF8, mark, false)
    });
    interp.register_native("System.Text.UTF8Encoding::.ctor/2", |i, a| {
        let (mark, strict) = (arg_bool(i, a, 1)?, arg_bool(i, a, 2)?);
        constructed(i, a, UTF8, mark, strict)
    });
    interp.register_native("System.Text.ASCIIEncoding::.ctor()", |i, a| constructed(i, a, ASCII, true, false));
    interp.register_native("System.Text.UnicodeEncoding::.ctor()", |i, a| constructed(i, a, UTF16, true, false));
    interp.register_native("System.Text.UTF32Encoding::.ctor()", |i, a| constructed(i, a, UTF32, true, false));
    // (big-endian, mark[, throw])
    for name in [".ctor/2", ".ctor/3"] {
        interp.register_native(k(format!("System.Text.UnicodeEncoding::{name}")), |i, a| {
            let page = if arg_bool(i, a, 1)? { UTF16_BE } else { UTF16 };
            let (mark, strict) = (arg_bool(i, a, 2)?, a.len() > 3 && arg_bool(i, a, 3)?);
            constructed(i, a, page, mark, strict)
        });
        interp.register_native(k(format!("System.Text.UTF32Encoding::{name}")), |i, a| {
            let page = if arg_bool(i, a, 1)? { UTF32_BE } else { UTF32 };
            let (mark, strict) = (arg_bool(i, a, 2)?, a.len() > 3 && arg_bool(i, a, 3)?);
            constructed(i, a, page, mark, strict)
        });
    }
}

/// What an encoding does with what it cannot convert, for the C# side.
#[cfg(managed_types)]
fn register_fallbacks(interp: &mut Interpreter) {
    // Slot 2 holds the encoder's, 3 the decoder's.
    interp.register_native("RustBCL.Further.Known::Page/2", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let page = arg(i, a, 1)?;
        i.heap.with_mut::<rustclr_core::ClrObject, _>(this, |o| if let Some(f) = o.fields.first_mut() { *f = page });
        Ok(None)
    });
    interp.register_native("RustBCL.Further.Known::Fallback/3", |i, a| {
        let (this, slot, given) = (arg_handle(i, a, 0)?, arg_i32(i, a, 1)? as usize, arg(i, a, 2)?);
        if this.is_null() {
            return Err(ExecutionError::null_reference());
        }
        if given.as_handle().is_some_and(|h| !h.is_null()) {
            set(i, this, slot, given);
        }
        Ok(Some(get(i, this, slot)))
    });
    // The next place a conversion needs one: the index, times eight, and how
    // much is no good; -1 when all of it is.
    fn place(found: Option<(usize, usize)>) -> ExecResult<Option<Value>> {
        Ok(Some(Value::I32(found.map_or(-1, |(at, size)| (at * 8 + size) as i32))))
    }
    interp.register_native("RustBCL.Further.Known::Unfit/3", |i, a| {
        let (page, from) = (arg_i32(i, a, 0)?, arg_i32(i, a, 2)? as usize);
        let units = units_at(i, &a[..2], 1, "chars")?;
        place(unfit(page, &units, from))
    });
    interp.register_native("RustBCL.Further.Known::Invalid/3", |i, a| {
        let (page, from) = (arg_i32(i, a, 0)?, arg_i32(i, a, 2)? as usize);
        let bytes = bytes_at(i, &a[..2], 1)?;
        place(invalid(page, &bytes, from))
    });
}

fn constructed(i: &mut Interpreter, a: &[Value], page: i32, mark: bool, strict: bool) -> ExecResult<Option<Value>> {
    let h = arg_handle(i, a, 0)?;
    set(i, h, PAGE, Value::I32(page));
    set(i, h, HOW, Value::I32(if mark { 0 } else { NO_MARK }));
    #[cfg(managed_types)]
    if strict {
        crate::gaps::forward_static(i, "RustBCL.Further.Fallbacks", "Strict", vec![Value::Obj(h)], false)?;
    }
    let _ = strict;
    Ok(None)
}

/// `GetBytes(chars, index, count, bytes, at)` and `GetChars` likewise: how
/// many were written.
fn into_array(i: &mut Interpreter, a: &[Value], to_bytes: bool) -> ExecResult<Option<Value>> {
    let made: Vec<i32> = if to_bytes {
        encoded(i, &a[..4])?.into_iter().map(|b| b as i32).collect()
    } else {
        decoded(i, &a[..4])?.into_iter().map(|u| u as i32).collect()
    };
    let (target, at) = (arg_handle(i, a, 4)?, arg_i32(i, a, 5)?);
    let room = i.heap.with::<ClrArray, _>(target, |x| x.len()).ok_or_else(ExecutionError::null_reference)?;
    if at < 0 || at as usize + made.len() > room {
        return Err(too_small(to_bytes));
    }
    i.heap.with_mut::<ClrArray, _>(target, |x| {
        for (n, v) in made.iter().enumerate() {
            x.storage.set(at as usize + n, &Value::I32(*v));
        }
    });
    Ok(Some(Value::I32(made.len() as i32)))
}

fn into_span(i: &mut Interpreter, a: &[Value], to_bytes: bool) -> ExecResult<Option<Value>> {
    let (count, written) = if to_bytes {
        let made = encoded(i, &a[..2])?;
        (made.len(), crate::spans::write_bytes(i, a, 2, &made))
    } else {
        let made = decoded(i, &a[..2])?;
        (made.len(), crate::spans::write_units(i, a, 2, &made))
    };
    written.map_err(|_| too_small(to_bytes))?;
    Ok(Some(Value::I32(count as i32)))
}

fn too_small(bytes: bool) -> ExecutionError {
    let (what, name) = if bytes { ("byte", "bytes") } else { ("char", "chars") };
    ExecutionError::exception(
        ClrExceptionKind::Argument,
        format!("The output {what} buffer is too small to contain the {} data. (Parameter '{name}')", if bytes { "encoded" } else { "decoded" }),
    )
}

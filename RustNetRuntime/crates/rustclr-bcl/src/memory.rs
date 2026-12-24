//! `Unsafe` and `MemoryMarshal`, the part that looks at memory as something
//! else than it was made as.
//!
//! A managed pointer here is a path to a slot, not an address. One into an
//! array of numbers can also be told as a byte in that array ([`RawPtr`]),
//! which is what reading `ref bytes[4]` as a `ref int` becomes; so the answers
//! below are the ones .NET gives on a little-endian machine. One to a local or
//! a field reaches the bytes of that variable (`ByRef::Bytes`).

use rustclr_core::{ByRef, ClrExceptionKind, ExecResult, ExecutionError, Interpreter, RawPtr, TypeId, Value};

#[allow(unused_imports)]
use crate::prelude::*;
use crate::extras::type_arg;
use crate::spans::{laid_out, new_raw_window, raw_bytes, window_of, write_raw, Source};
use crate::support::*;

const UNSAFE: &str = "System.Runtime.CompilerServices.Unsafe";
const MM: &str = "System.Runtime.InteropServices.MemoryMarshal";

fn raw(a: &[Value], n: usize) -> Value {
    a.get(n).cloned().unwrap_or(Value::Null)
}

/// Where a reference stands: what it points into, and how far in.
fn place(i: &Interpreter, v: &Value) -> Option<(u64, i64)> {
    if let Some(p) = i.as_raw_pointer(v) {
        return Some((p.buffer.to_bits(), p.offset));
    }
    match v {
        Value::Ref(ByRef::ArrayElement { array, index }) => Some((array.to_bits(), *index as i64 * 8)),
        _ => None,
    }
}

/// How two references stand to each other. Different buffers are far apart in
/// some fixed order.
fn compared(i: &mut Interpreter, a: &[Value]) -> core::cmp::Ordering {
    if let Some(apart) = apart(i, a) {
        return apart.cmp(&0);
    }
    match (place(i, &raw(a, 0)), place(i, &raw(a, 1))) {
        (Some(x), Some(y)) => x.cmp(&y),
        _ if raw(a, 0) == raw(a, 1) => core::cmp::Ordering::Equal,
        _ => core::cmp::Ordering::Less,
    }
}

/// How far the first reference is after the second, in one variable.
fn apart(i: &mut Interpreter, a: &[Value]) -> Option<i64> {
    match (a.first(), a.get(1)) {
        (Some(Value::Ref(x)), Some(Value::Ref(y))) => i.bytes_between(x, y),
        _ => None,
    }
}

/// A reference `bytes` further on.
fn moved(i: &mut Interpreter, base: Value, bytes: i64) -> ExecResult<Value> {
    if let Value::Ref(ByRef::ArrayElement { array, index }) = &base {
        let width = i.heap.with::<rustclr_core::ClrArray, _>(*array, |x| x.storage.element_width()).flatten();
        if let Some(width) = width.map(|w| w as i64) {
            if bytes % width == 0 && *index as i64 + bytes / width >= 0 {
                return Ok(Value::Ref(ByRef::ArrayElement { array: *array, index: (*index as i64 + bytes / width) as u32 }));
            }
        }
    }
    match i.as_raw_pointer(&base) {
        Some(p) => Ok(Value::Ptr(p.offset_by(bytes))),
        None => match &base {
            Value::Ref(r) => Ok(Value::Ref(i.moved(r, bytes))),
            _ => Ok(base),
        },
    }
}

fn unusable() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::Argument, "Cannot use this type: it is a reference or contains references.")
}

/// The bytes of the span in argument `n`, and where they are.
fn span_bytes(i: &mut Interpreter, a: &[Value], n: usize, t: TypeId) -> ExecResult<(Option<(rustclr_gc::Handle, i32)>, i32, i32)> {
    let (source, start, length) = window_of(i, a, n)?;
    let size = i.image_size(t).ok_or_else(unusable)? as i32;
    let at = laid_out(i, &source, start).map(|(buffer, at, _)| (buffer, at));
    Ok((at, length, size))
}

/// The bytes the span in argument 0 begins with, if they are a variable's.
fn in_a_variable(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<ByRef>> {
    let (Source::Place { first, of }, start, _) = window_of(i, a, 0)? else { return Ok(None) };
    let size = i.image_size(of).ok_or_else(unusable)?;
    let first = i.as_bytes(first);
    Ok(Some(i.moved(&first, start as i64 * size as i64)))
}

pub(crate) fn register(interp: &mut Interpreter) {
    macro_rules! native {
        ($on:expr, $name:literal, $f:expr) => {
            interp.register_native(alloc::format!("{}::{}", $on, $name), $f)
        };
    }
    fn offset(i: &mut Interpreter, a: &[Value]) -> ExecResult<i64> {
        Ok(arg(i, a, 1)?.as_i64().unwrap_or(0))
    }
    native!(UNSAFE, "AddByteOffset/2", |i, a| {
        let by = offset(i, a)?;
        moved(i, raw(a, 0), by).map(Some)
    });
    native!(UNSAFE, "SubtractByteOffset/2", |i, a| {
        let by = offset(i, a)?;
        moved(i, raw(a, 0), -by).map(Some)
    });
    native!(UNSAFE, "Subtract/2", |i, a| {
        let step = offset(i, a)?;
        let base = raw(a, 0);
        if let Value::Ref(ByRef::ArrayElement { array, index }) = &base {
            return Ok(Some(Value::Ref(ByRef::ArrayElement { array: *array, index: (*index as i64 - step).max(0) as u32 })));
        }
        let size = type_arg(i, 0).map_or(1, |t| i.size_of_public(t)) as i64;
        moved(i, base, -step * size).map(Some)
    });
    native!(UNSAFE, "ByteOffset/2", |i, a| {
        if let Some(back) = apart(i, a) {
            return Ok(Some(Value::NativeInt(-back)));
        }
        let (from, to) = (place(i, &raw(a, 0)), place(i, &raw(a, 1)));
        let far = match (from, to) {
            (Some(x), Some(y)) if x.0 == y.0 => y.1 - x.1,
            // Too far for any overlap, whichever of the two is first.
            (Some(x), Some(y)) if x.0 > y.0 => -0x4000_0000,
            _ => 0x4000_0000,
        };
        Ok(Some(Value::NativeInt(far)))
    });
    native!(UNSAFE, "AreSame/2", |i, a| Ok(Some(Value::I32(compared(i, a).is_eq() as i32))));
    native!(UNSAFE, "IsAddressLessThan/2", |i, a| Ok(Some(Value::I32(compared(i, a).is_lt() as i32))));
    native!(UNSAFE, "IsAddressGreaterThan/2", |i, a| Ok(Some(Value::I32(compared(i, a).is_gt() as i32))));
    native!(UNSAFE, "IsAddressLessThanOrEqualTo/2", |i, a| Ok(Some(Value::I32(compared(i, a).is_le() as i32))));
    native!(UNSAFE, "IsAddressGreaterThanOrEqualTo/2", |i, a| Ok(Some(Value::I32(compared(i, a).is_ge() as i32))));
    native!(UNSAFE, "BitCast/1", |i, a| {
        let v = arg(i, a, 0)?;
        let (Some(from), Some(to)) = (type_arg(i, 0), type_arg(i, 1)) else { return Ok(Some(v)) };
        // A `Span<char>` for a `Span<TChar>` in code that knows them to be one.
        if from == to {
            return Ok(Some(v));
        }
        let bytes = i.bytes_of_values(from, &[v]).ok_or_else(unusable)?;
        let found = i.values_of_bytes(to, &bytes).and_then(|v| v.into_iter().next());
        found.map(Some).ok_or_else(|| ExecutionError::exception(ClrExceptionKind::NotSupported, "Specified method is not supported."))
    });
    native!(UNSAFE, "Unbox/1", |i, a| Ok(Some(Value::Ref(ByRef::Boxed { object: arg_handle(i, a, 0)? }))));
    for name in ["CopyBlockUnaligned/3", "CopyBlock/3"] {
        interp.register_native(alloc::format!("{UNSAFE}::{name}"), |i, a| {
            let count = arg(i, a, 2)?.as_i64().unwrap_or(0) as u32 as usize;
            i.copy_block_public(raw(a, 0), raw(a, 1), count)?;
            Ok(None)
        });
    }
    for name in ["InitBlockUnaligned/3", "InitBlock/3"] {
        interp.register_native(alloc::format!("{UNSAFE}::{name}"), |i, a| {
            let count = arg(i, a, 2)?.as_i64().unwrap_or(0) as u32 as usize;
            let fill = arg(i, a, 1)?.as_i32().unwrap_or(0) as u8;
            i.fill_block_public(raw(a, 0), fill, count)?;
            Ok(None)
        });
    }

    interp.register_native("System.Buffer::MemoryCopy/4", |i, a| {
        let (room, count) = (arg(i, a, 2)?.as_i64().unwrap_or(0), arg(i, a, 3)?.as_i64().unwrap_or(0));
        if count as u64 > room as u64 {
            let text = "Specified argument was out of the range of valid values. (Parameter 'sourceBytesToCopy')";
            return Err(ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, text));
        }
        i.copy_block_public(raw(a, 1), raw(a, 0), count as usize)?;
        Ok(None)
    });

    fn read(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
        let t = type_arg(i, 0).ok_or_else(unusable)?;
        let (at, length, size) = span_bytes(i, a, 0, t)?;
        if length < size {
            return Ok(None);
        }
        if let Some(r) = in_a_variable(i, a)? {
            return i.load_as(r, t).map(Some);
        }
        let bytes = at.and_then(|(buffer, at)| raw_bytes(i, buffer, at, size)).ok_or_else(unusable)?;
        Ok(i.values_of_bytes(t, &bytes).and_then(|v| v.into_iter().next()))
    }
    fn too_short() -> ExecutionError {
        ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'length')")
    }
    native!(MM, "Read/1", |i, a| read(i, a)?.map(Some).ok_or_else(too_short));
    native!(MM, "TryRead/2", |i, a| {
        let found = read(i, a)?;
        let done = found.is_some();
        if let Some(Value::Ref(to)) = a.get(1) {
            let zero = match type_arg(i, 0) {
                Some(t) => i.zero_of(t),
                None => Value::Null,
            };
            i.store_indirect_public(to.clone(), found.unwrap_or(zero))?;
        }
        Ok(Some(Value::I32(done as i32)))
    });
    fn write(i: &mut Interpreter, a: &[Value]) -> ExecResult<bool> {
        let t = type_arg(i, 0).ok_or_else(unusable)?;
        let (at, length, size) = span_bytes(i, a, 0, t)?;
        if length < size {
            return Ok(false);
        }
        let value = arg(i, a, 1)?;
        if let Some(r) = in_a_variable(i, a)? {
            return i.store_as(r, t, value).map(|()| true);
        }
        let bytes = i.bytes_of_values(t, &[value]).ok_or_else(unusable)?;
        let (buffer, at) = at.ok_or_else(unusable)?;
        write_raw(i, buffer, at, &bytes).map(|()| true)
    }
    native!(MM, "Write/2", |i, a| if write(i, a)? { Ok(None) } else { Err(too_short()) });
    native!(MM, "TryWrite/2", |i, a| Ok(Some(Value::I32(write(i, a)? as i32))));
    native!(MM, "AsRef/1", |i, a| {
        let t = type_arg(i, 0).ok_or_else(unusable)?;
        let (at, length, size) = span_bytes(i, a, 0, t)?;
        if let Some(r) = in_a_variable(i, a)?.filter(|_| length >= size) {
            return Ok(Some(Value::Ref(r)));
        }
        match at {
            Some((buffer, at)) if length >= size => Ok(Some(Value::Ptr(RawPtr { buffer, offset: at as i64 }))),
            _ => Err(too_short()),
        }
    });
    // The first element's slot, or one nothing is read from.
    for name in ["GetReference/1", "GetNonNullPinnableReference/1"] {
        interp.register_native(alloc::format!("{MM}::{name}"), |i, a| {
            let (source, start, _) = window_of(i, a, 0)?;
            Ok(Some(match source {
                Source::Array(array) if !array.is_null() => Value::Ref(ByRef::ArrayElement { array, index: start as u32 }),
                Source::Raw { buffer, .. } => Value::Ptr(RawPtr { buffer, offset: start as i64 }),
                Source::Place { first, of } => Value::Ref(crate::spans::nth(i, &first, of, start)?),
                Source::Text(units) => {
                    let char_type = i.loader.primitive_type(rustclr_core::Primitive::Char);
                    let rest = &units[start as usize..];
                    let array = i.alloc_array(char_type, rest.len());
                    let bytes: Vec<u8> = rest.iter().flat_map(|u| u.to_le_bytes()).collect();
                    write_raw(i, array, 0, &bytes)?;
                    Value::Ref(ByRef::ArrayElement { array, index: 0 })
                }
                _ => Value::Null,
            }))
        });
    }
    native!(MM, "CreateReadOnlySpanFromNullTerminated/1", |i, a| {
        let Some(p) = i.as_raw_pointer(&raw(a, 0)) else {
            return Ok(Some(Value::Null));
        };
        let wide = crate::extras::param_type_name(i, 0).is_some_and(|n| n.contains("har"));
        let (width, of) = if wide { (2, rustclr_core::Primitive::Char) } else { (1, rustclr_core::Primitive::Byte) };
        let mut n = 0;
        while raw_bytes(i, p.buffer, p.offset as i32 + n * width, width).is_some_and(|b| b.iter().any(|x| *x != 0)) {
            n += 1;
        }
        let of = i.loader.primitive_type(of);
        Ok(Some(Value::Obj(new_raw_window(i, p.buffer, p.offset as i32, n, width, of)?)))
    });
    native!("System.Runtime.CompilerServices.RuntimeHelpers", "IsKnownConstant/1", |_, _| Ok(Some(Value::I32(0))));
}

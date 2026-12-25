//! `StringBuilder` members beyond the everyday ones in `strings` and `extras`:
//! writing a character by index, the constructors with a capacity or a part of
//! a string, parts of other builders, spans, `AppendJoin`, `CopyTo`, `Replace`
//! in a range. All work on UTF-16 code units, so half of a surrogate pair is
//! kept.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;
use rustclr_core::{ClrArray, ClrExceptionKind, ClrObject, ClrString, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

/// The builder's string object, made when it has none yet.
fn text_of(i: &mut Interpreter, this: Handle) -> Handle {
    if let Some(Value::Obj(h)) = i.heap.with::<ClrObject, _>(this, |o| o.fields.first().cloned()).flatten() {
        if !h.is_null() {
            return h;
        }
    }
    crate::strings::builder_append_units(i, this, &[]);
    match i.heap.with::<ClrObject, _>(this, |o| o.fields.first().cloned()).flatten() {
        Some(Value::Obj(h)) => h,
        _ => Handle::NULL,
    }
}

fn units_of(i: &mut Interpreter, builder: Handle) -> Vec<u16> {
    let h = text_of(i, builder);
    i.heap.with::<ClrString, _>(h, |s| s.units.clone()).unwrap_or_default()
}

/// Changes the builder's text in place.
fn edit<R>(i: &mut Interpreter, builder: Handle, f: impl FnOnce(&mut Vec<u16>) -> R) -> ExecResult<R> {
    let h = text_of(i, builder);
    i.heap.with_mut::<ClrString, _>(h, |s| f(&mut s.units)).ok_or_else(ExecutionError::null_reference)
}

fn string_units(i: &Interpreter, v: &Value) -> Vec<u16> {
    v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.units.clone())).unwrap_or_default()
}

fn out_of_range(name: &str) -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::ArgumentOutOfRange,
        format!("Index was out of range. Must be non-negative and less than or equal to the size of the collection. (Parameter '{name}')"),
    )
}

/// `at` and `count` inside `length`.
fn range(at: i32, count: i32, length: usize, names: (&str, &str)) -> ExecResult<core::ops::Range<usize>> {
    if at < 0 || at as usize > length {
        return Err(out_of_range(names.0));
    }
    if count < 0 || at as usize + count as usize > length {
        return Err(out_of_range(names.1));
    }
    Ok(at as usize..at as usize + count as usize)
}

/// The characters of a span or memory argument; `None` when it is something else.
pub(crate) fn span_units(i: &mut Interpreter, v: &Value) -> ExecResult<Option<Vec<u16>>> {
    let Some(h) = v.as_handle().filter(|h| !h.is_null()) else { return Ok(None) };
    let is_span = i.type_of(h).is_some_and(|t| {
        let name = &i.loader.registry.ty(t).name;
        matches!(name.as_str(), "Span`1" | "ReadOnlySpan`1" | "Memory`1" | "ReadOnlyMemory`1")
    });
    if !is_span {
        return Ok(None);
    }
    Ok(Some(crate::spans::char_units(i, core::slice::from_ref(v), 0)?))
}

fn append(i: &mut Interpreter, a: &[Value], units: &[u16]) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    crate::strings::builder_append_units(i, this, units);
    Ok(Some(Value::Obj(this)))
}

/// `Replace(old, new, start, count)`: only matches inside the range.
fn replace_in(i: &mut Interpreter, this: Handle, from: &[u16], to: &[u16], at: i32, count: i32) -> ExecResult<Option<Value>> {
    if from.is_empty() {
        return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Empty name is not legal. (Parameter 'oldValue')"));
    }
    let text = units_of(i, this);
    let r = range(at, count, text.len(), ("startIndex", "count"))?;
    let mut out = text[..r.start].to_vec();
    let mut k = r.start;
    while k < r.end {
        if k + from.len() <= r.end && text[k..].starts_with(from) {
            out.extend_from_slice(to);
            k += from.len();
        } else {
            out.push(text[k]);
            k += 1;
        }
    }
    out.extend_from_slice(&text[r.end..]);
    edit(i, this, |t| *t = out)?;
    Ok(Some(Value::Obj(this)))
}

pub(crate) fn register(interp: &mut Interpreter) {
    macro_rules! native {
        ($name:literal, $f:expr) => {
            interp.register_native(concat!("System.Text.StringBuilder::", $name), $f);
        };
    }
    native!(".ctor(string,int)", |i, a| {
        let s = arg(i, a, 1)?;
        let units = string_units(i, &s);
        append(i, a, &units)?;
        let room = arg_i32(i, a, 2)?;
        crate::strings::set_room(i, a, room.max(units.len() as i32))?;
        Ok(None)
    });
    native!(".ctor(string,int,int,int)", |i, a| {
        let s = arg(i, a, 1)?;
        let units = string_units(i, &s);
        let r = range(arg_i32(i, a, 2)?, arg_i32(i, a, 3)?, units.len(), ("startIndex", "length"))?;
        append(i, a, &units[r])?;
        let room = arg_i32(i, a, 4)?;
        crate::strings::set_room(i, a, room)?;
        Ok(None)
    });
    native!(".ctor(int,int)", |i, a| {
        append(i, a, &[])?;
        let room = arg_i32(i, a, 1)?;
        crate::strings::set_room(i, a, room)?;
        Ok(None)
    });
    native!("set_Chars(int,char)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (at, c) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)? as u16);
        let written = edit(i, this, |t| match t.get_mut(at.max(0) as usize).filter(|_| at >= 0) {
            Some(u) => {
                *u = c;
                true
            }
            None => false,
        })?;
        if written {
            Ok(None)
        } else {
            Err(out_of_range("index"))
        }
    });
    // Append(StringBuilder, int, int)
    native!("Append/3", |i, a| {
        let other = arg(i, a, 1)?;
        let (at, count) = (arg_i32(i, a, 2)?, arg_i32(i, a, 3)?);
        let Some(h) = other.as_handle().filter(|h| !h.is_null()) else {
            return if at == 0 && count == 0 { append(i, a, &[]) } else { Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'value')")) };
        };
        let units = units_of(i, h);
        let r = range(at, count, units.len(), ("startIndex", "count"))?;
        append(i, a, &units[r])
    });
    for name in ["System.Text.StringBuilder::AppendJoin(string,string[])", "System.Text.StringBuilder::AppendJoin/2"] {
        interp.register_native(name, |i, a| {
            let separator = match arg(i, a, 1)? {
                Value::I32(c) => vec![c as u16],
                s => string_units(i, &s),
            };
            let source = arg(i, a, 2)?;
            let values = match crate::spans::values(i, &source) {
                Some(v) => v,
                None => crate::collections::sequence_values(i, &source)?,
            };
            let mut units = Vec::new();
            for (n, v) in values.iter().enumerate() {
                if n > 0 {
                    units.extend_from_slice(&separator);
                }
                units.extend(display(i, v).encode_utf16());
            }
            append(i, a, &units)
        });
    }
    // CopyTo(int sourceIndex, char[] destination, int destinationIndex, int count)
    native!("CopyTo(int,char[],int,int)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let units = units_of(i, this);
        let (to, at, count) = (arg_handle(i, a, 2)?, arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
        let r = range(arg_i32(i, a, 1)?, count, units.len(), ("sourceIndex", "count"))?;
        let room = i.heap.with::<ClrArray, _>(to, |x| x.len()).ok_or_else(ExecutionError::null_reference)?;
        let into = range(at, count, room, ("destinationIndex", "count"))?;
        i.heap.with_mut::<ClrArray, _>(to, |x| {
            for (k, u) in into.zip(&units[r]) {
                x.storage.set(k, &Value::I32(*u as i32));
            }
        });
        Ok(None)
    });
    // CopyTo(int sourceIndex, Span<char> destination, int count)
    native!("CopyTo/3", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let units = units_of(i, this);
        let r = range(arg_i32(i, a, 1)?, arg_i32(i, a, 3)?, units.len(), ("sourceIndex", "count"))?;
        crate::spans::write_units(i, a, 2, &units[r])?;
        Ok(None)
    });
    // Equals(StringBuilder), Equals(ReadOnlySpan<char>)
    native!("Equals/1", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let other = arg(i, a, 1)?;
        let mine = units_of(i, this);
        let theirs = match span_units(i, &other)? {
            Some(u) => u,
            None => match other.as_handle().filter(|h| !h.is_null()) {
                None => return Ok(Some(Value::I32(0))),
                Some(h) if i.heap.with::<ClrString, _>(h, |_| ()).is_some() => string_units(i, &other),
                Some(h) => units_of(i, h),
            },
        };
        Ok(Some(Value::I32((mine == theirs) as i32)))
    });
    native!("Insert(int,string,int)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let at = arg_i32(i, a, 1)?;
        let s = arg(i, a, 2)?;
        let units = string_units(i, &s).repeat(arg_i32(i, a, 3)?.max(0) as usize);
        let length = units_of(i, this).len();
        let r = range(at, 0, length, ("index", "count"))?;
        edit(i, this, |t| drop(t.splice(r, units)))?;
        Ok(Some(Value::Obj(this)))
    });
    native!("Insert(int,char)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (at, c) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)? as u16);
        let length = units_of(i, this).len();
        let r = range(at, 0, length, ("index", "count"))?;
        edit(i, this, |t| t.insert(r.start, c))?;
        Ok(Some(Value::Obj(this)))
    });
    native!("Insert(int,bool)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let at = arg_i32(i, a, 1)?;
        let text = if arg_bool(i, a, 2)? { "True" } else { "False" };
        let length = units_of(i, this).len();
        let r = range(at, 0, length, ("index", "count"))?;
        edit(i, this, |t| drop(t.splice(r, text.encode_utf16())))?;
        Ok(Some(Value::Obj(this)))
    });
    native!("Insert(int,char[])", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let at = arg_i32(i, a, 1)?;
        let chars = arg(i, a, 2)?;
        let units: Vec<u16> = crate::collections::sequence_values(i, &chars)?.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect();
        let length = units_of(i, this).len();
        let r = range(at, 0, length, ("index", "count"))?;
        edit(i, this, |t| drop(t.splice(r, units)))?;
        Ok(Some(Value::Obj(this)))
    });
    native!("Replace(string,string,int,int)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (from, to) = (arg(i, a, 1)?, arg(i, a, 2)?);
        let (from, to) = (string_units(i, &from), string_units(i, &to));
        let (at, count) = (arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
        replace_in(i, this, &from, &to, at, count)
    });
    native!("Replace(char,char,int,int)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (from, to) = (arg_i32(i, a, 1)? as u16, arg_i32(i, a, 2)? as u16);
        let (at, count) = (arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
        replace_in(i, this, &[from], &[to], at, count)
    });
    native!("get_MaxCapacity()", |_i, _a| Ok(Some(Value::I32(i32::MAX))));
}

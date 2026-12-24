//! The base class library a business application expects.
//!
//! Found by running a probe of what dashboards, CRMs and point-of-sale apps
//! call (Rustzor's `tests/BclProbe`) on .NET and on RustCLR and diffing the
//! two. Everything here closed a line of that diff:
//!
//! * **Formatting and parsing**: `ToString("N2")`, `TryParse`, culture
//!   overloads (always invariant; see [`crate::format`]).
//! * **`DateTime` and `TimeSpan`** as .NET ticks, with calendar arithmetic and
//!   format strings. `DateTime` used to be Unix milliseconds, which cannot
//!   represent a date built with `new DateTime(2026, 3, 9)`.
//! * **String and `StringBuilder` overloads**: comparisons, `char` and
//!   `startIndex` variants, padding, trimming, splitting with options.
//! * **Enums by name**: `ToString`, `Parse`, `TryParse`, `GetValues`.
//! * **Collections**: `Find`/`RemoveAll`/`GetRange`, `Array.Sort`, set
//!   operations. LINQ is in `linq.rs`.
//! * **Events**: `Delegate.Combine`/`Remove`, `EventArgs`, `EventHandler<T>`.
//! * Small types: `Lazy<T>`, `Guid.NewGuid`, `HashCode`, `Uri` escaping,
//!   `CultureInfo`, `StringComparer`.
//!
//! Registered after the rest of RustBCL, so an entry here replaces an older
//! binding with the same key where the older one was wrong.

use crate::collections::{
    elements, field, list_items, new_list, receiver, sequence_values, set_field, values_equal,
    with_values, LIST_ITEMS,
};
use crate::format::{self, TICKS_PER_DAY, TICKS_PER_HOUR, TICKS_PER_MINUTE, TICKS_PER_MS, TICKS_PER_SECOND};
use crate::support::*;
use rustclr_core::{
    ByRef, ClrArray, ClrBox, ClrDelegate, ClrException, ClrExceptionKind, ClrObject, ClrString, ExecResult,
    ExecutionError, Interpreter, MethodId, TypeId, TypeKind, Value,
};
use rustclr_core::Primitive;
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

pub fn register(interp: &mut Interpreter) {
    register_collection_interfaces(interp);
    register_argument_guards(interp);
    // The types these bindings belong to; registered here, not in the
    // loader, so the minimal tier a small board runs does not pay for them.
    interp.loader.register_business_types();
    #[cfg(not(managed_core))]
    interp.loader.register_plain_types();
    register_numbers(interp);
    crate::datetime::register(interp);
    register_timespan(interp);
    register_datetimeoffset(interp);
    fill_value_statics(interp);
    register_strings(interp);
    register_string_builder(interp);
    register_framework_gaps(interp);
    register_chars(interp);
    register_enums(interp);
    register_lists(interp);
    register_arrays(interp);
    register_sets_and_dictionaries(interp);
    register_delegates(interp);
    register_misc(interp);
    crate::paths::register(interp);
    crate::files::register(interp);
}

/// Leaks a stable key; the native table holds it for the life of the process.
pub(crate) fn k(text: String) -> &'static str {
    Box::leak(text.into_boxed_str())
}

fn bad_format(what: &str) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::Format, &format!("The input string '{what}' was not in a correct format."))
}

fn argument(message: &str) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::Argument, message)
}

pub(crate) fn out_range(message: &str) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, message)
}

/// Writes through an `out` parameter.
pub(crate) fn store_out(interp: &mut Interpreter, args: &[Value], index: usize, value: Value) -> ExecResult<()> {
    match args.get(index) {
        Some(Value::Ref(r)) => {
            let r: ByRef = r.clone();
            interp.store_indirect_public(r, value)
        }
        _ => Ok(()),
    }
}

/// The type argument of the generic method being run natively, or of the
/// generic type it was called on.
/// A format given as text or as a `CompositeFormat` made of one.
pub(crate) fn format_argument(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<String> {
    let parsed = arg(i, a, n)?.as_handle().filter(|h| !h.is_null()).and_then(|h| {
        let ty = i.type_of(h)?;
        let ty = i.loader.registry.ty(ty);
        if &*ty.name != "CompositeFormat" {
            return None;
        }
        let field = ty.instance_fields.iter().map(|f| i.loader.registry.field(*f)).find(|f| f.name == "<Format>k__BackingField")?;
        let slot = field.slot as usize;
        i.heap.with::<rustclr_core::ClrObject, _>(h, |o| o.fields.get(slot).cloned()).flatten()
    });
    match parsed {
        Some(text) => arg_string(i, &[text], 0),
        None => arg_string(i, a, n),
    }
}

/// The arguments from `from` on, those of a generic method's own types boxed.
pub(crate) fn own_arguments(i: &mut Interpreter, a: &[Value], from: usize) -> ExecResult<Vec<Value>> {
    let types = i.current_native_method().map(|m| i.loader.registry.method(m).generic_args.to_vec()).unwrap_or_default();
    (from..a.len())
        .map(|n| {
            let value = arg(i, a, n)?;
            Ok(match types.get(n - from) {
                Some(t) => crate::collections::box_for_object(i, value, Some(*t)),
                None => value,
            })
        })
        .collect()
}

pub(crate) fn type_arg(interp: &Interpreter, index: usize) -> Option<TypeId> {
    if let Some(m) = interp.current_native_method() {
        if let Some(t) = interp.loader.registry.method(m).generic_args.get(index) {
            return Some(exact_tuple(interp, index, *t));
        }
    }
    interp.current_type_arguments().get(index).copied()
}

/// Type argument `index`, found to be `t`: a tuple is the tuple it is, whose
/// size depends on it.
pub(crate) fn exact_tuple(interp: &Interpreter, index: usize, t: TypeId) -> TypeId {
    if interp.loader.is_open_tuple(t) { interp.method_arguments().get(index).copied().unwrap_or(t) } else { t }
}

/// The full name of parameter `index` of the method being run natively, so a
/// binding can tell `op_Subtraction(DateTime, DateTime)` from
/// `op_Subtraction(DateTime, TimeSpan)`: both are two 64-bit slots.
pub(crate) fn param_type_name(interp: &Interpreter, index: usize) -> Option<String> {
    let method = interp.current_native_method()?;
    let info = interp.loader.registry.method(method);
    let sig = info.signature.params.get(index)?.unwrap_modifiers().clone();
    let assembly = named_by(interp, method)?;
    let ty = interp.loader.resolve_type_sig(interp.loader.assembly(assembly), &sig)?;
    Some(interp.loader.registry.ty(ty).full_name())
}

/// The assembly whose tokens the signature of a native has: the caller's, or
/// the interface's it was found for.
fn named_by(interp: &Interpreter, method: rustclr_core::MethodId) -> Option<rustclr_core::AssemblyId> {
    let of = interp.loader.registry.method(method).assembly;
    if interp.loader.assembly_opt(of).is_some() { Some(of) } else { interp.current_assembly() }
}

pub(crate) fn return_type_name(interp: &Interpreter) -> Option<String> {
    let method = interp.current_native_method()?;
    let info = interp.loader.registry.method(method);
    let sig = info.signature.return_type.unwrap_modifiers().clone();
    let assembly = named_by(interp, method)?;
    let ty = interp.loader.resolve_type_sig(interp.loader.assembly(assembly), &sig)?;
    Some(interp.loader.registry.ty(ty).full_name())
}

fn units(interp: &mut Interpreter, args: &[Value], index: usize) -> ExecResult<Vec<u16>> {
    let v = arg(interp, args, index)?;
    match v {
        Value::Obj(h) if !h.is_null() => interp
            .heap
            .with::<ClrString, _>(h, |s| s.units.clone())
            .ok_or_else(ExecutionError::null_reference),
        _ => Err(ExecutionError::null_reference()),
    }
}

/// Runs `f` over a string argument's UTF-16 units in place, without copying
/// them: a search from a start index used to copy the whole string per call,
/// which made `while ((p = s.IndexOf(c, p + 1)) >= 0)` quadratic.
pub(crate) fn with_units<R>(
    interp: &mut Interpreter,
    args: &[Value],
    index: usize,
    f: impl FnOnce(&[u16]) -> R,
) -> ExecResult<R> {
    match arg(interp, args, index)? {
        Value::Obj(h) if !h.is_null() => interp
            .heap
            .with::<ClrString, _>(h, |s| f(&s.units))
            .ok_or_else(ExecutionError::null_reference),
        _ => Err(ExecutionError::null_reference()),
    }
}

fn string_from_units(interp: &mut Interpreter, units: Vec<u16>) -> Value {
    Value::Obj(interp.alloc_clr_string(ClrString { units }))
}

fn fold(unit: u16) -> u16 {
    if unit < 128 {
        return (unit as u8).to_ascii_lowercase() as u16;
    }
    match char::from_u32(unit as u32) {
        Some(c) => {
            let mut lower = c.to_lowercase();
            match (lower.next(), lower.next()) {
                (Some(l), None) if (l as u32) < 0x10000 => l as u16,
                _ => unit,
            }
        }
        None => unit,
    }
}

fn find_units(haystack: &[u16], needle: &[u16], from: usize, ignore_case: bool) -> i32 {
    if needle.is_empty() {
        return from.min(haystack.len()) as i32;
    }
    if needle.len() > haystack.len() {
        return -1;
    }
    for start in from..=haystack.len() - needle.len() {
        let matched = if ignore_case {
            haystack[start..start + needle.len()].iter().zip(needle).all(|(a, b)| fold(*a) == fold(*b))
        } else {
            &haystack[start..start + needle.len()] == needle
        };
        if matched {
            return start as i32;
        }
    }
    -1
}

/// The characters of a `char[]` argument, for the `*IndexOfAny` family.
fn char_set(interp: &mut Interpreter, args: &[Value], index: usize) -> ExecResult<Vec<u16>> {
    let h = match arg(interp, args, index)? {
        Value::Obj(h) if !h.is_null() => h,
        _ => return Err(ExecutionError::null_reference()),
    };
    Ok(array_values(interp, h).iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect())
}

/// `IndexOfAny(set, startIndex, count)` with .NET's range checks.
fn index_of_any(s: &[u16], set: &[u16], from: i32, count: i32) -> ExecResult<Option<Value>> {
    if from < 0 || from as usize > s.len() {
        return Err(out_of_range("startIndex"));
    }
    if count < 0 || from as usize + count as usize > s.len() {
        return Err(out_of_range("count"));
    }
    let (from, end) = (from as usize, from as usize + count as usize);
    Ok(Some(Value::I32(s[from..end].iter().position(|u| set.contains(u)).map(|p| (p + from) as i32).unwrap_or(-1))))
}

/// `LastIndexOf(char, startIndex, count)` and `LastIndexOfAny`: searches
/// backwards from `start` over `count` characters, ending at
/// `start - count + 1` — the window .NET defines, with its exceptions.
fn last_index_of_char(s: &[u16], set: &[u16], start: i32, count: i32) -> ExecResult<Option<Value>> {
    if s.is_empty() {
        return Ok(Some(Value::I32(-1)));
    }
    if start < 0 || start as usize >= s.len() {
        return Err(out_of_range("startIndex"));
    }
    if count < 0 || count as i64 > start as i64 + 1 {
        return Err(out_of_range("count"));
    }
    let lo = (start + 1 - count) as usize;
    let hi = start as usize + 1;
    Ok(Some(Value::I32(s[lo..hi].iter().rposition(|u| set.contains(u)).map(|p| (p + lo) as i32).unwrap_or(-1))))
}

/// `LastIndexOf(string, startIndex, count, comparison)`, following .NET's
/// rules: an empty receiver accepts a start of -1 or 0, a start equal to the
/// length is pulled back one, and a match must lie wholly inside the window
/// `[start - count + 1, start]`.
fn last_index_of_string(s: &[u16], needle: &[u16], start: i32, count: i32, ignore_case: bool) -> ExecResult<Option<Value>> {
    let (mut start, mut count) = (start as i64, count as i64);
    if s.is_empty() && (start == -1 || start == 0) {
        return Ok(Some(Value::I32(if needle.is_empty() { 0 } else { -1 })));
    }
    if start < 0 || start > s.len() as i64 {
        return Err(out_of_range("startIndex"));
    }
    if start == s.len() as i64 {
        start -= 1;
        if count > 0 {
            count -= 1;
        }
    }
    if count < 0 || start - count + 1 < 0 {
        return Err(out_of_range("count"));
    }
    if needle.is_empty() {
        return Ok(Some(Value::I32((start + 1) as i32)));
    }
    let lo = (start - count + 1) as usize;
    let hi = start as usize + 1;
    let window = &s[lo..hi];
    if needle.len() > window.len() {
        return Ok(Some(Value::I32(-1)));
    }
    for at in (0..=window.len() - needle.len()).rev() {
        let part = &window[at..at + needle.len()];
        let matched = if ignore_case {
            part.iter().zip(needle).all(|(x, y)| fold(*x) == fold(*y))
        } else {
            part == needle
        };
        if matched {
            return Ok(Some(Value::I32((lo + at) as i32)));
        }
    }
    Ok(Some(Value::I32(-1)))
}

/// `StringComparison`: 1, 3 and 5 are the case-insensitive members.
fn ignores_case(comparison: i32) -> bool {
    comparison % 2 == 1
}

fn compare_units(a: &[u16], b: &[u16], ignore_case: bool) -> i32 {
    let ordering = if ignore_case {
        a.iter().map(|u| fold(*u)).cmp(b.iter().map(|u| fold(*u)))
    } else {
        a.cmp(b)
    };
    match ordering {
        core::cmp::Ordering::Less => -1,
        core::cmp::Ordering::Equal => 0,
        core::cmp::Ordering::Greater => 1,
    }
}

// ── numbers ──────────────────────────────────────────────────────────────────

/// Renders any value with a format string. Used by `ToString(format)`,
/// interpolation holes and `string.Format`.
pub fn format_value(interp: &mut Interpreter, value: &Value, type_hint: Option<TypeId>, spec: &str) -> String {
    let hint = type_hint.map(|t| interp.loader.registry.ty(t).full_name()).unwrap_or_default();
    // A `T?` is its value or null, so it reads as a `T` does.
    if hint.starts_with("System.Nullable`1") {
        let inner = type_hint.and_then(|t| interp.loader.registry.ty(t).generic_args.first().copied());
        return match value {
            Value::Struct(s) if s.fields.first().is_some_and(|f| f.is_truthy()) => {
                let held = s.fields.get(1).cloned().unwrap_or(Value::Null);
                format_value(interp, &held, inner, spec)
            }
            _ => String::new(),
        };
    }
    match hint.as_str() {
        "System.DateTime" => return crate::datetime::text(interp, value.as_i64().unwrap_or(0), spec),
        "System.TimeSpan" => return format::format_timespan(value.as_i64().unwrap_or(0), spec),
        #[cfg(not(managed_core))]
        "System.DateTimeOffset" => return format_datetimeoffset(interp, value.as_i64().unwrap_or(0), spec),
        "System.Decimal" => return crate::decimal::decode(value).format(spec),
        "System.Guid" => {
            let text = match value {
                Value::Obj(h) if !h.is_null() => interp.string_value(*h).unwrap_or_default(),
                _ => "00000000-0000-0000-0000-000000000000".into(),
            };
            return guid_format(&text, spec).unwrap_or(text);
        }
        "System.Boolean" => return if value.is_truthy() { "True".into() } else { "False".into() },
        "System.Char" => {
            return char::from_u32(value.as_i32().unwrap_or(0) as u32).map(String::from).unwrap_or_default()
        }
        _ => {}
    }
    if let Some(t) = type_hint {
        if interp.loader.registry.ty(t).kind == TypeKind::Enum {
            let n = value.as_i64().unwrap_or(0);
            return enum_text(interp, t, n, spec).unwrap_or_else(|| enum_name(interp, t, n));
        }
    }
    match value {
        Value::Obj(h) if !h.is_null() => {
            let boxed = interp.heap.with::<ClrBox, _>(*h, |b| (b.value.clone(), b.type_id));
            if let Some((inner, ty)) = boxed {
                return format_value(interp, &inner, Some(ty), spec);
            }
            if !spec.is_empty() {
                if let Some(text) = format_managed(interp, value, spec) {
                    return text;
                }
            }
            display(interp, value)
        }
        Value::Struct(_) if !spec.is_empty() => {
            format_managed(interp, value, spec).unwrap_or_else(|| display(interp, value))
        }
        Value::F(f) => {
            let single = hint == "System.Single";
            let shown = if single && spec.is_empty() { (*f as f32) as f64 } else { *f };
            // `R` and a `G` without a precision ask for the shortest text that
            // reads back as the same `float`, not as the same `double`.
            if single && matches!(spec, "" | "R" | "r" | "G" | "g" | "G0" | "g0") {
                return crate::culture::plain(crate::support::format_single(*f as f32));
            }
            format::format_f64(shown, spec).unwrap_or_else(|| display(interp, value))
        }
        Value::I32(n) => {
            let bits = match hint.as_str() {
                "System.Byte" | "System.SByte" => Some(8),
                "System.Int16" | "System.UInt16" => Some(16),
                _ => Some(32),
            };
            // An unsigned value shares the signed slot; only its type tells.
            let n = if hint == "System.UInt32" { *n as u32 as i64 } else { *n as i64 };
            format::format_i64(n, spec, bits).unwrap_or_else(|| n.to_string())
        }
        Value::I64(n) | Value::NativeInt(n) if *n < 0 && matches!(hint.as_str(), "System.UInt64" | "System.UIntPtr") && !spec.starts_with(['x', 'X', 'b', 'B']) => {
            let plain = (*n as u64).to_string();
            match (spec.chars().next(), spec.get(1..).and_then(|w| w.parse::<usize>().ok())) {
                (None | Some('G' | 'g'), None) => plain,
                (Some('D' | 'd'), width) => format!("{plain:0>width$}", width = width.unwrap_or(0)),
                _ => crate::decimal::Dec::from_u64(*n as u64).format(spec),
            }
        }
        Value::I64(n) | Value::NativeInt(n) => format::format_i64(*n, spec, Some(64)).unwrap_or_else(|| n.to_string()),
        _ => display(interp, value),
    }
}

fn register_numbers(interp: &mut Interpreter) {
    for (ty, prim) in [
        ("System.Int32", "int"),
        ("System.Int64", "long"),
        ("System.Int16", "short"),
        ("System.Byte", "byte"),
        ("System.UInt32", "uint"),
        ("System.UInt64", "ulong"),
        ("System.Double", "double"),
        ("System.Single", "float"),
    ] {
        let _ = prim;
        let type_name: &'static str = k(ty.to_string());
        let with_format = |i: &mut Interpreter, a: &[Value], type_name: &str| -> ExecResult<Option<Value>> {
            let v = arg(i, a, 0)?;
            let spec = match a.get(1).map(|_| arg(i, a, 1)).transpose()? {
                Some(Value::Obj(h)) if i.string_value(h).is_some() => i.string_value(h).unwrap_or_default(),
                _ => String::new(),
            };
            let hint = i.loader.registry.find_type_by_name(type_name);
            let text = format_value(i, &v, hint, &spec);
            Ok(Some(string_value(i, &text)))
        };
        // ToString(string), ToString(IFormatProvider), ToString(string, IFormatProvider).
        // A provider arrives as an object that is not a string, which
        // `with_format` treats as "no format": the invariant default.
        match ty {
            "System.Int32" => {
                interp.register_native("System.Int32::ToString(string)", |i, a| fmt_num(i, a, "System.Int32"));
                interp.register_native("System.Int32::ToString/1", |i, a| fmt_num(i, a, "System.Int32"));
                interp.register_native("System.Int32::ToString/2", |i, a| fmt_num(i, a, "System.Int32"));
            }
            "System.Int64" => {
                interp.register_native("System.Int64::ToString(string)", |i, a| fmt_num(i, a, "System.Int64"));
                interp.register_native("System.Int64::ToString/1", |i, a| fmt_num(i, a, "System.Int64"));
                interp.register_native("System.Int64::ToString/2", |i, a| fmt_num(i, a, "System.Int64"));
            }
            "System.Int16" => {
                interp.register_native("System.Int16::ToString(string)", |i, a| fmt_num(i, a, "System.Int16"));
                interp.register_native("System.Int16::ToString()", |i, a| fmt_num(i, a, "System.Int16"));
            }
            "System.Byte" => {
                interp.register_native("System.Byte::ToString(string)", |i, a| fmt_num(i, a, "System.Byte"));
                interp.register_native("System.Byte::ToString()", |i, a| fmt_num(i, a, "System.Byte"));
            }
            "System.UInt32" => {
                interp.register_native("System.UInt32::ToString(string)", |i, a| fmt_num(i, a, "System.UInt32"));
            }
            "System.UInt64" => {
                interp.register_native("System.UInt64::ToString(string)", |i, a| fmt_num(i, a, "System.UInt64"));
            }
            "System.Double" => {
                interp.register_native("System.Double::ToString(string)", |i, a| fmt_num(i, a, "System.Double"));
                interp.register_native("System.Double::ToString/1", |i, a| fmt_num(i, a, "System.Double"));
                interp.register_native("System.Double::ToString/2", |i, a| fmt_num(i, a, "System.Double"));
            }
            _ => {
                interp.register_native("System.Single::ToString(string)", |i, a| fmt_num(i, a, "System.Single"));
                interp.register_native("System.Single::ToString/1", |i, a| fmt_num(i, a, "System.Single"));
                interp.register_native("System.Single::ToString/2", |i, a| fmt_num(i, a, "System.Single"));
            }
        }
        let _ = (type_name, with_format);
    }

    for ty in ["SByte", "Byte", "Int16", "UInt16", "UInt32", "UInt64"] {
        let full: &'static str = k(format!("System.{ty}"));
        for member in ["ToString/1", "ToString/2"] {
            interp.register_native(k(format!("{full}::{member}")), |i, a| {
                let ty = crate::numerics::declaring_name(i);
                fmt_num(i, a, &ty)
            });
        }
        let text = k(format!("{full}::ToString()"));
        if !interp.has_native(text) {
            interp.register_native(text, |i, a| {
                let ty = crate::numerics::declaring_name(i);
                fmt_num(i, a, &ty)
            });
        }
    }
    for ty in ["Double", "Single"] {
        let full: &'static str = k(format!("System.{ty}"));
        interp.register_native(k(format!("{full}::IsNaN/1")), |i, a| Ok(Some(Value::I32(arg_f64(i, a, 0)?.is_nan() as i32))));
        interp.register_native(k(format!("{full}::IsInfinity/1")), |i, a| {
            Ok(Some(Value::I32(arg_f64(i, a, 0)?.is_infinite() as i32)))
        });
        interp.register_native(k(format!("{full}::IsFinite/1")), |i, a| Ok(Some(Value::I32(arg_f64(i, a, 0)?.is_finite() as i32))));
        interp.register_native(k(format!("{full}::IsPositiveInfinity/1")), |i, a| {
            Ok(Some(Value::I32((arg_f64(i, a, 0)? == f64::INFINITY) as i32)))
        });
        interp.register_native(k(format!("{full}::IsNegativeInfinity/1")), |i, a| {
            Ok(Some(Value::I32((arg_f64(i, a, 0)? == f64::NEG_INFINITY) as i32)))
        });
    }
    interp.register_native("System.Boolean::Parse(string)", |i, a| {
        let s = arg_string(i, a, 0)?;
        match s.trim().to_ascii_lowercase().as_str() {
            "true" => Ok(Some(Value::I32(1))),
            "false" => Ok(Some(Value::I32(0))),
            _ => Err(bad_format(&s)),
        }
    });
    interp.register_native("System.Boolean::TryParse(string,bool&)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let parsed = match s.trim().to_ascii_lowercase().as_str() {
            "true" => Some(1),
            "false" => Some(0),
            _ => None,
        };
        store_out(i, a, 1, Value::I32(parsed.unwrap_or(0)))?;
        Ok(Some(Value::I32(parsed.is_some() as i32)))
    });

    // Math: what the older table lacked.
    interp.register_native("System.Math::Clamp(int,int,int)", |i, a| {
        let (v, lo, hi) = (arg_i32(i, a, 0)?, arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
        if lo > hi {
            return Err(crate::numerics::bad_clamp(&lo.to_string(), &hi.to_string()));
        }
        Ok(Some(Value::I32(v.clamp(lo, hi))))
    });
    interp.register_native("System.Math::Clamp(long,long,long)", |i, a| {
        let (v, lo, hi) = (arg_i64(i, a, 0)?, arg_i64(i, a, 1)?, arg_i64(i, a, 2)?);
        if lo > hi {
            return Err(crate::numerics::bad_clamp(&lo.to_string(), &hi.to_string()));
        }
        Ok(Some(Value::I64(v.clamp(lo, hi))))
    });
    // The unsigned ones, which a value on the stack does not say it is: they
    // fell to the untyped halves and `Math.Max(5u, 0xF0000000)` was 5.
    interp.register_native("System.Math::Max(uint,uint)", |i, a| {
        Ok(Some(Value::I32((arg_i32(i, a, 0)? as u32).max(arg_i32(i, a, 1)? as u32) as i32)))
    });
    interp.register_native("System.Math::Min(uint,uint)", |i, a| {
        Ok(Some(Value::I32((arg_i32(i, a, 0)? as u32).min(arg_i32(i, a, 1)? as u32) as i32)))
    });
    interp.register_native("System.Math::Max(ulong,ulong)", |i, a| {
        Ok(Some(Value::I64((arg_i64(i, a, 0)? as u64).max(arg_i64(i, a, 1)? as u64) as i64)))
    });
    interp.register_native("System.Math::Min(ulong,ulong)", |i, a| {
        Ok(Some(Value::I64((arg_i64(i, a, 0)? as u64).min(arg_i64(i, a, 1)? as u64) as i64)))
    });
    interp.register_native("System.Math::Clamp(uint,uint,uint)", |i, a| {
        let (x, lo, hi) = (arg_i32(i, a, 0)? as u32, arg_i32(i, a, 1)? as u32, arg_i32(i, a, 2)? as u32);
        if lo > hi {
            return Err(crate::numerics::bad_clamp(&lo.to_string(), &hi.to_string()));
        }
        Ok(Some(Value::I32(x.clamp(lo, hi) as i32)))
    });
    interp.register_native("System.Math::Clamp(ulong,ulong,ulong)", |i, a| {
        let (x, lo, hi) = (arg_i64(i, a, 0)? as u64, arg_i64(i, a, 1)? as u64, arg_i64(i, a, 2)? as u64);
        if lo > hi {
            return Err(crate::numerics::bad_clamp(&lo.to_string(), &hi.to_string()));
        }
        Ok(Some(Value::I64(x.clamp(lo, hi) as i64)))
    });
    interp.register_native("System.Math::Clamp(double,double,double)", |i, a| {
        let (v, lo, hi) = (arg_f64(i, a, 0)?, arg_f64(i, a, 1)?, arg_f64(i, a, 2)?);
        match crate::numerics::clamp_f64(v, lo, hi) {
            Some(v) => Ok(Some(Value::F(v))),
            None => Err(crate::numerics::bad_clamp(&format_double(lo), &format_double(hi))),
        }
    });
    interp.register_native("System.Math::Round(double,int)", |i, a| {
        let (v, digits) = (arg_f64(i, a, 0)?, arg_i32(i, a, 1)?);
        Ok(Some(Value::F(round_to(v, digits, false))))
    });
    // Round(double, MidpointRounding): 0 = ToEven, 1 = AwayFromZero.
    interp.register_native("System.Math::Round/2", |i, a| {
        let (v, mode) = (arg_f64(i, a, 0)?, arg_i32(i, a, 1)?);
        Ok(Some(Value::F(round_to(v, 0, mode == 1))))
    });
    interp.register_native("System.Math::Round/3", |i, a| {
        let (v, digits, mode) = (arg_f64(i, a, 0)?, arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
        Ok(Some(Value::F(round_to(v, digits, mode == 1))))
    });
    interp.register_native("System.Math::Truncate(double)", |i, a| Ok(Some(Value::F(crate::fmath::trunc(arg_f64(i, a, 0)?)))));
    interp.register_native("System.Math::Log(double,double)", |i, a| {
        let (x, base) = (arg_f64(i, a, 0)?, arg_f64(i, a, 1)?);
        let none = base == 1.0 || (x != 1.0 && (base == 0.0 || base == f64::INFINITY));
        Ok(Some(Value::F(if none && !x.is_nan() { f64::NAN } else { crate::fmath::ln(x) / crate::fmath::ln(base) })))
    });
    interp.register_native("System.Math::Sign(long)", |i, a| Ok(Some(Value::I32(arg_i64(i, a, 0)?.signum() as i32))));
    interp.register_native("System.Math::Max(long,long)", |i, a| Ok(Some(Value::I64(arg_i64(i, a, 0)?.max(arg_i64(i, a, 1)?)))));
    interp.register_native("System.Math::Min(long,long)", |i, a| Ok(Some(Value::I64(arg_i64(i, a, 0)?.min(arg_i64(i, a, 1)?)))));
    interp.register_native("System.Convert::ToInt32(string,int)", |i, a| {
        let s = arg_string(i, a, 0)?;
        let base = arg_i32(i, a, 1)? as u32;
        let digits = s.trim().trim_start_matches("0x").trim_start_matches("0X");
        i64::from_str_radix(digits, base)
            .map(|v| Some(Value::I32(v as i32)))
            .map_err(|_| bad_format(&s))
    });
    // `Convert.ToString(value, toBase)`: base 10 signed, 2 / 8 / 16 the
    // two's complement of the value's own width (`(short)-2` in hex is
    // "fffe"). The long overload was missing, so `ToString(146L, 8)` fell to
    // the object one and answered "146" -- tar headers came out in decimal.
    fn radix(v: i64, bits: u32, base: i32) -> ExecResult<String> {
        let mask = if bits == 64 { u64::MAX } else { (1u64 << bits) - 1 };
        let u = (v as u64) & mask;
        Ok(match base {
            2 => format!("{u:b}"),
            8 => format!("{u:o}"),
            10 => v.to_string(),
            16 => format!("{u:x}"),
            _ => return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Invalid Base.")),
        })
    }
    fn convert_radix(i: &mut Interpreter, a: &[Value], bits: u32) -> ExecResult<Option<Value>> {
        let v = match arg(i, a, 0)? {
            Value::I64(x) => x,
            other => other.as_i32().unwrap_or(0) as i64,
        };
        let v = match bits {
            8 => v as u8 as i64,
            16 => v as i16 as i64,
            32 => v as i32 as i64,
            _ => v,
        };
        let text = radix(v, bits, arg_i32(i, a, 1)?)?;
        Ok(Some(string_value(i, &text)))
    }
    interp.register_native("System.Convert::ToString(int,int)", |i, a| convert_radix(i, a, 32));
    interp.register_native("System.Convert::ToString(long,int)", |i, a| convert_radix(i, a, 64));
    interp.register_native("System.Convert::ToString(short,int)", |i, a| convert_radix(i, a, 16));
    interp.register_native("System.Convert::ToString(byte,int)", |i, a| convert_radix(i, a, 8));
    interp.register_native("System.Convert::ToDouble(object)", |i, a| {
        let v = arg(i, a, 0)?;
        let v = unbox_value(i, &v);
        Ok(Some(Value::F(match v {
            Value::F(f) => f,
            Value::Obj(h) => format::parse_number(&i.string_value(h).unwrap_or_default()).unwrap_or(0.0),
            other => other.as_i64().unwrap_or(0) as f64,
        })))
    });
    interp.register_native("System.Convert::ToString(double,#0)", |i, a| {
        let _culture = crate::culture::scope(i, a);
        let text = crate::culture::plain(crate::support::format_double(arg_f64(i, a, 0)?));
        Ok(Some(string_value(i, &text)))
    });
}

pub(crate) fn unbox_value(interp: &Interpreter, v: &Value) -> Value {
    match v {
        Value::Obj(h) if !h.is_null() => interp.heap.with::<ClrBox, _>(*h, |b| b.value.clone()).unwrap_or_else(|| v.clone()),
        other => other.clone(),
    }
}

fn fmt_num(i: &mut Interpreter, a: &[Value], type_name: &str) -> ExecResult<Option<Value>> {
    let v = arg(i, a, 0)?;
    let spec = match a.get(1) {
        Some(_) => match arg(i, a, 1)? {
            Value::Obj(h) => i.string_value(h).unwrap_or_default(),
            _ => String::new(),
        },
        None => String::new(),
    };
    let hint = i.loader.registry.find_type_by_name(type_name);
    let _culture = crate::culture::scope(i, a);
    let text = format_value(i, &v, hint, &spec);
    Ok(Some(string_value(i, &text)))
}

pub(crate) fn round_to(v: f64, digits: i32, away: bool) -> f64 {
    let scale = crate::fmath::powi(10.0, digits.clamp(0, 15));
    let x = v * scale;
    let rounded = if away {
        crate::fmath::round(x)
    } else {
        // Banker's rounding, .NET's default.
        let r = crate::fmath::round(x);
        if crate::fmath::abs(x - crate::fmath::trunc(x)) == 0.5 { 2.0 * crate::fmath::round(x / 2.0) } else { r }
    };
    rounded / scale
}

/// The text to parse: a string, or the characters of a `ReadOnlySpan<char>`
/// (`double.Parse(text.AsSpan(start, n), styles, provider)` binds to the same
/// `Parse/3` as the string overload, so both arrive here).
pub(crate) fn parse_text(i: &mut Interpreter, a: &[Value], n: usize, or_empty: bool) -> ExecResult<String> {
    let v = arg(i, a, n)?;
    if let Value::Obj(h) = &v {
        if let Some(s) = i.string_value(*h) {
            return Ok(s);
        }
        if !h.is_null() {
            if let Ok(Some(Value::Obj(t))) = crate::spans::span_to_string(i, &a[n..=n]) {
                if let Some(s) = i.string_value(t).filter(|s| !s.starts_with("System.Span<T>[")) {
                    return Ok(s);
                }
            }
        }
    }
    if or_empty { arg_string_or_empty(i, a, n) } else { arg_string(i, a, n) }
}

// ── DateTime ─────────────────────────────────────────────────────────────────
//
// A `DateTime` is its tick count, as a 64-bit slot: 100 ns units since
// 0001-01-01. `Kind` is not tracked; `Now` and `UtcNow` differ by the host's
// UTC offset.

fn ticks(i: &mut Interpreter, a: &[Value], index: usize) -> ExecResult<i64> {
    Ok(arg(i, a, index)?.as_i64().unwrap_or(0))
}

pub(crate) fn now_ticks(i: &mut Interpreter, local: bool) -> i64 {
    let ms = i.host.wall_clock_millis();
    let offset = if local { i.host.utc_offset_minutes() as i64 * TICKS_PER_MINUTE } else { 0 };
    ms * TICKS_PER_MS + format::UNIX_EPOCH_TICKS + offset
}

// ── DateTimeOffset ───────────────────────────────────────────────────────────
//
// One 64-bit slot, like `DateTime`: the instant as UTC ticks in the low 62
// bits, and bit 62 set when it reads in the host's offset (`Now`, `ToLocalTime`).
// Any other offset keeps the instant exactly and reads as UTC; see
// `docs/limitations.md`. `default(DateTimeOffset)` is 0001-01-01 +00:00, as in .NET.
//
// That is a build without RustBCL.Core, a board's. With it the type is C#
// (managed/RustBCL.Core/DateTimeOffset.cs) and holds any offset; from here it
// has the reading and writing of text.

pub(crate) fn host_offset_ticks(i: &mut Interpreter) -> i64 {
    i.host.utc_offset_minutes() as i64 * TICKS_PER_MINUTE
}

/// `DateTimeOffset`'s text, for the type written in C#.
#[cfg(managed_core)]
fn register_datetimeoffset(interp: &mut Interpreter) {
    interp.register_native("System.DateTimeOffset::Shown/4", |i, a| {
        let (clock, minutes) = (arg_i64(i, a, 0)?, arg_i32(i, a, 1)? as i64);
        let spec = arg_string_or_empty(i, a, 2)?;
        let _culture = crate::culture::scope(i, a);
        let text = format::format_date_offset(clock, minutes, &spec);
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native("System.DateTimeOffset::Unread/1", |i, a| {
        let text = arg_string_or_empty(i, a, 0)?;
        Ok(Some(string_value(i, &format::no_date(&text))))
    });
    interp.register_native("System.DateTimeOffset::Read/4", |i, a| {
        let text = arg_string_or_empty(i, a, 0)?;
        let formats = match arg(i, a, 1)?.as_handle().filter(|h| !h.is_null()) {
            None => None,
            Some(given) => Some(match i.string_value(given) {
                Some(one) => vec![one],
                None => array_values(i, given).iter().filter_map(|v| v.as_handle().and_then(|h| i.string_value(h))).collect(),
            }),
        };
        let _culture = crate::culture::scope(i, a);
        let found = match &formats {
            None => {
                let (clock, minutes) = format::split_offset(&text);
                format::parse_date(clock).map(|ticks| (ticks, minutes))
            }
            Some(formats) => formats.iter().find_map(|f| {
                let d = format::parse_exact(&text, f)?;
                // These two formats are of UTC, and say so with a literal.
                Some((d.ticks, d.offset.or(matches!(f.as_str(), "r" | "R" | "u").then_some(0))))
            }),
        };
        drop(_culture);
        let (clock, minutes) = found.unwrap_or((-1, None));
        store_out(i, a, 3, Value::I32(minutes.unwrap_or(-9999) as i32))?;
        Ok(Some(Value::I64(clock)))
    });
}

#[cfg(not(managed_core))]
pub(crate) use native_offset::format_datetimeoffset;
#[cfg(not(managed_core))]
use native_offset::register_datetimeoffset;

#[cfg(not(managed_core))]
mod native_offset {
use super::*;

const DTO_LOCAL: i64 = 1 << 62;
const DTO_TICKS: i64 = DTO_LOCAL - 1;

/// `(utc ticks, offset ticks)` of the offset in argument `index`.
fn dto(i: &mut Interpreter, a: &[Value], index: usize) -> ExecResult<(i64, i64)> {
    let raw = arg(i, a, index)?.as_i64().unwrap_or(0);
    let offset = if raw & DTO_LOCAL != 0 { host_offset_ticks(i) } else { 0 };
    Ok((raw & DTO_TICKS, offset))
}

/// Encodes an instant. An offset that is neither UTC nor the host's cannot be
/// stored, so the value reads as UTC; the instant itself is exact.
fn dto_value(i: &mut Interpreter, utc: i64, offset: i64) -> ExecResult<Option<Value>> {
    if !(0..=3_155_378_975_999_999_999).contains(&utc) {
        return Err(out_range("The UTC time represented when the offset is applied must be between year 0 and 10,000."));
    }
    let local = offset != 0 && offset == host_offset_ticks(i);
    Ok(Some(Value::I64(if local { utc | DTO_LOCAL } else { utc })))
}

fn dto_clock(i: &mut Interpreter, a: &[Value], index: usize) -> ExecResult<i64> {
    let (utc, offset) = dto(i, a, index)?;
    Ok(utc + offset)
}

/// Clock ticks in a given offset → the stored value.
fn dto_from_clock(i: &mut Interpreter, clock: i64, offset: i64) -> ExecResult<Option<Value>> {
    if offset % TICKS_PER_MINUTE != 0 || offset.abs() > 14 * TICKS_PER_HOUR {
        return Err(argument("Offset must be within plus or minus 14 hours and specified in whole minutes."));
    }
    dto_value(i, clock - offset, offset)
}

fn dto_with_utc(i: &mut Interpreter, a: &[Value], utc: i64) -> ExecResult<Option<Value>> {
    let (_, offset) = dto(i, a, 0)?;
    dto_value(i, utc, offset)
}

fn dto_part(i: &mut Interpreter, a: &[Value]) -> ExecResult<format::Parts> {
    Ok(format::parts(dto_clock(i, a, 0)?))
}

fn dto_add_scaled(i: &mut Interpreter, a: &[Value], unit: f64) -> ExecResult<Option<Value>> {
    let (utc, _) = dto(i, a, 0)?;
    let ms = crate::fmath::round(arg_f64(i, a, 1)? * unit / TICKS_PER_MS as f64) as i64;
    dto_with_utc(i, a, utc + ms * TICKS_PER_MS)
}

fn dto_string(i: &mut Interpreter, a: &[Value], spec: &str) -> ExecResult<Option<Value>> {
    let (utc, offset) = dto(i, a, 0)?;
    let text = format::format_date_offset(utc + offset, offset / TICKS_PER_MINUTE, spec);
    Ok(Some(string_value(i, &text)))
}

/// Text → stored value. Without an offset in the text it is local, as in .NET.
fn dto_parse(i: &mut Interpreter, text: &str) -> Option<i64> {
    let (clock_text, minutes) = format::split_offset(text);
    let clock = format::parse_date(clock_text)?;
    let offset = match minutes {
        Some(m) => m * TICKS_PER_MINUTE,
        None => host_offset_ticks(i),
    };
    dto_from_clock(i, clock, offset).ok().flatten().and_then(|v| v.as_i64())
}

/// `DateTimeOffset` read with an exact format, or the first of several: the
/// offset the text names, or the local one.
fn dto_exactly(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<i64>> {
    let text = parse_text(i, a, 0, true)?;
    let given = arg_handle(i, a, 1)?;
    let formats = match i.string_value(given) {
        Some(one) => vec![one],
        None => array_values(i, given).iter().filter_map(|v| v.as_handle().and_then(|h| i.string_value(h))).collect(),
    };
    let _culture = crate::culture::scope(i, a);
    let universal = a.get(3).and_then(|v| v.as_i32()).is_some_and(|styles| styles & 0x40 != 0);
    for format in &formats {
        if let Some(found) = format::parse_exact(&text, format) {
            let offset = match found.offset {
                Some(minutes) => minutes * TICKS_PER_MINUTE,
                None if universal => 0,
                None => host_offset_ticks(i),
            };
            return Ok(dto_from_clock(i, found.ticks, offset)?.and_then(|v| v.as_i64()));
        }
    }
    Ok(None)
}

pub(super) fn register_datetimeoffset(interp: &mut Interpreter) {
    const DTO: &str = "System.DateTimeOffset";
    let key = |m: &str| k(format!("{DTO}::{m}"));
    for name in ["ParseExact/3", "ParseExact/4"] {
        interp.register_native(key(name), |i, a| {
            let found = dto_exactly(i, a)?;
            let text = arg_string_or_empty(i, a, 0)?;
            found.map(|t| Some(Value::I64(t))).ok_or_else(|| {
                ExecutionError::exception(ClrExceptionKind::Format, format!("String '{text}' was not recognized as a valid DateTime."))
            })
        });
    }
    interp.register_native(key("TryParseExact/5"), |i, a| {
        let found = dto_exactly(i, a)?;
        store_out(i, a, 4, Value::I64(found.unwrap_or(0)))?;
        Ok(Some(Value::I32(found.is_some() as i32)))
    });

    interp.register_native(key("get_UtcNow()"), |i, _| {
        let utc = now_ticks(i, false);
        dto_value(i, utc, 0)
    });
    interp.register_native(key("get_Now()"), |i, _| {
        let (utc, offset) = (now_ticks(i, false), host_offset_ticks(i));
        dto_value(i, utc, offset)
    });
    // From a DateTime: UTC keeps its zero offset, anything else is local.
    for name in [".ctor/1", "op_Implicit/1"] {
        interp.register_native(key(name), |i, a| construct_with(i, a, |i, a| {
            let first = if matches!(a.first(), Some(Value::Ref(_))) { 1 } else { 0 };
            let (clock, kind) = crate::datetime::date(i, a, first)?;
            let offset = if kind == format::UTC { 0 } else { host_offset_ticks(i) };
            // The first and last moments have no offset to give.
            let offset = if clock < offset { 0 } else { offset };
            dto_value(i, clock - offset, offset)
        }));
    }
    // (DateTime, TimeSpan) and (long ticks, TimeSpan): both clock ticks.
    interp.register_native(key(".ctor/2"), |i, a| construct_with(i, a, |i, a| {
        let offset = arg_i64(i, a, 2)?;
        let clock = if param_type_name(i, 0).as_deref() == Some("System.DateTime") {
            crate::datetime::date(i, a, 1)?.0
        } else {
            arg_i64(i, a, 1)?
        };
        dto_from_clock(i, clock, offset)
    }));
    interp.register_native(key(".ctor/7"), |i, a| construct_with(i, a, |i, a| {
        let v: Vec<i64> = (1..=6).map(|n| arg_i32(i, a, n).map(|x| x as i64)).collect::<ExecResult<_>>()?;
        let clock = checked_date(v[0], v[1], v[2], v[3], v[4], v[5], 0)?;
        let offset = arg_i64(i, a, 7)?;
        dto_from_clock(i, clock, offset)
    }));
    interp.register_native(key(".ctor/8"), |i, a| construct_with(i, a, |i, a| {
        let v: Vec<i64> = (1..=7).map(|n| arg_i32(i, a, n).map(|x| x as i64)).collect::<ExecResult<_>>()?;
        let clock = checked_date(v[0], v[1], v[2], v[3], v[4], v[5], v[6])?;
        let offset = arg_i64(i, a, 8)?;
        dto_from_clock(i, clock, offset)
    }));

    interp.register_native(key("FromUnixTimeMilliseconds(long)"), |i, a| {
        let utc = arg_i64(i, a, 0)? * TICKS_PER_MS + format::UNIX_EPOCH_TICKS;
        dto_value(i, utc, 0)
    });
    interp.register_native(key("FromUnixTimeSeconds(long)"), |i, a| {
        let utc = arg_i64(i, a, 0)? * TICKS_PER_SECOND + format::UNIX_EPOCH_TICKS;
        dto_value(i, utc, 0)
    });
    interp.register_native(key("ToUnixTimeMilliseconds()"), |i, a| {
        let (utc, _) = dto(i, a, 0)?;
        Ok(Some(Value::I64((utc - format::UNIX_EPOCH_TICKS).div_euclid(TICKS_PER_MS))))
    });
    interp.register_native(key("ToUnixTimeSeconds()"), |i, a| {
        let (utc, _) = dto(i, a, 0)?;
        Ok(Some(Value::I64((utc - format::UNIX_EPOCH_TICKS).div_euclid(TICKS_PER_SECOND))))
    });

    interp.register_native(key("get_UtcTicks()"), |i, a| Ok(Some(Value::I64(dto(i, a, 0)?.0))));
    interp.register_native(key("get_UtcDateTime()"), |i, a| crate::datetime::date_value(dto(i, a, 0)?.0, format::UTC));
    interp.register_native(key("get_Ticks()"), |i, a| Ok(Some(Value::I64(dto_clock(i, a, 0)?))));
    for name in ["get_DateTime()", "get_ClockDateTime()"] {
        interp.register_native(key(name), |i, a| crate::datetime::date_value(dto_clock(i, a, 0)?, format::UNSPECIFIED));
    }
    interp.register_native(key("get_LocalDateTime()"), |i, a| {
        let (utc, _) = dto(i, a, 0)?;
        let offset = host_offset_ticks(i);
        crate::datetime::date_value(utc + offset, format::LOCAL)
    });
    interp.register_native(key("get_Offset()"), |i, a| Ok(Some(Value::I64(dto(i, a, 0)?.1))));
    interp.register_native(key("get_TotalOffsetMinutes()"), |i, a| Ok(Some(Value::I32((dto(i, a, 0)?.1 / TICKS_PER_MINUTE) as i32))));
    interp.register_native(key("get_Year()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.year as i32))));
    interp.register_native(key("get_Month()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.month as i32))));
    interp.register_native(key("get_Day()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.day as i32))));
    interp.register_native(key("get_Hour()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.hour as i32))));
    interp.register_native(key("get_Minute()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.minute as i32))));
    interp.register_native(key("get_Second()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.second as i32))));
    interp.register_native(key("get_Millisecond()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.millisecond as i32))));
    interp.register_native(key("get_DayOfWeek()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.day_of_week as i32))));
    interp.register_native(key("get_DayOfYear()"), |i, a| Ok(Some(Value::I32(dto_part(i, a)?.day_of_year as i32))));
    interp.register_native(key("get_Date()"), |i, a| {
        let clock = dto_clock(i, a, 0)?;
        crate::datetime::date_value(clock - clock.rem_euclid(TICKS_PER_DAY), format::UNSPECIFIED)
    });
    interp.register_native(key("get_TimeOfDay()"), |i, a| Ok(Some(Value::I64(dto_clock(i, a, 0)?.rem_euclid(TICKS_PER_DAY)))));

    for (name, unit) in [
        ("AddDays(double)", 0),
        ("AddHours(double)", 1),
        ("AddMinutes(double)", 2),
        ("AddSeconds(double)", 3),
        ("AddMilliseconds(double)", 4),
    ] {
        let f: rustclr_core::NativeFn = match unit {
            0 => |i, a| dto_add_scaled(i, a, TICKS_PER_DAY as f64),
            1 => |i, a| dto_add_scaled(i, a, TICKS_PER_HOUR as f64),
            2 => |i, a| dto_add_scaled(i, a, TICKS_PER_MINUTE as f64),
            3 => |i, a| dto_add_scaled(i, a, TICKS_PER_SECOND as f64),
            _ => |i, a| dto_add_scaled(i, a, TICKS_PER_MS as f64),
        };
        interp.register_native(key(name), f);
    }
    for name in ["AddTicks(long)", "Add/1", "op_Addition/2"] {
        interp.register_native(key(name), |i, a| {
            let (utc, _) = dto(i, a, 0)?;
            let delta = arg_i64(i, a, 1)?;
            dto_with_utc(i, a, utc + delta)
        });
    }
    // Calendar arithmetic happens on the clock, then maps back to an instant.
    for (name, scale) in [("AddMonths(int)", 1i64), ("AddYears(int)", 12)] {
        let f: rustclr_core::NativeFn = if scale == 1 {
            |i, a| {
                let (utc, offset) = dto(i, a, 0)?;
                let clock = format::add_months(utc + offset, arg_i32(i, a, 1)? as i64);
                dto_value(i, clock - offset, offset)
            }
        } else {
            |i, a| {
                let (utc, offset) = dto(i, a, 0)?;
                let clock = format::add_months(utc + offset, arg_i32(i, a, 1)? as i64 * 12);
                dto_value(i, clock - offset, offset)
            }
        };
        interp.register_native(key(name), f);
    }
    // Subtract an offset → TimeSpan; subtract a TimeSpan → DateTimeOffset.
    for name in ["Subtract/1", "op_Subtraction/2"] {
        interp.register_native(key(name), |i, a| {
            let has_this = i.loader.registry.method(i.current_native_method().unwrap()).signature.has_this;
            let param = param_type_name(i, if has_this { 0 } else { 1 });
            let (x, _) = dto(i, a, 0)?;
            if param.as_deref() == Some("System.TimeSpan") {
                let span = arg_i64(i, a, 1)?;
                dto_with_utc(i, a, x - span)
            } else {
                let (y, _) = dto(i, a, 1)?;
                Ok(Some(Value::I64(x - y)))
            }
        });
    }
    // Comparisons are on the instant, whatever the offsets.
    for (name, op) in [
        ("op_Equality/2", 0),
        ("op_Inequality/2", 1),
        ("op_LessThan/2", 2),
        ("op_GreaterThan/2", 3),
        ("op_LessThanOrEqual/2", 4),
        ("op_GreaterThanOrEqual/2", 5),
    ] {
        let f: rustclr_core::NativeFn = match op {
            0 => |i, a| Ok(Some(Value::I32((dto(i, a, 0)?.0 == dto(i, a, 1)?.0) as i32))),
            1 => |i, a| Ok(Some(Value::I32((dto(i, a, 0)?.0 != dto(i, a, 1)?.0) as i32))),
            2 => |i, a| Ok(Some(Value::I32((dto(i, a, 0)?.0 < dto(i, a, 1)?.0) as i32))),
            3 => |i, a| Ok(Some(Value::I32((dto(i, a, 0)?.0 > dto(i, a, 1)?.0) as i32))),
            4 => |i, a| Ok(Some(Value::I32((dto(i, a, 0)?.0 <= dto(i, a, 1)?.0) as i32))),
            _ => |i, a| Ok(Some(Value::I32((dto(i, a, 0)?.0 >= dto(i, a, 1)?.0) as i32))),
        };
        interp.register_native(key(name), f);
    }
    for name in ["CompareTo/1", "Compare/2"] {
        interp.register_native(key(name), |i, a| Ok(Some(Value::I32(dto(i, a, 0)?.0.cmp(&dto(i, a, 1)?.0) as i32))));
    }
    interp.register_native(key("Equals/1"), |i, a| {
        let other = { let v__ = arg(i, a, 1)?; unbox_value(i, &v__) };
        let (x, _) = dto(i, a, 0)?;
        Ok(Some(Value::I32((other.as_i64().map(|o| o & DTO_TICKS) == Some(x)) as i32)))
    });
    interp.register_native(key("EqualsExact/1"), |i, a| {
        let same = arg(i, a, 0)?.as_i64() == arg(i, a, 1)?.as_i64();
        Ok(Some(Value::I32(same as i32)))
    });
    interp.register_native(key("GetHashCode()"), |i, a| {
        let (x, _) = dto(i, a, 0)?;
        Ok(Some(Value::I32((x ^ (x >> 32)) as i32)))
    });

    interp.register_native(key("ToUniversalTime()"), |i, a| {
        let (utc, _) = dto(i, a, 0)?;
        dto_value(i, utc, 0)
    });
    interp.register_native(key("ToLocalTime()"), |i, a| {
        let (utc, _) = dto(i, a, 0)?;
        let offset = host_offset_ticks(i);
        dto_value(i, utc, offset)
    });
    interp.register_native(key("ToOffset/1"), |i, a| {
        let (utc, _) = dto(i, a, 0)?;
        let offset = arg_i64(i, a, 1)?;
        dto_value(i, utc, offset)
    });

    interp.register_native(key("ToString()"), |i, a| dto_string(i, a, ""));
    for name in ["ToString(string)", "ToString/1", "ToString/2"] {
        interp.register_native(key(name), |i, a| {
            let spec = match arg(i, a, 1)? {
                Value::Obj(h) => i.string_value(h).unwrap_or_default(),
                _ => String::new(),
            };
            let _culture = crate::culture::scope(i, a);
            dto_string(i, a, &spec)
        });
    }
    for name in ["Parse(string)", "Parse/2", "Parse/3"] {
        interp.register_native(key(name), |i, a| {
            let s = arg_string(i, a, 0)?;
            let _culture = crate::culture::scope(i, a);
            dto_parse(i, &s).map(|t| Some(Value::I64(t))).ok_or_else(|| bad_format(&s))
        });
    }
    for name in ["TryParse/2", "TryParse/3", "TryParse/4"] {
        interp.register_native(key(name), |i, a| {
            let s = arg_string_or_empty(i, a, 0)?;
            let _culture = crate::culture::scope(i, a);
            let parsed = dto_parse(i, &s);
            store_out(i, a, a.len() - 1, Value::I64(parsed.unwrap_or(0)))?;
            Ok(Some(Value::I32(parsed.is_some() as i32)))
        });
    }
}

/// How a boxed or formatted `DateTimeOffset` prints.
pub(crate) fn format_datetimeoffset(interp: &mut Interpreter, raw: i64, spec: &str) -> String {
    let offset = if raw & DTO_LOCAL != 0 { host_offset_ticks(interp) } else { 0 };
    let utc = raw & DTO_TICKS;
    format::format_date_offset(utc + offset, offset / TICKS_PER_MINUTE, spec)
}
}

/// The values of the static fields the loader declares on `TimeSpan`,
/// `DateTime`, `DateTimeOffset` and `Guid`. They are constants, so they are
/// set once here rather than by a type initializer.
fn fill_value_statics(interp: &mut Interpreter) {
    const MAX_TICKS: i64 = 3_155_378_975_999_999_999;
    for (ty, name, value) in [
        ("System.TimeSpan", "Zero", Value::I64(0)),
        ("System.TimeSpan", "MinValue", Value::I64(i64::MIN)),
        ("System.TimeSpan", "MaxValue", Value::I64(i64::MAX)),
        ("System.DateTime", "MinValue", Value::I64(0)),
        ("System.DateTime", "MaxValue", Value::I64(format::encode_date(MAX_TICKS, format::UNSPECIFIED))),
        ("System.DateTime", "UnixEpoch", Value::I64(format::encode_date(format::UNIX_EPOCH_TICKS, format::UTC))),
        ("System.DateTimeOffset", "MinValue", Value::I64(0)),
        ("System.DateTimeOffset", "MaxValue", Value::I64(MAX_TICKS)),
        ("System.DateTimeOffset", "UnixEpoch", Value::I64(format::UNIX_EPOCH_TICKS)),
        // A null Guid reads as the empty one everywhere, and installing must
        // not allocate: the profiler charges every allocation to a program.
        ("System.Guid", "Empty", Value::Null),
        ("System.Diagnostics.Stopwatch", "Frequency", Value::I64(crate::runtime::STOPWATCH_FREQUENCY)),
        ("System.Diagnostics.Stopwatch", "IsHighResolution", Value::I32(1)),
        ("System.IntPtr", "Zero", Value::NativeInt(0)),
        ("System.UIntPtr", "Zero", Value::NativeInt(0)),
        ("System.BitConverter", "IsLittleEndian", Value::I32(cfg!(target_endian = "little") as i32)),
        ("System.Text.RegularExpressions.Regex", "InfiniteMatchTimeout", Value::I64(-10_000)),
        ("System.IO.Path", "DirectorySeparatorChar", Value::I32(crate::paths::SEPARATOR as i32)),
        ("System.IO.Path", "AltDirectorySeparatorChar", Value::I32('/' as i32)),
        ("System.IO.Path", "PathSeparator", Value::I32(if cfg!(windows) { ';' } else { ':' } as i32)),
        ("System.IO.Path", "VolumeSeparatorChar", Value::I32(if cfg!(windows) { ':' } else { '/' } as i32)),
    ] {
        let Some(type_id) = interp.loader.registry.find_type_by_name(ty) else { continue };
        let field = interp
            .loader
            .registry
            .ty(type_id)
            .static_fields
            .iter()
            .copied()
            .find(|f| interp.loader.registry.field(*f).name == name);
        if let Some(field) = field {
            interp.loader.set_static(field, value);
        }
    }
}

/// A value-type constructor's result. `newobj` takes it as the return value;
/// `ldloca x; call .ctor` (how C# initialises a local in place) passes `this`
/// as a reference, and the value has to be written through it.
fn construct(i: &mut Interpreter, a: &[Value], result: ExecResult<Option<Value>>) -> ExecResult<Option<Value>> {
    let value = result?.unwrap_or(Value::I64(0));
    if let Some(Value::Ref(r)) = a.first() {
        let r: ByRef = r.clone();
        i.store_indirect_public(r, value.clone())?;
    }
    Ok(Some(value))
}

pub(crate) fn construct_with(
    i: &mut Interpreter,
    a: &[Value],
    body: fn(&mut Interpreter, &[Value]) -> ExecResult<Option<Value>>,
) -> ExecResult<Option<Value>> {
    let result = body(i, a);
    construct(i, a, result)
}

/// The ticks of a calendar moment, refusing one that does not exist.
pub(crate) fn checked_date(y: i64, m: i64, d: i64, h: i64, min: i64, s: i64, ms: i64) -> ExecResult<i64> {
    if !(1..=9999).contains(&y) || !(1..=12).contains(&m) || d < 1 || d > format::days_in_month(y, m) {
        return Err(out_range("Year, Month, and Day parameters describe an un-representable DateTime."));
    }
    if !(0..24).contains(&h) || !(0..60).contains(&min) || !(0..60).contains(&s) || !(0..1000).contains(&ms) {
        return Err(out_range("Hour, Minute, and Second parameters describe an un-representable DateTime."));
    }
    Ok(format::ticks_from(y, m, d, h, min, s, ms))
}

// ── TimeSpan ─────────────────────────────────────────────────────────────────

fn register_timespan(interp: &mut Interpreter) {
    const TS: &str = "System.TimeSpan";
    for (name, op) in [
        ("op_Equality/2", 0),
        ("op_Inequality/2", 1),
        ("op_LessThan/2", 2),
        ("op_GreaterThan/2", 3),
        ("op_LessThanOrEqual/2", 4),
        ("op_GreaterThanOrEqual/2", 5),
    ] {
        let f: rustclr_core::NativeFn = match op {
            0 => |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? == ticks(i, a, 1)?) as i32))),
            1 => |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? != ticks(i, a, 1)?) as i32))),
            2 => |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? < ticks(i, a, 1)?) as i32))),
            3 => |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? > ticks(i, a, 1)?) as i32))),
            4 => |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? <= ticks(i, a, 1)?) as i32))),
            _ => |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? >= ticks(i, a, 1)?) as i32))),
        };
        interp.register_native(k(format!("{TS}::{name}")), f);
    }
    for name in ["CompareTo/1", "Compare/2"] {
        interp.register_native(k(format!("{TS}::{name}")), |i, a| {
            Ok(Some(Value::I32(ticks(i, a, 0)?.cmp(&ticks(i, a, 1)?) as i32)))
        });
    }
    for name in ["Parse(string)", "Parse/2"] {
        interp.register_native(k(format!("{TS}::{name}")), |i, a| {
            let s = arg_string(i, a, 0)?;
            format::parse_timespan(&s).map(|t| Some(Value::I64(t))).ok_or_else(|| bad_format(&s))
        });
    }
    for name in ["TryParse/2", "TryParse/3"] {
        interp.register_native(k(format!("{TS}::{name}")), |i, a| {
            let s = arg_string_or_empty(i, a, 0)?;
            let parsed = format::parse_timespan(&s);
            store_out(i, a, a.len() - 1, Value::I64(parsed.unwrap_or(0)))?;
            Ok(Some(Value::I32(parsed.is_some() as i32)))
        });
    }
    let key = |m: &str| k(format!("{TS}::{m}"));
    interp.register_native(key(".ctor(long)"), |i, a| construct_with(i, a, |i, a| Ok(Some(Value::I64(arg_i64(i, a, 1)?)))));
    interp.register_native(key(".ctor(int,int,int)"), |i, a| construct_with(i, a, |i, a| {
        let (h, m, s) = (arg_i32(i, a, 1)? as i64, arg_i32(i, a, 2)? as i64, arg_i32(i, a, 3)? as i64);
        Ok(Some(Value::I64(h * TICKS_PER_HOUR + m * TICKS_PER_MINUTE + s * TICKS_PER_SECOND)))
    }));
    interp.register_native(key(".ctor(int,int,int,int)"), |i, a| construct_with(i, a, |i, a| {
        let v: Vec<i64> = (1..=4).map(|n| arg_i32(i, a, n).map(|x| x as i64)).collect::<ExecResult<_>>()?;
        Ok(Some(Value::I64(v[0] * TICKS_PER_DAY + v[1] * TICKS_PER_HOUR + v[2] * TICKS_PER_MINUTE + v[3] * TICKS_PER_SECOND)))
    }));
    interp.register_native(key(".ctor(int,int,int,int,int)"), |i, a| construct_with(i, a, |i, a| {
        let v: Vec<i64> = (1..=5).map(|n| arg_i32(i, a, n).map(|x| x as i64)).collect::<ExecResult<_>>()?;
        Ok(Some(Value::I64(
            v[0] * TICKS_PER_DAY + v[1] * TICKS_PER_HOUR + v[2] * TICKS_PER_MINUTE + v[3] * TICKS_PER_SECOND + v[4] * TICKS_PER_MS,
        )))
    }));
    // FromX(double) and .NET 9's FromX(long) / FromX(int).
    for (name, unit) in [
        ("FromDays", TICKS_PER_DAY),
        ("FromHours", TICKS_PER_HOUR),
        ("FromMinutes", TICKS_PER_MINUTE),
        ("FromSeconds", TICKS_PER_SECOND),
        ("FromMilliseconds", TICKS_PER_MS),
        ("FromTicks", 1),
    ] {
        let f: rustclr_core::NativeFn = match unit {
            TICKS_PER_DAY => |i, a| from_unit(i, a, TICKS_PER_DAY),
            TICKS_PER_HOUR => |i, a| from_unit(i, a, TICKS_PER_HOUR),
            TICKS_PER_MINUTE => |i, a| from_unit(i, a, TICKS_PER_MINUTE),
            TICKS_PER_SECOND => |i, a| from_unit(i, a, TICKS_PER_SECOND),
            TICKS_PER_MS => |i, a| from_unit(i, a, TICKS_PER_MS),
            _ => |i, a| from_unit(i, a, 1),
        };
        for shape in ["(double)", "(long)", "(int)", "/1"] {
            interp.register_native(k(format!("{TS}::{name}{shape}")), f);
        }
    }
    let part: [(&str, rustclr_core::NativeFn); 11] = [
        ("get_Ticks()", |i, a| Ok(Some(Value::I64(ticks(i, a, 0)?)))),
        ("get_Days()", |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? / TICKS_PER_DAY) as i32)))),
        ("get_Hours()", |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? % TICKS_PER_DAY / TICKS_PER_HOUR) as i32)))),
        ("get_Minutes()", |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? % TICKS_PER_HOUR / TICKS_PER_MINUTE) as i32)))),
        ("get_Seconds()", |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? % TICKS_PER_MINUTE / TICKS_PER_SECOND) as i32)))),
        ("get_Milliseconds()", |i, a| Ok(Some(Value::I32((ticks(i, a, 0)? % TICKS_PER_SECOND / TICKS_PER_MS) as i32)))),
        ("get_TotalDays()", |i, a| Ok(Some(Value::F(ticks(i, a, 0)? as f64 / TICKS_PER_DAY as f64)))),
        ("get_TotalHours()", |i, a| Ok(Some(Value::F(ticks(i, a, 0)? as f64 / TICKS_PER_HOUR as f64)))),
        ("get_TotalMinutes()", |i, a| Ok(Some(Value::F(ticks(i, a, 0)? as f64 / TICKS_PER_MINUTE as f64)))),
        ("get_TotalSeconds()", |i, a| Ok(Some(Value::F(ticks(i, a, 0)? as f64 / TICKS_PER_SECOND as f64)))),
        ("get_TotalMilliseconds()", |i, a| Ok(Some(Value::F(ticks(i, a, 0)? as f64 / TICKS_PER_MS as f64)))),
    ];
    for (name, f) in part {
        interp.register_native(key(name), f);
    }
    interp.register_native(key("Add/1"), |i, a| Ok(Some(Value::I64(ticks(i, a, 0)? + ticks(i, a, 1)?))));
    interp.register_native(key("Subtract/1"), |i, a| Ok(Some(Value::I64(ticks(i, a, 0)? - ticks(i, a, 1)?))));
    interp.register_native(key("op_Addition/2"), |i, a| Ok(Some(Value::I64(ticks(i, a, 0)? + ticks(i, a, 1)?))));
    interp.register_native(key("op_Subtraction/2"), |i, a| Ok(Some(Value::I64(ticks(i, a, 0)? - ticks(i, a, 1)?))));
    interp.register_native(key("op_UnaryNegation/1"), |i, a| Ok(Some(Value::I64(-ticks(i, a, 0)?))));
    interp.register_native(key("Negate()"), |i, a| Ok(Some(Value::I64(-ticks(i, a, 0)?))));
    interp.register_native(key("Duration()"), |i, a| Ok(Some(Value::I64(ticks(i, a, 0)?.abs()))));
    interp.register_native(key("Equals/1"), |i, a| {
        let other = { let v__ = arg(i, a, 1)?; unbox_value(i, &v__) };
        Ok(Some(Value::I32((other.as_i64() == Some(ticks(i, a, 0)?)) as i32)))
    });
    interp.register_native(key("ToString()"), |i, a| {
        let text = format::format_timespan(ticks(i, a, 0)?, "");
        Ok(Some(string_value(i, &text)))
    });
    for name in ["ToString(string)", "ToString/2"] {
        interp.register_native(key(name), |i, a| {
            let spec = arg_string_or_empty(i, a, 1)?;
            let text = format::format_timespan(ticks(i, a, 0)?, &spec);
            Ok(Some(string_value(i, &text)))
        });
    }
}

fn from_unit(i: &mut Interpreter, a: &[Value], unit: i64) -> ExecResult<Option<Value>> {
    let v = arg(i, a, 0)?;
    Ok(Some(Value::I64(match v {
        Value::F(f) => crate::fmath::round(f * unit as f64) as i64,
        other => other.as_i64().unwrap_or(0) * unit,
    })))
}

// ── strings ──────────────────────────────────────────────────────────────────

fn register_strings(interp: &mut Interpreter) {
    const S: &str = "System.String";
    let key = |m: &str| k(format!("{S}::{m}"));

    interp.register_native(key("IndexOf(char,int)"), |i, a| {
        let c = arg_i32(i, a, 1)? as u16;
        let from = arg_i32(i, a, 2)?.max(0) as usize;
        let found = with_units(i, a, 0, |s| {
            s.get(from..).and_then(|rest| rest.iter().position(|u| *u == c)).map(|p| (p + from) as i32).unwrap_or(-1)
        })?;
        Ok(Some(Value::I32(found)))
    });
    interp.register_native(key("IndexOf(string,int)"), |i, a| {
        let n = units(i, a, 1)?;
        let from = arg_i32(i, a, 2)?.max(0) as usize;
        let found = with_units(i, a, 0, |s| find_units(s, &n, from, false))?;
        Ok(Some(Value::I32(found)))
    });
    interp.register_native(key("IndexOf(string,int,int)"), |i, a| {
        let n = units(i, a, 1)?;
        let from = arg_i32(i, a, 2)?.max(0) as usize;
        let count = arg_i32(i, a, 3)?.max(0) as usize;
        let found = with_units(i, a, 0, |s| {
            let end = from.saturating_add(count).min(s.len());
            find_units(&s[..end], &n, from, false)
        })?;
        Ok(Some(Value::I32(found)))
    });
    // IndexOf(string, StringComparison) and IndexOf(char, StringComparison).
    // .NET 11 adds IndexOf(Rune, int): the same arity, a start index.
    interp.register_native(key("IndexOf/2"), |i, a| {
        let s = units(i, a, 0)?;
        let needle = needle(i, a, 1)?;
        if !is_comparison(i, 1) {
            let from = arg_i32(i, a, 2)?;
            if from < 0 || from as usize > s.len() {
                return Err(out_of_range("startIndex"));
            }
            return Ok(Some(Value::I32(find_units(&s, &needle, from as usize, false))));
        }
        let comparison = arg_i32(i, a, 2)?;
        Ok(Some(Value::I32(find_units(&s, &needle, 0, ignores_case(comparison)))))
    });
    // IndexOf(char, int, int): a start and a count. Its own exact key, so the
    // arity fallback below (which reads the third argument as a StringComparison)
    // never sees it.
    interp.register_native(key("IndexOf(char,int,int)"), |i, a| {
        let c = arg_i32(i, a, 1)? as u16;
        let from = arg_i32(i, a, 2)?;
        let count = arg_i32(i, a, 3)?;
        let found = with_units(i, a, 0, |s| {
            if from < 0 || count < 0 || from as usize + count as usize > s.len() {
                return None;
            }
            let (from, end) = (from as usize, from as usize + count as usize);
            Some(s[from..end].iter().position(|u| *u == c).map(|p| (p + from) as i32).unwrap_or(-1))
        })?;
        found.map(|f| Some(Value::I32(f))).ok_or_else(|| out_of_range("count"))
    });
    // IndexOf(string, int, StringComparison): the start index, then the comparison.
    // `IndexOf(string, int, int)` has its own exact key, so this one only sees the enum form.
    interp.register_native(key("IndexOf/3"), |i, a| {
        let s = units(i, a, 0)?;
        let needle = needle(i, a, 1)?;
        let from = arg_i32(i, a, 2)?;
        // IndexOf(Rune, int, int): a start and a count.
        if !is_comparison(i, 2) {
            let count = arg_i32(i, a, 3)?;
            if from < 0 || count < 0 || from as usize + count as usize > s.len() {
                return Err(out_of_range("count"));
            }
            let end = from as usize + count as usize;
            return Ok(Some(Value::I32(find_units(&s[..end], &needle, from as usize, false))));
        }
        if from < 0 || from as usize > s.len() {
            return Err(out_of_range("startIndex"));
        }
        let comparison = arg_i32(i, a, 3)?;
        Ok(Some(Value::I32(find_units(&s, &needle, from as usize, ignores_case(comparison)))))
    });
    // IndexOf(string, int, int, StringComparison).
    interp.register_native(key("IndexOf/4"), |i, a| {
        let s = units(i, a, 0)?;
        let needle = needle(i, a, 1)?;
        let from = arg_i32(i, a, 2)?;
        let count = arg_i32(i, a, 3)?;
        if from < 0 || count < 0 || from as usize + count as usize > s.len() {
            return Err(out_of_range("count"));
        }
        let end = from as usize + count as usize;
        let comparison = arg_i32(i, a, 4)?;
        Ok(Some(Value::I32(find_units(&s[..end], &needle, from as usize, ignores_case(comparison)))))
    });
    interp.register_native(key("IndexOfAny(char[])"), |i, a| {
        let s = units(i, a, 0)?;
        let set: Vec<u16> = { let h__ = arg_handle(i, a, 1)?; array_values(i, h__) }.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect();
        Ok(Some(Value::I32(s.iter().position(|u| set.contains(u)).map(|p| p as i32).unwrap_or(-1))))
    });
    interp.register_native(key("LastIndexOf(char)"), |i, a| {
        let s = units(i, a, 0)?;
        let c = arg_i32(i, a, 1)? as u16;
        Ok(Some(Value::I32(s.iter().rposition(|u| *u == c).map(|p| p as i32).unwrap_or(-1))))
    });
    interp.register_native(key("LastIndexOf/2"), |i, a| {
        let s = units(i, a, 0)?;
        let n = needle(i, a, 1)?;
        // LastIndexOf(Rune, int): searches backwards from a start index.
        if !is_comparison(i, 1) {
            let start = arg_i32(i, a, 2)?;
            return last_index_of_string(&s, &n, start, start.saturating_add(1), false);
        }
        let ignore = ignores_case(arg_i32(i, a, 2)?);
        let mut last = -1;
        let mut from = 0;
        loop {
            let at = find_units(&s, &n, from, ignore);
            if at < 0 {
                break;
            }
            last = at;
            from = at as usize + 1;
            if from > s.len() {
                break;
            }
        }
        Ok(Some(Value::I32(last)))
    });
    // The start-index and count overloads of LastIndexOf / IndexOfAny /
    // LastIndexOfAny. Each has its own exact key: the arity fallback
    // `LastIndexOf/2` above reads its second argument as a StringComparison,
    // so `LastIndexOf('x', 3)` used to search the whole string.
    interp.register_native(key("LastIndexOf(char,int)"), |i, a| {
        let s = units(i, a, 0)?;
        let start = arg_i32(i, a, 2)?;
        last_index_of_char(&s, &[arg_i32(i, a, 1)? as u16], start, start.saturating_add(1))
    });
    interp.register_native(key("LastIndexOf(char,int,int)"), |i, a| {
        let s = units(i, a, 0)?;
        let c = arg_i32(i, a, 1)? as u16;
        last_index_of_char(&s, &[c], arg_i32(i, a, 2)?, arg_i32(i, a, 3)?)
    });
    interp.register_native(key("LastIndexOf(string,int)"), |i, a| {
        let (s, n) = (units(i, a, 0)?, units(i, a, 1)?);
        let start = arg_i32(i, a, 2)?;
        last_index_of_string(&s, &n, start, start.saturating_add(1), false)
    });
    interp.register_native(key("LastIndexOf(string,int,int)"), |i, a| {
        let (s, n) = (units(i, a, 0)?, units(i, a, 1)?);
        last_index_of_string(&s, &n, arg_i32(i, a, 2)?, arg_i32(i, a, 3)?, false)
    });
    // LastIndexOf(string, int, StringComparison).
    interp.register_native(key("LastIndexOf/3"), |i, a| {
        let (s, n) = (units(i, a, 0)?, needle(i, a, 1)?);
        let start = arg_i32(i, a, 2)?;
        if !is_comparison(i, 2) {
            return last_index_of_string(&s, &n, start, arg_i32(i, a, 3)?, false);
        }
        let ignore = ignores_case(arg_i32(i, a, 3)?);
        last_index_of_string(&s, &n, start, start.saturating_add(1), ignore)
    });
    // LastIndexOf(string, int, int, StringComparison).
    interp.register_native(key("LastIndexOf/4"), |i, a| {
        let (s, n) = (units(i, a, 0)?, needle(i, a, 1)?);
        let ignore = ignores_case(arg_i32(i, a, 4)?);
        last_index_of_string(&s, &n, arg_i32(i, a, 2)?, arg_i32(i, a, 3)?, ignore)
    });
    interp.register_native(key("IndexOfAny(char[],int)"), |i, a| {
        let s = units(i, a, 0)?;
        let set = char_set(i, a, 1)?;
        let from = arg_i32(i, a, 2)?;
        index_of_any(&s, &set, from, s.len() as i32 - from)
    });
    interp.register_native(key("IndexOfAny(char[],int,int)"), |i, a| {
        let s = units(i, a, 0)?;
        let set = char_set(i, a, 1)?;
        index_of_any(&s, &set, arg_i32(i, a, 2)?, arg_i32(i, a, 3)?)
    });
    interp.register_native(key("LastIndexOfAny(char[])"), |i, a| {
        let s = units(i, a, 0)?;
        let set = char_set(i, a, 1)?;
        let start = s.len() as i32 - 1;
        last_index_of_char(&s, &set, start, start + 1)
    });
    interp.register_native(key("LastIndexOfAny(char[],int)"), |i, a| {
        let s = units(i, a, 0)?;
        let set = char_set(i, a, 1)?;
        let start = arg_i32(i, a, 2)?;
        last_index_of_char(&s, &set, start, start.saturating_add(1))
    });
    interp.register_native(key("LastIndexOfAny(char[],int,int)"), |i, a| {
        let s = units(i, a, 0)?;
        let set = char_set(i, a, 1)?;
        last_index_of_char(&s, &set, arg_i32(i, a, 2)?, arg_i32(i, a, 3)?)
    });
    interp.register_native(key("Contains(char)"), |i, a| {
        let s = units(i, a, 0)?;
        let c = arg_i32(i, a, 1)? as u16;
        Ok(Some(Value::I32(s.contains(&c) as i32)))
    });
    interp.register_native(key("Contains/2"), |i, a| {
        let (s, n) = (units(i, a, 0)?, needle(i, a, 1)?);
        Ok(Some(Value::I32((find_units(&s, &n, 0, ignores_case(arg_i32(i, a, 2)?)) >= 0) as i32)))
    });
    interp.register_native(key("StartsWith(char)"), |i, a| {
        let s = units(i, a, 0)?;
        Ok(Some(Value::I32((s.first() == Some(&(arg_i32(i, a, 1)? as u16))) as i32)))
    });
    interp.register_native(key("EndsWith(char)"), |i, a| {
        let s = units(i, a, 0)?;
        Ok(Some(Value::I32((s.last() == Some(&(arg_i32(i, a, 1)? as u16))) as i32)))
    });
    for name in ["StartsWith/2", "StartsWith/3"] {
        interp.register_native(key(name), |i, a| {
            let (s, p) = (units(i, a, 0)?, needle(i, a, 1)?);
            let ignore = match arg(i, a, 2)? {
                Value::I32(c) if a.len() == 3 => ignores_case(c),
                other => other.is_truthy(),
            };
            Ok(Some(Value::I32((p.len() <= s.len() && compare_units(&s[..p.len()], &p, ignore) == 0) as i32)))
        });
    }
    for name in ["EndsWith/2", "EndsWith/3"] {
        interp.register_native(key(name), |i, a| {
            let (s, p) = (units(i, a, 0)?, needle(i, a, 1)?);
            let ignore = match arg(i, a, 2)? {
                Value::I32(c) if a.len() == 3 => ignores_case(c),
                other => other.is_truthy(),
            };
            Ok(Some(Value::I32((p.len() <= s.len() && compare_units(&s[s.len() - p.len()..], &p, ignore) == 0) as i32)))
        });
    }
    // Instance Equals(string, StringComparison) and static Equals(a, b, comparison).
    interp.register_native(key("Equals/2"), |i, a| string_equals(i, a));
    interp.register_native(key("Equals/3"), |i, a| string_equals(i, a));
    interp.register_native(key("Compare/3"), |i, a| {
        let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
        let ignore = match arg(i, a, 2)? {
            Value::I32(c) => ignores_case(c),
            other => other.is_truthy(),
        };
        Ok(Some(Value::I32(text_compare(i, &x, &y, ignore))))
    });
    interp.register_native(key("Compare(string,string,bool)"), |i, a| {
        let (x, y, ignore) = (arg(i, a, 0)?, arg(i, a, 1)?, arg_bool(i, a, 2)?);
        Ok(Some(Value::I32(text_compare(i, &x, &y, ignore))))
    });
    // Compare(a, indexA, b, indexB, length[, ignoreCase | comparison[, culture]]):
    // the parts, each up to `length` long.
    fn compare_parts(i: &mut Interpreter, a: &[Value], ignore: bool) -> ExecResult<Option<Value>> {
        let (x, y) = (arg(i, a, 0)?, arg(i, a, 2)?);
        let (xi, yi, len) = (arg_i32(i, a, 1)?, arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
        if x.is_null() || y.is_null() {
            return Ok(Some(Value::I32(text_compare(i, &x, &y, ignore))));
        }
        let (sx, sy) = (string_units(i, &x), string_units(i, &y));
        if len < 0 || xi < 0 || yi < 0 || xi as usize > sx.len() || yi as usize > sy.len() {
            return Err(ExecutionError::exception(
                rustclr_core::ClrExceptionKind::ArgumentOutOfRange,
                "Specified argument was out of the range of valid values.",
            ));
        }
        let part = |s: &[u16], at: i32| -> Vec<u16> { s[at as usize..].iter().take(len as usize).copied().collect() };
        Ok(Some(Value::I32(compare_units(&part(&sx, xi), &part(&sy, yi), ignore))))
    }
    interp.register_native(key("Compare(string,int,string,int,int)"), |i, a| compare_parts(i, a, false));
    for name in ["Compare(string,int,string,int,int,bool)", "Compare/7"] {
        interp.register_native(key(name), |i, a| {
            let ignore = arg_bool(i, a, 5)?;
            compare_parts(i, a, ignore)
        });
    }
    interp.register_native(key("Compare/6"), |i, a| {
        let ignore = matches!(arg(i, a, 5)?, Value::I32(c) if ignores_case(c));
        compare_parts(i, a, ignore)
    });
    interp.register_native(key("PadLeft(int,char)"), |i, a| pad(i, a, true));
    interp.register_native(key("PadRight(int,char)"), |i, a| pad(i, a, false));
    for (name, front, back) in [
        ("Trim(char)", true, true),
        ("Trim(char[])", true, true),
        ("TrimStart(char)", true, false),
        ("TrimStart(char[])", true, false),
        ("TrimEnd(char)", false, true),
        ("TrimEnd(char[])", false, true),
    ] {
        let f: rustclr_core::NativeFn = match (front, back) {
            (true, true) => |i, a| trim_chars(i, a, true, true),
            (true, false) => |i, a| trim_chars(i, a, true, false),
            _ => |i, a| trim_chars(i, a, false, true),
        };
        interp.register_native(key(name), f);
    }
    interp.register_native(key("ToUpperInvariant()"), |i, a| {
        let s = arg_string(i, a, 0)?.to_uppercase();
        Ok(Some(string_value(i, &s)))
    });
    #[cfg(feature = "net11")]
    net11_text::register_ordinal_and_rune(interp);
    interp.register_native(key("ToLowerInvariant()"), |i, a| {
        let s = arg_string(i, a, 0)?.to_lowercase();
        Ok(Some(string_value(i, &s)))
    });
    interp.register_native(key("ToUpper/1"), |i, a| {
        let s = arg_string(i, a, 0)?.to_uppercase();
        Ok(Some(string_value(i, &s)))
    });
    interp.register_native(key("ToLower/1"), |i, a| {
        let s = arg_string(i, a, 0)?.to_lowercase();
        Ok(Some(string_value(i, &s)))
    });
    interp.register_native(key("Insert(int,string)"), |i, a| {
        let mut s = units(i, a, 0)?;
        let at = arg_i32(i, a, 1)?;
        let add = units(i, a, 2)?;
        if at < 0 || at as usize > s.len() {
            return Err(out_range("startIndex"));
        }
        s.splice(at as usize..at as usize, add);
        Ok(Some(string_from_units(i, s)))
    });
    interp.register_native(key("Remove(int)"), |i, a| {
        let mut s = units(i, a, 0)?;
        let at = arg_i32(i, a, 1)?;
        if at < 0 || at as usize > s.len() {
            return Err(out_range("startIndex"));
        }
        s.truncate(at as usize);
        Ok(Some(string_from_units(i, s)))
    });
    interp.register_native(key("Remove(int,int)"), |i, a| {
        let mut s = units(i, a, 0)?;
        let (at, count) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
        if at < 0 || count < 0 || (at + count) as usize > s.len() {
            return Err(out_range("count"));
        }
        s.drain(at as usize..(at + count) as usize);
        Ok(Some(string_from_units(i, s)))
    });
    interp.register_native(key("Substring(int,int)"), |i, a| {
        let s = units(i, a, 0)?;
        let (at, len) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
        if at < 0 || len < 0 || (at + len) as usize > s.len() {
            return Err(out_range("length"));
        }
        Ok(Some(string_from_units(i, s[at as usize..(at + len) as usize].to_vec())))
    });
    // `new string(chars)`, `new string('*', 4)`, `new string(chars, start, length)`.
    interp.register_native(key(".ctor(char[])"), |i, a| {
        let chars: Vec<u16> = { let h__ = arg_handle(i, a, 1)?; array_values(i, h__) }.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect();
        Ok(Some(string_from_units(i, chars)))
    });
    interp.register_native(key(".ctor(char,int)"), |i, a| {
        let c = arg_i32(i, a, 1)? as u16;
        let n = arg_i32(i, a, 2)?.max(0) as usize;
        Ok(Some(string_from_units(i, vec![c; n])))
    });
    // `new string(span)`: the exact shapes around it are found first.
    interp.register_native(key(".ctor/1"), |i, a| {
        let chars = crate::spans::char_units(i, a, 1)?;
        Ok(Some(string_from_units(i, chars)))
    });
    // `new string(char*)`, to the zero, and `new string(char*, start, length)`.
    interp.register_native(key(".ctor(char*)"), |i, a| {
        let p = arg(i, a, 1)?;
        let mut chars = Vec::new();
        while let Some(&u) = crate::spans::units_at(i, &p, chars.len() as i32, 1)?.first() {
            if u == 0 {
                break;
            }
            chars.push(u);
        }
        Ok(Some(string_from_units(i, chars)))
    });
    interp.register_native(key(".ctor(char*,int,int)"), |i, a| {
        let p = arg(i, a, 1)?;
        let (at, len) = (arg_i32(i, a, 2)?, arg_i32(i, a, 3)?);
        if at < 0 || len < 0 {
            return Err(out_range(if at < 0 { "startIndex" } else { "length" }));
        }
        let chars = crate::spans::units_at(i, &p, at, len)?;
        Ok(Some(string_from_units(i, chars)))
    });
    interp.register_native(key("ToCharArray(int,int)"), |i, a| {
        let s = units(i, a, 0)?;
        let (at, len) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
        if at < 0 || len < 0 || at as usize + len as usize > s.len() {
            return Err(out_range(if at < 0 || at as usize > s.len() { "startIndex" } else { "length" }));
        }
        Ok(Some(Value::Obj(crate::strings::units_array(i, &s[at as usize..(at + len) as usize]))))
    });
    interp.register_native(key(".ctor(char[],int,int)"), |i, a| {
        let chars: Vec<u16> = { let h__ = arg_handle(i, a, 1)?; array_values(i, h__) }.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect();
        let (at, len) = (arg_i32(i, a, 2)?.max(0) as usize, arg_i32(i, a, 3)?.max(0) as usize);
        let end = (at + len).min(chars.len());
        Ok(Some(string_from_units(i, chars[at.min(end)..end].to_vec())))
    });
    interp.register_native(key("Replace/3"), |i, a| {
        let s = arg_string(i, a, 0)?;
        let from = arg_string(i, a, 1)?;
        let to = arg_string_or_empty(i, a, 2)?;
        Ok(Some(string_value(i, &s.replace(&from, &to))))
    });
    // Split with every separator shape: char, char[], string, string[],
    // plus a count and/or StringSplitOptions (1 = remove empty, 2 = trim).
    for name in ["Split(char[])", "Split/1", "Split/2", "Split/3", "Split(string)"] {
        interp.register_native(key(name), split);
    }
    // Join(char, string[]) and Join(char/string, IEnumerable<T>).
    interp.register_native(key("Join/2"), |i, a| {
        let separator = match arg(i, a, 0)? {
            Value::I32(c) => char::from_u32(c as u32).map(String::from).unwrap_or_default(),
            _ => arg_string_or_empty(i, a, 0)?,
        };
        let source = arg(i, a, 1)?;
        let items = sequence_values(i, &source)?;
        // Join<T> knows its T: an enum prints names, a DateTime a date.
        let hint = type_arg(i, 0);
        let parts: Vec<String> = items.iter().map(|v| format_value(i, v, hint, "")).collect();
        let joined = parts.join(&separator);
        Ok(Some(string_value(i, &joined)))
    });
    // string.Format with format specifiers and alignment applied.
    for name in ["Format(string,object)", "Format(string,object,object)", "Format(string,object,object,object)"] {
        interp.register_native(key(name), |i, a| {
            let format_text = arg_string(i, a, 0)?;
            let values: Vec<Value> = (1..a.len()).map(|n| arg(i, a, n)).collect::<ExecResult<_>>()?;
            let text = composite(i, &format_text, &values);
            Ok(Some(string_value(i, &text)))
        });
    }
    interp.register_native(key("Format(string,object[])"), |i, a| {
        let format_text = arg_string(i, a, 0)?;
        let values = { let h__ = arg_handle(i, a, 1)?; array_values(i, h__) };
        let text = composite(i, &format_text, &values);
        Ok(Some(string_value(i, &text)))
    });
    // Four arguments or more come as a `params ReadOnlySpan<object>`.
    interp.register_native(key("Format/2"), |i, a| {
        let format_text = arg_string(i, a, 0)?;
        let given = arg(i, a, 1)?;
        let values = crate::spans::values(i, &given).unwrap_or_else(|| vec![given]);
        let text = composite(i, &format_text, &values);
        Ok(Some(string_value(i, &text)))
    });
    // Format(IFormatProvider, string, args...), and with a CompositeFormat and
    // arguments of types of their own.
    for name in ["Format/3", "Format/4", "Format/5"] {
        interp.register_native(key(name), |i, a| {
            let format_text = format_argument(i, a, 1)?;
            let mut values = own_arguments(i, a, 2)?;
            // Format(provider, format, object[]).
            if values.len() == 1 {
                if let Value::Obj(h) = values[0] {
                    if i.heap.with::<ClrArray, _>(h, |_| ()).is_some() {
                        values = array_values(i, h);
                    }
                }
                if let Some(spread) = values.first().cloned().and_then(|v| crate::spans::values(i, &v)) {
                    values = spread;
                }
            }
            let provider = arg(i, a, 0)?;
            if let Some(text) = custom_format(i, &provider, &format_text, &values)? {
                return Ok(Some(text));
            }
            let _culture = crate::culture::scope_of(i, &provider);
            let text = composite(i, &format_text, &values);
            Ok(Some(string_value(i, &text)))
        });
    }
    interp.register_native(key("Concat/2"), |i, a| {
        let x = arg(i, a, 0)?;
        let y = arg(i, a, 1)?;
        let text = display(i, &x) + &display(i, &y);
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native(key("op_Inequality/2"), |i, a| {
        let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
        Ok(Some(Value::I32(!values_equal(i, &x, &y) as i32)))
    });
    interp.register_native(key("get_Empty()"), |i, _| Ok(Some(string_value(i, ""))));
    interp.register_native(key("IsNullOrWhiteSpace(string)"), |i, a| {
        let v = arg(i, a, 0)?;
        let blank = match v {
            Value::Obj(h) if !h.is_null() => i.string_value(h).map(|s| s.trim().is_empty()).unwrap_or(true),
            _ => true,
        };
        Ok(Some(Value::I32(blank as i32)))
    });
}

fn string_equals(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
    if x.is_null() || y.is_null() {
        return Ok(Some(Value::I32((x.is_null() && y.is_null()) as i32)));
    }
    let (sx, sy) = (units(i, a, 0)?, units(i, a, 1)?);
    let ignore = ignores_case(arg_i32(i, a, 2)?);
    Ok(Some(Value::I32((sx.len() == sy.len() && compare_units(&sx, &sy, ignore) == 0) as i32)))
}

fn pad(i: &mut Interpreter, a: &[Value], left: bool) -> ExecResult<Option<Value>> {
    let mut s = units(i, a, 0)?;
    let width = arg_i32(i, a, 1)?.max(0) as usize;
    let c = arg_i32(i, a, 2)? as u16;
    if s.len() < width {
        let fill = vec![c; width - s.len()];
        if left {
            s.splice(0..0, fill);
        } else {
            s.extend(fill);
        }
    }
    Ok(Some(string_from_units(i, s)))
}

fn trim_chars(i: &mut Interpreter, a: &[Value], front: bool, back: bool) -> ExecResult<Option<Value>> {
    let s = units(i, a, 0)?;
    let set: Vec<u16> = match arg(i, a, 1)? {
        Value::I32(c) => vec![c as u16],
        Value::Obj(h) if !h.is_null() => array_values(i, h).iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect(),
        _ => Vec::new(),
    };
    let is_trimmed = |u: &u16| {
        if set.is_empty() {
            char::from_u32(*u as u32).map(|c| c.is_whitespace()).unwrap_or(false)
        } else {
            set.contains(u)
        }
    };
    let mut start = 0;
    let mut end = s.len();
    if front {
        while start < end && is_trimmed(&s[start]) {
            start += 1;
        }
    }
    if back {
        while end > start && is_trimmed(&s[end - 1]) {
            end -= 1;
        }
    }
    Ok(Some(string_from_units(i, s[start..end].to_vec())))
}

fn split(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let s = arg_string(i, a, 0)?;
    // Separators.
    let mut separators: Vec<String> = Vec::new();
    let sep_arg = arg(i, a, 1)?;
    // `s.Split(',', ' ')` binds to `Split(params ReadOnlySpan<char>)` on .NET 9
    // and later: a span window, not an array
    let window = crate::spans::window_values(i, sep_arg.clone());
    if let Some(values) = window {
        for v in values {
            match v {
                Value::I32(c) => separators.push(char::from_u32(c as u32).map(String::from).unwrap_or_default()),
                Value::Obj(sh) if !sh.is_null() => separators.push(i.string_value(sh).unwrap_or_default()),
                _ => {}
            }
        }
    } else {
    match sep_arg {
        Value::I32(c) => separators.push(char::from_u32(c as u32).map(String::from).unwrap_or_default()),
        Value::Obj(h) if !h.is_null() => {
            if let Some(text) = i.string_value(h) {
                separators.push(text);
            } else {
                for v in array_values(i, h) {
                    match v {
                        Value::I32(c) => separators.push(char::from_u32(c as u32).map(String::from).unwrap_or_default()),
                        Value::Obj(sh) => separators.push(i.string_value(sh).unwrap_or_default()),
                        _ => {}
                    }
                }
            }
        }
        _ => {}
    }
    }
    separators.retain(|s| !s.is_empty());
    // Count and options: Split(sep, options), Split(sep, count), Split(sep, count, options).
    let (mut count, mut options) = (i32::MAX, 0);
    match a.len() {
        3 => {
            let v = arg_i32(i, a, 2)?;
            // A char[] separator with an int is (separator, count); with
            // any other separator the int is options. .NET's overloads make
            // the distinction by type; StringSplitOptions values are 0..3.
            let is_count = matches!(param_type_name(i, 1).as_deref(), Some("System.Int32"));
            if is_count { count = v } else { options = v }
        }
        4 => {
            count = arg_i32(i, a, 2)?;
            options = arg_i32(i, a, 3)?;
        }
        _ => {}
    }
    let mut parts: Vec<String> = Vec::new();
    if separators.is_empty() {
        parts = s.split(char::is_whitespace).map(String::from).collect();
    } else {
        let mut rest = s.as_str();
        loop {
            if parts.len() as i32 == count - 1 {
                parts.push(rest.to_string());
                break;
            }
            let next = separators
                .iter()
                .filter_map(|sep| rest.find(sep.as_str()).map(|at| (at, sep.len())))
                .min_by_key(|(at, _)| *at);
            match next {
                Some((at, len)) => {
                    parts.push(rest[..at].to_string());
                    rest = &rest[at + len..];
                }
                None => {
                    parts.push(rest.to_string());
                    break;
                }
            }
        }
    }
    if options & 2 != 0 {
        parts = parts.into_iter().map(|p| p.trim().to_string()).collect();
    }
    if options & 1 != 0 {
        parts.retain(|p| !p.is_empty());
    }
    Ok(Some(Value::Obj(string_array(i, &parts))))
}

/// `string.Format` semantics: `{index[,alignment][:format]}`.
pub fn composite(i: &mut Interpreter, format_text: &str, values: &[Value]) -> String {
    let mut out = String::with_capacity(format_text.len());
    let mut chars = format_text.chars().peekable();
    while let Some(c) = chars.next() {
        match c {
            '{' if chars.peek() == Some(&'{') => {
                chars.next();
                out.push('{');
            }
            '}' if chars.peek() == Some(&'}') => {
                chars.next();
                out.push('}');
            }
            '{' => {
                let mut spec = String::new();
                for inner in chars.by_ref() {
                    if inner == '}' {
                        break;
                    }
                    spec.push(inner);
                }
                let (head, fmt) = match spec.split_once(':') {
                    Some((h, f)) => (h, f),
                    None => (spec.as_str(), ""),
                };
                let (index, alignment) = match head.split_once(',') {
                    Some((ix, al)) => (ix.trim(), al.trim().parse::<i32>().unwrap_or(0)),
                    None => (head.trim(), 0),
                };
                let Ok(index) = index.parse::<usize>() else { continue };
                let value = values.get(index).cloned().unwrap_or(Value::Null);
                let text = format_value(i, &value, None, fmt);
                out.push_str(&align(&text, alignment));
            }
            other => out.push(other),
        }
    }
    out
}

pub fn align(text: &str, alignment: i32) -> String {
    let width = alignment.unsigned_abs() as usize;
    let len = text.encode_utf16().count();
    if len >= width {
        return text.to_string();
    }
    let padding = " ".repeat(width - len);
    if alignment > 0 { format!("{padding}{text}") } else { format!("{text}{padding}") }
}

// ── StringBuilder ────────────────────────────────────────────────────────────

fn sb_get(i: &mut Interpreter, this: Handle) -> String {
    match i.heap.with::<ClrObject, _>(this, |o| o.fields.first().cloned()).flatten() {
        Some(Value::Obj(h)) => i.string_value(h).unwrap_or_default(),
        _ => String::new(),
    }
}

fn sb_set(i: &mut Interpreter, this: Handle, text: &str) {
    let h = i.alloc_string(text);
    i.heap.with_mut::<ClrObject, _>(this, |o| {
        if o.fields.is_empty() {
            o.fields.push(Value::Obj(h));
        } else {
            o.fields[0] = Value::Obj(h);
        }
    });
}

fn sb_append(i: &mut Interpreter, a: &[Value], text: &str) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    crate::strings::builder_append(i, this, text);
    Ok(Some(Value::Obj(this)))
}

fn register_string_builder(interp: &mut Interpreter) {
    const SB: &str = "System.Text.StringBuilder";
    let key = |m: &str| k(format!("{SB}::{m}"));
    interp.register_native(key("Append(long)"), |i, a| {
        let v = arg_i64(i, a, 1)?;
        sb_append(i, a, &v.to_string())
    });
    interp.register_native(key("Append(bool)"), |i, a| {
        let v = arg_bool(i, a, 1)?;
        sb_append(i, a, if v { "True" } else { "False" })
    });
    interp.register_native(key("Append(double)"), |i, a| {
        let v = arg_f64(i, a, 1)?;
        sb_append(i, a, &crate::culture::plain(crate::support::format_double(v)))
    });
    interp.register_native(key("Append(float)"), |i, a| {
        let v = arg_f64(i, a, 1)?;
        sb_append(i, a, &crate::support::format_single(v as f32))
    });
    interp.register_native(key("Append(char,int)"), |i, a| {
        let c = char::from_u32(arg_i32(i, a, 1)? as u32).unwrap_or(' ');
        let n = arg_i32(i, a, 2)?.max(0) as usize;
        sb_append(i, a, &c.to_string().repeat(n))
    });
    interp.register_native(key("Append(string,int,int)"), |i, a| {
        let s = units(i, a, 1)?;
        let (at, len) = (arg_i32(i, a, 2)?.max(0) as usize, arg_i32(i, a, 3)?.max(0) as usize);
        if at + len > s.len() {
            return Err(out_range("count"));
        }
        let piece = String::from_utf16_lossy(&s[at..at + len]);
        sb_append(i, a, &piece)
    });
    interp.register_native(key("Append(char[])"), |i, a| {
        let chars: Vec<u16> = { let h__ = arg_handle(i, a, 1)?; array_values(i, h__) }.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect();
        sb_append(i, a, &String::from_utf16_lossy(&chars))
    });
    interp.register_native(key("Append(char[],int,int)"), |i, a| {
        let chars: Vec<u16> = { let h__ = arg_handle(i, a, 1)?; array_values(i, h__) }.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect();
        let (at, len) = (arg_i32(i, a, 2)?, arg_i32(i, a, 3)?);
        if at < 0 || len < 0 || at as usize + len as usize > chars.len() {
            return Err(out_range(if at < 0 { "startIndex" } else { "charCount" }));
        }
        sb_append(i, a, &String::from_utf16_lossy(&chars[at as usize..(at + len) as usize]))
    });
    for name in ["AppendFormat/2", "AppendFormat/3", "AppendFormat/4", "AppendFormat/5"] {
        interp.register_native(key(name), |i, a| {
            // A provider may come before the format.
            let first = arg(i, a, 1)?;
            let at = 1 + !matches!(first, Value::Obj(h) if i.string_value(h).is_some()) as usize;
            let format_text = format_argument(i, a, at)?;
            let mut values = own_arguments(i, a, at + 1)?;
            if values.len() == 1 {
                if let Value::Obj(h) = values[0] {
                    if i.heap.with::<ClrArray, _>(h, |_| ()).is_some() && i.string_value(h).is_none() {
                        values = array_values(i, h);
                    }
                }
                if let Some(spread) = values.first().cloned().and_then(|v| crate::spans::values(i, &v)) {
                    values = spread;
                }
            }
            let custom = if at == 2 { custom_format(i, &first, &format_text, &values)? } else { None };
            if let Some(text) = custom.and_then(|v| v.as_handle()).and_then(|h| i.string_value(h)) {
                return sb_append(i, a, &text);
            }
            let _culture = crate::culture::scope_of(i, &first);
            let text = composite(i, &format_text, &values);
            sb_append(i, a, &text)
        });
    }
    interp.register_native(key("AppendLine(object)"), |i, a| {
        let v = arg(i, a, 1)?;
        let text = display(i, &v) + NEWLINE;
        sb_append(i, a, &text)
    });
    interp.register_native(key("Insert(int,string)"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let at = arg_i32(i, a, 1)?.max(0) as usize;
        let add = arg_string_or_empty(i, a, 2)?;
        let mut s: Vec<u16> = sb_get(i, this).encode_utf16().collect();
        let at = at.min(s.len());
        s.splice(at..at, add.encode_utf16());
        sb_set(i, this, &String::from_utf16_lossy(&s));
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native(key("Insert/2"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let at = arg_i32(i, a, 1)?.max(0) as usize;
        let v = arg(i, a, 2)?;
        // The overload says what the value is: a `float` is kept as a double.
        let of = i.current_native_method().and_then(|m| {
            let info = i.loader.registry.method(m);
            let (assembly, sig) = (info.assembly, info.signature.params.get(1).cloned()?);
            i.loader.reflect_type_sig(assembly, &sig)
        });
        let add = crate::support::display_as(i, &v, of);
        let mut s: Vec<u16> = sb_get(i, this).encode_utf16().collect();
        let at = at.min(s.len());
        s.splice(at..at, add.encode_utf16());
        sb_set(i, this, &String::from_utf16_lossy(&s));
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native(key("Remove(int,int)"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (at, len) = (arg_i32(i, a, 1)?.max(0) as usize, arg_i32(i, a, 2)?.max(0) as usize);
        let mut s: Vec<u16> = sb_get(i, this).encode_utf16().collect();
        if at + len > s.len() {
            return Err(out_range("length"));
        }
        s.drain(at..at + len);
        sb_set(i, this, &String::from_utf16_lossy(&s));
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native(key("Replace(string,string)"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (from, to) = (arg_string(i, a, 1)?, arg_string_or_empty(i, a, 2)?);
        let s = sb_get(i, this).replace(&from, &to);
        sb_set(i, this, &s);
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native(key("Replace(char,char)"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (from, to) = (arg_i32(i, a, 1)? as u16, arg_i32(i, a, 2)? as u16);
        let s: Vec<u16> = sb_get(i, this).encode_utf16().map(|u| if u == from { to } else { u }).collect();
        sb_set(i, this, &String::from_utf16_lossy(&s));
        Ok(Some(Value::Obj(this)))
    });
    // `sb[i]` reads one unit in place; copying the builder per read made a
    // loop over it quadratic.
    interp.register_native(key("get_Chars(int)"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let at = arg_i32(i, a, 1)?;
        let text = i.heap.with::<ClrObject, _>(this, |o| o.fields.first().cloned()).flatten();
        let unit = match text {
            Some(Value::Obj(h)) if !h.is_null() && at >= 0 => i.heap.with::<ClrString, _>(h, |s| s.units.get(at as usize).copied()).flatten(),
            _ => None,
        };
        unit.map(|u| Some(Value::I32(u as i32))).ok_or_else(|| ExecutionError::index_out_of_range(at as i64, 0))
    });
    interp.register_native(key("set_Length(int)"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let len = arg_i32(i, a, 1)?.max(0) as usize;
        let mut s: Vec<u16> = sb_get(i, this).encode_utf16().collect();
        s.resize(len, 0);
        sb_set(i, this, &String::from_utf16_lossy(&s));
        Ok(None)
    });
    interp.register_native(key("ToString(int,int)"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (at, len) = (arg_i32(i, a, 1)?.max(0) as usize, arg_i32(i, a, 2)?.max(0) as usize);
        let s: Vec<u16> = sb_get(i, this).encode_utf16().collect();
        let end = (at + len).min(s.len());
        let text = String::from_utf16_lossy(&s[at.min(end)..end]);
        Ok(Some(string_value(i, &text)))
    });
}

// ── chars ────────────────────────────────────────────────────────────────────

fn register_chars(interp: &mut Interpreter) {
    let tests: [(&str, fn(char) -> bool); 9] = [
        ("IsLower", |c| c.is_lowercase()),
        ("IsUpper", |c| c.is_uppercase()),
        ("IsLetterOrDigit", |c| c.is_alphanumeric()),
        ("IsPunctuation", |c| c.is_ascii_punctuation() && !"$+<=>^`|~".contains(c)),
        ("IsSymbol", |c| "$+<=>^`|~".contains(c)),
        ("IsControl", |c| c.is_control()),
        ("IsSeparator", |c| c == ' ' || c == '\u{a0}'),
        ("IsAsciiDigit", |c| c.is_ascii_digit()),
        ("IsAsciiLetter", |c| c.is_ascii_alphabetic()),
    ];
    for (name, test) in tests {
        let f: rustclr_core::NativeFn = match name {
            "IsLower" => |i, a| char_test(i, a, |c| c.is_lowercase()),
            "IsUpper" => |i, a| char_test(i, a, |c| c.is_uppercase()),
            "IsLetterOrDigit" => |i, a| char_test(i, a, |c| c.is_alphanumeric()),
            "IsPunctuation" => |i, a| char_test(i, a, |c| c.is_ascii_punctuation() && !"$+<=>^`|~".contains(c)),
            "IsSymbol" => |i, a| char_test(i, a, |c| "$+<=>^`|~".contains(c)),
            "IsControl" => |i, a| char_test(i, a, |c| c.is_control()),
            "IsSeparator" => |i, a| char_test(i, a, |c| c == ' ' || c == '\u{a0}'),
            "IsAsciiDigit" => |i, a| char_test(i, a, |c| c.is_ascii_digit()),
            _ => |i, a| char_test(i, a, |c| c.is_ascii_alphabetic()),
        };
        let _ = test;
        interp.register_native(k(format!("System.Char::{name}(char)")), f);
    }
    interp.register_native("System.Char::IsAsciiHexDigit(char)", |i, a| char_test(i, a, |c| c.is_ascii_hexdigit()));
    interp.register_native("System.Char::IsAsciiHexDigitLower(char)", |i, a| char_test(i, a, |c| c.is_ascii_digit() || ('a'..='f').contains(&c)));
    interp.register_native("System.Char::IsAsciiHexDigitUpper(char)", |i, a| char_test(i, a, |c| c.is_ascii_digit() || ('A'..='F').contains(&c)));
    interp.register_native("System.Char::IsAsciiLetterOrDigit(char)", |i, a| char_test(i, a, |c| c.is_ascii_alphanumeric()));
    interp.register_native("System.Span`1::ToString()", crate::spans::span_to_string);
    interp.register_native("System.ReadOnlySpan`1::ToString()", crate::spans::span_to_string);
    interp.register_native("System.Uri::IsHexDigit(char)", |i, a| char_test(i, a, |c| c.is_ascii_hexdigit()));
    interp.register_native("System.Char::GetNumericValue(char)", |i, a| {
        let c = char::from_u32(arg_i32(i, a, 0)? as u32).unwrap_or('\0');
        Ok(Some(Value::F(c.to_digit(10).map(|d| d as f64).unwrap_or(-1.0))))
    });
    interp.register_native("System.Char::IsLetter(string,int)", |i, a| {
        let s = units(i, a, 0)?;
        let at = arg_i32(i, a, 1)?.max(0) as usize;
        Ok(Some(Value::I32(s.get(at).and_then(|u| char::from_u32(*u as u32)).map(|c| c.is_alphabetic()).unwrap_or(false) as i32)))
    });
}

fn char_test(i: &mut Interpreter, a: &[Value], test: fn(char) -> bool) -> ExecResult<Option<Value>> {
    let c = char::from_u32(arg_i32(i, a, 0)? as u32).unwrap_or('\0');
    Ok(Some(Value::I32(test(c) as i32)))
}

/// `Lazy<T>` without the C# one of RustBCL.Core.
#[cfg(not(managed_core))]
fn register_lazy(interp: &mut Interpreter) {
    // Lazy<T>: (factory, value, created).
    for name in ["System.Lazy`1::.ctor/1", "System.Lazy`1::.ctor/2"] {
        interp.register_native(name, |i, a| {
            let this = receiver(i, a)?;
            let factory = arg(i, a, 1)?;
            // Lazy(T value) is not a constructor .NET has; a non-delegate
            // argument is a `bool isThreadSafe` and the factory is absent.
            let is_delegate = matches!(&factory, Value::Obj(h) if i.heap.with::<ClrDelegate, _>(*h, |_| ()).is_some());
            set_field(i, this, 0, if is_delegate { factory } else { Value::Null });
            set_field(i, this, 2, Value::I32(0));
            Ok(None)
        });
    }
    interp.register_native("System.Lazy`1::get_Value()", |i, a| {
        let this = receiver(i, a)?;
        if field(i, this, 2).is_truthy() {
            return Ok(Some(field(i, this, 1)));
        }
        let factory = field(i, this, 0);
        let value = if factory.is_null() {
            match type_arg(i, 0) {
                Some(t) => {
                    let instance = i.alloc_object(t);
                    Value::Obj(instance)
                }
                None => Value::Null,
            }
        } else {
            crate::linq::call(i, &factory, &[])?
        };
        set_field(i, this, 1, value.clone());
        set_field(i, this, 2, Value::I32(1));
        Ok(Some(value))
    });
    interp.register_native("System.Lazy`1::get_IsValueCreated()", |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(Value::I32(field(i, this, 2).is_truthy() as i32)))
    });
}

// ── enums ────────────────────────────────────────────────────────────────────

/// Names of the framework enums RustBCL defines natively.
fn native_enum_names(type_name: &str) -> Option<&'static [&'static str]> {
    Some(match type_name {
        "System.StringSplitOptions" => &["None", "RemoveEmptyEntries", "TrimEntries"],
        "System.DayOfWeek" => &format::DAYS,
        "System.StringComparison" => &[
            "CurrentCulture", "CurrentCultureIgnoreCase", "InvariantCulture", "InvariantCultureIgnoreCase",
            "Ordinal", "OrdinalIgnoreCase",
        ],
        "System.MidpointRounding" => &["ToEven", "AwayFromZero", "ToZero", "ToNegativeInfinity", "ToPositiveInfinity"],
        "System.DateTimeKind" => &["Unspecified", "Utc", "Local"],
        "System.Threading.Tasks.TaskStatus" => &[
            "Created", "WaitingForActivation", "WaitingToRun", "Running",
            "WaitingForChildrenToComplete", "RanToCompletion", "Canceled", "Faulted",
        ],
        _ => return None,
    })
}

/// The ones whose members are not counted from zero.
fn native_flag_names(type_name: &str) -> Option<&'static [(&'static str, i64)]> {
    Some(match type_name {
        "System.Globalization.NumberStyles" => &[
            ("None", 0), ("AllowLeadingWhite", 1), ("AllowTrailingWhite", 2), ("AllowLeadingSign", 4), ("Integer", 7), ("AllowTrailingSign", 8),
            ("AllowParentheses", 16), ("AllowDecimalPoint", 32), ("AllowThousands", 64), ("Number", 111), ("AllowExponent", 128), ("Float", 167),
            ("AllowCurrencySymbol", 256), ("Currency", 383), ("Any", 511), ("AllowHexSpecifier", 512), ("HexNumber", 515), ("AllowBinarySpecifier", 1024), ("BinaryNumber", 1027), ("HexFloat", 679),
        ],
        "System.Text.RegularExpressions.RegexOptions" => &[
            ("None", 0), ("IgnoreCase", 1), ("Multiline", 2), ("ExplicitCapture", 4), ("Compiled", 8), ("Singleline", 16),
            ("IgnorePatternWhitespace", 32), ("RightToLeft", 64), ("ECMAScript", 256), ("CultureInvariant", 512), ("NonBacktracking", 1024),
        ],
        "System.Globalization.DateTimeStyles" => &[
            ("None", 0), ("AllowLeadingWhite", 1), ("AllowTrailingWhite", 2), ("AllowInnerWhite", 4), ("AllowWhiteSpaces", 7), ("NoCurrentDateDefault", 8),
            ("AdjustToUniversal", 16), ("AssumeLocal", 32), ("AssumeUniversal", 64), ("RoundtripKind", 128),
        ],
        _ => return None,
    })
}

/// (name, value) for every member of an enum type, in declaration order.
pub fn enum_members(interp: &Interpreter, ty: TypeId) -> Vec<(String, i64)> {
    let name = interp.loader.registry.ty(ty).full_name();
    if let Some(names) = native_enum_names(&name) {
        return names.iter().enumerate().map(|(n, s)| (s.to_string(), n as i64)).collect();
    }
    if let Some(names) = native_flag_names(&name) {
        return names.iter().map(|(s, n)| (s.to_string(), *n)).collect();
    }
    let mut out = Vec::new();
    for f in interp.loader.registry.ty(ty).static_fields.clone() {
        let field = interp.loader.registry.field(f);
        if !field.is_literal {
            continue;
        }
        if let Some(v) = field.constant.as_ref().and_then(|c| c.as_i64()) {
            out.push((field.name.clone(), v));
        }
    }
    out
}

/// What `ToString()` on an enum value prints: its name, a `[Flags]`
/// combination joined with `, `, or the number when nothing matches.
pub fn enum_name(interp: &Interpreter, ty: TypeId, value: i64) -> String {
    let info = interp.loader.registry.ty(ty);
    // The framework's own have no attributes here.
    let flags = match interp.loader.assembly_opt(info.assembly).filter(|a| !a.type_by_row.is_empty()) {
        Some(a) => a.flags_enums.contains_key(&info.token.row()),
        None => info.name == "StringSplitOptions" || native_flag_names(&info.full_name()).is_some(),
    };
    named_enum(interp, ty, value, flags)
}

fn named_enum(interp: &Interpreter, ty: TypeId, value: i64, flags: bool) -> String {
    let mut members = enum_members(interp, ty);
    if let Some((name, _)) = members.iter().find(|(_, v)| *v == value) {
        return name.clone();
    }
    // A combination: every bit covered by a named member, the larger first.
    if flags && value != 0 {
        members.sort_by_key(|(_, v)| core::cmp::Reverse(*v as u64));
        let mut remaining = value;
        let mut names = Vec::new();
        for (name, v) in members {
            if v != 0 && remaining & v == v {
                names.push(name);
                remaining &= !v;
            }
        }
        if remaining == 0 && !names.is_empty() {
            names.reverse();
            return names.join(", ");
        }
    }
    enum_number(interp, ty, value)
}

fn enum_number(interp: &Interpreter, ty: TypeId, value: i64) -> String {
    match crate::runtime::enum_underlying(interp, ty) {
        Some(Primitive::UInt64) => (value as u64).to_string(),
        Some(Primitive::UInt32) => (value as u32).to_string(),
        _ => value.to_string(),
    }
}

/// `ToString(format)` on an enum value; none if there is no such format.
pub(crate) fn enum_text(interp: &Interpreter, ty: TypeId, value: i64, spec: &str) -> Option<String> {
    Some(match spec {
        "" | "G" | "g" => enum_name(interp, ty, value),
        "F" | "f" => named_enum(interp, ty, value, true),
        "D" | "d" => enum_number(interp, ty, value),
        "X" | "x" => {
            let (digits, bits) = match crate::runtime::enum_underlying(interp, ty) {
                Some(Primitive::Byte | Primitive::SByte) => (2, value as u8 as u64),
                Some(Primitive::Int16 | Primitive::UInt16) => (4, value as u16 as u64),
                Some(Primitive::Int64 | Primitive::UInt64) => (16, value as u64),
                _ => (8, value as u32 as u64),
            };
            format!("{bits:0digits$X}")
        }
        _ => return None,
    })
}

enum NoEnum {
    Missing,
    Empty,
    Overflow,
}

/// The number `text` names: member names with commas between them, or one
/// number, which the enum's own type has to hold.
fn parse_enum(interp: &Interpreter, ty: TypeId, text: &str, ignore_case: bool) -> Result<i64, NoEnum> {
    let text = text.trim();
    if text.is_empty() {
        return Err(NoEnum::Empty);
    }
    let digits = text.strip_prefix(['-', '+']).unwrap_or(text);
    if !digits.is_empty() && digits.bytes().all(|b| b.is_ascii_digit()) {
        let under = crate::runtime::enum_underlying(interp, ty).unwrap_or(Primitive::Int32);
        let (low, high): (i128, i128) = match under {
            Primitive::SByte => (i8::MIN as i128, i8::MAX as i128),
            Primitive::Byte => (0, u8::MAX as i128),
            Primitive::Int16 => (i16::MIN as i128, i16::MAX as i128),
            Primitive::UInt16 | Primitive::Char => (0, u16::MAX as i128),
            Primitive::UInt32 => (0, u32::MAX as i128),
            Primitive::Int64 => (i64::MIN as i128, i64::MAX as i128),
            Primitive::UInt64 => (0, u64::MAX as i128),
            _ => (i32::MIN as i128, i32::MAX as i128),
        };
        let n = text.trim_start_matches('+').parse::<i128>().map_err(|_| NoEnum::Overflow)?;
        return if (low..=high).contains(&n) { Ok(n as i64) } else { Err(NoEnum::Overflow) };
    }
    let members = enum_members(interp, ty);
    let mut total = 0i64;
    for part in text.split(',') {
        let part = part.trim();
        let found = members.iter().find(|(name, _)| if ignore_case { name.eq_ignore_ascii_case(part) } else { name == part });
        total |= found.ok_or(NoEnum::Missing)?.1;
    }
    Ok(total)
}

/// [`parse_enum`] where .NET throws.
fn parsed_enum(interp: &Interpreter, ty: TypeId, text: &str, ignore_case: bool) -> ExecResult<i64> {
    parse_enum(interp, ty, text, ignore_case).map_err(|e| match e {
        NoEnum::Missing => argument(&format!("Requested value '{text}' was not found.")),
        NoEnum::Empty => argument("Must specify valid information for parsing in the string. (Parameter 'value')"),
        NoEnum::Overflow => {
            let under = crate::runtime::enum_underlying(interp, ty).unwrap_or(Primitive::Int32);
            let name = match under {
                Primitive::SByte => "a signed byte",
                Primitive::Byte => "an unsigned byte",
                Primitive::Int16 => "an Int16",
                Primitive::UInt16 => "a UInt16",
                Primitive::UInt32 => "a UInt32",
                Primitive::Int64 => "an Int64",
                Primitive::UInt64 => "a UInt64",
                _ => "an Int32",
            };
            ExecutionError::exception(ClrExceptionKind::Overflow, format!("Value was either too large or too small for {name}."))
        }
    })
}

/// What an enum is read from, a string or a `ReadOnlySpan<char>`.
fn enum_source(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Option<String>> {
    let v = arg(i, a, n)?;
    let Some(h) = v.as_handle().filter(|h| !h.is_null()) else { return Ok(None) };
    match i.string_value(h) {
        Some(text) => Ok(Some(text)),
        None => crate::compiler::span_text(i, a, n).map(Some),
    }
}

fn enum_text_or_throw(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<String> {
    enum_source(i, a, n)?.ok_or_else(|| ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'value')"))
}

fn enum_value(interp: &Interpreter, ty: TypeId, v: i64) -> Value {
    let underlying = crate::runtime::enum_underlying(interp, ty);
    match underlying {
        Some(Primitive::Int64) | Some(Primitive::UInt64) => Value::I64(v),
        _ => Value::I32(v as i32),
    }
}

fn register_enums(interp: &mut Interpreter) {
    // Parse<T>(text), Parse<T>(text, bool ignoreCase), Parse(Type, text) and
    // Parse(Type, text, bool); the text is a string or a span.
    for name in ["Parse(string)", "Parse/1", "Parse/2", "Parse/3"] {
        interp.register_native(k(format!("System.Enum::{name}")), |i, a| {
            // Told apart by the first argument being a type object.
            let given = arg(i, a, 0)?.as_handle().and_then(|h| i.type_from_object(h));
            let at = given.is_some() as usize;
            let ty = match given {
                Some(ty) => ty,
                None if a.len() == 3 => return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'enumType')")),
                None => type_arg(i, 0).ok_or_else(|| argument("Enum.Parse needs a type."))?,
            };
            if i.loader.registry.ty(ty).kind != rustclr_core::types::TypeKind::Enum {
                return Err(argument("Type provided must be an Enum. (Parameter 'enumType')"));
            }
            let text = enum_text_or_throw(i, a, at)?;
            let ignore = a.len() > at + 1 && arg_bool(i, a, at + 1)?;
            let v = parsed_enum(i, ty, &text, ignore)?;
            let value = enum_value(i, ty, v);
            Ok(Some(if given.is_some() { Value::Obj(i.box_value(ty, value)) } else { value }))
        });
    }
    // TryParse<T>(text, out T), TryParse<T>(text, bool, out T),
    // TryParse(Type, text, out object) and TryParse(Type, text, bool, out object).
    for name in ["TryParse/2", "TryParse/3", "TryParse/4"] {
        interp.register_native(k(format!("System.Enum::{name}")), |i, a| {
            let given = arg(i, a, 0)?.as_handle().and_then(|h| i.type_from_object(h));
            let at = given.is_some() as usize;
            let Some(ty) = given.or_else(|| type_arg(i, 0)) else { return Ok(Some(Value::I32(0))) };
            let text = enum_source(i, a, at)?.unwrap_or_default();
            let last = a.len() - 1;
            let ignore = last > at + 1 && arg_bool(i, a, at + 1)?;
            let parsed = parse_enum(i, ty, &text, ignore).ok();
            let value = enum_value(i, ty, parsed.unwrap_or(0));
            let value = match (given, parsed) {
                (Some(_), None) => Value::Null,
                (Some(_), Some(_)) => Value::Obj(i.box_value(ty, value)),
                (None, _) => value,
            };
            store_out(i, a, last, value)?;
            Ok(Some(Value::I32(parsed.is_some() as i32)))
        });
    }
    for name in ["System.Enum::GetUnderlyingType/1", "System.Type::GetEnumUnderlyingType()"] {
        interp.register_native(name, |i, a| {
            let ty = type_arg_of(i, a, 0)?;
            let name = crate::runtime::enum_underlying(i, ty).unwrap_or(Primitive::Int32).full_name();
            let id = i.loader.registry.find_type_by_name(name).unwrap_or(ty);
            let handle = i.type_object(id);
            Ok(Some(Value::Obj(handle)))
        });
    }
    // GetValues<T>() and GetValues(Type); GetNames likewise.
    for name in ["GetValues()", "GetValues/1", "GetNames()", "GetNames/1"] {
        interp.register_native(k(format!("System.Enum::{name}")), |i, a| {
            let ty = if a.is_empty() { type_arg(i, 0) } else { { let h__ = arg_handle(i, a, 0)?; i.type_from_object(h__) } };
            let ty = ty.ok_or_else(|| argument("enumType"))?;
            let names_only = i
                .current_native_method()
                .map(|m| i.loader.registry.method(m).name == "GetNames")
                .unwrap_or(false);
            let members = enum_members(i, ty);
            if names_only {
                let names: Vec<String> = members.into_iter().map(|(n, _)| n).collect();
                return Ok(Some(Value::Obj(string_array(i, &names))));
            }
            let array = i.alloc_array(ty, members.len());
            for (n, (_, v)) in members.iter().enumerate() {
                let value = enum_value(i, ty, *v);
                i.heap.with_mut::<ClrArray, _>(array, |arr| {
                    arr.storage.set(n, &value);
                });
            }
            Ok(Some(Value::Obj(array)))
        });
    }
    interp.register_native("System.Enum::IsDefined/1", |i, a| {
        let ty = type_arg(i, 0).ok_or_else(|| argument("enumType"))?;
        let v = arg_i64(i, a, 0)?;
        Ok(Some(Value::I32(enum_members(i, ty).iter().any(|(_, m)| *m == v) as i32)))
    });
    interp.register_native("System.Enum::IsDefined/2", |i, a| {
        let ty = { let h__ = arg_handle(i, a, 0)?; i.type_from_object(h__) }.ok_or_else(|| argument("enumType"))?;
        let v = { let v__ = arg(i, a, 1)?; unbox_value(i, &v__) };
        let defined = match v {
            Value::Obj(h) => {
                let name = i.string_value(h).unwrap_or_default();
                enum_members(i, ty).iter().any(|(n, _)| *n == name)
            }
            other => {
                let n = other.as_i64().unwrap_or(-1);
                enum_members(i, ty).iter().any(|(_, m)| *m == n)
            }
        };
        Ok(Some(Value::I32(defined as i32)))
    });
    interp.register_native("System.Enum::GetName/1", |i, a| {
        let ty = type_arg(i, 0).ok_or_else(|| argument("enumType"))?;
        let v = arg_i64(i, a, 0)?;
        let name = enum_members(i, ty).into_iter().find(|(_, m)| *m == v).map(|(n, _)| n);
        Ok(Some(match name {
            Some(n) => string_value(i, &n),
            None => Value::Null,
        }))
    });
    // Enums order by their underlying value; null sorts first.
    interp.register_native("System.Enum::CompareTo/1", |i, a| {
        let this = { let v__ = arg(i, a, 0)?; unbox_value(i, &v__) }.as_i64().unwrap_or(0);
        let other = { let v__ = arg(i, a, 1)?; unbox_value(i, &v__) };
        Ok(Some(Value::I32(match other {
            Value::Null => 1,
            v => this.cmp(&v.as_i64().unwrap_or(0)) as i32,
        })))
    });
    interp.register_native("System.Enum::HasFlag/1", |i, a| {
        let this = { let v__ = arg(i, a, 0)?; unbox_value(i, &v__) }.as_i64().unwrap_or(0);
        let flag = { let v__ = arg(i, a, 1)?; unbox_value(i, &v__) }.as_i64().unwrap_or(0);
        Ok(Some(Value::I32((this & flag == flag) as i32)))
    });
}

// ── List<T> ──────────────────────────────────────────────────────────────────

fn list_values(i: &mut Interpreter, this: Handle) -> Vec<Value> {
    let items = list_items(i, this);
    elements(i, items)
}

fn list_replace(i: &mut Interpreter, this: Handle, values: Vec<Value>) {
    let items = crate::collections::ensure_list(i, this);
    with_values(i, items, |v| *v = values);
}

fn predicate(i: &mut Interpreter, delegate: &Value, item: &Value) -> ExecResult<bool> {
    Ok(crate::linq::call(i, delegate, &[item.clone()])?.is_truthy())
}

/// `default(T)` for the running generic method's `index`th argument.
pub(crate) fn default_of_arg(i: &mut Interpreter, index: usize) -> Value {
    // `generic_args` says `ValueTuple<,>` where the call said `(int, string)`.
    match i.method_arguments().get(index).copied().or_else(|| type_arg(i, index)) {
        Some(t) => i.zero_of(t),
        None => Value::Null,
    }
}

/// `default(T)` for a type argument of `this`, an object of a framework generic.
pub(crate) fn default_in(i: &mut Interpreter, this: Handle, index: usize) -> Value {
    match i.told_argument(this, index) {
        Some(t) => i.zero_of(t),
        None => default_of_arg(i, index),
    }
}

fn register_lists(interp: &mut Interpreter) {
    const L: &str = "System.Collections.Generic.List`1";
    let key = |m: &str| k(format!("{L}::{m}"));
    interp.register_native(key("Find/1"), |i, a| {
        let this = receiver(i, a)?;
        let pred = arg(i, a, 1)?;
        for v in list_values(i, this) {
            if predicate(i, &pred, &v)? {
                return Ok(Some(v));
            }
        }
        Ok(Some(default_in(i, this, 0)))
    });
    interp.register_native(key("FindLast/1"), |i, a| {
        let this = receiver(i, a)?;
        let pred = arg(i, a, 1)?;
        for v in list_values(i, this).into_iter().rev() {
            if predicate(i, &pred, &v)? {
                return Ok(Some(v));
            }
        }
        Ok(Some(default_in(i, this, 0)))
    });
    interp.register_native(key("FindIndex/1"), |i, a| {
        let this = receiver(i, a)?;
        let pred = arg(i, a, 1)?;
        for (n, v) in list_values(i, this).into_iter().enumerate() {
            if predicate(i, &pred, &v)? {
                return Ok(Some(Value::I32(n as i32)));
            }
        }
        Ok(Some(Value::I32(-1)))
    });
    interp.register_native(key("FindLastIndex/1"), |i, a| {
        let this = receiver(i, a)?;
        let pred = arg(i, a, 1)?;
        let values = list_values(i, this);
        for n in (0..values.len()).rev() {
            if predicate(i, &pred, &values[n])? {
                return Ok(Some(Value::I32(n as i32)));
            }
        }
        Ok(Some(Value::I32(-1)))
    });
    interp.register_native(key("FindAll/1"), |i, a| {
        let this = receiver(i, a)?;
        let pred = arg(i, a, 1)?;
        let mut kept = Vec::new();
        for v in list_values(i, this) {
            if predicate(i, &pred, &v)? {
                kept.push(v);
            }
        }
        Ok(Some(new_list(i, kept)))
    });
    interp.register_native(key("TrueForAll/1"), |i, a| {
        let this = receiver(i, a)?;
        let pred = arg(i, a, 1)?;
        for v in list_values(i, this) {
            if !predicate(i, &pred, &v)? {
                return Ok(Some(Value::I32(0)));
            }
        }
        Ok(Some(Value::I32(1)))
    });
    interp.register_native(key("RemoveAll/1"), |i, a| {
        let this = receiver(i, a)?;
        let pred = arg(i, a, 1)?;
        let values = list_values(i, this);
        let before = values.len();
        let mut kept = Vec::with_capacity(before);
        for v in values {
            if !predicate(i, &pred, &v)? {
                kept.push(v);
            }
        }
        let removed = before - kept.len();
        list_replace(i, this, kept);
        Ok(Some(Value::I32(removed as i32)))
    });
    interp.register_native(key("ForEach/1"), |i, a| {
        let this = receiver(i, a)?;
        let action = arg(i, a, 1)?;
        let items = list_values(i, this);
        let count = items.len();
        for v in items {
            crate::linq::call(i, &action, &[v])?;
            if list_values(i, this).len() != count {
                return Err(crate::collections::modified());
            }
        }
        Ok(None)
    });
    interp.register_native(key("ConvertAll/1"), |i, a| {
        let this = receiver(i, a)?;
        let converter = arg(i, a, 1)?;
        let mut out = Vec::new();
        for v in list_values(i, this) {
            out.push(crate::linq::call(i, &converter, &[v])?);
        }
        Ok(Some(new_list(i, out)))
    });
    interp.register_native(key("GetRange(int,int)"), |i, a| {
        let this = receiver(i, a)?;
        let (at, count) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
        let values = list_values(i, this);
        if at < 0 || count < 0 || (at + count) as usize > values.len() {
            return Err(argument("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection."));
        }
        Ok(Some(new_list(i, values[at as usize..(at + count) as usize].to_vec())))
    });
    interp.register_native(key("RemoveRange(int,int)"), |i, a| {
        let this = receiver(i, a)?;
        let (at, count) = (arg_i32(i, a, 1)?.max(0) as usize, arg_i32(i, a, 2)?.max(0) as usize);
        let mut values = list_values(i, this);
        if at + count > values.len() {
            return Err(argument("Offset and length were out of bounds."));
        }
        values.drain(at..at + count);
        list_replace(i, this, values);
        Ok(None)
    });
    interp.register_native(key("InsertRange/2"), |i, a| {
        let this = receiver(i, a)?;
        let at = arg_i32(i, a, 1)?.max(0) as usize;
        let source = arg(i, a, 2)?;
        let added = sequence_values(i, &source)?;
        let mut values = list_values(i, this);
        let at = at.min(values.len());
        values.splice(at..at, added);
        list_replace(i, this, values);
        Ok(None)
    });
    interp.register_native(key("LastIndexOf(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let item = arg(i, a, 1)?;
        let values = list_values(i, this);
        Ok(Some(Value::I32(crate::equality::last_position(i, &values, &item)?.map(|p| p as i32).unwrap_or(-1))))
    });
    interp.register_native(key("Exists/1"), |i, a| {
        let this = receiver(i, a)?;
        let pred = arg(i, a, 1)?;
        for v in list_values(i, this) {
            if predicate(i, &pred, &v)? {
                return Ok(Some(Value::I32(1)));
            }
        }
        Ok(Some(Value::I32(0)))
    });
    interp.register_native(key("AsReadOnly()"), |i, a| {
        let list = receiver(i, a)?;
        let Some(open) = i.loader.registry.find_type_by_name("System.Collections.ObjectModel.ReadOnlyCollection`1") else {
            return Ok(Some(Value::Obj(list)));
        };
        crate::collections::ensure_list(i, list);
        let view = i.alloc_object(open);
        if let Some(of) = i.told_type_of(list) {
            let of = i.loader.registry.ty(of).generic_args.clone();
            let shown = i.loader.construct_generic(open, &of);
            i.show_as(view, shown);
        }
        crate::collections::read_only_view(i, view, &Value::Obj(list))?;
        Ok(Some(Value::Obj(view)))
    });
    interp.register_native(key("get_Capacity()"), |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(Value::I32(list_values(i, this).len() as i32)))
    });
    interp.register_native(key("set_Capacity(int)"), |_, _| Ok(None));
    interp.register_native(key("EnsureCapacity(int)"), |i, a| Ok(Some(Value::I32(arg_i32(i, a, 1)?))));
    interp.register_native(key("TrimExcess()"), |_, _| Ok(None));
    let _ = (LIST_ITEMS, field, set_field);
}

// ── arrays ───────────────────────────────────────────────────────────────────

pub(crate) fn array_handle(i: &mut Interpreter, a: &[Value], index: usize) -> ExecResult<Handle> {
    let h = arg_handle(i, a, index)?;
    if h.is_null() {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'array')"));
    }
    Ok(h)
}

pub(crate) fn is_array(i: &Interpreter, v: &Value) -> bool {
    v.as_handle().filter(|h| !h.is_null()).is_some_and(|h| i.heap.with::<ClrArray, _>(h, |_| ()).is_some())
}

/// Sorts `keys[start..start+len]` (stable), moving `items` the same way when given:
/// `Array.Sort(keys, items)`, `Array.Sort(keys, items, comparer)` and
/// `Array.Sort(array, index, length)`.
pub(crate) fn sort_keys_items(
    i: &mut Interpreter,
    keys: Handle,
    items: Option<Handle>,
    comparer: Option<Value>,
    start: usize,
    len: usize,
) -> ExecResult<Option<Value>> {
    let key_values = elements(i, keys);
    let item_values = items.map(|h| elements(i, h));
    if let Some(iv) = &item_values {
        if iv.len() < start + len {
            return Err(ExecutionError::exception(
                ClrExceptionKind::Argument,
                "The keys and items arrays have different lengths.",
            ));
        }
    }
    let mut compare: Box<dyn FnMut(&mut Interpreter, &Value, &Value) -> ExecResult<core::cmp::Ordering>> = match comparer {
        Some(c) => crate::collections::comparison_from(i, c)?,
        None => Box::new(|i: &mut Interpreter, x: &Value, y: &Value| {
            Ok(match crate::collections::compare_values(i, x, y)? {
                n if n < 0 => core::cmp::Ordering::Less,
                0 => core::cmp::Ordering::Equal,
                _ => core::cmp::Ordering::Greater,
            })
        }),
    };
    // Sort positions by their keys, then lay both arrays out in that order.
    let order: Vec<Value> = (start..start + len).map(|p| Value::I32(p as i32)).collect();
    let sorted = crate::collections::merge_sort_by(i, order, &mut |i, x, y| {
        let (px, py) = (x.as_i32().unwrap_or(0) as usize, y.as_i32().unwrap_or(0) as usize);
        compare(i, &key_values[px], &key_values[py])
    })?;
    let positions: Vec<usize> = sorted.iter().map(|v| v.as_i32().unwrap_or(0) as usize).collect();
    let mut new_keys = key_values.clone();
    for (n, p) in positions.iter().enumerate() {
        new_keys[start + n] = key_values[*p].clone();
    }
    write_array(i, keys, &new_keys);
    if let (Some(h), Some(iv)) = (items, item_values) {
        let mut new_items = iv.clone();
        for (n, p) in positions.iter().enumerate() {
            new_items[start + n] = iv[*p].clone();
        }
        write_array(i, h, &new_items);
    }
    Ok(None)
}

pub(crate) fn write_array(i: &mut Interpreter, array: Handle, values: &[Value]) {
    i.heap.with_mut::<ClrArray, _>(array, |arr| {
        for (n, v) in values.iter().enumerate() {
            arr.storage.set(n, v);
        }
    });
}

/// The type a `System.Type` argument describes.
fn type_arg_of(i: &mut Interpreter, a: &[Value], index: usize) -> ExecResult<TypeId> {
    let h = arg_handle(i, a, index)?;
    i.type_from_object(h)
        .ok_or_else(|| ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'type')"))
}

/// The reflection surface serializers build values through: arrays and enums
/// made from a `System.Type`, and `Nullable.GetUnderlyingType`.
fn register_reflective_values(interp: &mut Interpreter) {
    interp.register_native("System.Array::CreateInstance/2", |i, a| {
        let element = type_arg_of(i, a, 0)?;
        // `CreateInstance(type, params int[] lengths)`.
        if let Some(h) = arg(i, a, 1)?.as_handle() {
            let lengths: Vec<i32> = array_values(i, h).iter().map(|v| v.as_i32().unwrap_or(-1)).collect();
            if lengths.is_empty() {
                return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Must provide at least one rank."));
            }
            if let Some(n) = lengths.iter().position(|n| *n < 0) {
                return Err(out_range(&format!("Non-negative number required. (Parameter 'lengths[{n}]')")));
            }
            return Ok(Some(Value::Obj(i.alloc_grid(element, lengths.iter().map(|n| *n as u32).collect()))));
        }
        let length = arg_i32(i, a, 1)?;
        if length < 0 {
            return Err(out_range("Non-negative number required. (Parameter 'length')"));
        }
        let array = i.alloc_array(element, length as usize);
        Ok(Some(Value::Obj(array)))
    });
    interp.register_native("System.Array::SetValue(object,int)", |i, a| {
        let array = array_handle(i, a, 0)?;
        let value = arg(i, a, 1)?;
        let element = i.heap.with::<ClrArray, _>(array, |x| x.element_type);
        // A slot of an `object[]` keeps the box.
        let value = if element.is_some_and(|t| i.loader.registry.ty(t).kind.is_value_like()) { unbox_value(i, &value) } else { value };
        let index = arg_i32(i, a, 2)?;
        let len = i.heap.with::<ClrArray, _>(array, |x| x.len()).unwrap_or(0);
        if index < 0 || index as usize >= len {
            return Err(ExecutionError::index_out_of_range(index as i64, len));
        }
        i.heap.with_mut::<ClrArray, _>(array, |x| x.storage.set(index as usize, &value));
        Ok(None)
    });
    interp.register_native("System.Array::GetValue(int)", |i, a| {
        let array = array_handle(i, a, 0)?;
        let index = arg_i32(i, a, 1)?;
        let found = i.heap.with::<ClrArray, _>(array, |x| (x.storage.get(index.max(0) as usize), x.element_type));
        let Some((Some(value), element)) = found.filter(|_| index >= 0) else {
            let length = i.heap.with::<ClrArray, _>(array, |x| x.storage.len()).unwrap_or(0);
            return Err(ExecutionError::index_out_of_range(index as i64, length));
        };
        Ok(Some(crate::collections::box_for_object(i, value, Some(element))))
    });
    interp.register_native("System.Enum::ToObject/2", |i, a| {
        let enum_type = type_arg_of(i, a, 0)?;
        let raw = { let v = arg(i, a, 1)?; unbox_value(i, &v) };
        let number = raw.as_i64().or_else(|| raw.as_i32().map(i64::from)).unwrap_or(0);
        let value = enum_value(i, enum_type, number);
        let boxed = i.box_value(enum_type, value);
        Ok(Some(Value::Obj(boxed)))
    });
    interp.register_native("System.Nullable::GetUnderlyingType/1", |i, a| {
        let ty = type_arg_of(i, a, 0)?;
        let info = i.loader.registry.ty(ty);
        let definition = info.generic_definition.map(|d| i.loader.registry.ty(d).full_name());
        match (definition.as_deref(), info.generic_args.first().copied()) {
            (Some("System.Nullable`1"), Some(inner)) => {
                let handle = i.type_object(inner);
                Ok(Some(Value::Obj(handle)))
            }
            _ => Ok(Some(Value::Null)),
        }
    });
}

fn register_arrays(interp: &mut Interpreter) {
    register_reflective_values(interp);
    // Array.Sort(T[]), Array.Sort(T[], Comparison<T>), Array.Sort(T[], IComparer<T>).
    for name in ["Sort/1", "Sort(int[])", "Sort(double[])", "Sort(string[])"] {
        interp.register_native(k(format!("System.Array::{name}")), |i, a| {
            let array = array_handle(i, a, 0)?;
            let values = elements(i, array);
            let sorted = crate::collections::merge_sort_by(i, values, &mut |i, x, y| {
                Ok(match crate::collections::compare_values(i, x, y)? {
                    n if n < 0 => core::cmp::Ordering::Less,
                    0 => core::cmp::Ordering::Equal,
                    _ => core::cmp::Ordering::Greater,
                })
            })?;
            write_array(i, array, &sorted);
            Ok(None)
        });
    }
    // Natives bind by arity, so Sort/2 is both Sort(T[], comparer) and
    // Sort(TKey[] keys, TValue[] items); the second argument tells them apart.
    interp.register_native("System.Array::Sort/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let second = arg(i, a, 1)?;
        if is_array(i, &second) {
            let items = second.as_handle().expect("checked");
            let n = elements(i, array).len();
            return sort_keys_items(i, array, Some(items), None, 0, n);
        }
        let values = elements(i, array);
        let mut compare = crate::collections::comparison_from(i, second)?;
        let sorted = crate::collections::merge_sort_by(i, values, &mut *compare)?;
        write_array(i, array, &sorted);
        Ok(None)
    });
    // Sort(T[] array, int index, int length) and Sort(TKey[] keys, TValue[] items, IComparer<TKey>).
    interp.register_native("System.Array::Sort/3", |i, a| {
        let array = array_handle(i, a, 0)?;
        let second = arg(i, a, 1)?;
        if let Some(index) = second.as_i32() {
            let length = arg(i, a, 2)?.as_i32().unwrap_or(0);
            let total = elements(i, array).len() as i32;
            if index < 0 || length < 0 || index + length > total {
                return Err(ExecutionError::exception(
                    ClrExceptionKind::Argument,
                    "Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.",
                ));
            }
            return sort_keys_items(i, array, None, None, index as usize, length as usize);
        }
        let items = second.as_handle().filter(|h| !h.is_null());
        let comparer = arg(i, a, 2)?;
        let comparer = comparer.as_handle().filter(|h| !h.is_null()).map(|_| comparer.clone());
        let n = elements(i, array).len();
        sort_keys_items(i, array, items, comparer, 0, n)
    });
    for name in ["Reverse/1", "Reverse(int[])"] {
        interp.register_native(k(format!("System.Array::{name}")), |i, a| {
            let array = array_handle(i, a, 0)?;
            let mut values = elements(i, array);
            values.reverse();
            write_array(i, array, &values);
            Ok(None)
        });
    }
    interp.register_native("System.Array::IndexOf/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let item = arg(i, a, 1)?;
        let values = elements(i, array);
        Ok(Some(Value::I32(crate::equality::position(i, &values, &item)?.map(|p| p as i32).unwrap_or(-1))))
    });
    interp.register_native("System.Array::LastIndexOf/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let item = arg(i, a, 1)?;
        let values = elements(i, array);
        Ok(Some(Value::I32(crate::equality::last_position(i, &values, &item)?.map(|p| p as i32).unwrap_or(-1))))
    });
    // IndexOf(array, value, startIndex[, count]): forward over [start, start + count).
    for name in ["System.Array::IndexOf/3", "System.Array::IndexOf/4"] {
        interp.register_native(name, |i, a| {
            let array = array_handle(i, a, 0)?;
            let item = arg(i, a, 1)?;
            let values = elements(i, array);
            let start = arg_i32(i, a, 2)?;
            let count = if a.len() > 3 { arg_i32(i, a, 3)? } else { values.len() as i32 - start };
            if start < 0 || start as usize > values.len() {
                return Err(out_range("startIndex"));
            }
            if count < 0 || start as usize + count as usize > values.len() {
                return Err(out_range("count"));
            }
            let (s, e) = (start as usize, (start + count) as usize);
            Ok(Some(Value::I32(
                crate::equality::position(i, &values[s..e], &item)?.map(|p| (s + p) as i32).unwrap_or(-1),
            )))
        });
    }
    // LastIndexOf(array, value, startIndex[, count]): backward from start over count items.
    for name in ["System.Array::LastIndexOf/3", "System.Array::LastIndexOf/4"] {
        interp.register_native(name, |i, a| {
            let array = array_handle(i, a, 0)?;
            let item = arg(i, a, 1)?;
            let values = elements(i, array);
            if values.is_empty() {
                return Ok(Some(Value::I32(-1)));
            }
            let start = arg_i32(i, a, 2)?;
            let count = if a.len() > 3 { arg_i32(i, a, 3)? } else { start + 1 };
            if start < 0 || start as usize >= values.len() {
                return Err(out_range("startIndex"));
            }
            if count < 0 || count > start + 1 {
                return Err(out_range("count"));
            }
            let (s, e) = ((start + 1 - count) as usize, (start + 1) as usize);
            Ok(Some(Value::I32(
                crate::equality::last_position(i, &values[s..e], &item)?.map(|p| (s + p) as i32).unwrap_or(-1),
            )))
        });
    }
    interp.register_native("System.Array::Exists/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let pred = arg(i, a, 1)?;
        for v in elements(i, array) {
            if predicate(i, &pred, &v)? {
                return Ok(Some(Value::I32(1)));
            }
        }
        Ok(Some(Value::I32(0)))
    });
    interp.register_native("System.Array::Find/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let pred = arg(i, a, 1)?;
        for v in elements(i, array) {
            if predicate(i, &pred, &v)? {
                return Ok(Some(v));
            }
        }
        Ok(Some(default_of_arg(i, 0)))
    });
    interp.register_native("System.Array::FindIndex/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let pred = arg(i, a, 1)?;
        for (n, v) in elements(i, array).into_iter().enumerate() {
            if predicate(i, &pred, &v)? {
                return Ok(Some(Value::I32(n as i32)));
            }
        }
        Ok(Some(Value::I32(-1)))
    });
    interp.register_native("System.Array::FindAll/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let pred = arg(i, a, 1)?;
        let element = i.heap.with::<ClrArray, _>(array, |x| x.element_type).unwrap_or(i.loader.core().object);
        let mut kept = Vec::new();
        for v in elements(i, array) {
            if predicate(i, &pred, &v)? {
                kept.push(v);
            }
        }
        let out = i.alloc_array(element, kept.len());
        write_array(i, out, &kept);
        Ok(Some(Value::Obj(out)))
    });
    interp.register_native("System.Array::Fill/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let item = arg(i, a, 1)?;
        let len = i.heap.with::<ClrArray, _>(array, |x| x.len()).unwrap_or(0);
        write_array(i, array, &vec![item; len]);
        Ok(None)
    });
    interp.register_native("System.Array::Empty()", |i, _| {
        let element = type_arg(i, 0).unwrap_or(i.loader.core().object);
        Ok(Some(Value::Obj(i.alloc_array(element, 0))))
    });
    // Copy(source, destination, length) and Copy(source, si, destination, di, length).
    interp.register_native("System.Array::Copy/3", |i, a| {
        let (src, dst) = (array_handle(i, a, 0)?, array_handle(i, a, 1)?);
        let len = arg_i32(i, a, 2)?.max(0) as usize;
        if let Some(done) = copy_same_storage(i, src, 0, dst, 0, len) {
            return done.map(|_| None);
        }
        let values = elements(i, src);
        if len > values.len() {
            return Err(argument("Source array was not long enough."));
        }
        write_array(i, dst, &values[..len]);
        Ok(None)
    });
    interp.register_native("System.Array::Copy/5", |i, a| {
        let (src, dst) = (array_handle(i, a, 0)?, array_handle(i, a, 2)?);
        let (si, di, len) = (arg_i32(i, a, 1)?.max(0) as usize, arg_i32(i, a, 3)?.max(0) as usize, arg_i32(i, a, 4)?.max(0) as usize);
        if let Some(done) = copy_same_storage(i, src, si, dst, di, len) {
            return done.map(|_| None);
        }
        let values = elements(i, src);
        if si + len > values.len() {
            return Err(argument("Source array was not long enough."));
        }
        let piece: Vec<Value> = values[si..si + len].to_vec();
        i.heap.with_mut::<ClrArray, _>(dst, |arr| {
            for (n, v) in piece.iter().enumerate() {
                arr.storage.set(di + n, v);
            }
        });
        Ok(None)
    });
    // `array.CopyTo(destination, index)`: the whole array into `destination`
    // from `index` (what `ICollection.CopyTo` reaches on an array).
    interp.register_native("System.Array::CopyTo/2", |i, a| {
        let (src, dst) = (array_handle(i, a, 0)?, array_handle(i, a, 1)?);
        let di = arg_i32(i, a, 2)?;
        if di < 0 {
            return Err(out_of_range("index"));
        }
        let di = di as usize;
        let values = elements(i, src);
        let room = i.heap.with::<ClrArray, _>(dst, |arr| arr.storage.len()).unwrap_or(0);
        if di + values.len() > room {
            return Err(argument("Destination array was not long enough. Check the destination index, length, and the array's lower bounds."));
        }
        if let Some(done) = copy_same_storage(i, src, 0, dst, di, values.len()) {
            return done.map(|_| None);
        }
        i.heap.with_mut::<ClrArray, _>(dst, |arr| {
            for (n, v) in values.iter().enumerate() {
                arr.storage.set(di + n, v);
            }
        });
        Ok(None)
    });
    // Buffer.BlockCopy: offsets and count in bytes, over arrays of primitives.
    interp.register_native("System.Buffer::BlockCopy/5", |i, a| {
        let (src, dst) = (array_handle(i, a, 0)?, array_handle(i, a, 2)?);
        let (so, dof, count) = (arg_i32(i, a, 1)?, arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
        if so < 0 || dof < 0 || count < 0 {
            return Err(out_range(if so < 0 { "srcOffset" } else if dof < 0 { "dstOffset" } else { "count" }));
        }
        let (so, dof, count) = (so as usize, dof as usize, count as usize);
        let source = i
            .heap
            .with::<ClrArray, _>(src, |arr| primitive_bytes(&arr.storage))
            .flatten()
            .ok_or_else(|| argument("Object must be an array of primitives. (Parameter 'src')"))?;
        if so + count > source.len() {
            return Err(argument("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection."));
        }
        let piece = source[so..so + count].to_vec();
        let mut target = i
            .heap
            .with::<ClrArray, _>(dst, |arr| primitive_bytes(&arr.storage))
            .flatten()
            .ok_or_else(|| argument("Object must be an array of primitives. (Parameter 'dst')"))?;
        if dof + count > target.len() {
            return Err(argument("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection."));
        }
        target[dof..dof + count].copy_from_slice(&piece);
        i.heap.with_mut::<ClrArray, _>(dst, |arr| store_primitive_bytes(&mut arr.storage, &target));
        Ok(None)
    });
    interp.register_native("System.Buffer::ByteLength/1", |i, a| {
        let array = array_handle(i, a, 0)?;
        let len = i
            .heap
            .with::<ClrArray, _>(array, |arr| primitive_bytes(&arr.storage).map(|b| b.len()))
            .flatten()
            .ok_or_else(|| argument("Object must be an array of primitives. (Parameter 'array')"))?;
        Ok(Some(Value::I32(len as i32)))
    });
    interp.register_native("System.Array::Clear/1", |i, a| {
        let array = array_handle(i, a, 0)?;
        clear_array(i, array, 0, usize::MAX);
        Ok(None)
    });
    interp.register_native("System.Array::Clear/3", |i, a| {
        let array = array_handle(i, a, 0)?;
        let (at, len) = (arg_i32(i, a, 1)?.max(0) as usize, arg_i32(i, a, 2)?.max(0) as usize);
        clear_array(i, array, at, len);
        Ok(None)
    });
    // Resize<T>(ref T[] array, int newSize).
    interp.register_native("System.Array::Resize/2", |i, a| {
        let old = arg_handle(i, a, 0)?;
        let size = arg_i32(i, a, 1)?.max(0) as usize;
        let element = if old.is_null() {
            type_arg(i, 0).unwrap_or(i.loader.core().object)
        } else {
            i.heap.with::<ClrArray, _>(old, |x| x.element_type).unwrap_or(i.loader.core().object)
        };
        let values = if old.is_null() { Vec::new() } else { elements(i, old) };
        let fresh = i.alloc_array(element, size);
        let n = values.len().min(size);
        write_array(i, fresh, &values[..n]);
        store_out(i, a, 0, Value::Obj(fresh))?;
        Ok(None)
    });
    interp.register_native("System.Array::ConvertAll/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let converter = arg(i, a, 1)?;
        let element = type_arg(i, 1).unwrap_or(i.loader.core().object);
        let values = elements(i, array);
        let mut out = Vec::with_capacity(values.len());
        for v in values {
            out.push(crate::linq::call(i, &converter, &[v])?);
        }
        let fresh = i.alloc_array(element, out.len());
        write_array(i, fresh, &out);
        Ok(Some(Value::Obj(fresh)))
    });
    interp.register_native("System.Array::TrueForAll/2", |i, a| {
        let array = array_handle(i, a, 0)?;
        let pred = arg(i, a, 1)?;
        for v in elements(i, array) {
            if !predicate(i, &pred, &v)? {
                return Ok(Some(Value::I32(0)));
            }
        }
        Ok(Some(Value::I32(1)))
    });
}

fn clear_array(i: &mut Interpreter, array: Handle, at: usize, len: usize) {
    let element = i.heap.with::<ClrArray, _>(array, |x| x.element_type);
    let zero = element.map(|t| i.zero_of(t)).unwrap_or(Value::Null);
    i.heap.with_mut::<ClrArray, _>(array, |arr| {
        let end = at.saturating_add(len).min(arr.len());
        for n in at..end {
            arr.storage.set(n, &zero);
        }
    });
}

// ── HashSet and Dictionary ───────────────────────────────────────────────────

fn set_items(i: &mut Interpreter, this: Handle) -> Vec<Value> {
    crate::table::column(i, this, crate::table::KEYS)
}

/// The distinct values of another sequence, by the set's own equality.
fn others_of(i: &mut Interpreter, this: Handle, other: &Value) -> ExecResult<crate::equality::Keys> {
    let mut keys = crate::equality::Keys::new(crate::table::keying(i, this)?);
    for v in sequence_values(i, other)? {
        keys.add(i, v)?;
    }
    Ok(keys)
}

/// Whether argument 1 is the set itself, which a loop over it could not change.
fn is_itself(i: &mut Interpreter, a: &[Value]) -> ExecResult<bool> {
    let this = receiver(i, a)?;
    Ok(arg(i, a, 1)?.as_handle() == Some(this))
}

fn register_sets_and_dictionaries(interp: &mut Interpreter) {
    use crate::collections::{set_add, set_remove};
    const HS: &str = "System.Collections.Generic.HashSet`1";
    interp.register_native(k(format!("{HS}::UnionWith/1")), |i, a| {
        let (this, other) = (receiver(i, a)?, arg(i, a, 1)?);
        for v in sequence_values(i, &other)? {
            set_add(i, this, v)?;
        }
        Ok(None)
    });
    interp.register_native(k(format!("{HS}::IntersectWith/1")), |i, a| {
        let (this, other) = (receiver(i, a)?, arg(i, a, 1)?);
        let others = others_of(i, this, &other)?;
        for v in set_items(i, this) {
            if others.find(i, &v)?.is_none() {
                set_remove(i, this, &v)?;
            }
        }
        Ok(None)
    });
    interp.register_native(k(format!("{HS}::ExceptWith/1")), |i, a| {
        let (this, other) = (receiver(i, a)?, arg(i, a, 1)?);
        if is_itself(i, a)? {
            crate::table::reset(i, this, false);
            return Ok(None);
        }
        for v in sequence_values(i, &other)? {
            set_remove(i, this, &v)?;
        }
        Ok(None)
    });
    interp.register_native(k(format!("{HS}::SymmetricExceptWith/1")), |i, a| {
        let (this, other) = (receiver(i, a)?, arg(i, a, 1)?);
        if is_itself(i, a)? {
            crate::table::reset(i, this, false);
            return Ok(None);
        }
        let others = others_of(i, this, &other)?;
        for v in others.items {
            if !set_remove(i, this, &v)? {
                set_add(i, this, v)?;
            }
        }
        Ok(None)
    });
    interp.register_native(k(format!("{HS}::RemoveWhere/1")), |i, a| {
        let (this, pred) = (receiver(i, a)?, arg(i, a, 1)?);
        let mut removed = 0;
        for v in set_items(i, this) {
            if predicate(i, &pred, &v)? {
                removed += set_remove(i, this, &v)? as i32;
            }
        }
        Ok(Some(Value::I32(removed)))
    });
    for (name, op) in [("IsSubsetOf/1", 0), ("IsSupersetOf/1", 1), ("Overlaps/1", 2), ("SetEquals/1", 3), ("IsProperSubsetOf/1", 4), ("IsProperSupersetOf/1", 5)] {
        let f: rustclr_core::NativeFn = match op {
            0 => |i, a| set_relation(i, a, 0),
            1 => |i, a| set_relation(i, a, 1),
            2 => |i, a| set_relation(i, a, 2),
            3 => |i, a| set_relation(i, a, 3),
            4 => |i, a| set_relation(i, a, 4),
            _ => |i, a| set_relation(i, a, 5),
        };
        interp.register_native(k(format!("{HS}::{name}")), f);
    }

    const D: &str = "System.Collections.Generic.Dictionary`2";
    interp.register_native(k(format!("{D}::TryAdd/2")), |i, a| {
        let this = receiver(i, a)?;
        let key = arg(i, a, 1)?;
        let value = arg(i, a, 2)?;
        let place = crate::table::locate(i, this, &key)?;
        let new = place.index.is_none();
        if new {
            crate::table::insert(i, this, place, key, Some(value))?;
        }
        Ok(Some(Value::I32(new as i32)))
    });
    // CollectionExtensions.GetValueOrDefault(dictionary, key[, default]), of a
    // `Dictionary`; the C# one takes any `IReadOnlyDictionary`.
    for name in ["GetValueOrDefault/2", "GetValueOrDefault/3"] {
        interp.register_loose(k(format!("System.Collections.Generic.CollectionExtensions::{name}")), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let key = arg(i, a, 1)?;
            if let Some(v) = crate::collections::dict_get(i, this, &key)? {
                return Ok(Some(v));
            }
            if a.len() == 3 {
                return Ok(Some(arg(i, a, 2)?));
            }
            Ok(Some(default_of_arg(i, 1)))
        });
    }
    // `KeyValuePair.Create(key, value)`, the non-generic helper.
    interp.register_native("System.Collections.Generic.KeyValuePair::Create/2", |i, a| {
        let key = arg(i, a, 0)?;
        let value = arg(i, a, 1)?;
        Ok(Some(crate::collections::new_key_value_pair(i, key, value)))
    });
}

fn set_relation(i: &mut Interpreter, a: &[Value], op: u8) -> ExecResult<Option<Value>> {
    let this = receiver(i, a)?;
    let other = arg(i, a, 1)?;
    let others = others_of(i, this, &other)?;
    let mine = set_items(i, this);
    let mut shared = 0;
    for v in &mine {
        shared += others.find(i, v)?.is_some() as usize;
    }
    let (all_mine, all_others) = (shared == mine.len(), shared == others.items.len());
    let result = match op {
        0 => all_mine,
        1 => all_others,
        2 => shared > 0,
        3 => all_mine && all_others,
        4 => all_mine && !all_others,
        _ => all_others && !all_mine,
    };
    Ok(Some(Value::I32(result as i32)))
}

fn string_units(i: &Interpreter, v: &Value) -> Vec<u16> {
    match v {
        Value::Obj(h) => i.heap.with::<ClrString, _>(*h, |s| s.units.clone()).unwrap_or_default(),
        _ => Vec::new(),
    }
}

// ── delegates and events ─────────────────────────────────────────────────────

pub(crate) fn delegate_targets(i: &Interpreter, v: &Value) -> Option<(TypeId, Vec<rustclr_core::DelegateTarget>)> {
    let h = v.as_handle().filter(|h| !h.is_null())?;
    i.heap.with::<ClrDelegate, _>(h, |d| (d.type_id, d.targets.clone()))
}

/// What a delegate made from another one is shown as.
fn shown_delegate(i: &Interpreter, v: &Value) -> TypeId {
    v.as_handle().and_then(|h| i.told_type_of(h)).unwrap_or(TypeId::INVALID)
}

fn register_delegates(interp: &mut Interpreter) {
    // `a += b` on a delegate, and every `event` accessor.
    interp.register_native("System.Delegate::Combine/2", |i, a| {
        let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
        let (Some((ty, mut targets)), Some((_, more))) = (delegate_targets(i, &x), delegate_targets(i, &y)) else {
            // Either side null: the other one is the answer.
            return Ok(Some(if x.is_null() || delegate_targets(i, &x).is_none() { y } else { x }));
        };
        targets.extend(more);
        let shown = shown_delegate(i, &x);
        Ok(Some(Value::Obj(i.alloc_counted(ty, ClrDelegate { type_id: ty, shown, targets }))))
    });
    interp.register_native("System.Delegate::Remove/2", |i, a| {
        let (source, value) = (arg(i, a, 0)?, arg(i, a, 1)?);
        let Some((ty, targets)) = delegate_targets(i, &source) else { return Ok(Some(Value::Null)) };
        let Some((_, remove)) = delegate_targets(i, &value) else { return Ok(Some(source)) };
        // Remove the last occurrence of the whole invocation list.
        let n = remove.len();
        let mut kept = targets.clone();
        if n > 0 && n <= targets.len() {
            for start in (0..=targets.len() - n).rev() {
                let window = &targets[start..start + n];
                if window.iter().zip(&remove).all(|(p, q)| p.method == q.method && p.receiver == q.receiver && p.construction == q.construction) {
                    kept.drain(start..start + n);
                    break;
                }
            }
        }
        if kept.is_empty() {
            return Ok(Some(Value::Null));
        }
        if kept.len() == targets.len() {
            return Ok(Some(source));
        }
        let shown = shown_delegate(i, &source);
        Ok(Some(Value::Obj(i.alloc_counted(ty, ClrDelegate { type_id: ty, shown, targets: kept }))))
    });
    for name in ["System.Delegate::op_Equality/2", "System.MulticastDelegate::op_Equality/2"] {
        interp.register_native(name, |i, a| {
            let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
            Ok(Some(Value::I32(delegates_equal(i, &x, &y) as i32)))
        });
    }
    for name in ["System.Delegate::op_Inequality/2", "System.MulticastDelegate::op_Inequality/2"] {
        interp.register_native(name, |i, a| {
            let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
            Ok(Some(Value::I32(!delegates_equal(i, &x, &y) as i32)))
        });
    }
    interp.register_native("System.Delegate::get_Method()", |_, _| Ok(Some(Value::Null)));
    interp.register_native("System.Delegate::GetInvocationList()", |i, a| {
        let this = arg(i, a, 0)?;
        let Some((ty, targets)) = delegate_targets(i, &this) else { return Ok(Some(Value::Null)) };
        let shown = shown_delegate(i, &this);
        let array = i.alloc_array(ty, targets.len());
        for (n, t) in targets.into_iter().enumerate() {
            let single = i.alloc_counted(ty, ClrDelegate { type_id: ty, shown, targets: vec![t] });
            i.heap.with_mut::<ClrArray, _>(array, |arr| {
                arr.storage.set(n, &Value::Obj(single));
            });
        }
        Ok(Some(Value::Obj(array)))
    });
    // Interlocked.CompareExchange<T>(ref T, T, T): what an event accessor
    // loops on. One interpreter thread here, so compare-and-set is exact.
    interp.register_native("System.Threading.Interlocked::CompareExchange/3", |i, a| {
        let Some(Value::Ref(slot)) = a.first() else { return Err(ExecutionError::null_reference()) };
        let slot: ByRef = slot.clone();
        let (value, comparand) = (arg(i, a, 1)?, arg(i, a, 2)?);
        i.interlocked(|i| {
            let current = i.load_indirect_public(slot.clone())?;
            let same = match (&current, &comparand) {
                (Value::Obj(x), Value::Obj(y)) => x == y,
                (Value::Null, Value::Null) => true,
                (Value::Null, Value::Obj(h)) | (Value::Obj(h), Value::Null) => h.is_null(),
                (x, y) => x == y,
            };
            if same {
                i.store_indirect_public(slot, value)?;
            }
            Ok(Some(current))
        })
    });
    interp.register_native("System.Threading.Interlocked::Exchange/2", |i, a| {
        let Some(Value::Ref(slot)) = a.first() else { return Err(ExecutionError::null_reference()) };
        let slot: ByRef = slot.clone();
        let value = arg(i, a, 1)?;
        i.interlocked(|i| {
            let current = i.load_indirect_public(slot.clone())?;
            i.store_indirect_public(slot, value)?;
            Ok(Some(current))
        })
    });
    // EventArgs is behaviour-free; its constructor initialises nothing.
    interp.register_native("System.EventArgs::.ctor()", |_, _| Ok(None));
    interp.register_native("System.EventArgs::get_Empty()", |i, _| singleton(i, "System.EventArgs"));
    // `EventArgs.Empty` is filled by a native class constructor, so the
    // instance is made on first use, as on .NET, rather than at install.
    if let Some(ty) = interp.loader.registry.find_type_by_name("System.EventArgs") {
        let signature = rustclr_core::metadata::MethodSig {
            calling_convention: 0,
            has_this: false,
            explicit_this: false,
            generic_param_count: 0,
            return_type: rustclr_core::metadata::TypeSig::Void,
            params: Vec::new(),
            sentinel_at: None,
        };
        let cctor = interp.loader.intern_internal_call(ty, ".cctor", signature, "System.EventArgs::.cctor()".into(), rustclr_core::AssemblyId(0));
        interp.loader.registry.ty_mut(ty).cctor = Some(cctor);
        // Native types are created already initialised; this one has work to do.
        interp.loader.registry.ty_mut(ty).cctor_state = rustclr_core::CctorState::NotRun;
    }
    // `Type.EmptyTypes` the same way: an empty `Type[]`.
    if let Some(ty) = interp.loader.registry.find_type_by_name("System.Type") {
        if interp.loader.registry.ty(ty).cctor.is_none() {
            let signature = rustclr_core::metadata::MethodSig {
                calling_convention: 0,
                has_this: false,
                explicit_this: false,
                generic_param_count: 0,
                return_type: rustclr_core::metadata::TypeSig::Void,
                params: Vec::new(),
                sentinel_at: None,
            };
            let cctor = interp.loader.intern_internal_call(ty, ".cctor", signature, "System.Type::.cctor()".into(), rustclr_core::AssemblyId(0));
            interp.loader.registry.ty_mut(ty).cctor = Some(cctor);
            interp.loader.registry.ty_mut(ty).cctor_state = rustclr_core::CctorState::NotRun;
        }
    }
    if let Some(ty) = interp.loader.registry.find_type_by_name("System.Uri") {
        let signature = rustclr_core::metadata::MethodSig {
            calling_convention: 0,
            has_this: false,
            explicit_this: false,
            generic_param_count: 0,
            return_type: rustclr_core::metadata::TypeSig::Void,
            params: Vec::new(),
            sentinel_at: None,
        };
        let cctor = interp.loader.intern_internal_call(ty, ".cctor", signature, "System.Uri::.cctor()".into(), rustclr_core::AssemblyId(0));
        interp.loader.registry.ty_mut(ty).cctor = Some(cctor);
        interp.loader.registry.ty_mut(ty).cctor_state = rustclr_core::CctorState::NotRun;
    }
    interp.register_native("System.Uri::.cctor()", |i, _| {
        let Some(ty) = i.loader.registry.find_type_by_name("System.Uri") else { return Ok(None) };
        for name in rustclr_core::URI_CONSTANTS {
            let field = i.loader.registry.ty(ty).static_fields.iter().copied().find(|f| i.loader.registry.field(*f).name == *name);
            let Some(field) = field else { continue };
            let text = match *name {
                "SchemeDelimiter" => "://".to_string(),
                "UriSchemeNetPipe" => "net.pipe".to_string(),
                "UriSchemeNetTcp" => "net.tcp".to_string(),
                other => other.trim_start_matches("UriScheme").to_ascii_lowercase(),
            };
            // `Uri.UriSchemeHttp` is the literal "http", the same object.
            let text = i.intern_string(rustclr_core::ClrString::from_str(&text));
            i.loader.set_static(field, Value::Obj(text));
        }
        Ok(None)
    });
    interp.register_native("System.Type::.cctor()", |i, _| {
        let Some(ty) = i.loader.registry.find_type_by_name("System.Type") else { return Ok(None) };
        let field = |i: &Interpreter, name: &str| i.loader.registry.ty(ty).static_fields.iter().copied().find(|f| i.loader.registry.field(*f).name == name);
        if let Some(field) = field(i, "EmptyTypes") {
            let empty = i.alloc_array(ty, 0);
            i.loader.set_static(field, Value::Obj(empty));
        }
        if let Some(field) = field(i, "Missing") {
            // Without the C# half of RustBCL there is none.
            if let Ok(Some(missing)) = crate::gaps::forward_static(i, "System.Reflection.TypeExtras", "NoDefault", vec![Value::I32(1)], false) {
                i.loader.set_static(field, missing);
            }
        }
        Ok(None)
    });
    interp.register_native("System.EventArgs::.cctor()", |i, _| {
        let Some(ty) = i.loader.registry.find_type_by_name("System.EventArgs") else { return Ok(None) };
        let field = i.loader.registry.ty(ty).static_fields.iter().copied().find(|f| i.loader.registry.field(*f).name == "Empty");
        if let Some(field) = field {
            let empty = i.alloc_object(ty);
            i.loader.set_static(field, Value::Obj(empty));
        }
        Ok(None)
    });
}

/// Two delegates of one type are equal when they call the same methods on the
/// same objects, whoever made them.
pub(crate) fn delegates_equal(i: &Interpreter, x: &Value, y: &Value) -> bool {
    match (delegate_targets(i, x), delegate_targets(i, y)) {
        (None, None) => true,
        (Some((of, a)), Some((and, b))) => {
            i.loader.registry.same_type(of, and) && a.len() == b.len() && a.iter().zip(&b).all(|(p, q)| p.method == q.method && p.receiver == q.receiver && p.construction == q.construction)
        }
        _ => false,
    }
}

/// A number equal delegates share.
pub(crate) fn delegate_hash(i: &Interpreter, h: Handle) -> Option<u64> {
    i.heap.with::<ClrDelegate, _>(h, |d| {
        d.targets.iter().fold(d.targets.len() as u64, |all, t| {
            all.rotate_left(7).wrapping_mul(0x100_0000_01B3) ^ t.receiver.to_bits() ^ ((t.method.0 as u64) << 40)
        })
    })
}

// ── everything else ──────────────────────────────────────────────────────────

/// A `StringComparer` object: its single field is 1 for a case-insensitive
/// comparer. `None` when the value is not a `StringComparer` at all.
pub(crate) fn string_comparer_ignores_case(i: &mut Interpreter, v: &Value) -> Option<bool> {
    let h = v.as_handle().filter(|h| !h.is_null())?;
    let ty = i.type_of(h)?;
    if i.loader.registry.ty(ty).full_name() != "System.StringComparer" {
        return None;
    }
    let flag = i.heap.with::<ClrObject, _>(h, |o| o.fields.first().cloned()).flatten();
    Some(flag.map(|f| f.is_truthy()).unwrap_or(false))
}

/// `StringComparer.Equals`: two strings, or two nulls.
pub(crate) fn text_equal(i: &Interpreter, x: &Value, y: &Value, ignore_case: bool) -> bool {
    // The characters of two spans are compared one by one.
    if let (Value::I32(x), Value::I32(y)) = (x, y) {
        return if ignore_case { fold(*x as u16) == fold(*y as u16) } else { x == y };
    }
    let null = |v: &Value| v.as_handle().is_none_or(|h| h.is_null());
    if null(x) || null(y) {
        return null(x) && null(y);
    }
    let (x, y) = (string_units(i, x), string_units(i, y));
    x.len() == y.len() && compare_units(&x, &y, ignore_case) == 0
}

/// `StringComparer.Compare`: null comes before everything.
pub(crate) fn text_compare(i: &Interpreter, x: &Value, y: &Value, ignore_case: bool) -> i32 {
    let null = |v: &Value| v.as_handle().is_none_or(|h| h.is_null());
    match (null(x), null(y)) {
        (true, true) => 0,
        (true, false) => -1,
        (false, true) => 1,
        _ => compare_units(&string_units(i, x), &string_units(i, y), ignore_case),
    }
}

/// `StringComparer.GetHashCode`.
pub(crate) fn text_hash(i: &Interpreter, x: &Value, ignore_case: bool) -> i32 {
    string_units(i, x)
        .into_iter()
        .map(|u| if ignore_case { fold(u) } else { u })
        .fold(2_166_136_261u32, |acc, u| (acc ^ u as u32).wrapping_mul(16_777_619)) as i32
}

/// Argument `n`; the characters of a span as a string, for the
/// `IAlternateEqualityComparer<ReadOnlySpan<char>, string>` side.
fn text_or_span(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Value> {
    let v = arg(i, a, n)?;
    match v.as_handle().filter(|h| !h.is_null()) {
        Some(h) if i.heap.with::<ClrObject, _>(h, |_| ()).is_some() => Ok(crate::spans::span_to_string(i, &a[n..])?.unwrap_or(v)),
        _ => Ok(v),
    }
}

fn new_string_comparer(i: &mut Interpreter, ignore_case: bool) -> ExecResult<Option<Value>> {
    let ty = i.loader.registry.find_type_by_name("System.StringComparer").ok_or_else(|| argument("StringComparer"))?;
    let h = i.alloc_object(ty);
    i.heap.with_mut::<ClrObject, _>(h, |o| {
        if o.fields.is_empty() {
            o.fields.push(Value::I32(ignore_case as i32));
        } else {
            o.fields[0] = Value::I32(ignore_case as i32);
        }
    });
    Ok(Some(Value::Obj(h)))
}

/// The `StringComparer` in cache slot `slot`, made on first use.
///
/// Two threads reaching an empty slot at once may each make one, and one of
/// the two is kept; until then each saw its own, which differ only by identity.
fn shared_string_comparer(i: &mut Interpreter, slot: usize) -> ExecResult<Option<Value>> {
    let ty = i.loader.registry.find_type_by_name("System.StringComparer").ok_or_else(|| argument("StringComparer"))?;
    let name = rustclr_core::loader::STRING_COMPARER_SLOTS[slot];
    let field = i.loader.registry.ty(ty).static_fields.iter().copied().find(|f| i.loader.registry.field(*f).name == name);
    let Some(field) = field else { return new_string_comparer(i, slot % 2 == 1) };
    i.loader.catch_up();
    if let Value::Obj(h) = i.loader.static_value(field) {
        if !h.is_null() {
            return Ok(Some(Value::Obj(h)));
        }
    }
    let made = new_string_comparer(i, slot % 2 == 1)?;
    if let Some(v) = &made {
        i.loader.set_static(field, v.clone());
    }
    Ok(made)
}

fn singleton(i: &mut Interpreter, type_name: &str) -> ExecResult<Option<Value>> {
    let ty = i.loader.registry.find_type_by_name(type_name).ok_or_else(|| argument(type_name))?;
    Ok(Some(Value::Obj(i.alloc_object(ty))))
}

/// Random bits for `Guid.NewGuid`: the host's, as on .NET. Two threads that ask
/// at once must not get the same ones.
///
/// A board with no generator gets a small xorshift seeded from its clock.
pub(crate) fn random_u64(i: &mut Interpreter) -> u64 {
    let mut bits = [0u8; 8];
    if i.host.random_bytes(&mut bits) {
        return u64::from_le_bytes(bits);
    }
    static mut STATE: u64 = 0;
    // Such a board has one thread.
    unsafe {
        if STATE == 0 {
            STATE = (i.host.monotonic_nanos() ^ (i.host.wall_clock_millis() as u64).wrapping_mul(0x9E37_79B9_7F4A_7C15)) | 1;
        }
        let mut x = STATE;
        x ^= x << 13;
        x ^= x >> 7;
        x ^= x << 17;
        STATE = x;
        x
    }
}

fn register_misc(interp: &mut Interpreter) {
    // Exceptions: inner exceptions and GetType on an exception.
    // Every framework exception type takes (message, innerException). The
    // argument exceptions are not here: their arity-two constructor may also
    // be (message, paramName), and `runtime::argument_ctor` tells the two apart.
    for name in [
        "Exception", "SystemException", "ApplicationException", "InvalidOperationException",
        "NotSupportedException", "NotImplementedException",
        "FormatException", "NullReferenceException", "IndexOutOfRangeException", "InvalidCastException",
        "DivideByZeroException", "OverflowException", "ArithmeticException",
        "TimeoutException", "OperationCanceledException", "UnauthorizedAccessException",
    ] {
        interp.register_native(k(format!("System.{name}::.ctor/2")), exception_with_inner);
    }
    interp.register_native("System.IO.IOException::.ctor/2", exception_with_inner);
    interp.register_native("System.Collections.Generic.KeyNotFoundException::.ctor/2", exception_with_inner);
    interp.register_native("System.Exception::get_InnerException()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let inner = inner_exception(i, h);
        Ok(Some(if inner.is_null() { Value::Null } else { Value::Obj(inner) }))
    });
    interp.register_native("System.Exception::GetType()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let ty = i.type_of(h).ok_or_else(ExecutionError::null_reference)?;
        Ok(Some(Value::Obj(i.type_object(ty))))
    });
    interp.register_native("System.Exception::GetBaseException()", |i, a| {
        let mut h = arg_handle(i, a, 0)?;
        loop {
            let inner = inner_exception(i, h);
            if inner.is_null() {
                return Ok(Some(Value::Obj(h)));
            }
            h = inner;
        }
    });

    // object.Equals(a, b): null-safe, and a user's Equals override is used.
    interp.register_native("System.Object::Equals(object,object)", |i, a| {
        let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
        if x.is_null() || y.is_null() {
            return Ok(Some(Value::I32((x.is_null() && y.is_null()) as i32)));
        }
        Ok(Some(Value::I32(crate::collections::equals_dispatch(i, &x, &y)? as i32)))
    });

    // Guid: carried as its string form, which is how a program uses one.
    interp.register_native("System.Guid::NewGuid()", |i, _| {
        let (hi, lo) = (random_u64(i), random_u64(i));
        let bytes: Vec<u8> = hi.to_le_bytes().iter().chain(lo.to_le_bytes().iter()).copied().collect();
        let mut b = [0u8; 16];
        b.copy_from_slice(&bytes);
        b[6] = (b[6] & 0x0f) | 0x40;
        b[8] = (b[8] & 0x3f) | 0x80;
        let hex: String = b.iter().map(|x| format!("{x:02x}")).collect();
        let text = format!("{}-{}-{}-{}-{}", &hex[0..8], &hex[8..12], &hex[12..16], &hex[16..20], &hex[20..32]);
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native("System.Guid::ToString()", |i, a| {
        let v = arg(i, a, 0)?;
        Ok(Some(match v {
            Value::Obj(h) if !h.is_null() => Value::Obj(h),
            _ => string_value(i, "00000000-0000-0000-0000-000000000000"),
        }))
    });
    // `N` is the 32 digits, `D` the default, `B` and `P` the default in braces
    // or parentheses.
    for name in ["System.Guid::ToString(string)", "System.Guid::ToString/2"] {
        interp.register_native(name, |i, a| {
            let text = match arg(i, a, 0)? {
                Value::Obj(h) if !h.is_null() => i.string_value(h).unwrap_or_default(),
                _ => "00000000-0000-0000-0000-000000000000".into(),
            };
            let spec = match arg(i, a, 1)? {
                Value::Obj(h) if !h.is_null() => i.string_value(h).unwrap_or_default(),
                _ => String::new(),
            };
            let out = guid_format(&text, &spec).ok_or_else(|| ExecutionError::exception(
                ClrExceptionKind::Format,
                "Format string can be only \"D\", \"d\", \"N\", \"n\", \"P\", \"p\", \"B\" or \"b\".",
            ))?;
            Ok(Some(string_value(i, &out)))
        });
    }
    for name in ["System.Guid::Parse(string)", "System.Guid::.ctor(string)"] {
        interp.register_native(name, |i, a| {
            let index = if a.len() == 2 { 1 } else { 0 };
            let s = arg_string(i, a, index)?;
            let text = guid_canonical(&s).ok_or_else(|| bad_format(&s))?;
            let value = string_value(i, &text);
            construct(i, a, Ok(Some(value)))
        });
    }
    interp.register_native("System.Guid::TryParse/2", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let parsed = guid_canonical(&s);
        let value = string_value(i, parsed.as_deref().unwrap_or("00000000-0000-0000-0000-000000000000"));
        store_out(i, a, 1, value)?;
        Ok(Some(Value::I32(parsed.is_some() as i32)))
    });
    for name in ["System.Guid::op_Equality/2", "System.Guid::op_Inequality/2", "System.Guid::Equals/1"] {
        interp.register_native(name, |i, a| {
            let text = |i: &mut Interpreter, v: Value| match v {
                Value::Obj(h) if !h.is_null() => i.string_value(h).unwrap_or_default(),
                _ => "00000000-0000-0000-0000-000000000000".into(),
            };
            let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
            let y = unbox_value(i, &y);
            let same = text(i, x) == text(i, y);
            let negate = i
                .current_native_method()
                .map(|m| i.loader.registry.method(m).name == "op_Inequality")
                .unwrap_or(false);
            Ok(Some(Value::I32((same != negate) as i32)))
        });
    }
    interp.register_native("System.Guid::get_Empty()", |i, _| Ok(Some(string_value(i, "00000000-0000-0000-0000-000000000000"))));

    // HashCode.Combine<T1..T8>.
    for n in 1..=8 {
        interp.register_native(k(format!("System.HashCode::Combine/{n}")), |i, a| {
            let mut acc: u64 = 0x9E37_79B9_7F4A_7C15;
            for v in 0..a.len() {
                let value = arg(i, a, v)?;
                acc = acc.rotate_left(5) ^ crate::equality::hash(i, &value)?;
                acc = acc.wrapping_mul(0x100_0000_01B3);
            }
            Ok(Some(Value::I32((acc ^ (acc >> 32)) as i32)))
        });
    }

    #[cfg(not(managed_core))]
    register_lazy(interp);

    // Uri escaping (RFC 3986 unreserved characters pass through).
    interp.register_native("System.Uri::EscapeDataString(string)", |i, a| {
        let s = arg_string(i, a, 0)?;
        let mut out = String::with_capacity(s.len() * 3);
        for b in s.bytes() {
            if b.is_ascii_alphanumeric() || b"-_.~".contains(&b) {
                out.push(b as char);
            } else {
                out.push_str(&format!("%{b:02X}"));
            }
        }
        Ok(Some(string_value(i, &out)))
    });
    interp.register_native("System.Uri::EscapeUriString(string)", |i, a| {
        let s = arg_string(i, a, 0)?;
        let mut out = String::with_capacity(s.len() * 3);
        for b in s.bytes() {
            if b.is_ascii_alphanumeric() || b"-_.~:/?#[]@!$&'()*+,;=%".contains(&b) {
                out.push(b as char);
            } else {
                out.push_str(&format!("%{b:02X}"));
            }
        }
        Ok(Some(string_value(i, &out)))
    });
    interp.register_native("System.Uri::UnescapeDataString(string)", |i, a| {
        let s = arg_string(i, a, 0)?;
        let bytes = s.as_bytes();
        let mut out = Vec::with_capacity(bytes.len());
        let mut n = 0;
        while n < bytes.len() {
            if bytes[n] == b'%' && n + 2 < bytes.len() + 0 && n + 2 <= bytes.len() - 1 {
                if let Ok(v) = u8::from_str_radix(&s[n + 1..n + 3], 16) {
                    out.push(v);
                    n += 3;
                    continue;
                }
            }
            out.push(bytes[n]);
            n += 1;
        }
        let text = String::from_utf8_lossy(&out).into_owned();
        Ok(Some(string_value(i, &text)))
    });

    // Text goes out as UTF-8 whatever encoding is asked for.
    for name in ["System.Console::set_OutputEncoding/1", "System.Console::set_InputEncoding/1"] {
        interp.register_native(name, |_, _| Ok(None));
    }
    crate::culture::register(interp);

    // StringComparer.Ordinal / OrdinalIgnoreCase and their use as comparers.
    // Each property is one instance, cached in its slot (see
    // `STRING_COMPARER_SLOTS`); an even slot is case-sensitive.
    macro_rules! comparer_property {
        ($name:literal, $slot:literal) => {
            interp.register_native(concat!("System.StringComparer::", $name), |i, _| shared_string_comparer(i, $slot));
        };
    }
    comparer_property!("get_Ordinal()", 0);
    comparer_property!("get_OrdinalIgnoreCase()", 1);
    comparer_property!("get_InvariantCulture()", 2);
    comparer_property!("get_InvariantCultureIgnoreCase()", 3);
    comparer_property!("get_CurrentCulture()", 4);
    comparer_property!("get_CurrentCultureIgnoreCase()", 5);
    interp.register_native("System.StringComparer::Compare/2", |i, a| {
        let ignore = { let v__ = arg(i, a, 0)?; string_comparer_ignores_case(i, &v__) }.unwrap_or(false);
        let (x, y) = (arg(i, a, 1)?, arg(i, a, 2)?);
        Ok(Some(Value::I32(text_compare(i, &x, &y, ignore))))
    });
    interp.register_native("System.StringComparer::Equals/2", |i, a| {
        let ignore = { let v__ = arg(i, a, 0)?; string_comparer_ignores_case(i, &v__) }.unwrap_or(false);
        let (x, y) = (text_or_span(i, a, 1)?, arg(i, a, 2)?);
        Ok(Some(Value::I32(text_equal(i, &x, &y, ignore) as i32)))
    });
    interp.register_native("System.StringComparer::GetHashCode/1", |i, a| {
        let ignore = { let v__ = arg(i, a, 0)?; string_comparer_ignores_case(i, &v__) }.unwrap_or(false);
        let x = text_or_span(i, a, 1)?;
        Ok(Some(Value::I32(text_hash(i, &x, ignore))))
    });
    interp.register_native("System.StringComparer::Create/1", |i, a| crate::spans::span_to_string(i, &a[1..]));

    interp.register_native("System.String::Join(string,string[],int,int)", |i, a| {
        let separator = arg_string_or_empty(i, a, 0)?;
        let items = { let h__ = arg_handle(i, a, 1)?; array_values(i, h__) };
        let (start, count) = (arg_i32(i, a, 2)?.max(0) as usize, arg_i32(i, a, 3)?.max(0) as usize);
        if start + count > items.len() {
            return Err(out_range("count"));
        }
        let parts: Vec<String> = items[start..start + count].iter().map(|v| display(i, v)).collect();
        let joined = parts.join(&separator);
        Ok(Some(string_value(i, &joined)))
    });

    // Base64: canvas pixels, file contents and binary messages cross the
    // JavaScript bridge as text.
    interp.register_native("System.Convert::ToBase64String(byte[])", |i, a| {
        let bytes = arg_bytes(i, a, 0)?;
        let text = base64_encode(&bytes);
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native("System.Convert::FromBase64String(string)", |i, a| {
        let text = arg_string(i, a, 0)?;
        let bytes = base64_decode(&text).ok_or_else(|| bad_format("base64"))?;
        Ok(Some(Value::Obj(byte_array(i, &bytes))))
    });

    // Hex: `Convert.ToHexString` (upper case, no separators) and back.
    fn hex_of(bytes: &[u8], lower: bool) -> String {
        let digits: &[u8; 16] = if lower { b"0123456789abcdef" } else { b"0123456789ABCDEF" };
        let mut s = String::with_capacity(bytes.len() * 2);
        for b in bytes {
            s.push(digits[(b >> 4) as usize] as char);
            s.push(digits[(b & 15) as usize] as char);
        }
        s
    }
    fn hex_range(i: &mut Interpreter, a: &[Value], lower: bool) -> ExecResult<Option<Value>> {
        let bytes = arg_bytes(i, a, 0)?;
        let (at, len) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
        if at < 0 || len < 0 || at as usize + len as usize > bytes.len() {
            return Err(out_range(if at < 0 { "offset" } else { "length" }));
        }
        let text = hex_of(&bytes[at as usize..(at + len) as usize], lower);
        Ok(Some(string_value(i, &text)))
    }
    interp.register_native("System.Convert::ToHexString(byte[])", |i, a| {
        let text = hex_of(&arg_bytes(i, a, 0)?, false);
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native("System.Convert::ToHexStringLower(byte[])", |i, a| {
        let text = hex_of(&arg_bytes(i, a, 0)?, true);
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native("System.Convert::ToHexString(byte[],int,int)", |i, a| hex_range(i, a, false));
    interp.register_native("System.Convert::ToHexStringLower(byte[],int,int)", |i, a| hex_range(i, a, true));
    interp.register_native("System.Convert::FromHexString(string)", |i, a| {
        let text = arg_string(i, a, 0)?;
        let digits = text.as_bytes();
        let nibble = |c: u8| match c {
            b'0'..=b'9' => Some(c - b'0'),
            b'a'..=b'f' => Some(c - b'a' + 10),
            b'A'..=b'F' => Some(c - b'A' + 10),
            _ => None,
        };
        if digits.len() % 2 != 0 {
            return Err(ExecutionError::exception(
                ClrExceptionKind::Format,
                "The input is not a valid hex string as its length is not a multiple of 2.",
            ));
        }
        let mut bytes = Vec::with_capacity(digits.len() / 2);
        for pair in digits.chunks(2) {
            match (nibble(pair[0]), nibble(pair[1])) {
                (Some(h), Some(l)) => bytes.push(h << 4 | l),
                _ => {
                    return Err(ExecutionError::exception(
                        ClrExceptionKind::Format,
                        "The input is not a valid hex string as it contains a non-hex character.",
                    ))
                }
            }
        }
        Ok(Some(Value::Obj(byte_array(i, &bytes))))
    });

    // BitConverter: bit patterns between numbers and bytes (little-endian).
    const BC: &str = "System.BitConverter";
    interp.register_native(k(format!("{BC}::get_IsLittleEndian()")), |_, _| Ok(Some(Value::I32(1))));
    interp.register_native(k(format!("{BC}::SingleToInt32Bits(float)")), |i, a| Ok(Some(Value::I32((arg_f64(i, a, 0)? as f32).to_bits() as i32))));
    interp.register_native(k(format!("{BC}::Int32BitsToSingle(int)")), |i, a| Ok(Some(Value::F(f32::from_bits(arg_i32(i, a, 0)? as u32) as f64))));
    interp.register_native(k(format!("{BC}::DoubleToInt64Bits(double)")), |i, a| Ok(Some(Value::I64(arg_f64(i, a, 0)?.to_bits() as i64))));
    interp.register_native(k(format!("{BC}::Int64BitsToDouble(long)")), |i, a| Ok(Some(Value::F(f64::from_bits(arg_i64(i, a, 0)? as u64)))));
    interp.register_native(k(format!("{BC}::GetBytes(int)")), |i, a| {
        let bytes = arg_i32(i, a, 0)?.to_le_bytes();
        Ok(Some(Value::Obj(byte_array(i, &bytes))))
    });
    interp.register_native(k(format!("{BC}::GetBytes(long)")), |i, a| {
        let bytes = arg_i64(i, a, 0)?.to_le_bytes();
        Ok(Some(Value::Obj(byte_array(i, &bytes))))
    });
    interp.register_native(k(format!("{BC}::GetBytes(float)")), |i, a| {
        let bytes = (arg_f64(i, a, 0)? as f32).to_le_bytes();
        Ok(Some(Value::Obj(byte_array(i, &bytes))))
    });
    interp.register_native(k(format!("{BC}::GetBytes(double)")), |i, a| {
        let bytes = arg_f64(i, a, 0)?.to_le_bytes();
        Ok(Some(Value::Obj(byte_array(i, &bytes))))
    });
    interp.register_native(k(format!("{BC}::GetBytes(short)")), |i, a| {
        let bytes = (arg_i32(i, a, 0)? as i16).to_le_bytes();
        Ok(Some(Value::Obj(byte_array(i, &bytes))))
    });
    fn slice<const N: usize>(i: &mut Interpreter, a: &[Value]) -> ExecResult<[u8; N]> {
        let bytes = arg_bytes(i, a, 0)?;
        let at = arg_i32(i, a, 1)?.max(0) as usize;
        if at + N > bytes.len() {
            return Err(out_range("startIndex"));
        }
        let mut out = [0u8; N];
        out.copy_from_slice(&bytes[at..at + N]);
        Ok(out)
    }
    interp.register_native(k(format!("{BC}::ToInt32(byte[],int)")), |i, a| Ok(Some(Value::I32(i32::from_le_bytes(slice::<4>(i, a)?)))));
    interp.register_native(k(format!("{BC}::ToUInt32(byte[],int)")), |i, a| Ok(Some(Value::I32(u32::from_le_bytes(slice::<4>(i, a)?) as i32))));
    interp.register_native(k(format!("{BC}::ToInt16(byte[],int)")), |i, a| Ok(Some(Value::I32(i16::from_le_bytes(slice::<2>(i, a)?) as i32))));
    interp.register_native(k(format!("{BC}::ToUInt16(byte[],int)")), |i, a| Ok(Some(Value::I32(u16::from_le_bytes(slice::<2>(i, a)?) as i32))));
    interp.register_native(k(format!("{BC}::ToInt64(byte[],int)")), |i, a| Ok(Some(Value::I64(i64::from_le_bytes(slice::<8>(i, a)?)))));
    interp.register_native(k(format!("{BC}::ToSingle(byte[],int)")), |i, a| Ok(Some(Value::F(f32::from_le_bytes(slice::<4>(i, a)?) as f64))));
    interp.register_native(k(format!("{BC}::ToDouble(byte[],int)")), |i, a| Ok(Some(Value::F(f64::from_le_bytes(slice::<8>(i, a)?)))));
    interp.register_native(k(format!("{BC}::ToString(byte[])")), |i, a| {
        let bytes = arg_bytes(i, a, 0)?;
        let text: Vec<String> = bytes.iter().map(|b| format!("{b:02X}")).collect();
        Ok(Some(string_value(i, &text.join("-"))))
    });

    // Assembly and Module are compared by the assembly they describe: two
    // `typeof(X).Assembly` calls make two objects for one assembly.
    for ty in ["System.Reflection.Assembly", "System.Reflection.Module"] {
        interp.register_native(k(format!("{ty}::op_Equality/2")), |i, a| {
            let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
            Ok(Some(Value::I32(same_assembly(i, &x, &y) as i32)))
        });
        interp.register_native(k(format!("{ty}::op_Inequality/2")), |i, a| {
            let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
            Ok(Some(Value::I32(!same_assembly(i, &x, &y) as i32)))
        });
        interp.register_native(k(format!("{ty}::Equals(object)")), |i, a| {
            let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
            Ok(Some(Value::I32(same_assembly(i, &x, &y) as i32)))
        });
        interp.register_native(k(format!("{ty}::GetHashCode()")), |i, a| {
            let x = arg(i, a, 0)?;
            let id = x.as_handle().filter(|h| !h.is_null()).map(|h| field(i, h, 0).as_i32().unwrap_or(0)).unwrap_or(0);
            Ok(Some(Value::I32(id)))
        });
    }
    let _ = return_type_name;
    let _ = MethodId(0);
}

const B64: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

fn base64_encode(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len().div_ceil(3) * 4);
    for chunk in bytes.chunks(3) {
        let b = [chunk[0], *chunk.get(1).unwrap_or(&0), *chunk.get(2).unwrap_or(&0)];
        let n = (b[0] as u32) << 16 | (b[1] as u32) << 8 | b[2] as u32;
        out.push(B64[(n >> 18) as usize & 63] as char);
        out.push(B64[(n >> 12) as usize & 63] as char);
        out.push(if chunk.len() > 1 { B64[(n >> 6) as usize & 63] as char } else { '=' });
        out.push(if chunk.len() > 2 { B64[n as usize & 63] as char } else { '=' });
    }
    out
}

fn base64_decode(text: &str) -> Option<Vec<u8>> {
    let mut out = Vec::with_capacity(text.len() / 4 * 3);
    let mut acc: u32 = 0;
    let mut bits = 0;
    for c in text.bytes() {
        let v = match c {
            b'A'..=b'Z' => c - b'A',
            b'a'..=b'z' => c - b'a' + 26,
            b'0'..=b'9' => c - b'0' + 52,
            b'+' => 62,
            b'/' => 63,
            b'=' => break,
            c if c.is_ascii_whitespace() => continue,
            _ => return None,
        };
        acc = acc << 6 | v as u32;
        bits += 6;
        if bits >= 8 {
            bits -= 8;
            out.push((acc >> bits) as u8);
            acc &= (1 << bits) - 1;
        }
    }
    Some(out)
}

/// `IReadOnlyList<T>`, `IList<T>` and the collection interfaces, when the
/// receiver is a built-in collection: an array, a `List<T>`, a set or a map.
/// A user type implementing the interface is dispatched to its own method
/// before these are consulted; these serve the receivers that have no IL.
fn register_collection_interfaces(interp: &mut Interpreter) {
    const G: &str = "System.Collections.Generic";
    for iface in ["IReadOnlyCollection`1", "ICollection`1", "IReadOnlyList`1", "IList`1", "IReadOnlyDictionary`2", "IDictionary`2"] {
        interp.register_native(k(format!("{G}.{iface}::get_Count()")), |i, a| {
            let this = arg(i, a, 0)?;
            Ok(Some(Value::I32(sequence_values(i, &this)?.len() as i32)))
        });
    }
    for iface in ["IReadOnlyList`1", "IList`1"] {
        interp.register_native(k(format!("{G}.{iface}::get_Item(int)")), |i, a| {
            let this = arg(i, a, 0)?;
            let index = arg_i32(i, a, 1)?;
            let values = sequence_values(i, &this)?;
            values
                .get(index.max(0) as usize)
                .cloned()
                .filter(|_| index >= 0)
                .map(Some)
                .ok_or_else(|| out_range("index"))
        });
        interp.register_native(k(format!("{G}.{iface}::IndexOf(!0)")), |i, a| {
            let this = arg(i, a, 0)?;
            let item = arg(i, a, 1)?;
            let values = sequence_values(i, &this)?;
            Ok(Some(Value::I32(crate::equality::position(i, &values, &item)?.map(|p| p as i32).unwrap_or(-1))))
        });
    }
    interp.register_native(k(format!("{G}.IList`1::set_Item(int,!0)")), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let index = arg_i32(i, a, 1)?.max(0) as usize;
        let value = arg(i, a, 2)?;
        let target = if i.heap.with::<ClrArray, _>(this, |_| ()).is_some() { this } else { list_items(i, this) };
        let ok = i.heap.with_mut::<ClrArray, _>(target, |arr| index < arr.len() && arr.storage.set(index, &value)).unwrap_or(false);
        if ok { Ok(None) } else { Err(out_range("index")) }
    });
    interp.register_native(k(format!("{G}.ICollection`1::Contains(!0)")), |i, a| {
        let this = arg(i, a, 0)?;
        let item = arg(i, a, 1)?;
        let values = sequence_values(i, &this)?;
        Ok(Some(Value::I32(crate::equality::position(i, &values, &item)?.is_some() as i32)))
    });
    // `IEnumerable<T>.GetEnumerator()` on a receiver with no enumerator of its
    // own — an array, reached through the interface (`IEnumerable<string> xs =
    // new[] { ... }; foreach (var x in xs)`). Types that have one, managed or
    // native, are dispatched to it before this fallback is consulted. Arrays
    // are walked in place; anything else is walked over a snapshot.
    fn enumerate(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
        let this = arg_handle(i, a, 0)?;
        let source = if i.heap.with::<ClrArray, _>(this, |_| ()).is_some() {
            this
        } else {
            let values = sequence_values(i, &Value::Obj(this))?;
            let copy = i.alloc_value_array(0);
            with_values(i, copy, |v| *v = values);
            copy
        };
        let made = crate::collections::new_enumerator(i, "List`1+Enumerator", source);
        // `OrderedEnumerable<T>` and what else has one argument, the element.
        let single = i.told_type_of(this).is_some_and(|t| i.loader.registry.ty(t).generic_args.len() == 1);
        Ok(Some(if single { crate::collections::told_by(made, i, this) } else { made }))
    }
    interp.register_native(k(format!("{G}.IEnumerable`1::GetEnumerator()")), enumerate);
    interp.register_native("System.Collections.IEnumerable::GetEnumerator()", enumerate);
    interp.register_native("System.Array::GetEnumerator()", enumerate);
    interp.register_native("System.Collections.ICollection::get_Count()", |i, a| {
        let this = arg(i, a, 0)?;
        Ok(Some(Value::I32(sequence_values(i, &this)?.len() as i32)))
    });

    // `IDictionary.GetEnumerator()` yields `DictionaryEntry`, where the
    // dictionary's own enumerator yields `KeyValuePair`. The entries are a
    // snapshot, as a `foreach` that does not modify the dictionary cannot tell.
    interp.register_native(k(format!("{G}.Dictionary`2::System.Collections.IDictionary.GetEnumerator()")), |i, a| {
        let this = arg(i, a, 0)?;
        let Some(entry_type) = i.loader.registry.find_type_by_name("System.Collections.DictionaryEntry") else {
            return Ok(Some(Value::Null));
        };
        let pairs = sequence_values(i, &this)?;
        let mut entries = Vec::with_capacity(pairs.len());
        for pair in pairs {
            let Some(p) = pair.as_handle().filter(|h| !h.is_null()) else { continue };
            let (key, value) = (field(i, p, 0), field(i, p, 1));
            // `DictionaryEntry` holds objects: a `double` value is read back
            // through `case double d`, which only a boxed one satisfies.
            let (of_key, of_value) = (i.told_argument(p, 0), i.told_argument(p, 1));
            let key = crate::collections::box_for_object(i, key, of_key);
            let value = crate::collections::box_for_object(i, value, of_value);
            let entry = i.alloc_object(entry_type);
            set_field(i, entry, 0, key);
            set_field(i, entry, 1, value);
            entries.push(Value::Obj(entry));
        }
        let array = i.alloc_value_array(0);
        with_values(i, array, |v| *v = entries);
        Ok(Some(crate::collections::new_enumerator(i, "List`1+Enumerator", array)))
    });
    // `new DictionaryEntry(key, value)`: C# compiles it for a struct, so `this`
    // is either the object `newobj` made or the address of a local the entry
    // goes into -- which then gets a fresh entry object.
    interp.register_native("System.Collections.DictionaryEntry::.ctor(object,object)", |i, a| {
        let key = arg(i, a, 1)?;
        let value = arg(i, a, 2)?;
        let entry = match a.first() {
            Some(Value::Obj(h)) if !h.is_null() => *h,
            _ => {
                let Some(entry_type) = i.loader.registry.find_type_by_name("System.Collections.DictionaryEntry") else {
                    return Ok(None);
                };
                let h = i.alloc_object(entry_type);
                if let Some(Value::Ref(r)) = a.first() {
                    i.store_indirect_public(r.clone(), Value::Obj(h))?;
                }
                h
            }
        };
        set_field(i, entry, 0, key);
        set_field(i, entry, 1, value);
        Ok(None)
    });
    // `default(DictionaryEntry)` is no object, and gets to be one when a part
    // of it is set.
    fn set_part(i: &mut Interpreter, a: &[Value], part: usize) -> ExecResult<Option<Value>> {
        let v = arg(i, a, 1)?;
        let mut this = arg_handle(i, a, 0)?;
        if this.is_null() {
            let (Some(Value::Ref(place)), Some(entry)) = (a.first().cloned(), i.loader.registry.find_type_by_name("System.Collections.DictionaryEntry")) else {
                return Err(ExecutionError::null_reference());
            };
            this = i.alloc_object(entry);
            i.store_indirect_public(place, Value::Obj(this))?;
        }
        set_field(i, this, part, v);
        Ok(None)
    }
    fn part(i: &mut Interpreter, a: &[Value], part: usize) -> ExecResult<Option<Value>> {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(if this.is_null() { Value::Null } else { field(i, this, part) }))
    }
    interp.register_native("System.Collections.DictionaryEntry::set_Key(object)", |i, a| set_part(i, a, 0));
    interp.register_native("System.Collections.DictionaryEntry::set_Value(object)", |i, a| set_part(i, a, 1));
    interp.register_native("System.Collections.DictionaryEntry::get_Key()", |i, a| part(i, a, 0));
    interp.register_native("System.Collections.DictionaryEntry::get_Value()", |i, a| part(i, a, 1));
    // The non-generic `IList`, which a serializer fills a `List<T>` through
    // once it has made one from a `Type`. Values arrive boxed; a `List<int>`
    // stores them unboxed, as its own `Add` would.
    fn list_values(i: &mut Interpreter, a: &[Value]) -> ExecResult<Handle> {
        let this = arg_handle(i, a, 0)?;
        if i.heap.with::<ClrArray, _>(this, |_| ()).is_some() {
            return Ok(this);
        }
        Ok(crate::collections::ensure_list(i, this))
    }
    fn fixed_size(i: &Interpreter, a: &[Value]) -> bool {
        a.first().and_then(|v| v.as_handle()).map(|h| i.heap.with::<ClrArray, _>(h, |_| ()).is_some()).unwrap_or(false)
    }
    fn view(i: &mut Interpreter, a: &[Value]) -> bool {
        a.first().and_then(|v| v.as_handle()).is_some_and(|h| is_read_only_view(i, h))
    }
    fn changeable(i: &mut Interpreter, a: &[Value]) -> ExecResult<()> {
        if fixed_size(i, a) {
            return Err(ExecutionError::exception(ClrExceptionKind::NotSupported, "Collection was of a fixed size."));
        }
        if view(i, a) { Err(crate::collections::read_only()) } else { Ok(()) }
    }
    interp.register_native("System.Collections.IList::Add(object)", |i, a| {
        changeable(i, a)?;
        let items = list_values(i, a)?;
        let value = { let v = arg(i, a, 1)?; unbox_value(i, &v) };
        let mut index = 0;
        with_values(i, items, |v| { index = v.len(); v.push(value); });
        Ok(Some(Value::I32(index as i32)))
    });
    interp.register_native("System.Collections.IList::Insert(int,object)", |i, a| {
        changeable(i, a)?;
        let items = list_values(i, a)?;
        let index = arg_i32(i, a, 1)?;
        let value = { let v = arg(i, a, 2)?; unbox_value(i, &v) };
        let mut ok = false;
        with_values(i, items, |v| {
            if index >= 0 && index as usize <= v.len() { v.insert(index as usize, value); ok = true; }
        });
        if ok { Ok(None) } else { Err(out_range("index")) }
    });
    interp.register_native("System.Collections.IList::RemoveAt(int)", |i, a| {
        changeable(i, a)?;
        let items = list_values(i, a)?;
        let index = arg_i32(i, a, 1)?;
        let mut ok = false;
        with_values(i, items, |v| {
            if index >= 0 && (index as usize) < v.len() { v.remove(index as usize); ok = true; }
        });
        if ok { Ok(None) } else { Err(out_range("index")) }
    });
    interp.register_native("System.Collections.IList::Clear()", |i, a| {
        changeable(i, a)?;
        let items = list_values(i, a)?;
        with_values(i, items, |v| v.clear());
        Ok(None)
    });
    fn item(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
        let this = arg(i, a, 0)?;
        let index = arg_i32(i, a, 1)?;
        let values = sequence_values(i, &this)?;
        let value = values.get(index.max(0) as usize).cloned().filter(|_| index >= 0).ok_or_else(|| out_range("index"))?;
        // A `List<Day>` knows that its numbers are days.
        let element = this.as_handle().and_then(|h| i.told_type_of(h)).and_then(|t| i.loader.registry.ty(t).generic_args.first().copied());
        Ok(Some(crate::collections::box_for_object(i, value, element)))
    }
    interp.register_native("System.Collections.IList::get_Item(int)", item);
    // Or the call would reach the list's own, which answers a bare `T`.
    interp.register_native(k(format!("{G}.List`1::System.Collections.IList.get_Item(int)")), item);
    interp.register_native("System.Collections.IList::set_Item(int,object)", |i, a| {
        if view(i, a) { return Err(crate::collections::read_only()); }
        let items = list_values(i, a)?;
        let index = arg_i32(i, a, 1)?;
        let value = { let v = arg(i, a, 2)?; unbox_value(i, &v) };
        let ok = i
            .heap
            .with_mut::<ClrArray, _>(items, |arr| index >= 0 && (index as usize) < arr.len() && arr.storage.set(index as usize, &value))
            .unwrap_or(false);
        if ok { Ok(None) } else { Err(out_range("index")) }
    });
    interp.register_native("System.Collections.IList::Contains(object)", |i, a| {
        let this = arg(i, a, 0)?;
        let item = { let v = arg(i, a, 1)?; unbox_value(i, &v) };
        let values = sequence_values(i, &this)?;
        Ok(Some(Value::I32(crate::equality::position(i, &values, &item)?.is_some() as i32)))
    });
    interp.register_native("System.Collections.IList::IndexOf(object)", |i, a| {
        let this = arg(i, a, 0)?;
        let item = { let v = arg(i, a, 1)?; unbox_value(i, &v) };
        let values = sequence_values(i, &this)?;
        Ok(Some(Value::I32(crate::equality::position(i, &values, &item)?.map(|p| p as i32).unwrap_or(-1))))
    });
    interp.register_native("System.Collections.IList::get_IsFixedSize()", |i, a| Ok(Some(Value::I32((fixed_size(i, a) || view(i, a)) as i32))));

    // The non-generic `IDictionary`, for the same reason. A dictionary made by
    // `Activator` from a `Type` may not have run its native constructor yet.
    fn dictionary(i: &mut Interpreter, a: &[Value]) -> ExecResult<Handle> {
        let this = arg_handle(i, a, 0)?;
        if this.is_null() {
            return Err(ExecutionError::null_reference());
        }
        if field(i, this, 0).as_handle().map(|h| h.is_null()).unwrap_or(true) {
            crate::table::reset(i, this, true);
        }
        Ok(this)
    }
    // An argument of an untyped member, as the dictionary's own type for it.
    fn fitting(i: &mut Interpreter, this: Handle, a: &[Value], n: usize, name: &str) -> ExecResult<Value> {
        let given = arg(i, a, n)?;
        let of = i.told_argument(this, n - 1).filter(|t| !i.loader.registry.ty(*t).is_named("System", "Object"));
        if given.is_null() {
            let must = n == 1 || of.is_some_and(|t| i.loader.registry.ty(t).is_value_type() && !i.loader.registry.ty(t).is_named("System", "Nullable`1"));
            return if must { Err(crate::linq::argument_null(name)) } else { Ok(given) };
        }
        let actual = given.as_handle().and_then(|h| i.told_type_of(h).or_else(|| i.type_of(h)));
        if let (Some(of), Some(actual)) = (of, actual) {
            let registry = &i.loader.registry;
            let known = registry.ty(of).generic_args.is_empty() && registry.ty(actual).generic_args.is_empty();
            if known && registry.ty(of).element_type.is_none() && !registry.is_assignable_to(actual, of) {
                let (shown, wanted) = (display(i, &given), i.loader.registry.text_of(of));
                return Err(argument(&format!(
                    "The value \"{shown}\" is not of type \"{wanted}\" and cannot be used in this generic collection. (Parameter '{name}')"
                )));
            }
        }
        Ok(unbox_value(i, &given))
    }
    interp.register_native("System.Collections.IDictionary::Remove(object)", |i, a| {
        let this = dictionary(i, a)?;
        let key = { let v = arg(i, a, 1)?; unbox_value(i, &v) };
        if key.is_null() {
            return Err(crate::linq::argument_null("key"));
        }
        let place = crate::table::locate(i, this, &key)?;
        crate::table::remove(i, this, &place, true);
        Ok(None)
    });
    interp.register_native("System.Collections.IDictionary::get_IsReadOnly()", |_i, _a| Ok(Some(Value::I32(0))));
    interp.register_native("System.Collections.IDictionary::get_IsFixedSize()", |_i, _a| Ok(Some(Value::I32(0))));
    interp.register_native("System.Collections.IDictionary::set_Item(object,object)", |i, a| {
        let this = dictionary(i, a)?;
        let key = fitting(i, this, a, 1, "key")?;
        let value = fitting(i, this, a, 2, "value")?;
        crate::collections::dictionary_set(i, this, key, value)?;
        Ok(None)
    });
    interp.register_native("System.Collections.IDictionary::Add(object,object)", |i, a| {
        let this = dictionary(i, a)?;
        let key = fitting(i, this, a, 1, "key")?;
        let value = fitting(i, this, a, 2, "value")?;
        if crate::collections::dict_contains(i, this, &key)? {
            let shown = display(i, &key);
            return Err(argument(&format!("An item with the same key has already been added. Key: {shown}")));
        }
        crate::collections::dictionary_set(i, this, key, value)?;
        Ok(None)
    });
    interp.register_native("System.Collections.IDictionary::get_Item(object)", |i, a| {
        let this = dictionary(i, a)?;
        let key = { let v = arg(i, a, 1)?; unbox_value(i, &v) };
        match crate::collections::dict_get(i, this, &key)? {
            Some(value) => {
                let of = i.told_argument(this, 1);
                Ok(Some(crate::collections::box_for_object(i, value, of)))
            }
            None => Ok(Some(Value::Null)),
        }
    });
    interp.register_native("System.Collections.IDictionary::Contains(object)", |i, a| {
        let this = dictionary(i, a)?;
        let key = { let v = arg(i, a, 1)?; unbox_value(i, &v) };
        Ok(Some(Value::I32(crate::collections::dict_contains(i, this, &key)? as i32)))
    });
    interp.register_native("System.Collections.IList::get_IsReadOnly()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(Value::I32(is_read_only_view(i, this) as i32)))
    });

    interp.register_native(k(format!("{G}.ICollection`1::get_IsReadOnly()")), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let array = i.heap.with::<ClrArray, _>(this, |_| ()).is_some();
        Ok(Some(Value::I32((array || is_read_only_view(i, this)) as i32)))
    });
}

/// Whether it is a `ReadOnlyCollection<T>`, a list by another name here.
pub(crate) fn is_read_only_view(i: &mut Interpreter, h: Handle) -> bool {
    i.type_of(h).is_some_and(|t| i.loader.registry.ty(t).name == "ReadOnlyCollection`1")
}

fn same_assembly(i: &Interpreter, x: &Value, y: &Value) -> bool {
    let id = |v: &Value| v.as_handle().filter(|h| !h.is_null()).map(|h| field(i, h, 0).as_i32().unwrap_or(-1));
    id(x) == id(y)
}

/// An exception's inner exception, whichever shape it has: a runtime-raised
/// `ClrException`, or an object `newobj` built, where slot 1 is
/// `Exception._innerException` — declared, so the same slot in every subclass.
pub fn inner_exception(i: &Interpreter, h: Handle) -> Handle {
    if let Some(inner) = i.heap.with::<ClrException, _>(h, |e| e.inner) {
        return inner;
    }
    i.heap
        .with::<ClrObject, _>(h, |o| o.fields.get(1).and_then(|v| v.as_handle()))
        .flatten()
        .unwrap_or(Handle::NULL)
}

pub(crate) fn exception_with_inner(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    let message = arg_string_or_empty(i, a, 1)?;
    let inner = arg_handle(i, a, 2)?;
    let mut message = Some(message);
    let stored = i.heap.with_mut::<ClrException, _>(this, |e| {
        e.message = message.take().unwrap_or_default();
        e.inner = inner;
    });
    if stored.is_none() {
        let text = message.unwrap_or_default();
        let h = i.alloc_string(&text);
        // Slots 0 and 1 are `Exception`'s own `_message` and
        // `_innerException`, so a subclass's fields start after them.
        i.heap.with_mut::<ClrObject, _>(this, |o| {
            if o.fields.len() < 2 {
                o.fields.resize(2, Value::Null);
            }
            o.fields[0] = Value::Obj(h);
            o.fields[1] = if inner.is_null() { Value::Null } else { Value::Obj(inner) };
        });
    }
    Ok(None)
}


/// Members modern C# reaches for that the libraries Rustzor builds on use:
/// interpolated `StringBuilder.Append`, `string.Create` with a culture,
/// `Array.Clone`, base-n `Convert` parsing and `double.CompareTo`.
fn register_framework_gaps(interp: &mut Interpreter) {
    crate::html::register(interp);
    interp.register_native("System.Net.WebUtility::UrlEncode(string)", |i, a| {
        let Some(text) = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).and_then(|h| i.string_value(h)) else {
            return Ok(Some(Value::Null));
        };
        let mut out = String::new();
        for b in text.bytes() {
            match b {
                b'A'..=b'Z' | b'a'..=b'z' | b'0'..=b'9' | b'-' | b'_' | b'.' | b'!' | b'*' | b'(' | b')' => out.push(b as char),
                b' ' => out.push('+'),
                _ => out.push_str(&format!("%{b:02X}")),
            }
        }
        Ok(Some(string_value(i, &out)))
    });
    interp.register_native("System.Net.WebUtility::UrlDecode(string)", |i, a| {
        let Some(text) = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).and_then(|h| i.string_value(h)) else {
            return Ok(Some(Value::Null));
        };
        let bytes = text.as_bytes();
        let mut out = Vec::with_capacity(bytes.len());
        let mut k = 0;
        while k < bytes.len() {
            match bytes[k] {
                b'+' => out.push(b' '),
                b'%' if k + 2 < bytes.len() => {
                    match u8::from_str_radix(core::str::from_utf8(&bytes[k + 1..k + 3]).unwrap_or(""), 16) {
                        Ok(v) => {
                            out.push(v);
                            k += 2;
                        }
                        Err(_) => out.push(b'%'),
                    }
                }
                c => out.push(c),
            }
            k += 1;
        }
        Ok(Some(string_value(i, &String::from_utf8_lossy(&out))))
    });
    crate::interpolation::register_builder_handler(interp);
    // `sb.Append($"...")` and `sb.AppendLine($"...")` pass the handler by
    // reference; any other single-argument overload without its own binding
    // appends the value's display text.
    fn append_any(i: &mut Interpreter, a: &[Value], newline: bool) -> ExecResult<Option<Value>> {
        let this = arg_handle(i, a, 0)?;
        let value = a.get(1).cloned().unwrap_or(Value::Null);
        if let Some(units) = crate::builder::span_units(i, &value)? {
            crate::strings::builder_append_units(i, this, &units);
            return Ok(Some(Value::Obj(this)));
        }
        let mut text = match &value {
            Value::Ref(_) => crate::interpolation::take_handler_text(i, &value)?,
            other => display(i, other),
        };
        if newline {
            text.push(char::from(10u8));
        }
        crate::strings::builder_append(i, this, &text);
        Ok(Some(Value::Obj(this)))
    }
    interp.register_native("System.Text.StringBuilder::Append/1", |i, a| append_any(i, a, false));
    // Unsigned values share the signed slots; without their own keys a
    // `ulong` above `long.MaxValue` was appended as a negative number.
    interp.register_native("System.Text.StringBuilder::Append(uint)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let text = (arg_i32(i, a, 1)? as u32).to_string();
        crate::strings::builder_append(i, this, &text);
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native("System.Text.StringBuilder::Append(ulong)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let text = (arg_i64(i, a, 1)? as u64).to_string();
        crate::strings::builder_append(i, this, &text);
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native("System.Text.StringBuilder::AppendLine/1", |i, a| append_any(i, a, true));
    // (IFormatProvider, ref handler): the handler was made with the provider.
    interp.register_native("System.Text.StringBuilder::AppendLine/2", |i, a| append_any(i, &[a[0].clone(), a[2].clone()], true));
    interp.register_native("System.Text.StringBuilder::Append(char*,int)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let count = arg_i32(i, a, 2)?;
        if count > 0 {
            let units = crate::spans::units_at(i, &a[1].clone(), 0, count)?;
            crate::strings::builder_append_units(i, this, &units);
        }
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native("System.Text.StringBuilder::Append/2", |i, a| {
        // Append(IFormatProvider, ref handler)
        let this = arg_handle(i, a, 0)?;
        let handler = a.get(2).cloned().unwrap_or(Value::Null);
        let text = crate::interpolation::take_handler_text(i, &handler)?;
        crate::strings::builder_append(i, this, &text);
        Ok(Some(Value::Obj(this)))
    });
    // string.Create(IFormatProvider, ref DefaultInterpolatedStringHandler)
    interp.register_native("System.String::Create/2", |i, a| {
        let handler = a.get(1).cloned().unwrap_or(Value::Null);
        let text = crate::interpolation::take_handler_text(i, &handler)?;
        Ok(Some(string_value(i, &text)))
    });
    // Through the interface: a string is its own copy, and the rest that
    // implements it here natively has a `Clone` of its own.
    interp.register_native("System.ICloneable::Clone()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        if this.is_null() {
            return Err(ExecutionError::null_reference());
        }
        if i.heap.with::<ClrString, _>(this, |_| ()).is_some() {
            return Ok(Some(Value::Obj(this)));
        }
        if let Some(copy) = i.heap.with::<ClrDelegate, _>(this, |d| ClrDelegate { type_id: d.type_id, shown: d.shown, targets: d.targets.clone() }) {
            return Ok(Some(Value::Obj(i.alloc_counted(copy.type_id, copy))));
        }
        let own = match i.heap.with::<ClrArray, _>(this, |_| ()) {
            Some(()) => i.native("System.Array::Clone()"),
            None => i.type_of(this).and_then(|t| i.native(&format!("{}::Clone()", i.loader.registry.ty(t).full_name()))),
        };
        match own {
            Some(clone) => clone(i, a),
            None => Err(ExecutionError::MissingImplementation(format!("Clone() of {}", i.type_name_of(this)))),
        }
    });
    interp.register_native("System.Array::Clone()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let copy = i.heap.with::<ClrArray, _>(this, |arr| arr.clone()).ok_or_else(ExecutionError::null_reference)?;
        Ok(Some(Value::Obj(i.alloc_counted_array(copy))))
    });
    interp.register_native("System.Convert::ToByte(string,int)", |i, a| Ok(Some(Value::I32(parse_radix(i, a)? as u8 as i32))));
    interp.register_native("System.Convert::ToInt16(string,int)", |i, a| Ok(Some(Value::I32(parse_radix(i, a)? as i16 as i32))));
    interp.register_native("System.Convert::ToInt64(string,int)", |i, a| Ok(Some(Value::I64(parse_radix(i, a)?))));
    interp.register_native("System.Convert::ToUInt32(string,int)", |i, a| Ok(Some(Value::I32(parse_radix(i, a)? as u32 as i32))));
    fn compare_f(x: f64, y: f64) -> i32 {
        // .NET orders NaN below everything, and equal to itself.
        match (x.is_nan(), y.is_nan()) {
            (true, true) => 0,
            (true, false) => -1,
            (false, true) => 1,
            _ => if x < y { -1 } else if x > y { 1 } else { 0 },
        }
    }
    interp.register_native("System.Double::CompareTo(double)", |i, a| Ok(Some(Value::I32(compare_f(arg_f64(i, a, 0)?, arg_f64(i, a, 1)?)))));
    interp.register_native("System.Single::CompareTo(float)", |i, a| Ok(Some(Value::I32(compare_f(arg_f64(i, a, 0)?, arg_f64(i, a, 1)?)))));
    interp.register_native("System.Int64::CompareTo(long)", |i, a| Ok(Some(Value::I32(arg_i64(i, a, 0)?.cmp(&arg_i64(i, a, 1)?) as i32))));
    // The narrower and unsigned ones (System.Reflection.Metadata orders
    // handles with uint.CompareTo): compared as unsigned where they are.
    fn unsigned(i: &mut Interpreter, a: &[Value], n: usize, mask: u64) -> rustclr_core::ExecResult<u64> {
        Ok(arg_i64(i, a, n)? as u64 & mask)
    }
    interp.register_native("System.UInt32::CompareTo(uint)", |i, a| Ok(Some(Value::I32(unsigned(i, a, 0, 0xFFFF_FFFF)?.cmp(&unsigned(i, a, 1, 0xFFFF_FFFF)?) as i32))));
    interp.register_native("System.UInt64::CompareTo(ulong)", |i, a| Ok(Some(Value::I32(unsigned(i, a, 0, u64::MAX)?.cmp(&unsigned(i, a, 1, u64::MAX)?) as i32))));
    interp.register_native("System.UInt16::CompareTo(ushort)", |i, a| Ok(Some(Value::I32(unsigned(i, a, 0, 0xFFFF)? as i32 - unsigned(i, a, 1, 0xFFFF)? as i32))));
    interp.register_native("System.Char::CompareTo(char)", |i, a| Ok(Some(Value::I32(unsigned(i, a, 0, 0xFFFF)? as i32 - unsigned(i, a, 1, 0xFFFF)? as i32))));
    interp.register_native("System.Byte::CompareTo(byte)", |i, a| Ok(Some(Value::I32(unsigned(i, a, 0, 0xFF)? as i32 - unsigned(i, a, 1, 0xFF)? as i32))));
    interp.register_native("System.Int16::CompareTo(short)", |i, a| Ok(Some(Value::I32(arg_i64(i, a, 0)? as i16 as i32 - arg_i64(i, a, 1)? as i16 as i32))));
    interp.register_native("System.SByte::CompareTo(sbyte)", |i, a| Ok(Some(Value::I32(arg_i64(i, a, 0)? as i8 as i32 - arg_i64(i, a, 1)? as i8 as i32))));
}

/// A GUID in any of the `D`, `N`, `B` or `P` shapes → the lower-case `D` form.
fn guid_canonical(text: &str) -> Option<String> {
    let digits: String = text
        .trim()
        .trim_matches(|c| c == '{' || c == '}' || c == '(' || c == ')')
        .chars()
        .filter(|c| *c != '-')
        .collect();
    if digits.len() != 32 || !digits.chars().all(|c| c.is_ascii_hexdigit()) {
        return None;
    }
    let d = digits.to_ascii_lowercase();
    Some(format!("{}-{}-{}-{}-{}", &d[0..8], &d[8..12], &d[12..16], &d[16..20], &d[20..32]))
}

/// A GUID's `D` form in the shape `spec` names, or `None` for an unknown spec.
fn guid_format(text: &str, spec: &str) -> Option<String> {
    Some(match spec {
        "" | "D" | "d" => text.to_string(),
        "N" | "n" => text.replace('-', ""),
        "B" | "b" => format!("{{{text}}}"),
        "P" | "p" => format!("({text})"),
        _ => return None,
    })
}

/// Surrogate pairs: how .NET code walks text with emoji in it. Full tier only;
/// the minimal tier keeps `char.ToString` and `StringBuilder`, which already
/// carry surrogates through as code units.
pub(crate) fn register_surrogates(interp: &mut Interpreter) {
    // Surrogate pairs: how .NET code walks text with emoji in it.
    interp.register_native("System.Char::ConvertFromUtf32(int)", |i, a| {
        let code = arg_i32(i, a, 0)? as u32;
        let Some(c) = char::from_u32(code) else {
            return Err(ExecutionError::exception(
                rustclr_core::ClrExceptionKind::ArgumentOutOfRange,
                "A valid UTF32 value is between 0x000000 and 0x10ffff, inclusive, and should not include surrogate codepoint values (0x00d800 ~ 0x00dfff).",
            ));
        };
        Ok(Some(string_value(i, c.encode_utf8(&mut [0; 4]))))
    });
    interp.register_native("System.Char::ConvertToUtf32(char,char)", |i, a| {
        let (hi, lo) = (arg_i32(i, a, 0)? as u32, arg_i32(i, a, 1)? as u32);
        Ok(Some(Value::I32((0x10000 + ((hi - 0xD800) << 10) + (lo - 0xDC00)) as i32)))
    });
    interp.register_native("System.Char::ConvertToUtf32(string,int)", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let at = arg_i32(i, a, 1)? as usize;
        let units = i.heap.with::<rustclr_core::ClrString, _>(h, |s| s.units.clone()).unwrap_or_default();
        let hi = units.get(at).copied().unwrap_or(0) as u32;
        let code = match units.get(at + 1) {
            Some(&lo) if (0xD800..0xDC00).contains(&hi) && (0xDC00..0xE000).contains(&(lo as u32)) => 0x10000 + ((hi - 0xD800) << 10) + (lo as u32 - 0xDC00),
            _ => hi,
        };
        Ok(Some(Value::I32(code as i32)))
    });
    fn unit_at(i: &mut Interpreter, a: &[Value]) -> ExecResult<u32> {
        // (char) or (string, int).
        match arg(i, a, 0)? {
            Value::Obj(h) => {
                let at = arg_i32(i, a, 1)? as usize;
                Ok(i.heap.with::<rustclr_core::ClrString, _>(h, |s| s.units.get(at).copied().unwrap_or(0)).unwrap_or(0) as u32)
            }
            v => Ok(v.as_i32().unwrap_or(0) as u32),
        }
    }
    for (name, lo, hi) in [("IsSurrogate", 0xD800u32, 0xE000u32), ("IsHighSurrogate", 0xD800, 0xDC00), ("IsLowSurrogate", 0xDC00, 0xE000)] {
        for shape in ["(char)", "(string,int)"] {
            let k: &'static str = Box::leak(format!("System.Char::{name}{shape}").into_boxed_str());
            match (lo, hi) {
                (0xD800, 0xE000) => interp.register_native(k, |i, a| { let u = unit_at(i, a)?; Ok(Some(Value::I32((0xD800..0xE000).contains(&u) as i32))) }),
                (0xD800, _) => interp.register_native(k, |i, a| { let u = unit_at(i, a)?; Ok(Some(Value::I32((0xD800..0xDC00).contains(&u) as i32))) }),
                _ => interp.register_native(k, |i, a| { let u = unit_at(i, a)?; Ok(Some(Value::I32((0xDC00..0xE000).contains(&u) as i32))) }),
            }
        }
    }
    interp.register_native("System.Char::IsSurrogatePair(char,char)", |i, a| {
        let (hi, lo) = (arg_i32(i, a, 0)? as u32, arg_i32(i, a, 1)? as u32);
        Ok(Some(Value::I32(((0xD800..0xDC00).contains(&hi) && (0xDC00..0xE000).contains(&lo)) as i32)))
    });
}

/// The `ThrowIf…` guards .NET 6 onward put on the exception types themselves —
/// what library code (`Microsoft.Extensions.*`, Orleans) checks every
/// argument with. The parameter name arrives through
/// `[CallerArgumentExpression]`, so it is already a string here.
fn register_argument_guards(interp: &mut Interpreter) {
    fn null_message(name: &str) -> String {
        format!("Value cannot be null. (Parameter '{name}')")
    }
    interp.register_native("System.ArgumentNullException::ThrowIfNull(object,string)", |i, a| {
        if arg(i, a, 0)?.as_handle().is_none_or(|h| h.is_null()) {
            let name = arg_string_or_empty(i, a, 1)?;
            return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, null_message(&name)));
        }
        Ok(None)
    });
    fn guard_string(i: &mut Interpreter, a: &[Value], whitespace: bool) -> ExecResult<Option<Value>> {
        let name = arg_string_or_empty(i, a, 1)?;
        let value = arg(i, a, 0)?;
        if value.as_handle().is_none_or(|h| h.is_null()) {
            return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, null_message(&name)));
        }
        let text = arg_string_or_empty(i, a, 0)?;
        if text.is_empty() {
            return Err(ExecutionError::exception(
                ClrExceptionKind::Argument,
                format!("The value cannot be an empty string. (Parameter '{name}')"),
            ));
        }
        if whitespace && text.chars().all(char::is_whitespace) {
            return Err(ExecutionError::exception(
                ClrExceptionKind::Argument,
                format!("The value cannot be an empty string or composed entirely of whitespace. (Parameter '{name}')"),
            ));
        }
        Ok(None)
    }
    interp.register_native("System.ArgumentException::ThrowIfNullOrEmpty(string,string)", |i, a| guard_string(i, a, false));
    interp.register_native("System.ArgumentException::ThrowIfNullOrWhiteSpace(string,string)", |i, a| guard_string(i, a, true));
}

/// The little-endian bytes of an array of primitives, as `Buffer` sees them.
fn primitive_bytes(storage: &rustclr_core::ArrayStorage) -> Option<Vec<u8>> {
    use rustclr_core::ArrayStorage as S;
    let mut out = Vec::new();
    macro_rules! le {
        ($v:expr) => {
            for x in $v.iter() {
                out.extend_from_slice(&x.to_le_bytes());
            }
        };
    }
    match storage {
        S::Bool(v) => out.extend(v.iter().map(|b| *b as u8)),
        S::I8(v) => le!(v),
        S::U8(v) => out.extend_from_slice(v),
        S::I16(v) => le!(v),
        S::U16(v) | S::Char(v) => le!(v),
        S::I32(v) => le!(v),
        S::U32(v) => le!(v),
        S::I64(v) => le!(v),
        S::U64(v) => le!(v),
        S::F32(v) => le!(v),
        S::F64(v) => le!(v),
        S::Text(_) => {
            out.resize(storage.len() * 2, 0);
            storage.read_raw(0, &mut out);
        }
        S::Refs(_) | S::Values(_) | S::Native(_) => return None,
    }
    Some(out)
}

/// Writes bytes from [`primitive_bytes`] back into the array.
fn store_primitive_bytes(storage: &mut rustclr_core::ArrayStorage, bytes: &[u8]) {
    use rustclr_core::ArrayStorage as S;
    macro_rules! from_le {
        ($v:expr, $t:ty) => {{
            const W: usize = core::mem::size_of::<$t>();
            for (slot, chunk) in $v.iter_mut().zip(bytes.chunks_exact(W)) {
                let mut raw = [0u8; W];
                raw.copy_from_slice(chunk);
                *slot = <$t>::from_le_bytes(raw);
            }
        }};
    }
    match storage {
        S::Bool(v) => {
            for (slot, b) in v.iter_mut().zip(bytes) {
                *slot = *b != 0;
            }
        }
        S::I8(v) => from_le!(v, i8),
        S::U8(v) => {
            let n = v.len();
            v.copy_from_slice(&bytes[..n]);
        }
        S::I16(v) => from_le!(v, i16),
        S::U16(v) | S::Char(v) => from_le!(v, u16),
        S::I32(v) => from_le!(v, i32),
        S::U32(v) => from_le!(v, u32),
        S::I64(v) => from_le!(v, i64),
        S::U64(v) => from_le!(v, u64),
        S::F32(v) => from_le!(v, f32),
        S::F64(v) => from_le!(v, f64),
        text @ S::Text(_) => {
            text.write_raw(0, &bytes[..bytes.len().min(text.len() * 2)]);
        }
        S::Refs(_) | S::Values(_) | S::Native(_) => {}
    }
}

/// `Array.Copy` between two arrays with the same storage (int[] to int[],
/// object[] to object[], a struct array to the same struct ...): copies only
/// the range, as a slice. The general path turns the *whole* source into a
/// `Vec<Value>` and writes the range back element by element -- copying 16
/// bytes out of a 4 MB buffer boxed four million values. `None` = the storage
/// differs (a widening copy, `object[]` from `string[]` stored as values ...)
/// and the general path decides. Overlapping ranges of one array behave as
/// memmove, which is what .NET promises.
fn copy_same_storage(i: &mut Interpreter, src: Handle, si: usize, dst: Handle, di: usize, len: usize) -> Option<ExecResult<()>> {
    use rustclr_core::ArrayStorage as S;
    macro_rules! piece {
        ($st:expr, $($k:ident),*) => {
            match $st {
                $(S::$k(v) => S::$k(v[si..si + len].to_vec()),)*
                S::Native(_) | S::Text(_) => return None,
            }
        };
    }
    let src_len = i.heap.with::<ClrArray, _>(src, |x| x.len())?;
    if si.checked_add(len).map_or(true, |e| e > src_len) {
        return Some(Err(argument("Source array was not long enough.")));
    }
    let piece = i.heap.with::<ClrArray, _>(src, |x| {
        piece!(&x.storage, Bool, I8, U8, I16, U16, Char, I32, U32, I64, U64, F32, F64, Refs, Values).into()
    })??;
    let done = i.heap.with_mut::<ClrArray, _>(dst, |arr| {
        if di.checked_add(len).map_or(true, |e| e > arr.len()) {
            return Some(Err(argument("Destination array was not long enough.")));
        }
        macro_rules! put {
            ($($k:ident),*) => {
                match (&mut arr.storage, &piece) {
                    $((S::$k(d), S::$k(p)) => { d[di..di + len].clone_from_slice(p); Some(Ok(())) })*
                    _ => None,
                }
            };
        }
        put!(Bool, I8, U8, I16, U16, Char, I32, U32, I64, U64, F32, F64, Refs, Values)
    })?;
    done
}

// ── .NET 11: ordinal casing, `char` with a comparison, `Rune` overloads ─────

/// What a string search looks for: a string, a `char`, or a `Rune` (a struct
/// whose one field is the scalar value), as UTF-16.
fn needle(i: &mut Interpreter, a: &[Value], index: usize) -> ExecResult<Vec<u16>> {
    match arg(i, a, index)? {
        Value::I32(c) => Ok(vec![c as u16]),
        Value::Struct(r) => Ok(rune_units(rune_scalar(&Value::Struct(r)))),
        _ => units(i, a, index),
    }
}

/// The scalar value of a `System.Text.Rune` (RustBCL.Core's struct).
fn rune_scalar(v: &Value) -> u32 {
    match v {
        Value::Struct(r) => r.fields.first().and_then(Value::as_i32).unwrap_or(0xFFFD) as u32,
        Value::I32(c) => *c as u32,
        _ => 0xFFFD,
    }
}

fn rune_units(scalar: u32) -> Vec<u16> {
    let mut buffer = [0u16; 2];
    match char::from_u32(scalar) {
        Some(c) => c.encode_utf16(&mut buffer).to_vec(),
        None => vec![0xFFFD],
    }
}

/// Whether declared parameter `index` is a `StringComparison` — the only way
/// to tell `IndexOf(Rune, StringComparison)` from `IndexOf(Rune, int)`.
fn is_comparison(i: &Interpreter, index: usize) -> bool {
    param_type_name(i, index).as_deref() == Some("System.StringComparison")
}

/// The .NET 11 bindings below, behind the `net11` feature (off on a board).
#[cfg(feature = "net11")]
mod net11_text {
    use super::*;

    /// The simple uppercase mapping `OrdinalIgnoreCase` uses: one UTF-16 unit
    /// for one, and no mapping from outside ASCII into it — `ı` and `ſ` stay
    /// themselves, because `OrdinalIgnoreCase` must never equate them with `I`
    /// and `S`. A character whose full mapping expands (`ß` → `SS`) keeps
    /// itself, except the Greek letters with ypogegrammeni, whose simple mapping
    /// is the titlecase form.
    pub(crate) fn upper_ordinal(unit: u16) -> u16 {
        if unit < 128 {
            return (unit as u8).to_ascii_uppercase() as u16;
        }
        match unit {
            0x0131 | 0x017F => return unit,
            0x1F80..=0x1F87 | 0x1F90..=0x1F97 | 0x1FA0..=0x1FA7 => return unit + 8,
            0x1FB3 | 0x1FC3 | 0x1FF3 => return unit + 9,
            _ => {}
        }
        match char::from_u32(unit as u32) {
            Some(c) => {
                let mut upper = c.to_uppercase();
                match (upper.next(), upper.next()) {
                    (Some(u), None) if (u as u32) < 0x10000 && (u as u32 >= 128) => u as u16,
                    _ => unit,
                }
            }
            None => unit,
        }
    }

    /// The lowercase counterpart: `İ` stays itself, for the same reason.
    pub(crate) fn lower_ordinal(unit: u16) -> u16 {
        if unit == 0x0130 || unit == 0x212A {
            return unit;
        }
        let lower = fold(unit);
        if unit >= 128 && lower < 128 {
            unit
        } else {
            lower
        }
    }

    fn map_units(i: &mut Interpreter, a: &[Value], map: fn(u16) -> u16) -> ExecResult<Option<Value>> {
        let original = arg(i, a, 0)?;
        let source = units(i, a, 0)?;
        let mapped: Vec<u16> = source.iter().map(|u| map(*u)).collect();
        // Unchanged text returns the same instance, as .NET does.
        if mapped == source {
            return Ok(Some(original));
        }
        Ok(Some(string_from_units(i, mapped)))
    }

    pub(super) fn register_ordinal_and_rune(interp: &mut Interpreter) {
        const S: &str = "System.String";
        let key = |m: &str| k(format!("{S}::{m}"));
        interp.register_native(key("ToUpperOrdinal()"), |i, a| map_units(i, a, upper_ordinal));
        interp.register_native(key("ToLowerOrdinal()"), |i, a| map_units(i, a, lower_ordinal));
        interp.register_native("System.Text.Rune::UpperOrdinal(char)", |i, a| {
            Ok(Some(Value::I32(upper_ordinal(arg_i32(i, a, 0)? as u16) as i32)))
        });
        interp.register_native("System.Text.Rune::LowerOrdinal(char)", |i, a| {
            Ok(Some(Value::I32(lower_ordinal(arg_i32(i, a, 0)? as u16) as i32)))
        });
        interp.register_native("System.Char::ToUpperOrdinal(char)", |i, a| {
            Ok(Some(Value::I32(upper_ordinal(arg_i32(i, a, 0)? as u16) as i32)))
        });
        interp.register_native("System.Char::ToLowerOrdinal(char)", |i, a| {
            Ok(Some(Value::I32(lower_ordinal(arg_i32(i, a, 0)? as u16) as i32)))
        });
        // `c.Equals(other, StringComparison)`.
        interp.register_native("System.Char::Equals/2", |i, a| {
            let (x, y) = (arg_i32(i, a, 0)? as u16, arg_i32(i, a, 1)? as u16);
            let equal = if ignores_case(arg_i32(i, a, 2)?) { upper_ordinal(x) == upper_ordinal(y) } else { x == y };
            Ok(Some(Value::I32(equal as i32)))
        });

        // The one-argument `Rune` overloads: `(string)` and `(char)` have exact keys.
        interp.register_native(key("Contains/1"), |i, a| {
            let (s, n) = (units(i, a, 0)?, needle(i, a, 1)?);
            Ok(Some(Value::I32((find_units(&s, &n, 0, false) >= 0) as i32)))
        });
        interp.register_native(key("IndexOf/1"), |i, a| {
            let (s, n) = (units(i, a, 0)?, needle(i, a, 1)?);
            Ok(Some(Value::I32(find_units(&s, &n, 0, false))))
        });
        interp.register_native(key("LastIndexOf/1"), |i, a| {
            let (s, n) = (units(i, a, 0)?, needle(i, a, 1)?);
            let start = s.len() as i32 - 1;
            last_index_of_string(&s, &n, start, start + 1, false)
        });
        interp.register_native(key("StartsWith/1"), |i, a| {
            let (s, p) = (units(i, a, 0)?, needle(i, a, 1)?);
            Ok(Some(Value::I32(s.starts_with(&p) as i32)))
        });
        interp.register_native(key("EndsWith/1"), |i, a| {
            let (s, p) = (units(i, a, 0)?, needle(i, a, 1)?);
            Ok(Some(Value::I32(s.ends_with(&p) as i32)))
        });
        // Replace(Rune, Rune): `(char, char)` and `(string, string)` have exact keys.
        interp.register_native(key("Replace/2"), |i, a| {
            let original = arg(i, a, 0)?;
            let (s, from, to) = (units(i, a, 0)?, needle(i, a, 1)?, needle(i, a, 2)?);
            let mut out = Vec::with_capacity(s.len());
            let mut at = 0;
            let mut changed = false;
            while at < s.len() {
                if s[at..].starts_with(&from) {
                    out.extend_from_slice(&to);
                    at += from.len();
                    changed = true;
                } else {
                    out.push(s[at]);
                    at += 1;
                }
            }
            Ok(Some(if changed { string_from_units(i, out) } else { original }))
        });
        for (name, front, back) in [("Trim/1", true, true), ("TrimStart/1", true, false), ("TrimEnd/1", false, true)] {
            let f: rustclr_core::NativeFn = match (front, back) {
                (true, true) => |i, a| trim_rune(i, a, true, true),
                (true, false) => |i, a| trim_rune(i, a, true, false),
                _ => |i, a| trim_rune(i, a, false, true),
            };
            interp.register_native(key(name), f);
        }

        interp.register_native("System.Runtime.CompilerServices.RuntimeFeature::get_IsMultithreadingSupported()", |_, _| {
            Ok(Some(Value::I32(cfg!(feature = "threads") as i32)))
        });
    }

    fn trim_rune(i: &mut Interpreter, a: &[Value], front: bool, back: bool) -> ExecResult<Option<Value>> {
        let original = arg(i, a, 0)?;
        let (s, r) = (units(i, a, 0)?, needle(i, a, 1)?);
        let (mut start, mut end) = (0, s.len());
        while front && end - start >= r.len() && s[start..end].starts_with(&r) {
            start += r.len();
        }
        while back && end - start >= r.len() && s[start..end].ends_with(&r) {
            end -= r.len();
        }
        if (start, end) == (0, s.len()) {
            return Ok(Some(original));
        }
        Ok(Some(string_from_units(i, s[start..end].to_vec())))
    }
}

pub(crate) fn parse_radix(i: &mut Interpreter, a: &[Value]) -> ExecResult<i64> {
    let s = arg_string(i, a, 0)?;
    let base = arg_i32(i, a, 1)? as u32;
    let digits = s.trim().trim_start_matches("0x").trim_start_matches("0X");
    i64::from_str_radix(digits, base).map_err(|_| bad_format(&s))
}

/// The text a program's own `ICustomFormatter` makes, when the provider is a
/// class of the program's: a culture never has one.
fn custom_format(i: &mut Interpreter, provider: &Value, format: &str, values: &[Value]) -> ExecResult<Option<Value>> {
    let Some(h) = provider.as_handle().filter(|h| !h.is_null()) else { return Ok(None) };
    let own = i.type_of(h).is_some_and(|t| !i.loader.is_framework_type(t));
    if !own || i.loader.type_or_offer("System.ICustomFormatter")?.is_none() {
        return Ok(None);
    }
    let object = i.loader.core().object;
    let text = string_value(i, format);
    let array = i.alloc_array(object, values.len());
    i.with_roots(&[text.clone(), Value::Obj(array)], |i| {
        for (n, v) in values.iter().enumerate() {
            let v = crate::collections::box_for_object(i, v.clone(), None);
            i.heap.with_mut::<ClrArray, _>(array, |x| x.storage.set(n, &v));
        }
        crate::gaps::forward_static(i, "System.ConvertObjects", "Custom", vec![provider.clone(), text.clone(), Value::Obj(array)], false)
    })
    .map(|v| v.filter(|v| !matches!(v, Value::Null)))
}

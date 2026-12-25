//! Shared helpers for native BCL methods.

use rustclr_core::{
    ClrArray, ClrBox, ClrException, ClrObject, ClrString, ExecResult, ExecutionError, Interpreter,
    Primitive, TypeKind, Value,
};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

/// Reads argument `i`, dereferencing a managed pointer if one was passed.
///
/// C# calls instance methods on value types through `ldloca`, so `this` for
/// `Int32.ToString()` arrives as a `&`, not a value.
pub fn arg(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<Value> {
    let Some(v) = args.get(i) else {
        return Ok(Value::Null);
    };
    match v {
        Value::Ref(r) => interp.load_indirect_public(r.clone()),
        other => Ok(other.clone()),
    }
}

/// Reads argument `i` as a string, treating `null` as an error.
pub fn arg_string(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<String> {
    let v = arg(interp, args, i)?;
    match &v {
        Value::Obj(h) => interp
            .string_value(*h)
            .ok_or_else(|| ExecutionError::exception(
                rustclr_core::ClrExceptionKind::ArgumentNull,
                "Value cannot be null.",
            )),
        Value::Null => Err(ExecutionError::exception(
            rustclr_core::ClrExceptionKind::ArgumentNull,
            "Value cannot be null.",
        )),
        _ => Ok(display(interp, &v)),
    }
}

/// Reads argument `i` as a string, mapping `null` to the empty string.
pub fn arg_string_or_empty(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<String> {
    let v = arg(interp, args, i)?;
    Ok(match &v {
        Value::Obj(h) => interp.string_value(*h).unwrap_or_default(),
        _ => String::new(),
    })
}

pub fn arg_i32(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<i32> {
    Ok(arg(interp, args, i)?.as_i32().unwrap_or(0))
}

pub fn arg_i64(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<i64> {
    Ok(arg(interp, args, i)?.as_i64().unwrap_or(0))
}

pub fn arg_f64(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<f64> {
    let v = arg(interp, args, i)?;
    Ok(match v {
        Value::F(f) => f,
        other => other.as_i64().unwrap_or(0) as f64,
    })
}

pub fn arg_bool(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<bool> {
    Ok(arg(interp, args, i)?.is_truthy())
}

pub fn arg_handle(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<Handle> {
    Ok(arg(interp, args, i)?.as_handle().unwrap_or(Handle::NULL))
}

/// The line terminator `Console.WriteLine` and `Environment.NewLine` emit.
///
/// .NET uses CRLF on Windows and LF elsewhere. Writing a bare LF everywhere
/// would make RustCLR's output differ from the reference runtime on Windows —
/// which a byte-for-byte diff of the two catches immediately.
pub const NEWLINE: &str = if cfg!(windows) { "\r\n" } else { "\n" };

/// Wraps a Rust string as a managed string value.
pub fn string_value(interp: &mut Interpreter, s: &str) -> Value {
    Value::Obj(interp.alloc_string(s))
}

/// Renders a value the way `Object.ToString` would.
///
/// For a managed object with an overridden `ToString`, this calls it; the
/// result is what `Console.WriteLine(object)` and string concatenation need.
pub fn display(interp: &mut Interpreter, v: &Value) -> String {
    match v {
        Value::Null => String::new(),
        Value::I32(i) if *i < 0 => crate::culture::plain(i.to_string()),
        Value::I64(i) if *i < 0 => crate::culture::plain(i.to_string()),
        Value::I32(i) => i.to_string(),
        Value::I64(i) => i.to_string(),
        Value::NativeInt(i) => i.to_string(),
        Value::F(f) => crate::culture::plain(format_double(*f)),
        Value::FnPtr(..) | Value::Ptr(_) => interp.in_an_integer(v.clone()).as_i64().unwrap_or(0).to_string(),
        Value::Ref(r) => match interp.load_indirect_public(r.clone()) {
            Ok(inner) => display(interp, &inner),
            Err(_) => String::new(),
        },
        // `int?` prints its value, or nothing when it has none.
        Value::Struct(s) if interp.loader.registry.ty(s.type_id).full_name() == "System.Nullable`1" => {
            if s.fields.first().map(|f| f.is_truthy()).unwrap_or(false) {
                let inner = s.fields.get(1).cloned().unwrap_or(Value::Null);
                display(interp, &inner)
            } else {
                String::new()
            }
        }
        Value::Struct(_) if crate::decimal::is_decimal(interp, v) => crate::culture::plain(crate::decimal::decode(v).plain()),
        // `(1, true)` prints as `(1, True)`: each element through its own
        // type, so a `bool` or `char` in an int slot shows as itself, and an
        // eight-element tuple's `Rest` continues the list.
        Value::Struct(s) if interp.loader.registry.ty(s.type_id).full_name().starts_with("System.ValueTuple`") => {
            format!("({})", tuple_elements(interp, s.type_id, &s.fields))
        }
        // A struct's own `ToString` — every `record struct` has one — runs
        // with `this` pointing at a copy in a one-slot cell, as `newobj` does
        // for a struct constructor.
        Value::Struct(s) => {
            let type_id = s.type_id;
            if let Some(method) = find_override(interp, type_id, "ToString") {
                let object_type = interp.loader.core().object;
                let mut cell = rustclr_core::ClrObject::new(object_type, 1);
                cell.fields[0] = v.clone();
                let cell = interp.alloc_clr_object(cell);
                let this = Value::Ref(rustclr_core::ByRef::Field { object: cell, slot: 0 });
                if let Ok(Some(Value::Obj(result))) = interp.invoke(method, vec![this]) {
                    if let Some(text) = interp.string_value(result) {
                        return text;
                    }
                }
            }
            if let Some(text) = own_text(interp, type_id, v) {
                return text;
            }
            interp.loader.registry.ty(type_id).full_name()
        }
        Value::Obj(h) => display_handle(interp, *h),
    }
}

/// What the C# of a framework type says of a value: `1..^2`.
fn own_text(interp: &mut Interpreter, ty: rustclr_core::TypeId, v: &Value) -> Option<String> {
    let method = interp.loader.own_override(ty, "ToString")?;
    match interp.invoke(method, vec![v.clone()]) {
        Ok(Some(Value::Obj(text))) => interp.string_value(text),
        _ => None,
    }
}

/// [`display`] for a value of type `ty`, when that is known.
pub(crate) fn display_as(interp: &mut Interpreter, v: &Value, ty: Option<rustclr_core::TypeId>) -> String {
    match (ty, v) {
        (Some(t), Value::I32(_) | Value::I64(_) | Value::F(_)) if interp.loader.registry.ty(t).kind.is_value_like() => {
            let boxed = interp.box_value(t, v.clone());
            display_handle(interp, boxed)
        }
        // The value of a `T?` is a `T`.
        (Some(t), Value::Struct(s)) if interp.loader.registry.ty(t).name == "Nullable`1" => {
            let of = interp.loader.registry.ty(t).generic_args.first().copied();
            match s.fields.first().is_some_and(|f| f.is_truthy()) {
                true => display_as(interp, &s.fields.get(1).cloned().unwrap_or(Value::Null), of),
                false => String::new(),
            }
        }
        _ => display(interp, v),
    }
}

fn tuple_elements(interp: &mut Interpreter, type_id: rustclr_core::TypeId, fields: &[Value]) -> String {
    let types = interp.loader.registry.ty(type_id).generic_args.clone();
    let mut parts = Vec::with_capacity(fields.len());
    for (n, field) in fields.iter().enumerate() {
        let ty = types.get(n).copied();
        // The eighth slot of `ValueTuple`8` is the rest of the tuple.
        if n == 7 {
            if let Value::Struct(rest) = field {
                if interp.loader.registry.ty(rest.type_id).full_name().starts_with("System.ValueTuple`") {
                    let rest = rest.clone();
                    parts.push(tuple_elements(interp, rest.type_id, &rest.fields));
                    continue;
                }
            }
        }
        parts.push(display_as(interp, field, ty));
    }
    parts.join(", ")
}

fn display_handle(interp: &mut Interpreter, h: Handle) -> String {
    if h.is_null() {
        return String::new();
    }
    if let Some(s) = interp.string_value(h) {
        return s;
    }
    // A boxed primitive prints as its payload.
    // Each of these copies what it needs out before consulting the loader, so
    // no borrow into the heap is live across another call.
    if let Some((inner, type_id)) =
        interp.heap.with::<ClrBox, _>(h, |b| (b.value.clone(), b.type_id))
    {
        if interp.loader.registry.ty(type_id).kind == TypeKind::Enum {
            return crate::extras::enum_name(interp, type_id, inner.as_i64().unwrap_or(0));
        }
        // Dates and durations are tick counts in a slot; print them as such.
        match interp.loader.registry.ty(type_id).full_name().as_str() {
            "System.DateTime" => return crate::datetime::text(interp, inner.as_i64().unwrap_or(0), ""),
            "System.TimeSpan" => return crate::format::format_timespan(inner.as_i64().unwrap_or(0), ""),
            #[cfg(not(managed_core))]
            "System.DateTimeOffset" => return crate::extras::format_datetimeoffset(interp, inner.as_i64().unwrap_or(0), ""),
            // A char and a bool share the int32 slot; the box says which.
            // Half a surrogate pair has no Rust `char`, so it shows as U+FFFD.
            "System.Char" => {
                return char::from_u32(inner.as_i32().unwrap_or(0) as u32).unwrap_or('\u{fffd}').to_string();
            }
            "System.Boolean" => return if inner.is_truthy() { "True".into() } else { "False".into() },
            // Kept as a double, whose own digits are more than it has.
            "System.Single" => return crate::culture::plain(format_single(inner.as_f64().unwrap_or(0.0) as f32)),
            "System.UInt32" => return (inner.as_i32().unwrap_or(0) as u32).to_string(),
            "System.UInt64" | "System.UIntPtr" => return (inner.as_i64().unwrap_or(0) as u64).to_string(),
            _ => {}
        }
        if let Some(text) = own_text(interp, type_id, &inner) {
            return text;
        }
        return display(interp, &inner);
    }
    if interp.heap.with::<ClrException, _>(h, |_| ()).is_some() {
        return crate::runtime::exception_text(interp, h);
    }
    if let Some(element_type) = interp.heap.with::<ClrArray, _>(h, |a| a.element_type) {
        let element = interp.loader.registry.ty(element_type).full_name();
        return format!("{element}[]");
    }

    if let Some(named) = interp.type_from_object(h) {
        return crate::reflection::type_text(interp, named);
    }

    // A managed object may override ToString; call it when it does.
    if let Some(type_id) = interp.type_of(h) {
        // A StringBuilder has no IL; its ToString is its text.
        if interp.loader.registry.ty(type_id).full_name() == "System.Text.StringBuilder" {
            let inner = interp.heap.with::<rustclr_core::ClrObject, _>(h, |o| o.fields.first().cloned()).flatten();
            return match inner {
                Some(Value::Obj(s)) if !s.is_null() => interp.string_value(s).unwrap_or_default(),
                _ => String::new(),
            };
        }
        if interp.loader.registry.ty(type_id).full_name() == "System.Uri" {
            return crate::uri::text(interp, h);
        }
        if interp.loader.registry.ty(type_id).full_name() == "System.Collections.Generic.KeyValuePair`2" {
            let (k, v) = (crate::collections::field(interp, h, 0), crate::collections::field(interp, h, 1));
            return crate::collections::pair_text(interp, h, &k, &v);
        }
        if let Some(method) = find_override(interp, type_id, "ToString") {
            if let Ok(Some(Value::Obj(result))) = interp.invoke(method, vec![Value::Obj(h)]) {
                if let Some(s) = interp.string_value(result) {
                    return s;
                }
            }
        }
        if interp.loader.registry.base_chain(type_id).any(|t| t == interp.loader.core().exception) {
            return crate::runtime::exception_text(interp, h);
        }
        // What a type written in Rust says of itself: a `ParameterInfo`, a
        // `Match`.
        let own = interp.loader.registry.base_chain(type_id).find_map(|t| {
            let ty = interp.loader.registry.ty(t);
            if ty.is_named("System", "Object") { None } else { interp.native(&format!("{}::ToString()", ty.full_name())) }
        });
        if let Some(to_string) = own {
            if let Ok(Some(Value::Obj(text))) = to_string(interp, &[Value::Obj(h)]) {
                if let Some(s) = interp.string_value(text) {
                    return s;
                }
            }
        }
        if let Some(text) = own_text(interp, type_id, &Value::Obj(h)) {
            return text;
        }
        let exact = interp.exact_type_of(h).unwrap_or(type_id);
        return crate::reflection::type_text(interp, exact);
    }
    "System.Object".into()
}

/// `value.ToString(spec, null)` of a type written in C# that is `IFormattable`.
/// `None` when it has no such method, or that failed.
pub(crate) fn format_managed(interp: &mut Interpreter, value: &Value, spec: &str) -> Option<String> {
    let (type_id, this) = match value {
        Value::Struct(s) => {
            let object_type = interp.loader.core().object;
            let mut cell = rustclr_core::ClrObject::new(object_type, 1);
            cell.fields[0] = value.clone();
            let cell = interp.alloc_clr_object(cell);
            (s.type_id, Value::Ref(rustclr_core::ByRef::Field { object: cell, slot: 0 }))
        }
        Value::Obj(h) if !h.is_null() => (interp.type_of(*h)?, value.clone()),
        _ => return None,
    };
    let registry = &interp.loader.registry;
    let method = registry.base_chain(type_id).find_map(|t| {
        registry.ty(t).methods.iter().copied().find(|m| {
            let info = registry.method(*m);
            matches!(info.name.as_str(), "ToString" | "System.IFormattable.ToString")
                && info.signature.params.len() == 2
                && info.is_virtual()
                && matches!(info.kind, rustclr_core::MethodKind::Il(_))
        })
    })?;
    let spec = string_value(interp, spec);
    match interp.invoke(method, vec![this, spec, Value::Null]) {
        Ok(Some(Value::Obj(text))) => interp.string_value(text),
        _ => None,
    }
}

/// Finds a user-declared override of a method without parameters, if any.
pub(crate) fn find_override(
    interp: &Interpreter,
    type_id: rustclr_core::TypeId,
    name: &str,
) -> Option<rustclr_core::MethodId> {
    interp.loader.registry.overriding(type_id, |info| {
        info.name == name && info.signature.params.is_empty() && matches!(info.kind, rustclr_core::MethodKind::Il(_))
    })
}

/// Formats a double the way .NET's default `ToString()` does: shortest
/// round-trippable form, with no trailing `.0` for integral values.
///
/// The part that is easy to miss is **when .NET switches to scientific
/// notation**, because Rust never does. `2.9199043183325557e-10` prints here as
/// `0.00000000029199043183325557` and on .NET as `2.9199043183325557E-10`, and
/// a program that prints a small residual — a solver reporting `f(x)`, say —
/// disagrees on every line without either runtime being wrong about the value.
///
/// .NET's rule: fixed-point while the decimal exponent is in `[-4, 17)`,
/// scientific outside it, with the exponent signed and at least two digits.
/// Those bounds were read off the reference runtime rather than reasoned about
/// — the first attempt guessed 15 and `1e15` disagreed.
pub fn format_double(f: f64) -> String {
    if f.is_nan() {
        return "NaN".into();
    }
    if f.is_infinite() {
        return if f > 0.0 { "∞".into() } else { "-∞".into() };
    }
    if f == 0.0 && f.is_sign_negative() {
        return "-0".into();
    }
    if f == crate::fmath::trunc(f) && crate::fmath::abs(f) < 1e15 {
        return format!("{}", f as i64);
    }
    match scientific_parts(&format!("{f:e}")) {
        Some((mantissa, exponent)) if !(-4..17).contains(&exponent) => {
            dotnet_scientific(&mantissa, exponent)
        }
        _ => format!("{f}"),
    }
}

/// Splits Rust's `{:e}` rendering into its mantissa and decimal exponent.
///
/// Rust writes `2.9199043183325557e-10`; .NET wants those two halves put back
/// together differently.
fn scientific_parts(rendered: &str) -> Option<(String, i32)> {
    let at = rendered.find('e')?;
    let mantissa = rendered[..at].to_string();
    let exponent = rendered[at + 1..].parse::<i32>().ok()?;
    Some((mantissa, exponent))
}

/// `2.9199043183325557` and `-10` become `2.9199043183325557E-10`.
///
/// Capital `E`, an explicit sign, and at least two exponent digits — all three
/// are what .NET emits, and all three show up in a byte-for-byte comparison.
fn dotnet_scientific(mantissa: &str, exponent: i32) -> String {
    let sign = if exponent < 0 { '-' } else { '+' };
    let magnitude = exponent.unsigned_abs();
    format!("{mantissa}E{sign}{magnitude:02}")
}

/// Formats a float, which .NET renders with single precision.
pub fn format_single(f: f32) -> String {
    if f.is_nan() {
        return "NaN".into();
    }
    if f.is_infinite() {
        return if f > 0.0 { "∞".into() } else { "-∞".into() };
    }
    if f == 0.0 && f.is_sign_negative() {
        return "-0".into();
    }
    if f == crate::fmath::trunc_f32(f) && crate::fmath::abs_f32(f) < 1e7 {
        return format!("{}", f as i64);
    }
    // Same switch as `format_double`, at the narrower band single precision
    // uses: .NET keeps `1e8` fixed and takes `1e9` to scientific.
    match scientific_parts(&format!("{f:e}")) {
        Some((mantissa, exponent)) if !(-4..9).contains(&exponent) => {
            dotnet_scientific(&mantissa, exponent)
        }
        _ => format!("{f}"),
    }
}

/// Allocates a managed `char[]` from a string.
pub fn char_array(interp: &mut Interpreter, s: &str) -> Handle {
    char_array_of(interp, s.encode_utf16().collect())
}

/// [`char_array`] of UTF-16 units, paired or not.
pub fn char_array_of(interp: &mut Interpreter, units: Vec<u16>) -> Handle {
    let char_type = interp.loader.primitive_type(Primitive::Char);
    let array = interp.alloc_array(char_type, units.len());
    interp.heap.with_mut::<ClrArray, _>(array, |a| {
        for (i, u) in units.iter().enumerate() {
            a.storage.set(i, &Value::I32(*u as i32));
        }
    });
    array
}

/// Allocates a managed `string[]`.
pub fn string_array(interp: &mut Interpreter, items: &[String]) -> Handle {
    let string_type = interp.loader.core().string;
    let array = interp.alloc_array(string_type, items.len());
    for (i, s) in items.iter().enumerate() {
        let h = interp.alloc_string(s);
        interp.heap.with_mut::<ClrArray, _>(array, |a| {
            a.storage.set(i, &Value::Obj(h));
        });
    }
    array
}

/// Reads a managed array into a vector of values.
pub fn array_values(interp: &Interpreter, h: Handle) -> Vec<Value> {
    interp
        .heap
        .with::<ClrArray, _>(h, |a| (0..a.len()).filter_map(|i| a.storage.get(i)).collect())
        .unwrap_or_default()
}

/// `count` characters from `at` on of a `char[]`, taken out as they are: a
/// reader makes every line from a piece of a buffer of thousands. `None` when
/// they are not all there.
pub fn char_range(interp: &Interpreter, h: Handle, at: i32, count: i32) -> Option<Vec<u16>> {
    let (at, count) = (usize::try_from(at).ok()?, usize::try_from(count).ok()?);
    let range = at..at.checked_add(count)?;
    interp.heap.with::<ClrArray, _>(h, |a| match &a.storage {
        rustclr_core::ArrayStorage::Char(v) | rustclr_core::ArrayStorage::U16(v) => v.get(range).map(<[u16]>::to_vec),
        other if range.end <= other.len() => Some(range.map(|n| other.get(n).and_then(|v| v.as_i32()).unwrap_or(0) as u16).collect()),
        _ => None,
    })?
}

/// All characters of a `char[]`; none of what is no array.
pub fn chars_of(interp: &Interpreter, h: Handle) -> Vec<u16> {
    let count = interp.heap.with::<ClrArray, _>(h, |a| a.len()).unwrap_or(0);
    char_range(interp, h, 0, count as i32).unwrap_or_default()
}

/// Throws `ArgumentOutOfRangeException`.
pub fn out_of_range(param: &str) -> ExecutionError {
    ExecutionError::exception(
        rustclr_core::ClrExceptionKind::ArgumentOutOfRange,
        format!("Specified argument was out of the range of valid values. (Parameter '{param}')"),
    )
}

/// Throws `FormatException`.
pub fn bad_format(what: &str) -> ExecutionError {
    ExecutionError::exception(
        rustclr_core::ClrExceptionKind::Format,
        format!("The input string '{what}' was not in a correct format."),
    )
}

/// Reads the field values of a plain managed object, for diagnostics.
pub fn object_fields(interp: &Interpreter, h: Handle) -> Vec<Value> {
    interp
        .heap.with::<ClrObject, _>(h, |o| o.fields.to_vec())
        .unwrap_or_default()
}

/// Reads a managed string handle, or the empty string when it is not one.
pub fn read_string(interp: &Interpreter, h: Handle) -> String {
    interp
        .heap.with::<ClrString, _>(h, |s| s.to_rust_string())
        .unwrap_or_default()
}

/// Blocks for `ms` milliseconds.
///
/// With `std` this parks the thread. Without it there is no scheduler to park
/// in, so it spins on the host's monotonic clock — which is what a board with
/// one core and no OS actually does, and why [`Host::monotonic_millis`] is part
/// of the trait rather than an `std` detail.
///
/// [`Host::monotonic_millis`]: rustclr_core::Host::monotonic_millis
pub fn sleep_millis(interp: &mut Interpreter, ms: u64) {
    #[cfg(feature = "threads")]
    {
        // Inside `blocking`, which matters twice. A sleeping thread reaches no
        // safe point, so a collection would otherwise wait out the whole sleep
        // for it — and with several threads asleep, every collection stalls.
        // It also tells the pool it has lost a worker, so queued work is not
        // stuck behind something that is only sleeping.
        interp.blocking(|_| rustclr_thread::thread::sleep(rustclr_thread::time::Duration::from_millis(ms)));
    }
    #[cfg(not(feature = "threads"))]
    {
        let start = interp.host.monotonic_millis();
        while interp.host.monotonic_millis().wrapping_sub(start) < ms {
            core::hint::spin_loop();
        }
    }
}

/// Allocates a managed `byte[]`.
///
/// The storage is `ArrayStorage::U8`, so the bytes land in the array's own
/// representation rather than a boxed value per element — which matters when
/// a driver hands back a 4 KB block read.
pub fn byte_array(interp: &mut Interpreter, bytes: &[u8]) -> Handle {
    let byte_type = interp.loader.primitive_type(Primitive::Byte);
    let array = interp.alloc_array(byte_type, bytes.len());
    interp.heap.with_mut::<ClrArray, _>(array, |a| {
        if let rustclr_core::ArrayStorage::U8(v) = &mut a.storage {
            v.copy_from_slice(bytes);
        } else {
            for (i, b) in bytes.iter().enumerate() {
                a.storage.set(i, &Value::I32(*b as i32));
            }
        }
    });
    array
}

/// How long the `byte[]` in argument `i` is.
pub fn arg_byte_count(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<usize> {
    let handle = arg_handle(interp, args, i)?;
    Ok(interp.heap.with::<ClrArray, _>(handle, |a| a.len()).unwrap_or(0))
}

/// `count` bytes from `at` on of the `byte[]` in argument `i`; the caller has
/// checked that they are there. A reader takes four bytes at a time out of a
/// buffer of megabytes: [`arg_bytes`] would copy it whole each time.
pub fn arg_byte_range(interp: &mut Interpreter, args: &[Value], i: usize, at: usize, count: usize) -> ExecResult<Vec<u8>> {
    let handle = arg_handle(interp, args, i)?;
    let mut out = vec![0; count];
    interp.heap.with::<ClrArray, _>(handle, |a| a.storage.read_raw(at, &mut out));
    Ok(out)
}

/// Reads argument `i` as a `byte[]`. A `null` array reads as empty, which is
/// what a zero-length write means to every bus.
pub fn arg_bytes(interp: &mut Interpreter, args: &[Value], i: usize) -> ExecResult<Vec<u8>> {
    let handle = arg_handle(interp, args, i)?;
    if handle.is_null() {
        return Ok(Vec::new());
    }
    Ok(interp
        .heap
        .with::<ClrArray, _>(handle, |a| match &a.storage {
            rustclr_core::ArrayStorage::U8(v) => v.clone(),
            other => (0..other.len())
                .map(|i| other.get(i).and_then(|v| v.as_i32()).unwrap_or(0) as u8)
                .collect(),
        })
        .unwrap_or_default())
}

/// Copies `bytes` into an existing managed `byte[]`, returning how many landed.
///
/// The caller's buffer bounds the copy: a driver that returned more than was
/// asked for would be a buffer overrun in a runtime whose reason for existing
/// is that it does not have those.
pub fn fill_byte_array(interp: &mut Interpreter, target: Handle, bytes: &[u8]) -> usize {
    if target.is_null() {
        return 0;
    }
    interp
        .heap
        .with_mut::<ClrArray, _>(target, |a| {
            let n = bytes.len().min(a.storage.len());
            if let rustclr_core::ArrayStorage::U8(v) = &mut a.storage {
                v[..n].copy_from_slice(&bytes[..n]);
            } else {
                for i in 0..n {
                    a.storage.set(i, &Value::I32(bytes[i] as i32));
                }
            }
            n
        })
        .unwrap_or(0)
}

/// A spin lock: works with and without threads, with and without std.
pub(crate) struct Locked<T> {
    busy: core::sync::atomic::AtomicBool,
    value: core::cell::UnsafeCell<T>,
}
unsafe impl<T: Send> Sync for Locked<T> {}

impl<T> Locked<T> {
    pub(crate) const fn new(v: T) -> Self {
        Locked { busy: core::sync::atomic::AtomicBool::new(false), value: core::cell::UnsafeCell::new(v) }
    }
    pub(crate) fn with<R>(&self, f: impl FnOnce(&mut T) -> R) -> R {
        #[cfg(target_has_atomic = "8")]
        while self.busy.compare_exchange(false, true, core::sync::atomic::Ordering::Acquire, core::sync::atomic::Ordering::Relaxed).is_err() {
            core::hint::spin_loop();
        }
        // A core without the instruction (ESP32-C3, Cortex-M0) runs one thread.
        #[cfg(not(target_has_atomic = "8"))]
        assert!(!self.busy.load(core::sync::atomic::Ordering::Relaxed), "a lock taken twice");
        #[cfg(not(target_has_atomic = "8"))]
        self.busy.store(true, core::sync::atomic::Ordering::Relaxed);
        // SAFETY: the flag gives this closure exclusive access.
        let r = f(unsafe { &mut *self.value.get() });
        self.busy.store(false, core::sync::atomic::Ordering::Release);
        r
    }
}

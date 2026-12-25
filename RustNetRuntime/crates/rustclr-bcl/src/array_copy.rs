//! `Array.Copy`, `CopyTo` and `Resize`: which array may be copied into which,
//! and only the range that was asked for.
//!
//! The rules are .NET's (`CanAssignArrayType`). Numbers may become wider ones,
//! or the same width with another sign; a value goes into an array of what it
//! can be boxed as and comes out of one; references are cast one by one when
//! the arrays' types do not promise the answer. Everything else is an
//! `ArrayTypeMismatchException` before anything is written.

use crate::extras::{argument, copy_same_storage};
use crate::prelude::*;
use crate::support::arg;
use rustclr_core::types::{Primitive, TypeId, TypeKind};
use rustclr_core::{ArrayStorage, ClrArray, ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

/// What copying an element takes.
#[derive(Clone, Copy, PartialEq)]
enum How {
    /// Nothing: the elements are of the same kind.
    AsIs,
    /// A number of another type.
    Number(Primitive, Primitive),
    Box(TypeId),
    Unbox(TypeId),
    Cast(TypeId),
}

/// An array argument, which may not be null.
fn array(i: &mut Interpreter, a: &[Value], index: usize, name: &str) -> ExecResult<Handle> {
    match arg(i, a, index)?.as_handle() {
        Some(h) if !h.is_null() => Ok(h),
        _ => Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, format!("Value cannot be null. (Parameter '{name}')"))),
    }
}

/// An index or a length, `int` or `long`, which may not be negative.
fn place(i: &mut Interpreter, a: &[Value], index: usize, name: &str) -> ExecResult<usize> {
    let n = arg(i, a, index)?.as_i64().unwrap_or(0);
    if n < 0 {
        let what = if name == "length" { "be a non-negative value" } else { "be greater than or equal to '0'" };
        return Err(ExecutionError::exception(
            ClrExceptionKind::ArgumentOutOfRange,
            format!("{name} ('{n}') must {what}. (Parameter '{name}')\nActual value was {n}."),
        ));
    }
    Ok(n as usize)
}

pub(crate) fn register(interp: &mut Interpreter) {
    for name in ["System.Array::Copy/3", "System.Array::Copy/5", "System.Array::ConstrainedCopy/5"] {
        interp.register_native(name, |i, a| {
            let ranges = a.len() > 3;
            let src = array(i, a, 0, "sourceArray")?;
            let dst = array(i, a, if ranges { 2 } else { 1 }, "destinationArray")?;
            let len = place(i, a, a.len() - 1, "length")?;
            let (si, di) = if ranges { (place(i, a, 1, "sourceIndex")?, place(i, a, 3, "destinationIndex")?) } else { (0, 0) };
            copy(i, src, si, dst, di, len)?;
            Ok(None)
        });
    }
    // `array.CopyTo(destination, index)`: the whole array into `destination`
    // from `index` (what `ICollection.CopyTo` reaches on an array).
    interp.register_native("System.Array::CopyTo/2", |i, a| {
        let src = array(i, a, 0, "sourceArray")?;
        let dst = array(i, a, 1, "destinationArray")?;
        let di = place(i, a, 2, "destinationIndex")?;
        let len = i.heap.with::<ClrArray, _>(src, |x| x.len()).unwrap_or(0);
        copy(i, src, 0, dst, di, len)?;
        Ok(None)
    });
}

/// Copies `len` elements. Overlapping ranges of one array behave as memmove.
pub(crate) fn copy(i: &mut Interpreter, src: Handle, si: usize, dst: Handle, di: usize, len: usize) -> ExecResult<()> {
    let of = |x: &ClrArray| (x.element_type, matches!(x.storage, ArrayStorage::Values(_)), x.len(), x.dimensions.len());
    let (Some(from), Some(to)) = (i.heap.with::<ClrArray, _>(src, of), i.heap.with::<ClrArray, _>(dst, of)) else {
        return Err(argument("Object must be an array."));
    };
    if from.3.max(1) != to.3.max(1) {
        return Err(ExecutionError::exception(
            ClrExceptionKind::Managed("System.RankException".into()),
            "The specified arrays must have the same number of dimensions.",
        ));
    }
    // An array a native made may hold values and not know of what type.
    let vague = |i: &Interpreter, (t, values, ..): (TypeId, bool, usize, usize)| {
        !t.is_valid() || values && !i.loader.registry.ty(t).kind.is_value_like()
    };
    let how = if from.0 == to.0 || vague(i, from) || vague(i, to) { How::AsIs } else { rule(i, from.0, to.0)? };
    if si.checked_add(len).is_none_or(|end| end > from.2) {
        return Err(argument("Source array was not long enough. Check the source index, length, and the array's lower bounds. (Parameter 'sourceArray')"));
    }
    if di.checked_add(len).is_none_or(|end| end > to.2) {
        return Err(argument("Destination array was not long enough. Check the destination index, length, and the array's lower bounds. (Parameter 'destinationArray')"));
    }
    if len == 0 {
        return Ok(());
    }
    match how {
        How::AsIs => {
            if copy_same_storage(i, src, si, dst, di, len) {
                return Ok(());
            }
        }
        How::Number(s, d) if s.size() == d.size() && !matches!(d, Primitive::Single | Primitive::Double) => {
            let mut bytes = vec![0; len * s.size()];
            let read = i.heap.with::<ClrArray, _>(src, |x| x.storage.read_raw(si * s.size(), &mut bytes)) == Some(true);
            if read && i.heap.with_mut::<ClrArray, _>(dst, |x| x.storage.write_raw(di * s.size(), &bytes)) == Some(true) {
                return Ok(());
            }
        }
        _ => {}
    }
    let values = i.heap.with::<ClrArray, _>(src, |x| (si..si + len).filter_map(|n| x.storage.get(n)).collect::<Vec<_>>()).unwrap_or_default();
    for (n, v) in values.into_iter().enumerate() {
        let v = match how {
            How::AsIs => v,
            How::Number(from, to) => widened(v, from, to),
            How::Box(t) => boxed(i, t, v),
            How::Unbox(t) => match v.as_handle() {
                // Null is a `T?` without a value, and no other value.
                Some(h) if !h.is_null() || i.loader.registry.ty(t).is_named("System", "Nullable`1") => i.unbox_value(h, t).map_err(|_| no_cast())?,
                Some(_) => return Err(no_cast()),
                None => v,
            },
            How::Cast(t) => match v.as_handle().filter(|h| !h.is_null()) {
                Some(h) if !i.type_of(h).is_none_or(|actual| i.is_instance(h, actual, t)) => return Err(no_cast()),
                _ => v,
            },
        };
        i.heap.with_mut::<ClrArray, _>(dst, |x| x.storage.set(di + n, &v));
    }
    Ok(())
}

fn no_cast() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::InvalidCast, "At least one element in the source array could not be cast down to the destination array type.")
}

fn rule(i: &mut Interpreter, from: TypeId, to: TypeId) -> ExecResult<How> {
    let mismatch = || {
        Err(ExecutionError::exception(
            ClrExceptionKind::Managed("System.ArrayTypeMismatchException".into()),
            "Source array type cannot be assigned to destination array type.",
        ))
    };
    if i.loader.registry.same_type(from, to) {
        return Ok(How::AsIs);
    }
    let (s, d) = (i.loader.registry.ty(from), i.loader.registry.ty(to));
    let (source, target) = (s.kind, d.kind);
    // A `T?` implements nothing, whatever its `T` does.
    let nullable = |t: &rustclr_core::types::RuntimeType| t.is_named("System", "Nullable`1");
    if nullable(s) && target == TypeKind::Interface || nullable(d) && source == TypeKind::Interface {
        return mismatch();
    }
    Ok(match (source.is_value_like(), target.is_value_like()) {
        (true, true) => match (i.image_primitive(from), i.image_primitive(to)) {
            (Some(p), Some(q)) if p == q => How::AsIs,
            (Some(p), Some(q)) if widens(p, q) => How::Number(p, q),
            (None, None) if s.full_name() == d.full_name() => How::AsIs,
            _ => return mismatch(),
        },
        (true, false) => {
            // An interface a framework type has may not be known here.
            let taken = target == TypeKind::Interface || i.loader.registry.base_chain(from).any(|t| i.loader.registry.same_type(t, to)) || to == i.loader.core().object;
            if !taken {
                return mismatch();
            }
            How::Box(from)
        }
        (false, true) => {
            let enumeration = target == TypeKind::Enum;
            let held = match source {
                TypeKind::Interface => true,
                _ if from == i.loader.core().object || s.is_named("System", "ValueType") => true,
                _ => enumeration && s.is_named("System", "Enum"),
            };
            if !held {
                return mismatch();
            }
            How::Unbox(to)
        }
        (false, false) => {
            let below = |a: TypeId, b: TypeId| b == i.loader.core().object || i.loader.registry.base_chain(a).any(|t| i.loader.registry.same_type(t, b));
            if below(from, to) {
                How::AsIs
            } else if below(to, from) || source != TypeKind::Class && source != TypeKind::String || target != TypeKind::Class && target != TypeKind::String {
                How::Cast(to)
            } else {
                return mismatch();
            }
        }
    })
}

/// Whether an array of `from` may be copied into one of `to`.
fn widens(from: Primitive, to: Primitive) -> bool {
    use Primitive as P;
    match from {
        P::Boolean | P::Void => false,
        P::Char => matches!(to, P::UInt16 | P::Int32 | P::UInt32 | P::Int64 | P::UInt64 | P::Single | P::Double),
        P::SByte => matches!(to, P::Byte | P::Int16 | P::Int32 | P::Int64 | P::Single | P::Double),
        P::Byte => !matches!(to, P::Boolean | P::IntPtr | P::UIntPtr | P::Void),
        P::Int16 => matches!(to, P::UInt16 | P::Int32 | P::Int64 | P::Single | P::Double),
        P::UInt16 => matches!(to, P::Char | P::Int16 | P::Int32 | P::UInt32 | P::Int64 | P::UInt64 | P::Single | P::Double),
        P::Int32 => matches!(to, P::UInt32 | P::Int64 | P::Single | P::Double),
        P::UInt32 => matches!(to, P::Int32 | P::Int64 | P::UInt64 | P::Single | P::Double),
        P::Int64 => matches!(to, P::UInt64 | P::Single | P::Double),
        P::UInt64 => matches!(to, P::Int64 | P::Single | P::Double),
        P::Single => to == P::Double,
        P::Double => false,
        P::IntPtr => to == P::UIntPtr,
        P::UIntPtr => to == P::IntPtr,
    }
}

fn widened(v: Value, from: Primitive, to: Primitive) -> Value {
    use Primitive as P;
    let n = match (&v, from) {
        (Value::F(_), _) => return v,
        // The evaluation stack does not say that these are unsigned.
        (Value::I32(n), P::UInt32) => *n as u32 as i128,
        (Value::I64(n) | Value::NativeInt(n), P::UInt64) => *n as u64 as i128,
        _ => v.as_i64().unwrap_or(0) as i128,
    };
    match to {
        P::Single => Value::F(n as f32 as f64),
        P::Double => Value::F(n as f64),
        P::Int64 | P::UInt64 | P::IntPtr | P::UIntPtr => Value::I64(n as i64),
        _ => Value::I32(n as i32),
    }
}

/// `v` of the type `t` as an object; a `T?` is boxed as its `T`, or null.
fn boxed(i: &mut Interpreter, t: TypeId, v: Value) -> Value {
    let ty = i.loader.registry.ty(t);
    if let (true, Some(inner), Value::Struct(s)) = (ty.is_named("System", "Nullable`1"), ty.generic_args.first().copied(), &v) {
        if !s.fields.first().is_some_and(Value::is_truthy) {
            return Value::Null;
        }
        let inner_value = s.fields.get(1).cloned().unwrap_or(Value::Null);
        return Value::Obj(i.box_value(inner, inner_value));
    }
    Value::Obj(i.box_value(t, v))
}

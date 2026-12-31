//! `System.Object`, `System.Environment`, `System.GC`, `System.Array`,
//! diagnostics and time.

use crate::collections::{field, set_field};
use crate::support::*;
use rustclr_core::{ClrArray, ClrException, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

pub fn register(interp: &mut Interpreter) {
    register_object(interp);
    register_compiler_services(interp);
    register_exceptions(interp);
    register_environment(interp);
    register_gc(interp);
    register_array(interp);
    register_time(interp);
    register_random(interp);
}

/// The C# a framework type has for a member of `Object`, and what to call it
/// on: what a box holds.
fn own_method(i: &mut Interpreter, h: Handle, name: &'static str) -> Option<(rustclr_core::MethodId, Value)> {
    let ty = i.type_of(h).filter(|t| *t != i.loader.core().object)?;
    let method = i.loader.own_override(ty, name)?;
    let held = i.heap.with::<rustclr_core::ClrBox, _>(h, |b| b.value.clone());
    Some((method, held.unwrap_or(Value::Obj(h))))
}

fn register_object(interp: &mut Interpreter) {
    // Every constructor chain ends here.
    interp.register_native("System.Object::.ctor()", |_i, _a| Ok(None));
    interp.register_native("System.ValueType::.ctor()", |_i, _a| Ok(None));

    for name in ["System.Object::ToString()", "System.Enum::ToString()"] {
    interp.register_native(name, |i, a| {
        let v = arg(i, a, 0)?;
        let s = display(i, &v);
        Ok(Some(string_value(i, &s)))
    });
    }
    // A boxed value (an enum, a struct without its own overrides) hashes and
    // compares by what it holds, as ValueType and Enum do on .NET; anything
    // else by identity.
    for name in ["System.Object::GetHashCode()", "System.Enum::GetHashCode()"] {
    interp.register_native(name, |i, a| {
        let h = arg_handle(i, a, 0)?;
        if let Some((method, this)) = own_method(i, h, "GetHashCode") {
            return i.invoke(method, vec![this]);
        }
        let boxed = i.heap.with::<rustclr_core::ClrBox, _>(h, |b| (b.type_id, b.value.clone()));
        if let Some(code) = boxed.as_ref().and_then(|(t, v)| crate::codes::code(i, &i.loader.registry.ty(*t).full_name(), v)) {
            return Ok(Some(Value::I32(code)));
        }
        Ok(Some(Value::I32(match boxed.map(|(_, v)| v) {
            Some(Value::I32(v)) => v,
            Some(Value::I64(v)) | Some(Value::NativeInt(v)) => (v as i32) ^ ((v >> 32) as i32),
            Some(v) => crate::equality::hash(i, &v)? as i32,
            None => match crate::equality::held_hash(i, &Value::Obj(h))? {
                Some(all) => all as i32,
                None => match crate::extras::delegate_hash(i, h) {
                    Some(all) => (all ^ (all >> 32)) as i32,
                    None => h.identity_hash(),
                },
            },
        })))
    });
    }
    // `Enum` has its own too: `ValueType`'s stand before `Object`'s.
    for name in ["System.Object::Equals(object)", "System.Enum::Equals(object)"] {
    interp.register_native(name, |i, a| {
        let x = arg_handle(i, a, 0)?;
        let y = arg_handle(i, a, 1)?;
        if x == y {
            return Ok(Some(Value::I32(1)));
        }
        if let Some((method, this)) = own_method(i, x, "Equals") {
            return i.invoke(method, vec![this, Value::Obj(y)]);
        }
        if !x.is_null() && !y.is_null() {
            if let Some(answer) = crate::equality::held_equal(i, &Value::Obj(x), &Value::Obj(y))? {
                let same = match (i.told_type_of(x), i.told_type_of(y)) {
                    (Some(a), Some(b)) => a == b,
                    _ => true,
                };
                return Ok(Some(Value::I32((answer && same) as i32)));
            }
        }
        if crate::extras::delegate_targets(i, &Value::Obj(x)).is_some() {
            return Ok(Some(Value::I32(crate::extras::delegates_equal(i, &Value::Obj(x), &Value::Obj(y)) as i32)));
        }
        let left = i.heap.with::<rustclr_core::ClrBox, _>(x, |b| (b.type_id, b.value.clone()));
        let right = i.heap.with::<rustclr_core::ClrBox, _>(y, |b| (b.type_id, b.value.clone()));
        Ok(Some(Value::I32(match (left, right) {
            (Some((tx, vx)), Some((ty, vy))) => (tx == ty && crate::equality::equal(i, &vx, &vy)?) as i32,
            _ => 0,
        })))
    });
    }
    // `base.Equals(other)` in a struct that has its own: field by field.
    interp.register_native("System.ValueType::Equals(object)", |i, a| {
        let (x, y) = (arg(i, a, 0)?, arg_handle(i, a, 1)?);
        let opened = |i: &Interpreter, h: Handle| i.heap.with::<rustclr_core::ClrBox, _>(h, |b| (b.type_id, b.value.clone()));
        let x = match x {
            Value::Obj(h) => opened(i, h),
            Value::Struct(s) => Some((s.type_id, Value::Struct(s))),
            _ => None,
        };
        let (Some((tx, x)), Some((ty, y))) = (x, opened(i, y)) else { return Ok(Some(Value::I32(0))) };
        if !i.loader.registry.same_type(tx, ty) {
            return Ok(Some(Value::I32(0)));
        }
        let same = match (&x, &y) {
            (Value::Struct(p), Value::Struct(q)) if !crate::decimal::is_decimal(i, &x) => {
                let mut same = p.fields.len() == q.fields.len();
                for (p, q) in p.fields.iter().zip(q.fields.iter()) {
                    same = same && crate::equality::equal(i, p, q)?;
                }
                same
            }
            _ => crate::equality::equal(i, &x, &y)?,
        };
        Ok(Some(Value::I32(same as i32)))
    });
    interp.register_native("System.Object::ReferenceEquals(object,object)", |i, a| {
        let x = arg_handle(i, a, 0)?;
        let y = arg_handle(i, a, 1)?;
        Ok(Some(Value::I32((x == y) as i32)))
    });
    // Whether every argument of a `dynamic` operation is of the type it was
    // decided for: once an operation, for all of them.
    interp.register_native("Microsoft.CSharp.RuntimeBinder.Known::Same/3", |i, a| {
        let (types, values, any) = (arg_handle(i, a, 0)?, arg_handle(i, a, 1)?, arg_handle(i, a, 2)?);
        let count = i.heap.with::<rustclr_core::ClrArray, _>(types, |x| x.len()).unwrap_or(0);
        for n in 0..count {
            let slot = |i: &Interpreter, of: Handle| i.heap.with::<rustclr_core::ClrArray, _>(of, |x| x.storage.get(n)).flatten().and_then(|v| v.as_handle()).unwrap_or(Handle::NULL);
            let wanted = slot(i, types);
            if wanted == any {
                continue;
            }
            let value = slot(i, values);
            let got = if value.is_null() { Handle::NULL } else { i.seen_type_of(value).map_or(Handle::NULL, |t| i.type_object(t)) };
            if got != wanted {
                return Ok(Some(Value::I32(0)));
            }
        }
        Ok(Some(Value::I32(1)))
    });
    // `Type.GetType()` hides Object's (`new`), so C# binds a call on a Type
    // to it: the same answer.
    for name in ["System.Object::GetType()", "System.Type::GetType()"] {
    interp.register_native(name, |i, a| {
        let value = arg(i, a, 0)?;
        // A boxed value reports the type it holds, not `System.Object`.
        let type_id = match &value {
            Value::Obj(h) if !h.is_null() => i.seen_type_of(*h),
            Value::I32(_) => Some(i.loader.primitive_type(rustclr_core::Primitive::Int32)),
            Value::I64(_) => Some(i.loader.primitive_type(rustclr_core::Primitive::Int64)),
            Value::F(_) => Some(i.loader.primitive_type(rustclr_core::Primitive::Double)),
            Value::Struct(s) => Some(s.type_id),
            _ => return Err(rustclr_core::ExecutionError::null_reference()),
        };
        let Some(type_id) = type_id else {
            return Err(rustclr_core::ExecutionError::null_reference());
        };
        Ok(Some(Value::Obj(i.type_object(type_id))))
    });
    }
}

/// `int[]` or `int[,]`, of an object that is one.
pub(crate) fn array_type(i: &mut Interpreter, h: Handle) -> Option<rustclr_core::TypeId> {
    let (element, rank) = i.heap.with::<rustclr_core::ClrArray, _>(h, |arr| (arr.element_type, arr.dimensions.len()))?;
    Some(if rank > 1 { i.loader.grid_type_of(element, rank as u32) } else { i.loader.array_type_of(element) })
}

/// `System.Runtime.CompilerServices.RuntimeHelpers`.
fn register_compiler_services(interp: &mut Interpreter) {
    // Roslyn compiles `new int[] { 1, 2, 3 }` into an empty array plus a call
    // to `InitializeArray`, with the element bytes stored as a field RVA in the
    // image. The parameter types are framework classes, so the arity key is the
    // one that binds reliably here.
    interp.register_native(
        "System.Runtime.CompilerServices.RuntimeHelpers::InitializeArray/2",
        initialize_array,
    );
    // By identity, whatever the object overrides.
    interp.register_native("System.Runtime.CompilerServices.RuntimeHelpers::GetHashCode/1", |_i, a| {
        Ok(Some(Value::I32(match a.first() {
            Some(Value::Obj(h)) if !h.is_null() => h.identity_hash(),
            _ => 0,
        })))
    });
    interp.register_native("System.Runtime.CompilerServices.RuntimeHelpers::RunClassConstructor/1", |_i, _a| {
        Ok(None)
    });
    interp.register_native(
        "System.Runtime.CompilerServices.RuntimeHelpers::get_OffsetToStringData()",
        |_i, _a| Ok(Some(Value::I32(rustclr_core::interp::OFFSET_TO_STRING_DATA as i32))),
    );
    // A record's generated `PrintMembers` calls this before recursing. It is a
    // guard, not an operation: on .NET it throws if the native stack is nearly
    // exhausted. RustCLR's interpreter has no native stack to exhaust — managed
    // recursion is bounded by an explicit frame budget that raises
    // `StackOverflowException` — so the guarantee already holds and there is
    // nothing to do here.
    interp.register_native(
        "System.Runtime.CompilerServices.RuntimeHelpers::EnsureSufficientExecutionStack()",
        |_i, _a| Ok(None),
    );
}

/// Copies a field's RVA blob into an array, honouring the element width.
fn initialize_array(
    interp: &mut Interpreter,
    args: &[Value],
) -> rustclr_core::ExecResult<Option<Value>> {
    let array = arg_handle(interp, args, 0)?;
    let raw_token = arg(interp, args, 1)?.as_i64().unwrap_or(0) as u32;
    let token = rustclr_core::metadata::Token(raw_token);

    let Some(assembly) = interp.current_assembly() else {
        return Ok(None);
    };
    let Some(data) = interp
        .loader
        .field_initial_data(assembly, token)
        .map(|d| d.to_vec())
    else {
        // No blob means the array is already zero-initialised, which is the
        // correct result for `new int[3]`.
        return Ok(None);
    };

    // An enum array keeps its elements as stack values, so the blob is read
    // at the width and sign of the enum's underlying type.
    let element = interp.heap.with::<ClrArray, _>(array, |a| a.element_type);
    let underlying = element.and_then(|t| enum_underlying(interp, t));
    interp.heap.with_mut::<ClrArray, _>(array, |a| match (&mut a.storage, underlying) {
        (rustclr_core::ArrayStorage::Values(values), Some(p)) => copy_enum_data(values, p, &data),
        (storage, _) => copy_initial_data(storage, &data),
    });
    Ok(None)
}

/// The integer type an enum is stored as: recorded for the framework's enums,
/// read from the `value__` field's signature for the program's own.
pub(crate) fn enum_underlying(interp: &Interpreter, ty: rustclr_core::types::TypeId) -> Option<rustclr_core::types::Primitive> {
    use rustclr_core::metadata::TypeSig as T;
    use rustclr_core::types::{Primitive as P, TypeKind};
    let registry = &interp.loader.registry;
    let runtime = registry.ty(ty);
    if runtime.underlying.is_some() || runtime.kind != TypeKind::Enum {
        return runtime.underlying;
    }
    let field = runtime.instance_fields.first()?;
    Some(match registry.field(*field).signature.unwrap_modifiers() {
        T::I1 => P::SByte,
        T::U1 => P::Byte,
        T::Boolean => P::Boolean,
        T::I2 => P::Int16,
        T::U2 => P::UInt16,
        T::Char => P::Char,
        T::U4 => P::UInt32,
        T::I8 => P::Int64,
        T::U8 => P::UInt64,
        _ => P::Int32,
    })
}

/// Writes little-endian image bytes into an enum array's value slots.
pub(crate) fn copy_enum_data(values: &mut [Value], underlying: rustclr_core::types::Primitive, data: &[u8]) {
    use rustclr_core::types::Primitive as P;
    let width = match underlying {
        P::SByte | P::Byte | P::Boolean => 1,
        P::Int16 | P::UInt16 | P::Char => 2,
        P::Int64 | P::UInt64 => 8,
        _ => 4,
    };
    for (index, slot) in values.iter_mut().enumerate() {
        let Some(c) = data.get(index * width..index * width + width) else { break };
        *slot = match underlying {
            P::SByte => Value::I32(c[0] as i8 as i32),
            P::Byte | P::Boolean => Value::I32(c[0] as i32),
            P::Int16 => Value::I32(i16::from_le_bytes([c[0], c[1]]) as i32),
            P::UInt16 | P::Char => Value::I32(u16::from_le_bytes([c[0], c[1]]) as i32),
            P::Int64 | P::UInt64 => Value::I64(i64::from_le_bytes([c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7]])),
            _ => Value::I32(i32::from_le_bytes([c[0], c[1], c[2], c[3]])),
        };
    }
}

/// Writes little-endian image bytes into typed array storage.
pub(crate) fn copy_initial_data(storage: &mut rustclr_core::ArrayStorage, data: &[u8]) {
    use rustclr_core::ArrayStorage as S;

    macro_rules! fill {
        ($vec:expr, $width:expr, $decode:expr) => {{
            let width: usize = $width;
            let decode: fn(&[u8]) -> _ = $decode;
            for (index, slot) in $vec.iter_mut().enumerate() {
                let start = index * width;
                match data.get(start..start + width) {
                    Some(chunk) => *slot = decode(chunk),
                    // A short blob leaves the remaining elements at zero.
                    None => break,
                }
            }
        }};
    }

    match storage {
        S::Bool(v) => fill!(v, 1, |c| c[0] != 0),
        S::I8(v) => fill!(v, 1, |c| c[0] as i8),
        S::U8(v) => fill!(v, 1, |c| c[0]),
        S::I16(v) => fill!(v, 2, |c| i16::from_le_bytes([c[0], c[1]])),
        S::U16(v) | S::Char(v) => fill!(v, 2, |c| u16::from_le_bytes([c[0], c[1]])),
        S::I32(v) => fill!(v, 4, |c| i32::from_le_bytes([c[0], c[1], c[2], c[3]])),
        S::U32(v) => fill!(v, 4, |c| u32::from_le_bytes([c[0], c[1], c[2], c[3]])),
        S::I64(v) => fill!(v, 8, |c| i64::from_le_bytes([
            c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7]
        ])),
        S::U64(v) => fill!(v, 8, |c| u64::from_le_bytes([
            c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7]
        ])),
        S::F32(v) => fill!(v, 4, |c| f32::from_le_bytes([c[0], c[1], c[2], c[3]])),
        S::F64(v) => fill!(v, 8, |c| f64::from_le_bytes([
            c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7]
        ])),
        // Reference elements are never initialised this way; enum elements
        // are handled by `copy_enum_data`.
        S::Refs(_) | S::Values(_) | S::Native(_) | S::Text(_) => {}
    }
}

fn register_exceptions(interp: &mut Interpreter) {
    // Exception constructors, in the shapes user code actually calls.
    interp.register_native("System.Exception::.ctor()", |_i, _a| Ok(None));
    interp.register_native("System.Exception::.ctor(string)", |i, a| {
        set_exception_message(i, a)
    });
    interp.register_native("System.Exception::get_Message()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let message = exception_message(i, h);
        Ok(Some(string_value(i, &message)))
    });
    interp.register_native("System.Exception::get_StackTrace()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let trace = i.exception_trace(h, false);
        // Null, until it is thrown.
        Ok(Some(if trace.is_empty() { Value::Null } else { string_value(i, &trace.join(NEWLINE)) }))
    });
    // "Type: message", then the stack where it was thrown, as .NET prints it.
    // A page logging an unhandled exception is often all there is to go on.
    interp.register_native("System.Exception::ToString()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let text = exception_text(i, h);
        Ok(Some(string_value(i, &text)))
    });

    argument_ctors!(interp, "System.ArgumentException", "Value does not fall within the expected range.", false);
    argument_ctors!(interp, "System.ArgumentNullException", "Value cannot be null.", true);
    argument_ctors!(interp, "System.ArgumentOutOfRangeException", "Specified argument was out of the range of valid values.", true);
    for name in [
        "System.InvalidOperationException",
        "System.NotSupportedException",
        "System.NotImplementedException",
        "System.FormatException",
        "System.ApplicationException",
        "System.SystemException",
        "System.IO.IOException",
    ] {
        register_exception_ctors(interp, name);
    }
}

/// Constructors for the exceptions collections, tasks and the concurrency
/// types throw.
///
/// Registered by the full install, not with the rest: the minimal tier has
/// none of the code that throws these, and on a board every binding is RAM —
/// eighteen of them pushed the console subset 1.3 KB past its threshold.
pub(crate) fn register_concurrency_exceptions(interp: &mut Interpreter) {
    for name in [
        "System.Collections.Generic.KeyNotFoundException",
        "System.TimeoutException",
        "System.OperationCanceledException",
        "System.Threading.Tasks.TaskCanceledException",
        "System.AggregateException",
    ] {
        register_exception_ctors(interp, name);
    }
    register_aggregate_exception(interp);
    register_object_disposed(interp);
}

/// `ObjectDisposedException`, whose single string is the *object name* and
/// whose two-string constructor takes the name first, then the message.
/// .NET appends the name on its own line: `Cannot access a disposed object.
/// Object name: 'Stream'.`
fn register_object_disposed(interp: &mut Interpreter) {
    const DEFAULT: &str = "Cannot access a disposed object.";
    fn named(message: &str, object: &str) -> String {
        if object.is_empty() {
            String::from(message)
        } else {
            format!("{message}
Object name: '{object}'.")
        }
    }
    interp.register_native("System.ObjectDisposedException::.ctor()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        store_exception_message(i, this, String::from(DEFAULT));
        Ok(None)
    });
    interp.register_native("System.ObjectDisposedException::.ctor(string)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let object = arg_string_or_empty(i, a, 1)?;
        store_exception_message(i, this, named(DEFAULT, &object));
        Ok(None)
    });
    interp.register_native("System.ObjectDisposedException::.ctor/2", |i, a| {
        // `(objectName, message)`, or `(message, innerException)`.
        let second_is_text = arg(i, a, 2)?
            .as_handle()
            .is_some_and(|h| !h.is_null() && i.heap.with::<rustclr_core::ClrString, _>(h, |_| ()).is_some());
        if !second_is_text && !matches!(arg(i, a, 2)?, Value::Null) {
            return crate::extras::exception_with_inner(i, a);
        }
        let this = arg_handle(i, a, 0)?;
        let object = arg_string_or_empty(i, a, 1)?;
        let message = arg_string_or_empty(i, a, 2)?;
        let message = if message.is_empty() { String::from(DEFAULT) } else { message };
        store_exception_message(i, this, named(&message, &object));
        Ok(None)
    });
}

/// Slot of a framework exception built with `newobj` that holds an
/// `AggregateException`'s list. Slot 0 is the message, slot 1 the inner
/// exception — see `exception_with_inner` — and slot 2 the stack trace.
const AGGREGATE_LIST: usize = 3;

/// `AggregateException`: one exception standing for several.
///
/// Its constructors take the inner exceptions as one exception, an array, or
/// any `IEnumerable<Exception>`, and all of them arrive here by arity, so the
/// second argument is told apart by what it is. The message is .NET's: the
/// given text followed by each inner message in parentheses.
fn register_aggregate_exception(interp: &mut Interpreter) {
    const DEFAULT: &str = "One or more errors occurred.";
    interp.register_native("System.AggregateException::.ctor()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        build_aggregate(i, this, DEFAULT.into(), Vec::new())?;
        Ok(None)
    });
    interp.register_native("System.AggregateException::.ctor/1", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let arg = arg(i, a, 1)?;
        if is_string(i, &arg) {
            let message = arg_string_or_empty(i, a, 1)?;
            build_aggregate(i, this, message, Vec::new())?;
        } else {
            let inner = exceptions_in(i, &arg)?;
            build_aggregate(i, this, DEFAULT.into(), inner)?;
        }
        Ok(None)
    });
    interp.register_native("System.AggregateException::.ctor/2", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let message = arg_string_or_empty(i, a, 1)?;
        let arg = arg(i, a, 2)?;
        let inner = exceptions_in(i, &arg)?;
        build_aggregate(i, this, message, inner)?;
        Ok(None)
    });
    interp.register_native("System.AggregateException::get_InnerExceptions()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let inner = aggregate_inner(i, this);
        Ok(Some(crate::collections::new_list(i, inner.into_iter().map(Value::Obj).collect())))
    });
    interp.register_native("System.AggregateException::Flatten()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let mut flat = Vec::new();
        let mut pending = aggregate_inner(i, this);
        pending.reverse();
        while let Some(e) = pending.pop() {
            if i.type_name_of(e) == "System.AggregateException" {
                let mut nested = aggregate_inner(i, e);
                nested.reverse();
                pending.extend(nested);
            } else {
                flat.push(e);
            }
        }
        let Some(type_id) = i.loader.registry.find_type_by_name("System.AggregateException") else {
            return Err(rustclr_core::ExecutionError::MissingImplementation("AggregateException".into()));
        };
        let base = exception_message(i, this);
        // The flattened exception keeps the original's own text, without the
        // parenthesised inner messages it appended.
        let own = base.split(" (").next().unwrap_or(&base).to_string();
        let result = i.alloc_object(type_id);
        build_aggregate(i, result, own, flat)?;
        Ok(Some(Value::Obj(result)))
    });
}

fn is_string(interp: &Interpreter, value: &Value) -> bool {
    value.as_handle().is_some_and(|h| interp.heap.with::<rustclr_core::ClrString, _>(h, |_| ()).is_some())
}

/// The exceptions a constructor argument names: one exception, an array of
/// them, or any sequence.
pub(crate) fn exceptions_in(interp: &mut Interpreter, value: &Value) -> rustclr_core::ExecResult<Vec<Handle>> {
    let Some(handle) = value.as_handle().filter(|h| !h.is_null()) else {
        return Err(rustclr_core::ExecutionError::exception(
            rustclr_core::ClrExceptionKind::ArgumentNull,
            "Value cannot be null. (Parameter 'innerExceptions')",
        ));
    };
    if interp.heap.with::<ClrArray, _>(handle, |_| ()).is_some() {
        return Ok(crate::collections::elements(interp, handle).iter().filter_map(|v| v.as_handle()).collect());
    }
    let type_name = interp.type_name_of(handle);
    if type_name.starts_with("System.Collections.Generic.List`1") {
        let items = crate::collections::list_items(interp, handle);
        return Ok(crate::collections::elements(interp, items).iter().filter_map(|v| v.as_handle()).collect());
    }
    // Anything else that is an exception is the single-inner overload.
    let is_exception = interp
        .type_of(handle)
        .is_some_and(|t| interp.loader.registry.base_chain(t).any(|b| b == interp.loader.core().exception));
    if is_exception {
        return Ok(alloc::vec![handle]);
    }
    Ok(crate::collections::sequence_values(interp, value)?.iter().filter_map(|v| v.as_handle()).collect())
}

/// An `AggregateException` of these.
pub(crate) fn aggregate_of(interp: &mut Interpreter, inner: &[Handle]) -> Handle {
    let Some(type_id) = interp.loader.registry.find_type_by_name("System.AggregateException") else { return Handle::NULL };
    let held: Vec<Value> = inner.iter().map(|h| Value::Obj(*h)).collect();
    interp.with_roots(&held, |i| {
        let made = i.alloc_object(type_id);
        i.with_roots(&[Value::Obj(made)], |i| {
            let _ = build_aggregate(i, made, "One or more errors occurred.".into(), inner.to_vec());
            made
        })
    })
}

/// Fills a freshly made `AggregateException`.
fn build_aggregate(
    interp: &mut Interpreter,
    this: Handle,
    message: String,
    inner: Vec<Handle>,
) -> rustclr_core::ExecResult<()> {
    let mut text = message;
    for e in &inner {
        text.push_str(" (");
        text.push_str(&exception_message(interp, *e));
        text.push(')');
    }
    let first = inner.first().copied().unwrap_or(Handle::NULL);
    let list = interp.alloc_value_array(0);
    let values: Vec<Value> = inner.iter().map(|h| Value::Obj(*h)).collect();
    crate::collections::with_values(interp, list, |v| *v = values);
    let text = interp.alloc_string(&text);
    let stored_on_exception = interp.heap.with_mut::<ClrException, _>(this, |_| ()).is_some();
    if stored_on_exception {
        return Err(rustclr_core::ExecutionError::MissingImplementation(
            "AggregateException constructed over a runtime exception".into(),
        ));
    }
    interp.heap.with_mut::<rustclr_core::ClrObject, _>(this, |o| {
        if o.fields.len() <= AGGREGATE_LIST {
            o.fields.resize(AGGREGATE_LIST + 1, Value::Null);
        }
        o.fields[0] = Value::Obj(text);
        o.fields[1] = if first.is_null() { Value::Null } else { Value::Obj(first) };
        o.fields[AGGREGATE_LIST] = Value::Obj(list);
    });
    Ok(())
}

/// An `AggregateException`'s inner exceptions, whichever way it was made.
fn aggregate_inner(interp: &Interpreter, this: Handle) -> Vec<Handle> {
    // Made by the runtime around one failure — `Task.Wait`, `.Result`.
    if let Some(inner) = interp.heap.with::<ClrException, _>(this, |e| e.inner) {
        return if inner.is_null() { Vec::new() } else { alloc::vec![inner] };
    }
    let list = interp
        .heap
        .with::<rustclr_core::ClrObject, _>(this, |o| o.fields.get(AGGREGATE_LIST).and_then(|v| v.as_handle()))
        .flatten()
        .unwrap_or(Handle::NULL);
    if list.is_null() {
        return Vec::new();
    }
    crate::collections::elements(interp, list).iter().filter_map(|v| v.as_handle()).collect()
}

fn register_exception_ctors(interp: &mut Interpreter, name: &str) {
    {
        let ctor0 = Box::leak(format!("{name}::.ctor()").into_boxed_str()) as &str;
        interp.register_native(ctor0, |_i, _a| Ok(None));
        let ctor1 = Box::leak(format!("{name}::.ctor(string)").into_boxed_str()) as &str;
        interp.register_native(ctor1, |i, a| set_exception_message(i, a));
        // `(message, innerException)` and `(paramName, message)` both carry the
        // message first, which is the part a program reads back.
        let ctor2 = Box::leak(format!("{name}::.ctor/2").into_boxed_str()) as &str;
        interp.register_native(ctor2, |i, a| set_exception_message(i, a));
    }
}

/// The argument exceptions, whose constructors build their message.
///
/// They differ from the rest in two ways a program can see. A parameter name
/// is appended — `Value cannot be null. (Parameter 'key')` — and for
/// `ArgumentNullException` and `ArgumentOutOfRangeException` the *single*
/// string a constructor takes is that name, not a message, and the two-string
/// one takes the name first. Treating every first string as the message made
/// `new ArgumentNullException("key").Message` read `key`.
///
/// Three bindings per type, as the generic constructors were: on a board each
/// binding is RAM.
///
/// A macro because `register_native` takes plain function pointers, so the
/// default message and the argument order are spelled into each closure
/// rather than captured.
macro_rules! argument_ctors {
    ($interp:expr, $name:literal, $default:literal, $name_first:literal) => {{
        $interp.register_native(concat!($name, "::.ctor()"), |i, a| argument_ctor(i, a, 0, $default, $name_first));
        $interp.register_native(concat!($name, "::.ctor(string)"), |i, a| argument_ctor(i, a, 1, $default, $name_first));
        $interp.register_native(concat!($name, "::.ctor/2"), |i, a| argument_ctor(i, a, 2, $default, $name_first));
    }};
}
use argument_ctors;

/// One argument-exception constructor of `arity` strings (or a string and an
/// inner exception).
fn argument_ctor(
    i: &mut Interpreter,
    a: &[Value],
    arity: usize,
    default: &str,
    name_first: bool,
) -> rustclr_core::ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    let message = match arity {
        0 => String::from(default),
        1 => {
            let text = arg_string_or_empty(i, a, 1)?;
            if name_first { with_parameter(default, &text) } else { text }
        }
        // `(message, paramName)`, `(paramName, message)` or `(message, inner)`:
        // all arity two, told apart by whether the second is a string.
        _ => {
            let second_is_text = arg(i, a, 2)?
                .as_handle()
                .is_some_and(|h| !h.is_null() && i.heap.with::<rustclr_core::ClrString, _>(h, |_| ()).is_some());
            if !second_is_text {
                return crate::extras::exception_with_inner(i, a);
            }
            let first = arg_string_or_empty(i, a, 1)?;
            let second = arg_string_or_empty(i, a, 2)?;
            if name_first { with_parameter(&second, &first) } else { with_parameter(&first, &second) }
        }
    };
    store_exception_message(i, this, message);
    Ok(None)
}

/// `message (Parameter 'name')`, as `ArgumentException.Message` composes it.
fn with_parameter(message: &str, parameter: &str) -> String {
    if parameter.is_empty() {
        String::from(message)
    } else {
        format!("{message} (Parameter '{parameter}')")
    }
}

/// Reads an exception's message, whichever shape the instance has.
///
/// The runtime raises its own errors as `ClrException`, but `new
/// SomeException("…")` goes through `newobj` like any other class and produces
/// a plain object whose first field holds the message. Reading only the first
/// shape is what made `e.Message` come back empty for every exception a program
/// threw itself.
pub fn exception_message(interp: &mut Interpreter, handle: Handle) -> String {
    if let Some(message) = interp.heap.with::<ClrException, _>(handle, |e| e.message.clone()) {
        return message;
    }
    let first = interp
        .heap
        .with::<rustclr_core::ClrObject, _>(handle, |o| o.fields.first().cloned());
    match first {
        Some(Some(Value::Obj(text))) => read_string(interp, text),
        // Nobody said what went wrong.
        _ => match interp.type_of(handle) {
            Some(t) => format!("Exception of type '{}' was thrown.", crate::reflection::type_text(interp, t)),
            None => String::new(),
        },
    }
}

/// `Exception.ToString()`: the type and the message, the exceptions behind it,
/// and where it has been.
pub fn exception_text(interp: &mut Interpreter, handle: Handle) -> String {
    let Some(ty) = interp.type_of(handle) else { return String::new() };
    let mut text = crate::reflection::type_text(interp, ty);
    // `Message` is virtual.
    let own = find_override(interp, ty, "get_Message");
    let own = own.and_then(|m| match interp.invoke(m, alloc::vec![Value::Obj(handle)]) {
        Ok(Some(Value::Obj(h))) => interp.string_value(h),
        _ => None,
    });
    let message = own.unwrap_or_else(|| exception_message(interp, handle));
    if !message.is_empty() {
        text.push_str(": ");
        text.push_str(&message);
    }
    let inner = crate::extras::inner_exception(interp, handle);
    if !inner.is_null() {
        let inner = display(interp, &Value::Obj(inner));
        text.push_str(&format!("{NEWLINE} ---> {inner}{NEWLINE}   --- End of inner exception stack trace ---"));
    }
    for line in interp.exception_trace(handle, false) {
        text.push_str(NEWLINE);
        text.push_str(&line);
    }
    if interp.loader.registry.ty(ty).full_name() == "System.AggregateException" {
        for (n, other) in aggregate_inner(interp, handle).into_iter().enumerate() {
            if other != inner {
                let other = display(interp, &Value::Obj(other));
                text.push_str(&format!("{NEWLINE} ---> (Inner Exception #{n}) {other}<---{NEWLINE}"));
            }
        }
    }
    text
}

/// Records the message on a freshly constructed exception object.
///
/// User-declared exception types are plain objects, so the message is stored on
/// the first field when the runtime's own `ClrException` is not in play.
pub(crate) fn set_exception_message(
    interp: &mut Interpreter,
    args: &[Value],
) -> rustclr_core::ExecResult<Option<Value>> {
    let this = arg_handle(interp, args, 0)?;
    // `null` is no message, and an empty one is.
    if !matches!(arg(interp, args, 1)?, Value::Null) {
        let message = arg_string_or_empty(interp, args, 1)?;
        store_exception_message(interp, this, message);
    }
    Ok(None)
}

/// Stores `message` on the exception `this`, whichever shape it has.
pub(crate) fn store_exception_message(interp: &mut Interpreter, this: Handle, message: String) {
    // `message` is moved into the exception when there is one, so it is
    // handed to the closure and taken back if the handle names something else.
    let mut message = Some(message);
    let stored = interp
        .heap
        .with_mut::<ClrException, _>(this, |e| e.message = message.take().unwrap_or_default());
    if stored.is_some() {
        return;
    }
    let handle = interp.alloc_string(&message.unwrap_or_default());
    interp.heap.with_mut::<rustclr_core::ClrObject, _>(this, |o| {
        if o.fields.is_empty() {
            o.fields.push(Value::Obj(handle));
        } else {
            o.fields[0] = Value::Obj(handle);
        }
    });
}

fn register_environment(interp: &mut Interpreter) {
    interp.register_native("System.Environment::get_NewLine()", |i, _a| {
        Ok(Some(string_value(i, NEWLINE)))
    });
    interp.register_native("System.Environment::Exit(int)", |i, a| {
        let code = arg_i32(i, a, 0)?;
        i.request_exit(code);
        Ok(None)
    });
    interp.register_native("System.Environment::get_TickCount()", |i, _a| {
        Ok(Some(Value::I32(i.host.monotonic_millis() as i32)))
    });
    interp.register_native("System.Environment::get_TickCount64()", |i, _a| {
        Ok(Some(Value::I64(i.host.monotonic_millis() as i64)))
    });
    // An iterator method's state machine records the thread that created it, so
    // that enumerating it from another thread hands out a fresh instance. Now
    // that `Thread.Start` really spawns, every thread needs an id of its own:
    // returning 1 everywhere would make two threads enumerating the same
    // iterator share one state machine and interleave through it.
    //
    // The numbering is arbitrary, as it is on .NET — the only guarantees are
    // that it is stable for a thread and distinct between them.
    interp.register_native("System.Environment::get_CurrentManagedThreadId()", |_i, _a| {
        Ok(Some(Value::I32(managed_thread_id())))
    });
    interp.register_native("System.Environment::get_ProcessorCount()", |_i, _a| {
        #[cfg(feature = "threads")]
        let cores = rustclr_thread::thread::available_parallelism().map(|n| n.get() as i32).unwrap_or(1);
        // A microcontroller has one core and no way to ask. Reporting 1 is the
        // truth here, not a fallback.
        #[cfg(not(feature = "threads"))]
        let cores = 1;
        Ok(Some(Value::I32(cores)))
    });
    interp.register_native("System.Environment::GetCommandLineArgs()", |i, _a| {
        let args: Vec<String> = i.host.args().to_vec();
        let array = string_array(i, &args);
        Ok(Some(Value::Obj(array)))
    });
    // The host's environment under `std`; without one (a kernel, a board)
    // every variable is unset, which .NET reports as null.
    interp.register_native("System.Environment::GetEnvironmentVariable(string)", |i, a| {
        let name = arg_string(i, a, 0)?;
        Ok(Some(match crate::stand_ins::variable(&name) {
            Some(value) => string_value(i, &value),
            None => Value::Null,
        }))
    });
    interp.register_native("System.Environment::get_MachineName()", |i, _a| {
        Ok(Some(string_value(i, "rustclr")))
    });
    // The operating system's process id under `std`; a host without
    // processes (a board) is process 1.
    interp.register_native("System.Environment::get_ProcessId()", |_i, _a| {
        #[cfg(feature = "std")]
        let id = std::process::id() as i32;
        #[cfg(not(feature = "std"))]
        let id = 1;
        Ok(Some(Value::I32(id)))
    });
    // The folder the entry assembly was loaded from, with a trailing
    // separator, as .NET reports it. An assembly nobody gave a file (a board)
    // has none: the root of the host's file system.
    let folder = if cfg!(managed_types) { "RustBCL.Further.Program::Folder()" } else { "System.AppContext::get_BaseDirectory()" };
    interp.register_native(folder, |i, _a| {
        let file = i.loader.assemblies().find(|a| a.entry_point.is_some()).and_then(|a| a.location.as_deref()).unwrap_or("");
        let folder = file.rfind(['/', '\\']).map_or("/", |at| &file[..=at]);
        let folder = String::from(folder);
        Ok(Some(string_value(i, &folder)))
    });
}

fn register_gc(interp: &mut Interpreter) {
    interp.register_native("System.GC::Collect()", |i, _a| {
        i.force_collect();
        Ok(None)
    });
    interp.register_native("System.GC::GetTotalMemory(bool)", |i, a| {
        if arg_bool(i, a, 0)? {
            i.force_collect();
        }
        Ok(Some(Value::I64(i.heap.live_bytes() as i64)))
    });
    // The machine's memory and the free part of it in bytes, 0 and -1 when
    // the host does not know; then what this heap holds, and its collections.
    interp.register_native("RustBCL.Further.Known::Memory()", |i, _a| {
        let machine = i.host.memory();
        let (live, collections) = (i.heap.live_bytes() as i64, i.heap.stats().collections as i64);
        let numbers = [machine.map_or(0, |m| m.total as i64), machine.and_then(|m| m.free).map_or(-1, |f| f as i64), live, collections];
        let long = i.loader.primitive_type(rustclr_core::types::Primitive::Int64);
        let array = i.alloc_array(long, numbers.len());
        i.heap.with_mut::<ClrArray, _>(array, |a| numbers.iter().enumerate().for_each(|(n, v)| _ = a.storage.set(n, &Value::I64(*v))));
        Ok(Some(Value::Obj(array)))
    });
    interp.register_native("System.GC::get_MaxGeneration()", |_i, _a| {
        // The default collector is non-generational.
        Ok(Some(Value::I32(0)))
    });
    interp.register_native("System.GC::SuppressFinalize(object)", |_i, _a| Ok(None));
    // Keeps its argument alive up to the call, which an argument on the
    // evaluation stack already is. Nothing to do.
    interp.register_native("System.GC::KeepAlive(object)", |_i, _a| Ok(None));

    // -- diagnostics ---------------------------------------------------------
    //
    // These are the counters a program reads about itself. Every one of them is
    // answered from the same numbers `rustnet profile` reports, so a program's
    // own view and the profiler's cannot drift apart.

    // The generation argument is accepted and ignored: the default collector is
    // non-generational, `MaxGeneration` says 0, and answering the same count for
    // every generation is what a single-generation collector means. A program
    // asking about generation 2 gets a true answer about the only heap there is.
    interp.register_native("System.GC::CollectionCount(int)", |i, _a| {
        Ok(Some(Value::I32(i.heap.stats().collections as i32)))
    });

    // Cumulative, never decreasing — the difference between two readings is
    // what a program actually uses this for. `precise` changes nothing here:
    // the count is exact already, because every allocation goes through the
    // interpreter rather than a thread-local buffer that has to be flushed.
    interp.register_native("System.GC::GetTotalAllocatedBytes(bool)", |i, _a| {
        Ok(Some(Value::I64(i.heap.stats().total_bytes_allocated as i64)))
    });
    interp.register_native("System.GC::GetTotalAllocatedBytes()", |i, _a| {
        Ok(Some(Value::I64(i.heap.stats().total_bytes_allocated as i64)))
    });

    // One heap, shared by every thread, and no per-thread allocation context —
    // so this is the process total. Stated in `docs/limitations.md` rather than
    // silently returning a plausible smaller number.
    interp.register_native("System.GC::GetAllocatedBytesForCurrentThread()", |i, _a| {
        Ok(Some(Value::I64(i.heap.stats().total_bytes_allocated as i64)))
    });
}

fn register_array(interp: &mut Interpreter) {
    interp.register_native("System.Array::get_Length()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let len = i.heap.with::<ClrArray, _>(h, |x| x.len()).unwrap_or(0);
        Ok(Some(Value::I32(len as i32)))
    });
    interp.register_native("System.Array::get_Rank()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let rank = i.heap.with::<ClrArray, _>(h, |x| x.dimensions.len()).unwrap_or(1);
        Ok(Some(Value::I32(rank as i32)))
    });
    interp.register_native("System.Array::GetLength(int)", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let dim = arg_i32(i, a, 1)?.max(0) as usize;
        let len = i
            .heap.with::<ClrArray, _>(h, |x| x.dimensions.get(dim).copied()).flatten()
            .unwrap_or(0);
        Ok(Some(Value::I32(len as i32)))
    });
    interp.register_native("System.Array::Clear(#0,int,int)", |_i, _a| Ok(None));
    // `foreach` over a multi-dimensional array walks GetLowerBound..GetUpperBound
    // of each dimension; arrays here are always zero-based.
    interp.register_native("System.Array::GetLowerBound(int)", |_i, _a| Ok(Some(Value::I32(0))));
    interp.register_native("System.Array::GetUpperBound(int)", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let dim = arg_i32(i, a, 1)?.max(0) as usize;
        let len = i
            .heap.with::<ClrArray, _>(h, |x| x.dimensions.get(dim).copied()).flatten()
            .unwrap_or(0);
        Ok(Some(Value::I32(len as i32 - 1)))
    });
}

fn register_time(interp: &mut Interpreter) {
    interp.register_native("System.DateTime::get_Now()", |i, _a| {
        Ok(Some(Value::I64(i.host.wall_clock_millis())))
    });
    interp.register_native("System.DateTime::get_UtcNow()", |i, _a| {
        Ok(Some(Value::I64(i.host.wall_clock_millis())))
    });
    interp.register_native("System.DateTime::get_Ticks()", |i, a| {
        // .NET ticks are 100ns units; the host clock is milliseconds.
        Ok(Some(Value::I64(arg_i64(i, a, 0)? * 10_000)))
    });

    // A `Stopwatch` is an object with two slots, both in nanoseconds: when the
    // current run began, and how much time earlier runs added up to. `_start`
    // is -1 while stopped.
    //
    // It used to be a bare number — the moment it was started — which reads
    // `ElapsedMilliseconds` correctly and cannot express `Restart`, because
    // `this` for a class arrives by value and there is nothing to write back to.
    // It used to count milliseconds, too, which is why `Elapsed` and
    // `ElapsedTicks` were missing: a millisecond clock has no ticks to give.
    interp.register_native("System.Diagnostics.Stopwatch::StartNew()", |i, _a| {
        let watch = new_stopwatch(i)?;
        let now = now_nanos(i);
        set_field(i, watch, WATCH_START, Value::I64(now));
        Ok(Some(Value::Obj(watch)))
    });
    for ctor in ["System.Diagnostics.Stopwatch::.ctor()", "System.Diagnostics.Stopwatch::.ctor/0"] {
        interp.register_native(ctor, |i, a| {
            // `newobj` made the instance; this only has to initialise it.
            if let Some(watch) = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()) {
                set_field(i, watch, WATCH_START, Value::I64(-1));
                set_field(i, watch, WATCH_ELAPSED, Value::I64(0));
            }
            Ok(None)
        });
    }
    interp.register_native("System.Diagnostics.Stopwatch::get_ElapsedMilliseconds()", |i, a| {
        let watch = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        Ok(Some(Value::I64(elapsed_nanos(i, watch) / 1_000_000)))
    });
    // A `TimeSpan` is its count of 100 ns ticks.
    interp.register_native("System.Diagnostics.Stopwatch::get_Elapsed()", |i, a| {
        let watch = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        Ok(Some(Value::I64(elapsed_nanos(i, watch) / 100)))
    });
    // In units of `Frequency`, which is not the same as `TimeSpan` ticks —
    // the most common Stopwatch bug in .NET code, and kept faithfully.
    interp.register_native("System.Diagnostics.Stopwatch::get_ElapsedTicks()", |i, a| {
        let watch = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        Ok(Some(Value::I64(nanos_to_timestamp(elapsed_nanos(i, watch)))))
    });
    interp.register_native("System.Diagnostics.Stopwatch::get_IsRunning()", |i, a| {
        let watch = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        let running = field(i, watch, WATCH_START).as_i64().unwrap_or(-1) >= 0;
        Ok(Some(Value::I32(running as i32)))
    });
    interp.register_native("System.Diagnostics.Stopwatch::Start()", |i, a| {
        let watch = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        if field(i, watch, WATCH_START).as_i64().unwrap_or(-1) < 0 {
            let now = now_nanos(i);
            set_field(i, watch, WATCH_START, Value::I64(now));
        }
        Ok(None)
    });
    interp.register_native("System.Diagnostics.Stopwatch::Stop()", |i, a| {
        let watch = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        let start = field(i, watch, WATCH_START).as_i64().unwrap_or(-1);
        if start >= 0 {
            let now = now_nanos(i);
            let accumulated = field(i, watch, WATCH_ELAPSED).as_i64().unwrap_or(0);
            set_field(i, watch, WATCH_ELAPSED, Value::I64(accumulated + (now - start).max(0)));
            set_field(i, watch, WATCH_START, Value::I64(-1));
        }
        Ok(None)
    });
    interp.register_native("System.Diagnostics.Stopwatch::Reset()", |i, a| {
        let watch = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        set_field(i, watch, WATCH_START, Value::I64(-1));
        set_field(i, watch, WATCH_ELAPSED, Value::I64(0));
        Ok(None)
    });
    interp.register_native("System.Diagnostics.Stopwatch::Restart()", |i, a| {
        let watch = arg(i, a, 0)?.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
        let now = now_nanos(i);
        set_field(i, watch, WATCH_START, Value::I64(now));
        set_field(i, watch, WATCH_ELAPSED, Value::I64(0));
        Ok(None)
    });
    // The allocation-free way to time something, and what .NET 7+ code uses.
    interp.register_native("System.Diagnostics.Stopwatch::GetTimestamp()", |i, _a| {
        let now = now_nanos(i);
        Ok(Some(Value::I64(nanos_to_timestamp(now))))
    });
    interp.register_native("System.Diagnostics.Stopwatch::GetElapsedTime(long)", |i, a| {
        let start = arg_i64(i, a, 0)?;
        let now = nanos_to_timestamp(now_nanos(i));
        Ok(Some(Value::I64(timestamp_to_timespan_ticks(now.wrapping_sub(start)))))
    });
    interp.register_native("System.Diagnostics.Stopwatch::GetElapsedTime(long,long)", |i, a| {
        let start = arg_i64(i, a, 0)?;
        let end = arg_i64(i, a, 1)?;
        Ok(Some(Value::I64(timestamp_to_timespan_ticks(end.wrapping_sub(start)))))
    });

    interp.register_native("System.Threading.Thread::Sleep(int)", |i, a| {
        let ms = arg_i32(i, a, 0)?.max(0) as u64;
        sleep_millis(i, ms);
        Ok(None)
    });
    // SpinWait.SpinOnce calls it once spinning has gone on for a while, so a
    // spinner gives its core to the thread it waits for.
    interp.register_native("System.Threading.Thread::Yield()", |i, _a| {
        i.yield_briefly();
        Ok(Some(Value::I32(1)))
    });
}

fn register_random(interp: &mut Interpreter) {
    // `new Random(seed)` reproduces .NET's sequence exactly: the subtractive
    // generator .NET keeps for seeded instances. Programs depend on that for
    // reproducible simulations, procedural content and tests. `new Random()`
    // uses the same generator from a clock-derived seed, so every run differs,
    // as in .NET. Each instance keeps its own state in its first slot.
    for ctor in ["System.Random::.ctor()", "System.Random::.ctor/0"] {
        interp.register_native(ctor, |i, a| {
            let h = arg_handle(i, a, 0)?;
            let seed = clock_seed(i, h);
            init_random(i, h, seed);
            Ok(None)
        });
    }
    for ctor in ["System.Random::.ctor(int)", "System.Random::.ctor/1"] {
        interp.register_native(ctor, |i, a| {
            let h = arg_handle(i, a, 0)?;
            let seed = arg_i32(i, a, 1)?;
            init_random(i, h, seed);
            Ok(None)
        });
    }
    interp.register_native("System.Random::get_Shared()", |i, _| {
        let Some(ty) = i.loader.registry.find_type_by_name("System.Random") else { return Ok(Some(Value::Null)) };
        let h = i.alloc_object(ty);
        let seed = clock_seed(i, h);
        init_random(i, h, seed);
        Ok(Some(Value::Obj(h)))
    });
    interp.register_native("System.Random::Next()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        Ok(Some(Value::I32(with_prng(i, h, |p| p.internal_sample()))))
    });
    interp.register_native("System.Random::Next(int)", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let max = arg_i32(i, a, 1)?;
        if max < 0 {
            return Err(random_range("'maxValue' must be greater than zero."));
        }
        Ok(Some(Value::I32((with_prng(i, h, |p| p.sample()) * max as f64) as i32)))
    });
    interp.register_native("System.Random::Next(int,int)", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let (lo, hi) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
        if lo > hi {
            return Err(random_range("'minValue' cannot be greater than maxValue."));
        }
        let range = hi as i64 - lo as i64;
        let v = if range <= i32::MAX as i64 {
            (with_prng(i, h, |p| p.sample()) * range as f64) as i32 + lo
        } else {
            ((with_prng(i, h, |p| p.large_range_sample()) * range as f64) as i64 + lo as i64) as i32
        };
        Ok(Some(Value::I32(v)))
    });
    interp.register_native("System.Random::NextDouble()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        Ok(Some(Value::F(with_prng(i, h, |p| p.sample()))))
    });
    interp.register_native("System.Random::NextSingle()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        Ok(Some(Value::F(with_prng(i, h, |p| p.sample()) as f32 as f64)))
    });
    for name in ["System.Random::NextInt64()", "System.Random::NextInt64(long)", "System.Random::NextInt64(long,long)"] {
        interp.register_native(name, |i, a| {
            let h = arg_handle(i, a, 0)?;
            let (lo, hi) = match a.len() {
                1 => (0i64, i64::MAX),
                2 => (0, arg_i64(i, a, 1)?),
                _ => (arg_i64(i, a, 1)?, arg_i64(i, a, 2)?),
            };
            if a.len() == 2 && hi < 0 {
                return Err(random_range("maxValue ('{hi}') must be a non-negative value.".replace("{hi}", &hi.to_string()).as_str()));
            }
            if lo > hi {
                return Err(random_range("'minValue' cannot be greater than maxValue."));
            }
            Ok(Some(Value::I64(with_prng(i, h, |p| if a.len() == 1 { p.next_int64() } else { p.next_int64_range(lo, hi) }))))
        });
    }
    interp.register_native("System.Random::NextBytes(byte[])", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let buffer = arg_handle(i, a, 1)?;
        let len = i.heap.with::<ClrArray, _>(buffer, |x| x.len()).unwrap_or(0);
        let bytes: Vec<i32> = (0..len).map(|_| with_prng(i, h, |p| p.internal_sample()) % 256).collect();
        i.heap.with_mut::<ClrArray, _>(buffer, |x| {
            for (n, b) in bytes.iter().enumerate() {
                x.storage.set(n, &Value::I32(*b));
            }
        });
        Ok(None)
    });
}

#[cfg(feature = "net11")]
pub(crate) use random_generic::register_random_generic;

#[cfg(feature = "net11")]
mod random_generic {
    use super::*;

    /// .NET 11's `Random.NextInteger<T>` and `NextBinaryFloat<T>`, ported from
    /// dotnet/runtime's `Random.cs`. Which primitive draw each makes depends on
    /// `T` exactly as there — `Next(int)` for the types up to `int`, `NextInt64`
    /// for `uint` and `long`, bytes otherwise — because a seeded `Random` must
    /// give the same numbers as .NET, and a different draw would not.
    pub(crate) fn register_random_generic(interp: &mut Interpreter) {
        interp.register_native("System.Random::NextInteger/0", |i, a| {
            let h = arg_handle(i, a, 0)?;
            let shape = integer_shape(i)?;
            let v = with_prng(i, h, |p| p.masked_bytes_below(shape.max_bits, None));
            Ok(Some(shape.value(v as i128)))
        });
        interp.register_native("System.Random::NextInteger/1", |i, a| {
            let h = arg_handle(i, a, 0)?;
            let shape = integer_shape(i)?;
            let max = shape.read(&arg(i, a, 1)?);
            if max < 0 {
                return Err(random_range(&format!("maxValue ('{max}') must be a non-negative value. (Parameter 'maxValue')")));
            }
            let v = with_prng(i, h, |p| p.integer_in_range(shape, max as u128));
            Ok(Some(shape.value(v as i128)))
        });
        interp.register_native("System.Random::NextInteger/2", |i, a| {
            let h = arg_handle(i, a, 0)?;
            let shape = integer_shape(i)?;
            let (min, max) = (shape.read(&arg(i, a, 1)?), shape.read(&arg(i, a, 2)?));
            if min > max {
                return Err(random_range("'minValue' cannot be greater than maxValue. (Parameter 'minValue')"));
            }
            // `maxValue - minValue` in `T`: a signed type whose range overflows
            // draws across all of `T` and keeps what lands inside.
            let range = shape.wrap(max - min);
            let v = if range < 0 {
                with_prng(i, h, |p| loop {
                    let raw = p.bytes_le(shape.bytes) as i128;
                    let v = shape.wrap(raw);
                    if v >= min && v < max {
                        break v;
                    }
                })
            } else {
                with_prng(i, h, |p| p.integer_in_range(shape, range as u128)) as i128 + min
            };
            Ok(Some(shape.value(v)))
        });
        interp.register_native("System.Random::NextBinaryFloat/0", |i, a| {
            let h = arg_handle(i, a, 0)?;
            match crate::extras::type_arg(i, 0).and_then(|t| i.loader.registry.ty(t).primitive) {
                Some(rustclr_core::types::Primitive::Single) => Ok(Some(Value::F(with_prng(i, h, |p| p.sample()) as f32 as f64))),
                Some(rustclr_core::types::Primitive::Double) => Ok(Some(Value::F(with_prng(i, h, |p| p.sample())))),
                _ => Err(rustclr_core::ExecutionError::Unsupported(
                    "Random.NextBinaryFloat<T> is implemented for float and double only".into(),
                )),
            }
        });
    }

    /// What `NextInteger<T>` needs to know about `T`.
    #[derive(Clone, Copy)]
    struct IntegerShape {
        /// Bit length of `T.MaxValue`.
        max_bits: u32,
        signed: bool,
        bytes: u32,
        /// Draws through `Next(int)` (`sbyte` … `int`, `char`).
        via_next: bool,
        /// Draws through `NextInt64` (`uint`, `long`, `nint`); `ulong` does when
        /// the range fits in a `long`.
        via_int64: bool,
    }

    impl IntegerShape {
        fn read(&self, v: &Value) -> i128 {
            let raw = match v {
                Value::I32(x) => *x as i64,
                Value::I64(x) | Value::NativeInt(x) => *x,
                _ => 0,
            };
            self.wrap(raw as i128)
        }
        /// `v` as a `T` would hold it.
        fn wrap(&self, v: i128) -> i128 {
            let bits = self.bytes * 8;
            let m = v & ((1i128 << bits) - 1);
            if self.signed && m >> (bits - 1) == 1 {
                m - (1i128 << bits)
            } else {
                m
            }
        }
        fn value(&self, v: i128) -> Value {
            let v = self.wrap(v);
            if self.bytes <= 4 {
                Value::I32(v as i64 as i32)
            } else {
                Value::I64(v as i64)
            }
        }
    }

    fn integer_shape(i: &Interpreter) -> rustclr_core::ExecResult<IntegerShape> {
        use rustclr_core::types::Primitive as P;
        let p = crate::extras::type_arg(i, 0).and_then(|t| i.loader.registry.ty(t).primitive);
        let (max_bits, signed, bytes) = match p {
            Some(P::SByte) => (7, true, 1),
            Some(P::Byte) => (8, false, 1),
            Some(P::Int16) => (15, true, 2),
            Some(P::UInt16) | Some(P::Char) => (16, false, 2),
            Some(P::Int32) => (31, true, 4),
            Some(P::UInt32) => (32, false, 4),
            Some(P::Int64) | Some(P::IntPtr) => (63, true, 8),
            Some(P::UInt64) | Some(P::UIntPtr) => (64, false, 8),
            _ => {
                return Err(rustclr_core::ExecutionError::Unsupported(
                    "Random.NextInteger<T> is implemented for the primitive integer types only".into(),
                ))
            }
        };
        Ok(IntegerShape {
            max_bits,
            signed,
            bytes,
            via_next: bytes < 4 || matches!(p, Some(P::Int32)),
            via_int64: matches!(p, Some(P::UInt32) | Some(P::Int64) | Some(P::IntPtr)),
        })
    }

    impl Prng<'_> {
        /// `NextBytes`: each byte the low eight bits of one sample.
        fn bytes_le(&mut self, count: u32) -> u128 {
            let mut v = 0u128;
            for n in 0..count {
                v |= ((self.internal_sample() as u8) as u128) << (8 * n);
            }
            v
        }

        /// `NextBytes` into the fewest bytes holding `bits`, the top byte masked,
        /// until the value is below `bound` (any value, with none).
        fn masked_bytes_below(&mut self, bits: u32, bound: Option<u128>) -> u128 {
            let count = bits.div_ceil(8);
            let top = bits & 7;
            let mask: u128 = if top == 0 { 0xFF } else { (1 << top) - 1 };
            loop {
                let raw = self.bytes_le(count);
                let shift = 8 * (count - 1);
                let top_byte = (raw >> shift) & mask;
                let v = (raw & !(0xFFu128 << shift)) | (top_byte << shift);
                if bound.is_none_or(|b| v < b) {
                    return v;
                }
            }
        }

        /// `NextBinaryIntegerInRange(maxExclusive)`.
        fn integer_in_range(&mut self, shape: IntegerShape, max: u128) -> u128 {
            if shape.via_next {
                return self.next_below(max as i32) as u32 as i32 as i128 as u128;
            }
            if shape.via_int64 || max <= i64::MAX as u128 {
                return self.next_int64_range(0, max as i64) as u128;
            }
            if max == 0 {
                return 0;
            }
            let bits = 128 - max.leading_zeros();
            self.masked_bytes_below(bits, Some(max))
        }
    }
}

fn random_range(message: &str) -> rustclr_core::ExecutionError {
    rustclr_core::ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentOutOfRange, message)
}

/// .NET's seeded generator (Knuth's subtractive method, `Net5CompatSeedImpl`).
struct Prng<'a> {
    state: &'a mut [i32],
}

impl Prng<'_> {
    /// `Next(maxValue)` as the seeded implementation computes it.
    fn next_below(&mut self, max: i32) -> u64 {
        (self.sample() * max as f64) as i32 as u32 as u64
    }

    /// `NextUInt64`: 64 bits from three draws of 22, 22 and 20 bits.
    fn next_uint64(&mut self) -> u64 {
        self.next_below(1 << 22) | (self.next_below(1 << 22) << 22) | (self.next_below(1 << 20) << 44)
    }

    /// `NextInt64()`: the top 63 bits, never `long.MaxValue` itself.
    fn next_int64(&mut self) -> i64 {
        loop {
            let result = self.next_uint64() >> 1;
            if result != i64::MAX as u64 {
                return result as i64;
            }
        }
    }

    /// `NextInt64(min, max)`: the smallest power-of-two range holding
    /// `max - min`, drawn from until a value lands inside it.
    fn next_int64_range(&mut self, min: i64, max: i64) -> i64 {
        let range = max.wrapping_sub(min) as u64;
        if range > 1 {
            let bits = 64 - (range - 1).leading_zeros();
            loop {
                let result = self.next_uint64() >> (64 - bits);
                if result < range {
                    return (result as i64).wrapping_add(min);
                }
            }
        }
        min
    }
}

const MBIG: i32 = i32::MAX;
const MSEED: i32 = 161_803_398;
/// 56 seed slots, then `inext` and `inextp`.
const PRNG_SLOTS: usize = 58;

impl Prng<'_> {
    fn seed(state: &mut [i32], seed: i32) {
        let subtraction = if seed == i32::MIN { i32::MAX } else { seed.abs() };
        let mut mj = MSEED - subtraction;
        state[55] = mj;
        let mut mk = 1i32;
        let mut ii = 0usize;
        for _ in 1..55 {
            ii += 21;
            if ii >= 55 {
                ii -= 55;
            }
            state[ii] = mk;
            mk = mj.wrapping_sub(mk);
            if mk < 0 {
                mk = mk.wrapping_add(MBIG);
            }
            mj = state[ii];
        }
        for _ in 1..5 {
            for i in 1..56 {
                let mut n = i + 30;
                if n >= 55 {
                    n -= 55;
                }
                state[i] = state[i].wrapping_sub(state[1 + n]);
                if state[i] < 0 {
                    state[i] = state[i].wrapping_add(MBIG);
                }
            }
        }
        state[56] = 0;
        state[57] = 21;
    }

    fn internal_sample(&mut self) -> i32 {
        let s = &mut *self.state;
        let mut next = s[56] as usize + 1;
        if next >= 56 {
            next = 1;
        }
        let mut nextp = s[57] as usize + 1;
        if nextp >= 56 {
            nextp = 1;
        }
        let mut v = s[next].wrapping_sub(s[nextp]);
        if v == MBIG {
            v -= 1;
        }
        if v < 0 {
            v = v.wrapping_add(MBIG);
        }
        s[next] = v;
        s[56] = next as i32;
        s[57] = nextp as i32;
        v
    }

    fn sample(&mut self) -> f64 {
        self.internal_sample() as f64 * (1.0 / MBIG as f64)
    }

    fn large_range_sample(&mut self) -> f64 {
        let mut result = self.internal_sample();
        if self.internal_sample() % 2 == 0 {
            result = -result;
        }
        let d = result as f64 + (i32::MAX - 1) as f64;
        d / (2.0 * i32::MAX as f64 - 1.0)
    }
}

/// Gives the instance a state array seeded with `seed`.
fn init_random(i: &mut Interpreter, h: Handle, seed: i32) {
    let int_type = i.loader.primitive_type(rustclr_core::Primitive::Int32);
    let array = i.alloc_array(int_type, PRNG_SLOTS);
    i.heap.with_mut::<ClrArray, _>(array, |x| {
        if let rustclr_core::ArrayStorage::I32(v) = &mut x.storage {
            Prng::seed(v, seed);
        }
    });
    i.heap.with_mut::<rustclr_core::ClrObject, _>(h, |o| {
        if o.fields.is_empty() {
            o.fields.push(Value::Obj(array));
        } else {
            o.fields[0] = Value::Obj(array);
        }
    });
}

/// Runs one generator step on the instance's state, seeding it first if a
/// subclass constructor or reflection skipped `.ctor`.
fn with_prng<R>(i: &mut Interpreter, h: Handle, f: impl FnOnce(&mut Prng) -> R) -> R {
    let mut state = match field(i, h, 0) {
        Value::Obj(s) => s,
        _ => Handle::NULL,
    };
    if state.is_null() {
        let seed = clock_seed(i, h);
        init_random(i, h, seed);
        if let Value::Obj(s) = field(i, h, 0) {
            state = s;
        }
    }
    let mut f = Some(f);
    let mut out = None;
    i.heap.with_mut::<ClrArray, _>(state, |x| {
        if let rustclr_core::ArrayStorage::I32(v) = &mut x.storage {
            if let Some(f) = f.take() {
                out = Some(f(&mut Prng { state: v.as_mut_slice() }));
            }
        }
    });
    match out {
        Some(v) => v,
        None => {
            // No usable state (a foreign object): a throwaway generator.
            let mut v = [0i32; PRNG_SLOTS];
            Prng::seed(&mut v, 0);
            let f = f.take().expect("generator closure");
            f(&mut Prng { state: &mut v })
        }
    }
}

/// A seed that differs per run and per instance, for `new Random()`.
fn clock_seed(i: &mut Interpreter, h: Handle) -> i32 {
    let t = i.host.wall_clock_millis() as u64;
    let mixed = next_random(t ^ h.to_bits().rotate_left(29));
    (mixed as u32 & 0x7FFF_FFFF) as i32
}

/// One step of a xorshift64* generator, keyed by the instance handle.
///
/// State lives in a process-wide counter rather than on the instance, so two
/// `Random` objects share a stream. That is a simplification, documented here
/// rather than hidden: it keeps sequences reproducible without adding a heap
/// object kind purely for RNG state.
pub(crate) fn next_random(seed: u64) -> u64 {
    let mut x = load_random_state() ^ seed.rotate_left(17);
    x ^= x << 13;
    x ^= x >> 7;
    x ^= x << 17;
    store_random_state(x);
    x >> 33
}

const RANDOM_SEED: u64 = 0x2545F4914F6CDD1D;

#[cfg(feature = "std")]
static RANDOM_STATE: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(RANDOM_SEED);

#[cfg(feature = "std")]
fn load_random_state() -> u64 {
    RANDOM_STATE.load(std::sync::atomic::Ordering::Relaxed)
}

#[cfg(feature = "std")]
fn store_random_state(x: u64) {
    RANDOM_STATE.store(x, std::sync::atomic::Ordering::Relaxed);
}

// RISC-V `imc` — the ESP32-C3's core — has no atomics extension at all, so
// `AtomicU64` does not exist there. A plain static is sound in its place for
// the same reason the interpreter needs no locks on a chip: there is one
// thread. Accessed through raw pointers rather than references, which is what
// keeps this from being a `static_mut_refs` violation.
#[cfg(not(feature = "std"))]
static mut RANDOM_STATE: u64 = RANDOM_SEED;

#[cfg(not(feature = "std"))]
fn load_random_state() -> u64 {
    unsafe { core::ptr::read(&raw const RANDOM_STATE) }
}

#[cfg(not(feature = "std"))]
fn store_random_state(x: u64) {
    unsafe { core::ptr::write(&raw mut RANDOM_STATE, x) }
}

/// A small, stable, per-thread number.
#[cfg(feature = "std")]
pub(crate) fn managed_thread_id() -> i32 {
    use core::sync::atomic::{AtomicI32, Ordering};
    static NEXT: AtomicI32 = AtomicI32::new(1);
    std::thread_local! {
        static ID: i32 = NEXT.fetch_add(1, Ordering::Relaxed);
    }
    ID.with(|id| *id)
}

/// The embedder's thread id: small and stable for a thread's lifetime.
#[cfg(all(feature = "threads", not(feature = "std")))]
pub(crate) fn managed_thread_id() -> i32 {
    rustclr_thread::thread::current().id().as_u64() as i32
}

/// One thread, one id.
#[cfg(not(feature = "threads"))]
pub(crate) fn managed_thread_id() -> i32 {
    1
}

/// Slots of a `Stopwatch`.
const WATCH_START: usize = 0;
const WATCH_ELAPSED: usize = 1;

fn new_stopwatch(interp: &mut Interpreter) -> rustclr_core::ExecResult<rustclr_gc::Handle> {
    let Some(type_id) = interp
        .loader
        .registry
        .find_type_by_name("System.Diagnostics.Stopwatch")
    else {
        return Err(rustclr_core::ExecutionError::MissingImplementation(
            "Stopwatch is not registered".into(),
        ));
    };
    let watch = interp.alloc_object(type_id);
    set_field(interp, watch, WATCH_START, Value::I64(-1));
    set_field(interp, watch, WATCH_ELAPSED, Value::I64(0));
    Ok(watch)
}

/// Ticks per second of `Stopwatch.GetTimestamp`, as .NET reports it: the
/// performance counter's 10 MHz on Windows, nanoseconds elsewhere. Matching it
/// is what lets a program that prints `Frequency` print the same thing.
pub(crate) const STOPWATCH_FREQUENCY: i64 =
    if cfg!(windows) { 10_000_000 } else { 1_000_000_000 };

fn now_nanos(interp: &mut Interpreter) -> i64 {
    interp.host.monotonic_nanos() as i64
}

fn nanos_to_timestamp(nanos: i64) -> i64 {
    (nanos as i128 * STOPWATCH_FREQUENCY as i128 / 1_000_000_000) as i64
}

/// `Stopwatch` ticks to `TimeSpan` ticks, which are 100 ns.
fn timestamp_to_timespan_ticks(ticks: i64) -> i64 {
    (ticks as i128 * 10_000_000 / STOPWATCH_FREQUENCY as i128) as i64
}

/// Time on the clock, in nanoseconds: what earlier runs added up to, plus the
/// current run.
fn elapsed_nanos(interp: &mut Interpreter, watch: rustclr_gc::Handle) -> i64 {
    let accumulated = field(interp, watch, WATCH_ELAPSED).as_i64().unwrap_or(0);
    let start = field(interp, watch, WATCH_START).as_i64().unwrap_or(-1);
    if start < 0 {
        return accumulated;
    }
    accumulated + (now_nanos(interp) - start).max(0)
}

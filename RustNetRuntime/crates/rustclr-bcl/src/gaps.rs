//! Framework members a UI toolkit reaches for that the rest of RustBCL did not
//! have yet. Found by running Avalonia: each one stopped it at start-up or
//! in its first frame. Grouped by the type they belong to; the bigger
//! families (spans, delegates, reflection) reuse the helpers of their own
//! modules.

#[allow(unused_imports)]
use crate::prelude::*;
use alloc::string::{String, ToString};
use alloc::vec;
use alloc::vec::Vec;

use rustclr_core::metadata::TypeSig;
use rustclr_core::types::{Primitive, TypeId};
use rustclr_core::{
    ArrayStorage, ByRef, ClrArray, ClrDelegate, ClrExceptionKind, ClrObject, ClrString, DelegateTarget, ExecResult,
    ExecutionError, Interpreter, TypeKind, Value,
};
use rustclr_gc::Handle;

use crate::collections::{field_handle, receiver};
use crate::spans::Source;
use crate::support::*;

const HASH_SEED: u64 = 0x9E37_79B9_7F4A_7C15;

pub fn register(interp: &mut Interpreter) {
    register_hashcode(interp);
    register_environment(interp);
    register_runtime(interp);
    register_delegates(interp);
    register_collections(interp);
    register_spans(interp);
    register_numbers(interp);
    register_text(interp);
    register_reflection(interp);
    register_misc(interp);
    register_file_streams(interp);
    register_data_slots(interp);
}

/// The generic method argument this native was reached through (`T` of
/// `Unsafe.SizeOf<T>()`), if the call site named one.
fn generic_arg(i: &Interpreter, n: usize) -> Option<rustclr_core::types::TypeId> {
    i.current_native_method().and_then(|m| i.loader.registry.method(m).generic_args.get(n).copied()).map(|t| crate::extras::exact_tuple(i, n, t))
}

fn primitive_size(p: Primitive) -> i32 {
    match p {
        Primitive::Boolean | Primitive::Byte | Primitive::SByte => 1,
        Primitive::Char | Primitive::Int16 | Primitive::UInt16 => 2,
        Primitive::Int32 | Primitive::UInt32 | Primitive::Single => 4,
        _ => 8,
    }
}

// -- HashCode ----------------------------------------------------------------

/// `HashCode` is a struct the caller holds; its state here is one `I64` in the
/// caller's slot, which `Add` updates through `this` and `ToHashCode` reads.
fn register_hashcode(interp: &mut Interpreter) {
    fn state(i: &mut Interpreter, a: &[Value]) -> ExecResult<(ByRef, u64)> {
        let Some(Value::Ref(r)) = a.first() else { return Err(ExecutionError::null_reference()) };
        let r = r.clone();
        let current = match i.load_indirect_public(r.clone())? {
            Value::I64(v) => v as u64,
            _ => HASH_SEED,
        };
        Ok((r, current))
    }
    for member in ["System.HashCode::Add/1", "System.HashCode::Add/2"] {
        interp.register_native(member, |i, a| {
            let (r, acc) = state(i, a)?;
            let value = arg(i, a, 1)?;
            let h = if a.len() > 2 && !arg(i, a, 2)?.is_null() {
                // Add(value, comparer): the comparer's GetHashCode.
                let comparer = arg(i, a, 2)?;
                crate::equality::Keying::of_items(i, &comparer, |i| i.method_arguments().first().copied())?.hash(i, &value)?
            } else {
                crate::equality::hash(i, &value)?
            };
            let acc = (acc.rotate_left(5) ^ h).wrapping_mul(0x100_0000_01B3);
            i.store_indirect_public(r, Value::I64(acc as i64))?;
            Ok(None)
        });
    }
    interp.register_native("System.HashCode::ToHashCode()", |i, a| {
        let (_, acc) = state(i, a)?;
        Ok(Some(Value::I32((acc ^ (acc >> 32)) as i32)))
    });
    interp.register_native("System.HashCode::AddBytes/1", |i, a| {
        let (r, mut acc) = state(i, a)?;
        let span = arg(i, a, 1)?;
        for v in crate::spans::values(i, &span).unwrap_or_default() {
            acc = (acc.rotate_left(5) ^ v.as_i64().unwrap_or(0) as u64).wrapping_mul(0x100_0000_01B3);
        }
        i.store_indirect_public(r, Value::I64(acc as i64))?;
        Ok(None)
    });
}

// -- Environment, AppContext, OperatingSystem ---------------------------------

fn register_environment(interp: &mut Interpreter) {
    use core::sync::atomic::{AtomicI32, Ordering};
    static EXIT_CODE: AtomicI32 = AtomicI32::new(0);

    interp.register_native("System.Environment::get_HasShutdownStarted()", |_i, _a| Ok(Some(Value::I32(0))));
    interp.register_native("System.Environment::get_ExitCode()", |_i, _a| Ok(Some(Value::I32(EXIT_CODE.load(Ordering::Relaxed)))));
    interp.register_native("System.Environment::set_ExitCode(int)", |i, a| {
        EXIT_CODE.store(arg_i32(i, a, 0)?, Ordering::Relaxed);
        Ok(None)
    });
    // Special folders: the per-user application-data folder is the one a
    // program actually writes to. With `std` it follows the host's
    // conventions; a device without them has a single data folder.
    for member in ["System.Environment::GetFolderPath/1", "System.Environment::GetFolderPath/2"] {
        interp.register_native(member, |i, a| {
            let folder = arg_i32(i, a, 0)?;
            let path = special_folder(folder);
            Ok(Some(string_value(i, &path)))
        });
    }
    #[cfg(not(managed_types))]
    interp.register_native("System.AppContext::TryGetSwitch(string,bool&)", |i, a| {
        if let Some(Value::Ref(r)) = a.get(1) {
            i.store_indirect_public(r.clone(), Value::I32(0))?;
        }
        Ok(Some(Value::I32(0)))
    });
    #[cfg(not(managed_types))]
    interp.register_native("System.AppContext::SetSwitch(string,bool)", |_i, _a| Ok(None));
}

fn special_folder(folder: i32) -> String {
    // ApplicationData 26, LocalApplicationData 28, UserProfile 40, Personal/MyDocuments 5, CommonApplicationData 35.
    #[cfg(feature = "std")]
    {
        let home = std::env::var("HOME").or_else(|_| std::env::var("USERPROFILE")).unwrap_or_default();
        let from = |var: &str, fallback: &str| std::env::var(var).unwrap_or_else(|_| fallback.to_string());
        match folder {
            26 => from("APPDATA", &format!("{home}/.config")),
            28 => from("LOCALAPPDATA", &format!("{home}/.local/share")),
            35 => from("PROGRAMDATA", "/usr/share"),
            40 | 5 => home,
            _ => String::new(),
        }
    }
    #[cfg(not(feature = "std"))]
    {
        match folder {
            26 | 28 | 35 => "/disk/APPDATA".to_string(),
            40 | 5 => "/disk".to_string(),
            _ => String::new(),
        }
    }
}

// -- Unsafe, RuntimeHelpers, MemberwiseClone, GC, Monitor, Thread ------------

fn register_runtime(interp: &mut Interpreter) {
    const UNSAFE: &str = "System.Runtime.CompilerServices.Unsafe";
    interp.register_native(k(format!("{UNSAFE}::SizeOf()")), |i, _a| {
        let size = match generic_arg(i, 0) {
            Some(t) => match layout_size(i, t, 0) {
                Some(n) => n as i32,
                None => {
                    let ty = i.loader.registry.ty(t);
                    if ty.kind.is_value_like() { (ty.instance_fields.len().max(1) * 8) as i32 } else { 8 }
                }
            },
            None => 8,
        };
        Ok(Some(Value::I32(size)))
    });
    // Reads and writes of a `T` through a raw pointer (`void*` / `ref byte`):
    // the value goes to the buffer as its byte image, laid out like the CLR
    // does for sequential unmanaged structs without padding. Avalonia's
    // compositor serializes every change this way.
    for name in ["WriteUnaligned/2", "Write/2"] {
        interp.register_native(k(format!("{UNSAFE}::{name}")), |i, a| {
            let t = generic_arg(i, 0);
            // The raw argument: `arg` would read through a `ref byte`.
            let raw = a.first().cloned().unwrap_or(Value::Null);
            let target = match byte_ref_as_pointer(i, &raw) { Some(p) => p, None => raw };
            let value = arg(i, a, 1)?;
            write_image(i, target, t, value)?;
            Ok(None)
        });
    }
    for name in ["ReadUnaligned/1", "Read/1"] {
        interp.register_native(k(format!("{UNSAFE}::{name}")), |i, a| {
            let t = generic_arg(i, 0);
            let raw = a.first().cloned().unwrap_or(Value::Null);
            let source = match byte_ref_as_pointer(i, &raw) { Some(p) => p, None => raw };
            Ok(Some(read_image(i, source, t)?))
        });
    }
    // A null managed reference: the interpreter has no address to make one
    // from, so it is the null value, and `IsNullRef` recognises it.
    interp.register_native(k(format!("{UNSAFE}::NullRef()")), |_i, _a| Ok(Some(Value::Null)));
    interp.register_native(k(format!("{UNSAFE}::IsNullRef/1")), |_i, a| {
        Ok(Some(Value::I32(matches!(a.first(), None | Some(Value::Null)) as i32)))
    });
    interp.register_native(k(format!("{UNSAFE}::SkipInit/1")), |_i, _a| Ok(None));
    interp.register_native(
        "System.Runtime.CompilerServices.RuntimeHelpers::IsReferenceOrContainsReferences()",
        |i, _a| {
            let answer = match generic_arg(i, 0) {
                Some(t) => {
                    let ty = i.loader.registry.ty(t);
                    let plain = !ty.instance_fields.is_empty() && i.image_size(t).is_some();
                    !(ty.primitive.is_some() || ty.kind == TypeKind::Enum || plain)
                }
                None => true,
            };
            Ok(Some(Value::I32(answer as i32)))
        },
    );
    interp.register_native("System.Object::MemberwiseClone()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        if let Some(copy) = i.heap.with::<ClrObject, _>(this, |o| (o.type_id, o.fields.clone())) {
            let h = i.alloc_object(copy.0);
            i.heap.with_mut::<ClrObject, _>(h, |o| o.fields = copy.1);
            return Ok(Some(Value::Obj(h)));
        }
        if let Some(array) = i.heap.with::<ClrArray, _>(this, |a| a.clone()) {
            return Ok(Some(Value::Obj(i.alloc_counted_array(array))));
        }
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native("System.Object::Finalize()", |_i, _a| Ok(None));
    for member in ["System.GC::AddMemoryPressure(long)", "System.GC::RemoveMemoryPressure(long)"] {
        interp.register_native(member, |_i, _a| Ok(None));
    }
    // Monitor.TryEnter: a lock nobody else holds is taken at once; one held
    // elsewhere would block here, because the interpreter's monitor has no
    // try-acquire. `lock`-style code is all the callers this has met.
    for member in ["System.Threading.Monitor::TryEnter(object)", "System.Threading.Monitor::TryEnter(object,int)"] {
        interp.register_native(member, |i, a| {
            let object = arg_handle(i, a, 0)?;
            i.monitor_enter(object);
            Ok(Some(Value::I32(1)))
        });
    }
    for member in ["System.Threading.Monitor::TryEnter(object,bool&)", "System.Threading.Monitor::TryEnter(object,int,bool&)", "System.Threading.Monitor::TryEnter/3"] {
        interp.register_native(member, |i, a| {
            let object = arg_handle(i, a, 0)?;
            i.monitor_enter(object);
            if let Some(Value::Ref(r)) = a.last() {
                i.store_indirect_public(r.clone(), Value::I32(1))?;
            }
            Ok(None)
        });
    }
    interp.register_native("System.Threading.Thread::Sleep/1", |i, a| {
        let ms = match arg(i, a, 0)? {
            Value::I64(ticks) => ticks / 10_000,
            other => other.as_i64().unwrap_or(0),
        };
        if ms > 0 {
            sleep_millis(i, ms as u64);
        }
        Ok(None)
    });
    interp.register_native("System.Threading.Thread::GetApartmentState()", |_i, _a| Ok(Some(Value::I32(1))));
    interp.register_native("System.Threading.Thread::TrySetApartmentState/1", |_i, _a| Ok(Some(Value::I32(0))));
    interp.register_native("System.Threading.Thread::SetApartmentState/1", |_i, _a| Ok(None));
}

// -- Delegate ----------------------------------------------------------------

fn register_delegates(interp: &mut Interpreter) {
    for ty in ["System.Delegate", "System.MulticastDelegate"] {
        interp.register_native(k(format!("{ty}::get_Target()")), |i, a| {
            let this = arg(i, a, 0)?;
            let Some((_, targets)) = crate::extras::delegate_targets(i, &this) else { return Ok(Some(Value::Null)) };
            Ok(Some(match targets.last() {
                Some(t) if !t.receiver.is_null() => Value::Obj(t.receiver),
                _ => Value::Null,
            }))
        });
        interp.register_native(k(format!("{ty}::get_Method()")), |i, a| {
            let this = arg(i, a, 0)?;
            let Some((_, targets)) = crate::extras::delegate_targets(i, &this) else { return Ok(Some(Value::Null)) };
            let Some(t) = targets.last() else { return Ok(Some(Value::Null)) };
            let declaring = t.construction.unwrap_or(i.loader.registry.method(t.method).declaring_type);
            Ok(Some(crate::reflection::new_member(i, "MethodInfo", t.method.0, declaring)))
        });
        interp.register_native(k(format!("{ty}::DynamicInvoke(object[])")), |i, a| {
            let this = arg(i, a, 0)?;
            let given = arg(i, a, 1)?.as_handle().filter(|h| !h.is_null());
            let args = given.map(|h| array_values(i, h)).unwrap_or_default();
            let Some((_, targets)) = crate::extras::delegate_targets(i, &this) else { return Err(ExecutionError::null_reference()) };
            let mut result = None;
            for t in targets {
                let mut args = args.clone();
                let mut target = Value::Null;
                if !i.loader.registry.method(t.method).is_static() {
                    target = if t.receiver.is_null() && !args.is_empty() { args.remove(0) } else { Value::Obj(t.receiver) };
                } else if !t.receiver.is_null() {
                    args.insert(0, Value::Obj(t.receiver));
                }
                result = crate::reflection::run_method_on(i, t.method, target, args, given, true, t.construction)?;
            }
            Ok(Some(result.unwrap_or(Value::Null)))
        });
    }
    // Delegate.CreateDelegate(Type, MethodInfo) / (Type, object, MethodInfo) /
    // (Type, MethodInfo, bool) and MethodInfo.CreateDelegate(Type[, object]).
    for member in ["System.Delegate::CreateDelegate/2", "System.Delegate::CreateDelegate/3", "System.Delegate::CreateDelegate/4"] {
        interp.register_native(member, |i, a| {
            let ty = crate::reflection::described(i, a, 0)?;
            let (target, method_arg) = match arg(i, a, 1)? {
                v if is_method_info(i, &v) || v.as_handle().is_some_and(|h| crate::emit::is_dynamic_handle(i, h)) => (Value::Null, v),
                v => (v, arg(i, a, 2)?),
            };
            let method = method_of(i, &method_arg)?;
            make_delegate(i, ty, target, method, &method_arg)
        });
    }
    for member in ["System.Reflection.MethodInfo::CreateDelegate/1", "System.Reflection.MethodInfo::CreateDelegate/2"] {
        interp.register_native(member, |i, a| {
            let info = arg(i, a, 0)?;
            let method = method_of(i, &info)?;
            let ty = crate::reflection::described(i, a, 1)?;
            let target = if a.len() > 2 { arg(i, a, 2)? } else { Value::Null };
            make_delegate(i, ty, target, method, &info)
        });
    }
    // CreateDelegate<T>() / CreateDelegate<T>(object): T from the call site.
    for member in ["System.Reflection.MethodInfo::CreateDelegate()", "System.Reflection.MethodInfo::CreateDelegate(object)"] {
        interp.register_native(member, |i, a| {
            let info = arg(i, a, 0)?;
            let method = method_of(i, &info)?;
            let Some(ty) = generic_arg(i, 0) else {
                return Err(ExecutionError::MissingImplementation("CreateDelegate<T>: T unknown here".into()));
            };
            let target = if a.len() > 1 { arg(i, a, 1)? } else { Value::Null };
            make_delegate(i, ty, target, method, &info)
        });
    }
}

fn is_method_info(i: &Interpreter, v: &Value) -> bool {
    let Some(h) = v.as_handle().filter(|h| !h.is_null()) else { return false };
    i.heap
        .with::<ClrObject, _>(h, |o| i.loader.registry.ty(o.type_id).name.ends_with("MethodInfo"))
        .unwrap_or(false)
}

fn method_of(i: &mut Interpreter, info: &Value) -> ExecResult<rustclr_core::types::MethodId> {
    let h = info.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
    if let Some(id) = crate::emit::finished_method_id(i, h) {
        return Ok(rustclr_core::types::MethodId(id?));
    }
    let id = i.heap.with::<ClrObject, _>(h, |o| o.fields.first().and_then(|v| v.as_i32())).flatten().unwrap_or(-1);
    if id < 0 {
        return Err(ExecutionError::null_reference());
    }
    Ok(rustclr_core::types::MethodId(id as u32))
}

fn make_delegate(
    i: &mut Interpreter,
    ty: rustclr_core::types::TypeId,
    target: Value,
    method: rustclr_core::types::MethodId,
    info: &Value,
) -> ExecResult<Option<Value>> {
    let (ty, shown) = match i.loader.registry.ty(ty).generic_definition {
        Some(definition) if i.loader.is_framework_type(definition) => (definition, ty),
        _ => (ty, rustclr_core::types::TypeId::INVALID),
    };
    let receiver = target.as_handle().unwrap_or(Handle::NULL);
    let method = match receiver.is_null() || i.loader.registry.method(method).is_static() {
        true => method,
        false => i.resolve_virtual_target(receiver, method)?,
    };
    let construction = crate::reflection::static_construction(i, core::slice::from_ref(info), method);
    let d = i.alloc_counted(ty, ClrDelegate { type_id: ty, shown, targets: vec![DelegateTarget { receiver, method, construction }] });
    Ok(Some(Value::Obj(d)))
}

// -- collections -------------------------------------------------------------

fn register_collections(interp: &mut Interpreter) {
    // The non-generic ICollection over any framework collection.
    for member in ["System.Collections.ICollection::CopyTo/2", "System.Collections.Generic.ICollection`1::CopyTo/2"] {
        interp.register_native(member, |i, a| {
            let this = arg(i, a, 0)?;
            let target = arg_handle(i, a, 1)?;
            let index = arg_i32(i, a, 2)?.max(0) as usize;
            let values = crate::collections::sequence_values(i, &this)?;
            let room = i.heap.with::<ClrArray, _>(target, |arr| arr.len()).unwrap_or(0);
            if index + values.len() > room {
                return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Destination array was not long enough."));
            }
            i.heap.with_mut::<ClrArray, _>(target, |arr| {
                for (n, v) in values.iter().enumerate() {
                    arr.storage.set(index + n, v);
                }
            });
            Ok(None)
        });
    }
    interp.register_native("System.Collections.ICollection::get_IsSynchronized()", |_i, _a| Ok(Some(Value::I32(0))));
    interp.register_native("System.Collections.ICollection::get_SyncRoot()", |i, a| Ok(Some(arg(i, a, 0)?)));
    const MARSHAL: &str = "System.Runtime.InteropServices.CollectionsMarshal";
    // GetValueRefOrAddDefault(dict, key, out exists) -> ref TValue: a path to
    // the value's slot in the dictionary's value array.
    interp.register_native(k(format!("{MARSHAL}::GetValueRefOrAddDefault/3")), |i, a| {
        let dict = arg_handle(i, a, 0)?;
        let key = arg(i, a, 1)?;
        let place = crate::table::locate(i, dict, &key)?;
        let (index, existed) = match place.index {
            Some(n) => (n, true),
            None => {
                let default = crate::extras::default_of_arg(i, 2);
                (crate::table::insert(i, dict, place, key, Some(default))?, false)
            }
        };
        if let Some(Value::Ref(r)) = a.get(2) {
            i.store_indirect_public(r.clone(), Value::I32(existed as i32))?;
        }
        let values = field_handle(i, dict, crate::table::VALUES);
        Ok(Some(Value::Ref(ByRef::ArrayElement { array: values, index: index as u32 })))
    });
    interp.register_native(k(format!("{MARSHAL}::GetValueRefOrNullRef/2")), |i, a| {
        let dict = arg_handle(i, a, 0)?;
        let key = arg(i, a, 1)?;
        match crate::table::find(i, dict, &key)? {
            Some(n) => {
                let values = field_handle(i, dict, crate::table::VALUES);
                Ok(Some(Value::Ref(ByRef::ArrayElement { array: values, index: n as u32 })))
            }
            None => Ok(Some(Value::Null)),
        }
    });
    // Capacity hints: storage grows on demand, so these have nothing to do.
    for member in [
        "System.Collections.Generic.Dictionary`2::EnsureCapacity(int)",
        "System.Collections.Generic.List`1::EnsureCapacity(int)",
        "System.Collections.Generic.HashSet`1::EnsureCapacity(int)",
        "System.Collections.Generic.Queue`1::EnsureCapacity(int)",
        "System.Collections.Generic.Stack`1::EnsureCapacity(int)",
    ] {
        interp.register_native(member, |i, a| Ok(Some(Value::I32(arg_i32(i, a, 1)?))));
    }
    for member in [
        "System.Collections.Generic.List`1::TrimExcess()",
        "System.Collections.Generic.Queue`1::TrimExcess()",
        "System.Collections.Generic.Stack`1::TrimExcess()",
    ] {
        interp.register_native(member, |_i, _a| Ok(None));
    }
    // A table closes the holes its removals left, which shows in where the
    // next entry goes.
    for member in ["Dictionary`2::TrimExcess()", "Dictionary`2::TrimExcess(int)"] {
        interp.register_native(k(format!("System.Collections.Generic.{member}")), |i, a| {
            let this = arg_handle(i, a, 0)?;
            crate::table::trim(i, this, true).map(|()| None)
        });
    }
    interp.register_native("System.Collections.Generic.HashSet`1::TrimExcess()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        crate::table::trim(i, this, false).map(|()| None)
    });
    // Queue/Stack TryDequeue / TryPeek / TryPop: the item, or the default.
    for (member, take, front) in [
        ("System.Collections.Generic.Queue`1::TryDequeue(!0&)", true, true),
        ("System.Collections.Generic.Queue`1::TryPeek(!0&)", false, true),
        ("System.Collections.Generic.Stack`1::TryPop(!0&)", true, false),
        ("System.Collections.Generic.Stack`1::TryPeek(!0&)", false, false),
    ] {
        let f: fn(&mut Interpreter, &[Value]) -> ExecResult<Option<Value>> = match (take, front) {
            (true, true) => |i, a| try_take(i, a, true, true),
            (false, true) => |i, a| try_take(i, a, false, true),
            (true, false) => |i, a| try_take(i, a, true, false),
            (false, false) => |i, a| try_take(i, a, false, false),
        };
        interp.register_native(member, f);
    }
    // Array.Sort / BinarySearch / Reverse over a range, with a comparer.
    interp.register_native("System.Array::Sort/4", |i, a| {
        let array = crate::extras::array_handle(i, a, 0)?;
        let second = arg(i, a, 1)?;
        if let Some(index) = second.as_i32() {
            let length = arg_i32(i, a, 2)?;
            let comparer = arg(i, a, 3)?;
            let comparer = comparer.as_handle().filter(|h| !h.is_null()).map(|_| comparer.clone());
            return crate::extras::sort_keys_items(i, array, None, comparer, index as usize, length as usize);
        }
        // Sort(keys, items, index, length)
        let items = second.as_handle().filter(|h| !h.is_null());
        let index = arg_i32(i, a, 2)?;
        let length = arg_i32(i, a, 3)?;
        crate::extras::sort_keys_items(i, array, items, None, index as usize, length as usize)
    });
    // Two and three arguments are the whole array: (array, value[, comparer]).
    for member in ["System.Array::BinarySearch/2", "System.Array::BinarySearch/3", "System.Array::BinarySearch/4", "System.Array::BinarySearch/5"] {
        interp.register_native(member, |i, a| {
            let array = crate::extras::array_handle(i, a, 0)?;
            let values = crate::collections::elements(i, array);
            let (index, length, at) = match a.len() {
                0..=3 => (0, values.len() as i32, 1),
                _ => (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?, 3),
            };
            let value = arg(i, a, at)?;
            let comparer = a.get(at + 1).cloned().unwrap_or(Value::Null);
            let mut compare = crate::collections::comparison_from(i, comparer)?;
            let (mut lo, mut hi) = (index, index + length - 1);
            while lo <= hi {
                let mid = lo + (hi - lo) / 2;
                let c = compare(i, &values[mid as usize], &value)?;
                match c {
                    core::cmp::Ordering::Equal => return Ok(Some(Value::I32(mid))),
                    core::cmp::Ordering::Less => lo = mid + 1,
                    core::cmp::Ordering::Greater => hi = mid - 1,
                }
            }
            Ok(Some(Value::I32(!lo)))
        });
    }
    interp.register_native("System.Array::Reverse/3", |i, a| {
        let array = crate::extras::array_handle(i, a, 0)?;
        let index = arg_i32(i, a, 1)? as usize;
        let length = arg_i32(i, a, 2)? as usize;
        let mut values = crate::collections::elements(i, array);
        if index + length > values.len() {
            return Err(out_of_range("length"));
        }
        values[index..index + length].reverse();
        crate::extras::write_array(i, array, &values);
        Ok(None)
    });
}

fn try_take(i: &mut Interpreter, a: &[Value], take: bool, front: bool) -> ExecResult<Option<Value>> {
    let this = receiver(i, a)?;
    let (items, head) = crate::collections::linear(i, this);
    let found = crate::collections::element_count(i, items) > head;
    let value = match (found, take) {
        (false, _) => crate::extras::default_in(i, this, 0),
        (true, true) => crate::collections::linear_take(i, a, front)?.unwrap_or(Value::Null),
        (true, false) => crate::collections::linear_peek(i, a, front)?.unwrap_or(Value::Null),
    };
    if let Some(Value::Ref(r)) = a.get(1) {
        i.store_indirect_public(r.clone(), value)?;
    }
    Ok(Some(Value::I32(found as i32)))
}

// -- spans -------------------------------------------------------------------

fn span_text(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Vec<u16>> {
    let (source, start, length) = crate::spans::window_of(i, a, n)?;
    Ok(crate::spans::contents(i, source, start, length)?.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect())
}

fn is_space(u: u16) -> bool {
    char::from_u32(u as u32).map(|c| c.is_whitespace()).unwrap_or(false)
}

fn register_spans(interp: &mut Interpreter) {
    for ty in ["System.Span`1", "System.ReadOnlySpan`1", "System.Memory`1", "System.ReadOnlyMemory`1"] {
        interp.register_native(k(format!("{ty}::get_Empty()")), |i, _a| {
            let object = i.loader.core().object;
            let empty = i.alloc_array(object, 0);
            Ok(Some(Value::Obj(crate::spans::new_window(i, empty, 0, 0)?)))
        });
    }
    interp.register_native("System.Span`1::Fill(!0)", |i, a| {
        let (source, start, length) = crate::spans::window_of(i, a, 0)?;
        let value = arg(i, a, 1)?;
        let values = vec![value; length as usize];
        crate::spans::write_window(i, &source, start, &values)?;
        Ok(None)
    });
    interp.register_native("System.Span`1::Clear()", |i, a| {
        let (source, start, length) = crate::spans::window_of(i, a, 0)?;
        let zero = match &source {
            Source::Array(h) => {
                let h = *h;
                let element = i.heap.with::<ClrArray, _>(h, |arr| arr.element_type).unwrap_or(i.loader.core().object);
                i.zero_of(element)
            }
            Source::Place { of, .. } if of.is_valid() => i.zero_of(*of),
            _ => Value::I32(0),
        };
        crate::spans::write_window(i, &source, start, &vec![zero; length as usize])?;
        Ok(None)
    });

    const EXT: &str = "System.MemoryExtensions";
    // Trim / TrimStart / TrimEnd over characters: a span over a new string
    // (a string *is* a span here).
    for (member, front, back) in [
        ("Trim/1", true, true),
        ("TrimStart/1", true, false),
        ("TrimEnd/1", false, true),
    ] {
        let f: fn(&mut Interpreter, &[Value]) -> ExecResult<Option<Value>> = match (front, back) {
            (true, true) => |i, a| trim(i, a, true, true),
            (true, false) => |i, a| trim(i, a, true, false),
            _ => |i, a| trim(i, a, false, true),
        };
        interp.register_native(k(format!("{EXT}::{member}")), f);
    }
    interp.register_native(k(format!("{EXT}::TrimEnd/2")), |i, a| {
        let units = span_text(i, a, 0)?;
        let chars = span_text(i, a, 1)?;
        let mut end = units.len();
        while end > 0 && chars.contains(&units[end - 1]) {
            end -= 1;
        }
        text_span(i, &units[..end])
    });
    interp.register_native(k(format!("{EXT}::IsWhiteSpace/1")), |i, a| {
        let units = span_text(i, a, 0)?;
        Ok(Some(Value::I32(units.iter().all(|u| is_space(*u)) as i32)))
    });
    interp.register_native(k(format!("{EXT}::Equals/3")), |i, a| {
        let x = String::from_utf16_lossy(&span_text(i, a, 0)?);
        let y = String::from_utf16_lossy(&span_text(i, a, 1)?);
        let mode = arg_i32(i, a, 2)?;
        // StringComparison: odd values ignore case.
        let same = if mode % 2 == 1 { x.to_lowercase() == y.to_lowercase() } else { x == y };
        Ok(Some(Value::I32(same as i32)))
    });
    interp.register_native(k(format!("{EXT}::Reverse/1")), |i, a| {
        let (source, start, length) = crate::spans::window_of(i, a, 0)?;
        let mut values = crate::spans::contents(i, source.clone(), start, length)?;
        values.reverse();
        crate::spans::write_window(i, &source, start, &values)?;
        Ok(None)
    });
    // Sort(keys, items): sorts both by the keys.
    // Sort(span, comparison), Sort(span, comparer) and Sort(keys, items), the
    // last one with a comparer or a comparison too.
    for member in ["Sort/2", "Sort/3"] {
        interp.register_native(k(format!("{EXT}::{member}")), |i, a| {
            let (ks, kstart, klen) = crate::spans::window_of(i, a, 0)?;
            let second = arg(i, a, 1)?;
            let is_span = second.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_of(h)).is_some_and(|t| i.loader.registry.ty(t).name.starts_with("Span`1"));
            let paired = a.len() > 2 || is_span;
            let comparer = if a.len() > 2 { arg(i, a, 2)? } else if paired { Value::Null } else { second };
            // `TComparer` may be a struct, which is not boxed here.
            let kind = i.current_native_method().and_then(|m| i.loader.registry.method(m).generic_args.last().copied());
            let comparer = match kind.filter(|t| i.loader.registry.ty(*t).kind.is_value_like() && comparer.as_handle().is_none_or(|h| h.is_null())) {
                Some(t) if a.len() > 2 || !paired => Value::Obj(i.box_value(t, comparer)),
                _ => comparer,
            };
            let keys = crate::spans::contents(i, ks.clone(), kstart, klen)?;
            let mut compare = crate::collections::comparison_from(i, comparer)?;
            if !paired {
                let sorted = crate::collections::merge_sort_by(i, keys, &mut *compare)?;
                crate::spans::write_window(i, &ks, kstart, &sorted)?;
                return Ok(None);
            }
            let (vs, vstart, vlen) = crate::spans::window_of(i, a, 1)?;
            if vlen != klen {
                return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Length of items must be same as length of keys."));
            }
            let values = crate::spans::contents(i, vs.clone(), vstart, vlen)?;
            let numbers = (0..keys.len()).map(|n| Value::I32(n as i32)).collect();
            let order = crate::collections::merge_sort_by(i, numbers, &mut |i, x, y| {
                let at = |v: &Value| v.as_i32().unwrap_or(0) as usize;
                compare(i, &keys[at(x)], &keys[at(y)])
            })?;
            let by = |of: &[Value]| -> Vec<Value> { order.iter().map(|n| of[n.as_i32().unwrap_or(0) as usize].clone()).collect() };
            crate::spans::write_window(i, &ks, kstart, &by(&keys))?;
            crate::spans::write_window(i, &vs, vstart, &by(&values))?;
            Ok(None)
        });
    }
    for member in ["BinarySearch/2", "BinarySearch/3"] {
        interp.register_native(k(format!("{EXT}::{member}")), |i, a| {
            let (source, start, length) = crate::spans::window_of(i, a, 0)?;
            let values = crate::spans::contents(i, source, start, length)?;
            let value = arg(i, a, 1)?;
            let comparer = if a.len() > 2 { arg(i, a, 2)? } else { Value::Null };
            let mut compare = crate::collections::comparison_from(i, comparer)?;
            let (mut lo, mut hi) = (0i32, values.len() as i32 - 1);
            while lo <= hi {
                let mid = lo + (hi - lo) / 2;
                let c = compare(i, &values[mid as usize], &value)?;
                match c {
                    core::cmp::Ordering::Equal => return Ok(Some(Value::I32(mid))),
                    core::cmp::Ordering::Less => lo = mid + 1,
                    core::cmp::Ordering::Greater => hi = mid - 1,
                }
            }
            Ok(Some(Value::I32(!lo)))
        });
    }

    const MM: &str = "System.Runtime.InteropServices.MemoryMarshal";
    // TryGetArray(memory, out ArraySegment<T>): the array behind a window.
    interp.register_native(k(format!("{MM}::TryGetArray/2")), |i, a| {
        let (source, start, length) = crate::spans::window_of(i, a, 0)?;
        let Source::Array(array) = source else {
            return Ok(Some(Value::I32(0)));
        };
        if array.is_null() {
            return Ok(Some(Value::I32(0)));
        }
        // The segment covers the whole span; a window that is not the whole
        // array is copied out first (the managed ArraySegment has no notion
        // of the window objects spans are made of).
        let segment = match i.loader.type_or_offer("System.ArraySegment`1")? {
            Some(t) => Value::Struct(rustclr_core::value::StructRef::new(rustclr_core::value::StructValue {
                type_id: t,
                fields: vec![Value::Obj(array), Value::I32(start), Value::I32(length)],
            })),
            None => return Ok(Some(Value::I32(0))),
        };
        if let Some(Value::Ref(r)) = a.get(1) {
            i.store_indirect_public(r.clone(), segment)?;
        }
        Ok(Some(Value::I32(1)))
    });
    interp.register_native(k(format!("{MM}::TryGetString/4")), |i, a| {
        let value = arg(i, a, 0)?;
        let text = value.as_handle().filter(|h| !h.is_null()).and_then(|h| i.heap.with::<ClrString, _>(h, |_| h));
        let (_, start, length) = crate::spans::window_of(i, a, 0)?;
        let found = text.is_some();
        let outs = [
            text.map(Value::Obj).unwrap_or(Value::Null),
            Value::I32(if found { start } else { 0 }),
            Value::I32(if found { length } else { 0 }),
        ];
        for (n, v) in outs.into_iter().enumerate() {
            if let Some(Value::Ref(r)) = a.get(n + 1) {
                i.store_indirect_public(r.clone(), v)?;
            }
        }
        Ok(Some(Value::I32(found as i32)))
    });
    interp.register_native(k(format!("{MM}::TryGetMemoryManager/2")), |_i, _a| Ok(Some(Value::I32(0))));
    interp.register_native(k(format!("{MM}::TryGetMemoryManager/4")), |_i, _a| Ok(Some(Value::I32(0))));
    // GetReference(span) -> ref T: the first element's slot.
    interp.register_native(k(format!("{MM}::GetReference/1")), |i, a| {
        let (source, start, length) = crate::spans::window_of(i, a, 0)?;
        match source {
            Source::Array(array) if !array.is_null() && length > 0 => {
                Ok(Some(Value::Ref(ByRef::ArrayElement { array, index: start as u32 })))
            }
            _ => Ok(Some(Value::Null)),
        }
    });
    interp.register_native(k(format!("{MM}::GetArrayDataReference/1")), |i, a| {
        let array = arg_handle(i, a, 0)?;
        Ok(Some(Value::Ref(ByRef::ArrayElement { array, index: 0 })))
    });
}

fn trim(i: &mut Interpreter, a: &[Value], front: bool, back: bool) -> ExecResult<Option<Value>> {
    let units = span_text(i, a, 0)?;
    let (mut s, mut e) = (0, units.len());
    if front {
        while s < e && is_space(units[s]) {
            s += 1;
        }
    }
    if back {
        while e > s && is_space(units[e - 1]) {
            e -= 1;
        }
    }
    text_span(i, &units[s..e])
}

/// A read-only span over these characters: a window over a char array, the
/// shape `"text".AsSpan()` makes, so every span member reads it.
fn text_span(i: &mut Interpreter, units: &[u16]) -> ExecResult<Option<Value>> {
    let text = String::from_utf16_lossy(units);
    let array = crate::support::char_array(i, &text);
    let length = crate::spans::array_length(i, array)?;
    Ok(Some(Value::Obj(crate::spans::new_window(i, array, 0, length)?)))
}

// -- numbers -----------------------------------------------------------------

fn register_numbers(interp: &mut Interpreter) {
    // IntPtr is a `NativeInt` slot.
    for member in ["System.IntPtr::.ctor(int)", "System.IntPtr::.ctor(long)", "System.UIntPtr::.ctor(uint)", "System.UIntPtr::.ctor(ulong)"] {
        interp.register_native(member, |i, a| {
            let v = arg(i, a, 1)?.as_i64().unwrap_or(0);
            if let Some(Value::Ref(r)) = a.first() {
                i.store_indirect_public(r.clone(), Value::NativeInt(v))?;
                return Ok(None);
            }
            Ok(Some(Value::NativeInt(v)))
        });
    }
    fn this_int(i: &mut Interpreter, a: &[Value]) -> ExecResult<i64> {
        let v = match a.first() {
            Some(Value::Ref(r)) => i.load_indirect_public(r.clone())?,
            Some(v) => v.clone(),
            None => Value::Null,
        };
        Ok(i.in_an_integer(v).as_i64().unwrap_or(0))
    }
    interp.register_native("System.IntPtr::ToInt32()", |i, a| Ok(Some(Value::I32(this_int(i, a)? as i32))));
    interp.register_native("System.IntPtr::ToInt64()", |i, a| Ok(Some(Value::I64(this_int(i, a)?))));
    // A pointer held in an IntPtr stays that pointer: `(void*)p` must still
    // reach its buffer.
    for name in ["System.IntPtr::ToPointer()", "System.UIntPtr::ToPointer()"] {
        interp.register_native(name, |i, a| {
            let v = match a.first() {
                Some(Value::Ref(r)) => i.load_indirect_public(r.clone())?,
                Some(v) => v.clone(),
                None => Value::Null,
            };
            Ok(Some(match v {
                Value::Ptr(p) => Value::Ptr(p),
                other => Value::NativeInt(other.as_i64().unwrap_or(0)),
            }))
        });
    }
    // The operators of code compiled before C# had `nint`: they are calls.
    fn whole(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<i64> {
        let v = arg(i, a, n)?;
        Ok(i.in_an_integer(v).as_i64().unwrap_or(0))
    }
    fn moved(i: &mut Interpreter, a: &[Value], back: bool) -> ExecResult<Option<Value>> {
        let by = whole(i, a, 1)?;
        let by = if back { by.wrapping_neg() } else { by };
        Ok(Some(match arg(i, a, 0)? {
            Value::Ptr(p) if !p.is_null() => Value::Ptr(p.offset_by(by)),
            v => Value::NativeInt(i.in_an_integer(v).as_i64().unwrap_or(0).wrapping_add(by)),
        }))
    }
    for of in ["System.IntPtr", "System.UIntPtr"] {
        let mut member = |name: &str, f: rustclr_core::NativeFn| interp.register_native(format!("{of}::{name}"), f);
        member(".ctor(void*)", |i, a| {
            let v = arg(i, a, 1)?;
            if let Some(Value::Ref(r)) = a.first() {
                i.store_indirect_public(r.clone(), v)?;
                return Ok(None);
            }
            Ok(Some(v))
        });
        member("op_Equality/2", |i, a| Ok(Some(Value::I32((whole(i, a, 0)? == whole(i, a, 1)?) as i32))));
        member("op_Inequality/2", |i, a| Ok(Some(Value::I32((whole(i, a, 0)? != whole(i, a, 1)?) as i32))));
        for name in ["op_Addition/2", "Add/2"] {
            member(name, |i, a| moved(i, a, false));
        }
        for name in ["op_Subtraction/2", "Subtract/2"] {
            member(name, |i, a| moved(i, a, true));
        }
        // To or from a number or a pointer: which one, the result's type says.
        member("op_Explicit/1", |i, a| {
            let v = arg(i, a, 0)?;
            let to = i.current_native_method().map(|m| i.loader.registry.method_shared(m)).map(|m| m.signature.return_type.clone());
            Ok(Some(match to {
                Some(TypeSig::I4 | TypeSig::U4) => Value::I32(i.in_an_integer(v).as_i64().unwrap_or(0) as i32),
                Some(TypeSig::I8 | TypeSig::U8) => Value::I64(i.in_an_integer(v).as_i64().unwrap_or(0)),
                _ => match v {
                    Value::Ptr(_) => v,
                    v => Value::NativeInt(i.in_an_integer(v).as_i64().unwrap_or(0)),
                },
            }))
        });
    }
    interp.register_native("System.IntPtr::get_Size()", |_i, _a| Ok(Some(Value::I32(8))));
    interp.register_native("System.UIntPtr::ToUInt64()", |i, a| Ok(Some(Value::I64(this_int(i, a)?))));
    interp.register_native("System.UIntPtr::ToUInt32()", |i, a| Ok(Some(Value::I32(this_int(i, a)? as i32))));
    interp.register_native("System.Math::DivRem(int,int,int&)", |i, a| {
        let (x, y) = (arg_i32(i, a, 0)?, arg_i32(i, a, 1)?);
        if y == 0 {
            return Err(ExecutionError::exception(ClrExceptionKind::DivideByZero, "Attempted to divide by zero."));
        }
        if let Some(Value::Ref(r)) = a.get(2) {
            i.store_indirect_public(r.clone(), Value::I32(x.wrapping_rem(y)))?;
        }
        Ok(Some(Value::I32(x.wrapping_div(y))))
    });
    interp.register_native("System.Math::DivRem(long,long,long&)", |i, a| {
        let (x, y) = (arg_i64(i, a, 0)?, arg_i64(i, a, 1)?);
        if y == 0 {
            return Err(ExecutionError::exception(ClrExceptionKind::DivideByZero, "Attempted to divide by zero."));
        }
        if let Some(Value::Ref(r)) = a.get(2) {
            i.store_indirect_public(r.clone(), Value::I64(x.wrapping_rem(y)))?;
        }
        Ok(Some(Value::I64(x.wrapping_div(y))))
    });
    interp.register_native("System.BitConverter::DoubleToUInt64Bits(double)", |i, a| {
        Ok(Some(Value::I64(arg_f64(i, a, 0)?.to_bits() as i64)))
    });
    interp.register_native("System.BitConverter::UInt64BitsToDouble(ulong)", |i, a| {
        Ok(Some(Value::F(f64::from_bits(arg_i64(i, a, 0)? as u64))))
    });
    interp.register_native("System.BitConverter::SingleToUInt32Bits(float)", |i, a| {
        Ok(Some(Value::I32((arg_f64(i, a, 0)? as f32).to_bits() as i32)))
    });
    interp.register_native("System.BitConverter::UInt32BitsToSingle(uint)", |i, a| {
        Ok(Some(Value::F(f32::from_bits(arg_i32(i, a, 0)? as u32) as f64)))
    });
    for (member, width) in [
        ("System.BitConverter::GetBytes(uint)", 4usize),
        ("System.BitConverter::GetBytes(ushort)", 2),
        ("System.BitConverter::GetBytes(ulong)", 8),
    ] {
        let f: fn(&mut Interpreter, &[Value]) -> ExecResult<Option<Value>> = match width {
            2 => |i, a| { let v = arg_i64(i, a, 0)?; Ok(Some(Value::Obj(byte_array(i, &(v as u16).to_le_bytes())))) },
            4 => |i, a| { let v = arg_i64(i, a, 0)?; Ok(Some(Value::Obj(byte_array(i, &(v as u32).to_le_bytes())))) },
            _ => |i, a| { let v = arg_i64(i, a, 0)?; Ok(Some(Value::Obj(byte_array(i, &(v as u64).to_le_bytes())))) },
        };
        interp.register_native(member, f);
    }
    crate::codes::register(interp);
}

// -- text --------------------------------------------------------------------

fn register_text(interp: &mut Interpreter) {
    interp.register_native("System.Char::IsNumber(char)", |i, a| {
        let c = char::from_u32(arg_i32(i, a, 0)? as u32).unwrap_or('\0');
        Ok(Some(Value::I32(c.is_numeric() as i32)))
    });
    interp.register_native("System.Char::IsNumber(string,int)", |i, a| {
        let units = utf16_arg(i, a, 0)?;
        let n = arg_i32(i, a, 1)? as usize;
        let c = units.get(n).and_then(|u| char::from_u32(*u as u32)).unwrap_or('\0');
        Ok(Some(Value::I32(c.is_numeric() as i32)))
    });
    interp.register_native("System.Char::IsWhiteSpace(string,int)", |i, a| {
        let units = utf16_arg(i, a, 0)?;
        let n = arg_i32(i, a, 1)? as usize;
        Ok(Some(Value::I32(units.get(n).map(|u| is_space(*u)).unwrap_or(false) as i32)))
    });
    interp.register_native("System.Char::IsSurrogatePair(string,int)", |i, a| {
        let units = utf16_arg(i, a, 0)?;
        let n = arg_i32(i, a, 1)? as usize;
        let pair = n + 1 < units.len()
            && (0xD800..0xDC00).contains(&units[n])
            && (0xDC00..0xE000).contains(&units[n + 1]);
        Ok(Some(Value::I32(pair as i32)))
    });
    interp.register_native("System.Char::IsSurrogate(string,int)", |i, a| {
        let units = utf16_arg(i, a, 0)?;
        let n = arg_i32(i, a, 1)? as usize;
        Ok(Some(Value::I32(units.get(n).map(|u| (0xD800..0xE000).contains(u)).unwrap_or(false) as i32)))
    });
    interp.register_native("System.Text.StringBuilder::get_Capacity()", |i, a| Ok(Some(Value::I32(crate::strings::room(i, a)?))));
    interp.register_native("System.Text.StringBuilder::set_Capacity(int)", |i, a| {
        let (this, capacity) = (arg_handle(i, a, 0)?, arg_i32(i, a, 1)?);
        if capacity < crate::strings::builder_len(i, this) as i32 {
            return Err(ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, "capacity was less than the current size. (Parameter 'value')"));
        }
        crate::strings::set_room(i, a, capacity)?;
        Ok(None)
    });
    interp.register_native("System.Text.StringBuilder::EnsureCapacity(int)", |i, a| {
        let (now, wanted) = (crate::strings::room(i, a)?, arg_i32(i, a, 1)?);
        if wanted > now {
            crate::strings::set_room(i, a, wanted)?;
        }
        Ok(Some(Value::I32(now.max(wanted))))
    });
    interp.register_native("System.IO.Path::GetPathRoot(string)", |i, a| {
        let path = arg_string_or_empty(i, a, 0)?;
        let root = if path.starts_with('/') || path.starts_with('\\') {
            path[..1].to_string()
        } else if path.len() >= 2 && path.as_bytes()[1] == b':' {
            let mut r = path[..2].to_string();
            if path.len() > 2 && (path.as_bytes()[2] == b'\\' || path.as_bytes()[2] == b'/') {
                r.push(path.as_bytes()[2] as char);
            }
            r
        } else {
            String::new()
        };
        Ok(Some(if path.is_empty() { Value::Null } else { string_value(i, &root) }))
    });
    for member in ["System.IO.Path::GetInvalidPathChars()", "System.IO.Path::GetInvalidFileNameChars()"] {
        interp.register_native(member, |i, _a| {
            let file = i
                .current_native_method()
                .map(|m| i.loader.registry.method(m).name.contains("FileName"))
                .unwrap_or(false);
            let mut chars: String = (0u8..32).map(|b| b as char).collect();
            chars.push('\0');
            if file {
                chars.push_str("\"<>|:*?\\/");
            } else {
                chars.push('|');
            }
            Ok(Some(Value::Obj(char_array(i, &chars))))
        });
    }
    interp.register_native("System.IO.Directory::GetCurrentDirectory()", |i, _a| {
        Ok(Some(string_value(i, &crate::paths::current_dir())))
    });
    interp.register_native("System.IO.Directory::SetCurrentDirectory(string)", |i, a| crate::files::set_current(i, a));
    // Guid is a string here; these convert to and from the 16 bytes .NET
    // uses (the first three groups little-endian).
    fn guid_bytes(i: &mut Interpreter, a: &[Value]) -> ExecResult<[u8; 16]> {
        let this = match a.first() {
            Some(Value::Ref(r)) => i.load_indirect_public(r.clone())?,
            Some(v) => v.clone(),
            None => Value::Null,
        };
        Ok(guid_image(i, &this))
    }
    interp.register_native("System.Guid::ToByteArray()", |i, a| {
        let out = guid_bytes(i, a)?;
        Ok(Some(Value::Obj(byte_array(i, &out))))
    });
    // TryWriteBytes(Span<byte>): the 16 bytes into the span, false when it
    // is shorter.
    interp.register_native("System.Guid::TryWriteBytes/1", |i, a| {
        let out = guid_bytes(i, a)?;
        let (source, start, length) = crate::spans::window_of(i, a, 1)?;
        if length < 16 {
            return Ok(Some(Value::I32(0)));
        }
        let values: Vec<Value> = out.iter().map(|b| Value::I32(*b as i32)).collect();
        crate::spans::write_window(i, &source, start, &values)?;
        Ok(Some(Value::I32(1)))
    });
    // new Guid(int a, short b, short c, byte d..k): the field form.
    interp.register_native("System.Guid::.ctor(int,short,short,byte,byte,byte,byte,byte,byte,byte,byte)", |i, a| {
        let off = if matches!(a.first(), Some(Value::Ref(_))) { 1 } else { 0 };
        let mut n = [0i64; 11];
        for (k, slot) in n.iter_mut().enumerate() {
            *slot = arg_i64(i, a, off + k)?;
        }
        let mut text = format!("{:08x}-{:04x}-{:04x}-", n[0] as u32, n[1] as u16, n[2] as u16);
        for (k, b) in n[3..].iter().enumerate() {
            if k == 2 {
                text.push('-');
            }
            text.push_str(&format!("{:02x}", *b as u8));
        }
        let v = string_value(i, &text);
        if let Some(Value::Ref(r)) = a.first() {
            i.store_indirect_public(r.clone(), v)?;
            return Ok(None);
        }
        Ok(Some(v))
    });
    interp.register_native("System.Guid::.ctor(byte[])", |i, a| {
        let bytes = arg_bytes(i, a, 1)?;
        if bytes.len() != 16 {
            return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Byte array for Guid must be exactly 16 bytes long."));
        }
        let v = string_value(i, &guid_text(&bytes));
        if let Some(Value::Ref(r)) = a.first() {
            i.store_indirect_public(r.clone(), v)?;
            return Ok(None);
        }
        Ok(Some(v))
    });
}

/// The sixteen bytes of a `Guid`, whose value here is its text.
pub(crate) fn guid_image(i: &Interpreter, this: &Value) -> [u8; 16] {
    let units = this.as_handle().and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.units.clone())).unwrap_or_default();
    let text = String::from_utf16_lossy(&units).replace('-', "");
    let mut out = [0u8; 16];
    for (n, b) in out.iter_mut().enumerate() {
        *b = u8::from_str_radix(text.get(n * 2..n * 2 + 2).unwrap_or("00"), 16).unwrap_or(0);
    }
    out[0..4].reverse();
    out[4..6].reverse();
    out[6..8].reverse();
    out
}

/// The text of the `Guid` with these sixteen bytes.
pub(crate) fn guid_text(bytes: &[u8]) -> String {
    let mut b = [0u8; 16];
    b.copy_from_slice(bytes);
    b[0..4].reverse();
    b[4..6].reverse();
    b[6..8].reverse();
    let hex: String = b.iter().map(|x| format!("{x:02x}")).collect();
    format!("{}-{}-{}-{}-{}", &hex[0..8], &hex[8..12], &hex[12..16], &hex[16..20], &hex[20..32])
}

fn utf16_arg(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Vec<u16>> {
    let h = arg_handle(i, a, n)?;
    Ok(i.heap.with::<ClrString, _>(h, |s| s.units.clone()).unwrap_or_default())
}

// -- reflection --------------------------------------------------------------

fn register_reflection(interp: &mut Interpreter) {
    const TYPE: &str = "System.Type";
    // GetMethod(name, Type[]) / (name, BindingFlags) / (name, flags, binder,
    // types, modifiers) / (name, flags, types): the first method by that name
    // whose parameter count matches when types are given. Each also with an
    // `int` after the name: how many type parameters the method has.
    for member in ["GetMethod/2", "GetMethod/3", "GetMethod/4", "GetMethod/5", "GetMethod/6", "GetMethod/7"] {
        interp.register_native(k(format!("{TYPE}::{member}")), |i, a| {
            let counted = i.current_native_method().is_some_and(|m| {
                let second = i.loader.registry.method(m).signature.params.get(1).map(|p| p.unwrap_modifiers());
                matches!(second, Some(rustclr_core::metadata::TypeSig::I4))
            });
            let of_parameters = if counted { a.get(2).and_then(|v| v.as_i32()) } else { None };
            let rest = if counted { 3 } else { 2 };
            let id = crate::reflection::described(i, a, 0)?;
            let name = arg_string_or_empty(i, a, 1)?;
            let mut wanted: Option<Vec<Value>> = None;
            for v in a.iter().skip(rest) {
                if let Some(h) = v.as_handle().filter(|h| !h.is_null()) {
                    if i.heap.with::<ClrArray, _>(h, |_| ()).is_some() && wanted.is_none() {
                        let values = array_values(i, h);
                        let all_types = values.iter().all(|e| e.as_handle().map(|h| i.type_from_object(h).is_some()).unwrap_or(false));
                        if all_types {
                            wanted = Some(values);
                        }
                    }
                }
            }
            let wanted_types: Option<Vec<rustclr_core::types::TypeId>> = wanted.map(|vs| {
                vs.iter().filter_map(|e| e.as_handle().and_then(|h| i.type_from_object(h))).collect()
            });
            let flags = a.iter().skip(rest).find_map(|v| v.as_i32()).filter(|f| f & 0x3C != 0).unwrap_or(crate::reflection::PUBLIC_MEMBERS);
            let mut chosen = crate::members::method_for(i, id, &name, of_parameters, wanted_types.as_deref(), flags);
            // A framework type without metadata: an internal-call stub the
            // natives answer, when the parameter types were given. Static
            // unless the flags ask only for instance methods; ILGenerator's
            // `callvirt` asks for the instance form itself.
            if chosen.is_none() && i.loader.is_framework_type(id) && i.loader.registry.ty(id).methods.is_empty() && i.loader.framework_members(id).is_none() {
                if let Some(types) = &wanted_types {
                    let instance = flags & 4 != 0 && flags & 8 == 0;
                    chosen = Some(i.loader.framework_method(id, &name, types, instance));
                }
            }
            Ok(Some(match chosen {
                Some(m) => crate::reflection::new_member(i, "MethodInfo", m.0, id),
                None => Value::Null,
            }))
        });
    }
    interp.register_native("System.Type::MakeGenericMethodParameter/1", |i, a| {
        let place = u32::try_from(arg_i32(i, a, 0)?).map_err(|_| ExecutionError::exception(ClrExceptionKind::Argument, "Generic parameter position must be non-negative. (Parameter 'position')"))?;
        let t = i.loader.method_parameter_of(rustclr_core::types::MethodId::INVALID, place);
        Ok(Some(Value::Obj(i.type_object(t))))
    });
    // The type handle is the type itself; `Equals` on two of them is identity.
    interp.register_native(k(format!("{TYPE}::get_TypeHandle()")), |i, a| Ok(Some(arg(i, a, 0)?)));
    interp.register_native("System.RuntimeTypeHandle::Equals(System.RuntimeTypeHandle)", |i, a| {
        let x = match a.first() { Some(Value::Ref(r)) => i.load_indirect_public(r.clone())?, Some(v) => v.clone(), None => Value::Null };
        let y = arg(i, a, 1)?;
        Ok(Some(Value::I32((x == y) as i32)))
    });
    interp.register_native("System.RuntimeTypeHandle::Equals/1", |i, a| {
        let x = match a.first() { Some(Value::Ref(r)) => i.load_indirect_public(r.clone())?, Some(v) => v.clone(), None => Value::Null };
        let y = arg(i, a, 1)?;
        Ok(Some(Value::I32((x == y) as i32)))
    });
    // MemberInfo.MemberType: Constructor 1, Event 2, Field 4, Method 8,
    // Property 16, TypeInfo 32, NestedType 128.
    for ty in ["System.Reflection.MemberInfo", "System.Reflection.MethodInfo", "System.Reflection.MethodBase",
               "System.Reflection.ConstructorInfo", "System.Reflection.PropertyInfo", "System.Reflection.FieldInfo", "System.Reflection.EventInfo", "System.Type"] {
        interp.register_native(k(format!("{ty}::get_MemberType()")), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let name = i.heap.with::<ClrObject, _>(this, |o| i.loader.registry.ty(o.type_id).name.clone()).unwrap_or_default();
            let kind = match name.as_str() {
                n if n.contains("Constructor") => 1,
                n if n.contains("Event") => 2,
                n if n.contains("Field") => 4,
                n if n.contains("Method") => 8,
                n if n.contains("Property") => 16,
                _ => 32,
            };
            Ok(Some(Value::I32(kind)))
        });
    }
    for ty in ["System.Reflection.MethodBase", "System.Reflection.MethodInfo", "System.Reflection.ConstructorInfo"] {
        interp.register_native(k(format!("{ty}::get_IsSpecialName()")), |i, a| {
            let m = { let v = arg(i, a, 0)?; method_of(i, &v)? };
            Ok(Some(Value::I32((i.loader.registry.method(m).flags & 0x0800 != 0) as i32)))
        });
        interp.register_native(k(format!("{ty}::get_IsPrivate()")), |i, a| {
            let m = { let v = arg(i, a, 0)?; method_of(i, &v)? };
            Ok(Some(Value::I32((i.loader.registry.method(m).flags & 0x7 == 1) as i32)))
        });
        interp.register_native(k(format!("{ty}::get_IsFamily()")), |i, a| {
            let m = { let v = arg(i, a, 0)?; method_of(i, &v)? };
            Ok(Some(Value::I32((i.loader.registry.method(m).flags & 0x7 == 4) as i32)))
        });
        interp.register_native(k(format!("{ty}::get_IsAssembly()")), |i, a| {
            let m = { let v = arg(i, a, 0)?; method_of(i, &v)? };
            Ok(Some(Value::I32((i.loader.registry.method(m).flags & 0x7 == 3) as i32)))
        });
    }
    interp.register_native("System.Activator::CreateInstance/2", |i, a| {
        let id = crate::reflection::described(i, a, 0)?;
        // CreateInstance(Type, bool nonPublic) or (Type, object[] args).
        let second = arg(i, a, 1)?;
        if let Some(h) = second.as_handle().filter(|h| !h.is_null()) {
            if i.heap.with::<ClrArray, _>(h, |_| ()).is_some() {
                let args = array_values(i, h);
                // An array's constructors take its lengths.
                let (kind, element) = { let t = i.loader.registry.ty(id); (t.kind, t.element_type) };
                if let (TypeKind::SzArray | TypeKind::Array, Some(element), false) = (kind, element, args.is_empty()) {
                    let lengths: Vec<Value> = args.iter().map(|v| crate::extras::unbox_value(i, v)).collect();
                    if let ([length], TypeKind::SzArray) = (lengths.as_slice(), kind) {
                        let length = length.as_i64().unwrap_or(0);
                        if length < 0 {
                            return Err(ExecutionError::exception(ClrExceptionKind::Overflow, "Arithmetic operation resulted in an overflow."));
                        }
                        return Ok(Some(Value::Obj(i.alloc_array(element, length as usize))));
                    }
                    if lengths.iter().any(|v| v.as_i64().unwrap_or(0) < 0) {
                        return Err(ExecutionError::exception(ClrExceptionKind::Overflow, "Arithmetic operation resulted in an overflow."));
                    }
                    let lengths = lengths.iter().map(|v| v.as_i64().unwrap_or(0) as u32).collect();
                    return Ok(Some(Value::Obj(i.alloc_grid(element, lengths))));
                }
                if !args.is_empty() {
                    return construct_with(i, id, args);
                }
            }
        }
        let made = crate::reflection::construct(i, id)?;
        Ok(Some(crate::collections::box_for_object(i, made, Some(id))))
    });
}

/// [`construct_with`] for a class whose constructors are natives, found by how
/// many arguments they take: `CreateInstance(typeof(List<int>), sequence)`.
fn native_constructor(i: &mut Interpreter, type_id: rustclr_core::types::TypeId, args: Vec<Value>) -> ExecResult<Option<Value>> {
    let definition = i.loader.registry.ty(type_id).generic_definition.unwrap_or(type_id);
    let name = i.loader.registry.ty(definition).full_name();
    let native = i.native(&format!("{name}::.ctor/{}", args.len()));
    let Some(native) = native.filter(|_| i.loader.is_framework_type(definition) && !i.loader.registry.ty(definition).kind.is_value_like()) else {
        return Err(ExecutionError::exception(ClrExceptionKind::MissingMethod, "Constructor on type not found."));
    };
    let object = i.alloc_object(definition);
    if definition != type_id {
        i.show_as(object, type_id);
    }
    let mut call = vec![Value::Obj(object)];
    call.extend(args.iter().map(|v| crate::extras::unbox_value(i, v)));
    i.with_roots(&call.clone(), |i| native(i, &call))?;
    Ok(Some(Value::Obj(object)))
}

/// Allocates `type_id` and runs the constructor that takes `args`.
fn construct_with(i: &mut Interpreter, type_id: rustclr_core::types::TypeId, args: Vec<Value>) -> ExecResult<Option<Value>> {
    let mut candidates = crate::reflection::declared_methods(i, type_id, true);
    candidates.retain(|m| {
        let info = i.loader.registry.method(*m);
        info.name == ".ctor" && !info.is_static() && info.signature.params.len() == args.len()
    });
    let ctor = candidates.iter().copied().find(|m| crate::reflection::accepts(i, *m, type_id, &args)).or(candidates.first().copied());
    let Some(ctor) = ctor else {
        return native_constructor(i, type_id, args);
    };
    crate::reflection::run_constructor(i, ctor, type_id, None, args, true)
}

/// Where an `ArgumentOutOfRangeException` keeps the value: after the message,
/// the inner exception and the stack trace.
const ACTUAL_VALUE: usize = 3;

// -- everything else ---------------------------------------------------------

/// Calls the static C# method `type_name::name` whose parameter count is
/// `args.len()` (the first whose second parameter kind fits, for overloads of
/// one arity: `prefer_object` picks a reference-typed second parameter).
pub(crate) fn forward_static(i: &mut Interpreter, type_name: &str, name: &str, args: Vec<Value>, prefer_object: bool) -> ExecResult<Option<Value>> {
    let Some(t) = i.loader.type_or_offer(type_name)? else {
        return Err(ExecutionError::MissingImplementation(alloc::format!("{type_name} is not available")));
    };
    let candidates: Vec<_> = crate::reflection::declared_methods(i, t, false)
        .into_iter()
        .filter(|m| {
            let info = i.loader.registry.method(*m);
            info.name == name && info.is_static() && info.signature.params.len() == args.len()
        })
        .collect();
    let chosen = if candidates.len() > 1 {
        candidates
            .iter()
            .copied()
            .find(|m| {
                let p = &i.loader.registry.method(*m).signature.params;
                let at = if args.len() > 2 { 2 } else { 1 };
                let is_object = matches!(p.get(at).map(|s| s.unwrap_modifiers()), Some(TypeSig::Class(_)));
                is_object == prefer_object
            })
            .or_else(|| candidates.first().copied())
    } else {
        candidates.first().copied()
    };
    let Some(m) = chosen else {
        return Err(ExecutionError::MissingImplementation(alloc::format!("{type_name}::{name}/{}", args.len())));
    };
    let call = crate::reflection::as_arguments(i, m, args);
    i.invoke(m, call)
}

macro_rules! file_stream_forward {
    ($fn_name:ident, $method:literal) => {
        fn $fn_name(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
            // overloads of one arity differ in the third argument (the second
            // when there are two): an Encoding or options, or a value
            let last = if a.len() > 2 { 2 } else { 1 };
            let prefer_object = match a.get(last) {
                // a CancellationToken is held as its source
                Some(Value::Obj(h)) => i.type_of(*h).is_none_or(|t| i.loader.registry.ty(t).full_name() != "System.Threading.CancellationTokenSource"),
                _ => false,
            };
            forward_static(i, "System.IO.FileStreams", $method, a.to_vec(), prefer_object)
        }
    };
}
file_stream_forward!(fs_create, "Create");
file_stream_forward!(fs_open, "Open");
file_stream_forward!(fs_open_read, "OpenRead");
file_stream_forward!(fs_open_write, "OpenWrite");
file_stream_forward!(fs_open_text, "OpenText");
file_stream_forward!(fs_create_text, "CreateText");
file_stream_forward!(fs_append_text, "AppendText");
file_stream_forward!(fs_read_lines, "ReadLines");
file_stream_forward!(fs_append_all_lines, "AppendAllLines");
file_stream_forward!(fs_write_all_lines, "WriteAllLines");
file_stream_forward!(fs_append_all_bytes, "AppendAllBytes");
file_stream_forward!(fs_read_all_bytes_async, "ReadAllBytesAsync");
file_stream_forward!(fs_read_all_text_async, "ReadAllTextAsync");
file_stream_forward!(fs_read_all_lines_async, "ReadAllLinesAsync");
file_stream_forward!(fs_read_lines_async, "ReadLinesAsync");
file_stream_forward!(fs_write_all_bytes_async, "WriteAllBytesAsync");
file_stream_forward!(fs_write_all_text_async, "WriteAllTextAsync");
file_stream_forward!(fs_write_all_lines_async, "WriteAllLinesAsync");
file_stream_forward!(fs_append_all_text_async, "AppendAllTextAsync");
file_stream_forward!(fs_append_all_lines_async, "AppendAllLinesAsync");
file_stream_forward!(fs_append_all_bytes_async, "AppendAllBytesAsync");

/// Calls the instance method `name` of a managed object with `args`.
fn call_instance(i: &mut Interpreter, object: Value, name: &str, args: Vec<Value>) -> ExecResult<Option<Value>> {
    let h = object.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
    let t = i.type_of(h).ok_or_else(ExecutionError::null_reference)?;
    let m = crate::reflection::declared_methods(i, t, false)
        .into_iter()
        .find(|m| {
            let info = i.loader.registry.method(*m);
            info.name == name && !info.is_static() && info.signature.params.len() == args.len()
        })
        .ok_or_else(|| ExecutionError::MissingImplementation(alloc::format!("{name} on a data slot")))?;
    let mut call = vec![object];
    call.extend(crate::reflection::as_arguments(i, m, args));
    i.invoke(m, call)
}

fn register_data_slots(interp: &mut Interpreter) {
    // Thread data slots: a LocalDataStoreSlot (RustBCL.Framework) keeps one
    // value per managed thread. Avalonia's Grid caches its scratch arrays so.
    interp.register_native("System.Threading.Thread::AllocateDataSlot()", |i, _a| {
        let Some(t) = i.loader.type_or_offer("System.LocalDataStoreSlot")? else {
            return Err(ExecutionError::MissingImplementation("System.LocalDataStoreSlot".into()));
        };
        construct_with(i, t, Vec::new())
    });
    interp.register_native("System.Threading.Thread::GetData/1", |i, a| {
        let slot = arg(i, a, 0)?;
        Ok(Some(call_instance(i, slot, "Get", Vec::new())?.unwrap_or(Value::Null)))
    });
    interp.register_native("System.Threading.Thread::SetData/2", |i, a| {
        let slot = arg(i, a, 0)?;
        let data = arg(i, a, 1)?;
        call_instance(i, slot, "Set", vec![data])?;
        Ok(None)
    });
}

fn register_file_streams(interp: &mut Interpreter) {
    // System.IO.File's stream-returning members, served by the C#
    // System.IO.FileStreams (RustBCL.IO) over FileStream.
    let table: &[(&str, &[usize], rustclr_core::interp::NativeFn)] = &[
        ("Create", &[1, 2, 3], fs_create),
        ("Open", &[2, 3, 4], fs_open),
        ("OpenRead", &[1], fs_open_read),
        ("OpenWrite", &[1], fs_open_write),
        ("OpenText", &[1], fs_open_text),
        ("CreateText", &[1], fs_create_text),
        ("AppendText", &[1], fs_append_text),
        ("ReadLines", &[1, 2], fs_read_lines),
        ("AppendAllLines", &[2, 3], fs_append_all_lines),
        ("WriteAllLines", &[2, 3], fs_write_all_lines),
        ("AppendAllBytes", &[2], fs_append_all_bytes),
        ("ReadAllBytesAsync", &[1, 2], fs_read_all_bytes_async),
        ("ReadAllTextAsync", &[1, 2, 3], fs_read_all_text_async),
        ("ReadAllLinesAsync", &[1, 2, 3], fs_read_all_lines_async),
        ("ReadLinesAsync", &[1, 2, 3], fs_read_lines_async),
        ("WriteAllBytesAsync", &[2, 3], fs_write_all_bytes_async),
        ("WriteAllTextAsync", &[2, 3, 4], fs_write_all_text_async),
        ("WriteAllLinesAsync", &[2, 3, 4], fs_write_all_lines_async),
        ("AppendAllTextAsync", &[2, 3, 4], fs_append_all_text_async),
        ("AppendAllLinesAsync", &[2, 3, 4], fs_append_all_lines_async),
        ("AppendAllBytesAsync", &[2, 3], fs_append_all_bytes_async),
    ];
    for (name, arities, f) in table {
        for n in arities.iter() {
            let key: &'static str = alloc::boxed::Box::leak(alloc::format!("System.IO.File::{name}/{n}").into_boxed_str());
            interp.register_native(key, *f);
        }
    }
    interp.register_native("System.Text.Encoding::GetEncoder()", |i, a| forward_static(i, "System.Text.Coders", "Encoder", a.to_vec(), false));
    interp.register_native("System.Text.Encoding::GetDecoder()", |i, a| forward_static(i, "System.Text.Coders", "Decoder", a.to_vec(), false));
    interp.register_native("System.Text.Encoding::CreateTranscodingStream/4", |i, a| forward_static(i, "System.IO.TranscodingStream", "Over", a.to_vec(), false));
    // System.IO.Directory with a pattern: the C# System.IO.Folders.
    macro_rules! folders {
        ($($name:literal $($n:literal)+),+) => {$($(
            interp.register_native(concat!("System.IO.Directory::", $name, "/", $n), |i, a| forward_static(i, "System.IO.Folders", $name, a.to_vec(), false));
        )+)+};
    }
    folders!("GetFiles" 2 3, "GetDirectories" 2 3, "GetFileSystemEntries" 1 2 3, "EnumerateFiles" 1 2 3, "EnumerateDirectories" 1 2 3, "EnumerateFileSystemEntries" 1 2 3);
}

fn register_misc(interp: &mut Interpreter) {
    // Register(Action<object>, object, bool useSynchronizationContext).
    interp.register_native("System.Threading.CancellationToken::Register/3", |i, a| {
        crate::cancellation::register_callback(i, &a[..3], true)
    });
    interp.register_native("System.Enum::ToString(string)", |i, a| {
        let format = arg_string_or_empty(i, a, 1)?;
        let boxed = arg(i, a, 0)?.as_handle().and_then(|h| i.heap.with::<rustclr_core::ClrBox, _>(h, |b| (b.type_id, b.value.as_i64().unwrap_or(0))));
        let Some((ty, n)) = boxed else { return Err(ExecutionError::null_reference()) };
        match crate::extras::enum_text(i, ty, n, &format) {
            Some(text) => Ok(Some(string_value(i, &text))),
            None => Err(ExecutionError::exception(
                ClrExceptionKind::Format,
                "Format string can be only \"G\", \"g\", \"X\", \"x\", \"F\", \"f\", \"D\" or \"d\".",
            )),
        }
    });
    interp.register_native("System.ArgumentOutOfRangeException::get_ActualValue()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(i.heap.with::<rustclr_core::ClrObject, _>(this, |o| o.fields.get(ACTUAL_VALUE).cloned()).flatten().unwrap_or(Value::Null)))
    });
    // The message says it, whichever way the exception was made.
    interp.register_native("System.ArgumentException::get_ParamName()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let message = crate::runtime::exception_message(i, this);
        let name = message.rsplit_once("(Parameter '").and_then(|(_, rest)| rest.split_once("')")).map(|(name, _)| name);
        Ok(Some(name.map_or(Value::Null, |name| string_value(i, name))))
    });
    for name in ["System.OutOfMemoryException", "System.MissingMemberException", "System.MissingMethodException",
                 "System.MissingFieldException", "System.EntryPointNotFoundException", "System.DllNotFoundException",
                 "System.TypeLoadException", "System.BadImageFormatException"] {
        interp.register_native(k(format!("{name}::.ctor()")), |_i, _a| Ok(None));
        interp.register_native(k(format!("{name}::.ctor(string)")), crate::runtime::set_exception_message);
        interp.register_native(k(format!("{name}::.ctor/2")), crate::extras::exception_with_inner);
    }
    // TypeInitializationException(fullTypeName, innerException).
    interp.register_native("System.TypeInitializationException::.ctor/2", |i, a| {
        let name = arg_string_or_empty(i, a, 1)?;
        let text = string_value(i, &format!("The type initializer for '{name}' threw an exception."));
        let call = [arg(i, a, 0)?, text.clone(), arg(i, a, 2)?];
        i.with_roots(&[text], |i| crate::extras::exception_with_inner(i, &call))
    });
    interp.register_native("System.TypeInitializationException::get_TypeName()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let text = crate::runtime::exception_message(i, this);
        Ok(Some(string_value(i, text.split('\'').nth(1).unwrap_or_default())))
    });
    // ArgumentOutOfRangeException(paramName, actualValue, message).
    interp.register_native("System.ArgumentOutOfRangeException::.ctor(string,object,string)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let param = arg_string_or_empty(i, a, 1)?;
        let message = arg_string_or_empty(i, a, 3)?;
        let mut text = if param.is_empty() { message } else { format!("{message} (Parameter '{param}')") };
        let actual = arg(i, a, 2)?;
        if !actual.is_null() {
            let shown = crate::support::display_as(i, &actual, None);
            text.push_str(if cfg!(windows) { "\r\n" } else { "\n" });
            text.push_str(&format!("Actual value was {shown}."));
        }
        crate::runtime::store_exception_message(i, this, text);
        i.heap.with_mut::<rustclr_core::ClrObject, _>(this, |o| {
            if o.fields.len() <= ACTUAL_VALUE {
                o.fields.resize(ACTUAL_VALUE + 1, Value::Null);
            }
            o.fields[ACTUAL_VALUE] = actual;
        });
        Ok(None)
    });
    #[cfg(not(managed_types))]
    interp.register_native("System.Globalization.CultureInfo::get_LCID()", |_i, _a| Ok(Some(Value::I32(127))));
    #[cfg(not(managed_types))]
    register_exception_data(interp);
    // Convert.ChangeType(value, type, provider) / Convert.ToBoolean(value, provider).
    // IConvertible on a boxed primitive / string: ToType is Convert.ChangeType,
    // the ToX conversions go through it too.
    interp.register_native("System.IConvertible::ToType/2", |i, a| {
        let value = arg(i, a, 0)?;
        let t = crate::reflection::described(i, a, 1)?;
        change_type(i, value, t)
    });
    for (member, prim) in [
        ("ToBoolean/1", rustclr_core::Primitive::Boolean), ("ToChar/1", rustclr_core::Primitive::Char),
        ("ToSByte/1", rustclr_core::Primitive::SByte), ("ToByte/1", rustclr_core::Primitive::Byte),
        ("ToInt16/1", rustclr_core::Primitive::Int16), ("ToUInt16/1", rustclr_core::Primitive::UInt16),
        ("ToInt32/1", rustclr_core::Primitive::Int32), ("ToUInt32/1", rustclr_core::Primitive::UInt32),
        ("ToInt64/1", rustclr_core::Primitive::Int64), ("ToUInt64/1", rustclr_core::Primitive::UInt64),
        ("ToSingle/1", rustclr_core::Primitive::Single), ("ToDouble/1", rustclr_core::Primitive::Double),
    ] {
        let f: rustclr_core::interp::NativeFn = match prim {
            rustclr_core::Primitive::Boolean => |i, a| convertible_to(i, a, rustclr_core::Primitive::Boolean),
            rustclr_core::Primitive::Char => |i, a| convertible_to(i, a, rustclr_core::Primitive::Char),
            rustclr_core::Primitive::SByte => |i, a| convertible_to(i, a, rustclr_core::Primitive::SByte),
            rustclr_core::Primitive::Byte => |i, a| convertible_to(i, a, rustclr_core::Primitive::Byte),
            rustclr_core::Primitive::Int16 => |i, a| convertible_to(i, a, rustclr_core::Primitive::Int16),
            rustclr_core::Primitive::UInt16 => |i, a| convertible_to(i, a, rustclr_core::Primitive::UInt16),
            rustclr_core::Primitive::Int32 => |i, a| convertible_to(i, a, rustclr_core::Primitive::Int32),
            rustclr_core::Primitive::UInt32 => |i, a| convertible_to(i, a, rustclr_core::Primitive::UInt32),
            rustclr_core::Primitive::Int64 => |i, a| convertible_to(i, a, rustclr_core::Primitive::Int64),
            rustclr_core::Primitive::UInt64 => |i, a| convertible_to(i, a, rustclr_core::Primitive::UInt64),
            rustclr_core::Primitive::Single => |i, a| convertible_to(i, a, rustclr_core::Primitive::Single),
            _ => |i, a| convertible_to(i, a, rustclr_core::Primitive::Double),
        };
        interp.register_native(k(format!("System.IConvertible::{member}")), f);
    }
    interp.register_native("System.Convert::ChangeType/3", |i, a| {
        let value = arg(i, a, 0)?;
        let ty = crate::reflection::described(i, a, 1)?;
        change_type(i, value, ty)
    });
    interp.register_native("System.Convert::ToBoolean(object,System.IFormatProvider)", |i, a| {
        let value = arg(i, a, 0)?;
        let text = display(i, &value);
        let b = match value {
            Value::I32(n) => n != 0,
            Value::I64(n) => n != 0,
            Value::F(f) => f != 0.0,
            _ => text.trim().eq_ignore_ascii_case("true"),
        };
        Ok(Some(Value::I32(b as i32)))
    });
    interp.register_native("System.Convert::ToBoolean/2", |i, a| {
        let value = arg(i, a, 0)?;
        let text = display(i, &value);
        let b = match value {
            Value::I32(n) => n != 0,
            Value::I64(n) => n != 0,
            Value::F(f) => f != 0.0,
            _ => text.trim().eq_ignore_ascii_case("true"),
        };
        Ok(Some(Value::I32(b as i32)))
    });
}

/// Convert.ChangeType for the primitive targets and string; anything else
/// that is already of the type passes through.
fn convertible_to(i: &mut Interpreter, a: &[Value], p: rustclr_core::Primitive) -> ExecResult<Option<Value>> {
    let value = arg(i, a, 0)?;
    let t = i.loader.primitive_type(p);
    change_type(i, value, t)
}

fn change_type(i: &mut Interpreter, value: Value, ty: rustclr_core::types::TypeId) -> ExecResult<Option<Value>> {
    let name = i.loader.registry.ty(ty).full_name();
    let text = display(i, &value);
    let num = |v: &Value| -> f64 {
        match v {
            Value::I32(n) => *n as f64,
            Value::I64(n) | Value::NativeInt(n) => *n as f64,
            Value::F(f) => *f,
            _ => text.trim().parse::<f64>().unwrap_or(0.0),
        }
    };
    let out = match name.as_str() {
        "System.String" => string_value(i, &text),
        "System.Int32" | "System.Int16" | "System.SByte" | "System.Byte" | "System.UInt16" | "System.Char" => Value::I32(round_even(num(&value)) as i32),
        "System.UInt32" | "System.Int64" | "System.UInt64" => Value::I64(round_even(num(&value)) as i64),
        "System.Double" | "System.Single" => Value::F(num(&value)),
        "System.Boolean" => Value::I32(match &value {
            Value::I32(n) => (*n != 0) as i32,
            _ => text.trim().eq_ignore_ascii_case("true") as i32,
        }),
        _ => return Ok(Some(value)),
    };
    Ok(Some(crate::collections::box_for_object(i, out, Some(ty))))
}

fn k(s: String) -> &'static str {
    alloc::boxed::Box::leak(s.into_boxed_str())
}

#[allow(dead_code)]
fn unused(_: TypeSig) {}


// -- byte images of unmanaged values ------------------------------------------

/// An enum's underlying primitive, from its `value__` field.
fn enum_primitive(i: &Interpreter, t: TypeId) -> Primitive {
    let ty = i.loader.registry.ty(t);
    for f in ty.instance_fields.clone() {
        if let Some(p) = field_ty(i, f).and_then(|ft| i.loader.registry.ty(ft).primitive) {
            return p;
        }
    }
    ty.underlying.unwrap_or(Primitive::Int32)
}

/// A field's type, resolving it from its signature when the loader has not yet.
fn field_ty(i: &Interpreter, f: rustclr_core::types::FieldId) -> Option<TypeId> {
    let info = i.loader.registry.field(f);
    if info.field_type.is_valid() {
        return Some(info.field_type);
    }
    let owner = i.loader.registry.ty(info.declaring_type).assembly;
    let a = i.loader.assembly_opt(owner)?;
    i.loader.resolve_type_sig(a, info.signature.unwrap_modifiers())
}

/// The byte size of an unmanaged type laid out without padding, or None when a
/// field's type is not known well enough (an open generic parameter).
fn layout_size(i: &Interpreter, t: TypeId, depth: u32) -> Option<usize> {
    if depth > 16 {
        return None;
    }
    let ty = i.loader.registry.ty(t);
    if let Some(p) = ty.primitive {
        return Some(primitive_size(p) as usize);
    }
    if ty.kind == TypeKind::Enum {
        return Some(primitive_size(enum_primitive(i, t)) as usize);
    }
    if !ty.kind.is_value_like() {
        return None;
    }
    let mut size = 0;
    for f in ty.instance_fields.clone() {
        size += layout_size(i, field_ty(i, f)?, depth + 1)?;
    }
    Some(size.max(1))
}

fn encode(i: &Interpreter, t: TypeId, v: &Value, out: &mut Vec<u8>) -> Option<()> {
    let ty = i.loader.registry.ty(t);
    let prim = ty.primitive.or(if ty.kind == TypeKind::Enum { Some(enum_primitive(i, t)) } else { None });
    if let Some(p) = prim {
        let n = primitive_size(p) as usize;
        let raw: u64 = match (p, v) {
            (Primitive::Single, _) => (v.as_f64().unwrap_or(0.0) as f32).to_bits() as u64,
            (Primitive::Double, _) => v.as_f64().unwrap_or(0.0).to_bits(),
            (_, Value::Struct(s)) => s.fields.first().and_then(|f| f.as_i64()).unwrap_or(0) as u64,
            _ => v.as_i64().unwrap_or(0) as u64,
        };
        for b in 0..n {
            out.push((raw >> (8 * b)) as u8);
        }
        return Some(());
    }
    let fields = ty.instance_fields.clone();
    let Value::Struct(s) = v else {
        // A default (zero) value of the struct.
        for f in fields {
            let n = layout_size(i, field_ty(i, f)?, 1)?;
            out.extend(core::iter::repeat(0u8).take(n));
        }
        return Some(());
    };
    for (n, f) in fields.iter().enumerate() {
        let ft = field_ty(i, *f)?;
        encode(i, ft, s.fields.get(n).unwrap_or(&Value::Null), out)?;
    }
    Some(())
}

fn decode(i: &Interpreter, t: TypeId, bytes: &[u8], at: &mut usize) -> Option<Value> {
    let ty = i.loader.registry.ty(t);
    let prim = ty.primitive.or(if ty.kind == TypeKind::Enum { Some(enum_primitive(i, t)) } else { None });
    if let Some(p) = prim {
        let n = primitive_size(p) as usize;
        let mut raw = 0u64;
        for b in 0..n {
            raw |= (*bytes.get(*at + b)? as u64) << (8 * b);
        }
        *at += n;
        return Some(match p {
            Primitive::Single => Value::F(f32::from_bits(raw as u32) as f64),
            Primitive::Double => Value::F(f64::from_bits(raw)),
            Primitive::Boolean | Primitive::Byte => Value::I32(raw as u8 as i32),
            Primitive::SByte => Value::I32(raw as u8 as i8 as i32),
            Primitive::Char | Primitive::UInt16 => Value::I32(raw as u16 as i32),
            Primitive::Int16 => Value::I32(raw as u16 as i16 as i32),
            Primitive::Int32 | Primitive::UInt32 => Value::I32(raw as u32 as i32),
            Primitive::IntPtr | Primitive::UIntPtr => Value::NativeInt(raw as i64),
            _ => Value::I64(raw as i64),
        });
    }
    let mut fields = Vec::new();
    for f in ty.instance_fields.clone() {
        let ft = field_ty(i, f)?;
        fields.push(decode(i, ft, bytes, at)?);
    }
    Some(Value::Struct(rustclr_core::value::StructRef::new(rustclr_core::value::StructValue { type_id: t, fields })))
}

fn raw_pointer(i: &Interpreter, v: &Value) -> Option<(Handle, usize)> {
    match v {
        Value::Ptr(p) if !p.is_null() && p.offset >= 0 => Some((p.buffer, p.offset as usize)),
        Value::NativeInt(n) | Value::I64(n) => i.pointer_from(*n).map(|p| (p.buffer, p.offset as usize)),
        _ => None,
    }
}

/// A `ref byte` into a byte array, as the raw pointer it amounts to: the
/// `ref` form of `Unsafe.ReadUnaligned` / `WriteUnaligned` reads or writes the
/// value's bytes there (System.Reflection.Metadata's BlobBuilder), not the
/// one element.
fn byte_ref_as_pointer(i: &Interpreter, v: &Value) -> Option<Value> {
    if let Value::Ref(rustclr_core::ByRef::ArrayElement { array, index }) = v {
        let bytes = i.heap.with::<ClrArray, _>(*array, |a| matches!(a.storage, ArrayStorage::U8(_) | ArrayStorage::I8(_))).unwrap_or(false);
        if bytes {
            return Some(Value::Ptr(rustclr_core::RawPtr { buffer: *array, offset: *index as i64 }));
        }
    }
    None
}

fn write_image(i: &mut Interpreter, target: Value, t: Option<TypeId>, value: Value) -> ExecResult<()> {
    if let Value::Ref(r) = &target {
        // `ref T` destination: an ordinary store, or one to the bytes of a
        // variable that is something else.
        let Some(t) = t else { return i.store_indirect_public(r.clone(), value) };
        let r = i.as_bytes(r.clone());
        return i.store_as(r, t, value);
    }
    let target = i.as_pointer_value(target);
    if let (Value::Ptr(p), Some(t)) = (&target, t.filter(|t| i.image_size(*t).is_some())) {
        return i.store_image(*p, t, &value);
    }
    let Some((buf, off)) = raw_pointer(i, &target) else {
        return Err(ExecutionError::null_reference());
    };
    let mut bytes = Vec::new();
    let encoded = t.and_then(|t| encode(i, t, &value, &mut bytes));
    if encoded.is_none() {
        return Err(ExecutionError::Unsupported("Unsafe.WriteUnaligned of a type whose layout is unknown".into()));
    }
    let done = i.heap.with_mut::<ClrArray, _>(buf, |arr| {
        let ArrayStorage::U8(dst) = &mut arr.storage else { return false };
        if off + bytes.len() > dst.len() {
            return false;
        }
        dst[off..off + bytes.len()].copy_from_slice(&bytes);
        true
    });
    if done == Some(true) { Ok(()) } else { Err(ExecutionError::Unsupported("Unsafe.WriteUnaligned outside a byte buffer".into())) }
}

fn read_image(i: &mut Interpreter, source: Value, t: Option<TypeId>) -> ExecResult<Value> {
    if let Value::Ref(r) = &source {
        let Some(t) = t else { return i.load_indirect_public(r.clone()) };
        let r = i.as_bytes(r.clone());
        return i.load_as(r, t);
    }
    let source = i.as_pointer_value(source);
    if let (Value::Ptr(p), Some(t)) = (&source, t.filter(|t| i.image_size(*t).is_some())) {
        return i.load_image(*p, t);
    }
    let Some((buf, off)) = raw_pointer(i, &source) else {
        return Err(ExecutionError::null_reference());
    };
    let t = t.ok_or_else(|| ExecutionError::Unsupported("Unsafe.ReadUnaligned without a type".into()))?;
    let size = layout_size(i, t, 0).ok_or_else(|| ExecutionError::Unsupported("Unsafe.ReadUnaligned of a type whose layout is unknown".into()))?;
    let bytes = i
        .heap
        .with::<ClrArray, _>(buf, |arr| match &arr.storage {
            ArrayStorage::U8(src) if off + size <= src.len() => Some(src[off..off + size].to_vec()),
            _ => None,
        })
        .flatten()
        .ok_or_else(|| ExecutionError::Unsupported("Unsafe.ReadUnaligned outside a byte buffer".into()))?;
    let mut at = 0;
    decode(i, t, &bytes, &mut at).ok_or_else(|| ExecutionError::Unsupported("Unsafe.ReadUnaligned: bad image".into()))
}

/// Round half to even, as Convert.ToInt32(double) does; no `std` needed.
fn round_even(x: f64) -> f64 {
    if !x.is_finite() {
        return x;
    }
    let t = x as i64 as f64;
    let floor = if t > x { t - 1.0 } else { t };
    let d = x - floor;
    if d > 0.5 {
        floor + 1.0
    } else if d < 0.5 {
        floor
    } else if (floor as i64) % 2 == 0 {
        floor
    } else {
        floor + 1.0
    }
}

/// What an exception keeps without the C# of RustBCL.Types: nothing.
#[cfg(not(managed_types))]
fn register_exception_data(interp: &mut Interpreter) {
    // Exception.Data: a fresh dictionary (Hashtable, RustBCL.Framework) each
    // time it is read. What is written to it is not kept with the exception.
    interp.register_native("System.Exception::get_Data()", |i, _a| {
        let Some(ty) = i.loader.type_or_offer("System.Collections.Hashtable")? else { return Ok(Some(Value::Null)) };
        construct_with(i, ty, Vec::new())
    });
    interp.register_native("System.Exception::set_HelpLink(string)", |_i, _a| Ok(None));
    interp.register_native("System.Exception::get_HelpLink()", |_i, _a| Ok(Some(Value::Null)));
}

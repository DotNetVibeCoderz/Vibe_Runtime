//! `System.Runtime.InteropServices.Marshal`.
//!
//! Marshalling is turning a managed value into bytes and back. A raw pointer
//! here is a buffer plus a byte offset (see [`rustclr_core::RawPtr`]), so
//! there is somewhere to put the bytes, and a generic method knows its type
//! arguments, so `SizeOf<T>()` can ask what `T` is rather than guess. What the
//! bytes are is [`rustclr_core::nativeform`]'s to say.
//!
//! # `AllocHGlobal`
//!
//! In a program that has nothing to do with native code it allocates a byte
//! buffer on the managed heap and hands back a pointer to it, which works
//! where there is no other allocator. In one that calls native libraries it is
//! the system's own memory: a library may free what it is given, and a program
//! frees what a library returns.

use alloc::format;
use alloc::string::String;
use alloc::vec::Vec;

use rustclr_core::nativeform::unmanaged;
use rustclr_core::{
    ExecResult, ExecutionError, Form, Interpreter, Lent, TypeId, Value,
};

use crate::support::arg;

const MARSHAL: &str = "System.Runtime.InteropServices.Marshal";

pub fn register(interp: &mut Interpreter) {
    // `SizeOf<T>()` and `SizeOf(Type)`. The generic form is the interesting
    // one: `T` comes from the instantiation the call site recorded.
    interp.register_native(key("SizeOf()"), |i, _a| {
        let type_id = generic_argument(i)?;
        Ok(Some(Value::I32(native_size(i, type_id) as i32)))
    });
    interp.register_native(key("SizeOf/1"), |i, a| {
        // The non-generic overload takes a `Type`, or a boxed instance.
        let type_id = match arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()) {
            Some(h) => i.type_from_object(h).or_else(|| i.type_of(h)),
            None => generic_argument(i).ok(),
        };
        let type_id = type_id.ok_or_else(|| {
            ExecutionError::exception(
                rustclr_core::ClrExceptionKind::Argument,
                "SizeOf was given something that does not name a type",
            )
        })?;
        Ok(Some(Value::I32(native_size(i, type_id) as i32)))
    });

    for member in ["AllocHGlobal/1", "AllocCoTaskMem/1"] {
        interp.register_native(key(member), |i, a| {
            let size = arg(i, a, 0)?.as_i64().unwrap_or(0).max(0) as usize;
            allocate(i, size).map(Some)
        });
    }
    interp.register_native(key("AllocHGlobal/0"), |i, _| allocate(i, 1).map(Some));
    // Lives as long as the type, which is for good.
    interp.register_native("System.Runtime.CompilerServices.RuntimeHelpers::AllocateTypeAssociatedMemory/2", |i, a| {
        let size = arg(i, a, 1)?.as_i32().unwrap_or(0);
        if size < 0 {
            return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'size')"));
        }
        let p = i.alloc_pointer(size as usize);
        i.heap.pin(p.buffer);
        Ok(Some(Value::Ptr(p)))
    });
    for member in ["FreeHGlobal/1", "FreeCoTaskMem/1", "FreeBSTR/1", "ZeroFreeGlobalAllocAnsi/1", "ZeroFreeGlobalAllocUnicode/1", "ZeroFreeCoTaskMemAnsi/1", "ZeroFreeCoTaskMemUTF8/1", "ZeroFreeCoTaskMemUnicode/1"] {
        interp.register_native(key(member), |i, a| {
            let given = arg(i, a, 0)?;
            free(i, given);
            Ok(None)
        });
    }
    for member in ["ReAllocHGlobal/2", "ReAllocCoTaskMem/2"] {
        interp.register_native(key(member), |i, a| {
            let (given, size) = (arg(i, a, 0)?, arg(i, a, 1)?.as_i64().unwrap_or(0).max(0) as usize);
            let old = i.as_raw_pointer(&given).filter(|p| !p.is_null());
            if let (Some(at), Some(bridge)) = (native_address(i, &given), i.bridge) {
                return match (bridge.resize)(at, size.max(1)) {
                    0 => Err(out_of_memory()),
                    at => Ok(Some(Value::NativeInt(at))),
                };
            }
            let made = allocate(i, size)?;
            if let Some(old) = old {
                let held = i.heap.with::<rustclr_core::ClrArray, _>(old.buffer, |a| a.storage.byte_size()).unwrap_or(0);
                let kept = bytes_from(i, old.buffer, old.offset as usize, size.min(held.saturating_sub(old.offset as usize)))?;
                let (to, at) = raw_at(i, &made)?;
                bytes_to(i, to, at, &kept)?;
                free(i, given);
            }
            Ok(Some(made))
        });
    }

    interp.register_native(key("InitHandle/2"), |i, a| {
        let handle = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(|| null("safeHandle"))?;
        let raw = arg(i, a, 1)?;
        let raw = i.in_an_integer(raw).as_i64().unwrap_or(0);
        i.fill_handle(handle, raw)?;
        Ok(None)
    });

    interp.register_native("System.Runtime.InteropServices.NativeLibrary::Index/1", crate::reflection::assembly_index);

    // Functions of the program for native code, and the other way round.
    interp.register_native(key("GetFunctionPointerForDelegate/1"), |i, a| {
        let delegate = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(|| null("d"))?;
        if let Some(t) = i.type_of(delegate) {
            not_generic(i, t, "delegate")?;
        }
        let bridge = bridge(i)?;
        (bridge.function_of)(i, delegate).map(|at| Some(Value::NativeInt(at)))
    });
    interp.register_native(key("GetDelegateForFunctionPointer/1"), |i, a| {
        let t = generic_argument(i)?;
        delegate_for(i, a, t)
    });
    interp.register_native(key("GetDelegateForFunctionPointer/2"), |i, a| {
        let t = arg(i, a, 1)?.as_handle().and_then(|h| i.type_from_object(h)).ok_or_else(|| null("t"))?;
        delegate_for(i, a, t)
    });

    // Copy between raw memory and a managed array, and single reads/writes:
    // little-endian byte images of the element width.
    interp.register_native(key("Copy/4"), copy4);
    for (member, width, write) in [
        ("ReadByte/1", 1, false), ("ReadByte/2", 1, false), ("ReadInt16/1", 2, false), ("ReadInt16/2", 2, false),
        ("ReadInt32/1", 4, false), ("ReadInt32/2", 4, false), ("ReadInt64/1", 8, false), ("ReadInt64/2", 8, false),
        ("ReadIntPtr/1", 8, false), ("ReadIntPtr/2", 8, false),
        ("WriteByte/2", 1, true), ("WriteByte/3", 1, true), ("WriteInt16/2", 2, true), ("WriteInt16/3", 2, true),
        ("WriteInt32/2", 4, true), ("WriteInt32/3", 4, true), ("WriteInt64/2", 8, true), ("WriteInt64/3", 8, true),
    ] {
        let f: rustclr_core::interp::NativeFn = match (width, write) {
            (1, false) => |i, a| read_raw(i, a, 1),
            (2, false) => |i, a| read_raw(i, a, 2),
            (4, false) => |i, a| read_raw(i, a, 4),
            (8, false) => |i, a| read_raw(i, a, 8),
            (1, true) => |i, a| write_raw(i, a, 1),
            (2, true) => |i, a| write_raw(i, a, 2),
            (4, true) => |i, a| write_raw(i, a, 4),
            _ => |i, a| write_raw(i, a, 8),
        };
        interp.register_native(key(member), f);
    }

    interp.register_native(key("WriteIntPtr/2"), |i, a| write_raw(i, a, 8));
    interp.register_native(key("WriteIntPtr/3"), |i, a| write_raw(i, a, 8));

    interp.register_native(key("StructureToPtr/3"), |i, a| {
        let (mut value, given, old) = (arg(i, a, 0)?, arg(i, a, 1)?, arg(i, a, 2)?.as_i32().unwrap_or(0) != 0);
        let boxed = value.as_handle().and_then(|h| i.heap.with::<rustclr_core::ClrBox, _>(h, |b| b.value.clone()));
        let of = match (&boxed, &value) {
            (Some(Value::Struct(s)), _) | (None, Value::Struct(s)) => Some(s.type_id),
            (_, Value::Obj(h)) => i.type_of(*h),
            _ => None,
        };
        let of = of.ok_or_else(|| not_blittable(None))?;
        value = boxed.unwrap_or(value);
        let form = form_of(i, of)?;
        if i.as_raw_pointer(&given).is_none() {
            return Err(not_a_pointer("StructureToPtr"));
        }
        let (to, at) = raw_at(i, &given)?;
        if old && !form.is_same() {
            i.free_native(&form, &bytes_from(i, to, at, form.size())?);
        }
        let mut bytes = alloc::vec![0u8; form.size()];
        if !form.is_same() {
            // What it points to has to have an address.
            i.loader.native_memory.allow();
        }
        i.encode_native(&form, &value, &mut bytes, &mut Lent::for_good())?;
        bytes_to(i, to, at, &bytes)?;
        Ok(None)
    });
    interp.register_native(key("PtrToStructure/1"), |i, a| {
        let t = generic_argument(i)?;
        structure_at(i, a, t).map(Some)
    });
    // Of a type, or into an object of a class with a layout.
    interp.register_native(key("PtrToStructure/2"), |i, a| {
        let into = arg(i, a, 1)?.as_handle().filter(|h| !h.is_null()).ok_or_else(|| not_blittable(None))?;
        let Some(t) = i.type_from_object(into) else {
            let t = i.type_of(into).ok_or_else(|| not_blittable(None))?;
            if let Form::Struct(shape) = form_of(i, t)? {
                let given = arg(i, a, 0)?;
                let (from, at) = raw_at(i, &given)?;
                let bytes = bytes_from(i, from, at, shape.size)?;
                // SAFETY: the program says that this is such a struct.
                unsafe { i.decode_object(&shape, &bytes, into) }?;
            }
            return Ok(None);
        };
        let value = structure_at(i, a, t)?;
        Ok(Some(match value {
            Value::Obj(_) | Value::Null => value,
            value => Value::Obj(i.box_value(t, value)),
        }))
    });
    for member in ["DestroyStructure/1", "DestroyStructure/2"] {
        interp.register_native(key(member), |i, a| {
            let t = match a.len() {
                1 => generic_argument(i)?,
                _ => arg(i, a, 1)?.as_handle().and_then(|h| i.type_from_object(h)).ok_or_else(|| not_blittable(None))?,
            };
            let form = form_of(i, t)?;
            if !form.is_same() {
                let given = arg(i, a, 0)?;
                let (from, at) = raw_at(i, &given)?;
                let bytes = bytes_from(i, from, at, form.size())?;
                i.free_native(&form, &bytes);
                bytes_to(i, from, at, &alloc::vec![0; form.size()])?;
            }
            Ok(None)
        });
    }
    for member in ["OffsetOf/1", "OffsetOf/2"] {
        interp.register_native(key(member), |i, a| {
            let (t, name) = match a.len() {
                1 => (generic_argument(i)?, arg(i, a, 0)?),
                _ => (arg(i, a, 0)?.as_handle().and_then(|h| i.type_from_object(h)).ok_or_else(|| not_blittable(None))?, arg(i, a, 1)?),
            };
            let name = name.as_handle().and_then(|h| i.string_value(h)).unwrap_or_default();
            let place = match form_of(i, t)? {
                Form::Struct(shape) => {
                    let slot = i.instance_fields(t).into_iter().position(|f| i.loader.registry.field(f).name == name);
                    shape.fields.iter().find(|f| Some(f.0) == slot).map(|f| f.1)
                }
                _ => i.field_place(t, &name),
            };
            match place {
                Some(at) => Ok(Some(Value::NativeInt(at as i64))),
                None => Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, "Field passed in is not a marshaled member of the type.")),
            }
        });
    }

    // Text. ANSI is UTF-8, as on every system but Windows.
    for (member, wide) in [("PtrToStringUTF8", false), ("PtrToStringAnsi", false), ("PtrToStringAuto", false), ("PtrToStringUni", true)] {
        let f: rustclr_core::interp::NativeFn = if wide { |i, a| text_at(i, a, 2) } else { |i, a| text_at(i, a, 1) };
        interp.register_native(key(&format!("{member}/1")), f);
        interp.register_native(key(&format!("{member}/2")), f);
    }
    for (member, wide) in [
        ("StringToHGlobalAnsi/1", false), ("StringToHGlobalAuto/1", false), ("StringToHGlobalUni/1", true),
        ("StringToCoTaskMemAnsi/1", false), ("StringToCoTaskMemAuto/1", false), ("StringToCoTaskMemUTF8/1", false), ("StringToCoTaskMemUni/1", true),
    ] {
        let f: rustclr_core::interp::NativeFn = if wide { |i, a| text_to(i, a, true) } else { |i, a| text_to(i, a, false) };
        interp.register_native(key(member), f);
    }
}

fn not_blittable(name: Option<String>) -> ExecutionError {
    let message = match name {
        Some(name) => format!("Type '{name}' cannot be marshaled as an unmanaged structure; no meaningful size or offset can be computed."),
        None => String::from("The structure must be a value type."),
    };
    ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, message)
}

fn null(name: &str) -> ExecutionError {
    ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentNull, format!("Value cannot be null. (Parameter '{name}')"))
}

fn out_of_memory() -> ExecutionError {
    ExecutionError::exception(rustclr_core::ClrExceptionKind::OutOfMemory, "Insufficient memory to continue the execution of the program.")
}

fn bridge(i: &Interpreter) -> ExecResult<rustclr_core::NativeBridge> {
    // Whoever gets an address will want to follow it.
    i.loader.native_memory.allow();
    i.bridge.ok_or_else(|| ExecutionError::exception(rustclr_core::ClrExceptionKind::Managed("System.PlatformNotSupportedException".into()), "Native code cannot be called on this platform."))
}

/// Native code has no signature for a `Func<int>`: .NET takes no generic
/// delegate either.
fn not_generic(i: &Interpreter, t: TypeId, name: &str) -> ExecResult<()> {
    let ty = i.loader.registry.ty(t);
    if ty.generic_args.is_empty() && ty.generic_param_count == 0 {
        return Ok(());
    }
    Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, format!("The specified Type must not be a generic type. (Parameter '{name}')")))
}

fn delegate_for(i: &mut Interpreter, a: &[Value], t: TypeId) -> ExecResult<Option<Value>> {
    not_generic(i, t, "t")?;
    let given = arg(i, a, 0)?;
    match i.in_an_integer(given).as_i64().unwrap_or(0) {
        0 => Err(null("ptr")),
        at => {
            let bridge = bridge(i)?;
            (bridge.delegate_of)(i, at, t).map(Some)
        }
    }
}

/// Memory that stays until it is freed: the program may keep only a number,
/// and native code only an address.
fn allocate(i: &mut Interpreter, size: usize) -> ExecResult<Value> {
    if let Some(bridge) = i.bridge.filter(|_| i.loader.native_memory.is_allowed()) {
        return match (bridge.allocate)(size.max(1)) {
            0 => Err(out_of_memory()),
            at => Ok(Value::NativeInt(at)),
        };
    }
    let p = i.alloc_pointer(size);
    i.heap.pin(p.buffer);
    Ok(Value::Ptr(p))
}

/// The address a pointer to the system's memory has; `None` for one into a
/// buffer of the managed heap.
fn native_address(i: &Interpreter, given: &Value) -> Option<i64> {
    let p = i.as_raw_pointer(given).filter(|p| !p.is_null())?;
    let native = i.heap.with::<rustclr_core::ClrArray, _>(p.buffer, |a| matches!(a.storage, rustclr_core::ArrayStorage::Native(_))).unwrap_or(false);
    native.then(|| i.number_of(p))
}

fn free(i: &mut Interpreter, given: Value) {
    match (native_address(i, &given), i.bridge) {
        (Some(at), Some(bridge)) => (bridge.release)(at),
        // It goes with the next collection.
        _ => {
            if let Some(p) = i.as_raw_pointer(&given).filter(|p| !p.is_null()) {
                i.heap.unpin(p.buffer);
            }
        }
    }
}

/// What a struct, or an object of a class with a layout, is in memory.
fn form_of(i: &Interpreter, t: TypeId) -> ExecResult<Form> {
    i.native_form(t, &[unmanaged::STRUCT], false)
        .filter(|f| matches!(f, Form::Same { .. } | Form::Struct(_) | Form::Bool { .. } | Form::Narrow))
        .ok_or_else(|| not_blittable(Some(i.loader.registry.ty(t).full_name())))
}

/// `Marshal.SizeOf`, which is not `sizeof`: a `bool` is four bytes there.
fn native_size(i: &Interpreter, t: TypeId) -> usize {
    form_of(i, t).map_or_else(|_| i.size_of_public(t), |form| form.size())
}

fn structure_at(i: &mut Interpreter, a: &[Value], t: TypeId) -> ExecResult<Value> {
    let given = arg(i, a, 0)?;
    let Some(source) = i.as_raw_pointer(&given).filter(|p| !p.is_null()) else { return Err(ExecutionError::null_reference()) };
    let form = form_of(i, t)?;
    let class = !i.loader.registry.ty(t).kind.is_value_like();
    let shape = match &form {
        Form::Struct(shape) => shape.clone(),
        _ => return i.load_image(source, t).map_err(|_| not_blittable(Some(i.loader.registry.ty(t).full_name()))),
    };
    let (from, at) = raw_at(i, &given)?;
    let bytes = bytes_from(i, from, at, shape.size)?;
    if class {
        let made = i.alloc_object(t);
        // SAFETY: the program says that this is such a struct.
        unsafe { i.decode_object(&shape, &bytes, made) }?;
        return Ok(Value::Obj(made));
    }
    // SAFETY: as above.
    unsafe { i.decode_native(&form, &bytes) }
}

/// The text at a pointer, of a given length or up to its null.
fn text_at(i: &mut Interpreter, a: &[Value], unit: usize) -> ExecResult<Option<Value>> {
    let given = arg(i, a, 0)?;
    let length = if a.len() > 1 { Some(arg(i, a, 1)?.as_i32().unwrap_or(0)) } else { None };
    let Some(p) = i.as_raw_pointer(&given).filter(|p| !p.is_null() && p.offset >= 0) else {
        return match length {
            Some(_) => Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'ptr')")),
            None => Ok(Some(Value::Null)),
        };
    };
    let bytes = match length {
        Some(n) if n < 0 => return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, "The length must be nonnegative.")),
        Some(n) => bytes_from(i, p.buffer, p.offset as usize, n as usize * unit)?,
        None => i
            .heap
            .with::<rustclr_core::ClrArray, _>(p.buffer, |a| {
                // One at a time: what follows the null may not be there.
                let (mut out, mut one) = (Vec::new(), [0u8; 2]);
                while a.storage.read_raw(p.offset as usize + out.len(), &mut one[..unit]) && one != [0, 0] {
                    out.extend_from_slice(&one[..unit]);
                }
                out
            })
            .unwrap_or_default(),
    };
    let text = match unit {
        1 => String::from_utf8_lossy(&bytes).into_owned(),
        _ => String::from_utf16_lossy(&bytes.chunks_exact(2).map(|u| u16::from_le_bytes([u[0], u[1]])).collect::<Vec<_>>()),
    };
    Ok(Some(Value::Obj(i.alloc_string(&text))))
}

/// A null-terminated copy of a string, for the program to free.
fn text_to(i: &mut Interpreter, a: &[Value], wide: bool) -> ExecResult<Option<Value>> {
    let Some(h) = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()) else { return Ok(Some(Value::NativeInt(0))) };
    let text = i.string_value(h).unwrap_or_default();
    let bytes: Vec<u8> = if wide { text.encode_utf16().chain([0]).flat_map(|u| u.to_le_bytes()).collect() } else { text.into_bytes().into_iter().chain([0]).collect() };
    let made = allocate(i, bytes.len())?;
    let (to, at) = raw_at(i, &made)?;
    bytes_to(i, to, at, &bytes)?;
    Ok(Some(made))
}

fn key(member: &str) -> &'static str {
    alloc::boxed::Box::leak(format!("{MARSHAL}::{member}").into_boxed_str())
}

fn not_a_pointer(member: &str) -> ExecutionError {
    ExecutionError::Unsupported(format!(
        "{member} on something that is not a pointer this runtime made; a pointer here is a \
         managed buffer plus an offset, not an address"
    ))
}

/// The single type argument of the generic method being serviced.
///
/// `Marshal.SizeOf<Point>()` records `Point` on the instantiation, so the
/// native implementation can read it back rather than being handed it.
fn generic_argument(interp: &Interpreter) -> ExecResult<TypeId> {
    let method = interp.current_native_method().ok_or_else(|| {
        ExecutionError::InvalidProgram("a marshalling call outside a native frame".into())
    })?;
    interp
        .loader
        .registry
        .method(method)
        .generic_args
        .first()
        .copied()
        .ok_or_else(|| {
            ExecutionError::Unsupported(
                "a marshalling call whose type argument this runtime could not recover".into(),
            )
        })
}

/// The (buffer, byte offset) behind a raw pointer argument.
fn raw_at(i: &mut Interpreter, v: &Value) -> ExecResult<(rustclr_gc::Handle, usize)> {
    match v {
        Value::Ptr(p) if !p.is_null() && p.offset >= 0 => Ok((p.buffer, p.offset as usize)),
        Value::NativeInt(n) | Value::I64(n) if i.pointer_from(*n).is_some() => {
            let p = i.pointer_from(*n).unwrap_or(rustclr_core::RawPtr::NULL);
            Ok((p.buffer, p.offset as usize))
        }
        Value::Ref(r) => {
            let inner = i.load_indirect_public(r.clone())?;
            raw_at(i, &inner)
        }
        _ => Err(not_a_pointer("Copy/Read/Write")),
    }
}

/// `count` bytes from `at` on.
fn bytes_from(i: &Interpreter, buffer: rustclr_gc::Handle, at: usize, count: usize) -> ExecResult<Vec<u8>> {
    let mut out = alloc::vec![0; count];
    match i.heap.with::<rustclr_core::ClrArray, _>(buffer, |a| a.storage.read_raw(at, &mut out)) {
        Some(true) => Ok(out),
        _ => Err(not_a_pointer("a read past the end of raw memory")),
    }
}

fn bytes_to(i: &Interpreter, buffer: rustclr_gc::Handle, at: usize, bytes: &[u8]) -> ExecResult<()> {
    match i.heap.with_mut::<rustclr_core::ClrArray, _>(buffer, |a| a.storage.write_raw(at, bytes)) {
        Some(true) => Ok(()),
        _ => Err(not_a_pointer("a write past the end of raw memory")),
    }
}

fn read_raw(i: &mut Interpreter, a: &[Value], width: usize) -> ExecResult<Option<Value>> {
    let p = arg(i, a, 0)?;
    let (buf, base) = raw_at(i, &p)?;
    let off = if a.len() > 1 { arg(i, a, 1)?.as_i64().unwrap_or(0) as usize } else { 0 };
    let at = base + off;
    let raw = bytes_from(i, buf, at, width)?.iter().rev().fold(0u64, |v, b| v << 8 | *b as u64);
    Ok(Some(match width {
        1 => Value::I32(raw as u8 as i32),
        2 => Value::I32(raw as u16 as i16 as i32),
        4 => Value::I32(raw as u32 as i32),
        _ => Value::I64(raw as i64),
    }))
}

fn write_raw(i: &mut Interpreter, a: &[Value], width: usize) -> ExecResult<Option<Value>> {
    let p = arg(i, a, 0)?;
    let (buf, base) = raw_at(i, &p)?;
    let (off, value) = if a.len() > 2 {
        (arg(i, a, 1)?.as_i64().unwrap_or(0) as usize, arg(i, a, 2)?)
    } else {
        (0, arg(i, a, 1)?)
    };
    let raw = value.as_i64().unwrap_or(0) as u64;
    let at = base + off;
    bytes_to(i, buf, at, &raw.to_le_bytes()[..width])?;
    Ok(None)
}

/// `Copy(IntPtr source, T[] destination, int start, int length)` and
/// `Copy(T[] source, int start, IntPtr destination, int length)`.
fn copy4(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let first = arg(i, a, 0)?;
    let to_array = i.as_raw_pointer(&first).is_some();
    let (array, start, length, pointer) = if to_array {
        (arg(i, a, 1)?, arg(i, a, 2)?, arg(i, a, 3)?, first)
    } else {
        (first, arg(i, a, 1)?, arg(i, a, 3)?, arg(i, a, 2)?)
    };
    let none = |name: &str| ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentNull, format!("Value cannot be null. (Parameter '{name}')"));
    let array = array.as_handle().filter(|h| !h.is_null()).ok_or_else(|| none(if to_array { "destination" } else { "source" }))?;
    let (width, held) = i
        .heap
        .with::<rustclr_core::ClrArray, _>(array, |arr| (arr.storage.element_width(), arr.len()))
        .ok_or_else(|| none(if to_array { "destination" } else { "source" }))?;
    let width = width.ok_or_else(|| not_a_pointer("Copy of an array of references"))?;
    let (start, length) = (start.as_i32().unwrap_or(0), length.as_i32().unwrap_or(0));
    if start < 0 || length < 0 || start as usize + length as usize > held {
        return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentOutOfRange, "Requested range extends past the end of the array."));
    }
    if length == 0 {
        return Ok(None);
    }
    let (at, count) = (start as usize * width, length as usize * width);
    let (buf, base) = raw_at(i, &pointer)?;
    match to_array {
        true => bytes_to(i, array, at, &bytes_from(i, buf, base, count)?)?,
        false => bytes_to(i, buf, base, &bytes_from(i, array, at, count)?)?,
    }
    Ok(None)
}

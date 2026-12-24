//! `System.Runtime.InteropServices.Marshal`, for blittable structs.
//!
//! Marshalling is turning a managed value into bytes and back. Both halves
//! became possible at once: a raw pointer here is a buffer plus a byte offset
//! (see [`rustclr_core::RawPtr`]), so there is somewhere to put the bytes, and
//! a generic method knows its type arguments, so `SizeOf<T>()` can ask what
//! `T` is rather than guess.
//!
//! # What is marshalled
//!
//! A **blittable** struct: one whose fields are primitives, laid out in
//! declaration order at their natural widths, which is what
//! `[StructLayout(LayoutKind.Sequential)]` means and what C# structs default
//! to. `Point { int X; int Y; }` is eight bytes with `Y` at offset four.
//!
//! Anything else is refused. A struct holding a reference has no byte image —
//! the field is a handle into the GC's table, and writing the handle's bits
//! would produce a number that looks like a pointer and is not one.
//!
//! # `AllocHGlobal` does not allocate unmanaged memory
//!
//! It allocates a byte buffer on the managed heap and hands back a pointer to
//! it. `FreeHGlobal` therefore does nothing: the collector owns the buffer and
//! reclaims it when the last pointer to it is gone. A program that frees
//! correctly sees no difference; one that uses memory after freeing it sees it
//! still valid here and a crash on .NET, which is the safe direction to differ
//! in. What a program cannot do is hand the pointer to native code — that
//! needs a real address, and `docs/limitations.md` says so.

use alloc::format;
use alloc::string::String;
use alloc::vec::Vec;

use rustclr_core::{
    ExecResult, ExecutionError, Interpreter, TypeId, Value,
};

use crate::support::arg;

const MARSHAL: &str = "System.Runtime.InteropServices.Marshal";

pub fn register(interp: &mut Interpreter) {
    // `SizeOf<T>()` and `SizeOf(Type)`. The generic form is the interesting
    // one: `T` comes from the instantiation the call site recorded.
    interp.register_native(key("SizeOf()"), |i, _a| {
        let type_id = generic_argument(i)?;
        Ok(Some(Value::I32(i.size_of_public(type_id) as i32)))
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
        Ok(Some(Value::I32(i.size_of_public(type_id) as i32)))
    });

    // Held until it is freed: the program may keep only a number, and native
    // code only an address. Freed, it goes with the next collection.
    for member in ["AllocHGlobal/1", "AllocCoTaskMem/1"] {
        interp.register_native(key(member), |i, a| {
            let size = arg(i, a, 0)?.as_i64().unwrap_or(0).max(0) as usize;
            let p = i.alloc_pointer(size);
            i.heap.pin(p.buffer);
            Ok(Some(Value::Ptr(p)))
        });
    }
    for member in ["FreeHGlobal/1", "FreeCoTaskMem/1"] {
        interp.register_native(key(member), |i, a| {
            let given = arg(i, a, 0)?;
            if let Some(p) = i.as_raw_pointer(&given).filter(|p| !p.is_null()) {
                i.heap.unpin(p.buffer);
            }
            Ok(None)
        });
    }
    for member in ["ReAllocHGlobal/2", "ReAllocCoTaskMem/2"] {
        interp.register_native(key(member), |i, a| {
            let (given, size) = (arg(i, a, 0)?, arg(i, a, 1)?.as_i64().unwrap_or(0).max(0) as usize);
            let p = i.alloc_pointer(size);
            i.heap.pin(p.buffer);
            if let Some(old) = i.as_raw_pointer(&given).filter(|p| !p.is_null()) {
                let held = i.heap.with::<rustclr_core::ClrArray, _>(old.buffer, |a| a.storage.byte_size()).unwrap_or(0);
                let kept = bytes_from(i, old.buffer, old.offset as usize, size.min(held.saturating_sub(old.offset as usize)))?;
                bytes_to(i, p.buffer, 0, &kept)?;
                i.heap.unpin(old.buffer);
            }
            Ok(Some(Value::Ptr(p)))
        });
    }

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
        let (value, given) = (arg(i, a, 0)?, arg(i, a, 1)?);
        let value = match value.as_handle().and_then(|h| i.heap.with::<rustclr_core::ClrBox, _>(h, |b| b.value.clone())) {
            Some(inner) => inner,
            None => value,
        };
        let Some(target) = i.as_raw_pointer(&given) else { return Err(not_a_pointer("StructureToPtr")) };
        let Value::Struct(s) = &value else { return Err(not_blittable(None)) };
        i.store_image(target, s.type_id, &value).map_err(|_| not_blittable(Some(i.loader.registry.ty(s.type_id).full_name())))?;
        Ok(None)
    });
    interp.register_native(key("PtrToStructure/1"), |i, a| {
        let t = generic_argument(i)?;
        structure_at(i, a, t).map(Some)
    });
    // Into an object of a class with a layout is not there.
    interp.register_native(key("PtrToStructure/2"), |i, a| {
        let Some(t) = arg(i, a, 1)?.as_handle().and_then(|h| i.type_from_object(h)) else { return Err(not_blittable(None)) };
        let value = structure_at(i, a, t)?;
        Ok(Some(Value::Obj(i.box_value(t, value))))
    });
    for member in ["DestroyStructure/1", "DestroyStructure/2"] {
        interp.register_native(key(member), |_, _| Ok(None));
    }
    for member in ["OffsetOf/1", "OffsetOf/2"] {
        interp.register_native(key(member), |i, a| {
            let (t, name) = match a.len() {
                1 => (generic_argument(i)?, arg(i, a, 0)?),
                _ => (arg(i, a, 0)?.as_handle().and_then(|h| i.type_from_object(h)).ok_or_else(|| not_blittable(None))?, arg(i, a, 1)?),
            };
            let name = name.as_handle().and_then(|h| i.string_value(h)).unwrap_or_default();
            match i.field_place(t, &name) {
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

fn structure_at(i: &mut Interpreter, a: &[Value], t: TypeId) -> ExecResult<Value> {
    let given = arg(i, a, 0)?;
    let Some(source) = i.as_raw_pointer(&given) else { return Err(rustclr_core::ExecutionError::null_reference()) };
    i.load_image(source, t).map_err(|_| not_blittable(Some(i.loader.registry.ty(t).full_name())))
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
    let p = i.alloc_pointer(bytes.len());
    i.heap.pin(p.buffer);
    bytes_to(i, p.buffer, 0, &bytes)?;
    Ok(Some(Value::Ptr(p)))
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

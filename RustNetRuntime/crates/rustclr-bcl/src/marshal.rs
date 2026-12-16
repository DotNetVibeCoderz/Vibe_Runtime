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
use alloc::vec::Vec;

use rustclr_core::{
    ExecResult, ExecutionError, Interpreter, StructValue, TypeId, Value,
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

    interp.register_native(key("AllocHGlobal/1"), |i, a| {
        let size = arg(i, a, 0)?.as_i64().unwrap_or(0).max(0) as usize;
        Ok(Some(Value::Ptr(i.alloc_pointer(size))))
    });
    // Nothing to free: the collector owns the buffer. See the module comment.
    interp.register_native(key("FreeHGlobal/1"), |_i, _a| Ok(None));
    interp.register_native(key("AllocCoTaskMem/1"), |i, a| {
        let size = arg(i, a, 0)?.as_i64().unwrap_or(0).max(0) as usize;
        Ok(Some(Value::Ptr(i.alloc_pointer(size))))
    });
    interp.register_native(key("FreeCoTaskMem/1"), |_i, _a| Ok(None));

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

    interp.register_native(key("StructureToPtr/3"), |i, a| {
        let value = arg(i, a, 0)?;
        let Value::Ptr(target) = arg(i, a, 1)? else {
            return Err(not_a_pointer("StructureToPtr"));
        };
        let (type_id, fields) = read_struct(i, &value)?;
        for (n, (offset, width)) in layout(i, type_id)?.into_iter().enumerate() {
            let field = fields.get(n).cloned().unwrap_or(Value::I32(0));
            i.write_pointer(target.offset_by(offset as i64), field, width)?;
        }
        Ok(None)
    });

    for member in ["PtrToStructure/1", "PtrToStructure/2"] {
        interp.register_native(key(member), |i, a| {
            let Value::Ptr(source) = arg(i, a, 0)? else {
                return Err(not_a_pointer("PtrToStructure"));
            };
            let type_id = generic_argument(i)?;
            let mut fields = Vec::new();
            for (offset, width) in layout(i, type_id)? {
                fields.push(i.read_pointer(source.offset_by(offset as i64), width)?);
            }
            Ok(Some(Value::Struct(rustclr_core::StructRef::new(StructValue {
                type_id,
                fields,
            }))))
        });
    }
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

/// Reads a struct value, however it arrived.
fn read_struct(interp: &mut Interpreter, value: &Value) -> ExecResult<(TypeId, Vec<Value>)> {
    match value {
        Value::Struct(s) => Ok((s.type_id, s.fields.clone())),
        // Boxed, which is how it arrives when the parameter is `object`.
        Value::Obj(h) if !h.is_null() => {
            let boxed = interp
                .heap
                .with::<rustclr_core::ClrBox, _>(*h, |b| b.value.clone())
                .ok_or_else(|| {
                    ExecutionError::Unsupported("marshalling a reference type".into())
                })?;
            read_struct(interp, &boxed)
        }
        _ => Err(ExecutionError::Unsupported(
            "marshalling something that is not a struct".into(),
        )),
    }
}

/// Byte offset and width of each instance field, in declaration order.
///
/// Sequential layout at natural widths — what a C# struct gets by default and
/// what [`Interpreter::size_of_public`] already assumes, so the two agree by
/// construction rather than by coincidence.
fn layout(interp: &Interpreter, type_id: TypeId) -> ExecResult<Vec<(usize, usize)>> {
    let mut out = Vec::new();
    let mut offset = 0usize;
    for field in interp.instance_fields(type_id) {
        let info = interp.loader.registry.field(field);
        let width = blittable_width(&info.signature).ok_or_else(|| {
            ExecutionError::Unsupported(format!(
                "marshalling `{}`: its field `{}` is not blittable, so it has no byte image",
                interp.loader.registry.ty(type_id).full_name(),
                info.name
            ))
        })?;
        // An explicit `[FieldOffset]` wins where one is given.
        let at = info.offset.map(|o| o as usize).unwrap_or(offset);
        out.push((at, width));
        offset = at + width;
    }
    Ok(out)
}

/// Bytes a field occupies, or `None` when it has no byte image at all.
fn blittable_width(sig: &rustclr_core::metadata::TypeSig) -> Option<usize> {
    use rustclr_core::metadata::TypeSig;
    Some(match sig.unwrap_modifiers() {
        TypeSig::I1 | TypeSig::U1 | TypeSig::Boolean => 1,
        TypeSig::I2 | TypeSig::U2 | TypeSig::Char => 2,
        TypeSig::I4 | TypeSig::U4 | TypeSig::R4 => 4,
        TypeSig::I8 | TypeSig::U8 | TypeSig::R8 => 8,
        // A reference field is a handle into the GC's table. Writing its bits
        // would produce a number that looks like a pointer and is not one.
        _ => return None,
    })
}

/// The (buffer, byte offset) behind a raw pointer argument.
fn raw_at(i: &mut Interpreter, v: &Value) -> ExecResult<(rustclr_gc::Handle, usize)> {
    match v {
        Value::Ptr(p) if !p.is_null() && p.offset >= 0 => Ok((p.buffer, p.offset as usize)),
        Value::NativeInt(n) | Value::I64(n) if rustclr_core::RawPtr::from_number(*n).is_some() => {
            let p = rustclr_core::RawPtr::from_number(*n).unwrap_or(rustclr_core::RawPtr::NULL);
            Ok((p.buffer, p.offset as usize))
        }
        Value::Ref(r) => {
            let inner = i.load_indirect_public(r.clone())?;
            raw_at(i, &inner)
        }
        _ => Err(not_a_pointer("Copy/Read/Write")),
    }
}

fn with_bytes<R>(i: &mut Interpreter, buf: rustclr_gc::Handle, f: impl FnOnce(&mut Vec<u8>) -> R) -> ExecResult<R> {
    i.heap
        .with_mut::<rustclr_core::ClrArray, _>(buf, |arr| match &mut arr.storage {
            rustclr_core::ArrayStorage::U8(bytes) => Some(f(bytes)),
            _ => None,
        })
        .flatten()
        .ok_or_else(|| not_a_pointer("raw memory that is not a byte buffer"))
}

fn read_raw(i: &mut Interpreter, a: &[Value], width: usize) -> ExecResult<Option<Value>> {
    let p = arg(i, a, 0)?;
    let (buf, base) = raw_at(i, &p)?;
    let off = if a.len() > 1 { arg(i, a, 1)?.as_i64().unwrap_or(0) as usize } else { 0 };
    let at = base + off;
    let raw = with_bytes(i, buf, |b| {
        let mut v = 0u64;
        for n in 0..width {
            v |= (*b.get(at + n).unwrap_or(&0) as u64) << (8 * n);
        }
        v
    })?;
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
    with_bytes(i, buf, |b| {
        for n in 0..width {
            if let Some(slot) = b.get_mut(at + n) {
                *slot = (raw >> (8 * n)) as u8;
            }
        }
    })?;
    Ok(None)
}

/// `Copy(IntPtr source, T[] destination, int start, int length)` and
/// `Copy(T[] source, int start, IntPtr destination, int length)`.
fn copy4(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let first = arg(i, a, 0)?;
    let to_array = matches!(first, Value::Ptr(_)) || matches!(first, Value::NativeInt(_));
    let (array, start, length, pointer) = if to_array {
        (arg(i, a, 1)?, arg(i, a, 2)?, arg(i, a, 3)?, first)
    } else {
        (first, arg(i, a, 1)?, arg(i, a, 3)?, arg(i, a, 2)?)
    };
    let array = array.as_handle().filter(|h| !h.is_null()).ok_or_else(|| not_a_pointer("Copy: null array"))?;
    let (start, length) = (start.as_i64().unwrap_or(0).max(0) as usize, length.as_i64().unwrap_or(0).max(0) as usize);
    let (buf, base) = raw_at(i, &pointer)?;
    let width = i
        .heap
        .with::<rustclr_core::ClrArray, _>(array, |arr| arr.storage.element_width())
        .flatten()
        .unwrap_or(1);
    let is_float = i
        .heap
        .with::<rustclr_core::ClrArray, _>(array, |arr| matches!(arr.storage, rustclr_core::ArrayStorage::F32(_) | rustclr_core::ArrayStorage::F64(_)))
        .unwrap_or(false);
    if to_array {
        let bytes = with_bytes(i, buf, |b| b.get(base..base + length * width).map(|s| s.to_vec()))?
            .ok_or_else(|| not_a_pointer("Copy past the end of raw memory"))?;
        i.heap.with_mut::<rustclr_core::ClrArray, _>(array, |arr| {
            for n in 0..length {
                let mut raw = 0u64;
                for k in 0..width {
                    raw |= (bytes[n * width + k] as u64) << (8 * k);
                }
                let v = match (is_float, width) {
                    (true, 4) => Value::F(f32::from_bits(raw as u32) as f64),
                    (true, _) => Value::F(f64::from_bits(raw)),
                    (_, 8) => Value::I64(raw as i64),
                    (_, 4) => Value::I32(raw as u32 as i32),
                    (_, 2) => Value::I32(raw as u16 as i32),
                    _ => Value::I32(raw as u8 as i32),
                };
                arr.storage.set(start + n, &v);
            }
        });
    } else {
        let mut out = Vec::with_capacity(length * width);
        i.heap.with::<rustclr_core::ClrArray, _>(array, |arr| {
            for n in 0..length {
                let v = arr.storage.get(start + n).unwrap_or(Value::I32(0));
                let raw = match (is_float, width) {
                    (true, 4) => (v.as_f64().unwrap_or(0.0) as f32).to_bits() as u64,
                    (true, _) => v.as_f64().unwrap_or(0.0).to_bits(),
                    _ => v.as_i64().unwrap_or(0) as u64,
                };
                for k in 0..width {
                    out.push((raw >> (8 * k)) as u8);
                }
            }
        });
        with_bytes(i, buf, |b| {
            if base + out.len() <= b.len() {
                b[base..base + out.len()].copy_from_slice(&out);
            }
        })?;
    }
    Ok(None)
}

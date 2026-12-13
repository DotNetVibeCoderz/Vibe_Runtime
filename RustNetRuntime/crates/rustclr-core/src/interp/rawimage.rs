//! Byte images of unmanaged values.
//!
//! Raw memory here is a byte buffer (`localloc`, `Marshal.AllocHGlobal`), and
//! a value stored through a pointer into one has to become bytes: a `Point`
//! written into `stackalloc Point[4]`, a struct serialized with
//! `Unsafe.WriteUnaligned`. The layout is sequential without padding, the
//! same one `sizeof` reports, so offsets computed from `sizeof` / `SizeOf<T>`
//! agree with what is stored. (Padding would only matter to code that reads
//! the bytes back as a different type, which a typed interpreter cannot honour
//! anyway.)

use super::*;
use crate::value::{RawPtr, StructRef, StructValue};

impl Interpreter {
    /// A field's type, resolved from its signature when the loader has not
    /// done so yet.
    fn image_field_type(&self, f: FieldId) -> Option<TypeId> {
        let info = self.loader.registry.field(f);
        if info.field_type.is_valid() {
            return Some(info.field_type);
        }
        let owner = self.loader.registry.ty(info.declaring_type).assembly;
        let a = self.loader.assembly_opt(owner)?;
        self.loader.resolve_type_sig(a, info.signature.unwrap_modifiers())
    }

    /// The primitive an enum or primitive type is stored as.
    fn image_primitive(&self, t: TypeId) -> Option<Primitive> {
        let ty = self.loader.registry.ty(t);
        if let Some(p) = ty.primitive {
            return Some(p);
        }
        if ty.kind != TypeKind::Enum {
            return None;
        }
        for f in ty.instance_fields.iter().copied() {
            if let Some(p) = self.image_field_type(f).and_then(|ft| self.loader.registry.ty(ft).primitive) {
                return Some(p);
            }
        }
        Some(ty.underlying.unwrap_or(Primitive::Int32))
    }

    /// The size of `t`'s byte image, or None when a field's type is unknown
    /// or a reference (an open generic parameter, a managed struct).
    pub fn image_size(&self, t: TypeId) -> Option<usize> {
        self.image_size_at(t, 0)
    }

    fn image_size_at(&self, t: TypeId, depth: u32) -> Option<usize> {
        if depth > 16 || !t.is_valid() {
            return None;
        }
        if let Some(p) = self.image_primitive(t) {
            return Some(p.size());
        }
        let ty = self.loader.registry.ty(t);
        if !ty.kind.is_value_like() {
            return None;
        }
        if let Some(size) = ty.explicit_size {
            return Some(size as usize);
        }
        let mut size = 0;
        for f in self.instance_fields(t) {
            size += self.image_size_at(self.image_field_type(f)?, depth + 1)?;
        }
        Some(size.max(1))
    }

    /// Byte offset of `field` within the image of its declaring type.
    pub fn image_field_offset(&self, owner: TypeId, field: FieldId) -> Option<usize> {
        let mut at = 0;
        for f in self.instance_fields(owner) {
            if f == field {
                return Some(at);
            }
            at += self.image_size_at(self.image_field_type(f)?, 1)?;
        }
        None
    }

    fn encode_image(&self, t: TypeId, v: &Value, out: &mut Vec<u8>) -> Option<()> {
        if let Some(p) = self.image_primitive(t) {
            let raw: u64 = match (p, v) {
                (Primitive::Single, _) => (v.as_f64().unwrap_or(0.0) as f32).to_bits() as u64,
                (Primitive::Double, _) => v.as_f64().unwrap_or(0.0).to_bits(),
                (_, Value::Struct(s)) => s.fields.first().and_then(|f| f.as_i64()).unwrap_or(0) as u64,
                _ => v.as_i64().unwrap_or(0) as u64,
            };
            for b in 0..p.size() {
                out.push((raw >> (8 * b)) as u8);
            }
            return Some(());
        }
        let size = self.image_size(t)?;
        let start = out.len();
        if let Value::Struct(s) = v {
            for (n, f) in self.instance_fields(t).into_iter().enumerate() {
                let ft = self.image_field_type(f)?;
                self.encode_image(ft, s.fields.get(n).unwrap_or(&Value::Null), out)?;
            }
        }
        // A zero value (or an explicit-size struct's tail).
        out.resize(start + size, 0);
        Some(())
    }

    fn decode_image(&self, t: TypeId, bytes: &[u8], at: &mut usize) -> Option<Value> {
        if let Some(p) = self.image_primitive(t) {
            let n = p.size();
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
        let size = self.image_size(t)?;
        let start = *at;
        let mut fields = Vec::new();
        for f in self.instance_fields(t) {
            let ft = self.image_field_type(f)?;
            fields.push(self.decode_image(ft, bytes, at)?);
        }
        *at = start + size;
        Some(Value::Struct(StructRef::new(StructValue { type_id: t, fields })))
    }

    /// Writes `value` of type `t` as its byte image at `p`.
    pub fn store_image(&mut self, p: RawPtr, t: TypeId, value: &Value) -> ExecResult<()> {
        if p.is_null() || p.offset < 0 {
            return Err(ExecutionError::null_reference());
        }
        let mut bytes = Vec::new();
        self.encode_image(t, value, &mut bytes).ok_or_else(|| {
            ExecutionError::Unsupported("storing a value whose byte layout is unknown through a raw pointer".into())
        })?;
        let off = p.offset as usize;
        let stored = self
            .heap
            .with_mut::<ClrArray, _>(p.buffer, |a| match &mut a.storage {
                ArrayStorage::U8(dst) if off + bytes.len() <= dst.len() => {
                    dst[off..off + bytes.len()].copy_from_slice(&bytes);
                    true
                }
                _ => false,
            })
            .unwrap_or(false);
        if stored {
            Ok(())
        } else {
            Err(ExecutionError::Unsupported("a typed store through a pointer outside a byte buffer".into()))
        }
    }

    /// Reads a value of type `t` from its byte image at `p`.
    pub fn load_image(&mut self, p: RawPtr, t: TypeId) -> ExecResult<Value> {
        if p.is_null() || p.offset < 0 {
            return Err(ExecutionError::null_reference());
        }
        let size = self.image_size(t).ok_or_else(|| {
            ExecutionError::Unsupported("loading a value whose byte layout is unknown through a raw pointer".into())
        })?;
        let off = p.offset as usize;
        let bytes = self
            .heap
            .with::<ClrArray, _>(p.buffer, |a| match &a.storage {
                ArrayStorage::U8(src) if off + size <= src.len() => Some(src[off..off + size].to_vec()),
                _ => None,
            })
            .flatten()
            .ok_or_else(|| ExecutionError::Unsupported("a typed load through a pointer outside a byte buffer".into()))?;
        let mut at = 0;
        self.decode_image(t, &bytes, &mut at)
            .ok_or_else(|| ExecutionError::Unsupported("a raw pointer's bytes do not decode".into()))
    }
}

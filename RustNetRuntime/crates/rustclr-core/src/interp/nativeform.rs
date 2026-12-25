//! How values look to native code, where that is not their own bytes: `bool`
//! as four, a string as a pointer to a copy of it, a struct with either in it.
//!
//! Used by `Marshal` and by calls into native libraries alike.

use super::*;
use crate::metadata::TypeSig;

/// `UnmanagedType`, as far as it means something here.
pub mod unmanaged {
    pub const BOOL: u8 = 2;
    pub const I1: u8 = 3;
    pub const U1: u8 = 4;
    pub const LPSTR: u8 = 0x14;
    pub const LPWSTR: u8 = 0x15;
    pub const LPTSTR: u8 = 0x16;
    pub const BY_VAL_TSTR: u8 = 0x17;
    pub const STRUCT: u8 = 0x1B;
    pub const BY_VAL_ARRAY: u8 = 0x1E;
    pub const VARIANT_BOOL: u8 = 0x25;
    pub const LP_ARRAY: u8 = 0x2A;
    pub const LP_STRUCT: u8 = 0x2B;
    pub const CUSTOM: u8 = 0x2C;
    pub const LPUTF8STR: u8 = 0x30;
}

/// What a value is to native code.
#[derive(Debug, Clone, PartialEq)]
pub enum Form {
    /// Its own bytes.
    Same { of: TypeId, size: usize, align: usize },
    /// So many bytes wide; the `true` of COM is all ones.
    Bool { width: usize, ones: bool },
    /// A `char` as one byte.
    Narrow,
    /// The address of a string that ends with a null.
    Text { wide: bool },
    /// A string of at most so many characters, in place.
    TextHere { wide: bool, units: usize },
    /// The elements of an array, in place.
    ArrayHere { element: TypeId, form: Arc<Form>, count: usize },
    /// Their address.
    Array { element: TypeId, form: Arc<Form> },
    /// The address of a function.
    Delegate(TypeId),
    /// A `SafeHandle`: what it holds.
    Handle(TypeId),
    Struct(Arc<Shape>),
    /// The address of one, which is what an object of a class with a layout
    /// is.
    Object(Arc<Shape>),
}

/// A struct with fields that are not their own bytes.
#[derive(Debug, PartialEq)]
pub struct Shape {
    pub of: TypeId,
    pub size: usize,
    pub align: usize,
    /// Slot, place and form.
    pub fields: Vec<(usize, usize, Form)>,
}

impl Form {
    pub fn size(&self) -> usize {
        match self {
            Form::Same { size, .. } => *size,
            Form::Bool { width, .. } => *width,
            Form::Narrow => 1,
            Form::TextHere { wide, units } => units << *wide as usize,
            Form::ArrayHere { form, count, .. } => form.size() * count,
            Form::Struct(shape) => shape.size,
            Form::Text { .. } | Form::Array { .. } | Form::Delegate(_) | Form::Handle(_) | Form::Object(_) => 8,
        }
    }

    pub fn align(&self) -> usize {
        match self {
            Form::Same { align, .. } => *align,
            Form::TextHere { wide, .. } => 1 << *wide as usize,
            Form::ArrayHere { form, .. } => form.align(),
            Form::Struct(shape) => shape.align,
            other => other.size(),
        }
    }

    /// Whether native code sees the value itself, and needs no copy of it.
    pub fn is_same(&self) -> bool {
        matches!(self, Form::Same { .. })
    }
}

/// Who holds the memory that strings and the like are copied into.
#[derive(Default)]
pub struct Lent {
    held: Vec<Vec<u64>>,
    /// Nobody: the program or the library frees it.
    for_good: bool,
}

/// What a program can ask of whoever calls into native libraries.
#[derive(Clone, Copy)]
pub struct NativeBridge {
    /// `calli` on an address.
    pub call: fn(&mut Interpreter, AssemblyId, &rustclr_metadata::MethodSig, i64, &[Value]) -> ExecResult<Option<Value>>,
    /// The address native code can call an `[UnmanagedCallersOnly]` method at.
    pub entry: fn(&mut Interpreter, MethodId) -> ExecResult<Value>,
    /// The address native code can call a delegate at.
    pub function_of: fn(&mut Interpreter, Handle) -> ExecResult<i64>,
    /// A delegate of a type that calls a native function.
    pub delegate_of: fn(&mut Interpreter, i64, TypeId) -> ExecResult<Value>,
    /// Memory that either side may free. Null when there is none left.
    pub allocate: fn(usize) -> i64,
    pub release: fn(i64),
    pub resize: fn(i64, usize) -> i64,
}

/// A number as the metadata packs it.
fn packed(blob: &[u8]) -> Option<usize> {
    Some(match *blob.first()? as usize {
        b if b < 0x80 => b,
        b if b < 0xC0 => (b & 0x3F) << 8 | *blob.get(1)? as usize,
        b => (b & 0x1F) << 24 | (*blob.get(1)? as usize) << 16 | (*blob.get(2)? as usize) << 8 | *blob.get(3)? as usize,
    })
}

/// Bytes of memory that is not ours.
///
/// # Safety
///
/// They have to be there.
pub unsafe fn bytes_at(address: i64, count: usize) -> Vec<u8> {
    let mut out = vec![0u8; count];
    unsafe { core::ptr::copy_nonoverlapping(core::hint::black_box(address) as *const u8, out.as_mut_ptr(), count) };
    out
}

/// Writes them.
///
/// # Safety
///
/// The place has to be there, and nobody may be using it.
pub unsafe fn put_bytes(address: i64, bytes: &[u8]) {
    unsafe { core::ptr::copy_nonoverlapping(bytes.as_ptr(), core::hint::black_box(address) as *mut u8, bytes.len()) };
}

/// The text up to a null.
///
/// # Safety
///
/// There has to be one.
pub unsafe fn text_at(address: i64, wide: bool) -> Vec<u16> {
    let mut units = Vec::new();
    if wide {
        while let unit @ 1.. = unsafe { core::ptr::read_unaligned((address as *const u16).add(units.len())) } {
            units.push(unit);
        }
        return units;
    }
    let mut bytes = Vec::new();
    while let byte @ 1.. = unsafe { core::ptr::read_volatile((address as *const u8).add(bytes.len())) } {
        bytes.push(byte);
    }
    String::from_utf8_lossy(&bytes).encode_utf16().collect()
}

/// `units` as text of one kind or the other, without a null.
pub fn text_bytes(units: &[u16], wide: bool) -> Vec<u8> {
    match wide {
        true => units.iter().flat_map(|u| u.to_le_bytes()).collect(),
        false => String::from_utf16_lossy(units).into_bytes(),
    }
}

fn word(bytes: &[u8]) -> i64 {
    bytes.iter().take(8).rev().fold(0u64, |v, b| v << 8 | *b as u64) as i64
}

fn no_form(what: &str) -> ExecutionError {
    ExecutionError::Unsupported(format!("cannot marshal {what} to native code"))
}

impl Lent {
    /// Memory that whoever gets the address frees.
    pub fn for_good() -> Self {
        Lent { held: Vec::new(), for_good: true }
    }

    /// The address of a copy of `bytes`.
    pub fn copy(&mut self, i: &Interpreter, bytes: &[u8]) -> ExecResult<i64> {
        let at = self.room(i, bytes.len())?;
        // SAFETY: there is as much room.
        unsafe { put_bytes(at, bytes) };
        Ok(at)
    }

    /// So many zeroed bytes.
    pub fn room(&mut self, i: &Interpreter, count: usize) -> ExecResult<i64> {
        if let (true, Some(bridge)) = (self.for_good, i.bridge) {
            let at = (bridge.allocate)(count.max(1));
            if at == 0 {
                return Err(ExecutionError::exception(ClrExceptionKind::OutOfMemory, "Insufficient memory to continue the execution of the program."));
            }
            // SAFETY: just allocated.
            unsafe { put_bytes(at, &vec![0; count]) };
            return Ok(at);
        }
        self.held.push(vec![0u64; count.div_ceil(8).max(1)]);
        Ok(self.held.last_mut().map_or(0, |v| v.as_mut_ptr() as i64))
    }
}

impl Interpreter {
    /// Whether a program's `CharSet` is UTF-16.
    fn wide_by(flags: u32) -> bool {
        match flags & 0x30000 {
            0x10000 => true,
            0x20000 => cfg!(windows),
            _ => false,
        }
    }

    fn flags_of(&self, t: TypeId) -> u32 {
        let ty = self.loader.registry.ty(t);
        self.loader.assembly_opt(ty.assembly).and_then(|a| a.type_flags.get(&ty.token.row()).copied()).unwrap_or(0)
    }

    /// Whether objects of a class have a layout: `[StructLayout]`.
    fn has_layout(&self, t: TypeId) -> bool {
        self.loader.registry.ty(t).assembly != AssemblyId(0) && self.flags_of(t) & 0x18 != 0
    }

    /// Whether `t` is or extends the class of that name.
    pub fn descends_from(&self, t: TypeId, name: &str) -> bool {
        self.loader.registry.base_chain(t).any(|b| self.loader.registry.ty(b).full_name() == name)
    }

    /// What native code is given for a `t`, declared with `[MarshalAs]` of
    /// this blob (none if empty) where strings are UTF-16 or not. `None` when
    /// there is no telling.
    pub fn native_form(&self, t: TypeId, blob: &[u8], wide: bool) -> Option<Form> {
        self.form(t, blob, wide, 0)
    }

    /// The same by signature, which an array needs: its type may not have been
    /// made yet.
    pub fn native_form_in(&self, assembly: AssemblyId, sig: &TypeSig, blob: &[u8], wide: bool) -> Option<Form> {
        match sig.unwrap_modifiers() {
            TypeSig::SzArray(of) => self.array_form(self.declared_type(assembly, of)?, blob, wide, 0),
            sig => self.form(self.declared_type(assembly, sig)?, blob, wide, 0),
        }
    }

    fn array_form(&self, element: TypeId, blob: &[u8], wide: bool, depth: u32) -> Option<Form> {
        if blob.first() == Some(&unmanaged::BY_VAL_ARRAY) {
            // [ByValArray, count, the kind of the elements].
            let mut rest = blob.get(1..)?;
            let count = packed(rest)?;
            rest = rest.get(if count < 0x80 { 1 } else if count < 0x4000 { 2 } else { 4 }..).unwrap_or(&[]);
            let of = rest.first().filter(|b| **b != 0x50).map_or(&[][..], core::slice::from_ref);
            let form = Arc::new(self.form(element, of, wide, depth + 1)?);
            return Some(Form::ArrayHere { element, form, count });
        }
        // The kind of the elements comes second, 0x50 for "as usual".
        let of = blob.get(1).filter(|b| blob[0] == unmanaged::LP_ARRAY && **b != 0x50);
        let form = Arc::new(self.form(element, of.map_or(&[], core::slice::from_ref), wide, depth + 1)?);
        Some(Form::Array { element, form })
    }

    /// The same where nothing is marshalled, `[DisableRuntimeMarshalling]`:
    /// everything is its own bytes.
    pub fn raw_form(&self, t: TypeId) -> Option<Form> {
        let layout = self.layout_of(t)?;
        Some(Form::Same { of: t, size: layout.size(), align: layout.align() })
    }

    fn form(&self, t: TypeId, blob: &[u8], wide: bool, depth: u32) -> Option<Form> {
        if !t.is_valid() || depth > 16 {
            return None;
        }
        let kind = blob.first().copied().unwrap_or(0);
        let text = match kind {
            unmanaged::LPSTR | unmanaged::LPUTF8STR => false,
            unmanaged::LPWSTR => true,
            unmanaged::LPTSTR => cfg!(windows),
            _ => wide,
        };
        let ty = self.loader.registry.ty(t);
        match ty.primitive {
            Some(Primitive::Boolean) => {
                return Some(match kind {
                    unmanaged::I1 | unmanaged::U1 => Form::Bool { width: 1, ones: false },
                    unmanaged::VARIANT_BOOL => Form::Bool { width: 2, ones: true },
                    _ => Form::Bool { width: 4, ones: false },
                })
            }
            Some(Primitive::Char) if matches!(kind, unmanaged::I1 | unmanaged::U1) || (kind == 0 && !wide) => return Some(Form::Narrow),
            _ => {}
        }
        let same = |t| self.raw_form(t);
        match ty.kind {
            TypeKind::Primitive | TypeKind::Enum => match self.image_primitive(t) {
                Some(p) => Some(Form::Same { of: t, size: p.size(), align: p.size() }),
                None => same(t),
            },
            TypeKind::Pointer => Some(Form::Same { of: self.loader.primitive_type(Primitive::IntPtr), size: 8, align: 8 }),
            TypeKind::String if kind == unmanaged::BY_VAL_TSTR => Some(Form::TextHere { wide, units: packed(&blob[1..])? }),
            TypeKind::String => Some(Form::Text { wide: text }),
            TypeKind::Delegate => Some(Form::Delegate(t)),
            TypeKind::SzArray => self.array_form(ty.element_type?, blob, wide, depth),
            TypeKind::ValueType => {
                let own = ty.assembly == AssemblyId(0);
                if own && ty.instance_fields.is_empty() || ty.inline_length.is_some() {
                    return same(t);
                }
                let shape = self.shape(t, depth)?;
                match shape.fields.iter().all(|(_, _, f)| f.is_same()) {
                    true => same(t).or(Some(Form::Struct(shape))),
                    false => Some(Form::Struct(shape)),
                }
            }
            TypeKind::Class if self.descends_from(t, "System.Runtime.InteropServices.SafeHandle") || self.descends_from(t, "System.Runtime.InteropServices.CriticalHandle") => Some(Form::Handle(t)),
            TypeKind::Class if self.has_layout(t) => {
                let shape = self.shape(t, depth)?;
                Some(if kind == unmanaged::STRUCT { Form::Struct(shape) } else { Form::Object(shape) })
            }
            _ => None,
        }
    }

    /// The fields of a struct, or of a class with a layout, as native code
    /// has them.
    fn shape(&self, t: TypeId, depth: u32) -> Option<Arc<Shape>> {
        let ty = self.loader.registry.ty(t);
        let wide = Self::wide_by(self.flags_of(t));
        let pack = ty.packing_size.filter(|p| *p > 0).map_or(32, |p| p as usize);
        let (mut end, mut align) = (0usize, 1usize);
        let mut fields = Vec::new();
        for (slot, f) in self.instance_fields(t).into_iter().enumerate() {
            let info = self.loader.registry.field(f);
            let from = self.loader.registry.ty(info.declaring_type).assembly;
            let blob = self.loader.native_declarations(from).and_then(|n| n.fields.get(&info.token.row())).map_or(&[][..], |b| b);
            let form = match info.signature.unwrap_modifiers() {
                TypeSig::SzArray(of) => self.array_form(self.declared_type(from, of)?, blob, wide, depth + 1)?,
                _ => self.form(self.slot_type(t, slot, f)?, blob, wide, depth + 1)?,
            };
            let form = match form {
                // Of a field it would be a SAFEARRAY.
                Form::Array { .. } => return None,
                // An object of a class with a layout is there itself, where an
                // argument is a pointer to one.
                Form::Object(shape) => Form::Struct(shape),
                form => form,
            };
            let needs = form.align().min(pack);
            let at = match info.offset {
                Some(at) => at as usize,
                None => end.next_multiple_of(needs.max(1)),
            };
            end = end.max(at + form.size());
            align = align.max(needs);
            fields.push((slot, at, form));
        }
        let size = match ty.explicit_size.filter(|n| *n > 0) {
            Some(size) => end.max(size as usize),
            None => end.next_multiple_of(align).max(1),
        };
        Some(Arc::new(Shape { of: t, size, align, fields }))
    }

    /// The numbers a value of this form consists of: place, width, and
    /// whether it is a floating-point one.
    pub fn native_numbers(&self, form: &Form, at: usize, out: &mut Vec<(usize, usize, bool)>) {
        match form {
            Form::Same { of, size, .. } => self.numbers_of(*of, *size, at, out),
            Form::Struct(shape) => shape.fields.iter().for_each(|(_, place, f)| self.native_numbers(f, at + place, out)),
            Form::ArrayHere { form, count, .. } => (0..*count).for_each(|n| self.native_numbers(form, at + n * form.size(), out)),
            Form::TextHere { wide, units } => {
                let width = 1 << *wide as usize;
                out.extend((0..*units).map(|n| (at + n * width, width, false)));
            }
            other => out.push((at, other.size(), false)),
        }
    }

    fn numbers_of(&self, t: TypeId, size: usize, at: usize, out: &mut Vec<(usize, usize, bool)>) {
        if let Some(p) = self.image_primitive(t) {
            out.push((at, p.size(), p.is_float()));
            return;
        }
        if let (Some(of), Some(count)) = (self.inline_element(t), self.loader.registry.ty(t).inline_length) {
            let one = self.image_size(of).unwrap_or(1);
            (0..count as usize).for_each(|n| self.numbers_of(of, one, at + n * one, out));
            return;
        }
        let layout = self.layout_of(t);
        match layout.as_ref().and_then(|l| l.fields()) {
            Some(fields) => fields.iter().for_each(|(place, of)| self.numbers_of(*of, self.image_size(*of).unwrap_or(8), at + place, out)),
            // One of the runtime's own: a `Guid`, a `decimal`.
            None => out.extend((0..size.div_ceil(4)).map(|n| (at + 4 * n, 4, false))),
        }
    }

    /// What a `SafeHandle` holds; its field's slot.
    pub fn handle_slot(&self, t: TypeId) -> Option<usize> {
        let registry = &self.loader.registry;
        self.instance_fields(t).into_iter().position(|f| {
            let field = registry.field(f);
            field.name == "handle" && registry.ty(field.declaring_type).full_name().starts_with("System.Runtime.InteropServices.")
        })
    }

    /// Writes `v` as native code expects it into `out`, which is as long as
    /// the form says and zeroed.
    pub fn encode_native(&mut self, form: &Form, v: &Value, out: &mut [u8], lent: &mut Lent) -> ExecResult<()> {
        let mut put = |n: i64| {
            let bytes = n.to_le_bytes();
            let count = out.len().min(8);
            out[..count].copy_from_slice(&bytes[..count]);
        };
        match form {
            Form::Same { of, .. } => {
                let bytes = self.bytes_of_values(*of, core::slice::from_ref(v)).ok_or_else(|| no_form("a struct with references"))?;
                let count = bytes.len().min(out.len());
                out[..count].copy_from_slice(&bytes[..count]);
            }
            Form::Bool { ones, .. } => put(match (v.as_i64().unwrap_or(0) != 0, ones) {
                (false, _) => 0,
                (true, false) => 1,
                (true, true) => -1,
            }),
            Form::Narrow => {
                let unit = v.as_i32().unwrap_or(0) as u16;
                put(if unit < 256 { unit as i64 } else { b'?' as i64 });
            }
            Form::Text { wide } => {
                let units = v.as_handle().filter(|h| !h.is_null()).and_then(|h| self.heap.with::<ClrString, _>(h, |s| s.units.to_vec()));
                put(match units {
                    Some(units) => {
                        let mut bytes = text_bytes(&units, *wide);
                        bytes.extend_from_slice(&[0, 0][..1 + *wide as usize]);
                        lent.copy(self, &bytes)?
                    }
                    None => 0,
                });
            }
            Form::TextHere { wide, .. } => {
                let units = v.as_handle().and_then(|h| self.heap.with::<ClrString, _>(h, |s| s.units.to_vec())).unwrap_or_default();
                let bytes = text_bytes(&units, *wide);
                // The last place is the null's.
                let room = out.len().saturating_sub(1 + *wide as usize);
                let count = bytes.len().min(room);
                out[..count].copy_from_slice(&bytes[..count]);
            }
            Form::ArrayHere { form, count, .. } => {
                if let Some(h) = v.as_handle().filter(|h| !h.is_null()) {
                    if self.heap.with::<ClrArray, _>(h, |a| a.len()).is_some_and(|len| len < *count) {
                        return Err(ExecutionError::exception(
                            ClrExceptionKind::Argument,
                            "Type could not be marshaled because the length of an embedded array instance does not match the declared length in the layout.",
                        ));
                    }
                    self.encode_elements(form, h, *count, out, lent)?;
                }
            }
            Form::Array { form, .. } => {
                let Some(h) = v.as_handle().filter(|h| !h.is_null()) else { return Ok(()) };
                let count = self.heap.with::<ClrArray, _>(h, |a| a.len()).unwrap_or(0);
                let mut bytes = vec![0; count * form.size()];
                self.encode_elements(form, h, count, &mut bytes, lent)?;
                put(lent.copy(self, &bytes)?);
            }
            Form::Delegate(_) => {
                let at = match (v.as_handle().filter(|h| !h.is_null()), self.bridge) {
                    (Some(h), Some(bridge)) => (bridge.function_of)(self, h)?,
                    (None, _) => 0,
                    _ => return Err(no_form("a delegate")),
                };
                put(at);
            }
            Form::Handle(_) => {
                let Some(h) = v.as_handle().filter(|h| !h.is_null()) else { return Ok(()) };
                let slot = self.type_of(h).and_then(|t| self.handle_slot(t)).ok_or_else(|| no_form("this handle"))?;
                let held = self.load_indirect(ByRef::Field { object: h, slot: slot as u32 })?;
                put(self.in_an_integer(held).as_i64().unwrap_or(0));
            }
            Form::Struct(shape) => self.encode_fields(shape, v, out, lent)?,
            Form::Object(shape) => {
                if v.is_null() {
                    return Ok(());
                }
                let mut bytes = vec![0; shape.size];
                self.encode_fields(shape, v, &mut bytes, lent)?;
                put(lent.copy(self, &bytes)?);
            }
        }
        Ok(())
    }

    pub fn encode_elements(&mut self, form: &Form, array: Handle, count: usize, out: &mut [u8], lent: &mut Lent) -> ExecResult<()> {
        let size = form.size();
        for n in 0..count {
            let Some(v) = self.heap.with::<ClrArray, _>(array, |a| a.storage.get(n)).flatten() else { break };
            self.encode_native(form, &v, &mut out[n * size..(n + 1) * size], lent)?;
        }
        Ok(())
    }

    fn encode_fields(&mut self, shape: &Shape, v: &Value, out: &mut [u8], lent: &mut Lent) -> ExecResult<()> {
        let fields = match v {
            Value::Struct(s) => s.fields.clone(),
            Value::Obj(h) => match self.heap.with::<ClrObject, _>(*h, |o| o.fields.to_vec()) {
                Some(fields) => fields,
                None => match self.heap.with::<ClrBox, _>(*h, |b| b.value.clone()) {
                    Some(Value::Struct(s)) => s.fields.clone(),
                    _ => return Err(no_form("this object")),
                },
            },
            _ => return Ok(()),
        };
        for (slot, at, form) in &shape.fields {
            let v = fields.get(*slot).cloned().unwrap_or(Value::Null);
            self.encode_native(form, &v, &mut out[*at..*at + form.size()], lent)?;
        }
        Ok(())
    }

    /// The value these bytes from native code are.
    ///
    /// # Safety
    ///
    /// Addresses in them have to be what the form says.
    pub unsafe fn decode_native(&mut self, form: &Form, bytes: &[u8]) -> ExecResult<Value> {
        let n = word(&bytes[..form.size().min(bytes.len())]);
        Ok(match form {
            Form::Same { of, .. } => {
                let v = self.values_of_bytes(*of, &bytes[..form.size()]).and_then(|v| v.into_iter().next());
                v.ok_or_else(|| no_form("these bytes back"))?
            }
            Form::Bool { .. } => Value::I32((n != 0) as i32),
            Form::Narrow => Value::I32(n as u8 as i32),
            Form::Text { .. } if n == 0 => Value::Null,
            // SAFETY: the caller's word.
            Form::Text { wide } => Value::Obj(self.string_of(unsafe { text_at(n, *wide) })),
            Form::TextHere { wide: true, .. } => {
                let units = bytes[..form.size()].chunks_exact(2).map(|u| u16::from_le_bytes([u[0], u[1]])).take_while(|u| *u != 0).collect();
                Value::Obj(self.string_of(units))
            }
            Form::TextHere { .. } => {
                let text: Vec<u8> = bytes[..form.size()].iter().copied().take_while(|b| *b != 0).collect();
                Value::Obj(self.alloc_string(&String::from_utf8_lossy(&text)))
            }
            Form::ArrayHere { element, form, count } => {
                let array = self.alloc_array(*element, *count);
                // SAFETY: the caller's word.
                unsafe { self.decode_elements(form, bytes, array, *count) }?;
                Value::Obj(array)
            }
            Form::Array { .. } => return Err(no_form("an array of unknown length back")),
            Form::Delegate(t) => match (n, self.bridge) {
                (0, _) => Value::Null,
                (n, Some(bridge)) => (bridge.delegate_of)(self, n, *t)?,
                _ => return Err(no_form("a delegate")),
            },
            Form::Handle(t) => self.made_handle(*t, n)?,
            Form::Struct(shape) if !self.loader.registry.ty(shape.of).kind.is_value_like() => {
                let made = self.alloc_object(shape.of);
                // SAFETY: the caller's word.
                unsafe { self.decode_object(shape, bytes, made) }?;
                Value::Obj(made)
            }
            Form::Struct(shape) => {
                let Value::Struct(mut made) = self.zero_of(shape.of) else { return Err(no_form("this struct")) };
                // SAFETY: the caller's word.
                unsafe { self.decode_fields(shape, bytes, &mut crate::value::StructRef::make_mut(&mut made).fields) }?;
                Value::Struct(made)
            }
            Form::Object(_) if n == 0 => Value::Null,
            Form::Object(shape) => {
                let made = self.alloc_object(shape.of);
                // SAFETY: the caller's word.
                unsafe { self.decode_object(shape, &bytes_at(n, shape.size), made) }?;
                Value::Obj(made)
            }
        })
    }

    /// Fills an object of a class with a layout.
    ///
    /// # Safety
    ///
    /// As [`Self::decode_native`].
    pub unsafe fn decode_object(&mut self, shape: &Shape, bytes: &[u8], object: Handle) -> ExecResult<()> {
        let mut fields = self.heap.with::<ClrObject, _>(object, |o| o.fields.clone()).unwrap_or_default();
        // SAFETY: the caller's word.
        unsafe { self.decode_fields(shape, bytes, &mut fields) }?;
        self.heap.with_mut::<ClrObject, _>(object, |o| o.fields = fields);
        Ok(())
    }

    /// Fills the first `count` elements of an array.
    ///
    /// # Safety
    ///
    /// As [`Self::decode_native`].
    pub unsafe fn decode_elements(&mut self, form: &Form, bytes: &[u8], array: Handle, count: usize) -> ExecResult<()> {
        let size = form.size();
        for n in 0..count {
            // SAFETY: the caller's word.
            let v = unsafe { self.decode_native(form, &bytes[n * size..(n + 1) * size]) }?;
            self.heap.with_mut::<ClrArray, _>(array, |a| a.storage.set(n, &v));
        }
        Ok(())
    }

    unsafe fn decode_fields(&mut self, shape: &Shape, bytes: &[u8], fields: &mut [Value]) -> ExecResult<()> {
        for (slot, at, form) in &shape.fields {
            // SAFETY: the caller's word.
            let v = unsafe { self.decode_native(form, &bytes[*at..*at + form.size()]) }?;
            if let Some(place) = fields.get_mut(*slot) {
                *place = v;
            }
        }
        Ok(())
    }

    /// Frees what is behind the pointers in a value of this form.
    pub fn free_native(&self, form: &Form, bytes: &[u8]) {
        let Some(bridge) = self.bridge else { return };
        match form {
            Form::Text { .. } | Form::Object(_) | Form::Array { .. } => match word(&bytes[..8]) {
                0 => {}
                at => (bridge.release)(at),
            },
            Form::Struct(shape) => shape.fields.iter().for_each(|(_, at, f)| self.free_native(f, &bytes[*at..*at + f.size()])),
            Form::ArrayHere { form, count, .. } => (0..*count).for_each(|n| self.free_native(form, &bytes[n * form.size()..])),
            _ => {}
        }
    }

    /// A new string.
    pub fn string_of(&mut self, units: Vec<u16>) -> Handle {
        self.stats.allocations += 1;
        self.heap.alloc(ClrString { units })
    }

    /// A new `SafeHandle` of a class around what a function returned.
    pub fn made_handle(&mut self, t: TypeId, raw: i64) -> ExecResult<Value> {
        let made = self.empty_handle(t)?;
        self.fill_handle(made, raw)?;
        Ok(Value::Obj(made))
    }

    /// One that holds nothing yet. Made before the call, so that what the
    /// call returns cannot be lost.
    pub fn empty_handle(&mut self, t: TypeId) -> ExecResult<Handle> {
        let registry = &self.loader.registry;
        if registry.ty(t).is_abstract {
            return Err(no_form("an abstract SafeHandle"));
        }
        let ctor = registry.ty(t).methods.iter().copied().find(|m| {
            let m = registry.method(*m);
            m.name == ".ctor" && m.signature.params.is_empty()
        });
        let Some(ctor) = ctor else {
            return Err(ExecutionError::exception(ClrExceptionKind::MissingMethod, "SafeHandles cannot be marshaled without a parameterless constructor."));
        };
        let made = self.alloc_object(t);
        self.with_roots(&[Value::Obj(made)], |i| i.invoke(ctor, vec![Value::Obj(made)]))?;
        Ok(made)
    }

    pub fn fill_handle(&mut self, object: Handle, raw: i64) -> ExecResult<()> {
        let slot = self.type_of(object).and_then(|t| self.handle_slot(t)).ok_or_else(|| no_form("this handle"))?;
        self.store_indirect(ByRef::Field { object, slot: slot as u32 }, Value::NativeInt(raw))
    }

    /// The type a parameter is declared as, less `ref` and `[In]`.
    pub fn declared_type(&self, assembly: AssemblyId, sig: &TypeSig) -> Option<TypeId> {
        match sig.unwrap_modifiers() {
            TypeSig::Ptr(_) | TypeSig::FnPtr(_) => Some(self.loader.primitive_type(Primitive::IntPtr)),
            sig => self.resolve_sig_in(assembly, sig),
        }
    }
}

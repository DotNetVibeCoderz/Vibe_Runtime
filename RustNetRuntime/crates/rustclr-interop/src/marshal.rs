//! Marshalling between managed values and the native ABI.
//!
//! A pointer of this runtime is a buffer and a place in it, not an address.
//! Native code needs the address, and it exists: the buffer of an array of
//! numbers is laid out as C expects and does not move, so what a pointer into
//! one points at can be handed out as it is, for as long as the call lasts. A
//! pointer to anything else -- a local variable, a field, a struct -- is given
//! the address of a copy, and what the callee wrote is put back.

use crate::call::Slot;
use rustclr_core::metadata::TypeSig;
use rustclr_core::{AssemblyId, ByRef, ClrArray, ClrString, ExecutionError, Interpreter, Primitive, RawPtr, TypeId, Value};

type Result<T> = core::result::Result<T, ExecutionError>;

/// `UnmanagedType`s of [MarshalAs] that change something here.
mod unmanaged {
    pub const I1: u8 = 3;
    pub const U1: u8 = 4;
    pub const LPSTR: u8 = 0x14;
    pub const LPWSTR: u8 = 0x15;
    pub const LPTSTR: u8 = 0x16;
    pub const VARIANT_BOOL: u8 = 0x25;
    pub const LPUTF8STR: u8 = 0x30;
}

/// How a declaration wants its strings.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Text {
    Utf8,
    Utf16,
}

impl Text {
    /// From `CharSet` in the flags of the declaration and `[MarshalAs]` of
    /// the parameter, 0 for none.
    pub fn of(flags: u16, marshal: u8) -> Self {
        let auto = if cfg!(windows) { Self::Utf16 } else { Self::Utf8 };
        match (marshal, flags & 6) {
            (unmanaged::LPWSTR, _) => Self::Utf16,
            (unmanaged::LPSTR | unmanaged::LPUTF8STR, _) => Self::Utf8,
            (unmanaged::LPTSTR, _) => auto,
            (_, 4) => Self::Utf16,
            (_, 6) => auto,
            _ => Self::Utf8,
        }
    }
}

/// What a parameter or a result is declared as.
pub struct Declared<'a> {
    pub sig: &'a TypeSig,
    pub assembly: AssemblyId,
    pub text: Text,
    /// `[MarshalAs]`, 0 for none.
    pub marshal: u8,
}

/// A marshalled argument and what has to live until the call returns.
pub struct Marshalled {
    pub slot: Slot,
    /// Memory of ours the callee sees, in words so that it is aligned.
    held: Vec<u64>,
    back: Option<Back>,
}

/// A variable the callee was given a copy of.
struct Back {
    place: ByRef,
    size: usize,
    /// Pointers in it: which word, and the number it has here.
    pointers: Vec<(usize, i64)>,
    sent: Vec<u64>,
    /// The variable itself is a pointer or a native int.
    native_int: bool,
}

impl Marshalled {
    fn plain(slot: Slot) -> Self {
        Self { slot, held: Vec::new(), back: None }
    }

    fn memory(held: Vec<u64>) -> Self {
        Self { slot: Slot::Int(held.as_ptr() as u64), held, back: None }
    }
}

fn refused(what: &str) -> ExecutionError {
    ExecutionError::Unsupported(format!("cannot marshal {what} to native code"))
}

fn words(bytes: &[u8]) -> Vec<u64> {
    let mut held = vec![0u64; bytes.len().div_ceil(8).max(1)];
    for (n, b) in bytes.iter().enumerate() {
        held[n / 8] |= (*b as u64) << (8 * (n % 8));
    }
    held
}

fn bytes(held: &[u64], count: usize) -> Vec<u8> {
    held.iter().flat_map(|w| w.to_le_bytes()).take(count).collect()
}

/// Where a pointer of this runtime really points. Null for a null pointer.
pub fn address_of(interp: &Interpreter, p: RawPtr) -> Result<i64> {
    if p.is_null() {
        return Ok(p.offset);
    }
    interp.heap.with_mut::<ClrArray, _>(p.buffer, |a| a.storage.address()).flatten().map(|at| at as i64 + p.offset).ok_or_else(|| refused("a pointer to references"))
}

/// A number that stands for a pointer, as the address it stands for.
fn number(interp: &Interpreter, n: i64) -> Result<i64> {
    match RawPtr::from_number(n) {
        Some(p) => address_of(interp, p),
        None => Ok(n),
    }
}

/// An address from native code, as the pointer it is here.
fn pointer(interp: &Interpreter, n: i64) -> Value {
    interp.pointer_from(n).map_or(Value::NativeInt(n), Value::Ptr)
}

/// A null-terminated copy of a string.
pub fn text_copy(units: &[u16], text: Text) -> Vec<u64> {
    let raw: Vec<u8> = match text {
        Text::Utf16 => units.iter().chain(&[0]).flat_map(|u| u.to_le_bytes()).collect(),
        Text::Utf8 => String::from_utf16_lossy(units).into_bytes().into_iter().chain([0]).collect(),
    };
    words(&raw)
}

/// Converts a managed value into what its declaration passes.
pub fn marshal_argument(interp: &mut Interpreter, declared: &Declared<'_>, value: &Value) -> Result<Marshalled> {
    let sig = declared.sig.unwrap_modifiers();
    Ok(Marshalled::plain(Slot::Int(match value {
        Value::Null => 0,
        Value::F(v) => {
            return Ok(Marshalled::plain(Slot::Float(match sig {
                TypeSig::R4 => (*v as f32).to_bits() as u64,
                _ => v.to_bits(),
            })))
        }
        Value::I32(v) if *sig == TypeSig::Boolean => match declared.marshal {
            unmanaged::VARIANT_BOOL if *v != 0 => 0xFFFF,
            _ => (*v != 0) as u64,
        },
        Value::I32(v) if matches!(sig, TypeSig::U4) => *v as u32 as u64,
        Value::I32(v) => *v as i64 as u64,
        Value::I64(v) | Value::NativeInt(v) => number(interp, *v)? as u64,
        Value::Ptr(p) => address_of(interp, *p)? as u64,
        Value::Ref(r) => return reference(interp, declared, r),
        Value::Obj(h) => return object(interp, declared, *h),
        Value::Struct(_) => return by_value(interp, declared, value),
        Value::FnPtr(..) => return Err(refused("a function pointer")),
    })))
}

/// A string, an array of numbers, a `SafeHandle`.
fn object(interp: &mut Interpreter, declared: &Declared<'_>, h: rustclr_gc::Handle) -> Result<Marshalled> {
    if let Some(held) = interp.heap.with::<ClrString, _>(h, |s| text_copy(&s.units, declared.text)) {
        return Ok(Marshalled::memory(held));
    }
    if let Some(address) = interp.heap.with_mut::<ClrArray, _>(h, |a| a.storage.address()) {
        return match address {
            Some(at) => Ok(Marshalled::plain(Slot::Int(at as u64))),
            None => Err(refused("an array of anything but numbers")),
        };
    }
    let Some(ty) = interp.type_of(h) else { return Err(refused("this object")) };
    match handle_slot(interp, ty) {
        Some(slot) => match interp.load_indirect_public(ByRef::Field { object: h, slot })? {
            Value::NativeInt(n) | Value::I64(n) => Ok(Marshalled::plain(Slot::Int(number(interp, n)? as u64))),
            Value::Ptr(p) => Ok(Marshalled::plain(Slot::Int(address_of(interp, p)? as u64))),
            _ => Ok(Marshalled::plain(Slot::Int(0))),
        },
        None => Err(refused(&format!("a {}", interp.loader.registry.ty(ty).full_name()))),
    }
}

/// Where a `SafeHandle` or a `HandleRef`'s class keeps its handle.
fn handle_slot(interp: &Interpreter, ty: TypeId) -> Option<u32> {
    let registry = &interp.loader.registry;
    let slot = interp.instance_fields(ty).into_iter().position(|f| {
        let field = registry.field(f);
        field.name == "handle" && registry.ty(field.declaring_type).full_name().starts_with("System.Runtime.InteropServices.")
    })?;
    Some(slot as u32)
}

/// A new `SafeHandle` of the declared class around what a function returned.
fn safe_handle(interp: &mut Interpreter, ty: TypeId, slot: u32, raw: i64) -> Result<Value> {
    let registry = &interp.loader.registry;
    let ctor = registry.ty(ty).methods.iter().copied().find(|m| {
        let m = registry.method(*m);
        m.name == ".ctor" && m.signature.params.is_empty()
    });
    let Some(ctor) = ctor else { return Err(refused("a SafeHandle without a parameterless constructor")) };
    let made = Value::Obj(interp.alloc_object(ty));
    let raw = pointer(interp, raw);
    interp.with_roots(&[made.clone()], |i| i.invoke(ctor, vec![made.clone()]))?;
    if let Value::Obj(object) = made {
        interp.store_indirect_public(ByRef::Field { object, slot }, raw)?;
    }
    Ok(made)
}

/// `ref`, `out`, `in`, and the address of a variable.
fn reference(interp: &mut Interpreter, declared: &Declared<'_>, r: &ByRef) -> Result<Marshalled> {
    if let Some(p) = interp.as_raw_pointer(&Value::Ref(r.clone())) {
        return Ok(Marshalled::plain(Slot::Int(address_of(interp, p)? as u64)));
    }
    let to = match declared.sig.unwrap_modifiers() {
        TypeSig::ByRef(to) | TypeSig::Ptr(to) => to.unwrap_modifiers().clone(),
        _ => TypeSig::Void,
    };
    let native_int = matches!(to, TypeSig::Ptr(_) | TypeSig::IntPtr | TypeSig::UIntPtr | TypeSig::FnPtr(_)) || interp.place_size(r).is_none();
    let (mut held, size) = if native_int {
        let now = match interp.load_indirect_public(r.clone())? {
            Value::Ptr(p) => p.to_number(),
            Value::NativeInt(n) | Value::I64(n) => n,
            Value::I32(n) => n as i64,
            Value::Null => 0,
            _ => return Err(refused("a reference to this variable")),
        };
        (vec![now as u64], 8)
    } else {
        // All of the variable: a pointer to its first field is one to it.
        let size = interp.place_size(r).unwrap_or(8);
        (words(&interp.place_bytes(r, size)?), size)
    };
    let mut pointers = Vec::new();
    for (n, w) in held.iter_mut().enumerate() {
        if let Some(p) = RawPtr::from_number(*w as i64) {
            if let Ok(at) = address_of(interp, p) {
                pointers.push((n, *w as i64));
                *w = at as u64;
            }
        }
    }
    let back = Back { place: r.clone(), size, pointers, sent: held.clone(), native_int };
    Ok(Marshalled { back: Some(back), ..Marshalled::memory(held) })
}

/// A struct as an argument: one that fits a register, in it.
fn by_value(interp: &mut Interpreter, declared: &Declared<'_>, value: &Value) -> Result<Marshalled> {
    let of = interp.resolve_sig_in(declared.assembly, declared.sig).ok_or_else(|| refused("a struct"))?;
    let image = interp.bytes_of_values(of, core::slice::from_ref(value)).ok_or_else(|| refused("a struct with references"))?;
    let mut held = words(&image);
    for w in held.iter_mut() {
        *w = number(interp, *w as i64)? as u64;
    }
    if cfg!(windows) && cfg!(target_arch = "x86_64") {
        return Ok(match image.len() {
            1 | 2 | 4 | 8 => Marshalled::plain(Slot::Int(held[0])),
            _ => Marshalled::memory(held),
        });
    }
    match image.len() {
        ..=8 if !interp.holds_floats(of) => Ok(Marshalled::plain(Slot::Int(held[0]))),
        _ => Err(refused("a struct of this size by value")),
    }
}

/// Puts what the callee wrote into the variables it was given.
pub fn bring_back(interp: &mut Interpreter, args: Vec<Marshalled>) -> Result<()> {
    for a in args {
        let Some(back) = a.back else { continue };
        // SAFETY: `held` is ours; the callee may have written to it behind
        // the compiler's back, so it is read as memory.
        let mut now: Vec<u64> = (0..a.held.len()).map(|n| unsafe { core::ptr::read_volatile(a.held.as_ptr().add(n)) }).collect();
        if now == back.sent {
            continue;
        }
        for (n, number) in &back.pointers {
            if now[*n] == back.sent[*n] {
                now[*n] = *number as u64;
            }
        }
        match back.native_int {
            true => interp.store_indirect_public(back.place, pointer(interp, now[0] as i64))?,
            false => interp.set_place_bytes(&back.place, &bytes(&now, back.size))?,
        }
    }
    Ok(())
}

/// The result a declaration promises, from the registers.
///
/// # Safety
///
/// A result declared as a string has to be null or point at one.
pub unsafe fn result(interp: &mut Interpreter, declared: &Declared<'_>, int: u64, float: u64) -> Result<Option<Value>> {
    Ok(Some(match declared.sig.unwrap_modifiers() {
        TypeSig::Void => return Ok(None),
        TypeSig::R4 => Value::F(f32::from_bits(float as u32) as f64),
        TypeSig::R8 => Value::F(f64::from_bits(float)),
        TypeSig::Boolean => Value::I32(match declared.marshal {
            unmanaged::I1 | unmanaged::U1 => int as u8 != 0,
            unmanaged::VARIANT_BOOL => int as u16 != 0,
            _ => int as u32 != 0,
        } as i32),
        TypeSig::I8 | TypeSig::U8 => Value::I64(int as i64),
        TypeSig::IntPtr | TypeSig::UIntPtr | TypeSig::Ptr(_) | TypeSig::FnPtr(_) => pointer(interp, int as i64),
        TypeSig::String if int == 0 => Value::Null,
        TypeSig::String => {
            let text = unsafe {
                match declared.text {
                    Text::Utf8 => std::ffi::CStr::from_ptr(int as *const core::ffi::c_char).to_string_lossy().into_owned(),
                    Text::Utf16 => {
                        let mut units = Vec::new();
                        while let u @ 1.. = core::ptr::read_unaligned((int as *const u16).add(units.len())) {
                            units.push(u);
                        }
                        String::from_utf16_lossy(&units)
                    }
                }
            };
            Value::Obj(interp.alloc_string(&text))
        }
        sig => {
            let of = interp.resolve_sig_in(declared.assembly, sig).ok_or_else(|| ExecutionError::Unsupported("a native function that returns this type".into()))?;
            if let Some(slot) = handle_slot(interp, of) {
                return safe_handle(interp, of, slot, int as i64).map(Some);
            }
            match interp.image_primitive(of) {
                Some(Primitive::Int64 | Primitive::UInt64) => Value::I64(int as i64),
                Some(Primitive::Byte) => Value::I32(int as u8 as i32),
                Some(Primitive::SByte) => Value::I32(int as i8 as i32),
                Some(Primitive::Int16) => Value::I32(int as i16 as i32),
                Some(Primitive::UInt16 | Primitive::Char) => Value::I32(int as u16 as i32),
                Some(_) => Value::I32(int as i32),
                None => match interp.image_size(of) {
                    Some(size @ (1 | 2 | 4 | 8)) if !interp.holds_floats(of) => {
                        let made = interp.values_of_bytes(of, &int.to_le_bytes()[..size]).and_then(|v| v.into_iter().next());
                        made.ok_or_else(|| ExecutionError::Unsupported("a native function that returns this struct".into()))?
                    }
                    _ => return Err(ExecutionError::Unsupported("a native function that returns a struct of this size".into())),
                },
            }
        }
    }))
}

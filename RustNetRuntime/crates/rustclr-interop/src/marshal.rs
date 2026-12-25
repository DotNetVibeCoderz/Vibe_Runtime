//! Marshalling between managed values and the native ABI.
//!
//! What each parameter needs is worked out once per declaration ([`Plan`]);
//! a call then turns values into registers, calls, and puts back what the
//! callee wrote.
//!
//! A pointer of this runtime is a buffer and a place in it, not an address.
//! Native code needs the address, and it exists: the buffer of an array of
//! numbers is laid out as C expects and does not move, so what a pointer into
//! one points at can be handed out as it is, for as long as the call lasts. A
//! pointer to anything else -- a local variable, a field, a struct -- is given
//! the address of a copy, and what the callee wrote is put back.

use alloc::format;
use alloc::string::String;
use alloc::sync::Arc;
use alloc::vec;
use alloc::vec::Vec;

use crate::abi::{Shape, HERE};
use crate::call::{set_piece, Call, Slot};
use crate::platform::Platform;
use rustclr_core::metadata::TypeSig;
use rustclr_core::nativeform::{self, bytes_at, put_bytes, text_at, text_bytes, unmanaged};
use rustclr_core::{AssemblyId, ByRef, ClrArray, ClrExceptionKind, ClrObject, ClrString, ExecResult, ExecutionError, Form, Interpreter, Lent, RawPtr, TypeId, TypeKind, Value};
use rustclr_gc::Handle;
use rustclr_metadata::MethodSig;

/// What a parameter or a result is, seen from native code.
#[derive(Debug, Clone)]
pub enum Way {
    /// `void`.
    Nothing,
    Value(Form),
    /// The address of a variable with this in it.
    Variable(Form),
    /// The address of the elements. How many, for native code that hands one
    /// over: so many, plus what another parameter says.
    Array { element: TypeId, form: Arc<Form>, count: usize, counted_by: Option<usize> },
    /// A `StringBuilder`: a buffer the callee writes text into.
    Builder { wide: bool },
    /// The number in a `HandleRef`.
    HandleRef,
    /// `[MarshalAs(UnmanagedType.CustomMarshaler)]`: the class and its cookie.
    Custom { class: TypeId, cookie: String },
    /// Whatever the value turns out to be.
    Any,
}

#[derive(Debug, Clone)]
pub struct Arg {
    pub way: Way,
    pub shape: Shape,
    /// Whether the callee sees what is there, and the caller what it left.
    pub goes: bool,
    pub comes: bool,
}

/// How a function is called.
#[derive(Debug)]
pub struct Plan {
    pub args: Vec<Arg>,
    pub result: Arg,
    /// The function returns an HRESULT, and a failure is an exception.
    pub checked: bool,
}

/// What a declaration says beside its signature.
pub struct Said<'a> {
    pub assembly: AssemblyId,
    /// The row of the method, for `[MarshalAs]`, `[In]` and `[Out]`.
    pub method: Option<u32>,
    pub wide: bool,
    /// The construction of the delegate's type, if it is one.
    pub of: &'a [TypeId],
}

pub fn refused(what: &str) -> ExecutionError {
    ExecutionError::Unsupported(format!("cannot marshal {what} to native code"))
}

fn out_of_memory() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::OutOfMemory, "Insufficient memory to continue the execution of the program.")
}

/// The shape of something of this form.
fn shape_of(interp: &Interpreter, form: &Form) -> Shape {
    let numbers = |form: &Form| {
        let mut numbers = Vec::new();
        interp.native_numbers(form, 0, &mut numbers);
        numbers
    };
    match form {
        Form::Same { of, size, .. } => match interp.image_primitive(*of) {
            Some(p) if p.is_float() => Shape::Float,
            Some(_) => Shape::Int,
            None => HERE.of_struct(*size, &numbers(form)),
        },
        Form::Struct(shape) => HERE.of_struct(shape.size, &numbers(form)),
        _ => Shape::Int,
    }
}

fn packed(blob: &[u8], at: &mut usize) -> Option<usize> {
    let first = *blob.get(*at)? as usize;
    let (count, value) = match first {
        b if b < 0x80 => (1, b),
        b if b < 0xC0 => (2, (b & 0x3F) << 8 | *blob.get(*at + 1)? as usize),
        b => (4, (b & 0x1F) << 24 | (*blob.get(*at + 1)? as usize) << 16 | (*blob.get(*at + 2)? as usize) << 8 | *blob.get(*at + 3)? as usize),
    };
    *at += count;
    Some(value)
}

/// The class and the cookie of a custom marshaler.
fn custom(interp: &Interpreter, assembly: AssemblyId, blob: &[u8]) -> Option<Way> {
    let mut at = 1;
    let mut text = || {
        let count = packed(blob, &mut at)?;
        let text = blob.get(at..at + count)?;
        at += count;
        Some(String::from_utf8_lossy(text).into_owned())
    };
    let (_guid, _native, class, cookie) = (text()?, text()?, text()?, text().unwrap_or_default());
    // `Some.Name, Assembly, Version=...`; the class is one of the same
    // assembly unless it says otherwise.
    let mut parts = class.split(',').map(str::trim);
    let (name, of) = (parts.next()?, parts.next());
    let named = |t: &rustclr_core::RuntimeType| t.full_name() == name;
    let class = interp.loader.registry.iter_types().filter(|t| named(t)).max_by_key(|t| {
        let of_assembly = interp.loader.assemblies().any(|a| a.id == t.assembly && Some(a.name.as_str()) == of);
        (of_assembly, t.assembly == assembly)
    })?;
    Some(Way::Custom { class: class.id, cookie })
}

impl Plan {
    pub fn new(interp: &Interpreter, sig: &MethodSig, said: &Said<'_>) -> ExecResult<Plan> {
        let mut args = Vec::with_capacity(sig.params.len());
        for (n, p) in sig.params.iter().enumerate() {
            args.push(Self::arg(interp, p, n + 1, said)?);
        }
        Ok(Plan { args, result: Self::arg(interp, &sig.return_type, 0, said)?, checked: false })
    }

    /// The same for `PreserveSig = false`.
    pub fn with_checked_result(self) -> ExecResult<Plan> {
        match self.result.way {
            Way::Nothing => Ok(Plan { checked: true, ..self }),
            _ => Err(refused("a result beside an HRESULT")),
        }
    }

    /// Parameter `at`, from 1; the result is 0.
    fn arg(interp: &Interpreter, sig: &TypeSig, at: usize, said: &Said<'_>) -> ExecResult<Arg> {
        let native = interp.loader.native_declarations(said.assembly);
        let blob = said.method.and_then(|m| native?.params.get(&(m, at as u16))).map_or(&[][..], |b| b);
        let flags = match (said.method, at) {
            (Some(m), 1..) => interp.loader.assembly(said.assembly).param_flags.get(&(m, at as u16 - 1)).copied().unwrap_or(0) & 3,
            _ => 0,
        };
        let sig = sig.unwrap_modifiers();
        let resolve = |sig: &TypeSig| match sig.unwrap_modifiers() {
            TypeSig::Var(n) => said.of.get(*n as usize).copied(),
            sig => interp.declared_type(said.assembly, sig),
        };
        let arg = |way, shape, goes, comes| Ok(Arg { way, shape, goes, comes });
        if matches!(sig, TypeSig::Void) {
            return arg(Way::Nothing, Shape::Int, false, false);
        }
        if blob.first() == Some(&unmanaged::CUSTOM) {
            let way = custom(interp, said.assembly, blob).ok_or_else(|| ExecutionError::TypeLoad("the class of a custom marshaler was not found".into()))?;
            return arg(way, Shape::Int, flags != 2, flags & 2 != 0);
        }
        if native.is_some_and(|n| n.raw) {
            return match resolve(sig).and_then(|t| interp.raw_form(t)) {
                Some(form) => {
                    let shape = shape_of(interp, &form);
                    arg(Way::Value(form), shape, true, false)
                }
                None => arg(Way::Any, Shape::Int, true, true),
            };
        }
        if let TypeSig::ByRef(to) = sig {
            let form = resolve(to).and_then(|t| interp.native_form(t, blob, said.wide));
            return match form {
                Some(form) => arg(Way::Variable(form), Shape::Int, flags != 2, flags != 1),
                None => arg(Way::Any, Shape::Int, true, true),
            };
        }
        let Some(of) = resolve(sig) else { return arg(Way::Any, Shape::Int, true, true) };
        let name = interp.loader.registry.ty(of).full_name();
        match name.as_str() {
            "System.Runtime.InteropServices.HandleRef" => return arg(Way::HandleRef, Shape::Int, true, false),
            "System.Text.StringBuilder" => {
                let wide = match blob.first() {
                    Some(&unmanaged::LPWSTR) => true,
                    Some(&(unmanaged::LPSTR | unmanaged::LPUTF8STR)) => false,
                    Some(&unmanaged::LPTSTR) => cfg!(windows),
                    _ => said.wide,
                };
                return arg(Way::Builder { wide }, Shape::Int, flags != 2, flags != 1);
            }
            _ => {}
        }
        let form = match sig {
            TypeSig::SzArray(_) => interp.native_form_in(said.assembly, sig, blob, said.wide),
            _ => interp.native_form(of, blob, said.wide),
        };
        match form {
            Some(Form::Array { element, form }) => {
                // [LPArray, element, parameter, count, whether there is one].
                let mut at = 2;
                let by = packed(blob, &mut at);
                let count = packed(blob, &mut at);
                let counted = packed(blob, &mut at).map_or(count.is_none(), |f| f & 1 != 0);
                let comes = form.is_same() || flags & 2 != 0;
                arg(Way::Array { element, form, count: count.unwrap_or(0), counted_by: by.filter(|_| counted) }, Shape::Int, flags != 2 || comes, comes)
            }
            // An object of a class with a layout is its bytes if it can be.
            Some(Form::Object(shape)) => {
                let comes = flags & 2 != 0 || shape.fields.iter().all(|f| f.2.is_same());
                arg(Way::Value(Form::Object(shape)), Shape::Int, flags != 2, comes)
            }
            Some(form) => {
                let shape = shape_of(interp, &form);
                arg(Way::Value(form), shape, true, false)
            }
            None if interp.loader.registry.ty(of).kind == TypeKind::ValueType => Err(ExecutionError::exception(
                ClrExceptionKind::Managed("System.Runtime.InteropServices.MarshalDirectiveException".into()),
                format!("Cannot marshal '{}': a struct with references or without a layout has no form in native code.", if at == 0 { String::from("return value") } else { format!("parameter #{at}") }),
            )),
            None => arg(Way::Any, Shape::Int, true, true),
        }
    }
}

/// Where a pointer of this runtime really points. Null for a null pointer.
pub fn address_of(interp: &Interpreter, p: RawPtr) -> ExecResult<i64> {
    if p.is_null() {
        return Ok(p.offset);
    }
    interp.heap.with_mut::<ClrArray, _>(p.buffer, |a| a.storage.address()).flatten().map(|at| at as i64 + p.offset).ok_or_else(|| refused("a pointer to references"))
}

/// A number that may stand for a pointer, as the address it stands for.
fn number(interp: &Interpreter, n: i64) -> ExecResult<i64> {
    match RawPtr::from_number(n, |place| interp.heap.now_at(place)) {
        Some(p) => address_of(interp, p),
        None => Ok(n),
    }
}

/// What is to be done when the call is back.
enum After {
    /// A variable got a copy of its bytes.
    Bytes { place: ByRef, at: i64, sent: Vec<u8> },
    /// One that has no bytes of its own.
    Number { place: ByRef, at: i64, sent: i64 },
    Variable { place: ByRef, at: i64, form: Form },
    Elements { array: Handle, at: i64, form: Arc<Form>, count: usize },
    Text { builder: Handle, at: i64, units: usize, wide: bool },
    Object { object: Handle, at: i64, shape: Arc<nativeform::Shape> },
    /// An `out` SafeHandle.
    Handed { place: ByRef, at: i64, object: Handle, was: i64 },
    /// A SafeHandle that must not be released before the call is back.
    Held(Handle),
    Custom { marshaler: Handle, native: i64, back: Option<Value> },
}

/// Everything a call needs until it is back.
#[derive(Default)]
struct Passing {
    lent: Lent,
    after: Vec<After>,
}

const NOWHERE: &str = "this value";

impl Passing {
    fn slot(&mut self, interp: &mut Interpreter, arg: &Arg, value: &Value) -> ExecResult<Slot> {
        // An address is one, whatever the parameter says.
        match value {
            Value::Ref(r) if !matches!(arg.way, Way::Variable(_)) => return self.variable(interp, r, None, true, true),
            Value::Ptr(p) => return Ok(Slot::Int(address_of(interp, *p)? as u64)),
            Value::FnPtr(method, _) => {
                let bridge = interp.bridge.ok_or_else(|| refused("a function pointer"))?;
                return Ok(Slot::Int((bridge.entry)(interp, *method)?.as_i64().unwrap_or(0) as u64));
            }
            _ => {}
        }
        match &arg.way {
            Way::Variable(form) => match value {
                Value::Ref(r) => self.variable(interp, r, Some(form), arg.goes, arg.comes),
                Value::NativeInt(n) | Value::I64(n) => Ok(Slot::Int(number(interp, *n)? as u64)),
                Value::Null => Ok(Slot::Int(0)),
                _ => Err(refused("a reference to this variable")),
            },
            Way::Value(form) => self.value(interp, arg, form, value),
            Way::Array { form, .. } => self.array(interp, form, value, arg.goes, arg.comes),
            Way::Builder { wide } => self.builder(interp, value, *wide),
            Way::HandleRef => match value {
                Value::Struct(s) => {
                    let handle = s.fields.iter().rev().find_map(|f| match f {
                        Value::Ptr(_) | Value::NativeInt(_) | Value::I64(_) => Some(f.clone()),
                        _ => None,
                    });
                    match handle {
                        Some(Value::Ptr(p)) => Ok(Slot::Int(address_of(interp, p)? as u64)),
                        Some(v) => Ok(Slot::Int(number(interp, v.as_i64().unwrap_or(0))? as u64)),
                        None => Ok(Slot::Int(0)),
                    }
                }
                _ => Err(refused("this HandleRef")),
            },
            Way::Custom { class, cookie } => {
                if value.is_null() {
                    return Ok(Slot::Int(0));
                }
                let marshaler = marshaler(interp, *class, cookie)?;
                let made = call_on(interp, marshaler, "MarshalManagedToNative", vec![value.clone()])?.unwrap_or(Value::Null);
                let native = interp.in_an_integer(made).as_i64().unwrap_or(0);
                self.after.push(After::Custom { marshaler, native, back: arg.comes.then(|| value.clone()) });
                Ok(Slot::Int(native as u64))
            }
            Way::Any | Way::Nothing => match value {
                Value::Null => Ok(Slot::Int(0)),
                Value::F(v) => Ok(Slot::Float(v.to_bits())),
                Value::I32(v) => Ok(Slot::Int(*v as i64 as u64)),
                Value::I64(v) | Value::NativeInt(v) => Ok(Slot::Int(number(interp, *v)? as u64)),
                Value::Obj(h) => self.object(interp, *h),
                _ => Err(refused(NOWHERE)),
            },
        }
    }

    /// By value.
    fn value(&mut self, interp: &mut Interpreter, arg: &Arg, form: &Form, value: &Value) -> ExecResult<Slot> {
        match (form, &arg.shape, value) {
            (Form::Same { size: 4, .. }, Shape::Float, Value::F(v)) => return Ok(Slot::Single((*v as f32).to_bits())),
            (_, Shape::Float, Value::F(v)) => return Ok(Slot::Float(v.to_bits())),
            (Form::Same { .. }, Shape::Int, Value::I32(v)) => return Ok(Slot::Int(*v as i64 as u64)),
            (Form::Same { .. }, Shape::Int, Value::I64(v) | Value::NativeInt(v)) => return Ok(Slot::Int(number(interp, *v)? as u64)),
            (Form::Same { .. }, Shape::Int, Value::Null) => return Ok(Slot::Int(0)),
            // What `fixed` made of an array or a string.
            (Form::Same { .. }, Shape::Int, Value::Obj(h)) => return self.object(interp, *h),
            (Form::Handle(_), _, Value::Obj(h)) => {
                add_reference(interp, *h)?;
                self.after.push(After::Held(*h));
            }
            (Form::Handle(_), _, _) => {
                return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "SafeHandle cannot be null. (Parameter 'pHandle')"));
            }
            _ => {}
        }
        let mut words = vec![0u64; form.size().div_ceil(8).max(1)];
        let mut bytes = vec![0u8; form.size()];
        interp.encode_native(form, value, &mut bytes, &mut self.lent)?;
        for (n, b) in bytes.iter().enumerate() {
            words[n / 8] |= (*b as u64) << (8 * (n % 8));
        }
        if let (Form::Object(shape), Value::Obj(object), true) = (form, value, arg.comes) {
            self.after.push(After::Object { object: *object, at: words[0] as i64, shape: shape.clone() });
        }
        Ok(match &arg.shape {
            Shape::Int => Slot::Int(words[0]),
            Shape::Float if form.size() == 4 => Slot::Single(words[0] as u32),
            Shape::Float => Slot::Float(words[0]),
            Shape::Pointer { .. } => Slot::Int(self.lent.copy(interp, &bytes)? as u64),
            shape => Slot::Struct(shape.clone(), words),
        })
    }

    /// Something given where only an address is declared.
    fn object(&mut self, interp: &mut Interpreter, h: Handle) -> ExecResult<Slot> {
        if h.is_null() {
            return Ok(Slot::Int(0));
        }
        if let Some(bytes) = interp.heap.with::<ClrString, _>(h, |s| text_bytes(&s.units, true)) {
            let bytes = [&bytes[..], &[0, 0]].concat();
            return Ok(Slot::Int(self.lent.copy(interp, &bytes)? as u64));
        }
        if let Some(Some(at)) = interp.heap.with_mut::<ClrArray, _>(h, |a| a.storage.address()) {
            return Ok(Slot::Int(at as u64));
        }
        let name = interp.type_of(h).map(|t| interp.loader.registry.ty(t).full_name()).unwrap_or_default();
        Err(refused(&format!("a {name}")))
    }

    fn array(&mut self, interp: &mut Interpreter, form: &Arc<Form>, value: &Value, goes: bool, comes: bool) -> ExecResult<Slot> {
        let h = match value {
            Value::Obj(h) if !h.is_null() => *h,
            Value::NativeInt(n) | Value::I64(n) => return Ok(Slot::Int(number(interp, *n)? as u64)),
            _ => return Ok(Slot::Int(0)),
        };
        let Some((count, at)) = interp.heap.with_mut::<ClrArray, _>(h, |a| (a.len(), a.storage.address())) else { return self.object(interp, h) };
        if let (true, Some(at)) = (form.is_same(), at) {
            return Ok(Slot::Int(at as u64));
        }
        let mut bytes = vec![0u8; count * form.size()];
        if goes {
            interp.encode_elements(form, h, count, &mut bytes, &mut self.lent)?;
        }
        let at = self.lent.copy(interp, &bytes)?;
        if comes {
            self.after.push(After::Elements { array: h, at, form: form.clone(), count });
        }
        Ok(Slot::Int(at as u64))
    }

    /// A buffer as large as the `StringBuilder` can hold now.
    fn builder(&mut self, interp: &mut Interpreter, value: &Value, wide: bool) -> ExecResult<Slot> {
        let Some(builder) = value.as_handle().filter(|h| !h.is_null()) else { return Ok(Slot::Int(0)) };
        let capacity = call_on(interp, builder, "get_Capacity", Vec::new())?.and_then(|v| v.as_i32()).unwrap_or(16).max(16) as usize;
        let text = call_on(interp, builder, "ToString", Vec::new())?;
        let units = text.and_then(|t| t.as_handle()).and_then(|h| interp.heap.with::<ClrString, _>(h, |s| s.units.clone())).unwrap_or_default();
        let text = text_bytes(&units, wide);
        // UTF-8 takes up to three bytes for one unit.
        let units = (capacity + 1).max(units.len() + 1) * if wide { 1 } else { 3 };
        let at = self.lent.room(interp, units << wide as usize)?;
        // SAFETY: there is room for it.
        unsafe { put_bytes(at, &text) };
        self.after.push(After::Text { builder, at, units, wide });
        Ok(Slot::Int(at as u64))
    }

    /// `ref`, `out`, `in`, and the address of a variable.
    fn variable(&mut self, interp: &mut Interpreter, r: &ByRef, form: Option<&Form>, goes: bool, comes: bool) -> ExecResult<Slot> {
        match form {
            None | Some(Form::Same { .. }) => {}
            Some(Form::Handle(t)) => {
                let was = match interp.load_indirect_public(r.clone())? {
                    Value::Obj(h) if goes && !h.is_null() => {
                        add_reference(interp, h)?;
                        self.after.push(After::Held(h));
                        raw_handle(interp, h)?
                    }
                    _ => 0,
                };
                let at = self.lent.copy(interp, &was.to_le_bytes())?;
                if comes {
                    let object = interp.empty_handle(*t)?;
                    interp.hold(Value::Obj(object));
                    self.after.push(After::Handed { place: r.clone(), at, object, was });
                }
                return Ok(Slot::Int(at as u64));
            }
            Some(form) => {
                // What is in it is the callee's to free and replace.
                let mut bytes = vec![0u8; form.size()];
                if goes {
                    let now = interp.load_indirect_public(r.clone())?;
                    interp.encode_native(form, &now, &mut bytes, &mut Lent::for_good())?;
                }
                let at = self.lent.copy(interp, &bytes)?;
                if comes {
                    self.after.push(After::Variable { place: r.clone(), at, form: form.clone() });
                } else {
                    // SAFETY: nobody else knows of it.
                    self.after.push(After::Variable { place: ByRef::Boxed { object: Handle::NULL }, at, form: form.clone() });
                }
                return Ok(Slot::Int(at as u64));
            }
        }
        if let Some(p) = interp.as_raw_pointer(&Value::Ref(r.clone())) {
            return Ok(Slot::Int(address_of(interp, p)? as u64));
        }
        // All of the variable: a pointer to its first field is one to it.
        let at = match interp.place_size(r) {
            Some(size) => {
                let sent = interp.place_bytes(r, size)?;
                let at = self.lent.copy(interp, &sent)?;
                self.after.push(After::Bytes { place: r.clone(), at, sent });
                at
            }
            None => {
                let now = interp.load_indirect_public(r.clone())?;
                let sent = match interp.in_an_integer(now) {
                    Value::Null => 0,
                    v => v.as_i64().ok_or_else(|| refused("a reference to this variable"))?,
                };
                let at = self.lent.copy(interp, &sent.to_le_bytes())?;
                self.after.push(After::Number { place: r.clone(), at, sent });
                at
            }
        };
        Ok(Slot::Int(at as u64))
    }

    /// Puts back what the callee wrote. The first thing that goes wrong is
    /// told; what holds something is let go of in any case.
    fn finish(self, interp: &mut Interpreter, called: bool) -> ExecResult<()> {
        let mut outcome = Ok(());
        for after in self.after {
            let done = Self::put_back(interp, after, called);
            if outcome.is_ok() {
                outcome = done;
            }
        }
        outcome
    }

    fn put_back(interp: &mut Interpreter, after: After, called: bool) -> ExecResult<()> {
        // SAFETY: every address here is one of ours, held in `lent`, or one
        // that a declaration says the callee put there.
        let word = |at| unsafe { core::ptr::read_volatile(at as *const i64) };
        match after {
            After::Held(h) => return release_reference(interp, h),
            After::Custom { marshaler, native, back } => {
                if let (Some(_), true) = (back, called) {
                    call_on(interp, marshaler, "MarshalNativeToManaged", vec![Value::NativeInt(native)])?;
                }
                call_on(interp, marshaler, "CleanUpNativeData", vec![Value::NativeInt(native)])?;
            }
            After::Variable { place, at, form } => {
                let bytes = unsafe { bytes_at(at, form.size()) };
                let made = match called && !matches!(place, ByRef::Boxed { object } if object.is_null()) {
                    true => unsafe { interp.decode_native(&form, &bytes) }.map(Some),
                    false => Ok(None),
                };
                interp.free_native(&form, &bytes);
                if let Some(made) = made? {
                    interp.store_indirect_public(place, made)?;
                }
            }
            _ if !called => {}
            After::Bytes { place, at, sent } => {
                let now = unsafe { bytes_at(at, sent.len()) };
                if now != sent {
                    interp.set_place_bytes(&place, &now)?;
                }
            }
            After::Number { place, at, sent } => {
                let now = word(at);
                if now != sent {
                    interp.store_indirect_public(place, Value::NativeInt(now))?;
                }
            }
            After::Elements { array, at, form, count } => {
                let bytes = unsafe { bytes_at(at, count * form.size()) };
                unsafe { interp.decode_elements(&form, &bytes, array, count) }?;
            }
            After::Object { object, at, shape } => {
                let bytes = unsafe { bytes_at(at, shape.size) };
                unsafe { interp.decode_object(&shape, &bytes, object) }?;
            }
            After::Text { builder, at, units, wide } => {
                // Within the buffer, should the null be missing.
                let bytes = unsafe { bytes_at(at, units << wide as usize) };
                let text: Vec<u16> = match wide {
                    true => bytes.chunks_exact(2).map(|u| u16::from_le_bytes([u[0], u[1]])).take_while(|u| *u != 0).collect(),
                    false => String::from_utf8_lossy(bytes.split(|b| *b == 0).next().unwrap_or(&[])).encode_utf16().collect(),
                };
                let text = Value::Obj(interp.string_of(text));
                interp.with_roots(&[text.clone()], |i| {
                    call_on(i, builder, "Clear", Vec::new())?;
                    call_on(i, builder, "Append", vec![text.clone()])
                })?;
            }
            After::Handed { place, at, object, was } => {
                let now = word(at);
                if now != was {
                    interp.fill_handle(object, now)?;
                    interp.store_indirect_public(place, Value::Obj(object))?;
                }
            }
        }
        Ok(())
    }
}

/// Calls a member of an object by its name.
pub fn call_on(interp: &mut Interpreter, object: Handle, name: &str, args: Vec<Value>) -> ExecResult<Option<Value>> {
    let of = interp.type_of(object).ok_or_else(ExecutionError::null_reference)?;
    let registry = &interp.loader.registry;
    let wants = |m: &rustclr_core::MethodInfo| {
        m.name == name && m.signature.has_this && m.signature.params.len() == args.len() && (name != "Append" || matches!(m.signature.params[0].unwrap_modifiers(), TypeSig::String))
    };
    let found = registry.base_chain(of).find_map(|t| {
        // `ICustomMarshaler.CleanUpNativeData`, when it is explicit.
        let methods = &registry.ty(t).methods;
        let exact = methods.iter().copied().find(|m| wants(registry.method(*m)));
        exact.or_else(|| methods.iter().copied().find(|m| registry.method(*m).name.rsplit('.').next() == Some(name)))
    });
    let mut all = Vec::with_capacity(args.len() + 1);
    all.push(Value::Obj(object));
    all.extend(args);
    match found {
        Some(m) => interp.invoke(m, all),
        None => {
            // One of the class library's own.
            let key = format!("{}::{name}", registry.ty(of).full_name());
            let key = match name {
                "Append" => format!("{key}(string)"),
                _ => format!("{key}()"),
            };
            let f = interp.native(&key).ok_or_else(|| ExecutionError::MissingImplementation(key))?;
            f(interp, &all)
        }
    }
}

/// `GetInstance(cookie)` of a custom marshaler's class.
fn marshaler(interp: &mut Interpreter, class: TypeId, cookie: &str) -> ExecResult<Handle> {
    let registry = &interp.loader.registry;
    let get = registry.ty(class).methods.iter().copied().find(|m| {
        let m = registry.method(*m);
        m.name == "GetInstance" && !m.signature.has_this && m.signature.params.len() == 1
    });
    let get = get.ok_or_else(|| ExecutionError::exception(ClrExceptionKind::Argument, format!("Custom marshaler '{}' does not implement a static GetInstance method that takes a single string parameter and returns an ICustomMarshaler.", registry.ty(class).full_name())))?;
    let cookie = Value::Obj(interp.alloc_string(cookie));
    match interp.invoke(get, vec![cookie])?.and_then(|v| v.as_handle()).filter(|h| !h.is_null()) {
        Some(h) => {
            interp.hold(Value::Obj(h));
            Ok(h)
        }
        None => Err(ExecutionError::null_reference()),
    }
}

/// The number in a `SafeHandle` or a `CriticalHandle`.
fn raw_handle(interp: &mut Interpreter, h: Handle) -> ExecResult<i64> {
    let mut bytes = [0; 8];
    let of = interp.type_of(h).ok_or_else(ExecutionError::null_reference)?;
    interp.encode_native(&Form::Handle(of), &Value::Obj(h), &mut bytes, &mut Lent::default())?;
    Ok(i64::from_le_bytes(bytes))
}

/// The slot of `SafeHandle._state`: the uses count by four, one of them the
/// handle's own; the lowest bit says that it is closed.
fn state_slot(interp: &mut Interpreter, h: Handle) -> Option<usize> {
    let of = interp.type_of(h)?;
    let registry = &interp.loader.registry;
    interp.instance_fields(of).into_iter().position(|f| {
        let field = registry.field(f);
        field.name == "_state" && registry.ty(field.declaring_type).full_name() == "System.Runtime.InteropServices.SafeHandle"
    })
}

fn change_state(interp: &Interpreter, h: Handle, slot: usize, change: impl FnOnce(i32) -> Option<i32>) -> bool {
    let changed = interp.heap.with_mut::<ClrObject, _>(h, |o| {
        let state = o.fields.get(slot).and_then(|v| v.as_i32())?;
        o.fields[slot] = Value::I32(change(state)?);
        Some(())
    });
    changed.flatten().is_some()
}

/// `DangerousAddRef`: until the call is back the handle stays open, whoever
/// disposes of it meanwhile.
fn add_reference(interp: &mut Interpreter, h: Handle) -> ExecResult<()> {
    let Some(slot) = state_slot(interp, h) else { return Ok(()) };
    match change_state(interp, h, slot, |s| (s & 1 == 0).then_some(s + 4)) {
        true => Ok(()),
        // Which throws, and says it as .NET does.
        false => call_on(interp, h, "ThrowClosed", Vec::new()).map(drop),
    }
}

fn release_reference(interp: &mut Interpreter, h: Handle) -> ExecResult<()> {
    let Some(slot) = state_slot(interp, h) else { return Ok(()) };
    // The last one releases the handle, which is the class's to do.
    if !change_state(interp, h, slot, |s| (s >> 2 > 1).then_some(s - 4)) {
        call_on(interp, h, "DangerousRelease", Vec::new())?;
    }
    Ok(())
}

/// Calls `target` with what `args` become by `plan`.
///
/// # Safety
///
/// `target` has to be a function that is what the plan says.
pub unsafe fn call(interp: &mut Interpreter, platform: &Platform, plan: &Plan, target: usize, args: &[Value], keep_error: bool) -> ExecResult<Option<Value>> {
    let mark = interp.kept();
    let mut passing = Passing::default();
    let outcome = unsafe { call_with(interp, platform, plan, target, args, keep_error, &mut passing) };
    let finished = passing.finish(interp, outcome.is_ok());
    interp.release(mark);
    let result = outcome?;
    finished?;
    Ok(result)
}

unsafe fn call_with(interp: &mut Interpreter, platform: &Platform, plan: &Plan, target: usize, args: &[Value], keep_error: bool, passing: &mut Passing) -> ExecResult<Option<Value>> {
    let mut slots = Vec::with_capacity(args.len());
    for (arg, value) in plan.args.iter().zip(args) {
        slots.push(passing.slot(interp, arg, value)?);
    }
    // Before the call, so that what comes back cannot be lost.
    let empty = match &plan.result.way {
        Way::Value(Form::Handle(t)) => {
            let h = interp.empty_handle(*t)?;
            interp.hold(Value::Obj(h));
            Some(h)
        }
        _ => None,
    };
    let size = match &plan.result.way {
        Way::Value(form) => form.size(),
        _ => 8,
    };
    let mut out = vec![0u64; size.div_ceil(8).max(1)];
    let elsewhere = matches!(plan.result.shape, Shape::Memory { .. } | Shape::Pointer { .. });
    let result_at = elsewhere.then_some(out.as_mut_ptr() as u64);

    let mut on_stack = Vec::new();
    let mut call = Call::with(target, result_at, &slots, &mut on_stack);
    unsafe { crate::call_out(interp, platform, &mut call, keep_error) }?;

    for (part, place) in HERE.result(&plan.result.shape) {
        set_piece(&mut out, part.at, part.size, match place {
            crate::abi::Place::Float(n) => call.float_results[n],
            crate::abi::Place::Int(n) => call.int_results[n],
            crate::abi::Place::Stack(_) => 0,
        });
    }
    // SAFETY: `out` is ours, and so many bytes long.
    let bytes = unsafe { bytes_at(out.as_ptr() as i64, size) };
    let first = i64::from_le_bytes(core::array::from_fn(|n| bytes.get(n).copied().unwrap_or(0)));
    match &plan.result.way {
        Way::Nothing if plan.checked && (call.int_results[0] as i32) < 0 => {
            let code = call.int_results[0] as u32;
            Err(ExecutionError::exception(ClrExceptionKind::Managed("System.Runtime.InteropServices.COMException".into()), format!("Exception from HRESULT: 0x{code:08X}")))
        }
        Way::Nothing => Ok(None),
        Way::Value(Form::Handle(_)) => {
            let h = empty.unwrap_or(Handle::NULL);
            interp.fill_handle(h, first)?;
            Ok(Some(Value::Obj(h)))
        }
        Way::Value(form) => {
            // SAFETY: the declaration says what comes back.
            let made = unsafe { interp.decode_native(form, &bytes) };
            if matches!(form, Form::Text { .. } | Form::Object(_)) {
                interp.free_native(form, &bytes);
            }
            made.map(Some)
        }
        Way::Custom { class, cookie } => {
            if first == 0 {
                return Ok(Some(Value::Null));
            }
            let marshaler = marshaler(interp, *class, cookie)?;
            let made = call_on(interp, marshaler, "MarshalNativeToManaged", vec![Value::NativeInt(first)])?.unwrap_or(Value::Null);
            interp.hold(made.clone());
            call_on(interp, marshaler, "CleanUpNativeData", vec![Value::NativeInt(first)])?;
            Ok(Some(made))
        }
        _ => Err(refused("what this function returns")),
    }
}

/// What native code gave a function of ours, as `arg` says. `bits` are the
/// words it came in.
///
/// # Safety
///
/// It has to be that.
pub unsafe fn received(interp: &mut Interpreter, plan: &Plan, n: usize, words: &[Vec<u64>]) -> ExecResult<(Value, Option<Handle>)> {
    let arg = &plan.args[n];
    let first = words[n].first().copied().unwrap_or(0) as i64;
    // A variable for what is behind an address.
    let cell = |interp: &mut Interpreter, v: Value| {
        let cell = interp.alloc_value_array(1);
        interp.heap.with_mut::<ClrArray, _>(cell, |a| a.storage.set(0, &v));
        interp.hold(Value::Obj(cell));
        (Value::Ref(ByRef::ArrayElement { array: cell, index: 0 }), Some(cell))
    };
    Ok(match &arg.way {
        Way::Value(form) => {
            let bytes = unsafe { bytes_at(words[n].as_ptr() as i64, form.size()) };
            (unsafe { interp.decode_native(form, &bytes) }?, None)
        }
        Way::Variable(Form::Same { .. }) | Way::Any | Way::Nothing => (interp.pointer_from(first).map_or(Value::NativeInt(first), Value::Ptr), None),
        Way::Variable(_) if first == 0 => (Value::Null, None),
        Way::Variable(form) => {
            let now = match arg.goes {
                true => unsafe { interp.decode_native(form, &bytes_at(first, form.size())) }?,
                false => Value::Null,
            };
            cell(interp, now)
        }
        Way::Array { .. } if first == 0 => (Value::Null, None),
        Way::Array { element, form, count, counted_by } => {
            let by = counted_by.and_then(|n| words.get(n)).and_then(|w| w.first()).map_or(0, |w| *w as u32 as usize);
            let count = count + by;
            let array = interp.alloc_array(*element, count);
            interp.hold(Value::Obj(array));
            unsafe { interp.decode_elements(form, &bytes_at(first, count * form.size()), array, count) }?;
            (Value::Obj(array), None)
        }
        Way::Custom { class, cookie } => match first {
            0 => (Value::Null, None),
            n => {
                let marshaler = marshaler(interp, *class, cookie)?;
                (call_on(interp, marshaler, "MarshalNativeToManaged", vec![Value::NativeInt(n)])?.unwrap_or(Value::Null), None)
            }
        },
        Way::Builder { .. } | Way::HandleRef => return Err(refused("a parameter of this type from native code")),
    })
}

/// Writes what a function of ours left in its variables.
///
/// # Safety
///
/// As [`received`].
pub unsafe fn left(interp: &mut Interpreter, arg: &Arg, first: i64, given: &Value, cell: Option<Handle>) -> ExecResult<()> {
    if !arg.comes || first == 0 {
        return Ok(());
    }
    let mut lent = Lent::for_good();
    match (&arg.way, cell, given) {
        (Way::Variable(form), Some(cell), _) => {
            let now = interp.heap.with::<ClrArray, _>(cell, |a| a.storage.get(0)).flatten().unwrap_or(Value::Null);
            let mut bytes = vec![0u8; form.size()];
            interp.encode_native(form, &now, &mut bytes, &mut lent)?;
            unsafe { put_bytes(first, &bytes) };
        }
        (Way::Array { form, .. }, _, Value::Obj(array)) => {
            let count = interp.heap.with::<ClrArray, _>(*array, |a| a.len()).unwrap_or(0);
            let mut bytes = vec![0u8; count * form.size()];
            interp.encode_elements(form, *array, count, &mut bytes, &mut lent)?;
            unsafe { put_bytes(first, &bytes) };
        }
        _ => {}
    }
    Ok(())
}

/// What a function of ours returns, as words.
pub fn returned(interp: &mut Interpreter, arg: &Arg, value: &Value) -> ExecResult<Vec<u64>> {
    let Way::Value(form) = &arg.way else {
        return match &arg.way {
            Way::Nothing => Ok(vec![0]),
            Way::Custom { class, cookie } if !value.is_null() => {
                let marshaler = marshaler(interp, *class, cookie)?;
                let made = call_on(interp, marshaler, "MarshalManagedToNative", vec![value.clone()])?.unwrap_or(Value::Null);
                Ok(vec![interp.in_an_integer(made).as_i64().unwrap_or(0) as u64])
            }
            _ => Ok(vec![value.as_i64().unwrap_or(0) as u64]),
        };
    };
    let mut bytes = vec![0u8; form.size()];
    interp.encode_native(form, value, &mut bytes, &mut Lent::for_good())?;
    let mut words = vec![0u64; bytes.len().div_ceil(8).max(1)];
    for (n, b) in bytes.iter().enumerate() {
        words[n / 8] |= (*b as u64) << (8 * (n % 8));
    }
    // A number narrower than its register fills it.
    if let (Form::Same { size, .. }, Shape::Int, Some(n)) = (form, &arg.shape, value.as_i64()) {
        if *size < 8 {
            words[0] = n as u64;
        }
    }
    Ok(words)
}

/// `Marshal.AllocHGlobal` and the like.
pub fn allocated(at: i64) -> ExecResult<i64> {
    if at == 0 { Err(out_of_memory()) } else { Ok(at) }
}

/// The text at an address, for messages.
///
/// # Safety
///
/// There has to be some.
pub unsafe fn text(at: i64) -> String {
    String::from_utf16_lossy(&unsafe { text_at(at, false) })
}

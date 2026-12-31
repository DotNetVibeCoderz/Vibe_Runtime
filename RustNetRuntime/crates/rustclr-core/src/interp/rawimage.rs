//! Byte images of unmanaged values.
//!
//! Raw memory here is a byte buffer (`localloc`, `Marshal.AllocHGlobal`), and
//! a value stored through a pointer into one has to become bytes: a `Point`
//! written into `stackalloc Point[4]`, a struct serialized with
//! `Unsafe.WriteUnaligned`. The layout is the CLR's: fields in order, each at
//! a multiple of its size, `Pack`, `Size` and `[FieldOffset]` obeyed. It is
//! the one `sizeof` reports, and the one a file header read through a pointer
//! has.

use super::*;
use crate::value::{RawPtr, StructRef, StructValue};

/// Whether a variable declared so holds a pointer or a reference, which has no
/// bytes here.
fn is_pointer(sig: &crate::metadata::TypeSig) -> bool {
    use crate::metadata::TypeSig as T;
    matches!(sig.unwrap_modifiers(), T::Ptr(_) | T::ByRef(_) | T::FnPtr(_))
}

/// How the bytes of a type the runtime implements itself are made and read:
/// a `DateTime`, whose value here is not the CLR's bits. Registered by RustBCL.
#[derive(Clone, Copy)]
pub struct NativeImage {
    pub size: usize,
    pub align: usize,
    /// Fills `size` zeroed bytes.
    pub encode: fn(&Interpreter, &Value, &mut [u8]),
    pub decode: fn(&mut Interpreter, &[u8]) -> Value,
}

/// Where the parts of a struct are in its byte image.
pub(crate) struct Layout {
    size: usize,
    align: usize,
    /// The place and the type of each instance field, in slot order.
    fields: Vec<(usize, TypeId)>,
    /// Fields share bytes, so writing one changes others.
    union: bool,
    native: Option<NativeImage>,
}

/// See [`Interpreter::overlaps_of`].
pub(crate) struct Overlaps {
    /// Where each slot's field is, with its type and size unless it holds a
    /// reference.
    places: Vec<(usize, Option<(TypeId, usize)>)>,
    /// The slots each shares bytes with.
    touching: Vec<Vec<usize>>,
}

impl Layout {
    pub(super) fn size(&self) -> usize {
        self.size
    }

    pub(super) fn align(&self) -> usize {
        self.align
    }

    /// `None` for what the runtime writes its own way.
    pub(super) fn fields(&self) -> Option<&[(usize, TypeId)]> {
        self.native.is_none().then_some(&self.fields)
    }

    fn plain(size: usize, align: usize) -> Self {
        Layout { size, align, fields: Vec::new(), union: false, native: None }
    }
}

fn outside() -> ExecutionError {
    ExecutionError::Unsupported("a pointer that leaves the variable it was made from".into())
}

impl Interpreter {
    /// A field's type, resolved from its signature when the loader has not
    /// done so yet.
    fn image_field_type(&self, f: FieldId) -> Option<TypeId> {
        let info = self.loader.registry.field(f);
        if is_pointer(&info.signature) {
            return Some(self.loader.primitive_type(Primitive::IntPtr));
        }
        if info.field_type.is_valid() {
            return Some(info.field_type);
        }
        let owner = self.loader.registry.ty(info.declaring_type).assembly;
        let a = self.loader.assembly_opt(owner)?;
        self.loader.resolve_type_sig(a, info.signature.unwrap_modifiers())
    }

    /// The primitive an enum or primitive type is stored as.
    pub fn image_primitive(&self, t: TypeId) -> Option<Primitive> {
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

    /// The type of an element, if `t` is a buffer inside a struct.
    pub fn inline_element(&self, t: TypeId) -> Option<TypeId> {
        let ty = self.loader.registry.ty(t);
        ty.inline_length?;
        if let Some((unit, _)) = ty.opaque() {
            return Some(self.loader.primitive_type(unit));
        }
        let f = *ty.instance_fields.first()?;
        match self.loader.registry.field(f).signature.unwrap_modifiers() {
            crate::metadata::TypeSig::Var(n) => ty.generic_args.get(*n as usize).copied(),
            _ => self.image_field_type(f),
        }
    }

    /// Where a reference to an element of a buffer inside a struct points: the
    /// buffer's type, that of an element, and the size of one in bytes.
    pub fn inline_place(&mut self, r: &ByRef) -> Option<(TypeId, TypeId, usize)> {
        let ByRef::StructField { base, .. } = r else { return None };
        let Ok(Value::Struct(s)) = self.load_indirect((**base).clone()) else { return None };
        let of = self.inline_element(s.type_id)?;
        Some((s.type_id, of, self.image_size(of).unwrap_or(0)))
    }

    /// `r` for code that takes what it refers to for `of`s: byte by byte when
    /// they are of another size than the variable.
    pub fn seen_as(&mut self, r: ByRef, of: TypeId) -> ByRef {
        let own = self.place_type(&r).and_then(|t| self.image_size(t));
        match (own, self.image_size(of)) {
            (Some(x), Some(y)) if x != y => self.as_bytes(r),
            _ => r,
        }
    }

    /// The type of the variable `r` refers to.
    fn place_type(&mut self, r: &ByRef) -> Option<TypeId> {
        match r {
            ByRef::Local { frame, index } | ByRef::Arg { frame, index } => {
                let current = self.frame_ref().id == *frame;
                let f = self.frames.iter().rev().find(|f| f.id == *frame)?;
                let (method, assembly) = (self.loader.registry.method(f.method), f.assembly);
                let at = *index as usize;
                let sig = match (r, &method.kind) {
                    (ByRef::Local { .. }, MethodKind::Il(body)) => body.locals.get(at)?,
                    (ByRef::Arg { .. }, _) => method.signature.params.get(at.checked_sub(method.signature.has_this as usize)?)?,
                    _ => return None,
                };
                let sig = sig.unwrap_modifiers().clone();
                if is_pointer(&sig) {
                    return None;
                }
                if current {
                    return self.frame_type_of_sig(&sig);
                }
                match &sig {
                    crate::metadata::TypeSig::MVar(n) => method.generic_args.get(*n as usize).copied(),
                    sig => self.loader.resolve_type_sig(self.loader.assembly(assembly), sig),
                }
            }
            ByRef::Field { object, slot } => {
                let t = self.type_of(*object)?;
                if t == self.loader.core().object {
                    // The cell a struct is in while its constructor or one of
                    // its methods runs: what it holds says what it is.
                    return match self.load_indirect(r.clone()) {
                        Ok(Value::Struct(s)) => Some(s.type_id),
                        _ => None,
                    };
                }
                self.field_type_at(t, *slot)
            }
            ByRef::Static { slot, .. } => {
                let f = FieldId(*slot);
                self.image_field_type(f).filter(|_| !is_pointer(&self.loader.registry.field(f).signature))
            }
            ByRef::ArrayElement { array, .. } => self.heap.with::<ClrArray, _>(*array, |a| a.element_type),
            ByRef::Boxed { object } => self.type_of(*object),
            ByRef::StructField { base, slot } => {
                let Ok(Value::Struct(s)) = self.load_indirect((**base).clone()) else { return None };
                match self.inline_element(s.type_id) {
                    Some(element) => Some(element),
                    None => self.field_type_at(s.type_id, *slot),
                }
            }
            ByRef::Bytes { .. } => None,
        }
    }

    /// The bytes of the variable `r` refers to, from there to its end.
    pub fn place_size(&mut self, r: &ByRef) -> Option<usize> {
        if let ByRef::Bytes { base, offset } = r {
            return self.place_size(base)?.checked_sub(usize::try_from(*offset).ok()?);
        }
        self.place_type(r).and_then(|t| self.image_size(t))
    }

    /// The type a signature of `assembly` names.
    pub fn resolve_sig_in(&self, assembly: AssemblyId, sig: &crate::metadata::TypeSig) -> Option<TypeId> {
        self.loader.resolve_type_sig(self.loader.assembly_opt(assembly)?, sig)
    }

    /// Whether some field of a struct is a floating-point number: those are
    /// passed in registers of their own.
    pub fn holds_floats(&self, t: TypeId) -> bool {
        match self.image_primitive(t) {
            Some(p) => matches!(p, Primitive::Single | Primitive::Double),
            None => self.layout_of(t).is_none_or(|l| l.native.is_some() || l.fields.iter().any(|(_, f)| self.holds_floats(*f))),
        }
    }

    /// Whether the variable `r` refers to has a byte image.
    pub(super) fn has_image(&mut self, r: &ByRef) -> bool {
        self.place_type(r).is_some_and(|t| self.image_size(t).is_some())
    }

    fn field_type_at(&self, t: TypeId, slot: u32) -> Option<TypeId> {
        let f = *self.instance_fields(t).get(slot as usize)?;
        if is_pointer(&self.loader.registry.field(f).signature) {
            return None;
        }
        self.slot_type(t, slot as usize, f)
    }

    /// The type of field `f`, the `slot`th of a `t`, which may be one of the
    /// type arguments of `t`.
    pub(super) fn slot_type(&self, t: TypeId, slot: usize, f: FieldId) -> Option<TypeId> {
        let ty = self.loader.registry.ty(t);
        let info = self.loader.registry.field(f);
        if !ty.generic_args.is_empty() {
            if ty.assembly == AssemblyId(0) && ty.namespace == "System" {
                // A tuple's elements and what a nullable holds are declared as
                // objects in the runtime's own types.
                if ty.name.starts_with("ValueTuple`") {
                    return ty.generic_args.get(slot).copied();
                }
                if ty.name == "Nullable`1" {
                    return if slot == 0 { Some(self.loader.primitive_type(Primitive::Boolean)) } else { ty.generic_args.first().copied() };
                }
            }
            if let Some(found) = self.closed_type(self.loader.registry.ty(info.declaring_type).assembly, &info.signature, &ty.generic_args) {
                return Some(found);
            }
        }
        if matches!(info.signature.unwrap_modifiers(), crate::metadata::TypeSig::Var(_)) {
            return None;
        }
        self.image_field_type(f)
    }

    /// The type `sig` names with these type arguments, if there is one yet.
    /// `None` too for one that does not mention them.
    fn closed_type(&self, assembly: AssemblyId, sig: &crate::metadata::TypeSig, of: &[TypeId]) -> Option<TypeId> {
        use crate::metadata::TypeSig as T;
        match sig.unwrap_modifiers() {
            T::Var(n) => of.get(*n as usize).copied(),
            T::GenericInst { definition, args, .. } => {
                let at = self.loader.assembly_opt(assembly)?;
                let open = self.loader.resolve_type_token(at, *definition)?;
                let args: Option<Vec<TypeId>> =
                    args.iter().map(|a| self.closed_type(assembly, a, of).or_else(|| self.loader.resolve_type_sig(at, a))).collect();
                self.loader.existing_construction(open, &args?)
            }
            _ => None,
        }
    }

    /// `r` told as bytes of the whole variable it is in: a struct, the first
    /// element of an array.
    pub fn as_bytes(&mut self, r: ByRef) -> ByRef {
        let (base, offset) = match r {
            ByRef::Bytes { .. } => return r,
            ByRef::StructField { ref base, slot } => match self.slot_offset(base, slot) {
                Some(at) => {
                    let ByRef::Bytes { base, offset } = self.as_bytes((**base).clone()) else { return r };
                    return ByRef::Bytes { base, offset: offset + at as i32 };
                }
                None => (r, 0),
            },
            ByRef::ArrayElement { array, index } => match self.place_type(&r).and_then(|t| self.image_size(t)) {
                Some(size) => (ByRef::ArrayElement { array, index: 0 }, index as usize * size),
                None => (r, 0),
            },
            r => (r, 0),
        };
        ByRef::Bytes { base: Box::new(base), offset: offset as i32 }
    }

    /// How many bytes into the struct `base` refers to its slot `slot` is, if
    /// the struct has a byte image.
    fn slot_offset(&mut self, base: &ByRef, slot: u32) -> Option<usize> {
        let Ok(Value::Struct(s)) = self.load_indirect(base.clone()) else { return None };
        self.image_size(s.type_id)?;
        if let Some(of) = self.inline_element(s.type_id) {
            return Some(slot as usize * self.image_size(of)?);
        }
        self.layout_of(s.type_id)?.fields.get(slot as usize).map(|f| f.0)
    }

    /// `r` moved on by `bytes`.
    pub fn moved(&mut self, r: &ByRef, bytes: i64) -> ByRef {
        if bytes == 0 {
            return r.clone();
        }
        if let ByRef::StructField { base, slot } = r {
            if let Some((_, _, size)) = self.inline_place(r).filter(|p| p.2 > 0) {
                let to = *slot as i64 + bytes / size as i64;
                if bytes % size as i64 == 0 && to >= 0 {
                    return ByRef::StructField { base: base.clone(), slot: to as u32 };
                }
            }
        }
        match self.as_bytes(r.clone()) {
            ByRef::Bytes { base, offset } => ByRef::Bytes { base, offset: (offset as i64 + bytes) as i32 },
            r => r,
        }
    }

    /// How many bytes `a` is after `b`, when they are parts of one variable.
    pub fn bytes_between(&mut self, a: &ByRef, b: &ByRef) -> Option<i64> {
        match (self.as_bytes(a.clone()), self.as_bytes(b.clone())) {
            (ByRef::Bytes { base: x, offset: m }, ByRef::Bytes { base: y, offset: n }) if x == y => Some(m as i64 - n as i64),
            _ => None,
        }
    }

    /// The variable of type `t` that `offset` bytes from `base` is, if it is
    /// exactly one.
    fn exact_place(&mut self, base: &ByRef, offset: i32, t: TypeId) -> Option<ByRef> {
        let mut at = usize::try_from(offset).ok()?;
        let mut r = base.clone();
        if let ByRef::ArrayElement { array, index } = &r {
            if at > 0 {
                let size = self.place_type(&r).and_then(|t| self.image_size(t)).filter(|n| *n > 0)?;
                r = ByRef::ArrayElement { array: *array, index: index + (at / size) as u32 };
                at %= size;
            }
        }
        loop {
            let of = self.place_type(&r)?;
            let definition = |t: TypeId| self.loader.registry.ty(t).generic_definition.unwrap_or(t);
            if at == 0 && (of == t || definition(of) == definition(t)) {
                return Some(r);
            }
            // The slot of a struct it lies in.
            if self.image_primitive(of).is_some() || !matches!(self.load_indirect(r.clone()), Ok(Value::Struct(_))) {
                return None;
            }
            let slot = match self.inline_element(of) {
                Some(element) => {
                    let size = self.image_size(element).filter(|n| *n > 0)?;
                    let slot = at / size;
                    at %= size;
                    slot
                }
                None => {
                    // A field of a union is not a place of its own: the ones
                    // it shares bytes with have to follow.
                    let layout = self.layout_of(of).filter(|l| !l.union)?;
                    let slot = layout.fields.iter().position(|(from, t)| at >= *from && self.image_size(*t).is_some_and(|n| at < from + n))?;
                    self.field_type_at(of, slot as u32)?;
                    at -= layout.fields[slot].0;
                    slot
                }
            };
            r = ByRef::StructField { base: Box::new(r), slot: slot as u32 };
        }
    }

    /// The elements the `count` bytes at `offset` from `base` lie in: the
    /// first, how many, the type of one, and where in the first they begin.
    fn covered(&mut self, base: &ByRef, offset: i32, count: usize) -> ExecResult<(ByRef, usize, TypeId, usize)> {
        let unknown = || ExecutionError::Unsupported("a pointer to a variable whose byte layout is unknown".into());
        let of = self.place_type(base).ok_or_else(unknown)?;
        let size = self.image_size(of).filter(|n| *n > 0).ok_or_else(unknown)?;
        let at = usize::try_from(offset).map_err(|_| outside())?;
        let (first, held) = match base {
            ByRef::ArrayElement { array, index } => {
                let held = self.heap.with::<ClrArray, _>(*array, |a| a.len()).unwrap_or(0);
                (ByRef::ArrayElement { array: *array, index: index + (at / size) as u32 }, held.saturating_sub(*index as usize))
            }
            _ => (base.clone(), 1),
        };
        let elements = (at % size + count).div_ceil(size);
        if at / size + elements > held {
            return Err(outside());
        }
        Ok((first, elements, of, at % size))
    }

    /// The array whose memory is bytes already, and where in it that is.
    fn raw_array(&self, base: &ByRef, offset: i32) -> Option<(crate::gc::Handle, usize)> {
        let ByRef::ArrayElement { array, index } = base else { return None };
        let width = self.heap.with::<ClrArray, _>(*array, |a| a.storage.element_width()).flatten()?;
        Some((*array, usize::try_from(*index as i64 * width as i64 + offset as i64).ok()?))
    }

    fn following(first: &ByRef, n: usize) -> ByRef {
        match first {
            ByRef::ArrayElement { array, index } => ByRef::ArrayElement { array: *array, index: index + n as u32 },
            r => r.clone(),
        }
    }

    /// `count` bytes from `r` on.
    pub fn place_bytes(&mut self, r: &ByRef, count: usize) -> ExecResult<Vec<u8>> {
        let ByRef::Bytes { base, offset } = self.as_bytes(r.clone()) else { return Err(outside()) };
        if let Some((array, from)) = self.raw_array(&base, offset) {
            let mut bytes = vec![0; count];
            if self.heap.with::<ClrArray, _>(array, |a| a.storage.read_raw(from, &mut bytes)) == Some(true) {
                return Ok(bytes);
            }
        }
        let (first, elements, of, skip) = self.covered(&base, offset, count)?;
        let mut bytes = Vec::new();
        for n in 0..elements {
            let v = self.load_indirect(Self::following(&first, n))?;
            bytes.extend(self.bytes_of_values(of, &[v]).ok_or_else(outside)?);
        }
        Ok(bytes[skip..skip + count].to_vec())
    }

    /// Writes bytes from `r` on.
    pub fn set_place_bytes(&mut self, r: &ByRef, bytes: &[u8]) -> ExecResult<()> {
        let ByRef::Bytes { base, offset } = self.as_bytes(r.clone()) else { return Err(outside()) };
        if let Some((array, from)) = self.raw_array(&base, offset) {
            if self.heap.with_mut::<ClrArray, _>(array, |a| a.storage.write_raw(from, bytes)) == Some(true) {
                return Ok(());
            }
        }
        let (first, elements, of, skip) = self.covered(&base, offset, bytes.len())?;
        let size = self.image_size(of).unwrap_or(1);
        let mut done = 0;
        for n in 0..elements {
            let place = Self::following(&first, n);
            let from = if n == 0 { skip } else { 0 };
            let part = (size - from).min(bytes.len() - done);
            let mut whole = if part == size {
                Vec::new()
            } else {
                let v = self.load_indirect(place.clone())?;
                self.bytes_of_values(of, &[v]).ok_or_else(outside)?
            };
            if part == size {
                whole.extend_from_slice(&bytes[done..done + size]);
            } else {
                whole[from..from + part].copy_from_slice(&bytes[done..done + part]);
            }
            done += part;
            let v = self.values_of_bytes(of, &whole).and_then(|v| v.into_iter().next()).ok_or_else(outside)?;
            self.store_indirect(place, v)?;
        }
        Ok(())
    }

    /// Reads what `r` refers to as a `t`.
    pub fn load_as(&mut self, r: ByRef, t: TypeId) -> ExecResult<Value> {
        let ByRef::Bytes { base, offset } = &r else { return self.load_indirect(r) };
        if let Some(place) = self.exact_place(base, *offset, t) {
            return self.load_indirect(place);
        }
        let Some(size) = self.image_size(t) else { return self.load_indirect(r) };
        let bytes = self.place_bytes(&r, size)?;
        self.values_of_bytes(t, &bytes).and_then(|v| v.into_iter().next()).ok_or_else(outside)
    }

    /// Writes a `t` to what `r` refers to.
    pub fn store_as(&mut self, r: ByRef, t: TypeId, v: Value) -> ExecResult<()> {
        let ByRef::Bytes { base, offset } = &r else { return self.store_indirect(r, v) };
        if let Some(place) = self.exact_place(base, *offset, t) {
            return self.store_indirect(place, v);
        }
        match self.bytes_of_values(t, core::slice::from_ref(&v)) {
            Some(bytes) => self.set_place_bytes(&r, &bytes),
            None => self.store_indirect(r, v),
        }
    }

    /// `r` as a reference to a variable of type `t`, if it is one.
    pub(super) fn settled(&mut self, r: ByRef, t: TypeId) -> ByRef {
        let ByRef::Bytes { base, offset } = &r else { return r };
        self.exact_place(base, *offset, t).unwrap_or(r)
    }

    /// The size of `t`'s byte image, or None when a field's type is unknown
    /// or a reference (an open generic parameter, a managed struct).
    pub fn image_size(&self, t: TypeId) -> Option<usize> {
        if !t.is_valid() {
            return None;
        }
        match self.image_primitive(t) {
            Some(p) => Some(p.size()),
            None => self.layout_of(t).map(|l| l.size),
        }
    }

    /// Registers the bytes of a type implemented by the runtime.
    pub fn register_image(&mut self, name: &'static str, image: NativeImage) {
        self.native_images.push((name, image));
    }

    /// How a struct is laid out, worked out once.
    pub(crate) fn layout_of(&self, t: TypeId) -> Option<Arc<Layout>> {
        if let Some(known) = self.layouts.borrow().get(&t) {
            return Some(known.clone());
        }
        let layout = Arc::new(self.lay_out(t, 0)?);
        self.layouts.borrow_mut().insert(t, layout.clone());
        Some(layout)
    }

    fn lay_out(&self, t: TypeId, depth: u32) -> Option<Layout> {
        if depth > 16 || !t.is_valid() {
            return None;
        }
        if let Some(p) = self.image_primitive(t) {
            return Some(Layout::plain(p.size(), p.size()));
        }
        let ty = self.loader.registry.ty(t);
        if !ty.kind.is_value_like() {
            return None;
        }
        let own = ty.assembly == AssemblyId(0);
        if own && ty.instance_fields.is_empty() {
            let (_, native) = self.native_images.iter().find(|(name, _)| ty.full_name() == *name)?;
            return Some(Layout { native: Some(*native), ..Layout::plain(native.size, native.align) });
        }
        if let (Some(n), Some(of)) = (ty.inline_length, self.inline_element(t)) {
            let one = self.lay_out(of, depth + 1)?;
            let align = if ty.opaque().is_some() { 1 } else { one.align };
            return Some(Layout::plain(n as usize * one.size, align));
        }
        let pack = ty.packing_size.filter(|p| *p > 0).map_or(32, |p| p as usize);
        let fields = self.instance_fields(t);
        let mut parts = Vec::with_capacity(fields.len());
        for (slot, f) in fields.iter().enumerate() {
            let of = self.slot_type(t, slot, *f)?;
            let part = self.lay_out(of, depth + 1)?;
            parts.push((of, part.size, part.align.min(pack), self.image_primitive(of).is_some()));
        }
        // `LayoutKind.Auto`, which a tuple has too: the largest first, structs
        // after the rest.
        let auto = match own {
            true => ty.name.starts_with("ValueTuple`"),
            false => self.loader.assembly_opt(ty.assembly).and_then(|a| a.type_flags.get(&ty.token.row()).copied()).is_some_and(|flags| flags & 0x18 == 0),
        };
        let mut order: Vec<usize> = (0..parts.len()).collect();
        if auto {
            order.sort_by_key(|n| (!parts[*n].3, if parts[*n].3 { core::cmp::Reverse(parts[*n].1) } else { core::cmp::Reverse(0) }));
        }
        let mut places = vec![(0, TypeId::INVALID); parts.len()];
        let (mut end, mut align, mut taken) = (0usize, 1usize, Vec::new());
        for n in order {
            let (of, size, needs, _) = parts[n];
            let at = match self.loader.registry.field(fields[n]).offset {
                Some(at) => at as usize,
                None => end.next_multiple_of(needs),
            };
            places[n] = (at, of);
            taken.push((at, at + size));
            end = end.max(at + size);
            align = align.max(needs);
        }
        let union = taken.iter().enumerate().any(|(n, a)| taken[..n].iter().any(|b| a.0 < b.1 && b.0 < a.1));
        let size = match ty.explicit_size.filter(|n| *n > 0) {
            Some(size) => end.max(size as usize),
            None => end.next_multiple_of(align).max(1),
        };
        Some(Layout { size, align, fields: places, union, native: None })
    }

    /// The place and the type of a struct's field `slot` in its bytes.
    /// Where a field is in the byte image of its struct.
    pub fn field_place(&self, owner: TypeId, name: &str) -> Option<usize> {
        let layout = self.layout_of(owner)?;
        let slot = self.instance_fields(owner).iter().position(|f| self.loader.registry.field(*f).name == name)?;
        layout.fields.get(slot).map(|(at, _)| *at)
    }

    pub(super) fn member_at(&self, owner: TypeId, slot: usize) -> Option<(usize, TypeId)> {
        // The one field a buffer inside a struct declares is its first element.
        if let (0, Some(of)) = (slot, self.inline_element(owner)) {
            return Some((0, of));
        }
        self.layout_of(owner)?.fields.get(slot).copied()
    }

    /// The place `field` has in the union `place` refers to, as bytes of the
    /// whole; `None` when it is not one, or has no bytes.
    pub(super) fn union_member(&mut self, place: &ByRef, field: FieldId) -> Option<(ByRef, TypeId)> {
        let info = self.loader.registry.field(field);
        info.offset?;
        let owner = info.declaring_type;
        let slot = self.field_slot(owner, field)?;
        let (at, of) = *self.layout_of(owner).filter(|l| l.union)?.fields.get(slot)?;
        let ByRef::Bytes { base, offset } = self.as_bytes(place.clone()) else { return None };
        Some((ByRef::Bytes { base, offset: offset + at as i32 }, of))
    }

    /// The fields of `t` that share their place with others, where some hold
    /// references: such a struct has no bytes to keep, so each field has a
    /// slot of its own and [`Self::spread`] keeps those that overlap alike.
    pub(super) fn overlaps_of(&self, t: TypeId) -> Option<Arc<Overlaps>> {
        if let Some(known) = self.overlaps.borrow().get(&t) {
            return known.clone();
        }
        let fields = self.instance_fields(t);
        let at = |f: &FieldId| self.loader.registry.field(*f).offset;
        let found = (fields.iter().any(|f| at(f).is_some()) && self.layout_of(t).is_none()).then(|| {
            let places: Vec<(usize, Option<(TypeId, usize)>)> = fields
                .iter()
                .enumerate()
                .map(|(slot, f)| {
                    let of = self.slot_type(t, slot, *f).and_then(|of| self.image_size(of).map(|size| (of, size)));
                    (at(f).unwrap_or(0) as usize, of)
                })
                .collect();
            let touching: Vec<Vec<usize>> = (0..places.len())
                .map(|n| {
                    (0..places.len())
                        .filter(|m| *m != n)
                        .filter(|m| match (places[n], places[*m]) {
                            ((a, None), (b, None)) => a == b,
                            ((a, Some((_, x))), (b, Some((_, y)))) => a < b + y && b < a + x,
                            _ => false,
                        })
                        .collect()
                })
                .collect();
            Arc::new(Overlaps { places, touching })
        });
        let found = found.filter(|o| o.touching.iter().any(|t| !t.is_empty()));
        self.overlaps.borrow_mut().insert(t, found.clone());
        if found.is_some() {
            self.overlaps_seen.set(true);
        }
        found
    }

    /// Slot `slot` of a `t` was written: so were the others in its place.
    pub(super) fn spread(&mut self, t: TypeId, fields: &mut [Value], slot: usize) {
        let Some(overlaps) = self.overlaps_of(t) else { return };
        let (Some(touching), Some((from, of))) = (overlaps.touching.get(slot), overlaps.places.get(slot)) else { return };
        let count = fields.len();
        for other in touching.iter().copied().filter(|n| *n < count) {
            let (to, as_type) = overlaps.places[other];
            let (Some((of, _)), Some((as_type, _))) = (of, as_type) else {
                fields[other] = fields[slot].clone();
                continue;
            };
            let (Some(written), Some(mut bytes)) =
                (self.bytes_of_values(*of, &fields[slot..=slot]), self.bytes_of_values(as_type, &fields[other..=other]))
            else {
                continue;
            };
            for (n, b) in written.iter().enumerate() {
                if let Some(place) = (from + n).checked_sub(to).and_then(|n| bytes.get_mut(n)) {
                    *place = *b;
                }
            }
            if let Some(v) = self.values_of_bytes(as_type, &bytes).and_then(|v| v.into_iter().next()) {
                fields[other] = v;
            }
        }
    }

    /// The values of type `t` these bytes are.
    pub fn values_of_bytes(&mut self, t: TypeId, bytes: &[u8]) -> Option<Vec<Value>> {
        let mut at = 0;
        let mut found = Vec::new();
        while at < bytes.len() {
            found.push(self.decode_image(t, bytes, &mut at)?);
        }
        Some(found)
    }

    /// The bytes these values of type `t` are.
    pub fn bytes_of_values(&self, t: TypeId, values: &[Value]) -> Option<Vec<u8>> {
        let mut bytes = Vec::new();
        for v in values {
            self.encode_image(t, v, &mut bytes)?;
        }
        Some(bytes)
    }

    fn encode_image(&self, t: TypeId, v: &Value, out: &mut Vec<u8>) -> Option<()> {
        if let Some(p) = self.image_primitive(t) {
            let raw: u64 = match (p, v) {
                (Primitive::Single, _) => (v.as_f64().unwrap_or(0.0) as f32).to_bits() as u64,
                (Primitive::Double, _) => v.as_f64().unwrap_or(0.0).to_bits(),
                (_, Value::Struct(s)) => s.fields.first().and_then(|f| self.in_an_integer(f.clone()).as_i64()).unwrap_or(0) as u64,
                (_, Value::Ptr(_) | Value::FnPtr(..)) => self.in_an_integer(v.clone()).as_i64().unwrap_or(0) as u64,
                // The address of a variable: there is no number for it.
                (_, Value::Ref(_)) => return None,
                _ => v.as_i64().unwrap_or(0) as u64,
            };
            for b in 0..p.size() {
                out.push((raw >> (8 * b)) as u8);
            }
            return Some(());
        }
        let layout = self.layout_of(t)?;
        let start = out.len();
        if let (Value::Struct(s), Some(of)) = (v, self.inline_element(t)) {
            for element in &s.fields {
                self.encode_image(of, element, out)?;
            }
            out.resize(start + layout.size, 0);
            return Some(());
        }
        out.resize(start + layout.size, 0);
        if let Some(native) = layout.native {
            (native.encode)(self, v, &mut out[start..]);
            return Some(());
        }
        let Value::Struct(s) = v else { return Some(()) };
        let mut part = Vec::new();
        // What shares bytes says the same thing, but a number carries bits a
        // floating-point value does not keep: it goes last.
        for exact in [false, true] {
            for (n, (at, of)) in layout.fields.iter().enumerate() {
                let floating = matches!(self.image_primitive(*of), Some(Primitive::Single | Primitive::Double));
                if floating == exact {
                    continue;
                }
                part.clear();
                self.encode_image(*of, s.fields.get(n).unwrap_or(&Value::Null), &mut part)?;
                out.get_mut(start + at..start + at + part.len())?.copy_from_slice(&part);
            }
        }
        Some(())
    }

    fn decode_image(&mut self, t: TypeId, bytes: &[u8], at: &mut usize) -> Option<Value> {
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
        let layout = self.layout_of(t)?;
        let start = *at;
        *at = start + layout.size;
        let mut fields = Vec::new();
        if let Some(of) = self.inline_element(t) {
            let mut from = start;
            for _ in 0..self.loader.registry.ty(t).inline_length.unwrap_or(0) {
                fields.push(self.decode_image(of, bytes, &mut from)?);
            }
        } else if let Some(native) = layout.native {
            return Some((native.decode)(self, bytes.get(start..*at)?));
        } else {
            for (from, of) in &layout.fields {
                fields.push(self.decode_image(*of, bytes, &mut (start + from))?);
            }
        }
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
            .with_mut::<ClrArray, _>(p.buffer, |a| a.storage.write_raw(off, &bytes))
            .unwrap_or(false);
        if stored {
            Ok(())
        } else {
            Err(ExecutionError::Unsupported("a typed store through a pointer outside its buffer".into()))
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
            .with::<ClrArray, _>(p.buffer, |a| {
                let mut bytes = vec![0; size];
                a.storage.read_raw(off, &mut bytes).then_some(bytes)
            })
            .flatten()
            .ok_or_else(|| ExecutionError::Unsupported("a typed load through a pointer outside its buffer".into()))?;
        let mut at = 0;
        self.decode_image(t, &bytes, &mut at)
            .ok_or_else(|| ExecutionError::Unsupported("a raw pointer's bytes do not decode".into()))
    }
}

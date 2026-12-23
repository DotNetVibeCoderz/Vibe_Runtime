//! What compiled code can hold, and how a declared type maps onto it.
//!
//! Metadata spells types in tokens that only mean something inside one
//! assembly, and in more ways than compiled code tells apart: `string`, a
//! class, an interface and `List<int>` are all one handle to it, and an enum is
//! its underlying integer. [`Types::resolve`] reduces a signature to the few
//! shapes that matter, so every later pass asks one question of one spelling:
//!
//! | resolved signature | in a register or slot |
//! |---|---|
//! | an integer, `bool`, `char`, an enum | the value, an `int` sign-extended |
//! | `double` | its bit pattern |
//! | `Object` | a handle's bits, zero for null |
//! | `SzArray` | the address of a `{ data, length }` descriptor, zero for null |
//! | `ByRef` | a raw address: an array element, a local, a struct |
//! | `ValueType(Token(n))` | the address of the struct's words, layout `n` |
//!
//! Anything else resolves to [`OPAQUE`]: `float`, `Nullable<T>`, `Span<T>`, a
//! delegate's `ldftn`, a pointer into the heap. Compiled code cannot look
//! inside one. It stays a [`Value`] in the frame the interpreter lends the
//! method ([`crate::host`]), and whatever is done with it is done there.
//!
//! # Structs
//!
//! A struct is a run of 64-bit words, one per scalar field, and travels as the
//! address of those words -- on the evaluation stack, in an argument slot and
//! as `this` alike. Whoever produces a struct *value* puts it in words nobody
//! writes afterwards, so copying an address is as good as copying the value.

#[allow(unused_imports)]
use crate::prelude::*;
use rustclr_core::gc::Handle;
use rustclr_core::{AssemblyId, Loader, MethodInfo, StructRef, StructValue, TypeId, TypeKind, Value};
use rustclr_metadata::{Token, TypeSig};

/// What a type compiled code cannot look inside resolves to.
pub const OPAQUE: TypeSig = TypeSig::TypedByRef;

/// The widest struct compiled code takes, in words. A copy is unrolled, so
/// this also bounds what one `ldloc` can expand to.
pub const MAX_STRUCT_WORDS: usize = 16;

/// One field of a [`Layout`].
#[derive(Debug, Clone, PartialEq)]
pub struct FieldSlot {
    /// The field's first word.
    pub word: usize,
    /// Its resolved type: a scalar, a reference or a nested struct. An array is
    /// kept as its *handle*, unlike anywhere else, so that a struct's words
    /// mean the same whoever reads them.
    pub sig: TypeSig,
}

/// Where a value type's fields live among its words.
#[derive(Debug, Clone, PartialEq)]
pub struct Layout {
    pub type_id: TypeId,
    pub words: usize,
    /// In instance-slot order, which is the order the interpreter keeps them.
    pub fields: Vec<FieldSlot>,
}

/// What `!n` and `!!n` stand for where a signature is used: the type arguments
/// its call site names. Empty when nothing says, and then they are [`OPAQUE`].
#[derive(Debug, Clone, Copy, Default)]
pub struct Bound<'a> {
    pub owner: &'a [TypeId],
    pub method: &'a [TypeId],
}

/// The value types compiled code has met, numbered.
///
/// `ValueType(Token(n))` in a *resolved* signature means entry `n` here, not a
/// metadata token. The numbering is the backend's, shared by every method it
/// compiles: a caller and its callee have to mean the same struct.
#[derive(Debug, Default, Clone)]
pub struct Types {
    pub layouts: Vec<Layout>,
}

impl Types {
    /// Reduces `sig`, written in `assembly`, to what compiled code sees.
    pub fn resolve(&mut self, loader: &Loader, assembly: AssemblyId, sig: &TypeSig) -> TypeSig {
        self.resolve_in(loader, assembly, sig, Bound::default())
    }

    /// The same, knowing what the type parameters in it are.
    pub fn resolve_in(&mut self, loader: &Loader, assembly: AssemblyId, sig: &TypeSig, bound: Bound<'_>) -> TypeSig {
        use TypeSig as T;
        match sig.unwrap_modifiers() {
            s @ (T::Void | T::Boolean | T::Char | T::I1 | T::U1 | T::I2 | T::U2 | T::I4 | T::U4 | T::I8 | T::U8 | T::R4 | T::R8) => s.clone(),
            T::Object | T::String => T::Object,
            T::Class(token) => match loader.resolve_type_token(loader.assembly(assembly), *token) {
                Some(ty) if is_value_kind(loader, ty) => self.value_type(loader, ty),
                _ => T::Object,
            },
            T::GenericInst { is_value_type: false, .. } | T::Array { .. } => T::Object,
            T::ValueType(token) => match loader.resolve_type_token(loader.assembly(assembly), *token) {
                Some(ty) => self.value_type(loader, ty),
                None => OPAQUE,
            },
            T::Var(n) => bound.owner.get(*n as usize).map_or(OPAQUE, |ty| self.of_type(loader, *ty)),
            T::MVar(n) => bound.method.get(*n as usize).map_or(OPAQUE, |ty| self.of_type(loader, *ty)),
            T::SzArray(inner) => {
                let named = match inner.unwrap_modifiers() {
                    T::ValueType(token) | T::Class(token) => {
                        loader.resolve_type_token(loader.assembly(assembly), *token)
                    }
                    T::Var(n) => bound.owner.get(*n as usize).copied(),
                    T::MVar(n) => bound.method.get(*n as usize).copied(),
                    _ => None,
                };
                match named {
                    Some(element) => self.array_of(loader, element),
                    None => flat(self.resolve_in(loader, assembly, inner, bound)),
                }
            }
            T::ByRef(inner) => match self.resolve_in(loader, assembly, inner, bound) {
                e if is_integer(&e) || matches!(e, T::R8 | T::ValueType(_)) => T::ByRef(Box::new(e)),
                _ => OPAQUE,
            },
            _ => OPAQUE,
        }
    }

    /// The resolved signature of a loaded type.
    pub fn of_type(&mut self, loader: &Loader, ty: TypeId) -> TypeSig {
        if !ty.is_valid() {
            return OPAQUE;
        }
        let info = loader.registry.ty(ty);
        match info.element_type {
            Some(element) if info.kind == TypeKind::SzArray => self.array_of(loader, element),
            _ if is_value_kind(loader, ty) => self.value_type(loader, ty),
            _ => TypeSig::Object,
        }
    }

    /// `T[]`. An enum's array and a struct's keep whole values rather than
    /// words, which no element opcode here could address: those are handles
    /// like any other object, and their elements the interpreter's business.
    pub fn array_of(&mut self, loader: &Loader, element: TypeId) -> TypeSig {
        match loader.registry.ty(element).kind {
            TypeKind::Enum | TypeKind::ValueType => TypeSig::Object,
            _ => flat(self.of_type(loader, element)),
        }
    }

    fn value_type(&mut self, loader: &Loader, ty: TypeId) -> TypeSig {
        let info = loader.registry.ty(ty);
        match info.kind {
            TypeKind::Enum => loader.enum_storage(ty).and_then(integer_of).unwrap_or(OPAQUE),
            TypeKind::Primitive => match info.primitive {
                Some(rustclr_core::Primitive::Double) => TypeSig::R8,
                Some(rustclr_core::Primitive::Single) => TypeSig::R4,
                Some(p) => integer_of(p).unwrap_or(OPAQUE),
                None => OPAQUE,
            },
            TypeKind::ValueType => match self.layout_of(loader, ty) {
                Some(n) => TypeSig::ValueType(Token(n)),
                None => OPAQUE,
            },
            _ => OPAQUE,
        }
    }

    /// The number of the layout of `ty`, laying it out on first sight.
    ///
    /// `None` for a struct whose fields are not all something compiled code
    /// holds, a generic one (its fields' types are the construction's, which
    /// erased code does not know), one with an explicit layout, and one the
    /// runtime implements natively -- `Span<T>`, `DateTime` and the rest --
    /// whose values are whatever the native half makes them.
    pub fn layout_of(&mut self, loader: &Loader, ty: TypeId) -> Option<u32> {
        if let Some(n) = self.layouts.iter().position(|l| l.type_id == ty) {
            return Some(n as u32);
        }
        let info = loader.registry.ty(ty);
        if info.kind != TypeKind::ValueType
            || info.generic_param_count != 0
            || !info.generic_args.is_empty()
            || info.explicit_size.is_some()
            || info.instance_fields.iter().any(|f| loader.registry.field(*f).offset.is_some())
            || info.inline_length.is_some()
            || info.instance_fields.is_empty()
            // The runtime's own types: it registers them there itself.
            || info.assembly == AssemblyId(0)
        {
            return None;
        }
        let assembly = info.assembly;
        let mut fields = Vec::with_capacity(info.instance_fields.len());
        let mut words = 0;
        for field in info.instance_fields.clone() {
            let raw = loader.registry.field(field).signature.clone();
            let sig = self.resolve(loader, assembly, &raw);
            let width = match &sig {
                TypeSig::ValueType(Token(n)) => self.layouts[*n as usize].words,
                TypeSig::R4 | TypeSig::R8 | TypeSig::Object | TypeSig::SzArray(_) => 1,
                s if is_integer(s) => 1,
                _ => return None,
            };
            fields.push(FieldSlot { word: words, sig });
            words += width;
        }
        if words > MAX_STRUCT_WORDS {
            return None;
        }
        self.layouts.push(Layout { type_id: ty, words, fields });
        Some(self.layouts.len() as u32 - 1)
    }

    /// Words a value of this resolved type occupies as a struct, if it is one.
    pub fn struct_words(&self, sig: &TypeSig) -> Option<usize> {
        match sig {
            TypeSig::ValueType(Token(n)) => self.layouts.get(*n as usize).map(|l| l.words),
            _ => None,
        }
    }

    /// Every argument in argument order -- `this` first -- resolved.
    ///
    /// A class's `this` is a handle and a struct's is the address of its words,
    /// which is what a managed pointer to it means here.
    pub fn args(&mut self, loader: &Loader, info: &MethodInfo) -> Vec<TypeSig> {
        let mut all = Vec::with_capacity(info.signature.params.len() + 1);
        if info.signature.has_this {
            all.push(match loader.registry.ty(info.declaring_type).kind {
                TypeKind::Class | TypeKind::Interface => TypeSig::Object,
                TypeKind::ValueType => match self.layout_of(loader, info.declaring_type) {
                    Some(n) => TypeSig::ByRef(Box::new(TypeSig::ValueType(Token(n)))),
                    None => OPAQUE,
                },
                _ => OPAQUE,
            });
        }
        // A constructed method has its type arguments written into its
        // parameters, in the tokens of whoever named them. The definition's
        // parameters and the arguments themselves say the same readably.
        let open = match info.generic_args.is_empty() {
            true => info,
            false => loader
                .registry
                .ty(info.declaring_type)
                .methods
                .iter()
                .map(|m| loader.registry.method(*m))
                .find(|m| m.token == info.token && m.generic_args.is_empty())
                .unwrap_or(info),
        };
        let bound = Bound { owner: &[], method: &info.generic_args };
        for p in &open.signature.params {
            all.push(self.resolve_in(loader, info.assembly, p, bound));
        }
        all
    }

    pub fn ret(&mut self, loader: &Loader, info: &MethodInfo) -> TypeSig {
        if info.returns_void() {
            return TypeSig::Void;
        }
        // A returned reference may lead anywhere, and the caller would have to
        // know where to keep it alive.
        let bound = Bound { owner: &[], method: &info.generic_args };
        match self.resolve_in(loader, info.assembly, &info.signature.return_type, bound) {
            TypeSig::ByRef(_) => OPAQUE,
            sig => sig,
        }
    }

    // -- crossing between the interpreter and compiled code ----------------

    /// Spreads a struct value over its words. `None` when it is not the struct
    /// the layout describes, which sends the call back to the interpreter.
    pub fn flatten(&self, layout: u32, value: &Value, out: &mut [i64]) -> Option<()> {
        let layout = self.layouts.get(layout as usize)?;
        let Value::Struct(s) = value else {
            // A struct nested in another starts out as a scalar zero; the
            // interpreter fills its fields in on the first write.
            return match value {
                Value::I32(0) | Value::Null => {
                    out[..layout.words].fill(0);
                    Some(())
                }
                _ => None,
            };
        };
        if s.type_id != layout.type_id || s.fields.len() != layout.fields.len() {
            return None;
        }
        for (field, value) in layout.fields.iter().zip(&s.fields) {
            match &field.sig {
                TypeSig::ValueType(Token(n)) => self.flatten(*n, value, &mut out[field.word..])?,
                sig => out[field.word] = scalar_word(sig, value)?,
            }
        }
        Some(())
    }

    /// The struct value `words` spell.
    pub fn rebuild(&self, layout: u32, words: &[i64]) -> Value {
        let layout = &self.layouts[layout as usize];
        let fields = layout
            .fields
            .iter()
            .map(|field| match &field.sig {
                TypeSig::ValueType(Token(n)) => self.rebuild(*n, &words[field.word..]),
                sig => crate::tier::widen(sig, words[field.word]),
            })
            .collect();
        Value::Struct(StructRef::new(StructValue { type_id: layout.type_id, fields }))
    }
}

/// An array of elements that resolve to `element`, if they are flat storage.
pub fn flat(element: TypeSig) -> TypeSig {
    match element {
        e if is_integer(&e) || matches!(e, TypeSig::R4 | TypeSig::R8 | TypeSig::Object | TypeSig::SzArray(_)) => {
            TypeSig::SzArray(Box::new(e))
        }
        _ => TypeSig::Object,
    }
}

/// A scalar or a reference as one word, when `value` is what `sig` promises.
pub fn scalar_word(sig: &TypeSig, value: &Value) -> Option<i64> {
    match (sig, value) {
        (TypeSig::Object | TypeSig::SzArray(_), Value::Obj(h)) => Some(h.to_bits() as i64),
        (TypeSig::Object | TypeSig::SzArray(_), Value::Null) => Some(Handle::NULL.to_bits() as i64),
        (TypeSig::R4 | TypeSig::R8, Value::F(f)) => Some(f.to_bits() as i64),
        (s, Value::I32(n)) if is_integer(s) => Some(*n as i64),
        (TypeSig::I8 | TypeSig::U8, Value::I64(n) | Value::NativeInt(n)) => Some(*n),
        _ => None,
    }
}

fn is_value_kind(loader: &Loader, ty: TypeId) -> bool {
    matches!(loader.registry.ty(ty).kind, TypeKind::ValueType | TypeKind::Enum | TypeKind::Primitive)
}

fn integer_of(p: rustclr_core::Primitive) -> Option<TypeSig> {
    use rustclr_core::Primitive as P;
    Some(match p {
        P::Boolean => TypeSig::Boolean,
        P::Char => TypeSig::Char,
        P::SByte => TypeSig::I1,
        P::Byte => TypeSig::U1,
        P::Int16 => TypeSig::I2,
        P::UInt16 => TypeSig::U2,
        P::Int32 => TypeSig::I4,
        P::UInt32 => TypeSig::U4,
        P::Int64 => TypeSig::I8,
        P::UInt64 => TypeSig::U8,
        _ => return None,
    })
}

/// Whether a signature occupies one integer register.
pub fn is_integer(sig: &TypeSig) -> bool {
    use TypeSig as T;
    matches!(
        sig.unwrap_modifiers(),
        T::Boolean | T::Char | T::I1 | T::U1 | T::I2 | T::U2 | T::I4 | T::U4 | T::I8 | T::U8
    )
}

/// Whether compiled code can hold a value of a resolved type itself.
pub fn is_supported(sig: &TypeSig) -> bool {
    !matches!(sig, TypeSig::TypedByRef | TypeSig::Void)
}

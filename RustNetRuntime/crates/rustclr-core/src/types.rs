//! The runtime type system.
//!
//! Metadata describes types; this module turns that description into the
//! layout, vtable and field maps the interpreter needs. Types are interned in
//! arenas and referred to by small integer ids so the hot paths never chase
//! strings or pointers.

use rustclr_metadata::{MethodSig, Token, TypeSig};

#[allow(unused_imports)]
use crate::prelude::*;


macro_rules! newtype_id {
    ($(#[$m:meta])* $name:ident) => {
        $(#[$m])*
        #[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
        pub struct $name(pub u32);

        impl $name {
            pub const INVALID: $name = $name(u32::MAX);
            #[inline]
            pub const fn index(self) -> usize {
                self.0 as usize
            }
            #[inline]
            pub const fn is_valid(self) -> bool {
                self.0 != u32::MAX
            }
        }
    };
}

newtype_id!(/// Index into the [`TypeRegistry`].
    TypeId);
newtype_id!(/// Index into the method arena.
    MethodId);
newtype_id!(/// Index into the field arena.
    FieldId);
newtype_id!(/// Index into the loaded-assembly table.
    AssemblyId);
newtype_id!(/// Index into the property arena.
    PropertyId);

/// A property: a name and the accessors the `MethodSemantics` table pairs
/// with it.
///
/// The runtime does not *execute* properties — C# compiles `p.X` to a call to
/// `get_X`, and that has always worked. This exists so reflection can answer
/// `GetProperties()` and `GetValue()`, which need to know that `get_X` and
/// `set_X` are two halves of one member rather than two unrelated methods.
///
/// Reconstructed from metadata rather than guessed from method names: a method
/// called `get_Total` is not necessarily an accessor, and a property whose
/// accessors were renamed by an obfuscator still pairs correctly here.
#[derive(Debug, Clone)]
pub struct PropertyInfo {
    pub id: PropertyId,
    pub name: String,
    pub declaring_type: TypeId,
    pub getter: Option<MethodId>,
    pub setter: Option<MethodId>,
}

impl PropertyInfo {
    pub fn can_read(&self) -> bool {
        self.getter.is_some()
    }
    pub fn can_write(&self) -> bool {
        self.setter.is_some()
    }
    /// Static when its accessors are — a property has no storage of its own.
    pub fn is_static(&self, registry: &TypeRegistry) -> bool {
        self.getter
            .or(self.setter)
            .is_some_and(|m| registry.method(m).is_static())
    }
}

/// An event: the methods behind `+=` and `-=`, under the name reflection has for
/// them.
#[derive(Debug, Clone)]
pub struct EventInfo {
    pub name: String,
    pub declaring_type: TypeId,
    /// Its row in the `Event` table, which attributes hang off.
    pub row: u32,
    pub flags: u16,
    pub adder: Option<MethodId>,
    pub remover: Option<MethodId>,
    pub raiser: Option<MethodId>,
}

/// What kind of type this is, which decides copy semantics and layout.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TypeKind {
    /// A reference type allocated on the managed heap.
    Class,
    /// A value type copied by value.
    ValueType,
    /// An enum; `underlying` in [`RuntimeType`] gives the storage type.
    Enum,
    Interface,
    /// A single-dimension zero-based array (`T[]`).
    SzArray,
    /// A multi-dimensional array.
    Array,
    /// One of the built-in primitives.
    Primitive,
    /// `System.String`, which has its own storage.
    String,
    /// A delegate, dispatched through its invocation list.
    Delegate,
    /// An unmanaged or managed pointer type.
    Pointer,
}

impl TypeKind {
    /// True when instances live on the evaluation stack rather than the heap.
    pub fn is_value_like(self) -> bool {
        matches!(self, Self::ValueType | Self::Enum | Self::Primitive)
    }
}

/// The primitive types the runtime knows intrinsically.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum Primitive {
    Boolean,
    Char,
    SByte,
    Byte,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
    Single,
    Double,
    IntPtr,
    UIntPtr,
    Void,
}

impl Primitive {
    pub const fn full_name(self) -> &'static str {
        match self {
            Self::Boolean => "System.Boolean",
            Self::Char => "System.Char",
            Self::SByte => "System.SByte",
            Self::Byte => "System.Byte",
            Self::Int16 => "System.Int16",
            Self::UInt16 => "System.UInt16",
            Self::Int32 => "System.Int32",
            Self::UInt32 => "System.UInt32",
            Self::Int64 => "System.Int64",
            Self::UInt64 => "System.UInt64",
            Self::Single => "System.Single",
            Self::Double => "System.Double",
            Self::IntPtr => "System.IntPtr",
            Self::UIntPtr => "System.UIntPtr",
            Self::Void => "System.Void",
        }
    }

    /// Storage width in bytes. Pointer-sized types report the host width.
    pub const fn size(self) -> usize {
        match self {
            Self::Boolean | Self::SByte | Self::Byte => 1,
            Self::Char | Self::Int16 | Self::UInt16 => 2,
            Self::Int32 | Self::UInt32 | Self::Single => 4,
            Self::Int64 | Self::UInt64 | Self::Double => 8,
            Self::IntPtr | Self::UIntPtr => core::mem::size_of::<usize>(),
            Self::Void => 0,
        }
    }

    pub const fn is_signed_integer(self) -> bool {
        matches!(self, Self::SByte | Self::Int16 | Self::Int32 | Self::Int64 | Self::IntPtr)
    }

    pub const fn is_unsigned_integer(self) -> bool {
        matches!(
            self,
            Self::Boolean | Self::Byte | Self::Char | Self::UInt16 | Self::UInt32 | Self::UInt64 | Self::UIntPtr
        )
    }

    pub const fn is_float(self) -> bool {
        matches!(self, Self::Single | Self::Double)
    }
}

/// A field, resolved to a slot within its declaring type.
#[derive(Debug, Clone)]
pub struct FieldInfo {
    pub id: FieldId,
    pub name: String,
    pub declaring_type: TypeId,
    pub token: Token,
    pub signature: TypeSig,
    /// Resolved type of the field, once its type has been loaded.
    pub field_type: TypeId,
    pub is_static: bool,
    pub is_literal: bool,
    /// `FieldAttributes`, for reflection.
    pub flags: u16,
    /// Index into the instance-field vector, or the static-storage vector.
    pub slot: u32,
    /// Byte offset, for explicit-layout types and interop marshalling.
    pub offset: Option<u32>,
    /// Compile-time constant, for `literal` fields.
    pub constant: Option<crate::value::Value>,
}

/// How a method is implemented.
#[derive(Debug, Clone)]
pub enum MethodKind {
    /// Managed IL, interpreted or jitted.
    Il(Box<IlBody>),
    /// Implemented natively by RustBCL, looked up by `Type::Method` key.
    InternalCall,
    /// Forwarded to a native library through the interop bridge.
    /// `marshal` is the `[MarshalAs]` of the result and of each parameter, 0
    /// for none; empty when nothing has one.
    PInvoke { library: String, entry_point: String, flags: u16 },
    /// Supplied by the runtime itself (delegate `Invoke`, array accessors).
    RuntimeProvided,
    /// Declared but not implemented here.
    Abstract,
}

/// A method's IL and the state the interpreter needs to run it.
#[derive(Debug, Clone)]
pub struct IlBody {
    pub il: Vec<u8>,
    pub max_stack: u16,
    pub locals: Vec<TypeSig>,
    pub init_locals: bool,
    pub exception_clauses: Vec<rustclr_metadata::ExceptionClause>,
}

/// A method, resolved from metadata.
#[derive(Debug, Clone)]
pub struct MethodInfo {
    pub id: MethodId,
    pub name: String,
    pub declaring_type: TypeId,
    pub token: Token,
    pub assembly: AssemblyId,
    pub signature: MethodSig,
    pub flags: u16,
    pub impl_flags: u16,
    pub kind: MethodKind,
    /// Slot in the declaring type's vtable, for virtual methods.
    pub vtable_slot: Option<u32>,
    /// Fully qualified `Namespace.Type::Method` key, used for native lookup.
    pub qualified_name: String,
    /// Type arguments, when this is a *constructed* generic method.
    ///
    /// `M<int>` and `M<string>` share one body — generics are erased for
    /// execution — but each `MethodSpec` gets its own entry here, and this is
    /// what that entry knows that the open definition does not. It is what
    /// lets `typeof(T)` inside `M<T>` answer, rather than refusing because the
    /// argument was thrown away.
    ///
    /// Empty for an ordinary method and for the open definition itself.
    pub generic_args: Vec<TypeId>,

    /// Declared parameter names, in signature order.
    ///
    /// From the `Param` table, which is separate from the signature: a
    /// signature carries types, and only this carries what the author called
    /// them. Empty for a method loaded from a source that has no `Param` rows
    /// — a native binding, or an assembly compiled without them — and
    /// reflection says `argN` there rather than inventing one.
    pub param_names: Vec<String>,
}

impl MethodInfo {
    pub fn is_static(&self) -> bool {
        self.flags & rustclr_metadata::method_attributes::STATIC != 0
    }
    pub fn is_virtual(&self) -> bool {
        self.flags & rustclr_metadata::method_attributes::VIRTUAL != 0
    }
    pub fn is_abstract(&self) -> bool {
        self.flags & rustclr_metadata::method_attributes::ABSTRACT != 0
    }
    /// Number of incoming argument slots, including `this`.
    pub fn arg_count(&self) -> usize {
        self.signature.arg_count()
    }
    /// True when the method returns nothing.
    ///
    /// The return type must be unwrapped first: a C# `init` accessor is
    /// `void modreq(IsExternalInit)`, and comparing the modified type directly
    /// reports it as value-returning — which makes `ret` pop from an empty
    /// stack.
    pub fn returns_void(&self) -> bool {
        *self.signature.return_type.unwrap_modifiers() == TypeSig::Void
    }

    /// A runtime-async method (.NET 11, `MethodImplOptions.Async`): declared
    /// to return a `Task`, its IL returns the task's result instead, so no
    /// shortcut that would hand that raw result to a caller may run it.
    pub fn is_runtime_async(&self) -> bool {
        self.impl_flags & rustclr_metadata::method_impl_attributes::ASYNC != 0
    }

    /// Whether a runtime-async method's IL `ret` carries a value: `Task<T>`
    /// and `ValueTask<T>` do, `Task` and `ValueTask` do not.
    pub fn runtime_async_returns_value(&self) -> bool {
        matches!(self.signature.return_type.unwrap_modifiers(), TypeSig::GenericInst { .. })
    }
}

/// State of a type's static constructor.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CctorState {
    NotRun,
    Running,
    Done,
    /// The class initialiser threw; every later access rethrows.
    Failed,
}

/// A loaded type.
#[derive(Debug, Clone)]
pub struct RuntimeType {
    pub id: TypeId,
    pub name: String,
    pub namespace: String,
    pub assembly: AssemblyId,
    pub token: Token,
    pub kind: TypeKind,
    pub base: Option<TypeId>,
    pub interfaces: Vec<TypeId>,
    /// Instance fields in slot order, including inherited ones.
    pub instance_fields: Vec<FieldId>,
    pub static_fields: Vec<FieldId>,
    pub methods: Vec<MethodId>,
    /// Properties declared on this type, in metadata order.
    pub properties: Vec<PropertyId>,
    /// Virtual dispatch table; index is the slot, value is the implementation.
    pub vtable: Vec<MethodId>,
    /// For arrays and pointers.
    pub element_type: Option<TypeId>,
    /// For enums.
    pub underlying: Option<Primitive>,
    /// For primitives.
    pub primitive: Option<Primitive>,
    pub is_abstract: bool,
    pub is_sealed: bool,
    /// Whether another assembly could derive from this type.
    ///
    /// What makes class-hierarchy analysis over the loaded types a *proof*
    /// rather than a guess: a type nothing outside this assembly can see is a
    /// type nothing outside can extend, so the overrides already loaded are
    /// all the overrides there will ever be — even though `Assembly.Load` can
    /// still bring in more types later. Defaults to `true`, so a type built
    /// any other way is assumed open and no analysis trusts it.
    pub externally_extensible: bool,
    /// Generic parameter count of the open definition.
    pub generic_param_count: u32,
    /// Type arguments, when this is a constructed generic type.
    pub generic_args: Vec<TypeId>,
    /// Open definition this was constructed from.
    pub generic_definition: Option<TypeId>,
    pub cctor: Option<MethodId>,
    pub cctor_state: CctorState,
    /// The static constructor is only field initialisers, and may run any time
    /// before the first of those fields is used. C# marks every type so that
    /// does not spell out a `static X()`; one that does runs exactly when the
    /// program first touches the type.
    pub before_field_init: bool,
    /// Declared size for explicit-layout / interop types.
    pub explicit_size: Option<u32>,
    pub packing_size: Option<u16>,
    /// A buffer inside a struct, `fixed uint bits[16]` or `[InlineArray(16)]`:
    /// how many elements. The metadata declares one field; a value has this
    /// many slots, each of that field's type.
    pub inline_length: Option<u32>,
}

impl RuntimeType {
    /// Whether this is `namespace.name`, without building the full name.
    /// [`Self::full_name`] allocates, which matters on paths run per
    /// instruction (`box`, `unbox.any`).
    pub fn is_named(&self, namespace: &str, name: &str) -> bool {
        self.namespace == namespace && self.name == name
    }

    /// A struct with a size and no fields, whose bytes only a native library
    /// knows the meaning of: what a value keeps them as, and how many.
    pub fn opaque(&self) -> Option<(Primitive, u32)> {
        let n = self.inline_length?;
        self.instance_fields.is_empty().then(|| (crate::loader::opaque_unit(self.explicit_size.unwrap_or(1)).0, n))
    }

    pub fn full_name(&self) -> String {
        if self.namespace.is_empty() {
            self.name.clone()
        } else {
            format!("{}.{}", self.namespace, self.name)
        }
    }

    pub fn is_value_type(&self) -> bool {
        self.kind.is_value_like()
    }

    /// Whether the program knows this as a struct. A `KeyValuePair` is one,
    /// though its instances here are objects.
    pub fn is_struct_or_primitive(&self) -> bool {
        self.kind.is_value_like() || self.is_struct_held_as_object()
    }

    /// The structs that are classes here: `default` of one is null in a
    /// variable, and an object of zeros where one has to be seen.
    pub fn is_struct_held_as_object(&self) -> bool {
        self.is_named("System.Collections.Generic", "KeyValuePair`2") || self.is_named("System.Collections", "DictionaryEntry")
    }

    pub fn is_array(&self) -> bool {
        matches!(self.kind, TypeKind::SzArray | TypeKind::Array)
    }
}

/// Arena of every loaded type, method and field.
#[derive(Debug, Default)]
#[derive(Clone)]
pub struct TypeRegistry {
    // Each entry is shared between the registry copies of a program's threads
    // (`Interpreter::worker` clones the loader): a clone copies pointers, and
    // a copy that changes an entry gets its own (`make_mut`). Owning the
    // entries cost every pool worker a full copy -- ~8 MiB at load for
    // Conformance, ~25 MiB once it ran, sixteen workers on a 512 MiB machine.
    types: Vec<Arc<RuntimeType>>,
    methods: Vec<Arc<MethodInfo>>,
    fields: Vec<Arc<FieldInfo>>,
    properties: Vec<Arc<PropertyInfo>>,
    events: Vec<Arc<EventInfo>>,
    /// The events a type declares, for the types that do.
    declared_events: HashMap<TypeId, Vec<u32>>,
    // The look-up tables are shared the same way: 60,000 methods' tokens were
    // a megabyte and a half of every worker's copy.
    /// `full_name` to id, for the current load set.
    by_name: Arc<HashMap<String, TypeId>>,
    /// The types whose name another assembly's type had first. Two assemblies
    /// may each define a public type of one name; a reference says which.
    namesakes: Arc<HashMap<String, Vec<TypeId>>>,
    /// `(assembly, metadata token)` to id, the authoritative key.
    by_token: Arc<HashMap<(AssemblyId, u32), TypeId>>,
    method_by_token: Arc<HashMap<(AssemblyId, u32), MethodId>>,
    field_by_token: Arc<HashMap<(AssemblyId, u32), FieldId>>,
    /// Constructed array types, keyed by element.
    sz_arrays: HashMap<TypeId, TypeId>,
    /// Types that had only a name when they were added, and got the rest
    /// afterwards.
    defined_later: Vec<TypeId>,
}

/// Room for the types the loader registers natively before any assembly
/// (263 today), plus one. Reserved up front: a `Vec` that grows past a
/// power of two doubles, and at 288 bytes a type, crossing 256 cost a board
/// 73 KB of peak heap for three new exception types.
const NATIVE_TYPES_RESERVED: usize = 264;

impl TypeRegistry {
    pub fn new() -> Self {
        let mut registry = Self::default();
        registry.types.reserve_exact(NATIVE_TYPES_RESERVED);
        registry
    }

    pub fn type_count(&self) -> usize {
        self.types.len()
    }
    /// A number that changes whenever there is more to know about the types.
    pub fn growth(&self) -> usize {
        self.types.len() + self.defined_later.len()
    }
    /// The types that were only named at first, in the order they became more.
    pub fn defined_later(&self) -> &[TypeId] {
        &self.defined_later
    }
    pub fn method_count(&self) -> usize {
        self.methods.len()
    }
    pub fn field_count(&self) -> usize {
        self.fields.len()
    }
    pub fn property_count(&self) -> usize {
        self.properties.len()
    }

    /// Interns a property and links it to its declaring type.
    pub fn add_property(
        &mut self,
        name: String,
        declaring_type: TypeId,
        getter: Option<MethodId>,
        setter: Option<MethodId>,
    ) -> PropertyId {
        let id = PropertyId(self.properties.len() as u32);
        self.properties.push(Arc::new(PropertyInfo { id, name, declaring_type, getter, setter }));
        Arc::make_mut(&mut self.types[declaring_type.index()]).properties.push(id);
        id
    }

    pub fn add_event(&mut self, event: EventInfo) {
        self.declared_events.entry(event.declaring_type).or_default().push(self.events.len() as u32);
        self.events.push(Arc::new(event));
    }

    pub fn event(&self, id: u32) -> &EventInfo {
        &self.events[id as usize]
    }

    /// The events of a type and of what it inherits from, the nearest first,
    /// each with the type of the chain it was found on.
    pub fn events_of(&self, ty: TypeId) -> Vec<(u32, TypeId)> {
        let mut found: Vec<(u32, TypeId)> = Vec::new();
        for id in self.base_chain(ty) {
            let own = self.declared_events.get(&id).or_else(|| self.declared_events.get(&self.ty(id).generic_definition?));
            for &event in own.into_iter().flatten() {
                if !found.iter().any(|(e, _)| self.event(*e).name == self.event(event).name) {
                    found.push((event, id));
                }
            }
        }
        found
    }

    pub fn property(&self, id: PropertyId) -> &PropertyInfo {
        &self.properties[id.index()]
    }

    /// Properties on a type and everything it inherits from.
    ///
    /// Walks the base chain because `GetProperties()` reports inherited members,
    /// and a derived type's own list holds only what it declares. A name
    /// declared twice reports the most-derived one, which is what hiding means.
    pub fn properties_of(&self, ty: TypeId) -> Vec<PropertyId> {
        let mut found: Vec<PropertyId> = Vec::new();
        // Two indexers are two properties; a property that hides or overrides
        // one takes its place.
        let indexes = |p: &PropertyInfo| -> Vec<TypeSig> {
            match (p.getter, p.setter) {
                (Some(m), _) => self.method(m).signature.params.clone(),
                (None, Some(m)) => {
                    let mut params = self.method(m).signature.params.clone();
                    params.pop();
                    params
                }
                (None, None) => Vec::new(),
            }
        };
        let mut seen: Vec<(&str, Vec<TypeSig>)> = Vec::new();
        let mut current = Some(ty);
        while let Some(id) = current {
            let t = &self.types[id.index()];
            for &property in &t.properties {
                let info = &self.properties[property.index()];
                let known = (info.name.as_str(), indexes(info));
                if !seen.contains(&known) {
                    seen.push(known);
                    found.push(property);
                }
            }
            current = t.base;
        }
        found
    }

    /// A property by name, searching the base chain.
    pub fn find_property(&self, ty: TypeId, name: &str) -> Option<PropertyId> {
        self.properties_of(ty)
            .into_iter()
            .find(|p| self.properties[p.index()].name == name)
    }

    pub fn type_names(&self) -> impl Iterator<Item = &str> {
        self.by_name.keys().map(|k| k.as_ref())
    }

    pub fn add_type(&mut self, mut ty: RuntimeType) -> TypeId {
        let id = TypeId(self.types.len() as u32);
        ty.id = id;
        let full = ty.full_name();
        let key = (ty.assembly, ty.token.raw());
        self.types.push(Arc::new(ty));
        self.add_type_alias(full, id);
        Arc::make_mut(&mut self.by_token).insert(key, id);
        id
    }

    /// [`Self::add_type`] for one that has its id already: something named it
    /// before the assembly it is in was loaded.
    pub fn define_type(&mut self, id: TypeId, mut ty: RuntimeType) {
        self.defined_later.push(id);
        ty.id = id;
        let full = ty.full_name();
        Arc::make_mut(&mut self.by_token).insert((ty.assembly, ty.token.raw()), id);
        self.types[id.index()] = Arc::new(ty);
        self.add_type_alias(full, id);
    }

    /// Interns a type that is a *closed construction* of a generic definition.
    ///
    /// Unlike [`Self::add_type`] this registers no name and no token. Both
    /// would be wrong: `Box<int>` and `Box<string>` share the name `Box`1`,
    /// which is what `.Name` reports on .NET, and they carry the definition's
    /// metadata token — so indexing either by name or by token would make a
    /// lookup answer arbitrarily, and inserting by token would displace the
    /// definition itself.
    ///
    /// A construction is reached through the `TypeSpec` that names it, which is
    /// the only place that knows which arguments were meant.
    pub fn add_constructed_type(&mut self, mut ty: RuntimeType) -> TypeId {
        let id = TypeId(self.types.len() as u32);
        ty.id = id;
        self.types.push(Arc::new(ty));
        id
    }

    pub fn add_method(&mut self, mut m: MethodInfo) -> MethodId {
        let id = MethodId(self.methods.len() as u32);
        m.id = id;
        let key = (m.assembly, m.token.raw());
        self.methods.push(Arc::new(m));
        Arc::make_mut(&mut self.method_by_token).insert(key, id);
        id
    }

    pub fn add_field(&mut self, mut f: FieldInfo, assembly: AssemblyId) -> FieldId {
        let id = FieldId(self.fields.len() as u32);
        f.id = id;
        let key = (assembly, f.token.raw());
        self.fields.push(Arc::new(f));
        Arc::make_mut(&mut self.field_by_token).insert(key, id);
        id
    }

    /// Interns a static field belonging to a closed construction.
    ///
    /// No token index, for the same reason [`Self::add_constructed_type`]
    /// registers none: the clone carries the definition's token, and indexing
    /// it would displace the definition's own field.
    pub fn add_constructed_field(&mut self, mut f: FieldInfo) -> FieldId {
        let id = FieldId(self.fields.len() as u32);
        f.id = id;
        self.fields.push(Arc::new(f));
        id
    }

    #[inline]
    pub fn ty(&self, id: TypeId) -> &RuntimeType {
        &self.types[id.index()]
    }

    #[inline]
    pub fn ty_mut(&mut self, id: TypeId) -> &mut RuntimeType {
        Arc::make_mut(&mut self.types[id.index()])
    }

    #[inline]
    pub fn method(&self, id: MethodId) -> &MethodInfo {
        &self.methods[id.index()]
    }

    /// A method to look at while the interpreter goes on.
    pub fn method_shared(&self, id: MethodId) -> Arc<MethodInfo> {
        self.methods[id.index()].clone()
    }

    #[inline]
    pub fn method_mut(&mut self, id: MethodId) -> &mut MethodInfo {
        Arc::make_mut(&mut self.methods[id.index()])
    }

    #[inline]
    pub fn field(&self, id: FieldId) -> &FieldInfo {
        &self.fields[id.index()]
    }

    #[inline]
    pub fn field_mut(&mut self, id: FieldId) -> &mut FieldInfo {
        Arc::make_mut(&mut self.fields[id.index()])
    }

    /// Registers a second name for a type already added, without displacing
    /// a type that holds the name first.
    ///
    /// A nested `TypeDef` has an empty namespace and only its own simple
    /// name, which is what `Type.Name` must report — but another assembly's
    /// `TypeRef` to it binds by `Namespace.Outer+Nested`. The loader adds that
    /// spelling here so the reference resolves.
    pub fn add_type_alias(&mut self, full_name: String, id: TypeId) {
        let first = *Arc::make_mut(&mut self.by_name).entry(full_name.clone()).or_insert(id);
        // Within one assembly it is a nested type, known by its bare name.
        if first != id && full_name.contains(['.', '+']) && self.types[first.index()].assembly != self.types[id.index()].assembly {
            Arc::make_mut(&mut self.namesakes).entry(full_name).or_default().push(id);
        }
    }

    /// The types called `full_name` besides [`Self::find_type_by_name`]'s.
    pub fn namesakes(&self, full_name: &str) -> &[TypeId] {
        self.namesakes.get(full_name).map_or(&[], Vec::as_slice)
    }

    /// `Outer+Nested`, for a nested type. Its own name is the bare `Nested`;
    /// only [`Self::add_type_alias`] knows the rest, so this looks it up the
    /// slow way round.
    pub fn nested_name(&self, id: TypeId) -> Option<&str> {
        self.by_name.iter().find(|(name, t)| **t == id && name.contains('+')).map(|(name, _)| name.as_str())
    }

    /// The full name as reflection spells it: `Ns.Outer+Nested`.
    pub fn outer_name(&self, id: TypeId) -> String {
        let ty = self.ty(id);
        // A nested type has no namespace of its own, so only those are searched.
        if ty.namespace.is_empty() {
            if let Some(name) = self.nested_name(ty.generic_definition.unwrap_or(id)) {
                return name.into();
            }
        }
        ty.full_name()
    }

    /// `Type.ToString()`: the full name, with the type arguments in brackets.
    pub fn text_of(&self, id: TypeId) -> String {
        let ty = self.ty(id);
        if let (TypeKind::SzArray, Some(element)) = (ty.kind, ty.element_type) {
            return format!("{}[]", self.text_of(element));
        }
        if let (TypeKind::Array, Some(element)) = (ty.kind, ty.element_type) {
            let at = ty.name.rfind('[').unwrap_or(ty.name.len());
            return format!("{}{}", self.text_of(element), &ty.name[at..]);
        }
        if let (TypeKind::Pointer, Some(element)) = (ty.kind, ty.element_type) {
            return format!("{}&", self.text_of(element));
        }
        if ty.token.table() == Some(rustclr_metadata::TableId::GenericParam) {
            return ty.name.clone();
        }
        let name = self.outer_name(id);
        if ty.generic_definition.is_none() || ty.generic_args.is_empty() || name.contains('[') {
            return name;
        }
        let arguments: Vec<String> = ty.generic_args.iter().map(|t| self.text_of(*t)).collect();
        format!("{name}[{}]", arguments.join(","))
    }

    pub fn find_type_by_name(&self, full_name: &str) -> Option<TypeId> {
        self.by_name.get(full_name).copied()
    }

    pub fn find_type_by_token(&self, assembly: AssemblyId, token: Token) -> Option<TypeId> {
        self.by_token.get(&(assembly, token.raw())).copied()
    }

    pub fn find_method_by_token(&self, assembly: AssemblyId, token: Token) -> Option<MethodId> {
        self.method_by_token.get(&(assembly, token.raw())).copied()
    }

    pub fn find_field_by_token(&self, assembly: AssemblyId, token: Token) -> Option<FieldId> {
        self.field_by_token.get(&(assembly, token.raw())).copied()
    }

    pub fn register_sz_array(&mut self, element: TypeId, array: TypeId) {
        self.sz_arrays.insert(element, array);
    }

    pub fn find_sz_array(&self, element: TypeId) -> Option<TypeId> {
        self.sz_arrays.get(&element).copied()
    }

    pub fn iter_types(&self) -> impl Iterator<Item = &RuntimeType> {
        self.types.iter().map(|t| &**t)
    }

    pub fn iter_methods(&self) -> impl Iterator<Item = &MethodInfo> {
        self.methods.iter().map(|m| &**m)
    }

    /// The open definition of a closed *framework* generic such as `List<int>`.
    pub fn framework_definition(&self, id: TypeId) -> Option<TypeId> {
        if !id.is_valid() || id.index() >= self.types.len() {
            return None;
        }
        // The framework is the first assembly a loader makes.
        self.ty(id).generic_definition.filter(|d| self.ty(*d).assembly == AssemblyId(0))
    }

    /// A struct with type arguments, or what one is made of.
    pub fn is_generic_struct(&self, id: TypeId) -> bool {
        let ty = self.ty(id);
        ty.generic_param_count > 0 && ty.is_struct_or_primitive()
    }

    /// One of the framework's of which a type id does not say the arguments.
    pub fn is_open_struct(&self, id: TypeId) -> bool {
        self.framework_generic(id) && self.is_generic_struct(id)
    }

    /// Whether this is the open definition of one of the framework's own generics.
    pub fn framework_generic(&self, id: TypeId) -> bool {
        let ty = self.ty(id);
        ty.assembly == AssemblyId(0) && ty.generic_param_count > 0 && ty.generic_args.is_empty()
    }

    /// `type == type` as far as this runtime can tell: a list some native made
    /// may know only that it is a `List<>`, and passes for every `List<T>`.
    /// `Equals` and the keys of a dictionary are compared exactly.
    pub fn same_type(&self, a: TypeId, b: TypeId) -> bool {
        a == b || self.framework_definition(a) == Some(b) || self.framework_definition(b) == Some(a)
    }

    /// True when `derived` is `base` or inherits from it, or implements it.
    pub fn is_assignable_to(&self, derived: TypeId, base: TypeId) -> bool {
        if derived == base {
            return true;
        }
        // An array of two dimensions knows its element and its rank, not its
        // type.
        if self.ty(base).kind == TypeKind::Array && self.ty(derived).is_named("System", "Array") {
            return true;
        }
        // `typeof(List<int>).IsInstanceOfType(list)`: the object knows only that
        // it is a `List<T>`, and an interface list read from metadata names the
        // definition too. Two constructions are compared exactly.
        if let Some(open) = self.framework_definition(base) {
            if self.ty(derived).assembly == AssemblyId(0) {
                return self.base_chain(derived).any(|t| t == open || self.builtin_implements(t, base));
            }
            return self.is_assignable_to(derived, open)
                || self.base_chain(derived).any(|t| self.builtin_implements(t, base));
        }
        // A program's own generic interface: the interface lists hold the
        // erased definition (`IRes`1`), while a cast names the construction
        // (`IRes<IFoo>`). The erased entry stands for its constructions, as it
        // does for dispatch. (Avalonia: `brush is ICompositionRenderResource<IBrush>`.)
        let base_definition = self.ty(base).generic_definition.filter(|d| self.ty(*d).kind == TypeKind::Interface);
        let mut current = Some(derived);
        while let Some(id) = current {
            let ty = self.ty(id);
            // A construction (`FuncTemplate<Panel>`) may have been made before
            // its definition's interface list was complete: read both.
            let from_definition = ty.generic_definition.filter(|d| *d != id).map(|d| &self.ty(d).interfaces);
            let interfaces: Vec<TypeId> = match from_definition {
                Some(more) => ty.interfaces.iter().chain(more.iter()).copied().collect(),
                None => ty.interfaces.clone(),
            };
            if id == base || interfaces.contains(&base) {
                return true;
            }
            if let Some(d) = base_definition {
                // The erased definition, or another construction with the
                // same arguments (each TypeSpec row may construct its own).
                let wanted = &self.ty(base).generic_args;
                let mut constructions = interfaces.iter().filter(|i| self.ty(**i).generic_definition == Some(d)).peekable();
                if constructions.peek().is_some() {
                    if constructions.any(|i| &self.ty(*i).generic_args == wanted) {
                        return true;
                    }
                } else if interfaces.contains(&d) {
                    return true;
                }
            }
            // Interfaces of interfaces.
            if interfaces.iter().any(|i| *i != id && self.is_assignable_to(*i, base)) {
                return true;
            }
            current = ty.base;
        }
        // A program's own `class Props : Dictionary<string, object>` inherits
        // what its native base implements.
        self.base_chain(derived).any(|t| self.builtin_implements(t, base))
    }

    /// The interfaces arrays, strings and the natively implemented collections
    /// satisfy without declaring them.
    ///
    /// `List<T>`, `Dictionary<K,V>` and the rest carry no metadata here, so no
    /// interface list was ever read for them — and without this `list is
    /// IEnumerable`, `(IDictionary)dict` or a serializer's `case IEnumerable`
    /// all failed on the very objects they exist for. Type arguments are
    /// checked when both sides carry them; a natively allocated array whose
    /// element type was erased to `object` is accepted, since its elements
    /// are whatever the program stored.
    pub(crate) fn builtin_implements(&self, actual: TypeId, target: TypeId) -> bool {
        let valid = |id: TypeId| id.is_valid() && id.index() < self.types.len();
        if !valid(actual) || !valid(target) {
            return false;
        }
        let t = self.ty(target);
        if t.kind != TypeKind::Interface {
            return false;
        }
        let tdef = t.generic_definition.filter(|d| valid(*d)).map(|d| self.ty(d)).unwrap_or(t);
        let (ns, iface) = (tdef.namespace.as_str(), tdef.name.as_str());
        if ns == "System.Numerics" || iface.ends_with("Parsable`1") {
            let a = self.ty(actual);
            return has_number_interface(&a.namespace, &a.name, iface) && {
                // `INumber<int>` and no `INumber<long>`.
                let args = &t.generic_args;
                args.is_empty() || args[0] == actual || !valid(args[0]) || self.ty(args[0]).name == "Object"
            };
        }
        // The core interfaces of primitives, strings and enums. A boxed int
        // cast to `IComparable` (a sort over `object` keys) was refused.
        if ns == "System" {
            let a = self.ty(actual);
            // Framework types written in C#, below the assembly that has these.
            if matches!(iface, "ISpanFormattable" | "IUtf8SpanFormattable" | "IFormattable")
                && matches!(
                    (a.namespace.as_str(), a.name.as_str()),
                    ("System", "DateOnly" | "TimeOnly" | "Version") | ("System.Numerics", "BigInteger") | ("System.Net", "IPAddress") | ("System.Text", "Rune")
                )
            {
                return true;
            }
            let system_value = a.namespace == "System"
                && matches!(a.name.as_str(), "DateTime" | "TimeSpan" | "Decimal" | "Guid" | "DateTimeOffset");
            return match a.kind {
                TypeKind::Primitive => match iface {
                    "IComparable" | "IComparable`1" | "IEquatable`1" => true,
                    "IFormattable" | "ISpanFormattable" | "IUtf8SpanFormattable" => a.name != "Boolean",
                    "IConvertible" => !matches!(a.name.as_str(), "IntPtr" | "UIntPtr"),
                    _ => false,
                },
                TypeKind::String => {
                    matches!(iface, "IComparable" | "IComparable`1" | "IEquatable`1" | "IConvertible" | "ICloneable")
                }
                TypeKind::Enum => matches!(iface, "IComparable" | "IFormattable" | "ISpanFormattable" | "IConvertible"),
                _ if system_value => match iface {
                    "IComparable" | "IComparable`1" | "IEquatable`1" | "IFormattable" | "ISpanFormattable" | "IUtf8SpanFormattable" => true,
                    "IConvertible" => matches!(a.name.as_str(), "DateTime" | "Decimal"),
                    _ => false,
                },
                TypeKind::Delegate => iface == "ICloneable",
                TypeKind::SzArray | TypeKind::Array => iface == "ICloneable",
                _ if a.name.starts_with("ValueTuple") => iface == "IComparable",
                _ if a.is_named("System.Globalization", "CultureInfo") => iface == "ICloneable",
                _ if a.is_named("System.Threading.Tasks", "Task") || a.is_named("System.Threading.Tasks", "Task`1") => matches!(iface, "IAsyncResult" | "IDisposable"),
                _ if a.is_named("System.Threading", "CancellationTokenSource") => iface == "IDisposable",
                _ if a.is_named("System", "Uri") => matches!(iface, "IFormattable" | "ISpanFormattable" | "IEquatable`1"),
                _ if a.namespace == "System" && a.name == "CharEnumerator" => matches!(iface, "ICloneable" | "IDisposable"),
                _ if a.name.ends_with("+Enumerator") => iface == "IDisposable",
                TypeKind::Interface => iface == "IDisposable" && a.name.starts_with("IEnumerator`"),
                _ => false,
            };
        }
        if ns == "System.Runtime.CompilerServices" && iface == "ITuple" {
            let a = self.ty(actual);
            return a.namespace == "System" && (a.name.starts_with("ValueTuple`") || a.name.starts_with("Tuple`"));
        }
        if matches!(iface, "IStructuralEquatable" | "IStructuralComparable") {
            let a = self.ty(actual);
            return matches!(a.kind, TypeKind::SzArray | TypeKind::Array)
                || a.namespace == "System" && (a.name == "Array" || a.name.starts_with("ValueTuple"));
        }
        if self.ty(actual).is_named("System", "StringComparer") {
            let of_strings = || t.generic_args.first().is_none_or(|a| !valid(*a) || matches!(self.ty(*a).kind, TypeKind::String));
            return match (ns, iface) {
                ("System.Collections", "IEqualityComparer" | "IComparer") => true,
                ("System.Collections.Generic", "IEqualityComparer`1" | "IComparer`1") => of_strings(),
                ("System.Collections.Generic", "IAlternateEqualityComparer`2") => true,
                _ => false,
            };
        }
        // `EqualityComparer<T>.Default`, which may not know its `T`.
        if let Some(own) = match (ns, iface) {
            ("System.Collections.Generic", "IEqualityComparer`1") | ("System.Collections", "IEqualityComparer") => Some("EqualityComparer`1"),
            ("System.Collections.Generic", "IComparer`1") | ("System.Collections", "IComparer") => Some("Comparer`1"),
            _ => None,
        } {
            if let Some(a) = self.base_chain(actual).map(|b| self.ty(b)).find(|b| b.assembly == AssemblyId(0) && b.is_named("System.Collections.Generic", own)) {
                return match (a.generic_args.first(), t.generic_args.first()) {
                    (Some(x), Some(y)) if x != y => {
                        let open = |id: TypeId| self.ty(id).generic_definition.unwrap_or(id);
                        open(*x) == open(*y) || !self.ty(*x).is_struct_or_primitive() && self.is_assignable_to(*y, *x)
                    }
                    _ => true,
                };
            }
        }
        let generic = match ns {
            "System.Collections.Generic" => true,
            "System.Collections" => false,
            "System.Linq" => {
                let a = self.ty(actual);
                let a = a.generic_definition.filter(|d| valid(*d)).map(|d| self.ty(d)).unwrap_or(a);
                return a.namespace == "System.Linq" && matches!((a.name.as_str(), iface), ("Grouping`2", "IGrouping`2") | ("Lookup`2", "ILookup`2") | ("OrderedEnumerable`1", "IOrderedEnumerable`1"));
            }
            _ => return false,
        };
        let a = self.ty(actual);
        let adef = a.generic_definition.filter(|d| valid(*d)).map(|d| self.ty(d)).unwrap_or(a);

        const SEQUENCE: &[&str] = &["IEnumerable`1", "IReadOnlyCollection`1"];
        const LIST: &[&str] =
            &["IEnumerable`1", "IReadOnlyCollection`1", "ICollection`1", "IList`1", "IReadOnlyList`1"];
        const UNTYPED: &[&str] = &["IEnumerable", "ICollection", "IList"];
        let (typed, untyped): (&[&str], &[&str]) = match a.kind {
            TypeKind::SzArray => (LIST, UNTYPED),
            TypeKind::Array => (&[], UNTYPED),
            // An array whose `T[]` type was never registered is typed as
            // `System.Array`; its elements are checked by nothing, so neither
            // is its type argument.
            _ if a.namespace == "System" && a.name == "Array" => (LIST, UNTYPED),
            TypeKind::String => (&["IEnumerable`1"], &["IEnumerable"]),
            _ if a.namespace == "System.Text.RegularExpressions" && matches!(a.name.as_str(), "MatchCollection" | "GroupCollection") => (LIST, UNTYPED),
            TypeKind::Interface => match adef.name.as_str() {
                "IList`1" | "ICollection`1" => (&["IEnumerable`1", "ICollection`1"], &["IEnumerable"]),
                "IReadOnlyList`1" | "IReadOnlyCollection`1" | "IReadOnlySet`1" => (SEQUENCE, &["IEnumerable"]),
                "IDictionary`2" => (&["IEnumerable`1", "ICollection`1"], &["IEnumerable"]),
                "IReadOnlyDictionary`2" => (SEQUENCE, &["IEnumerable"]),
                "IGrouping`2" | "IOrderedEnumerable`1" => (&["IEnumerable`1"], &["IEnumerable"]),
                "ILookup`2" => return matches!(iface, "IEnumerable" | "IEnumerable`1"),
                "IEnumerator`1" => (&[], &["IEnumerator"]),
                "ISet`1" => (&["IEnumerable`1", "ICollection`1"], &["IEnumerable"]),
                "IEnumerable`1" => (&[], &["IEnumerable"]),
                "IList" | "IDictionary" => (&[], &["IEnumerable", "ICollection"]),
                "ICollection" => (&[], &["IEnumerable"]),
                "IDictionaryEnumerator" => (&[], &["IEnumerator"]),
                _ => return false,
            },
            _ if a.namespace == "System" && a.name == "CharEnumerator" => return matches!(iface, "IEnumerator" | "IEnumerator`1"),
            _ if adef.namespace == "System.Linq" => match adef.name.as_str() {
                "Enumerable+Sequence`1" | "OrderedEnumerable`1" => (&["IEnumerable`1"], &["IEnumerable"]),
                "Enumerable+Walk`1" => (&["IEnumerator`1"], &["IEnumerator"]),
                "Grouping`2" => (&["IEnumerable`1"], &["IEnumerable"]),
                // Its elements are groups, which one type argument does not say.
                "Lookup`2" => return matches!(iface, "IEnumerable" | "IEnumerable`1"),
                _ => return false,
            },
            _ if adef.namespace == "System.Collections.Generic" => match adef.name.as_str() {
                "List`1" => (LIST, UNTYPED),
                "HashSet`1" => (&["IEnumerable`1", "IReadOnlyCollection`1", "ICollection`1", "ISet`1", "IReadOnlySet`1"], &["IEnumerable"]),
                "Queue`1" | "Stack`1" => (SEQUENCE, &["IEnumerable", "ICollection"]),
                "Dictionary`2" => (
                    &["IEnumerable`1", "IReadOnlyCollection`1", "ICollection`1", "IDictionary`2", "IReadOnlyDictionary`2"],
                    &["IEnumerable", "ICollection", "IDictionary"],
                ),
                "Dictionary`2+KeyCollection" | "Dictionary`2+ValueCollection" => {
                    (&["IEnumerable`1", "IReadOnlyCollection`1", "ICollection`1"], &["IEnumerable", "ICollection"])
                }
                "Dictionary`2+Enumerator" => return iface == "IEnumerator`1" || iface == "IEnumerator",
                n if n.ends_with("+Enumerator") => (&["IEnumerator`1"], &["IEnumerator"]),
                _ => return false,
            },
            _ => return false,
        };
        if !(if generic { typed } else { untyped }).contains(&iface) {
            return false;
        }
        if !generic || t.generic_args.is_empty() {
            return true;
        }
        // The element type, where the receiver records one.
        let element = match a.kind {
            TypeKind::SzArray | TypeKind::Array => a.element_type,
            TypeKind::String => self.find_type_by_name("System.Char"),
            _ if matches!(adef.name.as_str(), "Dictionary`2" | "IDictionary`2" | "IReadOnlyDictionary`2") => {
                // IDictionary<K,V> and IReadOnlyDictionary<K,V> name both
                // arguments; the sequence interfaces name KeyValuePair<K,V>.
                if iface.contains("Dictionary") && a.generic_args.len() == 2 && t.generic_args.len() == 2 {
                    return a.generic_args == t.generic_args;
                }
                let Some(&wanted) = t.generic_args.first().filter(|w| !iface.contains("Dictionary") && valid(**w)) else {
                    return true;
                };
                let w = self.ty(wanted);
                return w.name == "KeyValuePair`2"
                    && (a.generic_args.len() != 2 || w.generic_args.len() != 2 || a.generic_args == w.generic_args);
            }
            // The elements of a group come second.
            _ if matches!(adef.name.as_str(), "Grouping`2" | "IGrouping`2") => a.generic_args.get(1).copied(),
            _ => a.generic_args.first().copied(),
        };
        let (Some(element), Some(&wanted)) = (element, t.generic_args.first()) else {
            return true;
        };
        if element == wanted || !valid(element) || !valid(wanted) {
            return true;
        }
        let e = self.ty(element);
        if e.namespace == "System" && e.name == "Object" {
            return true;
        }
        // Covariance: a string[] is an IEnumerable<object>, an int[] is not.
        let by_reference = |ty: &RuntimeType| !ty.is_struct_or_primitive();
        by_reference(e) && by_reference(self.ty(wanted)) && matches!(iface, "IEnumerable`1" | "IReadOnlyCollection`1" | "IReadOnlyList`1") && self.is_assignable_to(element, wanted)
    }

    /// Walks the inheritance chain from `id` up to `System.Object`.
    ///
    /// An invalid id yields nothing rather than panicking: it means a handle
    /// went stale, and the caller can report that far more usefully than an
    /// index-out-of-bounds abort can.
    pub fn base_chain(&self, id: TypeId) -> impl Iterator<Item = TypeId> + '_ {
        let mut current = (id.is_valid() && id.index() < self.types.len()).then_some(id);
        core::iter::from_fn(move || {
            let out = current?;
            current = self.ty(out).base;
            Some(out)
        })
    }

    /// What an object of `ty` has for a virtual method that `System.Object`, or
    /// another class without IL, declares: the most derived method that `fits`
    /// and overrides it. A program's `new string ToString()` does not, and
    /// neither does anything that overrides a `new virtual` one.
    pub fn overriding(&self, ty: TypeId, fits: impl Fn(&MethodInfo) -> bool) -> Option<MethodId> {
        let mut found = None;
        for id in self.base_chain(ty) {
            for m in &self.ty(id).methods {
                let info = self.method(*m);
                if !info.is_virtual() || info.is_static() || !fits(info) {
                    continue;
                }
                if info.flags & rustclr_metadata::method_attributes::NEW_SLOT != 0 {
                    found = None;
                } else if found.is_none() {
                    found = Some(*m);
                }
            }
        }
        found
    }

    /// Finds an instance field slot by name, searching base types.
    pub fn find_instance_field(&self, ty: TypeId, name: &str) -> Option<FieldId> {
        for id in self.base_chain(ty) {
            for f in &self.ty(id).instance_fields {
                if self.field(*f).name == name {
                    return Some(*f);
                }
            }
        }
        None
    }

    /// Resolves a virtual call: finds the most-derived override of `slot`.
    pub fn resolve_virtual(&self, object_type: TypeId, slot: u32) -> Option<MethodId> {
        self.ty(object_type).vtable.get(slot as usize).copied()
    }
}

/// The interfaces of generic math and of parsing, by name.
pub const NUMBER_INTERFACES: &[&str] = &[
    "System.Numerics.INumber`1", "System.Numerics.INumberBase`1", "System.Numerics.IBinaryInteger`1", "System.Numerics.IBinaryNumber`1",
    "System.Numerics.IFloatingPoint`1", "System.Numerics.IFloatingPointConstants`1", "System.Numerics.IFloatingPointIeee754`1",
    "System.Numerics.IBinaryFloatingPointIeee754`1", "System.Numerics.ISignedNumber`1", "System.Numerics.IUnsignedNumber`1",
    "System.Numerics.IMinMaxValue`1", "System.Numerics.IAdditiveIdentity`2", "System.Numerics.IMultiplicativeIdentity`2",
    "System.Numerics.IAdditionOperators`3", "System.Numerics.ISubtractionOperators`3", "System.Numerics.IMultiplyOperators`3",
    "System.Numerics.IDivisionOperators`3", "System.Numerics.IModulusOperators`3", "System.Numerics.IBitwiseOperators`3",
    "System.Numerics.IShiftOperators`3", "System.Numerics.IEqualityOperators`3", "System.Numerics.IComparisonOperators`3",
    "System.Numerics.IIncrementOperators`1", "System.Numerics.IDecrementOperators`1", "System.Numerics.IUnaryNegationOperators`2",
    "System.Numerics.IUnaryPlusOperators`2", "System.Numerics.IExponentialFunctions`1", "System.Numerics.IHyperbolicFunctions`1",
    "System.Numerics.ILogarithmicFunctions`1", "System.Numerics.IPowerFunctions`1", "System.Numerics.IRootFunctions`1",
    "System.Numerics.ITrigonometricFunctions`1", "System.IParsable`1", "System.ISpanParsable`1", "System.IUtf8SpanParsable`1",
];

/// Whether a framework type implements one of [`NUMBER_INTERFACES`] on .NET.
/// The types here are natives or C# that does not say so.
pub fn has_number_interface(namespace: &str, name: &str, interface: &str) -> bool {
    #[derive(PartialEq)]
    enum Number {
        Signed,
        Unsigned,
        Float,
        Decimal,
        Complex,
        /// Only parsed.
        Not,
    }
    use Number::*;
    let number = match (namespace, name) {
        ("System", "SByte" | "Int16" | "Int32" | "Int64" | "IntPtr" | "Int128") | ("System.Numerics", "BigInteger") => Signed,
        ("System", "Byte" | "Char" | "UInt16" | "UInt32" | "UInt64" | "UIntPtr" | "UInt128") => Unsigned,
        ("System", "Single" | "Double" | "Half") => Float,
        ("System", "Decimal") => Decimal,
        ("System.Numerics", "Complex") => Complex,
        ("System", "Boolean" | "String" | "Guid" | "DateTime" | "DateTimeOffset" | "TimeSpan" | "DateOnly" | "TimeOnly" | "Version")
        | ("System.Text", "Rune")
        | ("System.Net", "IPAddress" | "IPNetwork") => Not,
        _ => return false,
    };
    let short = interface.split('`').next().unwrap_or(interface);
    match short {
        "IParsable" | "ISpanParsable" => !matches!(name, "Rune" | "Version"),
        "IUtf8SpanParsable" => number != Not || matches!(name, "Guid" | "Rune" | "Version" | "IPAddress" | "IPNetwork"),
        _ if number == Not => false,
        "IAdditionOperators" | "IAdditiveIdentity" | "IDecrementOperators" | "IDivisionOperators" | "IEqualityOperators" | "IIncrementOperators"
        | "IMultiplicativeIdentity" | "IMultiplyOperators" | "INumberBase" | "ISubtractionOperators" | "IUnaryNegationOperators" | "IUnaryPlusOperators" => true,
        "IComparisonOperators" | "IModulusOperators" | "INumber" => number != Complex,
        "IMinMaxValue" => number != Complex && name != "BigInteger",
        "IBinaryInteger" | "IShiftOperators" => matches!(number, Signed | Unsigned),
        "IBinaryNumber" | "IBitwiseOperators" => matches!(number, Signed | Unsigned | Float),
        "IFloatingPoint" | "IFloatingPointConstants" => matches!(number, Float | Decimal),
        "ISignedNumber" => number != Unsigned,
        "IUnsignedNumber" => number == Unsigned,
        "IBinaryFloatingPointIeee754" | "IExponentialFunctions" | "IFloatingPointIeee754" | "IHyperbolicFunctions" | "ILogarithmicFunctions"
        | "IPowerFunctions" | "IRootFunctions" | "ITrigonometricFunctions" => number == Float,
        _ => false,
    }
}

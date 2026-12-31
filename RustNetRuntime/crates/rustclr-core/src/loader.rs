//! Assembly loading: metadata to runtime types.
//!
//! Each assembly is decoded exactly once. Every `TypeDef`, `MethodDef` and
//! `Field` becomes a registry entry up front, and IL bodies are copied out of
//! the image, so nothing after load needs to re-parse metadata. Token
//! resolution afterwards is a hash lookup.
//!
//! Types that RustBCL implements natively (`System.Object`, `System.String`,
//! `System.Console`, …) are pre-registered in a synthetic assembly, and
//! `TypeRef`s into the framework bind there. That is how a C# program keeps
//! working without CoreLib: the *contract* is unchanged, the implementation is
//! Rust.

use crate::rowmap::RowMap;
use crate::error::{ExecResult, ExecutionError};
use crate::statics::SharedStatics;
use rustclr_gc::Handle;
use crate::naming::{native_key, native_key_typed};
use crate::types::*;
use crate::value::Value;
use rustclr_metadata::{
    method_attributes, method_impl_attributes, Image, MethodSig, SignatureParser, TableId, Token,
    TypeSig,
};
#[cfg(feature = "std")]
use std::path::{Path, PathBuf};

#[allow(unused_imports)]
use crate::prelude::*;

/// The static slot holding the cached `Default` instance of a comparer.
///
/// A record's compiler-generated `Equals` calls `EqualityComparer<T>.Default`
/// once per field, so the instance is allocated once and kept here rather than
/// reallocated on every comparison.
pub const DEFAULT_COMPARER_FIELD: &str = "s_default";

/// The framework types the runtime itself needs to reference.
#[derive(Debug, Clone, Copy)]
pub struct CoreTypes {
    pub object: TypeId,
    pub value_type: TypeId,
    pub enum_type: TypeId,
    pub string: TypeId,
    pub array: TypeId,
    pub void: TypeId,
    pub delegate: TypeId,
    pub multicast_delegate: TypeId,
    pub exception: TypeId,
    pub type_handle: TypeId,
}

/// What [`Loader::implementation_for`] finds.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Implementation {
    One(MethodId),
    /// The arguments fit more than one, and have to say more.
    Several,
    /// They decide nothing: the name does.
    Unknown,
}

/// An explicit implementation of a member of a constructed interface.
#[derive(Debug, Clone)]
pub struct ConstructedImpl {
    /// The interface's type arguments, as far as the declaration says.
    pub args: Vec<TypeId>,
    /// The `TypeSpec` they are in, if some of them are the class's own.
    pub open: Option<Token>,
    pub body: MethodId,
}

/// One loaded assembly.
#[derive(Clone)]
pub struct LoadedAssembly {
    pub id: AssemblyId,
    pub name: String,
    pub version: String,
    /// The `Module` table's name — the file name, extension included.
    ///
    /// Distinct from `name`, which is the *assembly* name and has no
    /// extension. `Module.Name` reports this one, and .NET answers
    /// `Conformance.dll` where the assembly is `Conformance`.
    pub module_name: String,
    /// Where it was loaded from. There is no filesystem without `std`, so
    /// on a microcontroller an assembly arrives as bytes and has no path.
    #[cfg(feature = "std")]
    pub path: Option<PathBuf>,
    /// The file it is, as `Assembly.Location` says it. An embedder that reads
    /// the bytes itself tells with [`Loader::set_location`].
    pub location: Option<String>,
    /// Copy of the `#US` heap, so `ldstr` needs no live metadata borrow.
    pub user_strings: Vec<u8>,
    /// `TypeDef` row to registry id.
    pub type_by_row: RowMap<TypeId>,
    /// `MethodDef` row to registry id.
    pub method_by_row: RowMap<MethodId>,
    /// `Field` row to registry id.
    pub field_by_row: RowMap<FieldId>,
    /// Resolved `TypeRef` rows.
    pub type_ref_by_row: RowMap<TypeId>,
    /// Stand-ins for the types named that nothing defines: `x is DataTable`
    /// and `typeof(DataSet)` need something to compare with, and only they
    /// look here. No object is ever of one.
    pub missing_type_refs: HashMap<u32, TypeId>,
    /// References that wait for a library assembly.
    pub late: Option<Arc<LateRefs>>,
    /// Resolved `MemberRef` rows.
    pub member_ref_by_row: RowMap<MethodId>,
    /// `Property` table row to registry id.
    pub property_by_row: RowMap<PropertyId>,
    /// `StandAloneSig` rows that parse as *method* signatures.
    ///
    /// That table holds two unrelated things: the local-variable signature of
    /// every method body, and the call-site signature of every `calli`. Only
    /// the second kind is here — the first is consumed when the body is read
    /// and would misparse as a method signature.
    pub call_sites: HashMap<u32, MethodSig>,
    /// `MemberRef` rows that name a field rather than a method.
    pub field_ref_by_row: RowMap<FieldId>,
    /// The type a reference to a framework field gives it, in this assembly's
    /// tokens. The framework's own fields are registered by name alone.
    pub field_ref_signature: RowMap<TypeSig>,
    /// Resolved `MethodSpec` rows — a generic instantiation mapped to the open
    /// definition, because this build erases generics.
    pub method_spec_by_row: RowMap<MethodId>,
    /// `MethodSpec` rows whose type arguments name the caller's own type
    /// parameters — `Store<T>()` called from inside `Set<T>()` — with the open
    /// method and the argument signatures. The frame resolves these per call.
    pub method_spec_open: RowMap<(MethodId, Vec<TypeSig>)>,
    /// `MemberRef` rows that could not be resolved, mapped to `Type::Member`.
    ///
    /// These never become methods, so nothing downstream can see them — which
    /// is exactly why they are recorded here. Keyed by row so a caller can ask
    /// whether any IL actually reaches one: an attribute constructor is
    /// referenced but never executed, and reporting it would be noise.
    pub unresolved_members: HashMap<u32, String>,
    /// Embedded manifest resources, as (name, bytes): what
    /// `Assembly.GetManifestResourceStream` serves.
    pub resources: Vec<(String, Vec<u8>)>,
    /// Name and parameter count of each unresolved method reference. A
    /// framework interface RustBCL does not define — `INumberBase<T>` — is
    /// still callable through `constrained. T call`, when `T` answers it.
    /// And whether it answers with anything.
    pub unresolved_method_shapes: HashMap<u32, (String, usize, bool, bool)>,
    /// A `MethodSpec` over an unresolved method reference: the reference's
    /// row and the method type arguments, for `T.CreateChecked<TOther>(x)`.
    pub unresolved_method_specs: HashMap<u32, (u32, Vec<TypeSig>)>,
    /// Custom attributes, keyed by the token they decorate.
    ///
    /// Kept as the constructor plus the raw blob rather than decoded up front:
    /// most attributes are never read, and decoding one means running its
    /// constructor, which cannot happen during loading.
    pub attributes: HashMap<u32, Vec<CustomAttribute>>,
    /// What the compiler says of null, by the token it decorates, sorted:
    /// thousands in a library, so numbers instead of attributes. The kind (0
    /// `Nullable`, 1 `NullableContext`, 2 `NullablePublicOnly`), and its byte,
    /// or 256 more than where its bytes are in `nullable_flags`.
    pub nullable: Vec<(u32, u8, u32)>,
    /// Each a length and the bytes.
    pub nullable_flags: Vec<u8>,
    /// Their constructors' `MemberRef` rows, a handful.
    nullable_constructors: Vec<u32>,
    /// Explicit interface implementations: `(implementing type, interface
    /// method)` to the method that implements it.
    ///
    /// A C# explicit implementation is emitted under a mangled name —
    /// `System.Collections.Generic.IEnumerable<int>.GetEnumerator` — so
    /// dispatch cannot find it by matching name and shape. The `MethodImpl`
    /// table is the only thing that records the link.
    pub method_impls: HashMap<(TypeId, MethodId), MethodId>,
    /// The interface members some interface here has a body for that extends
    /// theirs; see [`Loader::inherited_implementation`].
    pub overridden_defaults: alloc::collections::BTreeSet<MethodId>,
    /// The explicit implementations whose declaration names a construction:
    /// `(type, interface method)` to one for each. With generics erased,
    /// `IValidator<ILogical>.Validate` on a base class and
    /// `IValidator<Visual>.Validate` on a derived one name the same interface
    /// method; the arguments tell them apart at a call site that knows its own.
    pub method_impl_args: HashMap<(TypeId, MethodId), Vec<ConstructedImpl>>,
    /// Signature blobs of `TypeSpec` rows, kept for generic instantiation.
    pub type_specs: RowMap<TypeSig>,
    /// The `TypeSpec`s that name a closed vector (`int[]`, `string[][]`), as
    /// the type with its element: what a cast to one compares with, and what
    /// `new int[4][]` holds. See [`Loader::vector_spec`].
    pub vector_specs: RowMap<TypeId>,
    /// `TypeDef` row to the `TypeSpec` rows of its constructed interfaces.
    ///
    /// The type itself lists the erased interface, which is what a cast asks
    /// about. `Type.GetInterfaces` has to know that it is `IEnumerable<int>`.
    pub interface_specs: HashMap<u32, Vec<u32>>,
    /// `TypeDef` row to the `TypeSpec` row of a base that is a construction.
    pub base_specs: HashMap<u32, u32>,
    /// `(MethodDef row, position)` to the default of an optional parameter, as
    /// an element type and its bytes.
    pub param_defaults: HashMap<(u32, u16), (u8, Vec<u8>)>,
    /// The `const string` fields, by row: UTF-16 as the metadata has it. Code
    /// has them inlined; reflection asks.
    pub field_strings: HashMap<u32, Vec<u8>>,
    /// The `Param` rows of parameters that carry attributes, by method row and
    /// position.
    pub param_rows: HashMap<(u32, u16), u32>,
    /// `TypeAttributes`, by type row, for reflection.
    pub type_flags: RowMap<u32>,
    /// `ParamAttributes` other than the default, by method row and position.
    pub param_flags: HashMap<(u32, u16), u16>,
    /// See [`NativeDeclarations`]; `None` when it has none.
    pub native: Option<Arc<NativeDeclarations>>,
    /// What the author called the type parameters of a generic type or method,
    /// by its token.
    pub generic_param_names: HashMap<u32, Vec<String>>,
    /// `GenericParamAttributes` of the ones that have any, by the same token
    /// and the parameter's place.
    pub generic_param_flags: HashMap<(u32, u32), u16>,
    /// The `[UnsafeAccessor]` methods, by row.
    pub accessors: HashMap<u32, Arc<Accessor>>,
    /// The types a type parameter is constrained to, by the same.
    pub generic_param_constraints: HashMap<(u32, u32), Vec<Token>>,
    /// The `params` of framework methods, which have no attribute to say it:
    /// by method row and position.
    pub param_arrays: alloc::collections::BTreeSet<(u32, u16)>,
    /// Loaded from bytes a program had (`Assembly.Load(byte[])`), so it is not
    /// what a file of the same name holds.
    pub from_memory: bool,
    /// Rows of the enums marked `[Flags]`.
    pub flags_enums: HashMap<u32, ()>,
    /// Rows of the methods marked `[Extension]`.
    pub extension_methods: HashMap<u32, ()>,
    /// The classes the compiler turned `async` methods and iterators into, by
    /// name: the method each was, and whether it was an iterator.
    pub state_machines: HashMap<String, (Token, bool)>,
    /// `[DebuggerDisplay]` strings by the token of the type that has one.
    pub debugger_displays: HashMap<u32, String>,
    /// Fields and properties a debugger is asked not to list
    /// (`[DebuggerBrowsable(DebuggerBrowsableState.Never)]`).
    pub debugger_hidden: Vec<(TypeId, String)>,
    /// `TypeSpec` rows that name a closed construction of a generic type
    /// declared in this assembly, mapped to the type built for it.
    ///
    /// Only user types are here. A closed construction of a *framework* generic
    /// — `List<int>` — still resolves to the open definition, because every
    /// native binding is keyed by its declaring type's name and giving
    /// `List<int>` a name of its own would take `List\`1::Add` out of reach.
    pub generic_instances: HashMap<u32, TypeId>,
    /// `MemberRef` rows whose declaring type is a closed construction.
    ///
    /// A member reference resolves to the *definition's* method — one shared
    /// body serves every construction — so the method alone cannot say which
    /// construction was named. `newobj Box<int>::.ctor()` needs that, or the
    /// instance it builds is a `Box<T>` and its `T` is unknowable.
    pub member_ref_owner: RowMap<TypeId>,
    /// `MemberRef` rows whose declaring `TypeSpec` names a type parameter of
    /// the code that uses it — `new ComponentStore<T>()` inside a generic
    /// method — keyed to that `TypeSpec`. No load-time construction can be
    /// right for these; the executing frame supplies the arguments.
    pub member_ref_open_class: RowMap<Token>,
    /// `MethodSpec` rows of a method of a construction, `M<int>.Make<long>()`,
    /// keyed to the `MemberRef` row that names it: what the two tables above
    /// say of that is the class half of the call's type arguments.
    pub method_spec_refs: RowMap<u32>,
    /// `MemberRef` rows naming a constructor of a framework generic, keyed to
    /// the `TypeSpec` that says of what: the one trace of the `int` in
    /// `new List<int>()`, which the object keeps for `GetType()`.
    pub made_class: HashMap<u32, Token>,
    /// The same for a member of an interface whose arguments have some of
    /// their own, `IEnumerable<KeyValuePair<string, int>>`: which of a type's
    /// implementations it means can hang on those.
    pub interface_class: HashMap<u32, Token>,
    /// `MemberRef` rows whose owner is a multi-dimensional array type
    /// (`int[,]`): the element type and the rank. Their `.ctor`, `Get`, `Set`
    /// and `Address` are provided by the interpreter, as on CoreCLR.
    pub md_array_refs: RowMap<(TypeId, u32)>,
    /// Type arguments the `TypeSpec` behind a member reference names.
    ///
    /// Separate from `member_ref_owner`, and populated for *framework*
    /// generics too. A framework construction has no runtime type of its own —
    /// `List<int>` and `List<string>` are one type by choice, so that native
    /// bindings stay reachable by declaring-type name — but the call site
    /// still spells its arguments out, and some implementations need them.
    /// `new Span<int>(ptr, 4)` is the case that forced this: the element width
    /// lives in `T` and nowhere else.
    pub member_ref_type_args: RowMap<Vec<TypeId>>,
    /// Initial data for fields with an RVA (array initialisers).
    pub field_data: HashMap<u32, Vec<u8>>,
    /// Entry point token, if this assembly is executable.
    pub entry_point: Option<Token>,
    /// The full names of the assemblies this one references.
    pub references: Vec<String>,
}

impl LoadedAssembly {
    /// What the compiler says of null on a token: the kind, the flags, and
    /// whether they were written as an array.
    pub fn nullable_on(&self, token: u32) -> Vec<(u8, Vec<u8>, bool)> {
        let from = self.nullable.partition_point(|(t, _, _)| *t < token);
        self.nullable[from..]
            .iter()
            .take_while(|(t, _, _)| *t == token)
            .map(|(_, kind, flags)| match flags.checked_sub(256) {
                Some(at) => {
                    let (at, length) = (at as usize + 1, self.nullable_flags[at as usize] as usize);
                    (*kind, self.nullable_flags[at..at + length].to_vec(), true)
                }
                None => (*kind, vec![*flags as u8], false),
            })
            .collect()
    }
}

/// What the compiler writes on nearly everything, by the kind it is in
/// [`LoadedAssembly::nullable`].
const NULLABLE: [&str; 3] = ["NullableAttribute", "NullableContextAttribute", "NullablePublicOnlyAttribute"];

/// What an assembly says to and about native code. Most say nothing.
#[derive(Debug, Default, PartialEq)]
pub struct NativeDeclarations {
    /// `[MarshalAs]` as the metadata has it, by method row and position: 0 is
    /// the result.
    pub params: alloc::collections::BTreeMap<(u32, u16), Vec<u8>>,
    /// The same by field row.
    pub fields: alloc::collections::BTreeMap<u32, Vec<u8>>,
    /// Methods with `[UnmanagedCallersOnly]`, by row.
    pub callers: alloc::collections::BTreeSet<u32>,
    /// Delegate types whose `[UnmanagedFunctionPointer]` says UTF-16.
    pub wide_delegates: alloc::collections::BTreeSet<u32>,
    /// `[DisableRuntimeMarshalling]`: values go as they are.
    pub raw: bool,
    /// The libraries it calls into.
    pub libraries: Vec<String>,
}

/// One custom attribute applied to a type, method or field.
#[derive(Debug, Clone)]
pub struct CustomAttribute {
    /// The attribute's constructor, which decoding calls to build the instance.
    pub constructor: MethodId,
    /// The encoded arguments, as ECMA-335 II.23.3 defines them.
    pub value: Vec<u8>,
    /// Its row: they are in the order of the metadata, whenever each was bound.
    pub row: u32,
}

/// A type written in terms of a generic definition's own parameters.
#[derive(Clone, Debug)]
enum OpenType {
    Fixed(TypeId),
    Parameter(u32),
    Array(Box<OpenType>),
    Generic(TypeId, Vec<OpenType>),
}

/// Resolves assemblies and owns the type registry.
/// Cloneable, and that is the whole design for running managed code on more
/// than one thread.
///
/// Everything here except `statics` is settled before the first instruction
/// runs: types are registered, tokens are resolved, and closed generic
/// constructions are built eagerly in pass 7b. A clone taken after loading is
/// therefore *identical* to the original — same `TypeId`s, same `MethodId`s,
/// same everything — so two threads reading their own copies behave exactly as
/// if they shared one, and neither pays a lock on the path that runs every
/// instruction. `statics` is shared rather than copied, because
/// `static int Total` must be one slot.
///
/// The correctness condition is precise: **the clones must not diverge.** Two
/// things could make them, and both are handled — see
/// `Loader::would_diverge`.
#[derive(Clone)]
pub struct Loader {
    pub registry: TypeRegistry,
    /// Shared with the loader copies of the program's threads, like the
    /// registry's entries; an assembly does not change once loaded.
    assemblies: Vec<Arc<LoadedAssembly>>,
    by_name: HashMap<String, AssemblyId>,
    /// The libraries whose functions the host answers itself; `*` when
    /// somebody calls into the others.
    hosted_libraries: Vec<String>,
    /// Memory of native libraries; the same for every thread's copy of this.
    pub native_memory: Arc<crate::value::NativeMemory>,
    /// Assemblies a program's `.deps.json` says came from a *package*, not
    /// the framework: `Microsoft.Extensions.Hosting`,
    /// `System.Configuration.ConfigurationManager`. See
    /// [`Self::load_references_beside`].
    package_assemblies: alloc::collections::BTreeSet<String>,
    /// The program's own name, which its `.deps.json` lists like a package's.
    program_name: Option<String>,
    /// Whether the program came with a `.deps.json`.
    has_deps_json: bool,
    /// Assembly names the runtime supplies itself in place of a package
    /// (System.Drawing.Common, SkiaSharp): never loaded from beside a program.
    supplied_assemblies: alloc::collections::BTreeSet<String>,
    search_paths: Vec<String>,
    /// Where the files of programs are; none on a microcontroller.
    files: Option<Arc<dyn crate::files::ProgramFiles>>,
    /// Portable PDBs, per assembly. Only ever loaded when asked for: a program
    /// that is not being debugged should not pay to read them.
    ///
    /// Behind an `Arc` because a `Loader` is *cloned* per thread — that is what
    /// lets every thread read the type registry without a lock — and copying a
    /// whole PDB per thread would undo the point of it being optional.
    debug_info: HashMap<AssemblyId, Arc<rustclr_metadata::pdb::Pdb>>,
    primitives: HashMap<Primitive, TypeId>,
    core: CoreTypes,
    /// Synthetic assembly holding the natively implemented framework types.
    bcl: AssemblyId,
    /// Static-field storage, indexed by `FieldId`.
    /// Static-field storage, indexed by `FieldId`.
    ///
    /// Shared, and deliberately the *only* mutable thing a `Loader` clone does
    /// not get a copy of. Two threads running managed code must see one
    /// `Counter.Total`; everything else in a loader is settled by the time
    /// anything runs.
    statics: SharedStatics,
    /// Fields marked `[ThreadStatic]`, by `FieldId` index, each with the value
    /// a thread sees before it writes one.
    ///
    /// Settled at load like the rest of the registry, so every loader copy
    /// agrees on which fields these are.
    thread_static_defaults: HashMap<u32, Value>,
    /// *This* thread's values for them.
    ///
    /// The one piece of a loader that is neither shared nor copied: a worker
    /// starts with this empty, which is what makes `[ThreadStatic]` mean what
    /// it says. A `RefCell` because static reads take `&self`, and a loader is
    /// only ever used by the thread that owns it.
    thread_values: core::cell::RefCell<HashMap<u32, Value>>,
    /// Internal-call stubs synthesised for interface dispatch onto native
    /// types, keyed by the receiver type and the native binding name.
    interned_calls: HashMap<(TypeId, String, bool, bool), MethodId>,
    /// One runtime type per closed construction, keyed by definition and
    /// arguments, so `Box<int>` named twice is one type. Keyed by definition,
    /// then searched by argument list, so a lookup needs no `Vec` built just
    /// to ask: `frame_type_of_sig` asks on every call that names a generic.
    generic_constructions: HashMap<TypeId, Vec<(Vec<TypeId>, TypeId)>>,
    /// `D<T> : B<T>`: the base of a definition in terms of its own parameters,
    /// from which each construction's base is made. See [`OpenType`].
    open_bases: HashMap<TypeId, OpenType>,
    /// `T[]` as reflection names it, one per element type. See `array_type_of`.
    array_types: HashMap<TypeId, TypeId>,
    /// The same for `T[,]`, by element and rank.
    grid_types: HashMap<(TypeId, u32), TypeId>,
    /// `int&`, which only reflection and dynamic methods name.
    by_ref_types: HashMap<TypeId, TypeId>,
    /// The `T` of an open definition, for `GetGenericArguments`.
    type_parameters: HashMap<(TypeId, u32), TypeId>,
    /// The type parameters of generic methods, by the method's definition.
    method_parameters: HashMap<(MethodId, u32), TypeId>,
    /// What [`Loader::reflect_assignable`] has answered.
    assignable: HashMap<(TypeId, TypeId), bool>,
    /// What declares each of both.
    parameter_owners: HashMap<TypeId, ParameterOwner>,
    /// Framework assemblies written in C#, offered but not yet loaded.
    ///
    /// See [`Loader::offer_framework_assembly`]. An offer is loaded the first
    /// time an assembly being loaded names one of its types, and only then:
    /// a loaded assembly's types are all registered whether used or not, so
    /// loading every offer up front would make every program carry them.
    framework_offers: Vec<FrameworkOffer>,
    /// Whether what is being loaded is one of them.
    loading_offer: bool,
    /// The offers being loaded, the innermost last.
    offers_begun: Vec<usize>,
    /// See [`Self::missing_type`].
    missing_types: HashMap<String, TypeId>,
    /// Types laid out before the base type, interface or struct field of
    /// another offer they name was there, because that offer was waiting for
    /// this one: their vtables lack what they inherit. Always empty; a test
    /// loads every offer and looks.
    pub circular_shapes: Vec<String>,
    /// The assemblies of RustBCL's own C# that were loaded.
    own_assemblies: Vec<AssemblyId>,
    /// Generic method instantiations made at run time — a virtual call that
    /// lands on an override with the caller's method type arguments.
    method_instantiations: HashMap<MethodId, Vec<(Vec<TypeId>, MethodId)>>,
    /// The definition each instantiation of an interface's generic method was
    /// made from: an explicit implementation is recorded for the definition.
    interface_method_opens: HashMap<MethodId, MethodId>,
    /// The `MethodSpec`s of an assembly whose vtables are not laid out yet, and
    /// the method each instantiates: it takes that one's slot.
    unlaid: Vec<(MethodId, MethodId)>,
    /// What a framework method's type arguments are where its natives are told
    /// less: the `List<int>` of `Select<string, List<int>>`, given as `List<>`.
    pub native_arguments: HashMap<MethodId, Vec<TypeId>>,
    /// The definition a framework method's instantiation was made from.
    native_opens: HashMap<MethodId, MethodId>,
    /// What [`Self::stand_in`] found.
    stand_ins: HashMap<MethodId, Option<MethodId>>,
    /// And [`Self::stand_in_field`], by the reference.
    stand_in_fields: HashMap<(AssemblyId, u32), Option<FieldId>>,
    /// The C# a framework type has for a member of `Object`.
    own_overrides: HashMap<(TypeId, &'static str), Option<MethodId>>,
    /// Natives bound to every overload of a shape, which give way to C# written
    /// for one of them. See `Interpreter::register_loose`.
    pub(crate) loose_natives: HashMap<String, ()>,
    /// `<Module>` of the assemblies whose module initializers have to run
    /// before anything else of theirs.
    pub(crate) module_initialisers: Vec<(AssemblyId, TypeId)>,
    /// Methods and constructors of framework types reflection has asked about.
    framework_members: HashMap<TypeId, Vec<MethodId>>,
    /// The assembly their signatures' tokens belong to.
    framework_tokens: Option<AssemblyId>,
    /// The growth every copy of this loader agrees on. See [`GrowthLog`].
    #[cfg(feature = "threads")]
    growth: rustclr_thread::sync::Arc<GrowthLog>,
    /// How many of the log's events this copy has applied.
    #[cfg(feature = "threads")]
    applied: usize,
    /// Methods this copy added by applying logged growth, for
    /// `Interpreter::diverged`, which looks for growth that bypassed the log.
    logged_methods: usize,
    /// Why the last `Growth::Image` this copy applied failed.
    image_error: Option<ExecutionError>,
    /// Inside `apply`: growth an event causes (loading an image constructs
    /// generics) is part of that event, repeated when it is replayed, so it
    /// is applied directly -- the log's lock is already held.
    applying: bool,
}

/// One way the registry grows after loading.
///
/// Each is a call to an idempotent function behind a cache, so applying an
/// event that already happened changes nothing, and applying the same events
/// in the same order to two identical registries leaves them identical.
#[derive(Clone)]
enum Growth {
    Construct { open: TypeId, args: Vec<TypeId> },
    ArrayOf(TypeId),
    ByRefTo(TypeId),
    /// `T[,]`: the element and the rank.
    GridOf(TypeId, u32),
    TypeParameter(TypeId, u32),
    MethodParameter(MethodId, u32),
    Intern { type_id: TypeId, name: String, signature: MethodSig, qualified_name: String, from: AssemblyId },
    Instantiate { method: MethodId, args: Vec<TypeId> },
    Dynamic(Arc<DynamicMethodSpec>),
    DynamicType(Arc<DynamicTypeSpec>),
    Members { type_id: TypeId, members: Arc<Vec<FrameworkMember>> },
    /// The members of an enum this runtime declares without metadata.
    Enum { type_id: TypeId, members: Arc<Vec<(String, i64)>> },
    /// An assembly loaded while the program runs: every copy loads it.
    /// `from_memory` for `Assembly.Load(byte[])`.
    Image { bytes: Arc<Vec<u8>>, from_memory: bool },
    Named(String),
    /// The offered framework assembly at that position, asked for by a native.
    Offer(usize),
}

/// One public member of a natively implemented type, as reflection describes
/// it. Such a type has no metadata, so somebody has to say.
#[derive(Clone)]
pub struct FrameworkMember {
    pub name: String,
    pub params: Vec<FrameworkParameter>,
    pub returns: TypeId,
    pub instance: bool,
    /// What its type parameters are called.
    pub generic: Vec<String>,
    /// The native binding that answers a call.
    pub key: String,
    /// The property this is an accessor of.
    pub property: Option<String>,
}

/// A parameter of one.
#[derive(Clone)]
pub struct FrameworkParameter {
    pub name: String,
    pub ty: TypeId,
    pub is_params: bool,
    /// Its default value: an element type and the bytes, as metadata has them.
    pub default: Option<(u8, Vec<u8>)>,
}

/// What .NET calls the type parameters of the framework's own types.
fn framework_parameter_name(name: &str, count: u32, place: u32) -> String {
    let names: &[&str] = match name.split('`').next().unwrap_or(name) {
        "Func" if place + 1 == count => return "TResult".into(),
        "Func" if count == 2 => &["T"],
        "Dictionary" | "IDictionary" | "IReadOnlyDictionary" | "KeyValuePair" => &["TKey", "TValue"],
        "IGrouping" | "ILookup" | "Lookup" | "Grouping" => &["TKey", "TElement"],
        "IOrderedEnumerable" => &["TElement"],
        "Task" | "ValueTask" | "TaskCompletionSource" | "TaskAwaiter" | "ValueTaskAwaiter" => &["TResult"],
        "EventHandler" => &["TEventArgs"],
        "Converter" => &["TInput", "TOutput"],
        _ if count == 1 => &["T"],
        _ => &[],
    };
    names.get(place as usize).map_or_else(|| format!("T{}", place + 1), |n| (*n).into())
}

/// `GenericParamAttributes` of the framework's own interfaces and delegates,
/// which have no metadata here: 1 covariant, 2 contravariant, 0x20 `allows ref
/// struct`.
fn framework_parameter_flags(name: &str, count: u32, place: u32) -> u16 {
    match name.split('`').next().unwrap_or(name) {
        "Func" if place + 1 == count => 0x21,
        "Func" | "Action" | "Predicate" | "Comparison" | "IComparer" | "IEqualityComparer" | "IComparable" => 0x22,
        "Converter" => if place == 0 { 0x22 } else { 0x21 },
        "IEnumerable" | "IEnumerator" => 0x21,
        "IReadOnlyCollection" | "IReadOnlyList" | "IGrouping" | "IOrderedEnumerable" | "IAsyncEnumerable" | "IAsyncEnumerator" | "IObservable" => 1,
        "IObserver" | "IProgress" => 2,
        "IEquatable" => 0x20,
        _ => 0,
    }
}

/// What declares a type parameter.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ParameterOwner {
    Type(TypeId),
    Method(MethodId),
}

/// Registry growth, shared by every copy of one loader.
///
/// A thread gets a *copy* of the loader so that reading the registry — which
/// happens on nearly every instruction — takes no lock. That only works while
/// the copies are identical, and they stop being identical the moment one
/// thread meets a generic construction the others have not: `Dictionary<int,
/// int>` inside a concurrent collection is made lazily, by whichever thread
/// calls into it first, and two threads doing that independently hand out the
/// same `TypeId` for different types.
///
/// So growth is serialised here instead. A thread that needs to grow takes the
/// lock, first applies every event other threads logged since it last looked,
/// then applies its own and logs it if the registry actually grew. Every copy
/// therefore applies the same events in the same order and stays identical.
/// A thread that is merely behind catches up at the points where another
/// thread's objects can reach it — taking a lock, an interlocked operation, a
/// static read, starting a pool job — which is a check of one atomic counter.
#[cfg(feature = "threads")]
#[derive(Default)]
struct GrowthLog {
    events: rustclr_thread::sync::Mutex<Vec<Growth>>,
    published: core::sync::atomic::AtomicUsize,
}

/// What an assembly names of the library assemblies nobody loaded yet.
///
/// A library assembly is a few megabytes, and a package names a dozen types of
/// several it may never touch (`Newtonsoft.Json` and `System.Data`). So a
/// package's references stay unbound until a method that uses one is about to
/// run ([`Loader::bind_before_running`]), which is when .NET would load it too.
#[derive(Clone)]
pub struct LateRefs {
    image: Arc<Image>,
    /// `TypeRef` rows, and the offer that defines each.
    types: HashMap<u32, usize>,
    /// The other tokens that mention one of them, and which.
    tokens: HashMap<u32, Vec<u32>>,
    /// What is marked with an attribute of theirs, and the offers it is in.
    marked: HashMap<u32, Vec<usize>>,
}

impl LateRefs {
    fn new(image: Arc<Image>, types: HashMap<u32, usize>) -> Self {
        let mut tokens: HashMap<u32, Vec<u32>> = HashMap::new();
        {
            let md = image.metadata();
            let mut add = |token: Token, mentioned: &[Token]| {
                let mut rows: Vec<u32> = Vec::new();
                for t in mentioned {
                    match t.table() {
                        Some(TableId::TypeRef) if types.contains_key(&t.row()) => rows.push(t.row()),
                        Some(TableId::TypeSpec | TableId::MemberRef) => rows.extend(tokens.get(&t.raw()).into_iter().flatten().copied()),
                        _ => {}
                    }
                }
                if !rows.is_empty() {
                    rows.sort_unstable();
                    rows.dedup();
                    tokens.insert(token.raw(), rows);
                }
            };
            for row in 1..=md.row_count(TableId::TypeSpec) {
                let mut found = Vec::new();
                if let Some(sig) = md.type_spec(row).ok().and_then(|s| SignatureParser::new(s.signature).parse_type_spec().ok()) {
                    type_tokens_of(&sig, &mut found);
                }
                add(Token::new(TableId::TypeSpec, row), &found);
            }
            for row in 1..=md.row_count(TableId::MemberRef) {
                let Ok(mr) = md.member_ref(row) else { continue };
                let mut found = vec![mr.class];
                if mr.signature.first().copied() == Some(0x06) {
                    if let Ok(sig) = SignatureParser::new(mr.signature).parse_field() {
                        type_tokens_of(&sig, &mut found);
                    }
                } else if let Ok(sig) = SignatureParser::new(mr.signature).parse_method() {
                    type_tokens_of(&sig.return_type, &mut found);
                    sig.params.iter().for_each(|p| type_tokens_of(p, &mut found));
                }
                add(Token::new(TableId::MemberRef, row), &found);
            }
            for row in 1..=md.row_count(TableId::MethodSpec) {
                let Ok(spec) = md.method_spec(row) else { continue };
                let mut found = vec![spec.method];
                if let Ok(args) = SignatureParser::new(spec.instantiation).parse_method_spec() {
                    args.iter().for_each(|a| type_tokens_of(a, &mut found));
                }
                add(Token::new(TableId::MethodSpec, row), &found);
            }
        }
        let mut marked: HashMap<u32, Vec<usize>> = HashMap::new();
        {
            let md = image.metadata();
            for ca in (1..=md.row_count(TableId::CustomAttribute)).filter_map(|row| md.custom_attribute(row).ok()) {
                let rows = tokens.get(&ca.constructor.raw()).filter(|_| ca.constructor.table() == Some(TableId::MemberRef));
                for n in rows.into_iter().flatten().filter_map(|row| types.get(row)) {
                    let offers = marked.entry(ca.parent.raw()).or_default();
                    if !offers.contains(n) {
                        offers.push(*n);
                    }
                }
            }
        }
        Self { image, types, tokens, marked }
    }
}

/// The `TypeDefOrRef` tokens a signature mentions.
fn type_tokens_of(sig: &TypeSig, found: &mut Vec<Token>) {
    match sig {
        TypeSig::ValueType(t) | TypeSig::Class(t) => found.push(*t),
        TypeSig::Ptr(inner) | TypeSig::ByRef(inner) | TypeSig::SzArray(inner) | TypeSig::Modified { inner, .. } => type_tokens_of(inner, found),
        TypeSig::Array { element, .. } => type_tokens_of(element, found),
        TypeSig::GenericInst { definition, args, .. } => {
            found.push(*definition);
            args.iter().for_each(|a| type_tokens_of(a, found));
        }
        TypeSig::FnPtr(method) => {
            type_tokens_of(&method.return_type, found);
            method.params.iter().for_each(|p| type_tokens_of(p, found));
        }
        _ => {}
    }
}

/// The value types among them that a variable of this type holds.
fn value_type_tokens_of(sig: &TypeSig, found: &mut Vec<Token>) {
    match sig {
        TypeSig::ValueType(t) => found.push(*t),
        TypeSig::GenericInst { definition, is_value_type: true, args } => {
            found.push(*definition);
            args.iter().for_each(|a| value_type_tokens_of(a, found));
        }
        TypeSig::Modified { inner, .. } => value_type_tokens_of(inner, found),
        _ => {}
    }
}

/// The `TypeRef`s an assembly's own types are laid out with: base types,
/// interfaces and the structs its fields hold.
fn shaping_type_refs(md: &rustclr_metadata::Metadata<'_>) -> HashMap<u32, ()> {
    let mut found = Vec::new();
    let mut whole = Vec::new();
    for row in 1..=md.row_count(TableId::TypeDef) {
        whole.extend(md.type_def(row).map(|t| t.extends).ok());
    }
    for row in 1..=md.row_count(TableId::InterfaceImpl) {
        whole.extend(md.interface_impl(row).map(|i| i.interface).ok());
    }
    for t in whole {
        match t.table() {
            Some(TableId::TypeSpec) => {
                if let Some(sig) = md.type_spec(t.row()).ok().and_then(|s| SignatureParser::new(s.signature).parse_type_spec().ok()) {
                    type_tokens_of(&sig, &mut found);
                }
            }
            _ => found.push(t),
        }
    }
    for row in 1..=md.row_count(TableId::Field) {
        if let Some(sig) = md.field(row).ok().and_then(|f| SignatureParser::new(f.signature).parse_field().ok()) {
            value_type_tokens_of(&sig, &mut found);
        }
    }
    found.into_iter().filter(|t| t.table() == Some(TableId::TypeRef)).map(|t| (t.row(), ())).collect()
}

/// The `TypeRef`s an assembly uses for more than an attribute on something.
/// What an `[UnsafeAccessor]` says (see `interp/accessor.rs`).
#[derive(Debug, Clone, Default)]
pub struct Accessor {
    /// `UnsafeAccessorKind`.
    pub kind: u8,
    /// The member's name, where it is not the method's own.
    pub name: Option<String>,
    /// `[UnsafeAccessorType]`: 0 for the result and then the parameters.
    pub types: Vec<(usize, String)>,
}

/// The `[UnsafeAccessor]` of the method at `row`, whose attributes are `marks`.
fn accessor_of(md: &rustclr_metadata::Metadata<'_>, row: u32) -> Option<Accessor> {
    fn text(b: &[u8]) -> Option<(String, usize)> {
        let (length, skip) = match *b.first()? {
            0xFF => return None,
            n if n & 0x80 == 0 => (n as usize, 1),
            n => (((n & 0x3F) as usize) << 8 | *b.get(1)? as usize, 2),
        };
        Some((String::from_utf8_lossy(b.get(skip..skip + length)?).into_owned(), skip + length))
    }
    let marks = |parent: Token, name: &str| -> Option<&[u8]> {
        (1..=md.row_count(TableId::CustomAttribute))
            .filter_map(|r| md.custom_attribute(r).ok())
            .find(|ca| ca.parent == parent && attribute_type_name(md, ca.constructor).as_deref() == Some(name))
            .map(|ca| ca.value)
    };
    let blob = marks(Token::new(TableId::MethodDef, row), "System.Runtime.CompilerServices.UnsafeAccessorAttribute")?;
    let mut found = Accessor { kind: *blob.get(2)?, ..Default::default() };
    // One named argument: 0x54 (a property), 0x0E (a string), its name, its value.
    if blob.get(6).is_some_and(|n| *n > 0) {
        let (_, at) = text(blob.get(10..)?)?;
        found.name = text(blob.get(10 + at..)?).map(|(name, _)| name);
    }
    for p in md.params_of(row).ok()? {
        let Ok(param) = md.param(p) else { continue };
        if let Some(blob) = marks(Token::new(TableId::Param, p), "System.Runtime.CompilerServices.UnsafeAccessorTypeAttribute") {
            found.types.extend(text(blob.get(2..)?).map(|(name, _)| (param.sequence as usize, name)));
        }
    }
    Some(found)
}

/// `Ns.Outer+Nested`.
fn nested_full_name(md: &rustclr_metadata::Metadata<'_>, nested: u32, enclosing_of: &HashMap<u32, u32>) -> ExecResult<String> {
    let mut names = Vec::new();
    let mut row = nested;
    // Bounded by the row count, so a cyclic table cannot spin here.
    for _ in 0..=md.row_count(TableId::TypeDef) {
        let td = md.type_def(row).map_err(ExecutionError::Metadata)?;
        match enclosing_of.get(&row) {
            Some(&outer) => {
                names.push(td.name.to_string());
                row = outer;
            }
            None => {
                names.push(td.full_name());
                break;
            }
        }
    }
    names.reverse();
    Ok(names.join("+"))
}

fn used_type_refs(image: &Image) -> HashMap<u32, ()> {
    let (md, pe, bytes) = (&image.metadata(), image.pe(), image.bytes());
    let mut found = Vec::new();
    let method = |sig: &rustclr_metadata::MethodSig, found: &mut Vec<Token>| {
        type_tokens_of(&sig.return_type, found);
        sig.params.iter().for_each(|p| type_tokens_of(p, found));
    };
    let marks: HashMap<u32, ()> = (1..=md.row_count(TableId::CustomAttribute))
        .filter_map(|row| md.custom_attribute(row).ok())
        .filter(|ca| ca.constructor.table() == Some(TableId::MemberRef))
        .map(|ca| (ca.constructor.row(), ()))
        .collect();
    for row in 1..=md.row_count(TableId::MemberRef) {
        let Ok(member) = md.member_ref(row) else { continue };
        if marks.contains_key(&row) {
            continue;
        }
        found.push(member.class);
        if let Ok(sig) = SignatureParser::new(member.signature).parse_method() {
            method(&sig, &mut found);
        } else if let Ok(sig) = SignatureParser::new(member.signature).parse_field() {
            type_tokens_of(&sig, &mut found);
        }
    }
    for row in 1..=md.row_count(TableId::MethodDef) {
        if let Some(sig) = md.method_def(row).ok().and_then(|m| SignatureParser::new(m.signature).parse_method().ok()) {
            method(&sig, &mut found);
        }
    }
    for row in 1..=md.row_count(TableId::TypeSpec) {
        if let Some(sig) = md.type_spec(row).ok().and_then(|s| SignatureParser::new(s.signature).parse_type_spec().ok()) {
            type_tokens_of(&sig, &mut found);
        }
    }
    for row in 1..=md.row_count(TableId::MethodSpec) {
        if let Some(args) = md.method_spec(row).ok().and_then(|s| SignatureParser::new(s.instantiation).parse_method_spec().ok()) {
            args.iter().for_each(|a| type_tokens_of(a, &mut found));
        }
    }
    for row in 1..=md.row_count(TableId::StandAloneSig) {
        if let Some(locals) = md.stand_alone_sig(row).ok().and_then(|s| SignatureParser::new(s.signature).parse_locals().ok()) {
            locals.locals.iter().for_each(|l| type_tokens_of(l, &mut found));
        }
    }
    for row in 1..=md.row_count(TableId::Field) {
        if let Some(sig) = md.field(row).ok().and_then(|f| SignatureParser::new(f.signature).parse_field().ok()) {
            type_tokens_of(&sig, &mut found);
        }
    }
    for row in 1..=md.row_count(TableId::MethodDef) {
        let Some(offset) = md.method_def(row).ok().filter(|m| m.rva != 0).and_then(|m| pe.rva_to_offset(m.rva).ok()) else { continue };
        let Some(body) = bytes.get(offset..).and_then(|b| rustclr_metadata::MethodBody::parse(b).ok()) else { continue };
        found.extend(body.exception_clauses.iter().filter_map(|c| match c.kind {
            rustclr_metadata::HandlerKind::Catch(t) => Some(t),
            _ => None,
        }));
    }
    let mut refs = shaping_type_refs(md);
    refs.extend(found.into_iter().filter(|t| t.table() == Some(TableId::TypeRef)).map(|t| (t.row(), ())));
    // `typeof`, a cast, a test, an array or a box in code. Bytes that only
    // look like one load an assembly too many.
    for b in bytes.windows(5).filter(|b| b[4] == 1 && matches!(b[0], 0xD0 | 0x74 | 0x75 | 0x8D | 0x8C | 0xA5 | 0x79 | 0x71 | 0x81 | 0xA3 | 0xA4)) {
        refs.insert(u32::from_le_bytes([b[1], b[2], b[3], 0]), ());
    }
    refs
}

/// The fields of `Regex`. The bindings use the first two; code from the regex
/// source generator writes the others too.
pub const REGEX_FIELDS: &[&str] = &["pattern", "roptions", "factory", "caps", "capnames", "capslist", "capsize", "internalMatchTimeout"];

/// A framework assembly the loader can pull in on demand.
#[derive(Clone)]
struct FrameworkOffer {
    /// The image's bytes; taken when it is loaded, so it loads once.
    source: OfferSource,
    /// Full names of the types it defines.
    types: Arc<NameList>,
    /// What a library assembly is called: a package of that name replaces it.
    library: Option<String>,
}

#[derive(Clone)]
enum OfferSource {
    Taken,
    Bytes(&'static [u8]),
    /// Reads and unpacks it. One of the assemblies .NET's library is made of.
    Library(LibraryReader),
}

/// A set of names in one string. There are thousands of them, looked up now and
/// then: a table of owned strings would cost every program twice the memory.
struct NameList {
    /// The names, a line each.
    text: alloc::boxed::Box<str>,
    /// Where each starts, in the order of the names.
    starts: Vec<u32>,
}

impl NameList {
    fn new(text: String) -> Self {
        let mut starts = Vec::with_capacity(text.split('\n').count());
        let mut at = 0u32;
        for line in text.split('\n') {
            if !line.is_empty() {
                starts.push(at);
            }
            at += line.len() as u32 + 1;
        }
        let mut list = NameList { text: text.into_boxed_str(), starts: Vec::new() };
        starts.sort_unstable_by(|a, b| list.name(*a).cmp(list.name(*b)));
        list.starts = starts;
        list
    }

    fn name(&self, start: u32) -> &str {
        let rest = &self.text[start as usize..];
        rest.split_once('\n').map_or(rest, |(name, _)| name)
    }

    fn contains(&self, name: &str) -> bool {
        self.starts.binary_search_by(|s| self.name(*s).cmp(name)).is_ok()
    }

    fn iter(&self) -> impl Iterator<Item = &str> {
        self.starts.iter().map(|s| self.name(*s))
    }
}

/// Gives the bytes of a library assembly.
pub type LibraryReader = Arc<dyn Fn() -> Option<Vec<u8>> + Send + Sync>;

impl FrameworkOffer {
    fn open(&self) -> bool {
        !matches!(self.source, OfferSource::Taken)
    }
}

/// `Uri`'s `static readonly` strings.
pub const URI_CONSTANTS: &[&str] = &[
    "SchemeDelimiter", "UriSchemeFile", "UriSchemeFtp", "UriSchemeFtps", "UriSchemeGopher", "UriSchemeHttp", "UriSchemeHttps", "UriSchemeMailto",
    "UriSchemeNetPipe", "UriSchemeNetTcp", "UriSchemeNews", "UriSchemeNntp", "UriSchemeSftp", "UriSchemeSsh", "UriSchemeTelnet", "UriSchemeWs", "UriSchemeWss",
];

impl Loader {
    /// Creates a loader with the framework contract pre-registered.
    pub fn new() -> Self {
        let mut loader = Loader {
            debug_info: HashMap::new(),
            registry: TypeRegistry::new(),
            assemblies: Vec::new(),
            by_name: HashMap::new(),
            hosted_libraries: Vec::new(),
            native_memory: Arc::default(),
            package_assemblies: alloc::collections::BTreeSet::new(),
            program_name: None,
            has_deps_json: false,
            supplied_assemblies: alloc::collections::BTreeSet::new(),
            search_paths: Vec::new(),
            #[cfg(feature = "std")]
            files: Some(Arc::new(crate::files::StdFiles)),
            #[cfg(not(feature = "std"))]
            files: None,
            primitives: HashMap::new(),
            // Placeholder; replaced by `install_core_types` below.
            core: CoreTypes {
                object: TypeId::INVALID,
                value_type: TypeId::INVALID,
                enum_type: TypeId::INVALID,
                string: TypeId::INVALID,
                array: TypeId::INVALID,
                void: TypeId::INVALID,
                delegate: TypeId::INVALID,
                multicast_delegate: TypeId::INVALID,
                exception: TypeId::INVALID,
                type_handle: TypeId::INVALID,
            },
            bcl: AssemblyId(0),
            statics: SharedStatics::default(),
            thread_static_defaults: HashMap::new(),
            thread_values: core::cell::RefCell::new(HashMap::new()),
            interned_calls: HashMap::new(),
            generic_constructions: HashMap::new(),
            open_bases: HashMap::new(),
            array_types: HashMap::new(),
            grid_types: HashMap::new(),
            by_ref_types: HashMap::new(),
            type_parameters: HashMap::new(),
            method_parameters: HashMap::new(),
            parameter_owners: HashMap::new(),
            assignable: HashMap::new(),
            framework_offers: Vec::new(),
            loading_offer: false,
            offers_begun: Vec::new(),
            missing_types: HashMap::new(),
            own_assemblies: Vec::new(),
            method_instantiations: HashMap::new(),
            interface_method_opens: HashMap::new(),
            unlaid: Vec::new(),
            circular_shapes: Vec::new(),
            native_arguments: HashMap::new(),
            native_opens: HashMap::new(),
            stand_ins: HashMap::new(),
            stand_in_fields: HashMap::new(),
            own_overrides: HashMap::new(),
            loose_natives: HashMap::new(),
            framework_members: HashMap::new(),
            module_initialisers: Vec::new(),
            framework_tokens: None,
            #[cfg(feature = "threads")]
            growth: Default::default(),
            #[cfg(feature = "threads")]
            applied: 0,
            logged_methods: 0,
            image_error: None,
            applying: false,
        };
        loader.install_core_types();
        loader
    }

    pub fn core(&self) -> CoreTypes {
        self.core
    }

    pub fn bcl_assembly(&self) -> AssemblyId {
        self.bcl
    }

    #[cfg(feature = "std")]
    pub fn add_search_path(&mut self, path: impl Into<PathBuf>) {
        self.search_paths.push(path.into().to_string_lossy().into_owned());
    }

    /// Says where the files of programs are, for a host whose files are not
    /// those of `std`.
    pub fn set_program_files(&mut self, files: Arc<dyn crate::files::ProgramFiles>) {
        self.files = Some(files);
    }

    /// Loads an assembly by simple name, searching the registered paths.
    ///
    /// This is what `Assembly.Load("Foo")` needs, and it is the one part of
    /// reflection that cannot exist without files: a microcontroller, where an
    /// assembly arrives as bytes, has nowhere to look for a second one.
    ///
    /// Returns the already-loaded id when the name is one this loader has seen,
    /// so loading twice is idempotent rather than duplicating every type.
    pub fn load_by_name(&mut self, name: &str) -> ExecResult<AssemblyId> {
        match self.by_name.get(name) {
            Some(existing) => Ok(*existing),
            None => self.load_as_growth(Growth::Named(name.into())),
        }
    }

    fn load_by_name_now(&mut self, name: &str) -> ExecResult<AssemblyId> {
        // Beside an assembly already loaded first, then the registered search
        // paths. A program that references a library almost always ships it in
        // the same directory, and looking there first means the common case
        // needs no configuration at all.
        if let Some(files) = self.files.clone().filter(|_| !name.contains(['/', '\\'])) {
            let mut roots: Vec<String> = Vec::new();
            for assembly in &self.assemblies {
                let folder = assembly.location.as_deref().map(|file| crate::files::split(file).0);
                if let Some(folder) = folder.filter(|f| !roots.iter().any(|r| r == f)) {
                    roots.push(folder.into());
                }
            }
            roots.extend(self.search_paths.iter().cloned());
            if let Some(file) = roots.iter().find_map(|root| files.find(root, name)) {
                return self.load_program(&file);
            }
        }
        Err(ExecutionError::MissingImplementation(format!(
            "assembly `{name}` was not found beside the loaded assemblies or on any search path"
        )))
    }

    /// The folders a program's native libraries may be in: that of `from`
    /// first, then those of everything else that is loaded.
    pub fn program_folders(&self, from: Option<AssemblyId>) -> Vec<String> {
        let first = from.and_then(|a| self.assemblies.get(a.index()));
        let mut folders: Vec<String> = Vec::new();
        for assembly in first.into_iter().chain(&self.assemblies) {
            if let Some((folder, _)) = assembly.location.as_deref().map(crate::files::split) {
                if !folders.iter().any(|f| f == folder) {
                    folders.push(folder.into());
                }
            }
        }
        folders
    }

    /// Whether the host has this file.
    pub fn is_program_file(&self, path: &str) -> bool {
        self.files.as_ref().is_some_and(|f| f.is_file(path))
    }

    pub fn assemblies(&self) -> impl Iterator<Item = &LoadedAssembly> + '_ {
        self.assemblies.iter().map(|a| &**a)
    }

    /// The `[DebuggerDisplay]` strings of an assembly, by type token.
    pub fn debugger_displays(&self, id: AssemblyId) -> Option<&HashMap<u32, String>> {
        self.assemblies.get(id.index()).map(|a| &a.debugger_displays)
    }

    /// Whether the author asked debuggers not to list this member.
    pub fn is_debugger_hidden(&self, owner: TypeId, name: &str) -> bool {
        self.assemblies.iter().any(|a| a.debugger_hidden.iter().any(|(t, n)| *t == owner && n == name))
    }

    /// Says which file an assembly that arrived as bytes is.
    pub fn set_location(&mut self, id: AssemblyId, path: &str) {
        if let Some(assembly) = self.assemblies.get_mut(id.index()) {
            Arc::make_mut(assembly).location = Some(path.to_string());
        }
    }

    pub fn assembly(&self, id: AssemblyId) -> &LoadedAssembly {
        &self.assemblies[id.index()]
    }

    /// The assembly a method or type came from, when it came from one at all.
    ///
    /// The loader pre-registers the framework types natively, and those carry
    /// an `AssemblyId` that indexes no loaded assembly — there are no metadata
    /// tables behind `System.Object`. Anything that wants an assembly in order
    /// to resolve a *token* has to cope with that, because a native method has
    /// no tokens to resolve.
    pub fn assembly_opt(&self, id: AssemblyId) -> Option<&LoadedAssembly> {
        self.assemblies.get(id.index()).map(|a| &**a)
    }

    pub fn find_assembly(&self, name: &str) -> Option<AssemblyId> {
        self.by_name.get(name).copied()
    }

    pub fn primitive_type(&self, p: Primitive) -> TypeId {
        self.primitives[&p]
    }

    // -- static field storage ------------------------------------------------

    /// Reads a static field.
    ///
    /// Returns a *value*, not a borrow. Static storage is shared between every
    /// thread running managed code — `Counter.Total` is one slot however many
    /// threads reach it, which is what C# means by `static` — so it lives
    /// behind a lock and nothing may hold a reference into it. That is the same
    /// bargain [`crate::gc::SharedHeap`] makes, for the same reason.
    pub fn static_value(&self, field: FieldId) -> Value {
        // One emptiness check when no field is `[ThreadStatic]`, which is
        // nearly every program.
        if !self.thread_static_defaults.is_empty() {
            if let Some(default) = self.thread_static_defaults.get(&(field.index() as u32)) {
                return self
                    .thread_values
                    .borrow()
                    .get(&(field.index() as u32))
                    .cloned()
                    .unwrap_or_else(|| default.clone());
            }
        }
        let v = self
            .statics
            .lock()
            .get(field.index())
            .cloned()
            .unwrap_or(Value::Null);
        if !matches!(v, Value::Null) {
            return v;
        }
        // A struct-typed static nothing has assigned (`static readonly
        // SKColor Empty = default;` compiles to no store at all) is its zero
        // struct, not null: a field read through it would otherwise throw.
        // Its type may not have been loaded when the slot was made, so the
        // zero is built here, on first read, and kept.
        if matches!(
            self.registry.field(field).signature.unwrap_modifiers(),
            TypeSig::ValueType(_) | TypeSig::GenericInst { .. }
        ) {
            let zero = self.zero_of_field(field, 0);
            if !matches!(zero, Value::Null) {
                self.init_static(field, zero.clone());
                return zero;
            }
        }
        v
    }

    /// Where a static field lives, for a compiled tier that reads and writes
    /// it in place. `None` for a `[ThreadStatic]` field, which has no one place.
    ///
    /// Good until static storage grows, which only loading a type does: a tier
    /// asks again for every call it runs.
    pub fn static_slot(&self, field: FieldId) -> Option<*mut Value> {
        if self.thread_static_defaults.contains_key(&(field.index() as u32)) {
            return None;
        }
        let mut statics = self.statics.lock();
        if statics.len() <= field.index() {
            statics.resize(field.index() + 1, Value::Null);
        }
        Some(&mut statics[field.index()] as *mut Value)
    }

    /// The value a static has before anything assigns it. Every thread's copy
    /// of the loader comes by here when it learns of a type, and by then the
    /// thread that loaded it may have run the initialiser: what is there stays.
    fn init_static(&self, field: FieldId, value: Value) {
        if self.is_thread_static(field) {
            return self.set_static(field, value);
        }
        let mut statics = self.statics.lock();
        if statics.len() <= field.index() {
            statics.resize(field.index() + 1, Value::Null);
        }
        if matches!(statics[field.index()], Value::Null) {
            statics[field.index()] = value;
        }
    }

    /// Writes a static field. `&self`, because the storage is shared.
    pub fn set_static(&self, field: FieldId, value: Value) {
        if !self.thread_static_defaults.is_empty()
            && self.thread_static_defaults.contains_key(&(field.index() as u32))
        {
            self.thread_values.borrow_mut().insert(field.index() as u32, value);
            return;
        }
        let mut statics = self.statics.lock();
        if statics.len() <= field.index() {
            statics.resize(field.index() + 1, Value::Null);
        }
        statics[field.index()] = value;
    }

    /// Hands every static's handles to the collector.
    pub fn static_roots(&self, out: &mut Vec<Handle>) {
        for v in self.statics.lock().iter() {
            v.trace_handles(out);
        }
        self.thread_roots(out);
        for v in self.thread_static_defaults.values() {
            v.trace_handles(out);
        }
    }

    /// This thread's `[ThreadStatic]` values. Every thread hands in its own,
    /// one that waits for work too: nobody else knows them.
    pub fn thread_roots(&self, out: &mut Vec<Handle>) {
        for v in self.thread_values.borrow().values() {
            v.trace_handles(out);
        }
    }

    /// Whether a static field has one value per thread.
    pub fn is_thread_static(&self, field: FieldId) -> bool {
        self.thread_static_defaults.contains_key(&(field.index() as u32))
    }

    fn ensure_static_slot(&mut self, field: FieldId) {
        let mut statics = self.statics.lock();
        if statics.len() <= field.index() {
            statics.resize(field.index() + 1, Value::Null);
        }
    }

    // -- core type installation ---------------------------------------------

    fn install_core_types(&mut self) {
        let bcl = AssemblyId(0);
        self.bcl = bcl;
        self.assemblies.push(Arc::new(LoadedAssembly {
            id: bcl,
            name: "RustBCL".into(),
            version: "0.1.0.0".into(),
            // Synthetic: there is no file, and saying so is better than
            // inventing `RustBCL.dll` for something that was never on disk.
            module_name: "<RustBCL>".into(),
            #[cfg(feature = "std")]
            path: None,
            location: None,
            user_strings: Vec::new(),
            type_by_row: RowMap::new(),
            method_by_row: RowMap::new(),
            field_by_row: RowMap::new(),
            type_ref_by_row: RowMap::new(),
            missing_type_refs: HashMap::new(),
            late: None,
            member_ref_by_row: RowMap::new(),
            property_by_row: RowMap::new(),
            call_sites: HashMap::new(),
            field_ref_by_row: RowMap::new(),
            field_ref_signature: RowMap::new(),
            method_spec_by_row: RowMap::new(),
            method_spec_open: RowMap::new(),
            unresolved_members: HashMap::new(),
            resources: Vec::new(),
            unresolved_method_shapes: HashMap::new(),
            unresolved_method_specs: HashMap::new(),
            method_impls: HashMap::new(),
            overridden_defaults: alloc::collections::BTreeSet::new(),
            method_impl_args: HashMap::new(),
            attributes: HashMap::new(),
            nullable: Vec::new(),
            nullable_flags: Vec::new(),
            nullable_constructors: Vec::new(),
            type_specs: RowMap::new(),
            vector_specs: RowMap::new(),
            interface_specs: HashMap::new(),
            base_specs: HashMap::new(),
            param_defaults: HashMap::new(),
            field_strings: HashMap::new(),
            param_rows: HashMap::new(),
            type_flags: RowMap::new(),
            param_flags: HashMap::new(),
            native: None,
            generic_param_names: HashMap::new(),
            generic_param_flags: HashMap::new(),
            accessors: HashMap::new(),
            generic_param_constraints: HashMap::new(),
            param_arrays: Default::default(),
            extension_methods: HashMap::new(),
            flags_enums: HashMap::new(),
            from_memory: false,
            state_machines: HashMap::new(),
            debugger_displays: HashMap::new(),
            debugger_hidden: Vec::new(),
            generic_instances: HashMap::new(),
            member_ref_owner: RowMap::new(),
            member_ref_open_class: RowMap::new(),
            method_spec_refs: RowMap::new(),
            made_class: HashMap::new(),
            interface_class: HashMap::new(),
            md_array_refs: RowMap::new(),
            member_ref_type_args: RowMap::new(),
            field_data: HashMap::new(),
            entry_point: None,
            references: Vec::new(),
        }));
        self.by_name.insert("RustBCL".into(), bcl);

        // Synthetic tokens keep the (assembly, token) key unique.
        let mut next_token = 1u32;
        let mut synth = move || {
            let t = Token::new(TableId::TypeDef, next_token);
            next_token += 1;
            t
        };

        let object = self.add_native_type("System", "Object", TypeKind::Class, None, synth());
        self.core.object = object;

        let value_type =
            self.add_native_type("System", "ValueType", TypeKind::Class, Some(object), synth());
        let enum_type =
            self.add_native_type("System", "Enum", TypeKind::Class, Some(value_type), synth());
        let string =
            self.add_native_type("System", "String", TypeKind::String, Some(object), synth());
        // `string.Empty`: a static slot RustBCL fills from a native class constructor.
        self.add_native_static_field(string, "Empty", synth());
        let array =
            self.add_native_type("System", "Array", TypeKind::Class, Some(object), synth());
        let void =
            self.add_native_type("System", "Void", TypeKind::Primitive, Some(value_type), synth());
        let delegate =
            self.add_native_type("System", "Delegate", TypeKind::Class, Some(object), synth());
        let multicast = self.add_native_type(
            "System",
            "MulticastDelegate",
            TypeKind::Delegate,
            Some(delegate),
            synth(),
        );
        // The message is a real slot, so a program's own exception type lays
        // its fields out after it. Without the slot, the message and the
        // subclass's first field shared slot 0, and `e.Message` read back
        // whatever the constructor assigned last — an int, an empty string.
        // The inner exception is a slot for the same reason: kept past the
        // declared fields, it landed on a subclass's first field, so
        // `base(message, inner)` in a program's own exception lost `inner`
        // the moment its constructor assigned that field.
        let bcl = self.bcl;
        let exception = self.add_native_type_with_fields_of_kind(
            "System",
            "Exception",
            TypeKind::Class,
            Some(object),
            synth(),
            &["_message", "_innerException", "_stackTrace", "_more"],
            bcl,
        );
        let type_handle = self.add_native_type(
            "System",
            "RuntimeTypeHandle",
            TypeKind::ValueType,
            Some(value_type),
            synth(),
        );

        self.core = CoreTypes {
            object,
            value_type,
            enum_type,
            string,
            array,
            void,
            delegate,
            multicast_delegate: multicast,
            exception,
            type_handle,
        };

        // Primitives, each a value type deriving from System.ValueType.
        for p in [
            Primitive::Boolean,
            Primitive::Char,
            Primitive::SByte,
            Primitive::Byte,
            Primitive::Int16,
            Primitive::UInt16,
            Primitive::Int32,
            Primitive::UInt32,
            Primitive::Int64,
            Primitive::UInt64,
            Primitive::Single,
            Primitive::Double,
            Primitive::IntPtr,
            Primitive::UIntPtr,
        ] {
            let full = p.full_name();
            let (ns, name) = full.rsplit_once('.').unwrap_or(("", full));
            let id = self.add_native_type(ns, name, TypeKind::Primitive, Some(value_type), synth());
            self.registry.ty_mut(id).primitive = Some(p);
            self.primitives.insert(p, id);
        }
        self.primitives.insert(Primitive::Void, void);
        self.registry.ty_mut(void).primitive = Some(Primitive::Void);

        // Exception types the runtime raises itself, with .NET's hierarchy, so
        // `catch (ArgumentException)` also catches an ArgumentOutOfRangeException
        // the runtime throws, and `catch (ArithmeticException)` a DivideByZero.
        // Each entry names its base, which comes earlier in the list.
        let mut exceptions: Vec<(&str, TypeId)> = vec![("Exception", exception)];
        for (name, base) in [
            ("SystemException", "Exception"),
            ("ApplicationException", "Exception"),
            ("NullReferenceException", "SystemException"),
            ("IndexOutOfRangeException", "SystemException"),
            ("InvalidCastException", "SystemException"),
            ("ArithmeticException", "SystemException"),
            ("DivideByZeroException", "ArithmeticException"),
            ("OverflowException", "ArithmeticException"),
            ("OutOfMemoryException", "SystemException"),
            ("StackOverflowException", "SystemException"),
            ("ArgumentException", "SystemException"),
            ("ArgumentNullException", "ArgumentException"),
            ("ArgumentOutOfRangeException", "ArgumentException"),
            ("InvalidOperationException", "SystemException"),
            ("NotSupportedException", "SystemException"),
            ("NotImplementedException", "SystemException"),
            ("FormatException", "SystemException"),
            ("TypeLoadException", "SystemException"),
            ("TypeInitializationException", "SystemException"),
            ("EntryPointNotFoundException", "TypeLoadException"),
            ("DllNotFoundException", "TypeLoadException"),
            ("MemberAccessException", "SystemException"),
            ("MissingMemberException", "MemberAccessException"),
            ("MissingMethodException", "MissingMemberException"),
            ("MissingFieldException", "MissingMemberException"),
        ] {
            let parent = exceptions.iter().find(|(n, _)| *n == base).map(|(_, id)| *id).unwrap_or(exception);
            let id = self.add_native_type("System", name, TypeKind::Class, Some(parent), synth());
            exceptions.push((name, id));
        }
        let system_exception = exceptions.iter().find(|(n, _)| *n == "SystemException").map(|(_, id)| *id).unwrap_or(exception);
        let io_exception = self.add_native_type("System.IO", "IOException", TypeKind::Class, Some(system_exception), synth());
        for name in ["FileNotFoundException", "DirectoryNotFoundException"] {
            self.add_native_type("System.IO", name, TypeKind::Class, Some(io_exception), synth());
        }
        self.add_native_type("System", "UnauthorizedAccessException", TypeKind::Class, Some(system_exception), synth());
        // `catch (KeyNotFoundException)` around a dictionary read is ordinary
        // code, and it only catches if the type exists under its real name.
        self.add_native_type(
            "System.Collections.Generic",
            "KeyNotFoundException",
            TypeKind::Class,
            Some(system_exception),
            synth(),
        );
        self.add_native_type("System", "TimeoutException", TypeKind::Class, Some(system_exception), synth());
        self.add_native_type("System.Threading", "SynchronizationLockException", TypeKind::Class, Some(system_exception), synth());
        let invalid_operation = exceptions
            .iter()
            .find(|(n, _)| *n == "InvalidOperationException")
            .map(|(_, id)| *id)
            .unwrap_or(exception);
        self.add_native_type("System", "ObjectDisposedException", TypeKind::Class, Some(invalid_operation), synth());

        // Non-generic framework delegates. `new Thread(() => …)` allocates a
        // `ThreadStart` first, so the delegate type has to resolve before the
        // thread does.
        for (namespace_name, name) in [
            ("System.Threading", "ThreadStart"),
            ("System.Threading", "ParameterizedThreadStart"),
            ("System.Threading", "WaitCallback"),
            ("System", "Action"),
            ("System", "EventHandler"),
        ] {
            self.add_native_type(
                namespace_name,
                name,
                TypeKind::Delegate,
                Some(multicast),
                synth(),
            );
        }

        // Framework interfaces. `using` compiles to a `callvirt` on
        // `IDisposable::Dispose`, so the interface must resolve even though the
        // implementation always lives on the user's type.
        for name in [
            "IDisposable",
            "IAsyncDisposable",
            "IFormattable",
            "ICloneable",
            "IComparable",
            // `value is IConvertible c` then `c.ToType(t, culture)`: Avalonia's
            // value converter. Primitives, strings and enums implement it
            // (`builtin_implements`); the calls are natives (gaps.rs).
            "IConvertible",
        ] {
            self.add_native_type("System", name, TypeKind::Interface, None, synth());
        }
        // Any tuple, by position: `builtin_implements` says which types are one.
        self.add_native_type("System.Runtime.CompilerServices", "ITuple", TypeKind::Interface, None, synth());

        // Framework types RustBCL implements natively. They carry no fields
        // here; their behaviour lives in the native method table.
        for (ns, name) in [
            ("System", "Console"),
            ("System", "Math"),
            ("System", "MathF"),
            ("System", "Convert"),
            ("System", "Environment"),
            ("System", "AppContext"),
            ("System", "DateTime"),
            ("System", "TimeSpan"),
            ("System", "Guid"),
            ("System", "Random"),
            ("System", "Type"),
            ("System", "Activator"),
            ("System", "GC"),
            ("System", "Buffer"),
            ("System.Text", "StringBuilder"),
            ("System.Diagnostics", "Debug"),
            ("System.Threading", "Thread"),
            ("System.Threading", "Monitor"),
            ("System.Threading", "Interlocked"),
            ("System.Threading", "Volatile"),
            ("System.IO", "File"),
            ("System.IO", "Directory"),
            ("System.IO", "Path"),
            ("System.Runtime.CompilerServices", "RuntimeHelpers"),
            ("System", "OperatingSystem"),
            ("System.Threading", "ThreadPool"),
            // The type C# 10+ compiles every interpolated string through.
            ("System.Runtime.CompilerServices", "DefaultInterpolatedStringHandler"),
            // `sb.Append($"...")` appends through this nested handler.
            ("System.Text", "StringBuilder+AppendInterpolatedStringHandler"),
            // `foreach (var chunk in sb.GetChunks())` (Roslyn hashes text this
            // way). A class here, like the collection enumerators.
            ("System.Text", "StringBuilder+ChunkEnumerator"),
            // Ranges and indices: `a[^1]` and `a[1..4]`.
            ("System", "Index"),
            ("System", "Range"),
        ] {
            let kind = if matches!(
                name,
                "DateTime"
                    | "TimeSpan"
                    | "Guid"
                    | "DefaultInterpolatedStringHandler"
                    | "StringBuilder+AppendInterpolatedStringHandler"
                    | "Index"
                    | "Range"
            ) {
                TypeKind::ValueType
            } else {
                TypeKind::Class
            };
            let base = if kind == TypeKind::ValueType { value_type } else { object };
            self.add_native_type(ns, name, kind, Some(base), synth());
        }

        // The natives keep an encoding's code page and fallbacks in these
        // slots; a program's own `class X : Encoding` has its fields after them.
        self.add_native_type_with_fields_of_kind(
            "System.Text",
            "Encoding",
            TypeKind::Class,
            Some(object),
            synth(),
            &["codePage", "how", "encoderFallback", "decoderFallback"],
            self.bcl,
        );

        // Tuples. `(3, 9)` compiles to `ValueTuple`2`, whose elements are read
        // with `ldfld Item1` / `ldfld Item2` — so these need real field slots.
        for arity in 1..=8usize {
            // The eighth is the tuple of the ones after it.
            let names: Vec<String> = (1..=arity).map(|i| if i == 8 { "Rest".into() } else { format!("Item{i}") }).collect();
            let borrowed: Vec<&str> = names.iter().map(String::as_str).collect();
            self.add_native_type_with_fields(
                "System",
                &format!("ValueTuple`{arity}"),
                Some(value_type),
                synth(),
                &borrowed,
                bcl,
            );
        }
        self.add_native_type("System", "ValueTuple", TypeKind::ValueType, Some(value_type), synth());

        // `int?` and friends. The layout mirrors the real one: a flag and a
        // payload, so `initobj` zeroes it to "no value" exactly as .NET does.
        self.add_native_type_with_fields(
            "System",
            "Nullable`1",
            Some(value_type),
            synth(),
            &["hasValue", "value"],
            bcl,
        );

        // `ReadOnlySpan<char>`, and only far enough for string building.
        //
        // Registering the type is what lets a `MemberRef` mentioning it
        // *resolve*: `s + c` compiles to
        // `String.Concat(ReadOnlySpan<char>, ReadOnlySpan<char>)`, and without
        // a type of this name the whole member reference fails long before any
        // native implementation is consulted.
        //
        // A span is *either* a string — the original representation, still
        // used for the `s + c` concatenation path, where the string is the
        // span — or a window onto an array: these three slots. Two shapes
        // under one type because they are two genuinely different things a
        // span can be over, and the array one cannot be a string.
        //
        // What is still absent is a span over anything that is not a managed
        // object: `stackalloc` needs raw memory, which this runtime has no
        // representation for. See `docs/limitations.md`.
        // `Memory<T>` is the same window as a span and is *not* a ref struct,
        // so it can live in a field or be awaited. Nothing here distinguishes
        // them: the difference is a compile-time restriction on where a span
        // may be stored, and Roslyn has already enforced it by the time any of
        // this runs.
        for name in ["ReadOnlySpan`1", "Span`1", "ReadOnlyMemory`1", "Memory`1"] {
            self.add_native_type_with_fields(
                "System",
                name,
                Some(value_type),
                synth(),
                &["_source", "_start", "_length", "_width"],
                bcl,
            );
        }

        self.register_generic_collections(&mut synth, object, bcl);
    }

    /// Registers the generic collection surface.
    ///
    /// These are the types almost every real C# program reaches for, and none
    /// of them can be *managed* code here: their bodies live in CoreLib, which
    /// this runtime does not load. So each is a native type whose storage is an
    /// ordinary managed array — which means the collector traces the elements
    /// with no special case, and a `List<int>` costs one `Value` per element
    /// rather than a boxed object.
    ///
    /// Generic arity is recorded but not instantiated: `List<int>` and
    /// `List<string>` share one `RuntimeType`. That is sound *here* because the
    /// storage is `Value`, which already carries its own shape — an `I32` slot
    /// and an `Obj` slot are distinguishable without a type argument.
    fn register_generic_collections(
        &mut self,
        synth: &mut impl FnMut() -> Token,
        object: TypeId,
        bcl: AssemblyId,
    ) {
        const GENERIC: &str = "System.Collections.Generic";

        // Interfaces. A `foreach` over an `IEnumerable<T>`-typed variable, and
        // the `IEqualityComparer<T>` a generated record `Equals` reaches for,
        // both need the interface itself to resolve before dispatch can run.
        for (ns, name, arity) in [
            (GENERIC, "IEnumerable`1", 1),
            (GENERIC, "IEnumerator`1", 1),
            (GENERIC, "ICollection`1", 1),
            (GENERIC, "IList`1", 1),
            (GENERIC, "IReadOnlyCollection`1", 1),
            (GENERIC, "IReadOnlyList`1", 1),
            (GENERIC, "ISet`1", 1),
            (GENERIC, "IDictionary`2", 2),
            (GENERIC, "IReadOnlyDictionary`2", 2),
            (GENERIC, "IEqualityComparer`1", 1),
            (GENERIC, "IComparer`1", 1),
            ("System.Collections", "IEnumerable", 0),
            ("System.Collections", "IEnumerator", 0),
            ("System.Collections", "ICollection", 0),
            ("System.Collections", "IList", 0),
            ("System.Collections", "IStructuralEquatable", 0),
            ("System", "IEquatable`1", 1),
            ("System", "IComparable`1", 1),
        ] {
            let id = self.add_native_type(ns, name, TypeKind::Interface, None, synth());
            self.registry.ty_mut(id).generic_param_count = arity;
        }

        // The collections themselves, each with the field slots its native
        // implementation stores through.
        //
        // `Dictionary` and `HashSet` carry a bucket table and a chain array
        // beside their entries so lookup is a hash probe, not a scan. Keeping
        // those as managed `int[]`s costs nothing and keeps every byte of a
        // collection's state on the traced heap.
        for (name, arity, fields) in [
            ("List`1", 1u32, &["_items"][..]),
            ("Queue`1", 1, &["_items", "_head", "_version"]),
            ("Stack`1", 1, &["_items", "_head", "_version"]),
            ("HashSet`1", 1, &["_buckets", "_next", "_items", "_comparer", "_free", "_holes", "_version"]),
            ("Dictionary`2", 2, &["_buckets", "_next", "_keys", "_comparer", "_free", "_holes", "_version", "_values", "_keyView", "_valueView"]),
        ] {
            let id = self.add_native_type_with_fields_of_kind(
                GENERIC,
                name,
                TypeKind::Class,
                Some(object),
                synth(),
                fields,
                bcl,
            );
            self.registry.ty_mut(id).generic_param_count = arity;
        }

        // `ReadOnlyCollection<T>` is a `List<T>` here, which is what
        // `List.AsReadOnly()` and `AggregateException.InnerExceptions` hand
        // back. Declaring it a subclass lets a member reference on it — `Count`,
        // the indexer, `GetEnumerator` — resolve to the list's own natives. No
        // mutator is reachable through it: C# only lets a program call what
        // `ReadOnlyCollection` declares.
        if let Some(list) = self.registry.find_type_by_name("System.Collections.Generic.List`1") {
            let id = self.add_native_type(
                "System.Collections.ObjectModel",
                "ReadOnlyCollection`1",
                TypeKind::Class,
                Some(list),
                synth(),
            );
            self.registry.ty_mut(id).generic_param_count = 1;
        }

        // `Dictionary<K,V>.Keys` and `.Values` are views, not copies: each
        // holds only its source, so a change to the dictionary is visible
        // through a view already taken — as it is on .NET.
        for name in ["Dictionary`2+KeyCollection", "Dictionary`2+ValueCollection"] {
            let id = self.add_native_type_with_fields_of_kind(
                GENERIC,
                name,
                TypeKind::Class,
                Some(object),
                synth(),
                &["_source"],
                bcl,
            );
            self.registry.ty_mut(id).generic_param_count = 2;
        }

        // Enumerators. On .NET each of these is a mutable struct, and `foreach`
        // holds it in a local it takes the address of. Here they are classes:
        // the local then holds a reference, `ldloca` produces a managed pointer
        // to that local, and the native `MoveNext` writes its position to the
        // heap object rather than back through the pointer. The observable
        // behaviour is the same for `foreach`, which is the only way C# lets
        // you obtain one.
        for owner in [
            "List`1",
            "Queue`1",
            "Stack`1",
            "HashSet`1",
            "Dictionary`2",
            "Dictionary`2+KeyCollection",
            "Dictionary`2+ValueCollection",
        ] {
            self.add_native_type_with_fields_of_kind(
                GENERIC,
                &format!("{owner}+Enumerator"),
                TypeKind::Class,
                Some(object),
                synth(),
                &["_source", "_index", "_current", "_version"],
                bcl,
            );
        }

        // `KeyValuePair<K,V>` is likewise a class here. `foreach` over a
        // dictionary assigns it with `stloc` and reads it through `get_Key` and
        // `get_Value`, none of which can tell the difference.
        let kvp = self.add_native_type_with_fields_of_kind(
            GENERIC,
            "KeyValuePair`2",
            TypeKind::Class,
            Some(object),
            synth(),
            &["key", "value"],
            bcl,
        );
        self.registry.ty_mut(kvp).generic_param_count = 2;

        // The default comparers. A record's compiler-generated `Equals` calls
        // `EqualityComparer<T>.Default` once per field, so the instance is
        // cached in a static slot rather than reallocated on every comparison.
        for (name, arity) in [("EqualityComparer`1", 1u32), ("Comparer`1", 1)] {
            let id = self.add_native_type(GENERIC, name, TypeKind::Class, Some(object), synth());
            self.registry.ty_mut(id).generic_param_count = arity;
            self.add_native_static_field(id, DEFAULT_COMPARER_FIELD, synth());
        }

        self.register_linq(synth, object);
        let value_type = self.core.value_type;
        self.register_tasks(synth, object, value_type);
        self.register_reflection(synth, object, value_type);
    }

    /// Registers the reflection surface.
    ///
    /// `System.Type` carries one field: the id of the runtime type it
    /// describes. That is what turns `typeof(T)` from a name into an object
    /// with a base type, members and an identity — and the interpreter interns
    /// one instance per type, so `typeof(int) == typeof(int)` is reference
    /// equality as .NET guarantees.
    fn register_reflection(
        &mut self,
        synth: &mut impl FnMut() -> Token,
        object: TypeId,
        value_type: TypeId,
    ) {
        const REFLECT: &str = "System.Reflection";

        // `System.Type` is already registered without fields; give it the slot
        // it needs by replacing the registration.
        if let Some(existing) = self.registry.find_type_by_name("System.Type") {
            let field_token = Token::new(TableId::Field, 0xFFFF);
            let field_id = self.registry.add_field(
                FieldInfo {
                    id: FieldId::INVALID,
                    name: "_id".to_string(),
                    declaring_type: existing,
                    token: field_token,
                    signature: TypeSig::I4,
                    field_type: TypeId::INVALID,
                    is_static: false,
                    is_literal: false,
                    flags: 0x6,
                    slot: 0,
                    offset: None,
                    constant: None,
                },
                self.bcl,
            );
            self.registry.ty_mut(existing).instance_fields.push(field_id);
        }

        // A member handle is the same shape: the id of what it describes, plus
        // the type it was reached through.
        //
        // `MemberInfo` comes first because `System.Type` derives from it — that
        // is what makes `typeof(T).Name` a virtual call on `MemberInfo`, and
        // the hierarchy has to say so or dispatch resolves to the wrong body.
        // `Assembly` and `Module` hold an assembly id and nothing else. They
        // are separate types because `Type.Assembly` and `Type.Module` are
        // separate properties in C#, and a program that asks for one and gets
        // the other would compile and then misbehave.
        for name in ["Assembly", "Module"] {
            self.add_native_type_with_fields_of_kind(
                REFLECT,
                name,
                TypeKind::Class,
                Some(object),
                synth(),
                &["_assembly"],
                self.bcl,
            );
        }

        for name in ["MemberInfo", "MethodInfo", "ConstructorInfo", "FieldInfo", "PropertyInfo", "EventInfo", "ParameterInfo"] {
            self.add_native_type_with_fields_of_kind(
                REFLECT,
                name,
                TypeKind::Class,
                Some(object),
                synth(),
                &["_id", "_declaring"],
                self.bcl,
            );
        }
        if let (Some(type_type), Some(member_info)) = (
            self.registry.find_type_by_name("System.Type"),
            self.registry.find_type_by_name("System.Reflection.MemberInfo"),
        ) {
            self.registry.ty_mut(type_type).base = Some(member_info);
        }

        // `TypeInfo` (what `GetTypeInfo()` returns) derives from `Type`; here
        // the type object serves as its own TypeInfo, as on .NET Core.
        if let Some(type_type) = self.registry.find_type_by_name("System.Type") {
            self.add_native_type(REFLECT, "TypeInfo", TypeKind::Class, Some(type_type), synth());
            self.add_native_type(REFLECT, "IntrospectionExtensions", TypeKind::Class, Some(object), synth());
        }
        // A program may derive from ParameterInfo and say what it is itself, in
        // the fields .NET has for that. They follow the two of our own.
        if let Some(parameter) = self.registry.find_type_by_name("System.Reflection.ParameterInfo") {
            let token = synth();
            for (n, name) in ["AttrsImpl", "ClassImpl", "DefaultValueImpl", "MemberImpl", "NameImpl", "PositionImpl"].into_iter().enumerate() {
                let field = FieldInfo {
                    id: FieldId::INVALID,
                    name: name.to_string(),
                    declaring_type: parameter,
                    token: Token::new(TableId::Field, token.row() * 16 + n as u32 + 1),
                    signature: TypeSig::Object,
                    field_type: TypeId::INVALID,
                    is_static: false,
                    is_literal: false,
                    flags: 0x4,
                    slot: n as u32 + 2,
                    offset: None,
                    constant: None,
                };
                let id = self.registry.add_field(field, self.bcl);
                self.registry.ty_mut(parameter).instance_fields.push(id);
            }
        }
        for name in ["Assembly", "Module", "MethodBase", "ParameterInfo", "Binder"] {
            self.add_native_type(REFLECT, name, TypeKind::Class, Some(object), synth());
        }
        // .NET's member hierarchy, set after the fact like Type's base (no
        // fields move): `ctor is MethodBase` and `field is MemberInfo` hold,
        // which Reflection.Emit's token writer relies on.
        let find = |r: &crate::types::TypeRegistry, n: &str| r.find_type_by_name(&format!("{REFLECT}.{n}"));
        if let (Some(member), Some(method_base)) = (find(&self.registry, "MemberInfo"), find(&self.registry, "MethodBase")) {
            if self.registry.ty(method_base).base == Some(object) {
                self.registry.ty_mut(method_base).base = Some(member);
            }
            for (n, base) in [("MethodInfo", method_base), ("ConstructorInfo", method_base), ("FieldInfo", member), ("PropertyInfo", member), ("EventInfo", member)] {
                if let Some(t) = find(&self.registry, n) {
                    if self.registry.ty(t).base == Some(object) {
                        self.registry.ty_mut(t).base = Some(base);
                    }
                }
            }
        }
        // `BindingFlags` is an enum, so a cast to int has something to cast.
        let flags = self.add_native_type(
            REFLECT,
            "BindingFlags",
            TypeKind::Enum,
            Some(self.core.enum_type),
            synth(),
        );
        self.registry.ty_mut(flags).underlying = Some(Primitive::Int32);
        let application = self.registry.find_type_by_name("System.ApplicationException").or(Some(self.core.exception));
        for name in ["TargetInvocationException", "TargetException"] {
            self.add_native_type(REFLECT, name, TypeKind::Class, application, synth());
        }
        let attribute = self.add_native_type("System", "Attribute", TypeKind::Class, Some(object), synth());
        // What the SDK writes on every assembly. Only these few: their
        // constructor's arguments are kept in the object, which RustBCL's
        // `register_plain_attributes` reads.
        for name in [
            "AssemblyTitleAttribute",
            "AssemblyDescriptionAttribute",
            "AssemblyCompanyAttribute",
            "AssemblyProductAttribute",
            "AssemblyCopyrightAttribute",
            "AssemblyTrademarkAttribute",
            "AssemblyConfigurationAttribute",
            "AssemblyFileVersionAttribute",
            "AssemblyInformationalVersionAttribute",
            "AssemblyMetadataAttribute",
        ] {
            self.add_native_type(REFLECT, name, TypeKind::Class, Some(attribute), synth());
        }
        self.add_native_type("System", "ParamArrayAttribute", TypeKind::Class, Some(attribute), synth());
        for name in NULLABLE {
            self.add_native_type("System.Runtime.CompilerServices", name, TypeKind::Class, Some(attribute), synth());
        }
        self.add_native_type("System.Runtime.Versioning", "TargetFrameworkAttribute", TypeKind::Class, Some(attribute), synth());
        let _ = value_type;
    }

    /// Registers the `Task` and `async`/`await` surface.
    ///
    /// An `async` method is not special to the runtime: Roslyn lowers it to an
    /// ordinary state-machine type plus calls into a *builder*. Supporting
    /// `await` therefore means implementing that builder, the awaiter it hands
    /// out, and `Task` itself — after which the IL runs like any other.
    fn register_tasks(
        &mut self,
        synth: &mut impl FnMut() -> Token,
        object: TypeId,
        value_type: TypeId,
    ) {
        const TASKS: &str = "System.Threading.Tasks";
        const CS: &str = "System.Runtime.CompilerServices";

        // The interfaces the lowering references. A state machine implements
        // `IAsyncStateMachine` explicitly, which is why `MethodImpl` has to be
        // read for `MoveNext` to be reachable.
        for (ns, name) in [
            (CS, "IAsyncStateMachine"),
            (CS, "INotifyCompletion"),
            (CS, "ICriticalNotifyCompletion"),
            ("System.Threading.Tasks.Sources", "IValueTaskSource"),
        ] {
            self.add_native_type(ns, name, TypeKind::Interface, None, synth());
        }

        // `Task` carries its own completion state. Continuations are held in a
        // managed array so a suspended state machine stays reachable to the
        // collector for exactly as long as the task that will resume it.
        // `_thread` holds the id of the OS thread running a `Task.Run` body, so
        // anything observing the task can wait for it. `_options` holds the
        // `TaskCreationOptions` a completion source was made with, of which
        // the runtime acts on `RunContinuationsAsynchronously`.
        let task_fields = &["_status", "_result", "_exception", "_continuations", "_thread", "_options"];
        let task = self.add_native_type_with_fields_of_kind(
            TASKS,
            "Task",
            TypeKind::Class,
            Some(object),
            synth(),
            task_fields,
            self.bcl,
        );
        // `Task<T>` derives from `Task`, so a `Task<int>` assigned to a `Task`
        // variable passes the cast checks the compiler emits.
        let generic_task = self.add_native_type_with_fields_of_kind(
            TASKS,
            "Task`1",
            TypeKind::Class,
            Some(task),
            synth(),
            &[],
            self.bcl,
        );
        self.registry.ty_mut(generic_task).generic_param_count = 1;

        for (name, arity) in [("TaskCompletionSource", 0u32), ("TaskCompletionSource`1", 1)] {
            let id = self.add_native_type_with_fields_of_kind(
                TASKS,
                name,
                TypeKind::Class,
                Some(object),
                synth(),
                &["_task"],
                self.bcl,
            );
            self.registry.ty_mut(id).generic_param_count = arity;
        }

        for (name, arity) in [("ValueTask", 0u32), ("ValueTask`1", 1)] {
            let id = self.add_native_type(TASKS, name, TypeKind::ValueType, Some(value_type), synth());
            self.registry.ty_mut(id).generic_param_count = arity;
        }
        // Async iterators — `async IAsyncEnumerable<T>` plus `await foreach`.
        //
        // The state machine implements the two interfaces itself, in IL, so
        // what the runtime has to supply is the builder that drives it and the
        // promise its `MoveNextAsync` hands back.
        const SOURCES: &str = "System.Threading.Tasks.Sources";
        for (ns, name, arity) in [
            ("System.Collections.Generic", "IAsyncEnumerable`1", 1u32),
            ("System.Collections.Generic", "IAsyncEnumerator`1", 1),
            (SOURCES, "IValueTaskSource", 0),
            (SOURCES, "IValueTaskSource`1", 1),
        ] {
            let id = self.add_native_type(ns, name, TypeKind::Interface, None, synth());
            self.registry.ty_mut(id).generic_param_count = arity;
        }
        for name in ["ValueTaskSourceStatus", "ValueTaskSourceOnCompletedFlags"] {
            self.add_native_type(SOURCES, name, TypeKind::Enum, Some(value_type), synth());
        }

        // The promise behind one `MoveNextAsync`: the result (or exception),
        // its state (pending, succeeded, faulted), and whoever is waiting for
        // it. An iterator awaiting something slow is genuinely pending when
        // its consumer asks, so the waiters are what resume that consumer.
        let promise = self.add_native_type_with_fields_of_kind(
            SOURCES,
            "ManualResetValueTaskSourceCore`1",
            TypeKind::ValueType,
            Some(value_type),
            synth(),
            &["_result", "_hasResult", "_waiters"],
            self.bcl,
        );
        self.registry.ty_mut(promise).generic_param_count = 1;

        self.add_native_type(
            CS,
            "AsyncIteratorMethodBuilder",
            TypeKind::ValueType,
            Some(value_type),
            synth(),
        );

        // `Unsafe.InitBlock` and `Unsafe.CopyBlock` are the callable spellings
        // of the `initblk` and `cpblk` instructions.
        self.add_native_type(CS, "Unsafe", TypeKind::Class, Some(object), synth());

        // `InlineArray<N><T>` — the buffers Roslyn lowers `params` and
        // `Task.WaitAll(a, b)` through on .NET 10. Each is a struct of N
        // elements, and the arity is in the name, so N slots is the whole
        // representation. Registering the family costs a type each and is what
        // lets the lowering's `TypeSpec` resolve at all.
        for n in 1..=16usize {
            let fields: Vec<String> = (0..n).map(|i| alloc::format!("_e{i}")).collect();
            let borrowed: Vec<&str> = fields.iter().map(|f| f.as_str()).collect();
            let id = self.add_native_type_with_fields_of_kind(
                CS,
                &alloc::format!("InlineArray{n}`1"),
                TypeKind::ValueType,
                Some(value_type),
                synth(),
                &borrowed,
                self.bcl,
            );
            self.registry.ty_mut(id).generic_param_count = 1;
        }

        // `MemoryMarshal` holds the span constructors the lowering uses.
        self.add_native_type(
            "System.Runtime.InteropServices",
            "MemoryMarshal",
            TypeKind::Class,
            Some(object),
            synth(),
        );

        // `CollectionsMarshal` is how `List<T> x = [a, b];` is compiled.
        self.add_native_type(
            "System.Runtime.InteropServices",
            "CollectionsMarshal",
            TypeKind::Class,
            Some(object),
            synth(),
        );

        // `MemoryExtensions` holds `AsSpan` and `AsMemory`.
        self.add_native_type("System", "MemoryExtensions", TypeKind::Class, Some(object), synth());

        // `Stopwatch` needs slots: it is a class in .NET and `Restart` mutates
        // it, which a bare number could not represent.
        self.add_native_type_with_fields(
            "System.Diagnostics",
            "Stopwatch",
            Some(object),
            synth(),
            &["_start", "_elapsed"],
            self.bcl,
        );

        // `Marshal`, for blittable structs. See `rustclr_bcl::marshal`.
        self.add_native_type(
            "System.Runtime.InteropServices",
            "Marshal",
            TypeKind::Class,
            Some(object),
            synth(),
        );

        self.add_native_type_with_fields_of_kind(
            TASKS,
            "TaskFactory",
            TypeKind::Class,
            Some(object),
            synth(),
            &["scheduler", "token", "creation", "continuation"],
            self.bcl,
        );
        // `catch (OperationCanceledException)` must also catch a task's
        // cancellation, as on .NET.
        let system_exception = self.registry.find_type_by_name("System.SystemException").unwrap_or(self.core.exception);
        let canceled = self.add_native_type_with_fields_of_kind(
            "System",
            "OperationCanceledException",
            TypeKind::Class,
            Some(system_exception),
            synth(),
            &["_cancellationToken"],
            self.bcl,
        );
        self.add_native_type(
            TASKS,
            "TaskCanceledException",
            TypeKind::Class,
            Some(canceled),
            synth(),
        );
        self.add_native_type(
            "System",
            "AggregateException",
            TypeKind::Class,
            Some(self.core.exception),
            synth(),
        );
        self.add_native_type(
            "System.Threading",
            "CancellationToken",
            TypeKind::ValueType,
            Some(value_type),
            synth(),
        );
        // A source holds whether it was cancelled and the callbacks waiting
        // for it; a token is one slot holding its source (null for `None`).
        self.add_native_type_with_fields_of_kind(
            "System.Threading",
            "CancellationTokenSource",
            TypeKind::Class,
            Some(object),
            synth(),
            &["_canceled", "_callbacks"],
            self.bcl,
        );
        self.add_native_type(
            "System.Threading",
            "CancellationTokenRegistration",
            TypeKind::ValueType,
            Some(value_type),
            synth(),
        );

        // Builders and awaiters. Each is a value type holding a single slot,
        // which the native implementations write the task handle into — the
        // same shape `DefaultInterpolatedStringHandler` uses.
        for (name, arity) in [
            ("AsyncTaskMethodBuilder", 0u32),
            ("AsyncTaskMethodBuilder`1", 1),
            ("AsyncVoidMethodBuilder", 0),
            ("AsyncValueTaskMethodBuilder", 0),
            ("AsyncValueTaskMethodBuilder`1", 1),
            ("PoolingAsyncValueTaskMethodBuilder", 0),
            ("PoolingAsyncValueTaskMethodBuilder`1", 1),
            ("TaskAwaiter", 0),
            ("TaskAwaiter`1", 1),
            ("ConfiguredTaskAwaitable", 0),
            ("ConfiguredTaskAwaitable`1", 1),
            ("ConfiguredTaskAwaitable+ConfiguredTaskAwaiter", 0),
            ("ConfiguredTaskAwaitable`1+ConfiguredTaskAwaiter", 1),
            ("ConfiguredValueTaskAwaitable", 0),
            ("ConfiguredValueTaskAwaitable`1", 1),
            // The `ValueTask` awaiters. `ConfiguredValueTaskAwaitable` was
            // already here without them, so `await using` reached
            // `get_IsCompleted` on a type the registry did not have and the
            // member reference would not resolve.
            ("ValueTaskAwaiter", 0),
            ("ValueTaskAwaiter`1", 1),
            ("ConfiguredValueTaskAwaitable+ConfiguredValueTaskAwaiter", 0),
            ("ConfiguredValueTaskAwaitable`1+ConfiguredValueTaskAwaiter", 1),
            ("YieldAwaitable", 0),
            ("YieldAwaitable+YieldAwaiter", 0),
        ] {
            let id =
                self.add_native_type(CS, name, TypeKind::ValueType, Some(value_type), synth());
            self.registry.ty_mut(id).generic_param_count = arity;
        }
    }

    /// Registers the LINQ surface.
    ///
    /// `Enumerable` holds the operators; `Func` and `Action` are the delegate
    /// shapes lambdas compile to; `Grouping` and `OrderedEnumerable` are the
    /// concrete results this runtime returns from `GroupBy` and `OrderBy`,
    /// standing in for the compiler-invisible types .NET returns.
    fn register_linq(&mut self, synth: &mut impl FnMut() -> Token, object: TypeId) {
        let multicast = self.core.multicast_delegate;

        self.add_native_type("System.Linq", "Enumerable", TypeKind::Class, Some(object), synth());

        // A lambda compiles to `newobj Func`n::.ctor(object, native int)`, so
        // the delegate type has to resolve before the lambda can be built.
        // Func`10..17 and Action`9..16 come from RustBCL.Framework (C#):
        // native, each would cost every interpreter memory at start.
        for arity in 1..=9usize {
            let id = self.add_native_type(
                "System",
                &format!("Func`{arity}"),
                TypeKind::Delegate,
                Some(multicast),
                synth(),
            );
            self.registry.ty_mut(id).generic_param_count = arity as u32;
        }
        for arity in 1..=8usize {
            let id = self.add_native_type(
                "System",
                &format!("Action`{arity}"),
                TypeKind::Delegate,
                Some(multicast),
                synth(),
            );
            self.registry.ty_mut(id).generic_param_count = arity as u32;
        }
        for arity in 1..=3usize {
            let id = self.add_native_type(
                "System",
                &format!("Predicate`{arity}"),
                TypeKind::Delegate,
                Some(multicast),
                synth(),
            );
            self.registry.ty_mut(id).generic_param_count = arity as u32;
        }
        for (name, arity) in [("Comparison`1", 1u32), ("Converter`2", 2)] {
            let id =
                self.add_native_type("System", name, TypeKind::Delegate, Some(multicast), synth());
            self.registry.ty_mut(id).generic_param_count = arity;
        }

        for (name, arity) in [("IGrouping`2", 2u32), ("IOrderedEnumerable`1", 1), ("ILookup`2", 2)] {
            let id = self.add_native_type("System.Linq", name, TypeKind::Interface, None, synth());
            self.registry.ty_mut(id).generic_param_count = arity;
        }

        let grouping = self.add_native_type_with_fields_of_kind(
            "System.Linq",
            "Grouping`2",
            TypeKind::Class,
            Some(object),
            synth(),
            &["_key", "_items"],
            self.bcl,
        );
        self.registry.ty_mut(grouping).generic_param_count = 2;

        // What an operator returns: what to do, and to what. `Walk` is its
        // enumerator.
        for (name, fields) in [
            ("Enumerable+Sequence`1", &["_step", "_count", "_type", "_source", "_1", "_2", "_3", "_4", "_5"][..]),
            ("Enumerable+Walk`1", &["_stage", "_current"][..]),
            ("Lookup`2", &["_table", "_groups", "_null"][..]),
        ] {
            let id = self.add_native_type_with_fields_of_kind("System.Linq", name, TypeKind::Class, Some(object), synth(), fields, self.bcl);
            self.registry.ty_mut(id).generic_param_count = if name.ends_with('2') { 2 } else { 1 };
        }

        self.add_native_type_with_fields_of_kind("System", "CharEnumerator", TypeKind::Class, Some(object), synth(), &["_text", "_index"], self.bcl);

        // What each level sorts by is kept rather than folded into one sort, so
        // `ThenBy` refines the previous ordering instead of replacing it.
        let ordered = self.add_native_type_with_fields_of_kind(
            "System.Linq",
            "OrderedEnumerable`1",
            TypeKind::Class,
            Some(object),
            synth(),
            &["_source", "_levels"],
            self.bcl,
        );
        self.registry.ty_mut(ordered).generic_param_count = 1;
    }

    /// Adds a static field to a natively implemented type, with storage.
    fn add_native_static_field(&mut self, type_id: TypeId, name: &str, token: Token) {
        let field_id = self.registry.add_field(
            FieldInfo {
                id: FieldId::INVALID,
                name: name.to_string(),
                declaring_type: type_id,
                token,
                signature: TypeSig::Object,
                field_type: TypeId::INVALID,
                is_static: true,
                is_literal: false,
                    flags: 0x6,
                slot: 0,
                offset: None,
                constant: None,
            },
            self.bcl,
        );
        self.ensure_static_slot(field_id);
        self.registry.ty_mut(type_id).static_fields.push(field_id);
    }

    /// Registers a native value type that carries instance fields.
    ///
    /// Most framework types this runtime implements are behaviour-only, but a
    /// few — tuples above all — are read with `ldfld`, which needs real field
    /// slots to resolve against.
    fn add_native_type_with_fields(
        &mut self,
        namespace: &str,
        name: &str,
        base: Option<TypeId>,
        token: Token,
        field_names: &[&str],
        assembly: AssemblyId,
    ) -> TypeId {
        self.add_native_type_with_fields_of_kind(
            namespace,
            name,
            TypeKind::ValueType,
            base,
            token,
            field_names,
            assembly,
        )
    }

    /// As [`Self::add_native_type_with_fields`], for a type that is not a
    /// value type — the generic collections are classes with backing storage.
    #[allow(clippy::too_many_arguments)]
    fn add_native_type_with_fields_of_kind(
        &mut self,
        namespace: &str,
        name: &str,
        kind: TypeKind,
        base: Option<TypeId>,
        token: Token,
        field_names: &[&str],
        assembly: AssemblyId,
    ) -> TypeId {
        let type_id = self.add_native_type(namespace, name, kind, base, token);

        for (slot, field_name) in field_names.iter().enumerate() {
            let field_token = Token::new(TableId::Field, token.row() * 16 + slot as u32 + 1);
            let field_id = self.registry.add_field(
                FieldInfo {
                    id: FieldId::INVALID,
                    name: (*field_name).to_string(),
                    declaring_type: type_id,
                    token: field_token,
                    // Erased: a tuple element can hold anything.
                    signature: TypeSig::Object,
                    field_type: TypeId::INVALID,
                    is_static: false,
                    is_literal: false,
                    // `Item1` is public; `_items` is how it is done here.
                    flags: if field_name.starts_with(|c: char| c.is_ascii_uppercase()) { 0x6 } else { 0x1 },
                    slot: slot as u32,
                    offset: None,
                    constant: None,
                },
                assembly,
            );
            self.registry.ty_mut(type_id).instance_fields.push(field_id);
        }
        type_id
    }

    /// A type with this name and nothing else, which no lookup by name finds.
    /// When an assembly of the framework that has it is loaded after all, it
    /// becomes that type: a `typeof` a program kept is still the same.
    fn missing_type(&mut self, full: &str) -> TypeId {
        if let Some(known) = self.missing_types.get(full) {
            return *known;
        }
        let (namespace, name) = full.rsplit_once('.').unwrap_or(("", full));
        let mut stand_in = (*self.registry.ty(self.core.object)).clone();
        stand_in.namespace = namespace.into();
        stand_in.name = name.into();
        stand_in.token = Token::new(TableId::TypeRef, 0);
        stand_in.base = Some(self.core.object);
        stand_in.methods = Vec::new();
        stand_in.vtable = Vec::new();
        stand_in.is_abstract = true;
        let made = self.registry.add_constructed_type(stand_in);
        self.missing_types.insert(full.to_string(), made);
        made
    }

    /// Loads the framework assembly that has a type which was only named so
    /// far. Reflection asks this before it looks at one.
    pub fn complete_type(&mut self, id: TypeId) -> ExecResult<()> {
        let ty = self.registry.ty(id);
        if ty.token != Token::new(TableId::TypeRef, 0) {
            return Ok(());
        }
        let full = ty.full_name();
        let outer = full.split('+').next().unwrap_or(&full);
        let offer = self.framework_offers.iter().position(|o| o.open() && (o.types.contains(outer) || o.types.contains(&full)));
        match offer {
            Some(n) => self.load_as_growth(Growth::Offer(n)).map(|_| ()),
            None => Ok(()),
        }
    }

    fn add_native_type(
        &mut self,
        namespace: &str,
        name: &str,
        kind: TypeKind,
        base: Option<TypeId>,
        token: Token,
    ) -> TypeId {
        self.registry.add_type(RuntimeType {
            id: TypeId::INVALID,
            name: name.into(),
            namespace: namespace.into(),
            assembly: self.bcl,
            token,
            kind,
            base,
            interfaces: Vec::new(),
            // A native type inherits its native base's slots — the built-in
            // exceptions share `Exception`'s message slot.
            instance_fields: base.map(|b| self.registry.ty(b).instance_fields.clone()).unwrap_or_default(),
            static_fields: Vec::new(),
            methods: Vec::new(),
            properties: Vec::new(),
            vtable: Vec::new(),
            element_type: None,
            underlying: None,
            primitive: None,
            is_abstract: false,
            is_sealed: kind.is_value_like() || kind == TypeKind::String,
            // A synthesised type carries no visibility, so assume the open
            // answer: nothing may conclude a hierarchy is closed from it.
            externally_extensible: true,
            // `ValueTuple`2`, and `List`1+Enumerator` has its list's.
            generic_param_count: name.rsplit_once('`').map_or(0, |(_, n)| {
                n.bytes().take_while(u8::is_ascii_digit).fold(0, |all, d| all * 10 + (d - b'0') as u32)
            }),
            generic_args: Vec::new(),
            generic_definition: None,
            cctor: None,
            cctor_state: CctorState::Done,
            before_field_init: true,
            explicit_size: None,
            packing_size: None,
            inline_length: None,
        })
    }

    // -- assembly loading ----------------------------------------------------

    /// Loads an assembly from disk, or returns the id if already loaded.
    #[cfg(feature = "std")]
    pub fn load_from_file(&mut self, path: impl AsRef<Path>) -> ExecResult<AssemblyId> {
        let path = path.as_ref();
        let image = Image::from_file(path).map_err(ExecutionError::Metadata)?;
        self.load_references_beside(&image, &path.to_string_lossy())?;
        self.load_image(image)
    }

    /// [`Self::load_from_file`] through [`Self::set_program_files`].
    pub fn load_program(&mut self, path: &str) -> ExecResult<AssemblyId> {
        let files = self.files.clone();
        let Some((files, bytes)) = files.and_then(|f| f.read(path).map(|bytes| (f, bytes))) else {
            return Err(ExecutionError::exception(
                crate::error::ClrExceptionKind::Managed("System.IO.FileNotFoundException".into()),
                format!("Could not load file or assembly '{path}'. The system cannot find the file specified."),
            ));
        };
        let image = Image::from_bytes(bytes).map_err(ExecutionError::Metadata)?;
        self.load_references_beside(&image, path)?;
        let before = self.assemblies.len();
        let id = self.load_image(image)?;
        if id.index() >= before {
            self.set_location(id, &files.full_path(path));
        }
        Ok(id)
    }

    /// Loads the assemblies this one references, from the directory it sits in.
    ///
    /// A `TypeRef` binds during [`Self::load_image`] and only to a type the
    /// registry already has, so a library has to be loaded *before* the
    /// program that uses it — which is why this runs first and recurses.
    ///
    /// # What is probed, and what is not
    ///
    /// Only `<dir>/<name>.dll`, and only for references that are not part of
    /// the framework. Which those are is read from the program's
    /// `<name>.deps.json` when it has one: an assembly the SDK copied in from a
    /// NuGet package is the program's library whatever its name, so
    /// `Microsoft.Extensions.Hosting.dll` and
    /// `System.Configuration.ConfigurationManager.dll` load, while a
    /// self-contained publish's `runtimepack` files do not. Without a
    /// `.deps.json`, a name under `System` or `Microsoft.` is taken to be the
    /// framework when the file defines a type this runtime has: the
    /// framework's own types are supplied by RustBCL, and loading
    /// `System.Runtime.dll` from a self-contained publish would give the
    /// program a second, conflicting `System.Object`. A reference with no file
    /// beside it is left alone — it either binds to RustBCL or is reported by
    /// name when something first uses it, which is what `rustnet verify`
    /// prints.
    ///
    /// A cycle terminates because [`Self::load_image`] returns the existing id
    /// for an assembly already loaded, and the name is recorded before the
    /// references are followed.
    fn load_references_beside(&mut self, image: &Image, path: &str) -> ExecResult<()> {
        let Some(files) = self.files.clone() else { return Ok(()) };
        let (directory, file) = crate::files::split(path);
        let stem = file.rfind('.').map_or(file, |at| &file[..at]);
        if let Some(text) = files.read(&format!("{directory}/{stem}.deps.json")) {
            self.package_assemblies.extend(package_assemblies_in(&String::from_utf8_lossy(&text)));
            self.has_deps_json = true;
            self.program_name.get_or_insert_with(|| image.assembly_name());
        }
        for offer in &mut self.framework_offers {
            if offer.library.as_ref().is_some_and(|name| self.package_assemblies.contains(name) && files.is_file(&format!("{directory}/{name}.dll"))) {
                offer.source = OfferSource::Taken;
            }
        }
        // What the program names of the library is there before its packages,
        // whose references then bind to it.
        self.load_offers_named_by(image)?;
        let md = image.metadata();
        let names: Vec<String> = (1..=md.row_count(TableId::AssemblyRef)).filter_map(|r| md.assembly_ref(r).ok()).map(|a| a.name.to_string()).collect();

        for name in names {
            if files.is_library(&name) {
                self.package_assemblies.insert(name.clone());
            }
            let framework = is_framework_assembly(&name) && !self.package_assemblies.contains(&name);
            if framework && self.has_deps_json || self.by_name.contains_key(&name) || self.supplied_assemblies.contains(&name) {
                continue;
            }
            let beside = format!("{directory}/{name}.dll");
            let found = if files.is_file(&beside) { Some(beside) } else if framework { None } else { files.find(directory, &name) };
            let Some(candidate) = found else {
                if !framework {
                    files.missing(&image.assembly_name(), &name);
                }
                continue;
            };
            // No `.deps.json` to say what it is: see `defines_known_types`.
            if framework {
                if files.read(&candidate).and_then(|b| Image::from_bytes(b).ok()).is_none_or(|i| self.defines_known_types(&i)) {
                    continue;
                }
                self.package_assemblies.insert(name.clone());
            }
            // A file that is there but unreadable is a real problem and says
            // so, rather than becoming an unresolved token later.
            self.load_program(&candidate)?;
        }
        Ok(())
    }

    /// Loads an assembly image at run time, as registry growth every thread's
    /// copy of the loader repeats -- a type of it constructed on one thread
    /// must exist on the others.
    pub fn load_image_bytes(&mut self, bytes: Vec<u8>, from_memory: bool) -> ExecResult<AssemblyId> {
        self.load_as_growth(Growth::Image { bytes: Arc::new(bytes), from_memory })
    }

    fn load_as_growth(&mut self, event: Growth) -> ExecResult<AssemblyId> {
        self.image_error = None;
        let out = self.grow(event);
        match self.image_error.take() {
            Some(e) => Err(e),
            None => Ok(AssemblyId(out.0)),
        }
    }

    /// Loads an already-parsed image, unless one of its name is there.
    pub fn load_image(&mut self, image: Image) -> ExecResult<AssemblyId> {
        self.load_image_as(image, false)
    }

    /// `from_memory` is for bytes a program had: they are an assembly of their
    /// own whatever its name, as `Assembly.Load(byte[])` promises, and one that
    /// a file of that name does not stand for.
    fn load_image_as(&mut self, image: Image, from_memory: bool) -> ExecResult<AssemblyId> {
        let name = image.assembly_name();
        let known = self.by_name.get(&name).copied();
        if let Some(existing) = known {
            if !from_memory && !self.assembly(existing).from_memory {
                return Ok(existing);
            }
        }
        // Before anything is numbered: an offer this image needs is loaded
        // first, so its types are registered when the `TypeRef`s bind.
        let late = self.load_offers_named_by(&image)?;
        let image = Arc::new(image);

        let id = AssemblyId(self.assemblies.len() as u32);
        let md = image.metadata();
        let pe = image.pe();
        let bytes = image.bytes();

        let version = if md.row_count(TableId::Assembly) > 0 {
            md.assembly(1).map(|a| a.version_string()).unwrap_or_default()
        } else {
            String::new()
        };

        // The `Module` table always has exactly one row for a single-file
        // assembly, and it carries the file name with its extension.
        let module_name = md
            .module(1)
            .map(|m| m.name.to_string())
            .unwrap_or_else(|_| format!("{name}.dll"));

        let references: Vec<String> = (1..=md.row_count(TableId::AssemblyRef))
            .filter_map(|r| md.assembly_ref(r).ok().map(|a| a.name.to_string()))
            .collect();

        let mut assembly = LoadedAssembly {
            id,
            name: name.clone(),
            module_name,
            version,
            #[cfg(feature = "std")]
            path: image.path().map(|p| p.to_path_buf()),
            #[cfg(feature = "std")]
            location: image.path().map(|p| crate::files::ProgramFiles::full_path(&crate::files::StdFiles, &p.to_string_lossy())),
            #[cfg(not(feature = "std"))]
            location: None,
            user_strings: md.user_strings.0.to_vec(),
            type_by_row: RowMap::new(),
            method_by_row: RowMap::new(),
            field_by_row: RowMap::new(),
            type_ref_by_row: RowMap::new(),
            missing_type_refs: HashMap::new(),
            late: None,
            member_ref_by_row: RowMap::new(),
            property_by_row: RowMap::new(),
            call_sites: HashMap::new(),
            field_ref_by_row: RowMap::new(),
            field_ref_signature: RowMap::new(),
            method_spec_by_row: RowMap::new(),
            method_spec_open: RowMap::new(),
            unresolved_members: HashMap::new(),
            resources: image.manifest_resources(),
            unresolved_method_shapes: HashMap::new(),
            unresolved_method_specs: HashMap::new(),
            method_impls: HashMap::new(),
            overridden_defaults: alloc::collections::BTreeSet::new(),
            method_impl_args: HashMap::new(),
            attributes: HashMap::new(),
            nullable: Vec::new(),
            nullable_flags: Vec::new(),
            nullable_constructors: Vec::new(),
            type_specs: RowMap::new(),
            vector_specs: RowMap::new(),
            interface_specs: HashMap::new(),
            base_specs: HashMap::new(),
            param_defaults: HashMap::new(),
            field_strings: HashMap::new(),
            param_rows: HashMap::new(),
            type_flags: RowMap::new(),
            param_flags: HashMap::new(),
            native: None,
            generic_param_names: HashMap::new(),
            generic_param_flags: HashMap::new(),
            accessors: HashMap::new(),
            generic_param_constraints: HashMap::new(),
            param_arrays: Default::default(),
            extension_methods: HashMap::new(),
            flags_enums: HashMap::new(),
            from_memory: false,
            state_machines: HashMap::new(),
            debugger_displays: HashMap::new(),
            debugger_hidden: Vec::new(),
            generic_instances: HashMap::new(),
            member_ref_owner: RowMap::new(),
            member_ref_open_class: RowMap::new(),
            method_spec_refs: RowMap::new(),
            made_class: HashMap::new(),
            interface_class: HashMap::new(),
            md_array_refs: RowMap::new(),
            member_ref_type_args: RowMap::new(),
            field_data: HashMap::new(),
            entry_point: image.entry_point(),
            references,
        };

        if !late.is_empty() {
            assembly.late = Some(Arc::new(LateRefs::new(image.clone(), late.clone())));
        }

        let mut enclosing_of: HashMap<u32, u32> = HashMap::new();
        for row in 1..=md.row_count(TableId::NestedClass) {
            let nc = md.nested_class(row).map_err(ExecutionError::Metadata)?;
            enclosing_of.insert(nc.nested.row(), nc.enclosing.row());
        }

        // --- pass 1: create a shell for every TypeDef ------------------------
        // `<Module>` (row 1) is a container for global functions, not a type.
        let type_count = md.row_count(TableId::TypeDef);
        for row in 1..=type_count {
            let td = md.type_def(row).map_err(ExecutionError::Metadata)?;
            let kind = if td.is_interface() { TypeKind::Interface } else { TypeKind::Class };
            let shell = RuntimeType {
                id: TypeId::INVALID,
                name: Some(td.name).filter(|_| self.loading_offer).and_then(crate::naming::nested_type_name).unwrap_or_else(|| td.name.to_string()),
                namespace: td.namespace.to_string(),
                assembly: id,
                token: Token::new(TableId::TypeDef, row),
                kind,
                base: None,
                interfaces: Vec::new(),
                instance_fields: Vec::new(),
                static_fields: Vec::new(),
                methods: Vec::new(),
                properties: Vec::new(),
                vtable: Vec::new(),
                element_type: None,
                underlying: None,
                primitive: None,
                is_abstract: td.is_abstract(),
                is_sealed: td.is_sealed(),
                externally_extensible: td.is_externally_extensible(),
                generic_param_count: 0,
                generic_args: Vec::new(),
                generic_definition: None,
                cctor: None,
                cctor_state: CctorState::NotRun,
                before_field_init: td.is_before_field_init(),
                explicit_size: None,
                packing_size: None,
                inline_length: None,
            };
            let named = match self.loading_offer && !self.missing_types.is_empty() {
                true => match enclosing_of.get(&row) {
                    Some(_) => self.missing_types.remove(&nested_full_name(&md, row, &enclosing_of)?),
                    None => self.missing_types.remove(&shell.full_name()),
                },
                false => None,
            };
            let type_id = match named {
                Some(id) => {
                    self.registry.define_type(id, shell);
                    id
                }
                None => self.registry.add_type(shell),
            };
            assembly.type_by_row.insert(row, type_id);
            assembly.type_flags.insert(row, td.flags);
        }

        // --- pass 1b: nested types under `Outer+Nested` ---------------------
        // A nested TypeDef is registered under its bare name, but a TypeRef
        // from another assembly names it through its enclosing type
        // (`type_ref_full_name` builds `Ns.Outer+Nested`). Without this
        // spelling a library's public nested type could not be used from a
        // program at all: `new Kit.Checks()` failed as an unresolved token.
        for &nested in enclosing_of.keys() {
            let full = nested_full_name(&md, nested, &enclosing_of)?;
            if let Some(&type_id) = assembly.type_by_row.get(&nested) {
                self.registry.add_type_alias(full, type_id);
            }
        }

        // --- pass 2: resolve TypeRefs ----------------------------------------
        let mut attributes: HashMap<u32, String> = HashMap::new();
        for row in 1..=md.row_count(TableId::TypeRef) {
            let full = type_ref_full_name(&md, row).map_err(ExecutionError::Metadata)?;
            // Framework types bind to RustBCL; anything else must already be
            // loaded, or is recorded as unresolved and reported on first use.
            if let Some(target) = self.referenced_type(&md, row, &full) {
                assembly.type_ref_by_row.insert(row, target);
            } else if full.ends_with("Attribute") && !late.contains_key(&row) {
                attributes.insert(row, full);
            } else {
                let stand_in = self.missing_type(&full);
                assembly.missing_type_refs.insert(row, stand_in);
            }
        }
        // Every assembly names a dozen attributes nothing defines, and almost
        // none of them in code. Only those a `typeof`, a cast or a test could
        // be naming get a type; a byte pattern that only looks like one costs
        // a type too many.
        if !attributes.is_empty() {
            for b in bytes.windows(5).filter(|b| b[4] == 1 && matches!(b[0], 0xD0 | 0x74 | 0x75)) {
                let row = u32::from_le_bytes([b[1], b[2], b[3], 0]);
                if let Some(full) = attributes.remove(&row) {
                    let stand_in = self.missing_type(&full);
                    assembly.missing_type_refs.insert(row, stand_in);
                }
            }
        }

        for row in 1..=md.row_count(TableId::GenericParamConstraint) {
            let (parameter, to) = md.generic_param_constraint(row).map_err(ExecutionError::Metadata)?;
            let gp = md.generic_param(parameter).map_err(ExecutionError::Metadata)?;
            assembly.generic_param_constraints.entry((gp.owner.raw(), gp.number as u32)).or_default().push(to);
        }

        // --- pass 3: generic parameter counts --------------------------------
        let mut generic_counts: HashMap<u32, u32> = HashMap::new();
        for row in 1..=md.row_count(TableId::GenericParam) {
            let gp = md.generic_param(row).map_err(ExecutionError::Metadata)?;
            let names = assembly.generic_param_names.entry(gp.owner.raw()).or_default();
            if names.len() <= gp.number as usize {
                names.resize(gp.number as usize + 1, String::new());
            }
            names[gp.number as usize] = gp.name.to_string();
            if gp.flags != 0 {
                assembly.generic_param_flags.insert((gp.owner.raw(), gp.number as u32), gp.flags);
            }
            if gp.owner.table() == Some(TableId::TypeDef) {
                let e = generic_counts.entry(gp.owner.row()).or_insert(0);
                *e = (*e).max(gp.number as u32 + 1);
            }
        }

        // --- pass 4: fields --------------------------------------------------
        let mut field_rvas: HashMap<u32, u32> = HashMap::new();
        for row in 1..=md.row_count(TableId::FieldRva) {
            let fr = md.field_rva(row).map_err(ExecutionError::Metadata)?;
            field_rvas.insert(fr.field.row(), fr.rva);
        }

        let mut constants: HashMap<u32, (u8, Vec<u8>)> = HashMap::new();
        let mut param_constants: HashMap<u32, (u8, Vec<u8>)> = HashMap::new();
        for row in 1..=md.row_count(TableId::Constant) {
            let c = md.constant(row).map_err(ExecutionError::Metadata)?;
            if c.parent.table() == Some(TableId::Field) {
                constants.insert(c.parent.row(), (c.element_type, c.value.to_vec()));
            } else if c.parent.table() == Some(TableId::Param) {
                param_constants.insert(c.parent.row(), (c.element_type, c.value.to_vec()));
            }
        }

        read_nullable(&md, &mut assembly).map_err(ExecutionError::Metadata)?;

        // Parameters with attributes: their rows, until a method claims them.
        let mut marked_params: HashMap<u32, ()> = HashMap::new();
        let mut params_arrays: HashMap<u32, ()> = HashMap::new();
        for row in 1..=md.row_count(TableId::CustomAttribute) {
            let ca = md.custom_attribute(row).map_err(ExecutionError::Metadata)?;
            if ca.parent.table() == Some(TableId::Param) {
                marked_params.insert(ca.parent.row(), ());
                // Metadata has no constant of these types: an attribute holds
                // the default. Kept as its argument's bytes.
                let special = match attribute_type_name(&md, ca.constructor).as_deref() {
                    Some("System.Runtime.CompilerServices.DecimalConstantAttribute") => DECIMAL_CONSTANT,
                    Some("System.Runtime.CompilerServices.DateTimeConstantAttribute") => DATETIME_CONSTANT,
                    Some("System.ParamArrayAttribute") => {
                        params_arrays.insert(ca.parent.row(), ());
                        continue;
                    }
                    _ => continue,
                };
                param_constants.insert(ca.parent.row(), (special, ca.value.get(2..).unwrap_or(&[]).to_vec()));
            }
        }

        // How long the initial data of a field of such a type is.
        let mut laid_sizes: HashMap<u32, u32> = HashMap::new();
        for row in 1..=md.row_count(TableId::ClassLayout) {
            let laid = md.class_layout(row).map_err(ExecutionError::Metadata)?;
            laid_sizes.insert(laid.parent.row(), laid.class_size);
        }
        // `[FieldOffset(4)]`.
        let mut offsets: HashMap<u32, u32> = HashMap::new();
        for row in 1..=md.row_count(TableId::FieldLayout) {
            let laid = md.field_layout(row).map_err(ExecutionError::Metadata)?;
            offsets.insert(laid.field.row(), laid.offset);
        }
        for type_row in 1..=type_count {
            let type_id = assembly.type_by_row[&type_row];
            let range = md.fields_of(type_row).map_err(ExecutionError::Metadata)?;
            let mut instance_slot = 0u32;
            let mut static_slot = 0u32;

            for field_row in range {
                if field_row > md.row_count(TableId::Field) {
                    break;
                }
                let f = md.field(field_row).map_err(ExecutionError::Metadata)?;
                let sig = SignatureParser::new(f.signature)
                    .parse_field()
                    .map_err(ExecutionError::Metadata)?;

                let is_static = f.is_static();
                let slot = if is_static {
                    let s = static_slot;
                    static_slot += 1;
                    s
                } else {
                    let s = instance_slot;
                    instance_slot += 1;
                    s
                };

                let constant = constants
                    .get(&field_row)
                    .and_then(|(et, bytes)| decode_constant(*et, bytes));
                if let Some((rustclr_metadata::signature::element_type::STRING, bytes)) = constants.get(&field_row) {
                    assembly.field_strings.insert(field_row, bytes.to_vec());
                }

                let data_type = if field_rvas.contains_key(&field_row) { sig.clone() } else { TypeSig::Void };
                let field_id = self.registry.add_field(
                    FieldInfo {
                        id: FieldId::INVALID,
                        name: f.name.to_string(),
                        declaring_type: type_id,
                        token: Token::new(TableId::Field, field_row),
                        signature: sig,
                        field_type: TypeId::INVALID,
                        is_static,
                        is_literal: f.is_literal(),
                        flags: f.flags,
                        slot,
                        offset: offsets.get(&field_row).copied(),
                        constant,
                    },
                    id,
                );
                assembly.field_by_row.insert(field_row, field_id);

                if let Some(rva) = field_rvas.get(&field_row) {
                    // Array-initialiser bytes live in the image, not the heap.
                    // Their length is the field's type's: `int`, or the
                    // `__StaticArrayInitTypeSize=64` the compiler made for it.
                    // Without one, the rest of the section, of which the
                    // consumer takes the prefix it needs. (Always keeping the
                    // rest cost System.Data and System.Xml 113 MB.)
                    if let Ok(slice) = pe.slice_from_rva(*rva) {
                        let length = match data_type {
                            TypeSig::ValueType(t) if t.table() == Some(TableId::TypeDef) => laid_sizes.get(&t.row()).map_or(0, |n| *n as usize),
                            ref primitive => fixed_element_size(primitive) as usize,
                        };
                        let kept = if length == 0 { slice } else { &slice[..length.min(slice.len())] };
                        assembly.field_data.insert(field_row, kept.to_vec());
                    }
                }

                if is_static {
                    self.ensure_static_slot(field_id);
                    if let Some(v) = self.registry.field(field_id).constant.clone() {
                        self.init_static(field_id, v);
                    } else {
                        // A primitive static nothing has assigned yet reads as
                        // its typed zero, as an instance field does. Left as
                        // `Null`, arithmetic coped but `$"{count}"` printed an
                        // empty string for a counter still at 0.
                        let zero = self.zero_for(&self.registry.field(field_id).signature);
                        if !matches!(zero, Value::Null) {
                            self.init_static(field_id, zero);
                        }
                    }
                }

                let ty = self.registry.ty_mut(type_id);
                if is_static {
                    ty.static_fields.push(field_id);
                } else {
                    ty.instance_fields.push(field_id);
                }
            }
        }

        // --- pass 5: methods --------------------------------------------------
        let mut pinvokes: HashMap<u32, (String, String, u16)> = HashMap::new();
        for row in 1..=md.row_count(TableId::ImplMap) {
            let im = md.impl_map(row).map_err(ExecutionError::Metadata)?;
            if im.member_forwarded.table() == Some(TableId::MethodDef) {
                let library = md
                    .module_ref(im.import_scope.row())
                    .map(|m| m.name.to_string())
                    .unwrap_or_default();
                pinvokes.insert(
                    im.member_forwarded.row(),
                    (library, im.import_name.to_string(), im.mapping_flags),
                );
            }
        }

        // What it says about native code: `[MarshalAs]`, by parameter row
        // until its method is reached.
        let mut native = NativeDeclarations::default();
        let mut marshalled: HashMap<u32, Vec<u8>> = HashMap::new();
        for row in 1..=md.row_count(TableId::FieldMarshal) {
            let (parent, blob) = md.field_marshal(row).map_err(ExecutionError::Metadata)?;
            match parent.table() {
                Some(TableId::Param) => drop(marshalled.insert(parent.row(), blob.to_vec())),
                Some(TableId::Field) => drop(native.fields.insert(parent.row(), blob.to_vec())),
                _ => {}
            }
        }
        for (library, _, _) in pinvokes.values() {
            if !library.is_empty() && !native.libraries.contains(library) {
                native.libraries.push(library.clone());
            }
        }

        for type_row in 1..=type_count {
            let type_id = assembly.type_by_row[&type_row];
            let declaring_name = self.registry.ty(type_id).full_name();
            let range = md.methods_of(type_row).map_err(ExecutionError::Metadata)?;

            for method_row in range {
                if method_row > md.row_count(TableId::MethodDef) {
                    break;
                }
                let m = md.method_def(method_row).map_err(ExecutionError::Metadata)?;
                let sig = SignatureParser::new(m.signature)
                    .parse_method()
                    .map_err(ExecutionError::Metadata)?;
                if !marshalled.is_empty() {
                    for row in md.params_of(method_row).map_err(ExecutionError::Metadata)? {
                        if let (Some(blob), Ok(param)) = (marshalled.remove(&row), md.param(row)) {
                            native.params.insert((method_row, param.sequence), blob);
                        }
                    }
                }

                let kind = if m.is_pinvoke() {
                    match pinvokes.get(&method_row) {
                        Some((lib, entry, flags)) => MethodKind::PInvoke {
                            library: lib.clone(),
                            entry_point: if entry.is_empty() { m.name.to_string() } else { entry.clone() },
                            flags: *flags,
                        },
                        None => MethodKind::PInvoke {
                            library: String::new(),
                            entry_point: m.name.to_string(),
                            flags: 0,
                        },
                    }
                } else if m.is_internal_call() {
                    MethodKind::InternalCall
                } else if m.is_runtime_provided() {
                    MethodKind::RuntimeProvided
                } else if m.is_abstract() || m.rva == 0 {
                    if !m.is_abstract() && m.is_static() {
                        if let Some(accessor) = accessor_of(&md, method_row) {
                            assembly.accessors.insert(method_row, Arc::new(accessor));
                        }
                    }
                    MethodKind::Abstract
                } else {
                    let offset = pe.rva_to_offset(m.rva).map_err(ExecutionError::Metadata)?;
                    let body = rustclr_metadata::MethodBody::parse(&bytes[offset..])
                        .map_err(ExecutionError::Metadata)?;

                    let locals = if body.local_var_sig_token.is_null() {
                        Vec::new()
                    } else {
                        let blob = md
                            .stand_alone_sig(body.local_var_sig_token.row())
                            .map_err(ExecutionError::Metadata)?;
                        SignatureParser::new(blob.signature)
                            .parse_locals()
                            .map_err(ExecutionError::Metadata)?
                            .locals
                    };

                    MethodKind::Il(Box::new(IlBody {
                        il: body.il.to_vec(),
                        max_stack: body.max_stack,
                        locals,
                        init_locals: body.init_locals,
                        exception_clauses: body.exception_clauses.clone(),
                    }))
                };

                // Parameter names live in the `Param` table, not the signature.
                // `sequence` is 1-based with 0 reserved for the return value,
                // and a method may omit rows for parameters it did not name.
                let mut param_names = vec![String::new(); sig.params.len()];
                if let Ok(range) = md.params_of(method_row) {
                    for param_row in range {
                        let Ok(param) = md.param(param_row) else { continue };
                        if param.sequence == 0 {
                            continue;
                        }
                        let index = param.sequence as usize - 1;
                        if let Some(slot) = param_names.get_mut(index) {
                            *slot = param.name.to_string();
                        }
                        if param.flags & 0x13 != 0 {
                            assembly.param_flags.insert((method_row, index as u16), param.flags & 0x13);
                        }
                        if let Some(default) = param_constants.remove(&param_row) {
                            assembly.param_defaults.insert((method_row, index as u16), default);
                        }
                        if params_arrays.contains_key(&param_row) {
                            assembly.param_arrays.insert((method_row, index as u16));
                        }
                        if marked_params.contains_key(&param_row) {
                            assembly.param_rows.insert((method_row, index as u16), param_row);
                        }
                    }
                }

                let method_id = self.registry.add_method(MethodInfo {
                    id: MethodId::INVALID,
                    name: m.name.to_string(),
                    declaring_type: type_id,
                    token: Token::new(TableId::MethodDef, method_row),
                    assembly: id,
                    param_names,
                    generic_args: Vec::new(),
                    qualified_name: native_key_typed(&declaring_name, m.name, &sig),
                    signature: sig,
                    flags: m.flags,
                    impl_flags: m.impl_flags,
                    kind,
                    vtable_slot: None,
                });
                assembly.method_by_row.insert(method_row, method_id);
                self.registry.ty_mut(type_id).methods.push(method_id);

                if m.name == ".cctor" {
                    self.registry.ty_mut(type_id).cctor = Some(method_id);
                    if type_row == 1 {
                        self.module_initialisers.push((id, type_id));
                    }
                }
            }

            if let Some(count) = generic_counts.get(&type_row) {
                self.registry.ty_mut(type_id).generic_param_count = *count;
            }
        }

        // --- pass 6: base types, interfaces, layout ---------------------------
        for type_row in 1..=type_count {
            let type_id = assembly.type_by_row[&type_row];
            let td = md.type_def(type_row).map_err(ExecutionError::Metadata)?;

            let base = if td.extends.is_null() {
                None
            } else {
                self.resolve_type_token(&assembly, td.extends)
            };

            // A type extending System.ValueType is a struct; extending
            // System.Enum makes it an enum.
            let kind = match base {
                Some(b) if b == self.core.enum_type => TypeKind::Enum,
                Some(b) if b == self.core.value_type => TypeKind::ValueType,
                Some(b) if b == self.core.multicast_delegate || b == self.core.delegate => {
                    TypeKind::Delegate
                }
                _ => self.registry.ty(type_id).kind,
            };

            let ty = self.registry.ty_mut(type_id);
            ty.base = base.or(if type_row == 1 { None } else { Some(self.core.object) });
            ty.kind = kind;
        }

        for row in 1..=md.row_count(TableId::InterfaceImpl) {
            let ii = md.interface_impl(row).map_err(ExecutionError::Metadata)?;
            let Some(class) = assembly.type_by_row.get(&ii.class.row()).copied() else { continue };
            if let Some(iface) = self.resolve_type_token(&assembly, ii.interface) {
                self.registry.ty_mut(class).interfaces.push(iface);
            }
            if ii.interface.table() == Some(TableId::TypeSpec) {
                assembly.interface_specs.entry(ii.class.row()).or_default().push(ii.interface.row());
            }
        }

        for row in 1..=md.row_count(TableId::ClassLayout) {
            let cl = md.class_layout(row).map_err(ExecutionError::Metadata)?;
            if let Some(t) = assembly.type_by_row.get(&cl.parent.row()).copied() {
                let ty = self.registry.ty_mut(t);
                ty.explicit_size = Some(cl.class_size).filter(|n| *n > 0);
                ty.packing_size = Some(cl.packing_size);
                // `fixed uint bits[16]` is a field of a type made for it, which
                // has the size of the whole and one field, of an element's type.
                if ty.name.ends_with("e__FixedBuffer") {
                    let field = md.fields_of(cl.parent.row()).map_err(ExecutionError::Metadata)?.next();
                    let element = field.and_then(|f| md.field(f).ok()).and_then(|f| SignatureParser::new(f.signature).parse_field().ok());
                    let size = element.map_or(0, |sig| fixed_element_size(&sig));
                    ty_inline(&mut self.registry, t, cl.class_size.checked_div(size));
                } else if ty.kind == TypeKind::ValueType && cl.class_size > 1 && !ty.name.starts_with("__StaticArrayInitTypeSize=") {
                    // `[StructLayout(LayoutKind.Explicit, Size = 104)] struct State { }`:
                    // bytes only a native library knows the meaning of.
                    let mut own = false;
                    for f in md.fields_of(cl.parent.row()).map_err(ExecutionError::Metadata)? {
                        own |= md.field(f).map_err(ExecutionError::Metadata)?.flags & 0x10 == 0;
                    }
                    if !own {
                        let (_, size) = opaque_unit(cl.class_size);
                        ty_inline(&mut self.registry, t, Some(cl.class_size / size));
                    }
                }
            }
        }
        // `[InlineArray(16)]`, where an assembly uses it.
        let mut refs = 1..=md.row_count(TableId::TypeRef);
        if refs.any(|row| md.type_ref(row).is_ok_and(|t| t.name == "InlineArrayAttribute")) {
            for row in 1..=md.row_count(TableId::CustomAttribute) {
                let ca = md.custom_attribute(row).map_err(ExecutionError::Metadata)?;
                if ca.parent.table() == Some(TableId::TypeDef)
                    && attribute_type_name(&md, ca.constructor).as_deref() == Some("System.Runtime.CompilerServices.InlineArrayAttribute")
                {
                    let length = ca.value.get(2..6).map(|b| u32::from_le_bytes([b[0], b[1], b[2], b[3]]));
                    if let Some(t) = assembly.type_by_row.get(&ca.parent.row()).copied() {
                        ty_inline(&mut self.registry, t, length);
                    }
                }
            }
        }

        // --- pass 7: TypeSpec signatures --------------------------------------
        for row in 1..=md.row_count(TableId::TypeSpec) {
            let ts = md.type_spec(row).map_err(ExecutionError::Metadata)?;
            if let Ok(sig) = SignatureParser::new(ts.signature).parse_type_spec() {
                assembly.type_specs.insert(row, sig);
            }
        }

        let rows: Vec<u32> = (1..=md.row_count(TableId::TypeSpec)).collect();
        self.bind_type_specs(&mut assembly, &rows);

        // --- pass 7c: bases that are constructions -----------------------------
        // `class C : B<string>` names its base through a TypeSpec, and the
        // construction only exists after pass 7b. Pass 6 could not resolve it
        // and fell back to `object`, which cut every field and virtual of `B`
        // and its own bases out of `C` -- a Razor `InputText : InputBase<T>`
        // lost `ComponentBase` entirely.
        for type_row in 1..=type_count {
            let td = md.type_def(type_row).map_err(ExecutionError::Metadata)?;
            if td.extends.table() != Some(TableId::TypeSpec) {
                continue;
            }
            assembly.base_specs.insert(type_row, td.extends.row());
            let type_id = assembly.type_by_row[&type_row];
            // `D<T> : B<T>` names a construction over its own parameter, which
            // has no single runtime type; the open `B` has the same layout and
            // methods, because generics are erased for execution. Each `D<int>`
            // gets its own `B<int>`, or a method of `B` running on one would
            // not know what its `T` is.
            let spec = assembly.type_specs.get(&td.extends.row()).filter(|s| mentions_generic_parameter(s)).cloned();
            if let Some(shape) = spec.and_then(|s| self.open_type(&assembly, &s)) {
                self.open_bases.insert(type_id, shape);
            }
            let base = self.resolve_type_token(&assembly, td.extends).or_else(|| {
                match assembly.type_specs.get(&td.extends.row())? {
                    TypeSig::GenericInst { definition, .. } => self.resolve_type_token(&assembly, *definition),
                    _ => None,
                }
            });
            if let Some(base) = base {
                self.registry.ty_mut(type_id).base = Some(base);
            }
        }
        // Constructions made in pass 7b copied their definition before its
        // base was corrected; give them the corrected one.
        let mut constructions: Vec<(TypeId, TypeId)> = self
            .generic_constructions
            .values()
            .flat_map(|list| list.iter().map(|(_, c)| *c))
            .filter_map(|c| self.registry.ty(c).generic_definition.map(|d| (c, d)))
            .collect();
        constructions.sort_by_key(|(c, _)| c.index());
        for (construction, definition) in constructions {
            let args = self.registry.ty(construction).generic_args.clone();
            let base = self.closed_base(definition, &args).or(self.registry.ty(definition).base);
            self.registry.ty_mut(construction).base = base;
        }

        let rows: Vec<u32> = (1..=md.row_count(TableId::MemberRef)).collect();
        self.bind_member_refs(&md, &mut assembly, &rows)?;

        let rows: Vec<u32> = (1..=md.row_count(TableId::MethodSpec)).collect();
        self.bind_method_specs(&md, &mut assembly, &rows)?;

        // --- pass 9b: constructed interfaces ---------------------------------
        // `class Brush : ICompositionRenderResource<IBrush>`: pass 6 runs
        // before TypeSpecs resolve, so such an interface was never put on the
        // type's list and `brush is ICompositionRenderResource<IBrush>` was
        // false. Each one is added now, with its definition (the erased entry
        // dispatch and casts compare against).
        let constructed: Vec<(u32, Vec<u32>)> = assembly.interface_specs.iter().map(|(r, v)| (*r, v.clone())).collect();
        for (class_row, specs) in constructed {
            let Some(class) = assembly.type_by_row.get(&class_row).copied() else { continue };
            for spec in specs {
                // An open construction (`class FuncTemplate<T> : ITemplate<T>`)
                // is entered as its definition only: its arguments are the
                // class's own parameters, which a cast cannot compare.
                let open = assembly.type_specs.get(&spec).is_some_and(mentions_generic_parameter);
                let Some(iface) = self.resolve_type_token(&assembly, Token::new(TableId::TypeSpec, spec)) else { continue };
                let (iface, definition) = if open {
                    (self.registry.ty(iface).generic_definition.unwrap_or(iface), None)
                } else {
                    (iface, self.registry.ty(iface).generic_definition)
                };
                let list = &mut self.registry.ty_mut(class).interfaces;
                if !list.contains(&iface) {
                    list.push(iface);
                }
                if let Some(d) = definition {
                    if !list.contains(&d) {
                        list.push(d);
                    }
                }
            }
        }

        // --- pass 10: explicit interface implementations ----------------------
        // Without this, a type that implements an interface explicitly — every
        // `yield return` state machine, among others — appears to implement
        // nothing, because the body's name is mangled.
        for row in 1..=md.row_count(TableId::MethodImpl) {
            let mi = md.method_impl(row).map_err(ExecutionError::Metadata)?;
            let Some(class) = assembly.type_by_row.get(&mi.class.row()).copied() else { continue };
            let body = match mi.body.table() {
                Some(TableId::MethodDef) => assembly.method_by_row.get(&mi.body.row()).copied(),
                Some(TableId::MemberRef) => {
                    assembly.member_ref_by_row.get(&mi.body.row()).copied()
                }
                _ => None,
            };
            let declaration = match mi.declaration.table() {
                Some(TableId::MethodDef) => {
                    assembly.method_by_row.get(&mi.declaration.row()).copied()
                }
                Some(TableId::MemberRef) => {
                    assembly.member_ref_by_row.get(&mi.declaration.row()).copied()
                }
                _ => None,
            };
            if let (Some(body), Some(declaration)) = (body, declaration) {
                assembly.method_impls.insert((class, declaration), body);
                if self.registry.ty(class).kind == TypeKind::Interface {
                    assembly.overridden_defaults.insert(declaration);
                }
                if mi.declaration.table() == Some(TableId::MemberRef) {
                    let row = mi.declaration.row();
                    let args = assembly.member_ref_type_args.get(&row).cloned().unwrap_or_default();
                    let open = assembly.member_ref_open_class.get(&row).copied();
                    if !args.is_empty() || open.is_some() {
                        let of = assembly.method_impl_args.entry((class, declaration)).or_default();
                        of.push(ConstructedImpl { args, open, body });
                    }
                }
            }
        }

        // --- pass 10b: properties ---------------------------------------------
        // C# compiles `p.X` to a call to `get_X`, so nothing here is needed to
        // *run* a property. It is needed to reflect over one: `GetProperties()`
        // has to know that `get_X` and `set_X` are two halves of one member.
        //
        // `PropertyMap` gives each type a run of `Property` rows, delimited the
        // way every metadata list is — this row's start to the next row's start,
        // or the end of the table for the last. `MethodSemantics` then attaches
        // accessors to them.
        let property_rows = md.row_count(TableId::Property);
        let map_rows = md.row_count(TableId::PropertyMap);
        let mut property_owner: HashMap<u32, TypeId> = HashMap::new();
        for row in 1..=map_rows {
            let map = md.property_map(row).map_err(ExecutionError::Metadata)?;
            let Some(owner) = assembly.type_by_row.get(&map.parent.row()).copied() else {
                continue;
            };
            let end = if row < map_rows {
                md.property_map(row + 1).map_err(ExecutionError::Metadata)?.property_list
            } else {
                property_rows + 1
            };
            for property in map.property_list..end {
                property_owner.insert(property, owner);
            }
        }

        // Accessors, keyed by the property row they belong to.
        let mut getters: HashMap<u32, MethodId> = HashMap::new();
        let mut setters: HashMap<u32, MethodId> = HashMap::new();
        for row in 1..=md.row_count(TableId::MethodSemantics) {
            let sem = md.method_semantics(row).map_err(ExecutionError::Metadata)?;
            // `association` is a `HasSemantics` coded index; events share the
            // table and are not properties.
            if sem.association.table() != Some(TableId::Property) {
                continue;
            }
            let Some(method) = assembly.method_by_row.get(&sem.method.row()).copied() else {
                continue;
            };
            if sem.semantics & rustclr_metadata::rows::method_semantics::GETTER != 0 {
                getters.insert(sem.association.row(), method);
            }
            if sem.semantics & rustclr_metadata::rows::method_semantics::SETTER != 0 {
                setters.insert(sem.association.row(), method);
            }
        }

        for row in 1..=property_rows {
            let Some(owner) = property_owner.get(&row).copied() else { continue };
            let property = md.property(row).map_err(ExecutionError::Metadata)?;
            let id = self.registry.add_property(
                property.name.to_string(),
                owner,
                getters.get(&row).copied(),
                setters.get(&row).copied(),
            );
            assembly.property_by_row.insert(row, id);
        }

        // Events, in the same way.
        let event_rows = md.row_count(TableId::Event);
        if event_rows > 0 {
            let mut owners: HashMap<u32, TypeId> = HashMap::new();
            let map_rows = md.row_count(TableId::EventMap);
            for row in 1..=map_rows {
                let map = md.event_map(row).map_err(ExecutionError::Metadata)?;
                let Some(owner) = assembly.type_by_row.get(&map.parent.row()).copied() else { continue };
                let end = if row < map_rows { md.event_map(row + 1).map_err(ExecutionError::Metadata)?.event_list } else { event_rows + 1 };
                owners.extend((map.event_list..end).map(|event| (event, owner)));
            }
            let mut accessors: HashMap<u32, [Option<MethodId>; 3]> = HashMap::new();
            for row in 1..=md.row_count(TableId::MethodSemantics) {
                let sem = md.method_semantics(row).map_err(ExecutionError::Metadata)?;
                if sem.association.table() != Some(TableId::Event) {
                    continue;
                }
                use rustclr_metadata::rows::method_semantics::{ADD_ON, FIRE, REMOVE_ON};
                let methods = accessors.entry(sem.association.row()).or_default();
                for (n, kind) in [ADD_ON, REMOVE_ON, FIRE].into_iter().enumerate() {
                    if sem.semantics & kind != 0 {
                        methods[n] = assembly.method_by_row.get(&sem.method.row()).copied();
                    }
                }
            }
            for row in 1..=event_rows {
                let Some(owner) = owners.get(&row).copied() else { continue };
                let event = md.event(row).map_err(ExecutionError::Metadata)?;
                let [adder, remover, raiser] = accessors.get(&row).copied().unwrap_or_default();
                self.registry.add_event(crate::types::EventInfo { name: event.name.to_string(), declaring_type: owner, row, flags: event.flags, adder, remover, raiser });
            }
        }

        // --- pass 10c: `calli` call-site signatures ---------------------------
        // `StandAloneSig` holds local-variable signatures *and* call-site
        // signatures, told apart by the calling-convention byte. The locals are
        // read with each body; these are the other kind, and they have to be
        // captured now because the image is dropped once loading finishes and a
        // `calli` needs its signature at run time.
        for row in 1..=md.row_count(TableId::StandAloneSig) {
            let Ok(blob) = md.stand_alone_sig(row) else { continue };
            let is_locals = blob
                .signature
                .first()
                .is_some_and(|cc| cc & 0x0F == rustclr_metadata::signature::calling_convention::LOCAL_SIG);
            if is_locals {
                continue;
            }
            if let Ok(sig) = SignatureParser::new(blob.signature).parse_method() {
                assembly.call_sites.insert(row, sig);
            }
        }

        // --- pass 11: custom attributes ---------------------------------------
        // Recorded, not decoded. Building an attribute instance means running
        // its constructor, and nothing can run while the assembly is still
        // loading — so the blob is kept and decoded on first request.
        for row in 1..=md.row_count(TableId::CustomAttribute) {
            let ca = md.custom_attribute(row).map_err(ExecutionError::Metadata)?;
            let nullable = ca.constructor.table() == Some(TableId::MemberRef) && assembly.nullable_constructors.contains(&ca.constructor.row());
            let constructor = match ca.constructor.table() {
                _ if nullable => continue,
                Some(TableId::MethodDef) => {
                    assembly.method_by_row.get(&ca.constructor.row()).copied()
                }
                Some(TableId::MemberRef) => {
                    assembly.member_ref_by_row.get(&ca.constructor.row()).copied()
                }
                _ => None,
            };
            // `[ThreadStatic]` changes where a field lives, so it is acted on
            // here rather than kept for reflection. Matched by the attribute
            // type's *name*: it is a framework type, and its constructor may
            // not resolve to anything this runtime registered.
            if ca.parent.table() == Some(TableId::Field)
                && attribute_type_name(&md, ca.constructor).as_deref() == Some("System.ThreadStaticAttribute")
            {
                if let Some(&field_id) = assembly.field_by_row.get(&ca.parent.row()) {
                    if self.registry.field(field_id).is_static {
                        // A typed zero, not null: a thread that has not
                        // written `[ThreadStatic] static int n` reads `0`.
                        // (Ordinary statics are zeroed where they are read;
                        // this default is returned as it is.)
                        let initial = match self.static_value(field_id) {
                            Value::Null => self.zero_for(&self.registry.field(field_id).signature),
                            v => v,
                        };
                        self.thread_static_defaults.insert(field_id.index() as u32, initial);
                    }
                }
            }
            if ca.parent.table() == Some(TableId::TypeDef)
                && attribute_type_name(&md, ca.constructor).as_deref() == Some("System.FlagsAttribute")
            {
                assembly.flags_enums.insert(ca.parent.row(), ());
            }
            if ca.parent.table() == Some(TableId::Assembly)
                && attribute_type_name(&md, ca.constructor).as_deref() == Some("System.Runtime.CompilerServices.DisableRuntimeMarshallingAttribute")
            {
                native.raw = true;
            }
            if ca.parent.table() == Some(TableId::TypeDef)
                && attribute_type_name(&md, ca.constructor).as_deref() == Some("System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute")
            {
                // `CharSet = CharSet.Unicode`: the name, then the number.
                let at = ca.value.windows(8).position(|w| w == b"\x07CharSet");
                let set = at.and_then(|at| ca.value.get(at + 8)).copied().unwrap_or(0);
                if set == 3 || set == 4 && cfg!(windows) {
                    native.wide_delegates.insert(ca.parent.row());
                }
            }
            // Which method a state machine was, for a stack trace to name. The
            // attribute's one argument is the class: after a two-byte prolog,
            // its length and its name.
            if ca.parent.table() == Some(TableId::MethodDef) {
                let name = attribute_type_name(&md, ca.constructor);
                if name.as_deref() == Some("System.Runtime.CompilerServices.ExtensionAttribute") {
                    assembly.extension_methods.insert(ca.parent.row(), ());
                }
                if name.as_deref() == Some("System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute") {
                    native.callers.insert(ca.parent.row());
                }
                let iterator = match name.as_deref() {
                    Some("System.Runtime.CompilerServices.AsyncStateMachineAttribute")
                    | Some("System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute") => Some(false),
                    Some("System.Runtime.CompilerServices.IteratorStateMachineAttribute") => Some(true),
                    _ => None,
                };
                if let (Some(iterator), Some(name)) = (iterator, first_string(ca.value)) {
                    assembly.state_machines.insert(name.to_string(), (ca.parent, iterator));
                }
            }
            // How a debugger is asked to show a type, and what to leave out.
            match ca.parent.table() {
                Some(TableId::TypeDef)
                    if attribute_type_name(&md, ca.constructor).as_deref()
                        == Some("System.Diagnostics.DebuggerDisplayAttribute") =>
                {
                    if let Some(text) = first_string(ca.value) {
                        assembly.debugger_displays.insert(ca.parent.raw(), text.to_string());
                    }
                }
                Some(table @ (TableId::Field | TableId::Property))
                    // the prolog, then the enum's value: 0 is `Never`
                    if ca.value.get(2..6) == Some(&[0, 0, 0, 0])
                        && attribute_type_name(&md, ca.constructor).as_deref()
                            == Some("System.Diagnostics.DebuggerBrowsableAttribute") =>
                {
                    let member = if table == TableId::Field {
                        assembly.field_by_row.get(&ca.parent.row()).map(|f| {
                            let f = self.registry.field(*f);
                            (f.declaring_type, f.name.clone())
                        })
                    } else {
                        assembly.property_by_row.get(&ca.parent.row()).map(|p| {
                            let p = self.registry.property(*p);
                            (p.declaring_type, p.name.clone())
                        })
                    };
                    // The compiler hides every auto-property's backing field;
                    // it is listed as the property.
                    if let Some(member) = member.filter(|(_, name)| !name.starts_with('<')) {
                        assembly.debugger_hidden.push(member);
                    }
                }
                _ => {}
            }
            let Some(constructor) = constructor else { continue };
            assembly
                .attributes
                .entry(ca.parent.raw())
                .or_default()
                .push(CustomAttribute { constructor, value: ca.value.to_vec(), row });
        }

        if native != NativeDeclarations::default() {
            self.meet_native_code(&native);
            assembly.native = Some(Arc::new(native));
        }
        assembly.from_memory = from_memory;
        if !from_memory || known.is_none_or(|k| self.assembly(k).from_memory) {
            self.by_name.insert(name, id);
        }
        self.assemblies.push(Arc::new(assembly));

        // Vtables need every type in the assembly present, so build them last.
        self.build_vtables(id);
        Ok(id)
    }

    /// Makes the constructions and arrays the `TypeSpec`s of `rows` name.
    fn bind_type_specs(&mut self, assembly: &mut LoadedAssembly, rows: &[u32]) {
        // --- pass 7b: closed constructions of user generic types --------------
        //
        // `Box<int>` and `Box<string>` become two runtime types rather than one.
        // They share the definition's methods — generics are still erased for
        // *execution*, one body serves every argument — but each carries its own
        // type arguments and its own static storage, which is what
        // `typeof(T)`, `x is T` and a per-instantiation static field need.
        //
        // Framework generics are deliberately left erased. Every native binding
        // is keyed by its declaring type's name, so giving `List<int>` a type of
        // its own would put `List`1::Add` out of reach of the implementation
        // behind it — and nothing in the collections needs `T` at run time
        // anyway, because their storage is self-describing.
        let spec_rows: Vec<(u32, TypeSig)> =
            rows.iter().filter_map(|row| assembly.type_specs.get(row).map(|sig| (*row, sig.clone()))).collect();
        for (row, sig) in spec_rows {
            let TypeSig::GenericInst { definition, args, .. } = sig.unwrap_modifiers() else {
                continue;
            };
            let Some(open) = self.resolve_type_token(assembly, *definition) else { continue };
            // Framework types live in the synthetic BCL assembly.
            if self.registry.ty(open).assembly == self.bcl {
                continue;
            }
            let resolved: Vec<TypeId> =
                args.iter().filter_map(|a| self.argument_type_sig(assembly, a)).collect();
            if resolved.len() != args.len() {
                continue;
            }
            let constructed = self.construct_generic(open, &resolved);
            assembly.generic_instances.insert(row, constructed);
        }
        let vectors: Vec<(u32, TypeSig)> = rows
            .iter()
            .filter_map(|row| assembly.type_specs.get(row).map(|sig| (*row, sig)))
            .filter(|(_, sig)| !mentions_generic_parameter(sig))
            .filter_map(|(row, sig)| match sig.unwrap_modifiers() {
                TypeSig::SzArray(element) => Some((row, (**element).clone())),
                _ => None,
            })
            .collect();
        for (row, element) in vectors {
            if let Some(vector) = self.vector_type(assembly, &element) {
                assembly.vector_specs.insert(row, vector);
            }
        }
    }

    fn bind_member_refs(&mut self, md: &rustclr_metadata::Metadata<'_>, assembly: &mut LoadedAssembly, rows: &[u32]) -> ExecResult<()> {
        // --- pass 8: MemberRefs -----------------------------------------------
        let id = assembly.id;
        for &row in rows {
            let mr = md.member_ref(row).map_err(ExecutionError::Metadata)?;
            // A member of `EventCallback<!!0>` -- a generic type over a
            // *method* type parameter -- has no single construction to bind
            // to. Its open definition has the same members and layout, since
            // generics are erased for execution, so the reference binds there.
            let resolved_parent = self.resolve_type_token(assembly, mr.class).or_else(|| {
                if mr.class.table() != Some(TableId::TypeSpec) {
                    return None;
                }
                match assembly.type_specs.get(&mr.class.row())? {
                    TypeSig::GenericInst { definition, .. } => self.resolve_type_token(assembly, *definition),
                    _ => None,
                }
            });
            let Some(parent) = resolved_parent else {
                // The declaring type is not loaded, so this reference cannot be
                // bound. Record it: a caller reaching it at run time gets
                // "could not resolve token", and `verify` should have said so
                // first.
                let scope = describe_member_scope(md, mr.class);
                assembly
                    .unresolved_members
                    .insert(row, format!("{scope}::{}", mr.name));
                if mr.signature.first().copied() != Some(0x06) {
                    if let Ok(sig) = SignatureParser::new(mr.signature).parse_method() {
                        let returns = !matches!(sig.return_type.unwrap_modifiers(), TypeSig::Void);
                        assembly
                            .unresolved_method_shapes
                            .insert(row, (mr.name.to_string(), sig.params.len(), returns, sig.has_this));
                    }
                }
                continue;
            };

            // Pass 7b ran before this, so `parent` is already the *constructed*
            // type when the reference names one — which is what binds a field
            // reference to that construction's own static slot, and what lets
            // `newobj` build an instance that knows its type arguments.
            if self.registry.ty(parent).generic_definition.is_some() {
                assembly.member_ref_owner.insert(row, parent);
            }

            if mr.class.table() == Some(TableId::TypeSpec)
                && assembly.type_specs.get(&mr.class.row()).is_some_and(mentions_generic_parameter)
            {
                assembly.member_ref_open_class.insert(row, mr.class);
            }

            // A constructor, and a field: `Item1` through a pointer to a tuple.
            if (mr.name == ".ctor" || mr.signature.first() == Some(&6)) && self.registry.framework_generic(parent) {
                assembly.made_class.insert(row, mr.class);
            }
            if self.registry.ty(parent).kind == TypeKind::Interface && mr.class.table() == Some(TableId::TypeSpec) {
                if let Some(TypeSig::GenericInst { args, .. }) = assembly.type_specs.get(&mr.class.row()) {
                    if args.iter().any(|a| matches!(a.unwrap_modifiers(), TypeSig::GenericInst { .. } | TypeSig::SzArray(_))) {
                        assembly.interface_class.insert(row, mr.class);
                    }
                }
            }

            // The arguments the reference itself names, whether or not the
            // definition got a runtime type per construction.
            if let Some(mut args) = self.type_spec_arguments(assembly, mr.class) {
                self.keep_tuples(assembly, mr.class, &mut args);
                assembly.member_ref_type_args.insert(row, args);
            }

            if mr.class.table() == Some(TableId::TypeSpec) {
                if let Some(TypeSig::Array { element, rank, .. }) = assembly.type_specs.get(&mr.class.row()).cloned() {
                    if let Some(element) = self.resolve_type_sig(assembly, &element) {
                        assembly.md_array_refs.insert(row, (element, rank));
                    }
                }
            }

            // A member ref signature starting with FIELD names a field.
            if mr.signature.first().copied() == Some(0x06) {
                if self.registry.ty(parent).assembly == AssemblyId(0) {
                    if let Ok(sig) = SignatureParser::new(mr.signature).parse_field() {
                        assembly.field_ref_signature.insert(row, sig);
                    }
                }
                if let Some(f) = self.registry.find_instance_field(parent, mr.name) {
                    assembly.field_ref_by_row.insert(row, f);
                } else if let Some(f) = self
                    .registry
                    .ty(parent)
                    .static_fields
                    .iter()
                    .find(|f| self.registry.field(**f).name == mr.name)
                    .copied()
                {
                    assembly.field_ref_by_row.insert(row, f);
                } else {
                    // C# may have it, or nobody: see [`Self::stand_in_field`].
                    let owner = self.registry.ty(parent).full_name();
                    assembly.unresolved_members.insert(row, format!("{owner}::{}", mr.name));
                }
                continue;
            }

            let Ok(sig) = SignatureParser::new(mr.signature).parse_method() else { continue };
            // `&assembly`, not the definition's: this signature was written in
            // *this* assembly's tables, so its type tokens only mean anything
            // here. See [`Self::find_method_on_type_from`].
            let resolved = self.find_method_on_type_from(parent, mr.name, &sig, assembly);
            match resolved {
                Some(m) => {
                    assembly.member_ref_by_row.insert(row, m);
                }
                None => {
                    // Framework member with no managed body: synthesise an
                    // internal-call stub that RustBCL will service by name.
                    let declaring_name = self.registry.ty(parent).full_name();
                    let is_static_guess = !sig.has_this;
                    let flags = if is_static_guess { method_attributes::STATIC } else { 0 };
                    let method_id = self.registry.add_method(MethodInfo {
                        id: MethodId::INVALID,
                        name: mr.name.to_string(),
                        declaring_type: parent,
                        token: Token::new(TableId::MemberRef, row),
                        assembly: id,
                        param_names: Vec::new(),
                        generic_args: Vec::new(),
                        qualified_name: native_key_typed(&declaring_name, mr.name, &sig),
                        signature: sig,
                        flags,
                        impl_flags: method_impl_attributes::INTERNAL_CALL,
                        kind: MethodKind::InternalCall,
                        vtable_slot: None,
                    });
                    assembly.member_ref_by_row.insert(row, method_id);
                }
            }
        }
        Ok(())
    }

    fn bind_method_specs(&mut self, md: &rustclr_metadata::Metadata<'_>, assembly: &mut LoadedAssembly, rows: &[u32]) -> ExecResult<()> {
        // --- pass 9: MethodSpecs ----------------------------------------------
        // A `MethodSpec` names a generic method plus its type arguments. With
        // generics erased there is one implementation, so each spec resolves to
        // the open definition. Without this, every call to a generic method —
        // including the `AppendFormatted<T>` behind string interpolation — fails
        // to resolve.
        for &row in rows {
            let spec = md.method_spec(row).map_err(ExecutionError::Metadata)?;
            let target = match spec.method.table() {
                Some(TableId::MethodDef) => assembly.method_by_row.get(&spec.method.row()).copied(),
                Some(TableId::MemberRef) => {
                    assembly.member_ref_by_row.get(&spec.method.row()).copied()
                }
                _ => None,
            };
            let Some(method) = target else {
                if spec.method.table() == Some(TableId::MemberRef)
                    && assembly.unresolved_method_shapes.contains_key(&spec.method.row())
                {
                    if let Ok(arguments) = SignatureParser::new(spec.instantiation).parse_method_spec() {
                        assembly.unresolved_method_specs.insert(row, (spec.method.row(), arguments));
                    }
                }
                continue;
            };

            // Give the instantiation its own entry, named after the concrete
            // type arguments. Generics are still erased for execution — the
            // body is shared — but the *name* now distinguishes
            // `AppendFormatted<bool>` from `AppendFormatted<int>`, which is
            // what lets a native implementation render `True` rather than `1`.
            let specialised = match SignatureParser::new(spec.instantiation).parse_method_spec() {
                Ok(arguments) if !arguments.is_empty() => {
                    if arguments.iter().any(mentions_generic_parameter) {
                        assembly.method_spec_open.insert(row, (method, arguments.clone()));
                    }
                    let base = self.registry.method(method);
                    let declaring = self.registry.ty(base.declaring_type).full_name();
                    let concrete = MethodSig {
                        params: base
                            .signature
                            .params
                            .iter()
                            .map(|p| substitute_method_generics(p, &arguments))
                            .collect(),
                        ..base.signature.clone()
                    };
                    // Resolve each argument to a real type id. This is what
                    // the instantiation knows and the open definition does not,
                    // and it is what `!!N` reads at run time. A native asks
                    // only which erased type it was given.
                    let mut clone = base.clone();
                    let native = self.is_framework_type(clone.declaring_type);
                    let mut kept = Vec::new();
                    let resolved: Vec<TypeId> = arguments
                        .iter()
                        .map(|a| {
                            // Of a `T?` a native has to know the `T`, to print one.
                            let erased = self.resolve_type_sig(assembly, a);
                            let keep = !native || erased.is_some_and(|t| self.registry.ty(t).is_named("System", "Nullable`1"));
                            let exact = self.argument_type_sig(assembly, a).unwrap_or(self.core.object);
                            kept.push(exact);
                            if keep { exact } else { erased.unwrap_or(self.core.object) }
                        })
                        .collect();
                    clone.qualified_name = native_key_typed(&declaring, &clone.name, &concrete);
                    clone.signature = concrete;
                    clone.generic_args = resolved;
                    let told = kept != clone.generic_args;
                    let id = self.registry.add_method(clone);
                    self.record_open(id, method);
                    self.unlaid.push((id, method));
                    if told {
                        self.native_arguments.insert(id, kept);
                    }
                    Some(id)
                }
                _ => None,
            };

            assembly.method_spec_by_row.insert(row, specialised.unwrap_or(method));
            let member = spec.method.row();
            if spec.method.table() == Some(TableId::MemberRef)
                && (assembly.member_ref_owner.contains_key(&member) || assembly.member_ref_open_class.contains_key(&member))
            {
                assembly.method_spec_refs.insert(row, member);
            }
        }
        Ok(())
    }

    /// Lays out virtual dispatch tables for every type in an assembly.
    ///
    /// A derived type inherits its base's slots, then either overrides an
    /// inherited slot (matching name and signature, without `newslot`) or
    /// appends a new one.
    fn build_vtables(&mut self, assembly: AssemblyId) {
        let type_ids: Vec<TypeId> = self
            .assemblies[assembly.index()]
            .type_by_row
            .values()
            .copied()
            .collect();

        // An override with a more derived return type (`override Oak Grow()` of
        // `Tree Grow()`) has a slot of its own, and says with a `MethodImpl`
        // which one it takes besides.
        let mut covariant: HashMap<TypeId, Vec<(MethodId, MethodId)>> = HashMap::new();
        for ((class, declared), body) in &self.assemblies[assembly.index()].method_impls {
            let of = self.registry.method(*declared).declaring_type;
            if self.registry.ty(of).kind != TypeKind::Interface && self.registry.ty(*class).kind != TypeKind::Interface {
                covariant.entry(*class).or_default().push((*declared, *body));
            }
        }

        // Base types must be laid out first.
        let mut ordered = type_ids.clone();
        ordered.sort_by_key(|id| self.registry.base_chain(*id).count());

        for type_id in ordered {
            // A base that is a construction (`InputText : InputBase<string>`)
            // was copied from its definition before any vtable existed, so the
            // definition's is the one to inherit.
            let base_vtable = match self.registry.ty(type_id).base {
                Some(b) => {
                    let source = self.registry.ty(b).generic_definition.unwrap_or(b);
                    self.registry.ty(source).vtable.clone()
                }
                None => Vec::new(),
            };
            let mut vtable = base_vtable;
            let methods = self.registry.ty(type_id).methods.clone();

            for method_id in methods {
                let m = self.registry.method(method_id);
                if !m.is_virtual() {
                    continue;
                }
                let is_newslot = m.flags & method_attributes::NEW_SLOT != 0;
                let name = m.name.clone();
                let sig = m.signature.clone();
                let defined_in = m.assembly;

                let existing = if is_newslot { None } else { self.overridden_slot(type_id, &vtable, &name, &sig, defined_in) };

                let slot = match existing {
                    Some(index) => {
                        // Every slot it has: see `covariant`.
                        let before = vtable[index];
                        vtable.iter_mut().filter(|m| **m == before).for_each(|m| *m = method_id);
                        index
                    }
                    None => {
                        vtable.push(method_id);
                        vtable.len() - 1
                    }
                };
                self.registry.method_mut(method_id).vtable_slot = Some(slot as u32);
            }
            for (declared, body) in covariant.get(&type_id).into_iter().flatten() {
                let slot = self.registry.method(*declared).vtable_slot;
                if let Some(taken) = slot.and_then(|slot| vtable.get(slot as usize)).copied() {
                    vtable.iter_mut().filter(|m| **m == taken).for_each(|m| *m = *body);
                }
            }

            self.registry.ty_mut(type_id).vtable = vtable;
        }
        // Nor had an instantiation of a generic method its slot yet.
        let made = self.method_instantiations.iter().flat_map(|(open, made)| made.iter().map(|(_, m)| (*m, *open)));
        for (m, open) in made.chain(core::mem::take(&mut self.unlaid)) {
            if let slot @ Some(_) = self.registry.method(open).vtable_slot {
                self.registry.method_mut(m).vtable_slot = slot;
            }
        }

        // Constructions copied their definition's (then empty) vtable; give
        // them the finished one, or a virtual call on a `List<T>`-shaped user
        // type would find no slot.
        let constructions: Vec<(TypeId, TypeId)> = self
            .generic_constructions
            .values()
            .flat_map(|list| list.iter().map(|(_, c)| *c))
            .filter_map(|c| self.registry.ty(c).generic_definition.map(|d| (c, d)))
            .collect();
        for (construction, definition) in constructions {
            let vtable = self.registry.ty(definition).vtable.clone();
            if !vtable.is_empty() {
                self.registry.ty_mut(construction).vtable = vtable;
            }
            // Properties are registered after constructions are made, too.
            let properties = self.registry.ty(definition).properties.clone();
            if !properties.is_empty() {
                self.registry.ty_mut(construction).properties = properties;
            }
        }
    }

    /// The slot an override in `class` takes, of the ones it inherited: the
    /// most derived with this name and signature.
    ///
    /// An override and the method it overrides are often written in different
    /// assemblies -- a component's `BuildRenderTree(RenderTreeBuilder)` against
    /// its base class -- and a type token means something only in the tables
    /// that wrote it. Comparing the raw tokens gave the override a new slot, so
    /// the base's empty method ran instead.
    fn overridden_slot(&mut self, class: TypeId, vtable: &[MethodId], name: &str, sig: &MethodSig, defined_in: AssemblyId) -> Option<usize> {
        let candidates: Vec<usize> = (0..vtable.len())
            .rev()
            .filter(|n| {
                let s = self.registry.method(vtable[*n]);
                s.name == name
                    && s.signature.params.len() == sig.params.len()
                    && s.signature.has_this == sig.has_this
                    && s.signature.generic_param_count == sig.generic_param_count
            })
            .collect();
        if candidates.iter().any(|n| vtable[*n] != vtable[candidates[0]]) {
            // Several of the name: with what each class's parameters are here,
            // all types have to be the same, the returned one too. A generator
            // of EF Core's has `int Next(EntityEntry)`, which overrides
            // `T Next(EntityEntry)` of its `ValueGenerator<int>` and not the
            // `object Next(EntityEntry)` that one hides.
            let own: Vec<TypeId> = (0..self.registry.ty(class).generic_param_count).map(|n| self.type_parameter_of(class, n)).collect();
            let mine: Vec<TypeId> = (0..sig.generic_param_count).map(|n| self.method_parameter_of(MethodId::INVALID, n)).collect();
            let types = |loader: &mut Self, from: AssemblyId, sig: &MethodSig, of: &[TypeId]| -> Option<Vec<TypeId>> {
                sig.params.iter().chain([&sig.return_type]).map(|p| loader.reflect_type_sig_with(from, p, of, &mine)).collect()
            };
            if let Some(wanted) = types(self, defined_in, sig, &own) {
                // The bases, as `class` derives from them.
                let mut bases: Vec<(TypeId, Vec<TypeId>)> = Vec::new();
                let (mut at, mut of) = (class, own);
                while let Some(base) = self.exact_base_of(at, &of) {
                    let info = self.registry.ty(base);
                    of = info.generic_args.clone();
                    at = info.generic_definition.unwrap_or(base);
                    bases.push((at, of.clone()));
                }
                for n in &candidates {
                    let s = self.registry.method(vtable[*n]);
                    let (from, theirs, owner) = (s.assembly, s.signature.clone(), s.declaring_type);
                    let owner = self.registry.ty(owner).generic_definition.unwrap_or(owner);
                    let of = bases.iter().find(|(b, _)| *b == owner).map(|(_, args)| args.clone()).unwrap_or_default();
                    if types(self, from, &theirs, &of).as_ref() == Some(&wanted) {
                        return Some(*n);
                    }
                }
            }
        }
        // Strict first: a type parameter matches only a type parameter.
        // `TypedBindingEntry<T>` overrides both `ConvertAndValidate(TSource)`
        // and `ConvertAndValidate(BindingValue<TSource>)`; with `!0` as a
        // wildcard both overrides took one slot, and binding values reached
        // the method for plain ones (Avalonia).
        let strict = candidates.iter().find(|n| {
            let s = self.registry.method(vtable[**n]);
            s.assembly == defined_in && signatures_match_strict(&s.signature, sig)
        });
        strict.or_else(|| {
            candidates.iter().find(|n| {
                let s = self.registry.method(vtable[**n]);
                match (self.assembly_opt(s.assembly), self.assembly_opt(defined_in)) {
                    (Some(a), Some(b)) if a.id != b.id => self.signatures_match_across(&s.signature, a, sig, b),
                    _ => signatures_match(&s.signature, sig),
                }
            })
        })
        .copied()
    }

    /// The method an object of `ty` has for `declared`, of an interface or a
    /// class without a vtable, going by its name and shape: only one that
    /// [`may_implement`] it and [answers with](Self::may_return) the same.
    pub fn implementation_by_name(&self, ty: TypeId, declared: MethodId) -> Option<MethodId> {
        let want = self.registry.method(declared);
        // `ModuleBuilder` is no `Module` here: its `GetType(string)` stands for
        // the one it overrides on .NET by name alone.
        let of = self.registry.ty(want.declaring_type);
        let derived = of.kind == TypeKind::Interface || self.registry.base_chain(ty).any(|t| self.registry.same_type(t, want.declaring_type) || self.registry.ty(t).generic_definition == Some(want.declaring_type));
        let class = derived && of.kind != TypeKind::Interface;
        // What a class declares, a method in a slot of its own only hides.
        let hides = |m: MethodId| {
            let found = self.registry.method(m);
            class && self.registry.base_chain(found.declaring_type).any(|id| {
                self.registry.ty(id).methods.iter().any(|o| {
                    let info = self.registry.method(*o);
                    info.flags & method_attributes::NEW_SLOT != 0 && info.is_virtual() && info.name == want.name && (*o == m || signatures_match(&info.signature, &found.signature))
                })
            })
        };
        if let Some(from) = self.assembly_opt(want.assembly) {
            return self.find_method_from(ty, &want.name, &want.signature, from, derived).filter(|m| !hides(*m));
        }
        self.registry.base_chain(ty).find_map(|id| {
            self.registry.ty(id).methods.iter().copied().find(|m| {
                let info = self.registry.method(*m);
                info.name == want.name && (!derived || may_implement(info)) && signatures_match(&info.signature, &want.signature)
            })
        })
    }

    /// Finds a method declared on `ty` or inherited, matching name and shape,
    /// for a signature written in another assembly's tables.
    ///
    /// A `ValueType`/`Class` in a signature is a *token*, and a token means
    /// nothing outside the assembly whose tables it indexes. Comparing two
    /// raw tokens therefore says "different" for a parameter that is the same
    /// type — which is every struct or enum parameter on a method called
    /// across an assembly reference. The method then fails to resolve, gets
    /// synthesised as an internal call, and the program dies at the call site
    /// with `no implementation for ...(int,int,#16777256)` even though the
    /// method has a perfectly good IL body.
    ///
    /// So each side's tokens are resolved in *its own* assembly first, and the
    /// resulting [`TypeId`]s are compared. Primitives need none of this and
    /// take the same path as before.
    pub fn find_method_on_type_from(
        &self,
        ty: TypeId,
        name: &str,
        sig: &MethodSig,
        from: &LoadedAssembly,
    ) -> Option<MethodId> {
        self.find_method_from(ty, name, sig, from, false)
    }

    fn find_method_from(
        &self,
        ty: TypeId,
        name: &str,
        sig: &MethodSig,
        from: &LoadedAssembly,
        implementing: bool,
    ) -> Option<MethodId> {
        // Exact first, then lenient. A `MemberRef` names a member of a generic
        // type in the definition's own terms — `!1` is "the second type
        // parameter" on both sides — so a parameter matching only the same
        // parameter is the precise test. Treating `!1` as a wildcard instead
        // made `GetOrAdd(!0, !1)` bind to `GetOrAdd(!0, Func<!0, !1>)`, the
        // first overload declared. The lenient pass is kept for whatever the
        // exact one cannot place, so this only ever picks a better overload.
        for exact in [true, false] {
            for id in self.registry.base_chain(ty) {
                for m in &self.registry.ty(id).methods {
                    let info = self.registry.method(*m);
                    if info.name != name {
                        continue;
                    }
                    if implementing && !(may_implement(info) && self.may_return(info, sig, from)) {
                        continue;
                    }
                    // Conversion operators are the one thing C# overloads by
                    // what they return: `(string)node` and `(int)node` take
                    // the same parameter.
                    if matches!(name, "op_Explicit" | "op_Implicit" | "op_CheckedExplicit") {
                        let (a, b) = (info.signature.return_type.unwrap_modifiers(), sig.return_type.unwrap_modifiers());
                        let same = match if info.assembly == from.id { Some(from) } else { self.assembly_opt(info.assembly) } {
                            Some(defined_in) if exact => self.type_sigs_match_exactly(a, defined_in, b, from),
                            Some(defined_in) => self.type_sigs_match_across(a, defined_in, b, from),
                            None => true,
                        };
                        if !same {
                            continue;
                        }
                    }
                    // A natively-registered framework method has no tables, so
                    // there is nothing to resolve its signature against and the
                    // structural comparison is already the right one.
                    // A method of the assembly being loaded: it is not in the
                    // assembly list yet, but `from` is that assembly. Without
                    // this the lenient comparison ran, in which a type
                    // parameter matches anything, and `N(T, int)` bound to
                    // `N(IList, int)` declared before it (AvaloniaList.Add).
                    let defined = if info.assembly == from.id { Some(from) } else { self.assembly_opt(info.assembly) };
                    let matched = match defined {
                        Some(defined_in) if exact => {
                            self.signatures_match_exactly(&info.signature, defined_in, sig, from)
                        }
                        Some(defined_in) => {
                            self.signatures_match_across(&info.signature, defined_in, sig, from)
                        }
                        None => signatures_match(&info.signature, sig),
                    };
                    if matched {
                        return Some(*m);
                    }
                }
            }
        }
        None
    }

    /// [`Self::signatures_match_across`] with generic parameters compared by
    /// position rather than matching anything.
    fn signatures_match_exactly(
        &self,
        a: &MethodSig,
        a_from: &LoadedAssembly,
        b: &MethodSig,
        b_from: &LoadedAssembly,
    ) -> bool {
        if a.params.len() != b.params.len() || a.has_this != b.has_this || a.generic_param_count != b.generic_param_count {
            return false;
        }
        a.params.iter().zip(&b.params).all(|(x, y)| {
            self.type_sigs_match_exactly(x.unwrap_modifiers(), a_from, y.unwrap_modifiers(), b_from)
        })
    }

    fn type_sigs_match_exactly(
        &self,
        a: &TypeSig,
        a_from: &LoadedAssembly,
        b: &TypeSig,
        b_from: &LoadedAssembly,
    ) -> bool {
        use TypeSig::*;
        match (a, b) {
            (Var(x), Var(y)) | (MVar(x), MVar(y)) => x == y,
            (Var(_) | MVar(_), _) | (_, Var(_) | MVar(_)) => false,
            (
                GenericInst { definition: d1, args: a1, .. },
                GenericInst { definition: d2, args: a2, .. },
            ) => {
                let same_definition = match (
                    self.resolve_type_token(a_from, *d1),
                    self.resolve_type_token(b_from, *d2),
                ) {
                    (Some(x), Some(y)) => x == y,
                    _ => self.same_name_while_late(*d1, a_from, *d2, b_from).unwrap_or(d1 == d2),
                };
                same_definition
                    && a1.len() == a2.len()
                    && a1.iter().zip(a2).all(|(x, y)| {
                        self.type_sigs_match_exactly(x.unwrap_modifiers(), a_from, y.unwrap_modifiers(), b_from)
                    })
            }
            (SzArray(x), SzArray(y)) | (ByRef(x), ByRef(y)) | (Ptr(x), Ptr(y)) => self
                .type_sigs_match_exactly(x.unwrap_modifiers(), a_from, y.unwrap_modifiers(), b_from),
            _ => self.type_sigs_match_across(a, a_from, b, b_from),
        }
    }

    /// [`signatures_match`], with each side's type tokens resolved first.
    fn signatures_match_across(
        &self,
        a: &MethodSig,
        a_from: &LoadedAssembly,
        b: &MethodSig,
        b_from: &LoadedAssembly,
    ) -> bool {
        // `On(string, Action<T[]>)` and `On<T1>(string, Action<T1>)` differ
        // only in generic arity, and a method type parameter matches any
        // type below, so the arity has to agree first.
        if a.params.len() != b.params.len() || a.has_this != b.has_this || a.generic_param_count != b.generic_param_count {
            return false;
        }
        a.params.iter().zip(&b.params).all(|(x, y)| {
            self.type_sigs_match_across(
                x.unwrap_modifiers(),
                a_from,
                y.unwrap_modifiers(),
                b_from,
            )
        })
    }

    fn type_sigs_match_across(
        &self,
        a: &TypeSig,
        a_from: &LoadedAssembly,
        b: &TypeSig,
        b_from: &LoadedAssembly,
    ) -> bool {
        use TypeSig::*;
        match (a, b) {
            // A named type on either side: resolve both and compare identity.
            // When either side does not resolve — a type this build does not
            // load — there is nothing to compare, so fall through to the raw
            // token comparison. That is what this did before resolution was
            // added, and keeping it means the change can only ever match
            // *more* than it used to.
            (ValueType(_) | Class(_), _) | (_, ValueType(_) | Class(_)) => {
                match (self.named_type(a, a_from), self.named_type(b, b_from)) {
                    (Some(x), Some(y)) => x == y,
                    _ => match (a, b) {
                        (ValueType(x) | Class(x), ValueType(y) | Class(y)) => self.same_name_while_late(*x, a_from, *y, b_from),
                        _ => None,
                    }
                    .unwrap_or_else(|| type_sigs_match(a, b)),
                }
            }
            // `Action<string>` written in two assemblies: the definitions are
            // tokens in each one's own tables, so resolve them, then compare
            // the arguments the same way. Comparing the raw definition tokens
            // said "different" for every generic parameter of a method called
            // across an assembly reference, which left overloads that differ
            // only there -- `CreateBinder(Action<string>)` and
            // `CreateBinder(Action<bool>)` -- unresolvable.
            (
                GenericInst { definition: d1, args: a1, .. },
                GenericInst { definition: d2, args: a2, .. },
            ) => {
                let same_definition = match (
                    self.resolve_type_token(a_from, *d1),
                    self.resolve_type_token(b_from, *d2),
                ) {
                    (Some(x), Some(y)) => x == y,
                    _ => self.same_name_while_late(*d1, a_from, *d2, b_from).unwrap_or(d1 == d2),
                };
                same_definition
                    && a1.len() == a2.len()
                    && a1.iter().zip(a2).all(|(x, y)| {
                        self.type_sigs_match_across(x.unwrap_modifiers(), a_from, y.unwrap_modifiers(), b_from)
                    })
            }
            (SzArray(x), SzArray(y)) | (ByRef(x), ByRef(y)) | (Ptr(x), Ptr(y)) => self
                .type_sigs_match_across(
                    x.unwrap_modifiers(),
                    a_from,
                    y.unwrap_modifiers(),
                    b_from,
                ),
            _ => type_sigs_match(a, b),
        }
    }

    /// The runtime type a `ValueType`/`Class` signature names, if it is one.
    fn named_type(&self, sig: &TypeSig, from: &LoadedAssembly) -> Option<TypeId> {
        match sig {
            TypeSig::ValueType(t) | TypeSig::Class(t) => self.resolve_type_token(from, *t),
            _ => None,
        }
    }

    /// Whether a method may return what `sig` says: `false` only when they are
    /// known to be two types. EF Core's `EntityType` has a `Navigation?
    /// FindNavigation(string)`, and `IMutableEntityType`'s own, which returns
    /// an `IMutableNavigation?`, is not implemented by it.
    fn may_return(&self, info: &MethodInfo, sig: &MethodSig, from: &LoadedAssembly) -> bool {
        let here = if info.assembly == from.id { Some(from) } else { self.assembly_opt(info.assembly) };
        here.is_none_or(|here| self.may_be_one_type(&info.signature.return_type, here, &sig.return_type, from))
    }

    fn may_be_one_type(&self, a: &TypeSig, a_from: &LoadedAssembly, b: &TypeSig, b_from: &LoadedAssembly) -> bool {
        use TypeSig::*;
        let same = |x: Token, y: Token| match (self.resolve_type_token(a_from, x), self.resolve_type_token(b_from, y)) {
            (Some(x), Some(y)) => x == y,
            _ => self.same_name_while_late(x, a_from, y, b_from).unwrap_or(true),
        };
        match (a.unwrap_modifiers(), b.unwrap_modifiers()) {
            (Var(_) | MVar(_), _) | (_, Var(_) | MVar(_)) => true,
            (ValueType(x) | Class(x), ValueType(y) | Class(y)) => same(*x, *y),
            (GenericInst { definition: x, args: xs, .. }, GenericInst { definition: y, args: ys, .. }) => {
                same(*x, *y) && xs.len() == ys.len() && xs.iter().zip(ys).all(|(x, y)| self.may_be_one_type(x, a_from, y, b_from))
            }
            (SzArray(x), SzArray(y)) | (ByRef(x), ByRef(y)) | (Ptr(x), Ptr(y)) => self.may_be_one_type(x, a_from, y, b_from),
            (Void, y) => matches!(y, Void),
            (x, Void) => matches!(x, Void),
            (GenericInst { .. } | SzArray(_), ValueType(_) | Class(_)) | (ValueType(_) | Class(_), GenericInst { .. } | SzArray(_)) => false,
            (GenericInst { .. }, SzArray(_)) | (SzArray(_), GenericInst { .. }) => false,
            // A primitive has a short form and, in some hands, a token.
            (ValueType(_) | Class(_), _) | (_, ValueType(_) | Class(_)) => true,
            (x, y) => x == y,
        }
    }

    /// Whether two tokens name one type, where a reference not bound yet (see
    /// [`LateRefs`]) can only be told by its name. `None` when neither is one.
    fn same_name_while_late(&self, a: Token, a_from: &LoadedAssembly, b: Token, b_from: &LoadedAssembly) -> Option<bool> {
        let late = |t: Token, from: &LoadedAssembly| {
            let late = from.late.as_ref().filter(|l| t.table() == Some(TableId::TypeRef) && l.types.contains_key(&t.row()))?;
            let row = late.image.metadata().type_ref(t.row()).ok()?;
            Some((row.namespace.to_string(), row.name.to_string()))
        };
        let known = |t: Token, from: &LoadedAssembly| self.resolve_type_token(from, t).map(|t| self.registry.ty(t));
        match (late(a, a_from), late(b, b_from)) {
            (Some(x), Some(y)) => Some(x == y),
            (Some((space, name)), None) => known(b, b_from).map(|t| t.is_named(&space, &name)),
            (None, Some((space, name))) => known(a, a_from).map(|t| t.is_named(&space, &name)),
            (None, None) => None,
        }
    }

    /// Resolves a `TypeDefOrRef`-shaped token within an assembly.
    /// The call-site signature a `calli` operand names.
    pub fn call_site_signature(
        &self,
        assembly: &LoadedAssembly,
        token: Token,
    ) -> Option<MethodSig> {
        if token.table() != Some(TableId::StandAloneSig) {
            return None;
        }
        assembly.call_sites.get(&token.row()).cloned()
    }

    /// The framework types a business application expects beyond the core:
    /// event payloads and `EventHandler<T>`, `Lazy<T>`, cultures (formatting
    /// is invariant), URIs, string comparers, `HashCode`, and the enums that
    /// appear in their signatures.
    ///
    /// Registered by RustBCL's full install rather than here in `new`: the
    /// minimal tier runs on boards with 200 KB of RAM, and these types push the
    /// registry past a power of two, which doubles its maps -- measured at
    /// 99 KB on the console subset, for types a board never uses.
    pub fn register_business_types(&mut self) {
        if self.registry.find_type_by_name("System.EventArgs").is_some() {
            return;
        }
        // A range of synthetic tokens no type registered in `new` reaches.
        let mut next_token = 0x00E0_0000u32;
        let mut synth = move || {
            next_token += 1;
            Token::new(TableId::TypeDef, next_token)
        };
        // `ISet<T>` is with the other collections; this one is seldom named.
        let read_only_set = self.add_native_type("System.Collections.Generic", "IReadOnlySet`1", TypeKind::Interface, None, synth());
        self.registry.ty_mut(read_only_set).generic_param_count = 1;
        let object = self.core.object;
        let value_type = self.core.value_type;
        let enum_type = self.core.enum_type;
        let multicast = self.core.multicast_delegate;

        // What every culture-taking overload names: `x.ToString("N2", culture)`.
        self.add_native_type("System", "IFormatProvider", TypeKind::Interface, None, synth());

        // Framework enums that appear in signatures and as values. They are
        // enums so a boxed `DayOfWeek` prints its name; RustBCL knows the names.
        for (ns, name) in [
            ("System", "DayOfWeek"),
            ("System", "StringComparison"),
            ("System", "StringSplitOptions"),
            ("System", "MidpointRounding"),
            ("System", "DateTimeKind"),
            ("System.Globalization", "NumberStyles"),
            ("System.Globalization", "DateTimeStyles"),
            // `task.Status`, which a program prints or compares. The numbers
            // are the ones RustBCL's task status field already uses.
            ("System.Threading.Tasks", "TaskStatus"),
        ] {
            let id = self.add_native_type(ns, name, TypeKind::Enum, Some(enum_type), synth());
            self.registry.ty_mut(id).underlying = Some(Primitive::Int32);
        }

        for (ns, name) in [
            ("System", "EventArgs"),
            ("System", "StringComparer"),
            ("System.Globalization", "TextInfo"),
            // `dictionary.GetValueOrDefault(key)` is an extension method here.
            ("System.Collections.Generic", "CollectionExtensions"),
            // `KeyValuePair.Create(k, v)`: the static half of `KeyValuePair<,>`.
            ("System.Collections.Generic", "KeyValuePair"),
            // HTML and URL escaping, which every SVG or HTML generator needs.
            ("System.Net", "WebUtility"),
            // .NET 11 runtime async: `await` is `AsyncHelpers.Await(task)`, and
            // every `async Main` ends in `HandleAsyncEntryPoint`, runtime async
            // or not. See `interp/runtime_async.rs`.
            ("System.Runtime.CompilerServices", "AsyncHelpers"),
        ] {
            self.add_native_type(ns, name, TypeKind::Class, Some(object), synth());
        }
        // A culture is its name and two objects; those are a string each, which
        // RustBCL's culture.rs reads.
        let provider = self.registry.find_type_by_name("System.IFormatProvider");
        for (name, fields) in [
            ("CultureInfo", &["name", "numbers", "dates"][..]),
            ("NumberFormatInfo", &["record", "readOnly"][..]),
            ("DateTimeFormatInfo", &["record", "readOnly"][..]),
        ] {
            let id = self.add_native_type_with_fields_of_kind(
                "System.Globalization",
                name,
                TypeKind::Class,
                Some(object),
                synth(),
                fields,
                self.bcl,
            );
            self.registry.ty_mut(id).interfaces.extend(provider);
            if name == "CultureInfo" {
                for field in ["invariant", "current", "currentUI"] {
                    self.add_native_static_field(id, field, synth());
                }
            }
        }
        self.add_native_type("System", "HashCode", TypeKind::ValueType, Some(value_type), synth());
        // Money. Its value lives in a struct RustBCL's decimal module owns.
        self.add_native_type("System", "Decimal", TypeKind::ValueType, Some(value_type), synth());
        self.add_native_type("System", "BitConverter", TypeKind::Class, Some(object), synth());
        // `Nullable.GetUnderlyingType(type)`, which serializers ask of every property.
        self.add_native_type("System", "Nullable", TypeKind::Class, Some(object), synth());

        // `StringComparer.Ordinal` and its siblings are one instance each, as
        // on .NET, where a program compares them by reference — an
        // `ImmutableDictionary` asks whether its comparer *is* the one given.
        // RustBCL fills these on first read.
        if let Some(comparer) = self.registry.find_type_by_name("System.StringComparer") {
            for name in STRING_COMPARER_SLOTS {
                self.add_native_static_field(comparer, name, synth());
            }
        }
        if let Some(encoding) = self.registry.find_type_by_name("System.Text.Encoding") {
            for name in ["UTF8Encoding", "UnicodeEncoding", "ASCIIEncoding", "UTF32Encoding"] {
                self.add_native_type("System.Text", name, TypeKind::Class, Some(encoding), synth());
            }
        }
        // The text a `Uri` was made from and its normalised absolute form.
        self.add_native_type_with_fields_of_kind(
            "System",
            "Uri",
            TypeKind::Class,
            Some(object),
            synth(),
            &["original", "absolute"],
            self.bcl,
        );
        let format = self.registry.find_type_by_name("System.FormatException").unwrap_or(self.core.exception);
        self.add_native_type("System", "UriFormatException", TypeKind::Class, Some(format), synth());
        // `EventArgs.Empty` is a static field; RustBCL fills it at install.
        if let Some(event_args) = self.registry.find_type_by_name("System.EventArgs") {
            self.add_native_static_field(event_args, "Empty", synth());
        }
        // So are `TimeSpan.Zero`, `DateTime.MinValue` and `Guid.Empty`: fields
        // in .NET, read with `ldsfld`. RustBCL fills these at install too.
        for (ty, names) in [
            ("System.TimeSpan", &["Zero", "MinValue", "MaxValue"][..]),
            ("System.DateTime", &["MinValue", "MaxValue", "UnixEpoch"][..]),
            ("System.Guid", &["Empty"][..]),
            // `Type.EmptyTypes`, for `GetConstructor(Type.EmptyTypes)`: made by
            // a native class constructor in RustBCL, on first use.
            ("System.Type", &["EmptyTypes", "Missing"][..]),
            ("System.Diagnostics.Stopwatch", &["Frequency", "IsHighResolution"][..]),
            ("System.IntPtr", &["Zero"][..]),
            ("System.UIntPtr", &["Zero"][..]),
            ("System.BitConverter", &["IsLittleEndian"][..]),
            ("System.Decimal", &["Zero", "One", "MinusOne", "MaxValue", "MinValue"][..]),
            ("System.IO.Path", &["DirectorySeparatorChar", "AltDirectorySeparatorChar", "PathSeparator", "VolumeSeparatorChar"][..]),
            // Made by a native class constructor too.
            ("System.Uri", URI_CONSTANTS),
        ] {
            if let Some(type_id) = self.registry.find_type_by_name(ty) {
                for name in names {
                    self.add_native_static_field(type_id, name, synth());
                }
            }
        }

        // `event EventHandler<T>` is the shape every .NET event takes.
        let handler = self.add_native_type("System", "EventHandler`1", TypeKind::Delegate, Some(multicast), synth());
        self.registry.ty_mut(handler).generic_param_count = 1;

        // The non-generic dictionary surface, which serializers and other
        // reflection-driven code test for: `case IDictionary d: foreach
        // (DictionaryEntry e in d)`. `DictionaryEntry` is a class here, for the
        // reason `KeyValuePair` is: `foreach` reads it through `get_Key` and
        // `get_Value`, which cannot tell the difference.
        for name in ["IDictionary", "IDictionaryEnumerator"] {
            self.add_native_type("System.Collections", name, TypeKind::Interface, None, synth());
        }
        self.add_native_type_with_fields_of_kind(
            "System.Collections",
            "DictionaryEntry",
            TypeKind::Class,
            Some(object),
            synth(),
            &["key", "value"],
            self.bcl,
        );
    }

    /// `Parallel`, for a build without the C# one of RustBCL.Types.
    pub fn register_parallel_type(&mut self) {
        let object = self.core.object;
        self.add_native_type("System.Threading.Tasks", "Parallel", TypeKind::Class, Some(object), Token::new(TableId::TypeDef, 0x00E9_0001));
    }

    /// `Lazy<T>` and `AssemblyName`, for a build without the C# ones of
    /// RustBCL.Core. The first holds the factory, the value, and whether it has
    /// run; the other an assembly, or only the text it was made from.
    pub fn register_plain_types(&mut self) {
        let (object, bcl) = (self.core.object, self.bcl);
        let token = |n: u32| Token::new(TableId::TypeDef, 0x00E9_0002 + n);
        let lazy = self.add_native_type_with_fields_of_kind("System", "Lazy`1", TypeKind::Class, Some(object), token(0), &["factory", "value", "created"], bcl);
        self.registry.ty_mut(lazy).generic_param_count = 1;
        self.add_native_type_with_fields_of_kind("System.Reflection", "AssemblyName", TypeKind::Class, Some(object), token(1), &["_assembly", "_name"], bcl);
        // One 64-bit slot, like `DateTime`: the instant as UTC ticks, plus a
        // bit saying whether it reads in the host's offset. RustBCL has the rest.
        let value_type = self.core.value_type;
        let offset = self.add_native_type("System", "DateTimeOffset", TypeKind::ValueType, Some(value_type), token(2));
        for (n, name) in ["MinValue", "MaxValue", "UnixEpoch"].iter().enumerate() {
            self.add_native_static_field(offset, name, token(3 + n as u32));
        }
    }

    /// `System.Text.RegularExpressions`: the types RustBCL's regex bindings
    /// return. Their state lives in fixed slots the bindings own, so only the
    /// field count matters here.
    pub fn register_regex_types(&mut self) {
        const NS: &str = "System.Text.RegularExpressions";
        if self.registry.find_type_by_name("System.Text.RegularExpressions.Regex").is_some() {
            return;
        }
        let mut next_token = 0x00E8_0000u32;
        let mut synth = move || {
            next_token += 1;
            Token::new(TableId::TypeDef, next_token)
        };
        let object = self.core.object;
        let enum_type = self.core.enum_type;
        let multicast = self.core.multicast_delegate;
        let bcl = self.bcl;
        let options = self.add_native_type(NS, "RegexOptions", TypeKind::Enum, Some(enum_type), synth());
        self.registry.ty_mut(options).underlying = Some(Primitive::Int32);
        let regex = self.add_native_type_with_fields_of_kind(NS, "Regex", TypeKind::Class, Some(object), synth(), REGEX_FIELDS, bcl);
        self.add_native_static_field(regex, "InfiniteMatchTimeout", synth());
        let capture = self.add_native_type(NS, "Capture", TypeKind::Class, Some(object), synth());
        let group = self.add_native_type(NS, "Group", TypeKind::Class, Some(capture), synth());
        self.add_native_type(NS, "Match", TypeKind::Class, Some(group), synth());
        self.add_native_type(NS, "GroupCollection", TypeKind::Class, Some(object), synth());
        self.add_native_type(NS, "MatchCollection", TypeKind::Class, Some(object), synth());
        self.add_native_type(NS, "MatchEvaluator", TypeKind::Delegate, Some(multicast), synth());
    }

    /// Whether a type is the framework's own (native or RustBCL), as opposed to
    /// one a loaded program declared.
    pub fn is_framework_type(&self, type_id: TypeId) -> bool {
        self.registry.ty(type_id).assembly == self.bcl
    }

    /// The same, those written in C# included.
    fn is_own_type(&self, type_id: TypeId) -> bool {
        let assembly = self.registry.ty(type_id).assembly;
        assembly == self.bcl || self.own_assemblies.contains(&assembly)
    }

    /// Builds — or returns — the runtime type for one closed construction.
    ///
    /// The construction shares the definition's methods, so a call still lands
    /// on the one shared body and every native binding key is unchanged. What
    /// it does not share is identity, type arguments, or static storage.
    ///
    /// Static fields are cloned with fresh slots, which is the whole of
    /// "a static field per instantiation": `Counter<int>.Count` and
    /// `Counter<string>.Count` end up in different slots of the same table.
    ///
    /// Public because `Type.MakeGenericType` needs exactly this and nothing
    /// else: a construction named at run time is the same object as one named
    /// by a `TypeSpec` at load time, cache included, so `MakeGenericType` and
    /// `typeof` agree by reference.
    pub fn construct_generic(&mut self, open: TypeId, args: &[TypeId]) -> TypeId {
        if let Some(existing) = self.existing_construction(open, args) {
            return existing;
        }
        self.grow(Growth::Construct { open, args: args.to_vec() })
    }

    pub(crate) fn existing_construction(&self, open: TypeId, args: &[TypeId]) -> Option<TypeId> {
        self.generic_constructions
            .get(&open)
            .and_then(|list| list.iter().find(|(a, _)| a.as_slice() == args).map(|(_, id)| *id))
    }

    /// `method` with its method type arguments filled in, made once.
    pub fn instantiate_method(&mut self, method: MethodId, args: &[TypeId]) -> MethodId {
        if let Some(known) = self.existing_instantiation(method, args) {
            return known;
        }
        MethodId(self.grow(Growth::Instantiate { method, args: args.to_vec() }).index() as u32)
    }

    /// The definition an interface method's instantiation was made from; any
    /// other method is its own.
    fn open_method(&self, method: MethodId) -> MethodId {
        self.interface_method_opens.get(&method).copied().unwrap_or(method)
    }

    /// The generic method `method` is an instantiation of; any other is its own.
    pub fn definition_of(&self, method: MethodId) -> MethodId {
        let info = self.registry.method(method);
        if info.generic_args.is_empty() {
            return method;
        }
        let of = |(open, made): (&MethodId, &Vec<(Vec<TypeId>, MethodId)>)| made.iter().any(|(_, id)| *id == method).then_some(*open);
        // One a `MethodSpec` was bound to has the definition's token.
        let defined = || self.assembly_opt(info.assembly)?.method_by_row.get(&info.token.row()).copied().filter(|_| info.token.table() == Some(TableId::MethodDef));
        self.native_opens
            .get(&method)
            .or_else(|| self.interface_method_opens.get(&method))
            .copied()
            .or_else(|| self.method_instantiations.iter().find_map(of))
            .or_else(defined)
            .unwrap_or(method)
    }

    /// The type arguments a generic method was instantiated with, a framework
    /// generic's own among them.
    pub fn instantiation_arguments(&self, method: MethodId) -> Vec<TypeId> {
        self.native_arguments.get(&method).unwrap_or(&self.registry.method(method).generic_args).clone()
    }

    fn existing_instantiation(&self, method: MethodId, args: &[TypeId]) -> Option<MethodId> {
        self.method_instantiations
            .get(&method)
            .and_then(|list| list.iter().find(|(a, _)| a.as_slice() == args).map(|(_, id)| *id))
    }

    /// Applies one growth event, logging it if the registry grew.
    ///
    /// Returns the id the event produced; a method id travels as a `TypeId`
    /// holding the same index and is unwrapped by the caller.
    fn grow(&mut self, event: Growth) -> TypeId {
        if self.applying {
            return self.apply(&event);
        }
        #[cfg(feature = "threads")]
        {
            let log = self.growth.clone();
            let mut events = log.events.lock().expect("the growth log is poisoned");
            self.replay(&events);
            let before = self.registry_size();
            let out = self.apply(&event);
            // A dynamic method's body goes into the method declared for it.
            if self.registry_size() != before || matches!(event, Growth::Dynamic(_)) {
                events.push(event);
                self.applied = events.len();
                log.published.store(events.len(), core::sync::atomic::Ordering::Release);
            }
            out
        }
        #[cfg(not(feature = "threads"))]
        {
            self.apply(&event)
        }
    }

    /// Applies the events other threads logged that this copy has not.
    #[cfg(feature = "threads")]
    fn replay(&mut self, events: &[Growth]) {
        while self.applied < events.len() {
            let event = events[self.applied].clone();
            self.apply(&event);
            self.applied += 1;
        }
    }

    /// Brings this copy up to date with growth on other threads.
    ///
    /// One atomic load when nothing has grown, which is nearly always.
    pub fn catch_up(&mut self) {
        #[cfg(feature = "threads")]
        if self.growth.published.load(core::sync::atomic::Ordering::Acquire) != self.applied {
            let log = self.growth.clone();
            let events = log.events.lock().expect("the growth log is poisoned");
            self.replay(&events);
        }
    }

    /// Methods added by applying logged growth. See `Interpreter::diverged`.
    pub fn logged_method_count(&self) -> usize {
        self.logged_methods
    }

    #[cfg(feature = "threads")]
    fn registry_size(&self) -> (usize, usize, usize) {
        (self.registry.type_count(), self.registry.method_count(), self.registry.field_count())
    }

    fn apply(&mut self, event: &Growth) -> TypeId {
        let outer = core::mem::replace(&mut self.applying, true);
        let methods = self.registry.method_count();
        let out = self.apply_inner(event);
        self.applying = outer;
        if !outer {
            self.logged_methods += self.registry.method_count() - methods;
        }
        out
    }

    fn apply_inner(&mut self, event: &Growth) -> TypeId {
        let out = match event {
            Growth::Construct { open, args } => self.construct_generic_now(*open, args),
            Growth::ArrayOf(element) => self.array_type_now(*element),
            Growth::ByRefTo(element) => self.by_ref_type_now(*element),
            Growth::GridOf(element, rank) => self.grid_type_now(*element, *rank),
            Growth::TypeParameter(open, n) => self.type_parameter_now(*open, *n),
            Growth::MethodParameter(method, n) => self.method_parameter_now(*method, *n),
            Growth::Intern { type_id, name, signature, qualified_name, from } => {
                let id = self.intern_internal_call_now(*type_id, name, signature.clone(), qualified_name.clone(), *from);
                TypeId(id.index() as u32)
            }
            Growth::Instantiate { method, args } => {
                let id = self.instantiate_method_now(*method, args);
                TypeId(id.index() as u32)
            }
            Growth::Dynamic(spec) => {
                let id = self.define_dynamic_now(spec);
                TypeId(id.index() as u32)
            }
            Growth::DynamicType(spec) => self.define_dynamic_type_now(spec),
            Growth::Enum { type_id, members } => {
                if self.registry.ty(*type_id).static_fields.is_empty() {
                    let wide = matches!(self.zero_for(&TypeSig::ValueType(self.registry.ty(*type_id).token)), Value::I64(_));
                    for (name, value) in members.iter() {
                        let constant = if wide { Value::I64(*value) } else { Value::I32(*value as i32) };
                        let field = self.registry.add_field(
                            FieldInfo {
                                id: FieldId::INVALID,
                                name: name.clone(),
                                declaring_type: *type_id,
                                token: Token::new(TableId::Field, 0),
                                signature: TypeSig::Object,
                                field_type: *type_id,
                                is_static: true,
                                is_literal: true,
                                flags: 0x8056,
                                slot: 0,
                                offset: None,
                                constant: Some(constant.clone()),
                            },
                            self.bcl,
                        );
                        self.registry.ty_mut(*type_id).static_fields.push(field);
                        self.ensure_static_slot(field);
                        self.init_static(field, constant);
                    }
                }
                *type_id
            }
            Growth::Members { type_id, members } => {
                self.describe_framework_type_now(*type_id, members);
                *type_id
            }
            Growth::Image { bytes, from_memory } => {
                let loaded = Image::from_bytes(bytes.as_ref().clone())
                    .map_err(|e| ExecutionError::exception(
                        crate::error::ClrExceptionKind::Managed("System.BadImageFormatException".into()),
                        alloc::format!("Bad IL format: not a .NET assembly ({e})"),
                    ))
                    .and_then(|image| self.load_image_as(image, *from_memory));
                self.loaded_now(loaded)
            }
            Growth::Named(name) => {
                let loaded = self.load_by_name_now(name);
                self.loaded_now(loaded)
            }
            Growth::Offer(n) => {
                let loaded = self.load_offer_now(*n);
                self.loaded_now(loaded)
            }
        };
        out
    }

    fn loaded_now(&mut self, loaded: ExecResult<AssemblyId>) -> TypeId {
        match loaded {
            Ok(id) => TypeId(id.0),
            Err(e) => {
                self.image_error = Some(e);
                TypeId::INVALID
            }
        }
    }

    fn instantiate_method_now(&mut self, method: MethodId, args: &[TypeId]) -> MethodId {
        if let Some(known) = self.existing_instantiation(method, args) {
            return known;
        }
        let mut clone = self.registry.method(method).clone();
        clone.generic_args = args.to_vec();
        let id = self.registry.add_method(clone);
        self.method_instantiations.entry(method).or_default().push((args.to_vec(), id));
        self.record_open(id, method);
        id
    }

    fn record_open(&mut self, instantiation: MethodId, open: MethodId) {
        let declaring = self.registry.method(open).declaring_type;
        if self.registry.ty(declaring).kind == TypeKind::Interface {
            self.interface_method_opens.insert(instantiation, open);
        } else if self.is_own_type(declaring) {
            self.native_opens.insert(instantiation, open);
        }
    }

    /// The C# that answers for a framework member no native does.
    ///
    /// `RustBCL.Members` has a static class for each framework type with such
    /// members, named after it (`System_Math`, `System_Collections_Generic_List_1`):
    /// a method of the same name and parameters, an instance method's receiver
    /// first, a constructor as `New` (which returns a struct, and is given an
    /// object). Type parameters are the method's own there, the declaring
    /// type's before the method's.
    pub fn stand_in(&mut self, method: MethodId) -> Option<MethodId> {
        let open = self.native_opens.get(&method).copied().unwrap_or(method);
        if let Some(known) = self.stand_ins.get(&open) {
            return *known;
        }
        let found = self.find_stand_in(open);
        self.stand_ins.insert(open, found);
        found
    }

    /// The C# for a static field a framework type does not have here,
    /// `bool.TrueString`: one of the same name in the class for that type.
    pub fn stand_in_field(&mut self, assembly: AssemblyId, token: Token) -> Option<FieldId> {
        if token.table() != Some(TableId::MemberRef) {
            return None;
        }
        if let Some(known) = self.stand_in_fields.get(&(assembly, token.row())) {
            return *known;
        }
        let named = self.assembly(assembly).unresolved_members.get(&token.row()).cloned();
        let found = named.and_then(|named| {
            let (owner, name) = named.rsplit_once("::")?;
            let owner = self.registry.find_type_by_name(owner).filter(|t| self.is_own_type(*t))?;
            let places = self.stand_ins_of(owner);
            let of = |t: &TypeId| self.registry.ty(*t).static_fields.iter().copied().find(|f| self.registry.field(*f).name == name);
            places.iter().find_map(of)
        });
        self.stand_in_fields.insert((assembly, token.row()), found);
        found
    }

    fn find_stand_in(&mut self, method: MethodId) -> Option<MethodId> {
        let info = self.registry.method(method);
        let (sig, from, name, declaring) = (info.signature.clone(), info.assembly, info.name.clone(), info.declaring_type);
        if !self.is_own_type(declaring) {
            return None;
        }
        let ty = self.registry.ty(declaring);
        let (open, closed) = (ty.generic_definition.unwrap_or(declaring), ty.generic_args.clone());
        if self.stand_ins_of(open).is_empty() {
            return None;
        }
        let own: Vec<TypeId> = (0..sig.generic_param_count).map(|n| self.method_parameter_of(MethodId::INVALID, n)).collect();
        // The signature may say `!0`, or what that is in this construction.
        let written = (0..self.registry.ty(open).generic_param_count).map(|n| self.type_parameter_of(open, n)).collect();
        for class in [written, closed] {
            let params: Option<Vec<TypeId>> = sig.params.iter().map(|p| self.reflect_type_sig_with(from, p, &class, &own)).collect();
            let returns = self.reflect_type_sig_with(from, &sig.return_type, &class, &own);
            let found = params.and_then(|params| self.stand_in_for(open, &name, sig.has_this, &params, returns, &class, &own));
            if found.is_some() || class.is_empty() {
                return found;
            }
        }
        None
    }

    /// The C# a framework type's class has for an interface's member. The type
    /// says it implements the interface and has no method of its own for it.
    pub fn stand_in_on(&mut self, receiver: TypeId, method: MethodId) -> Option<MethodId> {
        let info = self.registry.method(method);
        let (sig, from, name, interface) = (info.signature.clone(), info.assembly, info.name.clone(), info.declaring_type);
        if self.registry.ty(interface).kind != TypeKind::Interface || !self.is_own_type(receiver) {
            return None;
        }
        let args = self.registry.ty(interface).generic_args.clone();
        let params: Vec<TypeId> = sig.params.iter().map(|p| self.reflect_type_sig_with(from, p, &args, &[])).collect::<Option<_>>()?;
        let mut at = Some(receiver);
        while let Some(ty) = at {
            let (open, class) = (self.registry.ty(ty).generic_definition.unwrap_or(ty), self.registry.ty(ty).generic_args.clone());
            let found = self.stand_in_for(open, &name, true, &params, None, &class, &[]);
            if found.is_some() {
                return found;
            }
            at = self.registry.ty(ty).base;
        }
        // `T.GetByteCount()` of a number.
        let info = self.registry.ty(receiver);
        let interface = self.registry.ty(interface).name.clone();
        if !crate::types::has_number_interface(&info.namespace, &info.name, &interface) {
            return None;
        }
        let general = self.type_or_offer("RustBCL.Further.AnyNumber").ok().flatten()?;
        let found = self.stand_in_among(&[general], &name, true, false, &params, None, &[receiver], &[])?;
        Some(self.instantiate_method(found, &[receiver]))
    }

    /// The C# a framework type has for `ToString()`, `GetHashCode()` or
    /// `Equals(object)`, whose native is that of `Object`.
    pub fn own_override(&mut self, receiver: TypeId, name: &'static str) -> Option<MethodId> {
        if let Some(known) = self.own_overrides.get(&(receiver, name)) {
            return *known;
        }
        let params = if name == "Equals" { vec![self.core.object] } else { Vec::new() };
        let mut found = None;
        let mut at = Some(receiver);
        while let (None, Some(ty)) = (found, at) {
            let info = self.registry.ty(ty);
            if ty == self.core.object || ty == self.core.value_type || info.primitive.is_some() || info.kind == TypeKind::Enum {
                break;
            }
            let (open, class, base) = (info.generic_definition.unwrap_or(ty), info.generic_args.clone(), info.base);
            if self.is_own_type(ty) {
                found = self.stand_in_for(open, name, true, &params, None, &class, &[]);
            }
            at = base;
        }
        self.own_overrides.insert((receiver, name), found);
        found
    }

    /// The classes with C# for the members of a framework type.
    fn stand_ins_of(&mut self, open: TypeId) -> Vec<TypeId> {
        let names = crate::naming::stand_in_types(&self.registry.ty(open).full_name());
        names.iter().filter_map(|name| self.type_or_offer(name).ok().flatten()).collect()
    }

    /// [`Self::stand_in`] for a member that is only described: its parameter
    /// types, in terms of these type arguments.
    #[allow(clippy::too_many_arguments)]
    pub fn stand_in_for(&mut self, open: TypeId, name: &str, instance: bool, params: &[TypeId], returns: Option<TypeId>, class: &[TypeId], own: &[TypeId]) -> Option<MethodId> {
        let places = self.stand_ins_of(open);
        // A string is made by its constructor, too: its length is the text's.
        let made = self.registry.ty(open).kind.is_value_like() || open == self.core.string;
        self.stand_in_among(&places, name, instance, made, params, returns, class, own)
    }

    #[allow(clippy::too_many_arguments)]
    fn stand_in_among(&mut self, places: &[TypeId], name: &str, instance: bool, value: bool, params: &[TypeId], returns: Option<TypeId>, class: &[TypeId], own: &[TypeId]) -> Option<MethodId> {
        let constructs = name == ".ctor";
        let name = if constructs { "New" } else { name };
        // The constructor of a struct or a string returns it; an object is
        // there already.
        let receiver = (instance && !(constructs && value)) as usize;
        let args = [class, own].concat();
        // Two conversions can differ in what they return and nothing else,
        // which C# only lets operators do: `op_Explicit_Half` is one, too.
        let converts = matches!(name, "op_Explicit" | "op_Implicit" | "op_CheckedExplicit");
        let called = |own: &str| own == name || converts && own.strip_prefix(name).is_some_and(|to| to.starts_with('_'));
        let candidates: Vec<MethodId> = places.iter().flat_map(|place| self.registry.ty(*place).methods.clone()).collect();
        for candidate in candidates {
            let info = self.registry.method(candidate);
            if !called(&info.name) || info.signature.params.len() != params.len() + receiver || info.signature.generic_param_count as usize != args.len() {
                continue;
            }
            let (sig, at) = (info.signature.clone(), info.assembly);
            if converts && self.reflect_type_sig_with(at, &sig.return_type, &[], &args) != returns {
                continue;
            }
            if sig.params[receiver..].iter().zip(params).all(|(ours, theirs)| self.reflect_type_sig_with(at, ours, &[], &args) == Some(*theirs)) {
                return Some(candidate);
            }
        }
        None
    }

    fn construct_generic_now(&mut self, open: TypeId, args: &[TypeId]) -> TypeId {
        if let Some(existing) = self.existing_construction(open, args) {
            return existing;
        }

        let mut constructed = self.registry.ty(open).clone();
        constructed.generic_args = args.to_vec();
        constructed.generic_definition = Some(open);

        // Fresh static slots. Instance fields are shared: their layout depends
        // on the definition, not on the arguments, because every argument is
        // stored as a `Value` that carries its own shape.
        // Static storage is indexed by `FieldId`, not by the `slot` an
        // instance field carries — so a fresh field id *is* a fresh static
        // slot, and the table only has to be grown to reach it. Setting `slot`
        // here instead was the first attempt, and it put the value at one index
        // while every read looked at another.
        let open_statics = self.registry.ty(open).static_fields.clone();
        let mut statics: Vec<FieldId> = Vec::with_capacity(open_statics.len());
        for field in open_statics {
            let info = self.registry.field(field).clone();
            let zero = self.zero_for(&info.signature);
            let cloned = self.registry.add_constructed_field(info);
            self.ensure_static_slot(cloned);
            if !matches!(zero, Value::Null) {
                self.init_static(cloned, zero);
            }
            if let Some(default) = self.thread_static_defaults.get(&(field.index() as u32)).cloned() {
                self.thread_static_defaults.insert(cloned.index() as u32, default);
            }
            statics.push(cloned);
        }
        constructed.static_fields = statics;
        // A construction has its own class constructor state: `Counter<int>`
        // and `Counter<string>` each run the `.cctor` once.
        constructed.cctor_state = CctorState::NotRun;

        let id = self.registry.add_constructed_type(constructed);
        self.generic_constructions.entry(open).or_default().push((args.to_vec(), id));
        // Once it can be found: `A<T> : B<A<T>>` names itself in its base.
        if let Some(base) = self.closed_base(open, args) {
            self.registry.ty_mut(id).base = Some(base);
        }
        id
    }

    /// A signature over type parameters, with everything else resolved, so it
    /// can be closed later without the assembly it was read from.
    fn open_type(&mut self, assembly: &LoadedAssembly, sig: &TypeSig) -> Option<OpenType> {
        if !mentions_generic_parameter(sig) {
            return self.argument_type_sig(assembly, sig).map(OpenType::Fixed);
        }
        Some(match sig.unwrap_modifiers() {
            TypeSig::Var(index) => OpenType::Parameter(*index),
            TypeSig::SzArray(element) => OpenType::Array(Box::new(self.open_type(assembly, element)?)),
            TypeSig::GenericInst { definition, args, .. } => {
                let open = self.resolve_type_token(assembly, *definition)?;
                let open = self.registry.ty(open).generic_definition.unwrap_or(open);
                let mut shapes = Vec::with_capacity(args.len());
                for a in args {
                    shapes.push(self.open_type(assembly, a)?);
                }
                OpenType::Generic(open, shapes)
            }
            _ => return None,
        })
    }

    /// The base of `open<args>`, when it depends on `args`.
    fn closed_base(&mut self, open: TypeId, args: &[TypeId]) -> Option<TypeId> {
        let shape = self.open_bases.get(&open)?.clone();
        let base = self.close_type(&shape, args)?;
        Some(self.execution_type(base))
    }

    /// Runs inside a growth event as well, so it must not start one of its own.
    fn close_type(&mut self, shape: &OpenType, args: &[TypeId]) -> Option<TypeId> {
        match shape {
            OpenType::Fixed(ty) => Some(*ty),
            OpenType::Parameter(index) => args.get(*index as usize).copied(),
            OpenType::Array(element) => {
                let element = self.close_type(element, args)?;
                Some(self.array_type_now(element))
            }
            OpenType::Generic(open, shapes) => {
                let mut closed = Vec::with_capacity(shapes.len());
                for s in shapes {
                    closed.push(self.close_type(s, args)?);
                }
                Some(self.construct_generic_now(*open, &closed))
            }
        }
    }

    /// `T[]` as a type reflection can name: `System.Array` with an element type.
    ///
    /// Executing code never needs it, since an array on the heap records its
    /// element type, so signatures erase arrays to `System.Array`. A serializer
    /// does: it reads `PropertyType` to learn what to build. It is not
    /// registered by name, so it shadows nothing.
    pub fn array_type_of(&mut self, element: TypeId) -> TypeId {
        if let Some(existing) = self.array_types.get(&element) {
            return *existing;
        }
        self.grow(Growth::ArrayOf(element))
    }

    /// `T&`: the type of a `ref` parameter as reflection names it.
    pub fn by_ref_type_of(&mut self, element: TypeId) -> TypeId {
        match self.by_ref_types.get(&element) {
            Some(existing) => *existing,
            None => self.grow(Growth::ByRefTo(element)),
        }
    }

    fn by_ref_type_now(&mut self, element: TypeId) -> TypeId {
        if let Some(existing) = self.by_ref_types.get(&element) {
            return *existing;
        }
        let e = self.registry.ty(element);
        let (name, namespace) = (format!("{}&", e.name), e.namespace.clone());
        let id = self.name_only_type(name, namespace, TypeKind::Pointer, Token(0));
        self.registry.ty_mut(id).element_type = Some(element);
        self.by_ref_types.insert(element, id);
        id
    }

    /// The `n`th type parameter of an open definition.
    pub fn type_parameter_of(&mut self, open: TypeId, n: u32) -> TypeId {
        match self.type_parameters.get(&(open, n)) {
            Some(existing) => *existing,
            None => self.grow(Growth::TypeParameter(open, n)),
        }
    }

    fn type_parameter_now(&mut self, open: TypeId, n: u32) -> TypeId {
        if let Some(existing) = self.type_parameters.get(&(open, n)) {
            return *existing;
        }
        let ty = self.registry.ty(open);
        let (count, namespace) = (ty.generic_param_count, ty.namespace.clone());
        let named = self.assembly(ty.assembly).generic_param_names.get(&ty.token.raw()).and_then(|names| names.get(n as usize)).cloned();
        let name = named.unwrap_or_else(|| framework_parameter_name(&ty.name, count, n));
        let id = self.name_only_type(name, namespace, TypeKind::Class, Token::new(TableId::GenericParam, n + 1));
        self.type_parameters.insert((open, n), id);
        self.parameter_owners.insert(id, ParameterOwner::Type(open));
        id
    }

    /// The `n`th type parameter of a generic method's definition.
    pub fn method_parameter_of(&mut self, method: MethodId, n: u32) -> TypeId {
        match self.method_parameters.get(&(method, n)) {
            Some(existing) => *existing,
            None => self.grow(Growth::MethodParameter(method, n)),
        }
    }

    fn method_parameter_now(&mut self, method: MethodId, n: u32) -> TypeId {
        if let Some(existing) = self.method_parameters.get(&(method, n)) {
            return *existing;
        }
        if method == MethodId::INVALID {
            // Stands for the parameter of a method about to be described, and is
            // `Type.MakeGenericMethodParameter(n)`.
            let id = self.name_only_type(format!("!!{n}"), String::new(), TypeKind::Class, Token::new(TableId::GenericParam, n + 1));
            self.method_parameters.insert((method, n), id);
            self.parameter_owners.insert(id, ParameterOwner::Method(method));
            return id;
        }
        let info = self.registry.method(method);
        let (count, namespace) = (info.signature.generic_param_count, self.registry.ty(info.declaring_type).namespace.clone());
        let named = self.assembly(info.assembly).generic_param_names.get(&info.token.raw()).and_then(|names| names.get(n as usize)).cloned();
        let name = named.unwrap_or_else(|| if count == 1 { "T".into() } else { format!("T{}", n + 1) });
        let id = self.name_only_type(name, namespace, TypeKind::Class, Token::new(TableId::GenericParam, n + 1));
        self.method_parameters.insert((method, n), id);
        self.parameter_owners.insert(id, ParameterOwner::Method(method));
        id
    }

    /// What declares a type parameter; none for any other type.
    pub fn parameter_owner(&self, ty: TypeId) -> Option<ParameterOwner> {
        self.parameter_owners.get(&ty).copied()
    }

    /// Where a type parameter is written: its declarer's assembly and token, and
    /// its place there.
    fn parameter_place(&self, ty: TypeId) -> Option<(AssemblyId, u32, u32)> {
        let place = self.registry.ty(ty).token.row().checked_sub(1)?;
        let (assembly, token) = match self.parameter_owner(ty)? {
            ParameterOwner::Method(MethodId::INVALID) => return None,
            ParameterOwner::Type(t) => (self.registry.ty(t).assembly, self.registry.ty(t).token),
            ParameterOwner::Method(m) => (self.registry.method(m).assembly, self.registry.method(m).token),
        };
        Some((assembly, token.raw(), place))
    }

    /// `GenericParamAttributes`: variance, `class`, `struct`, `new()`.
    pub fn parameter_flags(&self, ty: TypeId) -> u16 {
        let Some((assembly, token, place)) = self.parameter_place(ty) else { return 0 };
        if let (true, Some(ParameterOwner::Type(owner))) = (assembly == self.bcl, self.parameter_owner(ty)) {
            return framework_parameter_flags(&self.registry.ty(owner).name, self.registry.ty(owner).generic_param_count, place);
        }
        self.assembly(assembly).generic_param_flags.get(&(token, place)).copied().unwrap_or(0)
    }

    /// `target.IsAssignableFrom(source)`, as the two types say it themselves:
    /// a `List<int>` is no `IList<long>`, and a `string[]` is an
    /// `IEnumerable<object>`. A cast asks an object instead, which may not know
    /// all its type arguments.
    pub fn reflect_assignable(&mut self, target: TypeId, source: TypeId) -> bool {
        if source == target {
            return true;
        }
        if let Some(known) = self.assignable.get(&(target, source)) {
            return *known;
        }
        let answer = self.assignable_now(target, source);
        self.assignable.insert((target, source), answer);
        answer
    }

    fn assignable_now(&mut self, target: TypeId, source: TypeId) -> bool {
        let (t, s) = (self.registry.ty(target), self.registry.ty(source));
        if target == self.core.object {
            return s.kind != TypeKind::Pointer && source != self.core.void;
        }
        if t.is_named("System", "Nullable`1") && t.generic_args.len() == 1 {
            return t.generic_args[0] == source;
        }
        if let (TypeKind::SzArray, Some(wanted)) = (t.kind, t.element_type) {
            return match (s.kind, s.element_type) {
                (TypeKind::SzArray, Some(element)) if self.is_reference(wanted) && self.is_reference(element) => self.reflect_assignable(wanted, element),
                (TypeKind::SzArray, Some(element)) => self.is_element_compatible(element, wanted) && self.is_reference(wanted) == self.is_reference(element),
                _ => false,
            };
        }
        // `typeof(List<>)` is no list of anything.
        if t.generic_param_count > 0 && t.generic_args.is_empty() {
            return false;
        }
        // A type parameter is what it is constrained to.
        if self.parameter_owner(source).is_some() && self.parameter_constraints(source).into_iter().any(|c| self.reflect_assignable(target, c)) {
            return true;
        }
        let t = self.registry.ty(target);
        let kind = t.kind;
        let constructed = t.generic_definition.filter(|_| !t.generic_args.is_empty());
        if let (Some(definition), TypeKind::Interface | TypeKind::Delegate) = (constructed, kind) {
            let mut all = self.reflect_interfaces(source);
            all.push(source);
            all.retain(|c| self.registry.ty(*c).generic_definition == Some(definition) && !self.registry.ty(*c).generic_args.is_empty());
            // An object of a framework class may not know its own arguments.
            if !all.is_empty() {
                // To the lists, an array of a class is one of its bases too.
                let lists = matches!(self.registry.ty(definition).name.as_str(), "IList`1" | "ICollection`1") && self.registry.ty(source).kind == TypeKind::SzArray;
                return all.into_iter().any(|c| {
                    self.varies(definition, target, c) || lists && {
                        let (want, give) = (self.registry.ty(target).generic_args[0], self.registry.ty(c).generic_args[0]);
                        self.is_reference(want) && self.is_reference(give) && self.reflect_assignable(want, give)
                    }
                });
            }
        }
        // A `Names` is a `List<string>` and no `List<int>`.
        if let (Some(definition), TypeKind::Class) = (constructed, kind) {
            let mut next = Some(source);
            while let Some(c) = next {
                let have = self.registry.ty(c);
                if have.generic_definition == Some(definition) && !have.generic_args.is_empty() {
                    let (have, want) = (&have.generic_args, &self.registry.ty(target).generic_args);
                    return have.len() == want.len() && have.iter().zip(want).all(|(&h, &w)| self.registry.same_type(h, w));
                }
                next = self.exact_base(c);
            }
        }
        let registry = &self.registry;
        registry.is_assignable_to(source, target) || registry.base_chain(source).any(|b| b == target || registry.ty(b).interfaces.contains(&target))
    }

    fn is_reference(&self, ty: TypeId) -> bool {
        !self.registry.ty(ty).is_struct_or_primitive()
    }

    /// Whether one construction of a definition converts to another: the same
    /// arguments, or ones its variance allows.
    fn varies(&mut self, definition: TypeId, target: TypeId, source: TypeId) -> bool {
        let wanted = self.registry.ty(target).generic_args.clone();
        let given = self.registry.ty(source).generic_args.clone();
        wanted.len() == given.len()
            && wanted.into_iter().zip(given).enumerate().all(|(n, (want, give))| {
                if self.registry.same_type(want, give) {
                    return true;
                }
                if !self.is_reference(want) || !self.is_reference(give) {
                    return false;
                }
                let parameter = self.type_parameter_of(definition, n as u32);
                match self.parameter_flags(parameter) & 3 {
                    1 => self.reflect_assignable(want, give),
                    2 => self.reflect_assignable(give, want),
                    _ => false,
                }
            })
    }

    /// The types a type parameter must derive from or implement.
    pub fn parameter_constraints(&mut self, ty: TypeId) -> Vec<TypeId> {
        let Some((assembly, token, place)) = self.parameter_place(ty) else { return Vec::new() };
        let assembly = &self.assemblies[assembly.index()];
        let tokens = assembly.generic_param_constraints.get(&(token, place)).cloned().unwrap_or_default();
        tokens.into_iter().filter_map(|t| self.resolve_type_token(assembly, t)).collect()
    }

    /// A type with no members, that nothing finds by its name.
    fn name_only_type(&mut self, name: String, namespace: String, kind: TypeKind, token: Token) -> TypeId {
        let mut ty = self.registry.ty(self.core.object).clone();
        ty.name = name;
        ty.namespace = namespace;
        ty.kind = kind;
        ty.token = token;
        ty.base = if kind == TypeKind::Pointer { None } else { Some(self.core.object) };
        ty.static_fields = Vec::new();
        self.registry.add_constructed_type(ty)
    }

    /// The type of a vector of `element`s, whose own element type is the one an
    /// array of them records on the heap.
    fn vector_type(&mut self, assembly: &LoadedAssembly, element: &TypeSig) -> Option<TypeId> {
        let element = match element.unwrap_modifiers() {
            TypeSig::SzArray(inner) => self.vector_type(assembly, inner)?,
            other => {
                let named = self.argument_type_sig(assembly, other)?;
                self.execution_type(named)
            }
        };
        Some(self.array_type_of(element))
    }

    /// The vector a `TypeSpec` names, if it names a closed one. Everything else
    /// that asks for the type of such a token is told `System.Array`.
    pub fn vector_spec(&self, assembly: AssemblyId, token: Token) -> Option<TypeId> {
        if token.table() != Some(TableId::TypeSpec) {
            return None;
        }
        self.assembly(assembly).vector_specs.get(&token.row()).copied()
    }

    /// The element type and rank of the closed `T[,]` a `TypeSpec` names, if it
    /// names one.
    pub fn grid_spec(&self, assembly: AssemblyId, token: Token) -> Option<(TypeId, u32)> {
        if token.table() != Some(TableId::TypeSpec) {
            return None;
        }
        let assembly = self.assembly(assembly);
        match assembly.type_specs.get(&token.row())?.unwrap_modifiers() {
            TypeSig::Array { element, rank, .. } if !mentions_generic_parameter(element) => {
                Some((self.resolve_type_sig(assembly, element)?, *rank))
            }
            _ => None,
        }
    }

    /// Whether an array of `element`s is a vector of `wanted`s: the same type,
    /// for references one assignable to it (array covariance), and for integers
    /// and enums the same size -- a `uint[]` is an `int[]` to the CLR, whatever
    /// C# says (ECMA-335 I.8.7.1).
    pub fn is_element_compatible(&self, element: TypeId, wanted: TypeId) -> bool {
        if element == wanted {
            return true;
        }
        let (e, w) = (self.registry.ty(element), self.registry.ty(wanted));
        if e.kind.is_value_like() != w.kind.is_value_like() {
            return false;
        }
        if e.kind.is_value_like() {
            let reduced = |id: TypeId, t: &RuntimeType| {
                let stored = self.enum_storage(id).or(t.primitive);
                stored.map(|p| match p {
                    Primitive::SByte => Primitive::Byte,
                    Primitive::Int16 => Primitive::UInt16,
                    Primitive::Int32 => Primitive::UInt32,
                    Primitive::Int64 => Primitive::UInt64,
                    Primitive::IntPtr => Primitive::UIntPtr,
                    other => other,
                })
            };
            return reduced(element, e).is_some_and(|p| reduced(wanted, w) == Some(p));
        }
        match (e.element_type, w.element_type) {
            (Some(inner), Some(of)) if e.kind == TypeKind::SzArray && w.kind == TypeKind::SzArray => {
                self.is_element_compatible(inner, of)
            }
            _ => self.registry.is_assignable_to(element, wanted),
        }
    }

    /// `T[,]`, for reflection: an array of more dimensions than one is only a
    /// `System.Array` to everything that runs.
    pub fn grid_type_of(&mut self, element: TypeId, rank: u32) -> TypeId {
        match self.grid_types.get(&(element, rank)) {
            Some(existing) => *existing,
            None => self.grow(Growth::GridOf(element, rank)),
        }
    }

    fn grid_type_now(&mut self, element: TypeId, rank: u32) -> TypeId {
        if let Some(existing) = self.grid_types.get(&(element, rank)) {
            return *existing;
        }
        let array = self.core.array;
        let e = self.registry.ty(element);
        let (name, namespace) = (format!("{}[{}]", e.name, ",".repeat(rank.saturating_sub(1) as usize)), e.namespace.clone());
        let mut ty = self.registry.ty(array).clone();
        ty.name = name;
        ty.namespace = namespace;
        ty.kind = TypeKind::Array;
        ty.element_type = Some(element);
        ty.base = Some(array);
        ty.static_fields = Vec::new();
        let id = self.registry.add_constructed_type(ty);
        self.grid_types.insert((element, rank), id);
        id
    }

    fn array_type_now(&mut self, element: TypeId) -> TypeId {
        if let Some(existing) = self.array_types.get(&element) {
            return *existing;
        }
        let array = self.core.array;
        let (name, namespace) = {
            let e = self.registry.ty(element);
            (format!("{}[]", e.name), e.namespace.clone())
        };
        let mut ty = self.registry.ty(array).clone();
        ty.name = name;
        ty.namespace = namespace;
        ty.kind = TypeKind::SzArray;
        ty.element_type = Some(element);
        ty.base = Some(array);
        ty.static_fields = Vec::new();
        let id = self.registry.add_constructed_type(ty);
        self.array_types.insert(element, id);
        id
    }

    /// A signature's type as reflection reports it.
    ///
    /// `resolve_type_sig` erases framework generics and arrays, because that is
    /// all execution needs. `PropertyType`, `FieldType` and friends answer with
    /// the full type instead: `List<Item>` as a construction whose
    /// `GetGenericArguments()` is `[Item]`, and `int[]` with an element type.
    /// Neither changes how an instance is allocated; see `Activator`.
    pub fn reflect_type_sig(&mut self, assembly: AssemblyId, sig: &TypeSig) -> Option<TypeId> {
        self.reflect_type_sig_in(assembly, sig, &[])
    }

    /// [`Self::reflect_type_sig`] where the declaring type's parameters are
    /// known: the `Items` of a `Page<Order>` is a `List<Order>`.
    pub fn reflect_type_sig_in(&mut self, assembly: AssemblyId, sig: &TypeSig, class_args: &[TypeId]) -> Option<TypeId> {
        self.reflect_type_sig_with(assembly, sig, class_args, &[])
    }

    /// And where a generic method's own are.
    pub fn reflect_type_sig_with(&mut self, assembly: AssemblyId, sig: &TypeSig, class_args: &[TypeId], method_args: &[TypeId]) -> Option<TypeId> {
        match sig.unwrap_modifiers() {
            TypeSig::Var(n) if (*n as usize) < class_args.len() => Some(class_args[*n as usize]),
            TypeSig::MVar(n) if (*n as usize) < method_args.len() => Some(method_args[*n as usize]),
            TypeSig::GenericInst { definition, args, .. } => {
                let open = self.resolve_type_token(self.assembly(assembly), *definition)?;
                let open = self.registry.ty(open).generic_definition.unwrap_or(open);
                let args = args.clone();
                let mut resolved = Vec::with_capacity(args.len());
                for a in &args {
                    resolved.push(self.reflect_type_sig_with(assembly, a, class_args, method_args)?);
                }
                Some(self.construct_generic(open, &resolved))
            }
            TypeSig::SzArray(inner) => {
                let inner = (**inner).clone();
                let element = self.reflect_type_sig_with(assembly, &inner, class_args, method_args)?;
                Some(self.array_type_of(element))
            }
            TypeSig::ByRef(inner) => {
                let inner = (**inner).clone();
                let element = self.reflect_type_sig_with(assembly, &inner, class_args, method_args)?;
                Some(self.by_ref_type_of(element))
            }
            TypeSig::Array { element, rank, .. } => {
                let (element, rank) = ((**element).clone(), *rank);
                let element = self.reflect_type_sig_with(assembly, &element, class_args, method_args)?;
                Some(self.grid_type_of(element, rank))
            }
            other => {
                let other = other.clone();
                self.resolve_type_sig(self.assembly(assembly), &other)
            }
        }
    }

    /// The interfaces a type implements, its bases' and theirs included, with
    /// their type arguments.
    pub fn reflect_interfaces(&mut self, ty: TypeId) -> Vec<TypeId> {
        let mut found: Vec<TypeId> = Vec::new();
        let mut next = Some(ty);
        while let Some(t) = next {
            next = self.exact_base(t);
            self.collect_interfaces(t, &mut found);
            self.collect_builtin_interfaces(t, &mut found);
        }
        found
    }

    /// The base with its type arguments, which execution leaves out for a
    /// framework generic: `class Names : List<string>` derives from a `List<>`.
    pub fn exact_base(&mut self, ty: TypeId) -> Option<TypeId> {
        let args = self.registry.ty(ty).generic_args.clone();
        self.exact_base_of(ty, &args)
    }

    /// The same for a type with these arguments, its own parameters say.
    fn exact_base_of(&mut self, ty: TypeId, args: &[TypeId]) -> Option<TypeId> {
        let info = self.registry.ty(ty);
        let definition = self.registry.ty(info.generic_definition.unwrap_or(ty));
        let (assembly, row) = (definition.assembly, definition.token.row());
        let spec = self.assembly(assembly).base_specs.get(&row).copied();
        let sig = spec.and_then(|s| self.assembly(assembly).type_specs.get(&s).cloned());
        if let Some(base) = sig.and_then(|sig| self.reflect_type_sig_in(assembly, &sig, args)) {
            return Some(base);
        }
        // `ReadOnlyCollection<int>`, whose base here is a `List<>` of as much.
        let base = self.registry.ty(ty).base?;
        let of = self.registry.ty(base);
        if !args.is_empty() && self.registry.framework_generic(base) && of.generic_param_count as usize == args.len() {
            return Some(self.construct_generic(base, args));
        }
        Some(base)
    }

    /// The interfaces of a type this runtime implements natively, which its
    /// registry entry does not list: a serializer asks whether a type is an
    /// `ICollection<T>`, and of what.
    fn collect_builtin_interfaces(&mut self, ty: TypeId, found: &mut Vec<TypeId>) {
        let info = self.registry.ty(ty);
        let vector = info.kind == TypeKind::SzArray;
        if info.generic_args.is_empty() && !vector && self.is_own_type(ty) {
            self.collect_number_interfaces(ty, found);
        }
        let info = self.registry.ty(ty);
        if !vector && self.registry.ty(info.generic_definition.unwrap_or(ty)).assembly != self.bcl {
            return;
        }
        let args = if vector { info.element_type.into_iter().collect() } else { info.generic_args.clone() };
        let pair = self.registry.find_type_by_name("System.Collections.Generic.KeyValuePair`2");
        const NAMES: &[&str] = &[
            "System.IComparable", "System.IFormattable", "System.IConvertible", "System.ICloneable",
            "System.IComparable`1", "System.IEquatable`1", "System.ISpanFormattable", "System.IUtf8SpanFormattable",
            "System.Collections.Generic.IDictionary`2", "System.Collections.Generic.IReadOnlyDictionary`2",
            "System.Collections.Generic.ISet`1", "System.Collections.Generic.IReadOnlySet`1",
            "System.Collections.Generic.IList`1", "System.Collections.Generic.ICollection`1",
            "System.Collections.Generic.IReadOnlyList`1", "System.Collections.Generic.IReadOnlyCollection`1",
            "System.Collections.Generic.IEnumerable`1", "System.Collections.Generic.IEnumerator`1",
            "System.Collections.IEnumerator", "System.IDisposable",
            "System.Linq.IGrouping`2", "System.Linq.ILookup`2", "System.Linq.IOrderedEnumerable`1",
            "System.Collections.IDictionary", "System.Collections.IList", "System.Collections.ICollection", "System.Collections.IEnumerable",
            "System.Collections.Generic.IComparer`1", "System.Collections.Generic.IEqualityComparer`1",
            "System.Collections.IComparer", "System.Collections.IEqualityComparer",
            "System.Collections.IStructuralComparable", "System.Collections.IStructuralEquatable", "System.IAsyncResult",
            "System.Runtime.CompilerServices.INotifyCompletion", "System.Runtime.CompilerServices.ICriticalNotifyCompletion",
        ];
        for name in NAMES {
            let Some(interface) = self.registry.find_type_by_name(name) else { continue };
            if !self.registry.builtin_implements(ty, interface) {
                continue;
            }
            let mut own = if name.starts_with("System.I") {
                alloc::vec![ty]
            } else if ty == self.core.string {
                alloc::vec![self.primitive_type(Primitive::Char)]
            } else {
                args.clone()
            };
            // The elements of a group are of its second argument, and those of
            // a lookup are groups.
            if let ([_, element], true) = (&args[..], name.ends_with("IEnumerable`1")) {
                let definition = self.registry.ty(self.registry.ty(ty).generic_definition.unwrap_or(ty)).name.as_str();
                match (definition, self.registry.find_type_by_name("System.Linq.IGrouping`2")) {
                    ("Grouping`2" | "IGrouping`2", _) => own = alloc::vec![*element],
                    ("Lookup`2" | "ILookup`2", Some(group)) => own = alloc::vec![self.construct_generic(group, &args)],
                    _ => {}
                }
            }
            // `Dictionary<K, V>.KeyCollection` is a collection of `K`.
            if let ([key, value], true) = (&args[..], name.ends_with("`1")) {
                let definition = self.registry.ty(self.registry.ty(ty).generic_definition.unwrap_or(ty)).name.as_str();
                if definition.ends_with("KeyCollection") {
                    own = alloc::vec![*key];
                } else if definition.ends_with("ValueCollection") {
                    own = alloc::vec![*value];
                }
            }
            let closed = match (name.rsplit_once('`').map(|(_, n)| n), own.as_slice(), pair) {
                (None, _, _) => interface,
                (Some("1"), [one], _) => self.construct_generic(interface, &[*one]),
                (Some("1"), [_, _], Some(pair)) => {
                    let item = self.construct_generic(pair, &own);
                    self.construct_generic(interface, &[item])
                }
                (Some("2"), [_, _], _) => self.construct_generic(interface, &own),
                _ => continue,
            };
            if closed != ty && !found.contains(&closed) {
                found.push(closed);
            }
        }
    }

    /// `INumber<int>` and its family, the ones a program has met.
    fn collect_number_interfaces(&mut self, ty: TypeId, found: &mut Vec<TypeId>) {
        let info = self.registry.ty(ty);
        let (namespace, name) = (info.namespace.clone(), info.name.clone());
        if !crate::types::has_number_interface(&namespace, &name, "IUtf8SpanParsable") && !crate::types::has_number_interface(&namespace, &name, "IParsable") {
            return;
        }
        for full in crate::types::NUMBER_INTERFACES {
            let short = full.rsplit('.').next().unwrap_or(full);
            if !crate::types::has_number_interface(&namespace, &name, short) {
                continue;
            }
            let Some(interface) = self.registry.find_type_by_name(full) else { continue };
            let args = self.number_interface_args(interface, ty);
            let closed = self.construct_generic(interface, &args);
            if !found.contains(&closed) {
                found.push(closed);
            }
        }
    }

    /// What a number says for the parameters of one of those interfaces: itself,
    /// but for a shift's count and a comparison's answer.
    fn number_interface_args(&self, interface: TypeId, number: TypeId) -> Vec<TypeId> {
        let info = self.registry.ty(interface);
        let mut args = alloc::vec![number; info.generic_param_count as usize];
        match info.name.as_str() {
            "IShiftOperators`3" => args[1] = self.primitive_type(Primitive::Int32),
            "IEqualityOperators`3" | "IComparisonOperators`3" => args[2] = self.primitive_type(Primitive::Boolean),
            _ => {}
        }
        args
    }

    /// What a framework type answers a static interface member with that is
    /// neither a method of its own nor a native: `decimal`'s `INumber.Zero`.
    ///
    /// Its stand-in class comes first (see [`Self::stand_in`]), then the one for
    /// numbers in general, whose methods take the type as their first type
    /// argument.
    pub fn static_stand_in(&mut self, receiver: TypeId, method: MethodId) -> Option<MethodId> {
        if !self.is_own_type(receiver) {
            return None;
        }
        let info = self.registry.method(method);
        let (sig, from, name, interface, own) = (info.signature.clone(), info.assembly, info.name.clone(), info.declaring_type, info.generic_args.clone());
        let open = self.registry.ty(interface).generic_definition.unwrap_or(interface);
        let args = self.number_interface_args(open, receiver);
        let params: Vec<TypeId> = sig.params.iter().map(|p| self.reflect_type_sig_with(from, p, &args, &own)).collect::<Option<_>>()?;
        let returns = self.reflect_type_sig_with(from, &sig.return_type, &args, &own);
        self.static_stand_in_for(receiver, &name, &own, |loader, places, class| loader.stand_in_among(places, &name, false, false, &params, returns, class, &own))
    }

    /// The same for a member of an interface nothing declares, of which only the
    /// name and the number of parameters are known.
    pub fn static_stand_in_named(&mut self, receiver: TypeId, name: &str, arity: usize, own: &[TypeId]) -> Option<MethodId> {
        if !self.is_own_type(receiver) {
            return None;
        }
        self.static_stand_in_for(receiver, name, own, |loader, places, class| {
            let count = class.len() + own.len();
            places.iter().flat_map(|p| loader.registry.ty(*p).methods.iter().copied()).find(|m| {
                let info = loader.registry.method(*m);
                info.name == name && info.signature.params.len() == arity && info.signature.generic_param_count as usize == count
            })
        })
    }

    fn static_stand_in_for(&mut self, receiver: TypeId, _name: &str, own: &[TypeId], mut find: impl FnMut(&mut Self, &[TypeId], &[TypeId]) -> Option<MethodId>) -> Option<MethodId> {
        let info = self.registry.ty(receiver);
        let (open, class) = (info.generic_definition.unwrap_or(receiver), info.generic_args.clone());
        let places = self.stand_ins_of(open);
        let mut found = find(self, &places, &class).map(|m| (m, [&class[..], own].concat()));
        if found.is_none() {
            let info = self.registry.ty(open);
            if !has_number_interface(&info.namespace, &info.name, "INumberBase`1") {
                return None;
            }
            let general = self.type_or_offer("RustBCL.Further.AnyNumber").ok().flatten()?;
            found = find(self, &[general], &[receiver]).map(|m| (m, [&[receiver], own].concat()));
        }
        let (method, args) = found?;
        Some(if args.is_empty() { method } else { self.instantiate_method(method, &args) })
    }

    fn collect_interfaces(&mut self, ty: TypeId, found: &mut Vec<TypeId>) {
        let info = self.registry.ty(ty);
        let args = info.generic_args.clone();
        let definition = self.registry.ty(info.generic_definition.unwrap_or(ty));
        let (assembly, row) = (definition.assembly, definition.token.row());
        let mut direct = definition.interfaces.clone();
        // `IEquatable<Point>` and `IEquatable<Size>` are two.
        let mut constructed: Vec<TypeId> = Vec::new();
        let specs = self.assembly(assembly).interface_specs.get(&row).cloned().unwrap_or_default();
        for spec in specs {
            let Some(sig) = self.assembly(assembly).type_specs.get(&spec).cloned() else { continue };
            let Some(closed) = self.reflect_type_sig_in(assembly, &sig, &args) else { continue };
            let open = self.registry.ty(closed).generic_definition;
            // The erased entry the cast machinery uses stands for this one.
            direct.retain(|d| Some(*d) != open && self.registry.ty(*d).generic_definition != open);
            constructed.push(closed);
        }
        direct.append(&mut constructed);
        for interface in direct {
            if !found.contains(&interface) {
                found.push(interface);
                self.collect_interfaces(interface, found);
            }
        }
    }

    /// A type in *argument* position: what `T` is.
    ///
    /// Execution erases a framework generic to its definition, since one native
    /// serves every `List<T>`. But what a program passes as `T` it can ask for
    /// back: `Deserialize<List<Item>>()` reads `typeof(T)` to learn what to
    /// build. So an argument keeps its own arguments and element type, and
    /// [`Self::execution_type`] erases it again where it is executed on.
    ///
    /// A signature that still names a type parameter has no such type at load
    /// time; it resolves to the placeholder it always did.
    fn argument_type_sig(&mut self, assembly: &LoadedAssembly, sig: &TypeSig) -> Option<TypeId> {
        if mentions_generic_parameter(sig) {
            return self.resolve_type_sig(assembly, sig);
        }
        match sig.unwrap_modifiers() {
            TypeSig::GenericInst { definition, args, .. } => {
                let open = self.resolve_type_token(assembly, *definition)?;
                let open = self.registry.ty(open).generic_definition.unwrap_or(open);
                let mut resolved = Vec::with_capacity(args.len());
                for a in args {
                    resolved.push(self.argument_type_sig(assembly, a)?);
                }
                Some(self.construct_generic(open, &resolved))
            }
            TypeSig::SzArray(element) => {
                let element = self.argument_type_sig(assembly, element)?;
                Some(self.array_type_of(element))
            }
            other => self.resolve_type_sig(assembly, other),
        }
    }

    /// The type execution uses for an argument: a framework generic's
    /// definition, `System.Array` for a vector, and anything else as it is.
    pub fn execution_type(&self, ty: TypeId) -> TypeId {
        let info = self.registry.ty(ty);
        if let Some(open) = info.generic_definition.filter(|d| self.is_framework_type(*d)) {
            return open;
        }
        if info.kind == TypeKind::SzArray && info.element_type.is_some() {
            return self.core.array;
        }
        ty
    }

    /// A tuple among the type arguments of a framework generic stays the tuple
    /// it is: how wide a `Span<(int, long)>`'s elements are depends on it.
    fn keep_tuples(&mut self, assembly: &LoadedAssembly, class: Token, args: &mut [TypeId]) {
        let Some(TypeSig::GenericInst { args: sigs, .. }) = assembly.type_specs.get(&class.row()).map(|s| s.unwrap_modifiers().clone()) else { return };
        for (n, arg) in args.iter_mut().enumerate() {
            if self.is_open_tuple(*arg) && !mentions_generic_parameter(&sigs[n]) {
                *arg = self.argument_type_sig(assembly, &sigs[n]).unwrap_or(*arg);
            }
        }
    }

    /// Whether it is a `ValueTuple` of who knows what.
    pub fn is_open_tuple(&self, ty: TypeId) -> bool {
        let info = self.registry.ty(ty);
        info.assembly == self.bcl && info.generic_args.is_empty() && info.namespace == "System" && info.name.starts_with("ValueTuple`")
    }

    /// The resolved type arguments of a `TypeSpec`, if it names a construction.
    fn type_spec_arguments(
        &self,
        assembly: &LoadedAssembly,
        token: Token,
    ) -> Option<Vec<TypeId>> {
        if token.table() != Some(TableId::TypeSpec) {
            return None;
        }
        let sig = assembly.type_specs.get(&token.row())?;
        let TypeSig::GenericInst { args, .. } = sig.unwrap_modifiers() else {
            return None;
        };
        let resolved: Vec<TypeId> = args
            .iter()
            .filter_map(|a| self.resolve_type_sig(assembly, a))
            .collect();
        (resolved.len() == args.len()).then_some(resolved)
    }

    /// The integer type an enum is stored as: the native enums say, a loaded
    /// one through its `value__` field. `None` for anything but an enum.
    pub fn enum_storage(&self, t: TypeId) -> Option<Primitive> {
        let r = &self.registry;
        if t.index() >= r.type_count() {
            return None;
        }
        let ty = r.ty(t);
        if ty.kind != crate::types::TypeKind::Enum {
            return None;
        }
        ty.underlying.or_else(|| {
            ty.instance_fields
                .iter()
                .map(|f| r.field(*f))
                .find(|f| f.name == "value__")
                .and_then(|f| {
                    use rustclr_metadata::TypeSig as S;
                    Some(match f.signature.unwrap_modifiers() {
                        S::I1 => Primitive::SByte,
                        S::U1 => Primitive::Byte,
                        S::I2 => Primitive::Int16,
                        S::U2 => Primitive::UInt16,
                        S::I4 => Primitive::Int32,
                        S::U4 => Primitive::UInt32,
                        S::I8 => Primitive::Int64,
                        S::U8 => Primitive::UInt64,
                        S::Char => Primitive::Char,
                        S::Boolean => Primitive::Boolean,
                        _ if f.field_type.index() < r.type_count() => return r.ty(f.field_type).primitive,
                        _ => return None,
                    })
                })
        })
    }

    /// Type arguments a member reference's declaring `TypeSpec` names.
    pub fn member_ref_type_args(
        &self,
        assembly: AssemblyId,
        token: Token,
    ) -> Option<&[TypeId]> {
        if token.table() != Some(TableId::MemberRef) {
            return None;
        }
        self.assemblies
            .get(assembly.index())?
            .member_ref_type_args
            .get(&token.row())
            .map(|v| v.as_slice())
    }

    pub fn resolve_type_token(&self, assembly: &LoadedAssembly, token: Token) -> Option<TypeId> {
        match token.table() {
            Some(TableId::TypeDef) => assembly.type_by_row.get(&token.row()).copied(),
            Some(TableId::TypeRef) => assembly.type_ref_by_row.get(&token.row()).copied(),
            Some(TableId::TypeSpec) => {
                // A closed construction of a user generic type has a runtime
                // type of its own; everything else falls back to the erased
                // resolution.
                if let Some(constructed) = assembly.generic_instances.get(&token.row()) {
                    return Some(*constructed);
                }
                let sig = assembly.type_specs.get(&token.row())?;
                self.resolve_type_sig(assembly, sig)
            }
            _ => None,
        }
    }

    /// Maps a signature type onto a loaded runtime type.
    pub fn resolve_type_sig(
        &self,
        assembly: &LoadedAssembly,
        sig: &TypeSig,
    ) -> Option<TypeId> {
        Some(match sig.unwrap_modifiers() {
            TypeSig::Void => self.core.void,
            TypeSig::Boolean => self.primitives[&Primitive::Boolean],
            TypeSig::Char => self.primitives[&Primitive::Char],
            TypeSig::I1 => self.primitives[&Primitive::SByte],
            TypeSig::U1 => self.primitives[&Primitive::Byte],
            TypeSig::I2 => self.primitives[&Primitive::Int16],
            TypeSig::U2 => self.primitives[&Primitive::UInt16],
            TypeSig::I4 => self.primitives[&Primitive::Int32],
            TypeSig::U4 => self.primitives[&Primitive::UInt32],
            TypeSig::I8 => self.primitives[&Primitive::Int64],
            TypeSig::U8 => self.primitives[&Primitive::UInt64],
            TypeSig::R4 => self.primitives[&Primitive::Single],
            TypeSig::R8 => self.primitives[&Primitive::Double],
            TypeSig::IntPtr => self.primitives[&Primitive::IntPtr],
            TypeSig::UIntPtr => self.primitives[&Primitive::UIntPtr],
            TypeSig::String => self.core.string,
            TypeSig::Object => self.core.object,
            TypeSig::TypedByRef => self.core.object,
            TypeSig::ValueType(t) | TypeSig::Class(t) => self.resolve_type_token(assembly, *t)?,
            TypeSig::SzArray(_) | TypeSig::Array { .. } => self.core.array,
            TypeSig::ByRef(inner) => self.resolve_type_sig(assembly, inner)?,
            // What a `byte**` steps by, and what a `byte*[]` holds: `sizeof`
            // the pointer, not what it points to.
            TypeSig::Ptr(_) => self.primitives[&Primitive::IntPtr],
            TypeSig::GenericInst { definition, .. } => {
                self.resolve_type_token(assembly, *definition)?
            }
            // Generic parameters are erased to object in this build.
            TypeSig::Var(_) | TypeSig::MVar(_) => self.core.object,
            TypeSig::FnPtr(_) => self.primitives[&Primitive::IntPtr],
            TypeSig::Modified { .. } | TypeSig::Pinned(_) => return None,
        })
    }

    /// Offers a framework assembly written in C#.
    ///
    /// Most of the framework is native — RustBCL binds a `MemberRef` to a Rust
    /// function by name. Some of it is far easier to get right as ordinary
    /// managed code over the primitives that *are* native (`Monitor`,
    /// `Interlocked`, `Task`): `System.Collections.Concurrent` and
    /// `System.Threading.Channels` are written that way. Such an assembly
    /// defines types under their real framework names, and a program's
    /// `TypeRef` binds to them by name exactly as it binds to a native type.
    ///
    /// It is loaded only when an assembly being loaded names one of its types,
    /// so a program that never mentions a channel never carries one.
    ///
    /// A type the runtime already supplies natively is refused rather than
    /// shadowed. Two definitions of one name would bind a program's reference
    /// to one and the offer's own code to the other — the same type, twice,
    /// with `catch` and casts disagreeing about which is which.
    /// Claims an assembly name for the runtime: a reference to it binds to
    /// offered/native types and a file of that name beside the program is
    /// not loaded (its types would conflict with the runtime's own).
    pub fn supply_assembly_name(&mut self, name: &str) {
        self.supplied_assemblies.insert(name.into());
    }

    /// Says that `name` comes from a package rather than the program's own
    /// project, for an embedder that finds references itself: of the library
    /// it names, a package loads what its types are built of, and the rest
    /// when a method needs it.
    pub fn note_package_assembly(&mut self, name: &str) {
        self.package_assemblies.insert(name.into());
    }

    /// Whether the assembly is part of the framework: its native types, its C#,
    /// or one of the library's.
    pub fn is_framework_part(&self, id: AssemblyId) -> bool {
        id == self.bcl
            || self.own_assemblies.contains(&id)
            || self.framework_offers.iter().any(|o| o.library.as_deref().is_some_and(|n| n == self.assembly(id).name))
    }

    /// Whether [`Self::supply_assembly_name`] claimed `name` (an embedder's
    /// own reference loader should skip it too).
    pub fn supplies_assembly(&self, name: &str) -> bool {
        self.supplied_assemblies.contains(name)
    }

    /// Whether `image` publicly defines a type this runtime has already, or
    /// defines none at all (it forwards them to others): a copy of a framework assembly rather than a
    /// package that is merely named like one
    /// (`Microsoft.Extensions.Logging.dll`).
    pub fn defines_known_types(&self, image: &Image) -> bool {
        let md = image.metadata();
        let mut own = 0;
        for row in 1..=md.row_count(TableId::TypeDef) {
            let Ok(td) = md.type_def(row) else { continue };
            if td.namespace.is_empty() {
                continue;
            }
            // `Microsoft.AspNetCore.Cryptography.Internal` has internal ones
            // only, for its friends.
            own += 1;
            if td.flags & rustclr_metadata::rows::type_attributes::VISIBILITY_MASK != 1 {
                continue;
            }
            let full = format!("{}.{}", td.namespace, td.name);
            // The runtime's own, that is: two packages may well define a type
            // of one name (`Microsoft.Extensions.Logging.LoggingBuilderExtensions`
            // is in three).
            let ours = self.registry.find_type_by_name(&full).is_some_and(|t| self.is_framework_part(self.registry.ty(t).assembly));
            if ours || self.framework_offers.iter().any(|o| o.types.contains(&full)) {
                return true;
            }
        }
        own == 0
    }

    pub fn offer_framework_assembly(&mut self, bytes: &'static [u8]) -> ExecResult<()> {
        let image = Image::from_bytes(bytes.to_vec()).map_err(ExecutionError::Metadata)?;
        let md = image.metadata();
        let mut types = String::new();
        for row in 1..=md.row_count(TableId::TypeDef) {
            let td = md.type_def(row).map_err(ExecutionError::Metadata)?;
            // Nested types are reached through their outer type, and `<Module>`
            // and compiler-generated types have no namespace a program names.
            if td.namespace.is_empty() {
                continue;
            }
            let full = format!("{}.{}", td.namespace, crate::naming::nested_type_name(td.name).unwrap_or_else(|| td.name.to_string()));
            if self.registry.find_type_by_name(&full).is_some() {
                return Err(ExecutionError::InvalidProgram(format!(
                    "the framework assembly {} defines {full}, which this runtime already supplies natively",
                    image.assembly_name()
                )));
            }
            types.push_str(&full);
            types.push('\n');
        }
        self.framework_offers.push(FrameworkOffer { source: OfferSource::Bytes(bytes), types: Arc::new(NameList::new(types)), library: None });
        Ok(())
    }

    /// Offers one of the assemblies .NET's own library is made of.
    ///
    /// Like [`Self::offer_framework_assembly`], but read only when it is
    /// loaded, and loaded later: see [`LateRefs`].
    /// `types` are the full names of its public types, a line each.
    pub fn offer_library(&mut self, name: impl Into<String>, types: String, read: LibraryReader) {
        self.framework_offers.push(FrameworkOffer { source: OfferSource::Library(read), types: Arc::new(NameList::new(types)), library: Some(name.into()) });
    }

    fn load_offer_now(&mut self, n: usize) -> ExecResult<AssemblyId> {
        let bytes = match core::mem::replace(&mut self.framework_offers[n].source, OfferSource::Taken) {
            OfferSource::Taken => return Ok(self.bcl),
            OfferSource::Bytes(bytes) => bytes.to_vec(),
            OfferSource::Library(read) => read().ok_or_else(|| {
                let name = self.framework_offers[n].library.clone().unwrap_or_default();
                ExecutionError::exception(crate::error::ClrExceptionKind::Managed("System.IO.FileNotFoundException".into()), format!("Could not load the library assembly '{name}'."))
            })?,
        };
        let offered = Image::from_bytes(bytes).map_err(ExecutionError::Metadata)?;
        let outer = core::mem::replace(&mut self.loading_offer, true);
        self.offers_begun.push(n);
        let loaded = self.load_image(offered);
        self.offers_begun.pop();
        self.loading_offer = outer;
        let loaded = loaded?;
        if self.framework_offers[n].library.is_none() {
            self.own_assemblies.push(loaded);
        }
        for i in 0..self.assemblies.len() {
            let waits = self.assemblies[i].late.as_ref().is_some_and(|l| l.types.values().any(|o| *o == n));
            if waits {
                self.bind_late(i, n)?;
            }
        }
        Ok(loaded)
    }

    /// The type a `TypeRef` means. Usually its name says it all; where two
    /// assemblies define a type of that name, the assembly the reference names
    /// decides, and the framework when that one is not loaded -- a reference
    /// assembly, or one whose types moved.
    fn referenced_type(&self, md: &rustclr_metadata::Metadata<'_>, row: u32, full: &str) -> Option<TypeId> {
        let found = self.registry.find_type_by_name(full)?;
        let others = self.registry.namesakes(full);
        if others.is_empty() {
            return Some(found);
        }
        let mut scope = md.type_ref(row).ok()?.resolution_scope;
        for _ in 0..md.row_count(TableId::TypeRef) {
            let Some(TableId::TypeRef) = scope.table() else { break };
            scope = md.type_ref(scope.row()).ok()?.resolution_scope;
        }
        let named = match scope.table() {
            Some(TableId::AssemblyRef) => md.assembly_ref(scope.row()).ok().and_then(|a| self.by_name.get(a.name).copied()),
            _ => None,
        };
        let of = |t: &TypeId| self.registry.ty(*t).assembly;
        let all = || core::iter::once(found).chain(others.iter().copied());
        all().find(|t| Some(of(t)) == named).or_else(|| all().find(|t| self.is_framework_part(of(t)))).or(Some(found))
    }

    /// Binds what assembly `i` names of offer `n`, which is loaded now. Another
    /// offer may be half loaded, with its types there and no methods in them.
    fn bind_late(&mut self, i: usize, n: usize) -> ExecResult<()> {
        let mut assembly = (*self.assemblies[i]).clone();
        let Some(late) = assembly.late.clone() else { return Ok(()) };
        let md = late.image.metadata();
        let mut waiting: Vec<u32> = late.types.iter().filter(|(_, offer)| **offer == n).map(|(row, _)| *row).collect();
        waiting.sort_unstable();
        let mut bound: HashMap<u32, ()> = HashMap::new();
        for row in waiting {
            let full = type_ref_full_name(&md, row).map_err(ExecutionError::Metadata)?;
            if let Some(t) = self.referenced_type(&md, row, &full) {
                assembly.type_ref_by_row.insert(row, t);
                assembly.missing_type_refs.remove(&row);
                bound.insert(row, ());
            }
        }
        let mut touched: Vec<Token> = late
            .tokens
            .iter()
            .filter(|(_, rows)| rows.iter().any(|r| bound.contains_key(r)))
            .map(|(t, _)| Token(*t))
            .collect();
        touched.sort_unstable_by_key(|t| t.raw());
        let of = |table: TableId| -> Vec<u32> { touched.iter().filter(|t| t.table() == Some(table)).map(|t| t.row()).collect() };
        self.bind_type_specs(&mut assembly, &of(TableId::TypeSpec));
        let members = of(TableId::MemberRef);
        for row in &members {
            assembly.unresolved_members.remove(row);
            assembly.unresolved_method_shapes.remove(row);
        }
        self.bind_member_refs(&md, &mut assembly, &members)?;
        let specs = of(TableId::MethodSpec);
        for row in &specs {
            assembly.unresolved_method_specs.remove(row);
        }
        self.bind_method_specs(&md, &mut assembly, &specs)?;
        for row in 1..=md.row_count(TableId::CustomAttribute) {
            let ca = md.custom_attribute(row).map_err(ExecutionError::Metadata)?;
            if ca.constructor.table() != Some(TableId::MemberRef) || members.binary_search(&ca.constructor.row()).is_err() {
                continue;
            }
            if let Some(constructor) = assembly.member_ref_by_row.get(&ca.constructor.row()).copied() {
                let on = assembly.attributes.entry(ca.parent.raw()).or_default();
                on.push(CustomAttribute { constructor, value: ca.value.to_vec(), row });
                on.sort_by_key(|a| a.row);
            }
        }
        assembly.late = None;
        if late.types.len() > bound.len() {
            let mut rest = (*late).clone();
            rest.types.retain(|row, _| !bound.contains_key(row));
            rest.marked.retain(|_, offers| {
                offers.retain(|o| *o != n);
                !offers.is_empty()
            });
            rest.tokens.retain(|_, rows| {
                rows.retain(|r| !bound.contains_key(r));
                !rows.is_empty()
            });
            assembly.late = Some(Arc::new(rest));
        }
        self.assemblies[i] = Arc::new(assembly);
        Ok(())
    }

    /// Loads the library assemblies `method`'s code is about to use.
    ///
    /// A cast, a test and a `typeof` in a package do not count: no object is
    /// of a type whose assembly was never loaded, and `typeof` has a stand-in
    /// to compare with ([`LoadedAssembly::missing_type_refs`]). A
    /// `typeof(Lazy<int>)` has none, and what a program names is there.
    pub fn bind_before_running(&mut self, method: MethodId) -> ExecResult<()> {
        let info = self.registry.method(method);
        let Some(late) = self.assembly_opt(info.assembly).and_then(|a| a.late.clone()) else { return Ok(()) };
        let MethodKind::Il(body) = &info.kind else { return Ok(()) };
        let program = self.program_name.is_some() && self.program_name.as_deref() == self.assembly_opt(info.assembly).map(|a| &*a.name);
        let mut offers: Vec<usize> = Vec::new();
        let mut need = |token: Token| {
            let direct = if token.table() == Some(TableId::TypeRef) { late.types.get(&token.row()).copied() } else { None };
            let through = late.tokens.get(&token.raw()).into_iter().flatten().filter_map(|r| late.types.get(r).copied());
            offers.extend(direct.into_iter().chain(through));
        };
        if let Ok(instructions) = crate::opcode::decode_all(&body.il) {
            for i in &instructions {
                let Some(token) = i.operand.as_token() else { continue };
                let skip = match i.op {
                    crate::opcode::Op::Isinst | crate::opcode::Op::Castclass => true,
                    crate::opcode::Op::Ldtoken => !program && token.table() == Some(TableId::TypeRef),
                    _ => false,
                };
                if !skip {
                    need(token);
                }
            }
        }
        let mut held = Vec::new();
        body.locals.iter().for_each(|l| value_type_tokens_of(l, &mut held));
        held.into_iter().for_each(&mut need);
        offers.sort_unstable();
        offers.dedup();
        for n in offers {
            self.load_as_growth(Growth::Offer(n))?;
        }
        Ok(())
    }

    /// Loads the offers that define the types `image` references, and says
    /// which references wait for one that was not loaded.
    fn load_offers_named_by(&mut self, image: &Image) -> ExecResult<HashMap<u32, usize>> {
        let mut late = HashMap::new();
        if self.framework_offers.iter().all(|o| !o.open()) {
            return Ok(late);
        }
        let md = image.metadata();
        // A program gets everything it names; a package what it is built of.
        let patient = self.loading_offer || self.package_assemblies.contains(&image.assembly_name());
        let shaping = if patient { shaping_type_refs(&md) } else { HashMap::new() };
        let used = if patient { HashMap::new() } else { used_type_refs(image) };
        let mut wanted = Vec::new();
        for row in 1..=md.row_count(TableId::TypeRef) {
            let Ok(full) = type_ref_full_name(&md, row) else { continue };
            if self.registry.find_type_by_name(&full).is_some() {
                continue;
            }
            // A nested reference names its outer type first; one in a native
            // type is offered under its whole name.
            let outer = full.split('+').next().unwrap_or(&full);
            let sought = if self.registry.find_type_by_name(outer).is_some() { &full } else { outer };
            for (n, offer) in self.framework_offers.iter().enumerate() {
                // One that named this assembly while it was read, and is not
                // there itself yet.
                if self.offers_begun.contains(&n) && offer.types.contains(sought) {
                    if shaping.contains_key(&row) {
                        self.circular_shapes.push(format!("{} -> {full}", image.assembly_name()));
                    }
                    late.insert(row, n);
                    break;
                }
                if !offer.open() || !offer.types.contains(sought) {
                    continue;
                }
                if !patient && !used.contains_key(&row) && (offer.library.is_some() || !full.ends_with("Attribute")) {
                    // What only marks a declaration is there when something
                    // else brought the assembly in: a program does not load
                    // System.Xml for an `[XmlIgnore]`, nor anything for the
                    // `AttributeTargets` of its own attribute.
                    if offer.library.is_some() {
                        late.insert(row, n);
                    }
                } else if patient && !shaping.contains_key(&row) {
                    late.insert(row, n);
                } else if !wanted.contains(&n) {
                    wanted.push(n);
                }
                break;
            }
        }
        for n in wanted {
            self.load_offer_now(n)?;
        }
        // Loading one may have loaded another a reference was to wait for.
        late.retain(|_, n| self.framework_offers[*n].open() || self.offers_begun.contains(n));
        Ok(late)
    }

    /// The type named `full`, loading the offered framework assembly that
    /// defines it if no loaded assembly does yet. A native that hands back an
    /// instance of a type written in C# (a `MemoryStream`) asks through this.
    pub fn type_or_offer(&mut self, full: &str) -> ExecResult<Option<TypeId>> {
        if let Some(t) = self.registry.find_type_by_name(full) {
            return Ok(Some(t));
        }
        let Some(n) = self
            .framework_offers
            .iter()
            .position(|o| o.open() && o.types.contains(full))
        else {
            return Ok(None);
        };
        self.load_as_growth(Growth::Offer(n))?;
        Ok(self.registry.find_type_by_name(full))
    }

    /// What stands for a type written in terms of one that is nowhere, or not
    /// loaded: no object is an `IImmutableList<string>` either then.
    pub fn missing_type_at(&mut self, assembly: AssemblyId, token: Token) -> Option<TypeId> {
        let from = self.assembly_opt(assembly)?;
        let (mut stand_in, vectors) = match token.table()? {
            TableId::TypeRef => (from.missing_type_refs.get(&token.row()).copied()?, 0),
            TableId::TypeSpec => {
                let (mut sig, mut vectors) = (from.type_specs.get(&token.row())?.unwrap_modifiers(), 0);
                while let TypeSig::SzArray(element) = sig {
                    (sig, vectors) = (element.unwrap_modifiers(), vectors + 1);
                }
                let (TypeSig::GenericInst { definition: named, .. } | TypeSig::Class(named) | TypeSig::ValueType(named)) = sig else { return None };
                (from.missing_type_refs.get(&named.row()).copied().filter(|_| named.table() == Some(TableId::TypeRef))?, vectors)
            }
            _ => return None,
        };
        for _ in 0..vectors {
            stand_in = self.array_type_of(stand_in);
        }
        Some(stand_in)
    }

    /// The names of every type this runtime supplies itself. For tools.
    pub fn known_type_names(&self) -> Vec<String> {
        let offered = self.framework_offers.iter().filter(|o| o.library.is_none()).flat_map(|o| o.types.iter().map(ToString::to_string));
        self.registry.type_names().map(String::from).chain(offered).collect()
    }

    /// Loads every library assembly on offer. For tools.
    pub fn load_library(&mut self) -> ExecResult<()> {
        for n in 0..self.framework_offers.len() {
            if self.framework_offers[n].library.is_some() {
                self.load_offer_now(n)?;
            }
        }
        Ok(())
    }

    /// Loads the `n`th assembly on offer, and what it is built of; `false` past
    /// the last. For tests.
    pub fn load_offer(&mut self, n: usize) -> ExecResult<bool> {
        if n < self.framework_offers.len() {
            self.load_offer_now(n)?;
        }
        Ok(n < self.framework_offers.len())
    }

    /// Names of the offered framework assemblies that have been loaded.
    pub fn loaded_framework_offers(&self) -> usize {
        self.framework_offers.iter().filter(|o| !o.open()).count()
    }

    /// A native method was bound to a function of the host, or to whoever
    /// calls into libraries.
    pub(crate) fn note_native_binding(&mut self, key: &str) {
        let Some(key) = key.strip_prefix("pinvoke:") else { return };
        let library = key.split('!').next().unwrap_or(key);
        if !self.hosted_libraries.iter().any(|l| l == library) {
            self.hosted_libraries.push(library.to_string());
        }
        if library == "*" {
            for a in self.assemblies.clone() {
                a.native.as_deref().inspect(|n| self.meet_native_code(n));
            }
        }
    }

    /// Addresses become real once there is a library that is not the host's.
    fn meet_native_code(&self, native: &NativeDeclarations) {
        let hosted = |library: &String| self.hosted_libraries.contains(library);
        if hosted(&String::from("*")) && !native.libraries.iter().all(hosted) {
            self.native_memory.allow();
        }
    }

    /// Whether a method is `[UnmanagedCallersOnly]`.
    pub fn is_for_native_callers(&self, method: MethodId) -> bool {
        let info = self.registry.method(method);
        self.native_declarations(info.assembly).is_some_and(|n| n.callers.contains(&info.token.row()))
    }

    pub fn native_declarations(&self, assembly: AssemblyId) -> Option<&NativeDeclarations> {
        self.assemblies.get(assembly.index()).and_then(|a| a.native.as_deref())
    }

    /// Loads what defines the attributes on a token that still wait for it:
    /// about to be asked for, they are used after all.
    pub fn load_attributes_on(&mut self, assembly: AssemblyId, token: Token) -> ExecResult<()> {
        let late = self.assemblies.get(assembly.index()).and_then(|a| a.late.clone());
        for n in late.iter().filter_map(|l| l.marked.get(&token.raw())).flatten() {
            self.load_as_growth(Growth::Offer(*n))?;
        }
        Ok(())
    }

    /// Custom attributes applied to a metadata token, across every assembly.
    ///
    /// Searched by token rather than by declaring assembly because a caller has
    /// only the runtime type in hand, and the token identifies the row that
    /// declared it.
    pub fn attributes_on(&self, assembly: AssemblyId, token: Token) -> &[CustomAttribute] {
        self.assemblies
            .get(assembly.index())
            .and_then(|a| a.attributes.get(&token.raw()))
            .map(|v| v.as_slice())
            .unwrap_or(&[])
    }

    /// The explicit implementation of `declared` on `type_id`, if there is one.
    ///
    /// Searched across every loaded assembly because the implementing type and
    /// the interface need not come from the same one.
    pub fn explicit_implementation(
        &self,
        type_id: TypeId,
        declared: MethodId,
    ) -> Option<MethodId> {
        // `Traverse<Nothing>` is a method of its own, and the row names
        // `Traverse<TContext>`.
        let declared = self.open_method(declared);
        // The nearest class that says it implements the interface again, with
        // a method of that name: it counts before what its bases have.
        let mut again = None;
        for base in self.registry.base_chain(type_id) {
            // `MethodImpl` rows name the open definition; a construction such as
            // `EventCallback<MouseEventArgs>` shares its methods, so the body found
            // under the definition is the one to run. Rustzor's renderer reaches
            // `IEventCallbackLike.Untyped` on a boxed `EventCallback<T>` this way.
            let definition = self.registry.ty(base).generic_definition;
            for owner in core::iter::once(base).chain(definition) {
                for assembly in &self.assemblies {
                    if let Some(m) = assembly.method_impls.get(&(owner, declared)) {
                        return again.or(Some(*m));
                    }
                }
            }
            again = again.or_else(|| self.implemented_again(base, declared));
        }
        self.explicit_implementation_of_stub(type_id, declared)
    }

    /// The method by which `class` itself implements `declared`, of an
    /// interface it names among its own (ECMA-335 II.12.2). EF Core's
    /// `ConventionAnnotatable` has an `IConventionAnnotatable.IsInModel` that
    /// throws, and `EntityType` below it names the interface again and has a
    /// public `IsInModel`. Constructions are told apart in
    /// [`Self::implementation_for`].
    fn implemented_again(&self, class: TypeId, declared: MethodId) -> Option<MethodId> {
        let want = self.registry.method(declared);
        let interface = self.registry.ty(want.declaring_type);
        if interface.kind != TypeKind::Interface || interface.generic_param_count > 0 {
            return None;
        }
        let class = self.registry.ty(class);
        let class = class.generic_definition.map_or(class, |d| self.registry.ty(d));
        if !class.interfaces.contains(&want.declaring_type) {
            return None;
        }
        let from = self.assembly_opt(want.assembly)?;
        class.methods.iter().copied().find(|m| {
            let info = self.registry.method(*m);
            info.name == want.name
                && info.is_virtual()
                && !info.is_static()
                && self.assembly_opt(info.assembly).is_some_and(|here| {
                    self.signatures_match_exactly(&info.signature, here, &want.signature, from)
                        && self.may_return(info, &want.signature, from)
                })
        })
    }

    /// The body one of a type's interfaces has for a member of an interface it
    /// extends, `string IA.Name() => "B"` in an `IB : IA`, with that interface as
    /// the type implements it. The most derived one counts.
    pub fn inherited_implementation(&mut self, type_id: TypeId, declared: MethodId) -> Option<(MethodId, TypeId)> {
        let open = self.open_method(declared);
        if !self.assemblies.iter().any(|a| a.overridden_defaults.contains(&open)) {
            return None;
        }
        let mut found: Option<(MethodId, TypeId)> = None;
        for interface in self.reflect_interfaces(type_id) {
            let Some(body) = self.explicit_implementation(interface, declared) else { continue };
            let nearer = match found {
                Some((_, before)) => self.reflect_interfaces(interface).contains(&before),
                None => true,
            };
            if nearer {
                found = Some((body, interface));
            }
        }
        found
    }

    /// The method a `type_id` has for `declared` of the construction of its
    /// interface with these type arguments, where the arguments say more than
    /// the name does: the hierarchy implements the interface more than once --
    /// `IValidator<ILogical>` on a base class, `IValidator<Visual>` on a
    /// derived one --, or has other methods of that name.
    ///
    /// Arguments that say no more than `KeyValuePair<,>` fit every construction
    /// of it, and may leave [`Implementation::Several`].
    pub fn implementation_for(&mut self, type_id: TypeId, declared: MethodId, args: &[TypeId]) -> Implementation {
        let stub = matches!(self.registry.method(declared).kind, MethodKind::InternalCall);
        // What it takes and answers with, as an implementation has it too.
        let shape = |info: &MethodInfo| {
            let sig = &info.signature;
            (info.assembly, sig.params.iter().chain([&sig.return_type]).cloned().collect::<Vec<_>>())
        };
        let (from, types) = shape(self.registry.method(declared));
        let wanted: Option<Vec<TypeId>> = types.iter().map(|p| self.reflect_type_sig_in(from, p, args)).collect();
        let again = wanted.as_ref().map(|w| self.constructions_implemented_again(type_id, declared, args, w)).unwrap_or_default();
        let mut explicit: Vec<(AssemblyId, Vec<TypeId>, ConstructedImpl)> = Vec::new();
        let mut rows = false;
        for base in self.registry.base_chain(type_id) {
            let info = self.registry.ty(base);
            for owner in core::iter::once(base).chain(info.generic_definition) {
                for assembly in &self.assemblies {
                    // A member of an interface that is native is another method
                    // in each assembly that names it.
                    let here = assembly.method_impl_args.get(&(owner, declared)).into_iter();
                    let named_so = assembly.method_impl_args.iter().filter(|((of, decl), _)| {
                        stub && *of == owner && *decl != declared && self.same_stub(*decl, declared)
                    });
                    for one in here.chain(named_so.map(|(_, all)| all)).flatten() {
                        rows = true;
                        explicit.push((assembly.id, info.generic_args.clone(), one.clone()));
                    }
                }
            }
            for (_, body) in again.iter().filter(|(class, _)| *class == base) {
                let info = self.registry.method(*body);
                explicit.push((info.assembly, Vec::new(), ConstructedImpl { args: args.to_vec(), open: None, body: *body }));
            }
        }
        if !rows {
            explicit.clear();
        }
        let mut fitting: Vec<(Vec<TypeId>, MethodId)> = Vec::new();
        for (assembly, own, one) in &explicit {
            let named = match one.open {
                None => Some(one.args.clone()),
                // `IMap<K, List<V>>`, of what this type has for `K` and `V`.
                Some(class) => self.construction_arguments(*assembly, class, own),
            };
            // Nobody knows for what: it may be for these.
            let Some(named) = named else { return Implementation::Unknown };
            if named == args {
                return Implementation::One(one.body);
            }
            let fits = named.len() == args.len() && named.iter().zip(args).all(|(a, b)| self.may_be_same(*a, *b));
            // Of one a derived class has again, the derived class's counts.
            if fits && fitting.iter().all(|(known, _)| *known != named) {
                fitting.push((named, one.body));
            }
        }
        if explicit.is_empty() && self.explicit_implementation(type_id, declared).is_some() {
            return Implementation::Unknown;
        }
        let named = self.namesakes(type_id, declared);
        if named.len() < 2 && explicit.is_empty() {
            return Implementation::Unknown;
        }
        let Some(wanted) = wanted else { return Implementation::Unknown };
        for m in named {
            let info = self.registry.method(m);
            let ((from, types), owner) = (shape(info), info.declaring_type);
            let made = self.registry.base_chain(type_id).find(|t| *t == owner || self.registry.ty(*t).generic_definition == Some(owner));
            let own = made.map(|t| self.registry.ty(t).generic_args.clone()).unwrap_or_default();
            let has: Option<Vec<TypeId>> = types.iter().map(|p| self.reflect_type_sig_in(from, p, &own)).collect();
            let Some(has) = has else { continue };
            if has == wanted && fitting.is_empty() {
                return Implementation::One(m);
            }
            if has.iter().zip(&wanted).all(|(a, b)| self.may_be_same(*a, *b)) && fitting.iter().all(|(known, _)| *known != has) {
                fitting.push((has, m));
            }
        }
        match fitting[..] {
            [] => Implementation::Unknown,
            [(_, only)] => Implementation::One(only),
            _ => Implementation::Several,
        }
    }

    /// [`Self::implemented_again`] for the construction of a generic interface
    /// with these arguments: each class that names exactly it among its own,
    /// with its own method of these types.
    fn constructions_implemented_again(&mut self, type_id: TypeId, declared: MethodId, args: &[TypeId], wanted: &[TypeId]) -> Vec<(TypeId, MethodId)> {
        let want = self.registry.method(declared);
        let (name, interface) = (want.name.clone(), want.declaring_type);
        let interface = self.registry.ty(interface).generic_definition.unwrap_or(interface);
        let mut candidates = Vec::new();
        for base in self.registry.base_chain(type_id) {
            let class = self.registry.ty(base);
            let named = class.interfaces.iter().any(|i| {
                let i = self.registry.ty(*i);
                i.generic_definition == Some(interface) && i.generic_args == args
            });
            if !named {
                continue;
            }
            for m in &class.methods {
                let info = self.registry.method(*m);
                if info.name == name && info.is_virtual() && !info.is_static() && info.signature.params.len() + 1 == wanted.len() {
                    let types: Vec<TypeSig> = info.signature.params.iter().chain([&info.signature.return_type]).cloned().collect();
                    candidates.push((base, *m, info.assembly, types, class.generic_args.clone()));
                }
            }
        }
        candidates.retain(|(_, _, from, types, own)| {
            types.iter().zip(wanted).all(|(p, w)| self.reflect_type_sig_in(*from, p, own) == Some(*w))
        });
        candidates.into_iter().map(|(class, m, ..)| (class, m)).collect()
    }

    /// Whether one of these is the other with less said about its arguments:
    /// execution keeps `List<int>` as a `List<>`.
    pub(crate) fn may_be_same(&self, a: TypeId, b: TypeId) -> bool {
        if a == b {
            return true;
        }
        let (one, other) = (self.registry.ty(a), self.registry.ty(b));
        if let (Some(x), Some(y)) = (one.element_type, other.element_type) {
            return one.kind == other.kind && self.may_be_same(x, y);
        }
        match (one.generic_definition, other.generic_definition) {
            (Some(x), Some(y)) => {
                x == y
                    && one.generic_args.len() == other.generic_args.len()
                    && one.generic_args.iter().zip(&other.generic_args).all(|(x, y)| self.may_be_same(*x, *y))
            }
            (Some(x), None) => x == b,
            (None, Some(y)) => y == a,
            (None, None) => false,
        }
    }

    /// The arguments of the construction `class` names, for a type with these
    /// of its own. `None` when it names one the type does not say.
    fn construction_arguments(&mut self, assembly: AssemblyId, class: Token, own: &[TypeId]) -> Option<Vec<TypeId>> {
        let TypeSig::GenericInst { args, .. } = self.assembly(assembly).type_specs.get(&class.row())?.clone() else {
            return None;
        };
        if own.is_empty() {
            return None;
        }
        args.iter().map(|a| self.reflect_type_sig_in(assembly, a, own)).collect()
    }

    /// The instance methods of a type and its bases, most derived first, that
    /// are called what `declared` is and take as many arguments.
    pub fn namesakes(&self, type_id: TypeId, declared: MethodId) -> Vec<MethodId> {
        let info = self.registry.method(declared);
        let from = self.assembly_opt(info.assembly);
        let mut found: Vec<MethodId> = Vec::new();
        for t in self.registry.base_chain(type_id) {
            for owner in core::iter::once(t).chain(self.registry.ty(t).generic_definition) {
                for m in &self.registry.ty(owner).methods {
                    let other = self.registry.method(*m);
                    if other.name == info.name
                        && other.signature.params.len() == info.signature.params.len()
                        && !other.is_static()
                        && may_implement(other)
                        && from.is_none_or(|from| self.may_return(other, &info.signature, from))
                        && !found.contains(m)
                    {
                        found.push(*m);
                    }
                }
            }
        }
        found
    }

    /// The same search when `declared` is a synthesised stub.
    ///
    /// A natively implemented interface — `IAsyncEnumerable<T>` — has no
    /// `MethodDef`s, so every assembly that names one of its methods gets a
    /// stub of its own, and the stub's signature still carries that
    /// assembly's tokens. A `MethodImpl` in a library and a call in a program
    /// then name two different `MethodId`s for one interface method, and the
    /// lookup by id misses: the program's `await foreach` over a library's
    /// async iterator found no `GetAsyncEnumerator`.
    ///
    /// So a stub is matched by what it names — declaring type, name, and
    /// parameter count — and only when exactly one implementation fits.
    /// Two would be overloads that differ by a parameter's type, which these
    /// tokens cannot tell apart, and picking one would be a guess.
    fn explicit_implementation_of_stub(&self, type_id: TypeId, declared: MethodId) -> Option<MethodId> {
        let want = self.registry.method(declared);
        if !matches!(want.kind, MethodKind::InternalCall) {
            return None;
        }
        for base in self.registry.base_chain(type_id) {
            let definition = self.registry.ty(base).generic_definition;
            for owner in core::iter::once(base).chain(definition) {
                let mut found = None;
                for assembly in &self.assemblies {
                    for ((impl_owner, decl), body) in assembly.method_impls.iter() {
                        if *impl_owner != owner {
                            continue;
                        }
                        if self.same_stub(*decl, declared) {
                            if found.is_some_and(|f| f != *body) {
                                return None;
                            }
                            found = Some(*body);
                        }
                    }
                }
                if found.is_some() {
                    return found;
                }
            }
        }
        None
    }

    /// Whether two methods name one member of a native interface.
    fn same_stub(&self, a: MethodId, b: MethodId) -> bool {
        let (a, b) = (self.registry.method(a), self.registry.method(b));
        a.declaring_type == b.declaring_type
            && a.name == b.name
            && a.signature.params.len() == b.signature.params.len()
            && a.signature.generic_param_count == b.signature.generic_param_count
    }

    /// Binds `name` on `type_id` to a native implementation, on demand.
    ///
    /// Interface dispatch onto a natively implemented type has no managed
    /// method to find: `List<T>` carries no `MethodDef` for
    /// `IEnumerable<T>::GetEnumerator`, because it carries no managed body at
    /// all. Rather than let the call fall back to the interface's own stub —
    /// which would run the wrong implementation, or none — this synthesises the
    /// missing link on first use and caches it, so the second call is a lookup.
    pub fn intern_internal_call(
        &mut self,
        type_id: TypeId,
        name: &str,
        signature: MethodSig,
        qualified_name: String,
        from: AssemblyId,
    ) -> MethodId {
        let cache_key = Self::interned_key(type_id, &qualified_name, &signature, from);
        if let Some(id) = self.interned_calls.get(&cache_key) {
            return *id;
        }
        MethodId(self.grow(Growth::Intern { type_id, name: name.to_string(), signature, qualified_name, from }).index() as u32)
    }

    /// What tells one of these from another. A key that only counts the
    /// parameters (`ContinueWith/2`) names several overloads, and a native
    /// may ask which it was called as. Whether it returns something is part of
    /// it too: `HashSet<T>::Add` answers `ICollection<T>.Add`, which gives
    /// nothing, and `ISet<T>.Add`, which says whether the item was new.
    fn interned_key(type_id: TypeId, qualified_name: &str, signature: &MethodSig, from: AssemblyId) -> (TypeId, String, bool, bool) {
        let counted = qualified_name.rsplit_once('/').is_some_and(|(_, n)| n.parse::<u32>().is_ok_and(|n| n > 0));
        let name = if counted { format!("{qualified_name} {} {:?}", from.0, signature.params) } else { qualified_name.to_string() };
        (type_id, name, signature.has_this, matches!(signature.return_type.unwrap_modifiers(), TypeSig::Void))
    }

    fn intern_internal_call_now(
        &mut self,
        type_id: TypeId,
        name: &str,
        signature: MethodSig,
        qualified_name: String,
        from: AssemblyId,
    ) -> MethodId {
        let cache_key = Self::interned_key(type_id, &qualified_name, &signature, from);
        if let Some(id) = self.interned_calls.get(&cache_key) {
            return *id;
        }
        let flags = if signature.has_this { 0 } else { method_attributes::STATIC };
        let token = Token::new(TableId::MemberRef, self.registry.method_count() as u32 + 1);
        let id = self.registry.add_method(MethodInfo {
            id: MethodId::INVALID,
            name: name.to_string(),
            declaring_type: type_id,
            token,
            assembly: from,
            // A synthesised internal call has no `Param` rows to read.
            param_names: Vec::new(),
            generic_args: Vec::new(),
            qualified_name,
            signature,
            flags,
            impl_flags: method_impl_attributes::INTERNAL_CALL,
            kind: MethodKind::InternalCall,
            vtable_slot: None,
        });
        self.interned_calls.insert(cache_key, id);
        id
    }

    /// Resolves a method token (`MethodDef`, `MemberRef` or `MethodSpec`).
    pub fn resolve_method_token(
        &self,
        assembly: &LoadedAssembly,
        token: Token,
    ) -> Option<MethodId> {
        match token.table() {
            Some(TableId::MethodDef) => assembly.method_by_row.get(&token.row()).copied(),
            Some(TableId::MemberRef) => assembly.member_ref_by_row.get(&token.row()).copied(),
            // Generic instantiation is erased: dispatch to the open definition.
            Some(TableId::MethodSpec) => assembly.method_spec_by_row.get(&token.row()).copied(),
            _ => None,
        }
    }

    /// Resolves a field token (`Field` or `MemberRef`).
    pub fn resolve_field_token(&self, assembly: &LoadedAssembly, token: Token) -> Option<FieldId> {
        match token.table() {
            Some(TableId::Field) => assembly.field_by_row.get(&token.row()).copied(),
            Some(TableId::MemberRef) => assembly.field_ref_by_row.get(&token.row()).copied(),
            _ => None,
        }
    }

    /// How many values a call of a method that did not bind (`newobj` of one, if
    /// `makes`) takes off the stack, and whether it leaves one. A static
    /// interface member's runs all the same, with the constrained type's own
    /// member; others are an error when they are reached, which is no reason to
    /// lose count of the stack.
    pub fn unresolved_call(&self, assembly: AssemblyId, token: Token, makes: bool) -> Option<(usize, bool)> {
        let user = self.assembly(assembly);
        let row = match token.table() {
            Some(TableId::MemberRef) => token.row(),
            Some(TableId::MethodSpec) => user.unresolved_method_specs.get(&token.row())?.0,
            _ => return None,
        };
        user.unresolved_method_shapes.get(&row).map(|(_, params, returns, has_this)| {
            (params + (*has_this && !makes) as usize, *returns || makes)
        })
    }

    /// Whether a member token names type arguments that are the type parameters
    /// of whatever it is used in. What this loader has recorded for those is a
    /// guess; only the running frame knows them.
    pub fn is_open(&self, assembly: AssemblyId, token: Token) -> bool {
        let user = self.assembly(assembly);
        match token.table() {
            Some(TableId::MethodSpec) => user.method_spec_open.contains_key(&token.row()),
            Some(TableId::MemberRef) => user.member_ref_open_class.contains_key(&token.row()),
            _ => false,
        }
    }

    /// The type of the field a token in `assembly` names, and the assembly it
    /// is written in.
    pub fn field_signature(&self, assembly: AssemblyId, token: Token) -> Option<(AssemblyId, &TypeSig)> {
        let user = self.assembly(assembly);
        if token.table() == Some(TableId::MemberRef) {
            if let Some(sig) = user.field_ref_signature.get(&token.row()) {
                return Some((assembly, sig));
            }
        }
        let field = self.registry.field(self.resolve_field_token(user, token)?);
        Some((self.registry.ty(field.declaring_type).assembly, &field.signature))
    }

    /// The native binding keys to try for a method, most specific first.
    ///
    /// The first key is the method's recorded qualified name, which for a
    /// generic instantiation names the concrete type arguments — so
    /// `AppendFormatted<bool>` can bind to a different implementation than
    /// `AppendFormatted<int>` even though generics are otherwise erased.
    pub fn native_keys(&self, method: MethodId) -> [String; 2] {
        let m = self.registry.method(method);
        let declaring = self.registry.ty(m.declaring_type).full_name();
        [
            m.qualified_name.clone(),
            native_key(&declaring, &m.name, &m.signature),
        ]
    }

    /// The value each instance field of `ty` starts at, base-first.
    ///
    /// `ClrObject::new` fills with `Value::Null`, which is only right for a
    /// reference field. Anything that allocates without going through the
    /// interpreter needs these instead, or a field declared `int` reads back
    /// as a null.
    pub fn default_instance_fields(&self, ty: TypeId) -> Vec<Value> {
        let mut chain: Vec<TypeId> = self.registry.base_chain(ty).collect();
        chain.reverse();
        let mut out = Vec::new();
        for owner in chain {
            for field in &self.registry.ty(owner).instance_fields {
                out.push(self.zero_of_field(*field, 0));
            }
        }
        out
    }

    /// The zero of a field, including a struct-typed field, which is a zeroed
    /// struct rather than null: `private RenderHandle _handle;` in a class has
    /// to be readable (`_handle.IsInitialized`) before anything assigns it.
    pub fn zero_of_field(&self, field: FieldId, depth: u32) -> Value {
        let info = self.registry.field(field);
        let zero = self.zero_for(&info.signature);
        if !matches!(zero, Value::Null) || depth > 8 {
            return zero;
        }
        // Resolved in the declaring type's own assembly: a `ValueType` in a
        // signature is a token, meaningful only in the tables that wrote it.
        let ty = if info.field_type.is_valid() {
            info.field_type
        } else {
            let sig = info.signature.unwrap_modifiers();
            if !matches!(sig, TypeSig::ValueType(_) | TypeSig::GenericInst { .. }) {
                return zero;
            }
            let owner = self.registry.ty(info.declaring_type).assembly;
            match self.assembly_opt(owner).and_then(|a| self.resolve_type_sig(a, sig)) {
                Some(t) => t,
                None => return zero,
            }
        };
        let runtime = self.registry.ty(ty);
        if runtime.kind != TypeKind::ValueType || runtime.primitive.is_some() {
            return if runtime.kind == TypeKind::Enum { Value::I32(0) } else { zero };
        }
        let mut fields = Vec::new();
        for owner in self.registry.base_chain(ty).collect::<Vec<_>>().into_iter().rev() {
            for f in &self.registry.ty(owner).instance_fields {
                fields.push(self.zero_of_field(*f, depth + 1));
            }
        }
        if runtime.opaque().is_some() {
            return self.zero_opaque(ty);
        } else if let (Some(n), Some(f)) = (runtime.inline_length, runtime.instance_fields.first()) {
            let element = match self.registry.field(*f).signature.unwrap_modifiers() {
                TypeSig::Var(n) => runtime.generic_args.get(*n as usize).copied(),
                _ => None,
            };
            let zero = element.map_or_else(|| fields[0].clone(), |t| self.zero_of_element(t));
            fields = vec![zero; n as usize];
        }
        if fields.is_empty() {
            // A native value type with no fields (DateTime, TimeSpan) is one slot.
            return Value::I32(0);
        }
        Value::Struct(crate::value::StructRef::new(crate::value::StructValue { type_id: ty, fields }))
    }

    /// The zero of a struct that is only bytes: see [`RuntimeType::opaque`].
    pub(crate) fn zero_opaque(&self, t: TypeId) -> Value {
        let Some((unit, n)) = self.registry.ty(t).opaque() else { return Value::I32(0) };
        let zero = if unit == Primitive::UInt64 { Value::I64(0) } else { Value::I32(0) };
        Value::Struct(crate::value::StructRef::new(crate::value::StructValue { type_id: t, fields: vec![zero; n as usize] }))
    }

    /// What an element of type `t` starts as.
    fn zero_of_element(&self, t: TypeId) -> Value {
        let ty = self.registry.ty(t);
        match ty.primitive.or(ty.underlying) {
            Some(Primitive::Int64 | Primitive::UInt64) => Value::I64(0),
            Some(Primitive::Single | Primitive::Double) => Value::F(0.0),
            Some(Primitive::IntPtr | Primitive::UIntPtr) => Value::NativeInt(0),
            Some(_) => Value::I32(0),
            None if ty.kind == TypeKind::ValueType && !ty.instance_fields.is_empty() => {
                let fields = ty.instance_fields.iter().map(|f| self.zero_of_field(*f, 1)).collect();
                Value::Struct(crate::value::StructRef::new(crate::value::StructValue { type_id: t, fields }))
            }
            None if ty.kind.is_value_like() => Value::I32(0),
            None => Value::Null,
        }
    }

    /// The zero of a field signature, for the kinds a field can hold.
    fn zero_for(&self, sig: &TypeSig) -> Value {
        use rustclr_metadata::TypeSig as T;
        match sig.unwrap_modifiers() {
            T::I8 | T::U8 => Value::I64(0),
            T::R4 | T::R8 => Value::F(0.0),
            T::Boolean | T::Char | T::I1 | T::U1 | T::I2 | T::U2 | T::I4 | T::U4 => {
                Value::I32(0)
            }
            _ => Value::Null,
        }
    }

    /// Loads the portable PDB sitting beside an assembly, if there is one.
    ///
    /// Optional on purpose: debug information is a separate file that may
    /// simply not be there, and a runtime that refused to run without one would
    /// be useless. Returns whether anything was found, so a caller can say
    /// "no source information" rather than silently offering none.
    #[cfg(feature = "std")]
    pub fn load_debug_info(&mut self, assembly: AssemblyId) -> bool {
        let Some(path) = self.assembly(assembly).path.clone() else { return false };
        let pdb_path = path.with_extension("pdb");
        let Ok(bytes) = std::fs::read(&pdb_path) else { return false };
        self.set_debug_info(assembly, &bytes)
    }

    /// Takes a portable PDB's bytes for an assembly -- how a host without a
    /// file system beside the assembly (or with its own) supplies one. A PDB
    /// that will not parse is reported as absent rather than fatal: it is an
    /// aid, and a stale or truncated one should not stop a program running.
    pub fn set_debug_info(&mut self, assembly: AssemblyId, bytes: &[u8]) -> bool {
        match rustclr_metadata::pdb::Pdb::parse(bytes) {
            Ok(pdb) => {
                self.debug_info.insert(assembly, Arc::new(pdb));
                true
            }
            Err(_) => false,
        }
    }

    /// The debug information for an assembly, if any was loaded.
    pub fn debug_info(&self, assembly: AssemblyId) -> Option<&rustclr_metadata::pdb::Pdb> {
        self.debug_info.get(&assembly).map(|p| p.as_ref())
    }

    /// The source line an IL offset of a method belongs to.
    pub fn source_line(&self, method: MethodId, il_offset: u32) -> Option<(String, u32)> {
        let info = self.registry.method(method);
        let pdb = self.debug_info.get(&info.assembly)?;
        let debug = pdb.method(info.token.row())?;
        let (document, line) = debug.line_for(il_offset)?;
        Some((pdb.document(document)?.name.clone(), line))
    }

    /// The name of a local, if the PDB records one.
    pub fn local_name(&self, method: MethodId, index: u16) -> Option<&str> {
        let info = self.registry.method(method);
        self.debug_info.get(&info.assembly)?.method(info.token.row())?.local_name(index)
    }

    /// Every place a breakpoint on `file:line` could go.
    ///
    /// A list rather than one answer, because a line can genuinely belong to
    /// more than one method — a lambda and its enclosing method share lines,
    /// and so do the parts of an `async` state machine. Returning all of them
    /// and letting the caller set a breakpoint at each is what makes a
    /// breakpoint on a lambda work; picking one would silently miss it.
    ///
    /// Empty when the line has no code at all, which is a real answer: an
    /// editor asking about a blank line or a comment should be told the
    /// breakpoint could not be placed rather than have it moved somewhere
    /// nearby without saying so.
    pub fn breakpoints_for_line(&self, file: &str, line: u32) -> Vec<(MethodId, u32)> {
        let mut found = Vec::new();
        for (assembly, pdb) in &self.debug_info {
            let Some(document) = pdb.document_by_suffix(file) else { continue };
            for method in self.registry.iter_methods() {
                if method.assembly != *assembly {
                    continue;
                }
                if !matches!(method.kind, MethodKind::Il(_)) {
                    continue;
                }
                let Some(debug) = pdb.method(method.token.row()) else { continue };
                if let Some(offset) = debug.offset_for_line(document, line) {
                    found.push((method.id, offset));
                }
            }
        }
        found.sort();
        found
    }

    /// Which slot an instance field occupies, in any object that has it.
    ///
    /// The flattened layout is base-first, so a field declared in `T` sits at
    /// the same index in `T` and in every subclass of `T`. That is what makes
    /// this a property of the *field* rather than of a receiver, and what lets
    /// the code generator bake a slot number into compiled code without
    /// knowing what type will arrive.
    pub fn instance_field_slot(&self, field: FieldId) -> Option<usize> {
        let info = self.registry.field(field);
        if info.is_static {
            return None;
        }
        let mut chain: Vec<TypeId> = self.registry.base_chain(info.declaring_type).collect();
        chain.reverse();
        let mut index = 0usize;
        for ty in chain {
            for candidate in &self.registry.ty(ty).instance_fields {
                if *candidate == field {
                    return Some(index);
                }
                index += 1;
            }
        }
        None
    }

    /// Whether a constructor does nothing but chain to `System.Object`'s.
    ///
    /// Three things depend on this and all for one reason: none of them run the
    /// constructor, so a constructor that did any work would silently not
    /// happen. Scalar replacement retires the object entirely, the code
    /// generator's `newobj` allocates without entering a frame, and the
    /// interpreter skips the call chain outright.
    ///
    /// That last one is why this is worth proving rather than assuming. A
    /// `class Node { public int Value; public Node Next; }` has a constructor
    /// Roslyn wrote for it that loads `this`, calls `object`'s constructor and
    /// returns — three instructions, two managed frames and one native call,
    /// three hundred thousand times in the `alloc` benchmark, to do nothing at
    /// all.
    pub fn constructor_does_nothing(&self, ctor: MethodId) -> bool {
        self.trivial_ctor_within(ctor, 8)
    }

    /// The same question, following the constructor chain to its root.
    ///
    /// `Triangle : Shape : object` chains twice before it reaches
    /// `Object::.ctor`, and every link has to do nothing for the whole chain to
    /// do nothing. The depth bound stops a cycle in corrupt metadata becoming a
    /// hang; a hierarchy deeper than that is simply declined.
    fn trivial_ctor_within(&self, ctor: MethodId, fuel: u32) -> bool {
        use crate::opcode::Op;
        if fuel == 0 {
            return false;
        }
        let info = self.registry.method(ctor);
        // A constructor taking arguments is doing something with them, or the
        // arguments would not be there.
        if !info.signature.params.is_empty() {
            return false;
        }
        let MethodKind::Il(body) = &info.kind else {
            return false;
        };
        let Ok(instructions) = crate::opcode::decode_all(&body.il) else {
            return false;
        };
        let assembly = self.assembly(info.assembly);
        let mut saw_base_call = false;
        for ins in &instructions {
            match ins.op {
                Op::Nop | Op::Ldarg0 | Op::Ret => {}
                Op::Call if !saw_base_call => {
                    let Some(token) = ins.operand.as_token() else { return false };
                    let Some(target) = self.resolve_method_token(assembly, token) else {
                        return false;
                    };
                    let owner = self.registry.ty(self.registry.method(target).declaring_type);
                    let reached_the_root = owner.namespace == "System" && owner.name == "Object";
                    if !reached_the_root && !self.trivial_ctor_within(target, fuel - 1) {
                        return false;
                    }
                    saw_base_call = true;
                }
                _ => return false,
            }
        }
        true
    }

    /// Total static-field slots allocated.
    pub fn static_slot_count(&self) -> usize {
        self.statics.lock().len()
    }

    /// Shares this loader's static storage with another.
    ///
    /// What makes two loaders one runtime rather than two.
    pub fn share_statics_with(&mut self, other: &Loader) {
        self.statics = other.statics.clone();
        // A new thread has written no `[ThreadStatic]` yet, whatever the thread
        // that started it had.
        self.thread_values = core::cell::RefCell::new(HashMap::new());
    }

    /// Initial bytes of a field that carries an RVA.
    ///
    /// Roslyn compiles `new int[] { 1, 2, 3 }` into a blob in the image plus a
    /// call to `RuntimeHelpers.InitializeArray`; this is where that blob lives.
    pub fn field_initial_data(&self, assembly: AssemblyId, token: Token) -> Option<&[u8]> {
        self.assemblies
            .get(assembly.index())?
            .field_data
            .get(&token.row())
            .map(|v| v.as_slice())
    }
}

impl Default for Loader {
    fn default() -> Self {
        Self::new()
    }
}

/// Whether a virtual call can arrive at this method. One with a body has to be
/// virtual itself (ECMA-335 II.12.2): EF Core's `DiagnosticsLogger` has a
/// protected `ShouldLog` that calls `IDiagnosticsLogger.ShouldLog`, whose body
/// is the interface's own, and a program's `new string ToString()` is not what
/// `object.ToString()` runs.
fn may_implement(info: &MethodInfo) -> bool {
    // `static T INumberBase<T>.Zero` is no virtual method.
    info.is_virtual() || info.is_static() || !matches!(info.kind, MethodKind::Il(_))
}

/// Structural signature comparison for override and overload matching.
///
/// Parameter *names* and custom modifiers are irrelevant; arity, `this`-ness
/// and the shape of each parameter are what identify a method.
fn signatures_match(a: &MethodSig, b: &MethodSig) -> bool {
    if a.params.len() != b.params.len() || a.has_this != b.has_this || a.generic_param_count != b.generic_param_count {
        return false;
    }
    a.params
        .iter()
        .zip(&b.params)
        .all(|(x, y)| type_sigs_match(x.unwrap_modifiers(), y.unwrap_modifiers()))
}

/// Compares two signature types, treating generic parameters as wildcards
/// because this build erases generics.
fn type_sigs_match(a: &TypeSig, b: &TypeSig) -> bool {
    use TypeSig::*;
    match (a, b) {
        (Var(_) | MVar(_), _) | (_, Var(_) | MVar(_)) => true,
        (SzArray(x), SzArray(y)) => type_sigs_match(x.unwrap_modifiers(), y.unwrap_modifiers()),
        (ByRef(x), ByRef(y)) => type_sigs_match(x.unwrap_modifiers(), y.unwrap_modifiers()),
        (Ptr(x), Ptr(y)) => type_sigs_match(x.unwrap_modifiers(), y.unwrap_modifiers()),
        (GenericInst { definition: d1, .. }, GenericInst { definition: d2, .. }) => d1 == d2,
        _ => a == b,
    }
}

/// The static slots caching `StringComparer`'s six instances, named so no
/// program's field reference can bind to one.
pub const STRING_COMPARER_SLOTS: [&str; 6] = [
    "<Ordinal>",
    "<OrdinalIgnoreCase>",
    "<InvariantCulture>",
    "<InvariantCultureIgnoreCase>",
    "<CurrentCulture>",
    "<CurrentCultureIgnoreCase>",
];

/// Whether a reference names part of the framework rather than a program's
/// own library.
///
/// The framework is supplied by RustBCL natively; loading a real
/// `System.*.dll` from beside a self-contained publish would give the program
/// two of every framework type and bind its `TypeRef`s to the wrong one.
fn is_framework_assembly(name: &str) -> bool {
    name == "mscorlib"
        || name == "netstandard"
        || name == "WindowsBase"
        || name.starts_with("System")
        || name.starts_with("Microsoft.")
}

/// The assemblies a `.deps.json` lists as coming from a package or project —
/// every `targets.<framework>.<library>.runtime` file — except a
/// `runtimepack.*` library, which *is* the framework, published beside a
/// self-contained program.
///
/// The format is JSON; this reads exactly that shape and nothing else, and
/// anything it cannot follow yields an empty list, which leaves the
/// name-based rule in force.
fn package_assemblies_in(text: &str) -> Vec<String> {
    let mut out = Vec::new();
    let mut parser = DepsJson { bytes: text.as_bytes(), at: 0, path: Vec::new(), out: &mut out };
    if parser.value().is_none() {
        return Vec::new();
    }
    out
}

struct DepsJson<'a, 'o> {
    bytes: &'a [u8],
    at: usize,
    path: Vec<String>,
    out: &'o mut Vec<String>,
}

impl DepsJson<'_, '_> {
    fn skip_space(&mut self) {
        while self.at < self.bytes.len() && self.bytes[self.at].is_ascii_whitespace() {
            self.at += 1;
        }
    }

    fn string(&mut self) -> Option<String> {
        self.skip_space();
        if self.bytes.get(self.at) != Some(&b'"') {
            return None;
        }
        self.at += 1;
        let mut out = Vec::new();
        loop {
            match *self.bytes.get(self.at)? {
                b'"' => {
                    self.at += 1;
                    return String::from_utf8(out).ok();
                }
                b'\\' => {
                    // No name or path this reads needs an escape decoded;
                    // the escaped byte is kept so the string ends where it should.
                    out.push(*self.bytes.get(self.at + 1)?);
                    self.at += 2;
                }
                b => {
                    out.push(b);
                    self.at += 1;
                }
            }
        }
    }

    fn value(&mut self) -> Option<()> {
        self.skip_space();
        match *self.bytes.get(self.at)? {
            b'{' => {
                self.at += 1;
                loop {
                    self.skip_space();
                    if self.bytes.get(self.at) == Some(&b'}') {
                        self.at += 1;
                        return Some(());
                    }
                    let key = self.string()?;
                    self.skip_space();
                    if self.bytes.get(self.at) != Some(&b':') {
                        return None;
                    }
                    self.at += 1;
                    self.record(&key);
                    self.path.push(key);
                    self.value()?;
                    self.path.pop();
                    self.skip_space();
                    match self.bytes.get(self.at) {
                        Some(b',') => self.at += 1,
                        Some(b'}') => {}
                        _ => return None,
                    }
                }
            }
            b'[' => {
                self.at += 1;
                loop {
                    self.skip_space();
                    if self.bytes.get(self.at) == Some(&b']') {
                        self.at += 1;
                        return Some(());
                    }
                    self.value()?;
                    self.skip_space();
                    match self.bytes.get(self.at) {
                        Some(b',') => self.at += 1,
                        Some(b']') => {}
                        _ => return None,
                    }
                }
            }
            b'"' => self.string().map(|_| ()),
            _ => {
                // A number, `true`, `false` or `null`.
                let start = self.at;
                while self.at < self.bytes.len() && !matches!(self.bytes[self.at], b',' | b'}' | b']') {
                    self.at += 1;
                }
                (self.at > start).then_some(())
            }
        }
    }

    /// `key` is about to be entered at `self.path`.
    fn record(&mut self, key: &str) {
        let [targets, _framework, library, runtime] = self.path.as_slice() else { return };
        if targets != "targets" || runtime != "runtime" || library.starts_with("runtimepack.") {
            return;
        }
        let file = key.rsplit('/').next().unwrap_or(key);
        if let Some(stem) = file.strip_suffix(".dll") {
            self.out.push(stem.to_string());
        }
    }
}

/// The first constructor argument of an attribute, when it is a string: after
/// a two-byte prolog, its length and its UTF-8.
fn first_string(value: &[u8]) -> Option<&str> {
    let text = match *value.get(2)? {
        short if short < 0x80 => value.get(3..3 + short as usize)?,
        high if high < 0xC0 => {
            let low = *value.get(3)?;
            value.get(4..4 + ((high as usize & 0x3F) << 8 | low as usize))?
        }
        _ => return None,
    };
    core::str::from_utf8(text).ok()
}

/// The full name of the type a custom attribute's constructor belongs to.
/// The size of an element of a `fixed` buffer: C# allows the numbers, `char`
/// and `bool`.
fn fixed_element_size(sig: &TypeSig) -> u32 {
    match sig.unwrap_modifiers() {
        TypeSig::Boolean | TypeSig::I1 | TypeSig::U1 => 1,
        TypeSig::Char | TypeSig::I2 | TypeSig::U2 => 2,
        TypeSig::I4 | TypeSig::U4 | TypeSig::R4 => 4,
        TypeSig::I8 | TypeSig::U8 | TypeSig::R8 => 8,
        _ => 0,
    }
}

/// Notes that `t` is a buffer of `length` elements.
/// What the bytes of a struct without fields are kept as.
pub(crate) fn opaque_unit(size: u32) -> (Primitive, u32) {
    match size {
        n if n % 8 == 0 => (Primitive::UInt64, 8),
        n if n % 4 == 0 => (Primitive::UInt32, 4),
        _ => (Primitive::Byte, 1),
    }
}

fn ty_inline(registry: &mut TypeRegistry, t: TypeId, length: Option<u32>) {
    registry.ty_mut(t).inline_length = length.filter(|n| *n > 0);
}

/// Fills [`LoadedAssembly::nullable`].
fn read_nullable(md: &rustclr_metadata::Metadata<'_>, assembly: &mut LoadedAssembly) -> rustclr_metadata::Result<()> {
    let mut types: Vec<(u32, u8)> = Vec::new();
    for row in 1..=md.row_count(TableId::TypeRef) {
        let of = md.type_ref(row)?;
        if of.namespace == "System.Runtime.CompilerServices" {
            types.extend(NULLABLE.iter().position(|n| *n == of.name).map(|kind| (row, kind as u8)));
        }
    }
    if types.is_empty() {
        return Ok(());
    }
    // The constructor, its kind, and whether it takes an array.
    let mut constructors: Vec<(u32, u8, bool)> = Vec::new();
    for row in 1..=md.row_count(TableId::MemberRef) {
        let member = md.member_ref(row)?;
        if member.class.table() == Some(TableId::TypeRef) {
            if let Some((_, kind)) = types.iter().find(|(t, _)| *t == member.class.row()) {
                constructors.push((row, *kind, member.signature.contains(&0x1D)));
            }
        }
    }
    assembly.nullable_constructors = constructors.iter().map(|(row, _, _)| *row).collect();
    let mut kept: HashMap<Vec<u8>, u32> = HashMap::new();
    for row in 1..=md.row_count(TableId::CustomAttribute) {
        let ca = md.custom_attribute(row)?;
        if ca.constructor.table() != Some(TableId::MemberRef) {
            continue;
        }
        let Some((_, kind, many)) = constructors.iter().find(|(c, _, _)| *c == ca.constructor.row()).copied() else { continue };
        // The prolog, then a byte, or a count of four bytes and the bytes.
        let flags = if many {
            let Some(bytes) = ca.value.get(6..ca.value.len().saturating_sub(2)).filter(|b| b.len() < 256) else { continue };
            match kept.get(bytes) {
                Some(at) => *at,
                None => {
                    let at = 256 + assembly.nullable_flags.len() as u32;
                    assembly.nullable_flags.push(bytes.len() as u8);
                    assembly.nullable_flags.extend_from_slice(bytes);
                    kept.insert(bytes.to_vec(), at);
                    at
                }
            }
        } else {
            ca.value.get(2).copied().unwrap_or(0) as u32
        };
        assembly.nullable.push((ca.parent.raw(), kind, flags));
    }
    assembly.nullable.sort_by_key(|(on, _, _)| *on);
    assembly.nullable.shrink_to_fit();
    Ok(())
}

fn attribute_type_name(md: &rustclr_metadata::Metadata<'_>, constructor: Token) -> Option<String> {
    let class = match constructor.table()? {
        TableId::MemberRef => md.member_ref(constructor.row()).ok()?.class,
        // A `[ThreadStatic]` declared in the same assembly is not the
        // framework's, and is left alone.
        _ => return None,
    };
    match class.table()? {
        TableId::TypeRef => type_ref_full_name(md, class.row()).ok(),
        _ => None,
    }
}

/// The name a `TypeRef` row binds under, nesting included.
///
/// A nested type carries an empty namespace and names its enclosing type
/// through `ResolutionScope`, so `List`1/Enumerator` arrives as a bare
/// `Enumerator` — which would collide with every other `Enumerator` in every
/// other collection. Walking the scope produces `Outer+Nested`, matching the
/// name the runtime registers native nested types under.
fn type_ref_full_name(
    md: &rustclr_metadata::Metadata<'_>,
    row: u32,
) -> rustclr_metadata::Result<String> {
    let tr = md.type_ref(row)?;
    if tr.resolution_scope.table() == Some(TableId::TypeRef) {
        // Bounded by the row count: a scope chain cannot be longer than the
        // table, and a cyclic one would otherwise spin here forever.
        let mut names = vec![tr.name.to_string()];
        let mut scope = tr.resolution_scope;
        for _ in 0..md.row_count(TableId::TypeRef) {
            let Some(TableId::TypeRef) = scope.table() else { break };
            let outer = md.type_ref(scope.row())?;
            names.push(outer.full_name());
            if outer.resolution_scope.table() != Some(TableId::TypeRef) {
                break;
            }
            scope = outer.resolution_scope;
        }
        names.reverse();
        return Ok(names.join("+"));
    }
    Ok(tr.full_name())
}

/// Names the declaring scope of an unresolvable member reference.
///
/// The point is a message a person can act on, so a `TypeRef` is rendered by
/// name rather than as a raw token, and a generic instantiation by the name of
/// its open definition — `List`1` says what is missing, `<generic
/// instantiation>` does not.
fn describe_member_scope(md: &rustclr_metadata::Metadata<'_>, class: Token) -> String {
    match class.table() {
        Some(TableId::TypeRef) => {
            type_ref_full_name(md, class.row()).unwrap_or_else(|_| class.to_string())
        }
        Some(TableId::TypeDef) => md
            .type_def(class.row())
            .map(|t| t.full_name())
            .unwrap_or_else(|_| class.to_string()),
        Some(TableId::TypeSpec) => md
            .type_spec(class.row())
            .ok()
            .and_then(|ts| SignatureParser::new(ts.signature).parse_type_spec().ok())
            .map(|sig| match sig {
                TypeSig::GenericInst { definition, .. } => describe_member_scope(md, definition),
                other => format!("{other:?}"),
            })
            .unwrap_or_else(|| "<generic instantiation>".to_string()),
        _ => class.to_string(),
    }
}

/// Whether a signature names `!n` or `!!n` anywhere inside it.
pub(crate) fn mentions_generic_parameter(sig: &TypeSig) -> bool {
    match sig {
        TypeSig::Var(_) | TypeSig::MVar(_) => true,
        TypeSig::SzArray(inner) | TypeSig::ByRef(inner) | TypeSig::Ptr(inner) => mentions_generic_parameter(inner),
        TypeSig::Modified { inner, .. } => mentions_generic_parameter(inner),
        TypeSig::GenericInst { args, .. } => args.iter().any(mentions_generic_parameter),
        _ => false,
    }
}

/// Replaces `!!n` method type parameters with the instantiation's arguments.
///
/// Only method generics are substituted; `!n` type parameters belong to the
/// declaring type and are left alone.
fn substitute_method_generics(sig: &TypeSig, arguments: &[TypeSig]) -> TypeSig {
    match sig {
        TypeSig::MVar(index) => arguments
            .get(*index as usize)
            .cloned()
            .unwrap_or_else(|| sig.clone()),
        TypeSig::SzArray(inner) => {
            TypeSig::SzArray(Box::new(substitute_method_generics(inner, arguments)))
        }
        TypeSig::ByRef(inner) => {
            TypeSig::ByRef(Box::new(substitute_method_generics(inner, arguments)))
        }
        TypeSig::Ptr(inner) => {
            TypeSig::Ptr(Box::new(substitute_method_generics(inner, arguments)))
        }
        TypeSig::Modified { required, modifier, inner } => TypeSig::Modified {
            required: *required,
            modifier: *modifier,
            inner: Box::new(substitute_method_generics(inner, arguments)),
        },
        TypeSig::GenericInst { definition, is_value_type, args } => TypeSig::GenericInst {
            definition: *definition,
            is_value_type: *is_value_type,
            args: args
                .iter()
                .map(|a| substitute_method_generics(a, arguments))
                .collect(),
        },
        other => other.clone(),
    }
}

/// The element types [`LoadedAssembly::param_defaults`] has for the defaults
/// an attribute holds: a `decimal`'s and a `DateTime`'s.
pub const DECIMAL_CONSTANT: u8 = 0xF0;
pub const DATETIME_CONSTANT: u8 = 0xF1;

/// Decodes a `Constant` table blob into a runtime value.
pub fn decode_constant(element_type: u8, bytes: &[u8]) -> Option<Value> {
    use rustclr_metadata::signature::element_type as et;
    Some(match element_type {
        et::BOOLEAN => Value::I32(*bytes.first()? as i32),
        et::CHAR | et::U2 => Value::I32(u16::from_le_bytes([*bytes.first()?, *bytes.get(1)?]) as i32),
        et::I1 => Value::I32(*bytes.first()? as i8 as i32),
        et::U1 => Value::I32(*bytes.first()? as i32),
        et::I2 => Value::I32(i16::from_le_bytes([*bytes.first()?, *bytes.get(1)?]) as i32),
        et::I4 | et::U4 => {
            let mut b = [0u8; 4];
            b.copy_from_slice(bytes.get(..4)?);
            Value::I32(i32::from_le_bytes(b))
        }
        et::I8 | et::U8 => {
            let mut b = [0u8; 8];
            b.copy_from_slice(bytes.get(..8)?);
            Value::I64(i64::from_le_bytes(b))
        }
        et::R4 => {
            let mut b = [0u8; 4];
            b.copy_from_slice(bytes.get(..4)?);
            Value::F(f32::from_le_bytes(b) as f64)
        }
        et::R8 => {
            let mut b = [0u8; 8];
            b.copy_from_slice(bytes.get(..8)?);
            Value::F(f64::from_le_bytes(b))
        }
        // String constants are materialised on the heap at first use.
        _ => return None,
    })
}

#[cfg(all(test, feature = "std"))]
mod deps_json_tests {
    use super::package_assemblies_in;

    #[test]
    fn packages_are_listed_and_the_runtime_pack_is_not() {
        let text = r#"{
          "runtimeTarget": { "name": ".NETCoreApp,Version=v10.0", "signature": "" },
          "targets": {
            ".NETCoreApp,Version=v10.0/win-x64": {
              "App/1.0.0": { "dependencies": { "Akka": "1.5.75" }, "runtime": { "App.dll": {} } },
              "Akka/1.5.75": { "runtime": { "lib/net6.0/Akka.dll": { "assemblyVersion": "1.5.75.0" } } },
              "System.Configuration.ConfigurationManager/6.0.1": {
                "runtime": { "lib/net6.0/System.Configuration.ConfigurationManager.dll": {} }
              },
              "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.0": {
                "runtime": { "System.Private.CoreLib.dll": {}, "System.Runtime.dll": {} },
                "native": { "coreclr.dll": {} }
              }
            }
          },
          "libraries": { "Akka/1.5.75": { "type": "package", "serviceable": true, "sha512": "x" } }
        }"#;
        let names = package_assemblies_in(text);
        assert_eq!(names, ["App", "Akka", "System.Configuration.ConfigurationManager"]);
    }

    #[test]
    fn what_cannot_be_read_lists_nothing() {
        assert!(package_assemblies_in("{ \"targets\": [").is_empty());
        assert!(package_assemblies_in("").is_empty());
    }
}

/// [`signatures_match`] where a type parameter matches only a type parameter
/// (any index: an override names its own parameters, which may number its
/// base's differently).
fn signatures_match_strict(a: &MethodSig, b: &MethodSig) -> bool {
    a.params.len() == b.params.len()
        && a.has_this == b.has_this
        // `Make<T>(Type)` and `Make<T, U>(Type)` are two methods.
        && a.generic_param_count == b.generic_param_count
        && a.params.iter().zip(&b.params).all(|(x, y)| type_sigs_match_strict(x.unwrap_modifiers(), y.unwrap_modifiers()))
}

fn type_sigs_match_strict(a: &TypeSig, b: &TypeSig) -> bool {
    use TypeSig::*;
    match (a, b) {
        (MVar(x), MVar(y)) => x == y,
        (Var(_), Var(_)) => true,
        (Var(_) | MVar(_), _) | (_, Var(_) | MVar(_)) => false,
        (SzArray(x), SzArray(y)) | (ByRef(x), ByRef(y)) | (Ptr(x), Ptr(y)) => {
            type_sigs_match_strict(x.unwrap_modifiers(), y.unwrap_modifiers())
        }
        (GenericInst { definition: d1, args: a1, .. }, GenericInst { definition: d2, args: a2, .. }) => {
            d1 == d2 && a1.len() == a2.len() && a1.iter().zip(a2).all(|(x, y)| type_sigs_match_strict(x.unwrap_modifiers(), y.unwrap_modifiers()))
        }
        _ => a == b,
    }
}


/// What one token of a dynamic method's IL names (`System.Reflection.Emit`).
#[derive(Debug, Clone)]
pub enum DynamicToken {
    Type(TypeId),
    Method(MethodId),
    /// A method of a construction (`Page<Order>`'s constructor), named as a
    /// `MemberRef`: the row tells the call what the class's `T` is.
    MethodOf(MethodId, TypeId),
    Field(FieldId),
    String(String),
    /// The method being defined: a dynamic method that calls itself.
    Itself,
    /// `TypeBuilder`: the type being defined, its n-th field, its n-th method
    /// (constructors included, in definition order).
    OwnType,
    OwnField(u32),
    OwnMethod(u32),
}

/// A field of a [`DynamicTypeSpec`]. `ty` of `None` is the type being defined.
#[derive(Debug, Clone)]
pub struct DynamicFieldSpec {
    pub name: String,
    pub ty: Option<TypeId>,
    /// `FieldAttributes`.
    pub flags: u16,
}

/// A method (or constructor, `.ctor` / `.cctor`) of a [`DynamicTypeSpec`].
/// A `None` type in the signature or the locals is the type being defined.
#[derive(Debug, Clone)]
pub struct DynamicMemberSpec {
    pub name: String,
    /// `MethodAttributes`.
    pub flags: u16,
    pub return_type: Option<TypeId>,
    pub params: Vec<Option<TypeId>>,
    pub il: Vec<u8>,
    pub max_stack: u16,
    pub locals: Vec<Option<TypeId>>,
    pub init_locals: bool,
    pub clauses: Vec<rustclr_metadata::ExceptionClause>,
}

/// A whole class built at run time by `TypeBuilder` (`System.Reflection.Emit`).
///
/// Every method's IL numbers its tokens in one table shared by the type (row
/// `k` of TypeRef 0x01 / Field 0x04 / MethodDef 0x06 / user string 0x70 is
/// entry `k - 1` of `tokens`), so the type gets one assembly of its own whose
/// row maps say that, like a [`DynamicMethodSpec`].
#[derive(Debug, Clone)]
pub struct DynamicTypeSpec {
    pub name: String,
    pub namespace: String,
    pub parent: Option<TypeId>,
    pub interfaces: Vec<TypeId>,
    pub is_interface: bool,
    pub is_abstract: bool,
    pub is_sealed: bool,
    pub fields: Vec<DynamicFieldSpec>,
    pub methods: Vec<DynamicMemberSpec>,
    /// (name, getter index, setter index) into `methods`.
    pub properties: Vec<(String, Option<u32>, Option<u32>)>,
    pub tokens: Vec<DynamicToken>,
}

/// A method built at run time by `DynamicMethod` + `ILGenerator`.
///
/// The IL refers to members by tokens `ILGenerator` numbered itself: row `k`
/// of table TypeRef (0x01), Field (0x04), MethodDef (0x06) or user string
/// (0x70) is entry `k - 1` of `tokens`. The method gets an assembly of its
/// own whose row maps say exactly that, so the interpreter resolves its
/// tokens through the ordinary path and nothing downstream knows the body
/// was not read from a file.
#[derive(Debug, Clone)]
pub struct DynamicMethodSpec {
    pub name: String,
    pub return_type: TypeId,
    pub params: Vec<TypeId>,
    pub il: Vec<u8>,
    pub max_stack: u16,
    pub locals: Vec<TypeId>,
    pub init_locals: bool,
    pub clauses: Vec<rustclr_metadata::ExceptionClause>,
    pub tokens: Vec<DynamicToken>,
    pub owner: Option<TypeId>,
    /// The method [`Loader::declare_dynamic_method`] made for it.
    pub declared: Option<MethodId>,
}

impl Loader {
    /// Defines a `TypeBuilder` type and returns its id. Logged as registry
    /// growth, like a dynamic method.
    pub fn define_dynamic_type(&mut self, spec: DynamicTypeSpec) -> TypeId {
        self.grow(Growth::DynamicType(Arc::new(spec)))
    }

    fn define_dynamic_type_now(&mut self, spec: &DynamicTypeSpec) -> TypeId {
        let asm_id = AssemblyId(self.assemblies.len() as u32);
        let mut asm = emit_assembly(asm_id);
        let parent = if spec.is_interface { None } else { Some(spec.parent.unwrap_or(self.core.object)) };
        let type_id = self.registry.add_type(RuntimeType {
            id: TypeId::INVALID,
            name: spec.name.clone(),
            namespace: spec.namespace.clone(),
            assembly: asm_id,
            token: Token::new(TableId::TypeDef, 1),
            kind: if spec.is_interface { TypeKind::Interface } else { TypeKind::Class },
            base: parent,
            interfaces: spec.interfaces.clone(),
            instance_fields: parent.map(|b| self.registry.ty(b).instance_fields.clone()).unwrap_or_default(),
            static_fields: Vec::new(),
            methods: Vec::new(),
            properties: Vec::new(),
            vtable: Vec::new(),
            element_type: None,
            underlying: None,
            primitive: None,
            is_abstract: spec.is_abstract || spec.is_interface,
            is_sealed: spec.is_sealed,
            externally_extensible: true,
            generic_param_count: 0,
            generic_args: Vec::new(),
            generic_definition: None,
            cctor: None,
            cctor_state: CctorState::Done,
            before_field_init: true,
            explicit_size: None,
            packing_size: None,
            inline_length: None,
        });
        let own = |t: Option<TypeId>| t.unwrap_or(type_id);
        // Signature types get TypeRef rows of their own, after the generator's.
        let next_row = core::cell::Cell::new(spec.tokens.len() as u32 + 1);
        let sig = |loader: &Loader, asm: &mut LoadedAssembly, t: TypeId| -> TypeSig {
            loader.sig_for_type(t, &mut |t| {
                let row = next_row.replace(next_row.get() + 1);
                asm.type_ref_by_row.insert(row, t);
                Token::new(TableId::TypeRef, row)
            })
        };
        // fields
        let mut field_ids = Vec::with_capacity(spec.fields.len());
        for (n, f) in spec.fields.iter().enumerate() {
            let is_static = f.flags & 0x10 != 0;
            let is_literal = f.flags & 0x40 != 0;
            let ft = own(f.ty);
            let signature = sig(self, &mut asm, ft);
            let slot = if is_static { 0 } else { self.registry.ty(type_id).instance_fields.len() as u32 };
            let id = self.registry.add_field(
                FieldInfo {
                    id: FieldId::INVALID,
                    name: f.name.clone(),
                    declaring_type: type_id,
                    token: Token::new(TableId::Field, n as u32 + 1),
                    signature,
                    field_type: ft,
                    is_static,
                    is_literal,
                    flags: f.flags,
                    slot,
                    offset: None,
                    constant: None,
                },
                asm_id,
            );
            if is_static {
                self.registry.ty_mut(type_id).static_fields.push(id);
            } else {
                self.registry.ty_mut(type_id).instance_fields.push(id);
            }
            field_ids.push(id);
        }
        // methods: ids first, so the token table can name them
        let first_method = self.registry.method_count() as u32;
        let method_id = |n: u32| MethodId(first_method + n);
        let mut string_offsets: HashMap<u32, u32> = HashMap::new();
        let mut spelled: Vec<u32> = Vec::new();
        for (k, token) in spec.tokens.iter().enumerate() {
            let row = k as u32 + 1;
            match token {
                DynamicToken::Type(t) => {
                    asm.type_ref_by_row.insert(row, *t);
                    if self.spell_construction(&mut asm, &next_row, row, *t) {
                        spelled.push(row);
                    }
                }
                DynamicToken::OwnType => {
                    asm.type_ref_by_row.insert(row, type_id);
                }
                DynamicToken::Method(m) => {
                    asm.method_by_row.insert(row, *m);
                }
                DynamicToken::MethodOf(m, of) => {
                    self.name_method_of(&mut asm, &next_row, row, *m, *of);
                }
                DynamicToken::OwnMethod(n) => {
                    asm.method_by_row.insert(row, method_id(*n));
                }
                DynamicToken::Itself => {
                    asm.method_by_row.insert(row, method_id(0));
                }
                DynamicToken::Field(f) => {
                    asm.field_by_row.insert(row, *f);
                }
                DynamicToken::OwnField(n) => {
                    if let Some(f) = field_ids.get(*n as usize) {
                        asm.field_by_row.insert(row, *f);
                    }
                }
                DynamicToken::String(text) => {
                    string_offsets.insert(row, asm.user_strings.len() as u32);
                    push_user_string(&mut asm.user_strings, text);
                }
            }
        }
        let mut infos = Vec::with_capacity(spec.methods.len());
        for (n, m) in spec.methods.iter().enumerate() {
            let is_static = m.flags & method_attributes::STATIC != 0;
            let return_type = match m.return_type {
                Some(t) => sig(self, &mut asm, t),
                None if m.name == ".ctor" || m.name == ".cctor" => TypeSig::Void,
                None => sig(self, &mut asm, type_id),
            };
            let params: Vec<TypeSig> = m.params.iter().map(|t| sig(self, &mut asm, own(*t))).collect();
            let locals: Vec<TypeSig> = m.locals.iter().map(|t| sig(self, &mut asm, own(*t))).collect();
            let mut il = m.il.clone();
            patch_ldstr(&mut il, &string_offsets);
            patch_types(&mut il, &spelled);
            let abstract_ = m.flags & 0x0400 != 0;
            infos.push(MethodInfo {
                id: MethodId(0),
                name: m.name.clone(),
                declaring_type: type_id,
                token: Token::new(TableId::MethodDef, n as u32 + 1),
                assembly: asm_id,
                signature: MethodSig {
                    calling_convention: if is_static { 0 } else { 0x20 },
                    has_this: !is_static,
                    explicit_this: false,
                    generic_param_count: 0,
                    return_type,
                    params,
                    sentinel_at: None,
                },
                flags: m.flags,
                impl_flags: 0,
                kind: if abstract_ {
                    MethodKind::Abstract
                } else {
                    MethodKind::Il(alloc::boxed::Box::new(IlBody {
                        il,
                        max_stack: m.max_stack,
                        locals,
                        init_locals: m.init_locals,
                        exception_clauses: m.clauses.clone(),
                    }))
                },
                vtable_slot: None,
                qualified_name: format!("{}::{}", self.registry.ty(type_id).full_name(), m.name),
                generic_args: Vec::new(),
                param_names: Vec::new(),
            });
        }
        self.assemblies.push(Arc::new(asm));
        for info in infos {
            let id = self.registry.add_method(info);
            let name_is_cctor = self.registry.method(id).name == ".cctor";
            let t = self.registry.ty_mut(type_id);
            t.methods.push(id);
            if name_is_cctor {
                t.cctor = Some(id);
                t.cctor_state = CctorState::NotRun;
            }
        }
        for (name, getter, setter) in &spec.properties {
            let p = self.registry.add_property(name.clone(), type_id, getter.map(method_id), setter.map(method_id));
            self.registry.ty_mut(type_id).properties.push(p);
        }
        // the vtable: the parent's, overridden by name and shape, else new slots
        let mut vtable = match parent {
            Some(b) => {
                let source = self.registry.ty(b).generic_definition.unwrap_or(b);
                self.registry.ty(source).vtable.clone()
            }
            None => Vec::new(),
        };
        for n in 0..spec.methods.len() as u32 {
            let id = method_id(n);
            let m = self.registry.method(id);
            if !m.is_virtual() {
                continue;
            }
            let (name, sig, newslot) = (m.name.clone(), m.signature.clone(), m.flags & method_attributes::NEW_SLOT != 0);
            let existing = if newslot { None } else { self.overridden_slot(type_id, &vtable, &name, &sig, asm_id) };
            let slot = match existing {
                Some(index) => {
                    let before = vtable[index];
                    vtable.iter_mut().filter(|m| **m == before).for_each(|m| *m = id);
                    index
                }
                None => {
                    vtable.push(id);
                    vtable.len() - 1
                }
            };
            self.registry.method_mut(id).vtable_slot = Some(slot as u32);
        }
        self.registry.ty_mut(type_id).vtable = vtable;
        type_id
    }

    /// Defines a dynamic method and returns its id. Logged as registry growth,
    /// so every thread's copy of the loader learns it in the same order.
    ///
    /// A spec without IL declares it: two dynamic methods may call each other,
    /// so one has to be named before it has a body.
    pub fn define_dynamic_method(&mut self, spec: DynamicMethodSpec) -> MethodId {
        MethodId(self.grow(Growth::Dynamic(Arc::new(spec))).index() as u32)
    }

    /// Writes a construction of a framework generic as the TypeSpec a compiler
    /// makes of it: a type token alone says `ValueTuple<,>` or the construction,
    /// and running code needs both. Rows for the names in it follow all others.
    fn spell_construction(&self, asm: &mut LoadedAssembly, next_row: &core::cell::Cell<u32>, row: u32, t: TypeId) -> bool {
        if self.execution_type(t) == t || self.registry.ty(t).generic_definition.is_none() {
            return false;
        }
        let sig = self.spelled(asm, next_row, t);
        asm.type_specs.insert(row, sig);
        true
    }

    fn spelled(&self, asm: &mut LoadedAssembly, next_row: &core::cell::Cell<u32>, t: TypeId) -> TypeSig {
        fn named(asm: &mut LoadedAssembly, next_row: &core::cell::Cell<u32>, t: TypeId) -> Token {
            let row = next_row.replace(next_row.get() + 1);
            asm.type_ref_by_row.insert(row, t);
            Token::new(TableId::TypeRef, row)
        }
        let ty = self.registry.ty(t);
        match (ty.generic_definition, ty.element_type) {
            (Some(open), _) if self.is_framework_type(open) => {
                let definition = named(asm, next_row, open);
                let args = ty.generic_args.iter().map(|a| self.spelled(asm, next_row, *a)).collect();
                TypeSig::GenericInst { definition, is_value_type: ty.is_value_type(), args }
            }
            (_, Some(element)) if ty.kind == TypeKind::SzArray => TypeSig::SzArray(alloc::boxed::Box::new(self.spelled(asm, next_row, element))),
            _ => self.sig_for_type(t, &mut |t| named(asm, next_row, t)),
        }
    }

    /// The row a dynamic method calls a construction's member through.
    fn name_method_of(&self, asm: &mut LoadedAssembly, next_row: &core::cell::Cell<u32>, row: u32, method: MethodId, of: TypeId) {
        asm.method_by_row.insert(row, method);
        asm.member_ref_by_row.insert(row, method);
        if self.spell_construction(asm, next_row, row, of) {
            if self.registry.method(method).name == ".ctor" {
                asm.made_class.insert(row, Token::new(TableId::TypeSpec, row));
            }
        } else {
            asm.member_ref_owner.insert(row, of);
        }
        asm.member_ref_type_args.insert(row, self.registry.ty(of).generic_args.clone());
    }

    fn define_dynamic_now(&mut self, spec: &DynamicMethodSpec) -> MethodId {
        let id = AssemblyId(self.assemblies.len() as u32);
        let me = spec.declared.unwrap_or(MethodId(self.registry.method_count() as u32));
        let mut asm = emit_assembly(id);
        // Tokens: rows 1..=n as numbered by the generator. A string's row is
        // its offset in the #US heap, so ldstr operands are patched below. Types
        // named in signatures get TypeRef rows of their own, after these.
        let next_row = core::cell::Cell::new(spec.tokens.len() as u32 + 1);
        let mut string_offsets: HashMap<u32, u32> = HashMap::new();
        let mut spelled: Vec<u32> = Vec::new();
        for (k, token) in spec.tokens.iter().enumerate() {
            let row = k as u32 + 1;
            match token {
                DynamicToken::Type(t) => {
                    asm.type_ref_by_row.insert(row, *t);
                    if self.spell_construction(&mut asm, &next_row, row, *t) {
                        spelled.push(row);
                    }
                }
                DynamicToken::Method(m) => {
                    asm.method_by_row.insert(row, *m);
                }
                DynamicToken::MethodOf(m, of) => {
                    self.name_method_of(&mut asm, &next_row, row, *m, *of);
                }
                DynamicToken::Itself => {
                    asm.method_by_row.insert(row, me);
                }
                DynamicToken::Field(f) => {
                    asm.field_by_row.insert(row, *f);
                }
                DynamicToken::String(text) => {
                    string_offsets.insert(row, asm.user_strings.len() as u32);
                    push_user_string(&mut asm.user_strings, text);
                }
                // only a TypeBuilder's members have these
                DynamicToken::OwnType | DynamicToken::OwnField(_) | DynamicToken::OwnMethod(_) => {}
            }
        }
        let mut il = spec.il.clone();
        patch_ldstr(&mut il, &string_offsets);
        patch_types(&mut il, &spelled);
        let sig = |loader: &Loader, asm: &mut LoadedAssembly, t: TypeId| -> TypeSig {
            loader.sig_for_type(t, &mut |t| {
                let row = next_row.replace(next_row.get() + 1);
                asm.type_ref_by_row.insert(row, t);
                Token::new(TableId::TypeRef, row)
            })
        };
        let return_type = sig(self, &mut asm, spec.return_type);
        let params: Vec<TypeSig> = spec.params.iter().map(|t| sig(self, &mut asm, *t)).collect();
        let locals: Vec<TypeSig> = spec.locals.iter().map(|t| sig(self, &mut asm, *t)).collect();
        let declaring = spec.owner.unwrap_or(self.core.object);
        let signature = MethodSig {
            calling_convention: 0,
            has_this: false,
            explicit_this: false,
            generic_param_count: 0,
            return_type,
            params,
            sentinel_at: None,
        };
        let qualified_name = format!("{}::{}", self.registry.ty(declaring).full_name(), spec.name);
        self.assemblies.push(Arc::new(asm));
        let made = MethodInfo {
            id: me,
            name: spec.name.clone(),
            declaring_type: declaring,
            token: Token::new(TableId::MethodDef, 0x00FF_FFFF),
            assembly: id,
            signature,
            flags: rustclr_metadata::method_attributes::STATIC | 0x0006,
            impl_flags: 0,
            kind: match il.is_empty() {
                true => MethodKind::InternalCall,
                false => MethodKind::Il(alloc::boxed::Box::new(IlBody {
                    il,
                    max_stack: spec.max_stack,
                    locals,
                    init_locals: spec.init_locals,
                    exception_clauses: spec.clauses.clone(),
                })),
            },
            vtable_slot: None,
            qualified_name,
            generic_args: Vec::new(),
            param_names: Vec::new(),
        };
        match spec.declared {
            Some(_) => *self.registry.method_mut(me) = made,
            None => {
                let added = self.registry.add_method(made);
                debug_assert_eq!(added, me);
            }
        }
        me
    }

    /// A framework method that has no metadata (`typeof(string).GetMethod
    /// ("Concat", ...)`), as an internal call RustBCL services by name. The
    /// parameters are the types reflection was asked for; class and struct
    /// parameters are typed `object`, which is what the native keys of most
    /// such methods spell, and the arity key catches the rest.
    pub fn framework_method(&mut self, type_id: TypeId, name: &str, params: &[TypeId], instance: bool) -> MethodId {
        let mut named = |_t: TypeId| Token::new(TableId::TypeRef, 0);
        let params: Vec<TypeSig> = params
            .iter()
            .map(|t| match self.sig_for_type(*t, &mut named) {
                TypeSig::Class(_) | TypeSig::ValueType(_) => TypeSig::Object,
                other => other,
            })
            .collect();
        let signature = MethodSig {
            calling_convention: if instance { 0x20 } else { 0 },
            has_this: instance,
            explicit_this: false,
            generic_param_count: 0,
            return_type: TypeSig::Object,
            params,
            sentinel_at: None,
        };
        let declaring = self.registry.ty(type_id).full_name();
        let qualified = crate::naming::native_key_typed(&declaring, name, &signature);
        self.intern_internal_call(type_id, name, signature, qualified, self.bcl)
    }

    /// Gives a natively implemented type the members reflection lists. Once a
    /// type; they are not on the type itself, where dispatch would find them.
    pub fn describe_enum(&mut self, type_id: TypeId, members: Vec<(String, i64)>) {
        if self.registry.ty(type_id).static_fields.is_empty() {
            self.grow(Growth::Enum { type_id, members: Arc::new(members) });
        }
    }

    pub fn describe_framework_type(&mut self, type_id: TypeId, members: Vec<FrameworkMember>) {
        if !self.framework_members.contains_key(&type_id) {
            self.grow(Growth::Members { type_id, members: Arc::new(members) });
        }
    }

    /// The methods and constructors [`Self::describe_framework_type`] gave a
    /// type; `None` if nothing has described it.
    pub fn framework_members(&self, type_id: TypeId) -> Option<&[MethodId]> {
        self.framework_members.get(&type_id).map(|m| &**m)
    }

    /// Whether [`Self::describe_framework_type`] made this method.
    pub fn is_described(&self, method: MethodId) -> bool {
        self.framework_tokens == Some(self.registry.method(method).assembly)
    }

    fn describe_framework_type_now(&mut self, type_id: TypeId, members: &[FrameworkMember]) {
        if self.framework_members.contains_key(&type_id) {
            return;
        }
        let tokens = match self.framework_tokens {
            Some(id) => id,
            None => {
                let id = AssemblyId(self.assemblies.len() as u32);
                self.assemblies.push(Arc::new(emit_assembly(id)));
                self.framework_tokens = Some(id);
                id
            }
        };
        let mut listed = Vec::with_capacity(members.len());
        let mut halves: Vec<(String, MethodId)> = Vec::new();
        for member in members {
            // A signature names types by token, and a token means something in
            // one assembly. In the one these have, the row is the type.
            let mut named = Vec::new();
            let mut sig = |loader: &Self, t: TypeId| {
                loader.sig_for_type(t, &mut |t| {
                    named.push(t);
                    Token::new(TableId::TypeRef, t.0 + 1)
                })
            };
            let params: Vec<TypeSig> = member.params.iter().map(|p| sig(self, p.ty)).collect();
            let return_type = sig(self, member.returns);
            let framework = Arc::make_mut(&mut self.assemblies[tokens.index()]);
            for t in named {
                framework.type_ref_by_row.insert(t.0 + 1, t);
            }
            const PUBLIC: u16 = 0x6;
            const HIDE_BY_SIG: u16 = 0x80;
            const SPECIAL_NAME: u16 = 0x800;
            let token = Token::new(TableId::MemberRef, self.registry.method_count() as u32 + 1);
            for (n, p) in member.params.iter().enumerate() {
                let at = (token.row(), n as u16);
                if p.is_params {
                    framework.param_arrays.insert(at);
                }
                if let Some(default) = &p.default {
                    const OPTIONAL: u16 = 0x10;
                    framework.param_flags.insert(at, OPTIONAL);
                    framework.param_defaults.insert(at, default.clone());
                }
            }
            if !member.generic.is_empty() {
                framework.generic_param_names.insert(token.raw(), member.generic.clone());
            }
            let special = member.property.is_some() || member.name.starts_with("op_") || member.name == ".ctor";
            let id = self.registry.add_method(MethodInfo {
                id: MethodId::INVALID,
                name: member.name.clone(),
                declaring_type: type_id,
                token,
                assembly: tokens,
                param_names: member.params.iter().map(|p| p.name.clone()).collect(),
                generic_args: Vec::new(),
                qualified_name: member.key.clone(),
                signature: MethodSig {
                    calling_convention: if member.instance { 0x20 } else { 0 } | if member.generic.is_empty() { 0 } else { 0x10 },
                    has_this: member.instance,
                    explicit_this: false,
                    generic_param_count: member.generic.len() as u32,
                    return_type,
                    params,
                    sentinel_at: None,
                },
                flags: PUBLIC | HIDE_BY_SIG | if special { SPECIAL_NAME } else { 0 } | if member.instance { 0 } else { method_attributes::STATIC },
                impl_flags: method_impl_attributes::INTERNAL_CALL,
                kind: MethodKind::InternalCall,
                vtable_slot: None,
            });
            listed.push(id);
            if let Some(property) = &member.property {
                halves.push((property.clone(), id));
            }
        }
        // The getter comes first, its setter right behind it.
        let mut halves = halves.into_iter().peekable();
        while let Some((name, getter)) = halves.next() {
            let setter = halves.next_if(|(n, m)| *n == name && self.registry.method(*m).name.starts_with("set_")).map(|(_, m)| m);
            self.registry.add_property(name, type_id, Some(getter), setter);
        }
        self.framework_members.insert(type_id, listed);
    }

    /// Whether a generic method's own parameter stands in a type.
    fn has_method_parameter(&self, t: TypeId) -> bool {
        let ty = self.registry.ty(t);
        matches!(self.parameter_owner(t), Some(ParameterOwner::Method(_))) || ty.element_type.into_iter().chain(ty.generic_args.iter().copied()).any(|a| self.has_method_parameter(a))
    }

    /// The signature type that names `t`; `named` gives a class or value type
    /// a token.
    pub fn sig_for_type(&self, t: TypeId, named: &mut dyn FnMut(TypeId) -> Token) -> TypeSig {
        let core = &self.core;
        if t == core.void {
            return TypeSig::Void;
        }
        if t == core.object {
            return TypeSig::Object;
        }
        if t == core.string {
            return TypeSig::String;
        }
        let ty = self.registry.ty(t);
        if let Some(ParameterOwner::Method(_)) = self.parameter_owner(t) {
            return TypeSig::MVar(ty.token.row() - 1);
        }
        if let Some(p) = ty.primitive {
            return match p {
                Primitive::Boolean => TypeSig::Boolean,
                Primitive::Char => TypeSig::Char,
                Primitive::SByte => TypeSig::I1,
                Primitive::Byte => TypeSig::U1,
                Primitive::Int16 => TypeSig::I2,
                Primitive::UInt16 => TypeSig::U2,
                Primitive::Int32 => TypeSig::I4,
                Primitive::UInt32 => TypeSig::U4,
                Primitive::Int64 => TypeSig::I8,
                Primitive::UInt64 => TypeSig::U8,
                Primitive::Single => TypeSig::R4,
                Primitive::Double => TypeSig::R8,
                Primitive::IntPtr => TypeSig::IntPtr,
                Primitive::UIntPtr => TypeSig::UIntPtr,
                Primitive::Void => TypeSig::Void,
            };
        }
        if ty.kind == TypeKind::SzArray {
            if let Some(element) = ty.element_type {
                return TypeSig::SzArray(alloc::boxed::Box::new(self.sig_for_type(element, named)));
            }
        }
        if ty.token.table() == Some(TableId::GenericParam) {
            return TypeSig::Var(ty.token.row() - 1);
        }
        if ty.kind == TypeKind::Pointer {
            if let Some(element) = ty.element_type {
                return TypeSig::ByRef(alloc::boxed::Box::new(self.sig_for_type(element, named)));
            }
        }
        if let Some(open) = ty.generic_definition.filter(|_| self.has_method_parameter(t)) {
            let definition = named(open);
            let args = ty.generic_args.iter().map(|a| self.sig_for_type(*a, named)).collect();
            return TypeSig::GenericInst { definition, is_value_type: ty.is_value_type(), args };
        }
        let token = named(t);
        if ty.is_value_type() { TypeSig::ValueType(token) } else { TypeSig::Class(token) }
    }
}

/// Appends one entry to a #US heap: compressed length, UTF-16LE, final byte.
fn emit_assembly(id: AssemblyId) -> LoadedAssembly {
    LoadedAssembly {
        id,
        name: format!("RefEmit_{}", id.0),
        version: "0.0.0.0".into(),
        module_name: "RefEmit_InMemoryManifestModule".into(),
        #[cfg(feature = "std")]
        path: None,
        location: None,
        user_strings: vec![0],
        type_by_row: RowMap::new(),
        method_by_row: RowMap::new(),
        field_by_row: RowMap::new(),
        type_ref_by_row: RowMap::new(),
        missing_type_refs: HashMap::new(),
        late: None,
        member_ref_by_row: RowMap::new(),
        property_by_row: RowMap::new(),
        call_sites: HashMap::new(),
        field_ref_by_row: RowMap::new(),
        field_ref_signature: RowMap::new(),
        method_spec_by_row: RowMap::new(),
        method_spec_open: RowMap::new(),
        unresolved_members: HashMap::new(),
        resources: Vec::new(),
        unresolved_method_shapes: HashMap::new(),
        unresolved_method_specs: HashMap::new(),
        method_impls: HashMap::new(),
        overridden_defaults: alloc::collections::BTreeSet::new(),
        method_impl_args: HashMap::new(),
        attributes: HashMap::new(),
        nullable: Vec::new(),
        nullable_flags: Vec::new(),
        nullable_constructors: Vec::new(),
        type_specs: RowMap::new(),
        vector_specs: RowMap::new(),
        interface_specs: HashMap::new(),
        base_specs: HashMap::new(),
        param_defaults: HashMap::new(),
            field_strings: HashMap::new(),
        param_rows: HashMap::new(),
        type_flags: RowMap::new(),
        param_flags: HashMap::new(),
        native: None,
        generic_param_names: HashMap::new(),
        generic_param_flags: HashMap::new(),
        accessors: HashMap::new(),
        generic_param_constraints: HashMap::new(),
        param_arrays: Default::default(),
        extension_methods: HashMap::new(),
        flags_enums: HashMap::new(),
        from_memory: false,
        state_machines: HashMap::new(),
            debugger_displays: HashMap::new(),
            debugger_hidden: Vec::new(),
        generic_instances: HashMap::new(),
        member_ref_owner: RowMap::new(),
        member_ref_open_class: RowMap::new(),
        method_spec_refs: RowMap::new(),
        made_class: HashMap::new(),
        interface_class: HashMap::new(),
        md_array_refs: RowMap::new(),
        member_ref_type_args: RowMap::new(),
        field_data: HashMap::new(),
        entry_point: None,
        references: Vec::new(),
    }
}

/// Rewrites `ldstr` operands from the generator's row to the string's offset
/// in the assembly's #US heap.
fn patch_ldstr(il: &mut [u8], string_offsets: &HashMap<u32, u32>) {
    if string_offsets.is_empty() {
        return;
    }
    if let Ok(instructions) = crate::opcode::decode_all(il) {
        for ins in instructions {
            if ins.op != crate::opcode::Op::Ldstr {
                continue;
            }
            let at = ins.offset as usize + ins.length as usize - 4;
            let Some(bytes) = il.get(at..at + 4) else { continue };
            let raw = u32::from_le_bytes([bytes[0], bytes[1], bytes[2], bytes[3]]);
            if let Some(off) = string_offsets.get(&(raw & 0x00FF_FFFF)) {
                il[at..at + 4].copy_from_slice(&(0x7000_0000 | off).to_le_bytes());
            }
        }
    }
}

/// Type tokens whose row is a TypeSpec, not a TypeRef.
fn patch_types(il: &mut [u8], spelled: &[u32]) {
    if spelled.is_empty() {
        return;
    }
    if let Ok(instructions) = crate::opcode::decode_all(il) {
        for ins in instructions {
            let Some(token) = ins.operand.as_token() else { continue };
            if token.table() == Some(TableId::TypeRef) && spelled.contains(&token.row()) {
                il[ins.offset as usize + ins.length as usize - 1] = 0x1B;
            }
        }
    }
}

fn push_user_string(heap: &mut Vec<u8>, text: &str) {
    let units: Vec<u16> = text.encode_utf16().collect();
    let len = units.len() * 2 + 1;
    if len < 0x80 {
        heap.push(len as u8);
    } else if len < 0x4000 {
        heap.push(0x80 | (len >> 8) as u8);
        heap.push(len as u8);
    } else {
        heap.extend_from_slice(&(0xC000_0000u32 | len as u32).to_be_bytes());
    }
    let mut special = 0u8;
    for u in units {
        if u >= 0x80 || (u < 0x20 && u != 0) || u == 0x27 || u == 0x2D || u == 0x7F {
            special = 1;
        }
        heap.extend_from_slice(&u.to_le_bytes());
    }
    heap.push(special);
}

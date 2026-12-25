//! What compiled code asks of the runtime: allocation, fields, statics,
//! dispatch and safe points.
//!
//! Compiled code does not read the heap's memory. What it needs of the runtime
//! it gets by calling one of the `extern "C"` functions here, passing the
//! [`AllocSink`] its caller handed it. Handing the interpreter a whole
//! instruction is in [`crate::host`].
//!
//! # Why a collection cannot surprise compiled code
//!
//! Three facts, and the design needs all three:
//!
//! 1. **`Heap::alloc` does not collect.** It allocates and records pressure. A
//!    collection happens where the runtime asks for one -- between two
//!    interpreted instructions, or at a compiled method's safe point -- never
//!    underneath an allocation.
//!
//! 2. **Every compiled frame is scanned at a safe point.** Each frame that can
//!    lead to one links a [`FrameRecord`] to its caller's, and [`safepoint`]
//!    reads every word of every one of them: locals, spilled stack slots,
//!    struct words, outgoing arguments, the registers a frame saved for its
//!    caller. A word that is a valid handle is a root. Keeping an object
//!    because an integer happens to look like its handle costs memory, never
//!    correctness.
//!
//! 3. **The collector never moves anything**, so a pointer into an array's
//!    storage stays good for as long as the array is alive -- and what keeps
//!    it alive is fact 2, which counts a pointer into it as a reference.
//!
//! # Arrays
//!
//! An array in compiled code is the address of its [`Descriptor`]: where the
//! elements are and how many. There is exactly one per array per call from the
//! interpreter, so two of them are equal when the arrays are, and it carries
//! the handle, so an array becomes an `object` with one load.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::sigs::Types;
use rustclr_core::gc::{Handle, SharedHeap};
use rustclr_core::{
    ArrayStorage, ClrArray, ClrBox, ClrDelegate, ClrObject, ClrString, ExecutionError, FieldId, Interpreter, Loader,
    Primitive, TypeId, Value,
};
use rustclr_metadata::{Token, TypeSig};

// Traps: why compiled code stopped. Written to `AllocSink::trap`, by emitted
// code or by a helper, and read by the tier once the outermost call returns.
pub const TRAP_INDEX: i64 = 1;
pub const TRAP_MEMORY: i64 = 2;
pub const TRAP_STACK: i64 = 3;
/// A receiver no compiled dispatch covers: the hierarchy analysis was wrong.
pub const TRAP_DISPATCH: i64 = 5;
pub const TRAP_NULL: i64 = 6;
pub const TRAP_DIVIDE_BY_ZERO: i64 = 7;
pub const TRAP_OVERFLOW: i64 = 8;
/// A field or an array that does not hold what its declared type says.
pub const TRAP_SHAPE: i64 = 9;
/// A `castclass` that failed; [`AllocSink::failed_cast`] says which.
pub const TRAP_CAST: i64 = 10;
/// The interpreter raised it, and [`AllocSink::pending`] says what it was.
pub const TRAP_PENDING: i64 = 11;
/// The program asked to end. Nothing catches this.
pub const TRAP_EXIT: i64 = 12;
/// A method found too little stack to start with, and did nothing. Whoever
/// called it may have the interpreter make the call instead, which keeps its
/// frames elsewhere.
pub const TRAP_DEEP: i64 = 13;

/// The primitive elements compiled code allocates arrays of. `newarr` passes
/// the index; [`ELEMENT_REF`] and up is a reference array of the class
/// numbered `kind - ELEMENT_REF`.
pub const ELEMENTS: [Primitive; 12] = [
    Primitive::Int32,
    Primitive::Double,
    Primitive::Boolean,
    Primitive::SByte,
    Primitive::Byte,
    Primitive::Int16,
    Primitive::UInt16,
    Primitive::Char,
    Primitive::UInt32,
    Primitive::Int64,
    Primitive::UInt64,
    Primitive::Single,
];
pub const ELEMENT_REF: i64 = 16;

/// The kind `newarr` passes for a primitive element type.
pub fn element_kind_of(primitive: Primitive) -> Option<i64> {
    ELEMENTS.iter().position(|p| *p == primitive).map(|i| i as i64)
}

/// How a value crosses between a heap slot and compiled code. A struct is
/// [`KIND_STRUCT`] plus its layout's number, and crosses through memory.
pub const KIND_I4: i64 = 0;
pub const KIND_I8: i64 = 1;
pub const KIND_R8: i64 = 2;
pub const KIND_REF: i64 = 3;
/// A handle in the heap, a descriptor's address in compiled code. Plus zero for
/// an array of references, or one and its place in [`ELEMENTS`] for another.
pub const KIND_ARRAY: i64 = 4;
/// The word of a [`KIND_I8`], for a native int.
pub const KIND_NATIVE: i64 = 24;
pub const KIND_STRUCT: i64 = 32;
/// Not a word at all: a [`Value`] in the method's hosted frame.
pub const KIND_OPAQUE: i64 = -1;

pub fn is_array(kind: i64) -> bool {
    (KIND_ARRAY..=KIND_ARRAY + ELEMENTS.len() as i64).contains(&kind)
}

/// Which elements an array of this resolved type has, counted as in
/// [`KIND_ARRAY`].
pub fn element_code(element: &TypeSig) -> u8 {
    let primitive = match element {
        TypeSig::I4 => Primitive::Int32,
        TypeSig::R8 => Primitive::Double,
        TypeSig::Boolean => Primitive::Boolean,
        TypeSig::I1 => Primitive::SByte,
        TypeSig::U1 => Primitive::Byte,
        TypeSig::I2 => Primitive::Int16,
        TypeSig::U2 => Primitive::UInt16,
        TypeSig::Char => Primitive::Char,
        TypeSig::U4 => Primitive::UInt32,
        TypeSig::I8 => Primitive::Int64,
        TypeSig::U8 => Primitive::UInt64,
        TypeSig::R4 => Primitive::Single,
        _ => return 0,
    };
    element_kind_of(primitive).map_or(0, |kind| kind as u8 + 1)
}

/// An array as compiled code sees it.
#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Descriptor {
    pub data: i64,
    pub length: i64,
    pub handle: i64,
    /// Bytes of element storage, so an address inside it can be recognised.
    pub extent: i64,
}

pub const DESC_DATA: i32 = 0;
pub const DESC_LENGTH: i32 = 8;
pub const DESC_HANDLE: i32 = 16;

/// Where an array's elements are, how many there are, and their total size.
///
/// `None` for an array of structs, which is not flat storage at all.
fn storage_extent(storage: &ArrayStorage) -> Option<(i64, i64, i64)> {
    fn of<T>(v: &[T]) -> Option<(i64, i64, i64)> {
        Some((v.as_ptr() as i64, v.len() as i64, core::mem::size_of_val(v) as i64))
    }
    match storage {
        ArrayStorage::Bool(v) => of(v),
        ArrayStorage::I8(v) => of(v),
        ArrayStorage::U8(v) => of(v),
        ArrayStorage::I16(v) => of(v),
        ArrayStorage::U16(v) | ArrayStorage::Char(v) => of(v),
        ArrayStorage::I32(v) => of(v),
        ArrayStorage::U32(v) => of(v),
        ArrayStorage::I64(v) => of(v),
        ArrayStorage::U64(v) => of(v),
        ArrayStorage::F32(v) => of(v),
        ArrayStorage::F64(v) => of(v),
        ArrayStorage::Refs(v) => of(v),
        ArrayStorage::Native(m) => Some((m.base as i64, m.len as i64, m.len as i64)),
        ArrayStorage::Text(t) => {
            let (base, units) = t.extent();
            Some((base as i64, units as i64, units as i64 * 2))
        }
        ArrayStorage::Values(_) => None,
    }
}

/// A class compiled code allocates, or an array's element type.
#[derive(Debug, Clone, PartialEq)]
pub struct Class {
    pub type_id: TypeId,
    /// What a new instance's fields hold, base first.
    pub defaults: Vec<Value>,
    /// `T[]` of it.
    pub array: TypeId,
}

/// `(T[], T)` for each of [`ELEMENTS`].
pub type ElementTypes = [(TypeId, TypeId); ELEMENTS.len()];

/// The receiver types one call site can meet, and what each calls.
#[derive(Debug, Clone, PartialEq, Default)]
pub struct Site {
    /// Type index and call-table index, sorted by the former.
    pub targets: Vec<(u32, u32)>,
}

/// One activation of a compiled method, linked to the one that called it.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct FrameRecord {
    pub parent: *const FrameRecord,
    /// The frame's lowest address, and how many bytes there are to scan.
    pub bottom: i64,
    pub bytes: i64,
}

/// The context one call from the interpreter into compiled code runs in.
///
/// The first five words are read and written by emitted code at the offsets
/// below, which is why the layout is C's. The rest is for the helpers.
///
/// Everything behind it is reached through pointers, and no reference is kept
/// while the interpreter runs: it is the interpreter's own heap and loader, and
/// what it runs may compile another method and add to the tables.
#[repr(C)]
pub struct AllocSink {
    /// The registry's stop flag: another thread wants to collect.
    stop: *const usize,
    /// Set by an allocation that found the heap wanting a collection.
    pressure: usize,
    /// Why compiled code stopped, or zero.
    pub trap: i64,
    /// The lowest stack address a frame may start at.
    pub stack_limit: i64,
    /// Where the frame the tier made for the outermost method is, plus one.
    pub entry_host: i64,

    pub(crate) interp: *mut Interpreter,
    tables: *const Tables,
    /// The arguments as the interpreter passed them, which no frame holds.
    pub(crate) arguments: *const [Value],
    /// The innermost compiled frame, when the interpreter is running.
    pub(crate) record: *const FrameRecord,
    /// What that frame asked for, or where it is if that is not why it stopped.
    pub(crate) callout: *const crate::host::Callout,
    pub(crate) here: crate::trace::Here,
    /// Where a frame keeps the address it returns to, from its top.
    pub(crate) link: i64,
    /// What [`TRAP_PENDING`] stands for.
    pub(crate) pending: Option<ExecutionError>,
    /// The lowest address this thread's own stack may reach.
    pub(crate) host_limit: i64,
    /// How many types the tier has taken into account, and how to tell it that
    /// there are more: something compiled code asked the interpreter to do may
    /// have loaded them, and a call site further on may meet one.
    pub(crate) types_seen: usize,
    pub(crate) tier: (*const (), unsafe fn(*const (), &Loader)),
    /// The first arrays this call has met; one of no handle is free. In here,
    /// so that a call that sees a few allocates nothing: compiled code holds
    /// the addresses, and the sink stays where it is once it is made.
    near: [Descriptor; NEAR],
    /// The others. Boxed, for the same reason.
    arrays: Vec<Box<Descriptor>>,
    /// Position in `arrays` by handle, for the first `indexed` of them.
    index: HashMap<u64, usize>,
    indexed: usize,
    /// The object and the type of the last cast that failed.
    failed_cast: (i64, TypeId),
    /// Memory outside any compiled frame that compiled code keeps references
    /// in: the argument array and the struct buffers of the outermost call.
    scan: [(*const i64, usize); 2],
    scans: usize,
}

pub const SINK_STOP: i32 = 0;
pub const SINK_PRESSURE: i32 = 8;
pub const SINK_TRAP: i32 = 16;
pub const SINK_LIMIT: i32 = 24;
pub const SINK_ENTRY: i32 = 32;

/// What the methods one tier compiles have in common.
#[derive(Default)]
pub struct Tables {
    /// Shared by every method, because a caller and its callee have to mean the
    /// same struct and the same class by a number. Entries are only added.
    pub types: Types,
    pub classes: Vec<Class>,
    pub elements: Option<ElementTypes>,
    /// The code that can run, by the address it starts at.
    pub code: BTreeMap<usize, crate::trace::CodeRange>,
}

/// Arrays described in the sink itself.
const NEAR: usize = 4;

/// Arrays searched one by one before an index is worth building.
const FEW: usize = 8;

impl AllocSink {
    /// # Safety
    ///
    /// `interp` and `tables` have to outlive every use of the sink, and nobody
    /// may hold a reference to either while compiled code runs.
    pub unsafe fn new(interp: *mut Interpreter, tables: *const Tables) -> Self {
        Self {
            // SAFETY: the caller's promise.
            stop: unsafe { (*interp).mutators().stopping_flag() },
            pressure: 0,
            trap: 0,
            stack_limit: 0,
            interp,
            tables,
            arguments: &[],
            record: core::ptr::null(),
            callout: core::ptr::null(),
            here: crate::trace::Here::NOWHERE,
            link: 0,
            pending: None,
            entry_host: 0,
            host_limit: 0,
            types_seen: usize::MAX,
            tier: (core::ptr::null(), |_, _| ()),
            near: [Descriptor { data: 0, length: 0, handle: 0, extent: 0 }; NEAR],
            arrays: Vec::new(),
            index: HashMap::new(),
            indexed: 0,
            failed_cast: (0, TypeId::INVALID),
            scan: [(core::ptr::null(), 0); 2],
            scans: 0,
        }
    }

    // What these answer with is not tied to `self`, so each is used at once
    // and none is held across anything that runs the interpreter.

    fn heap<'x>(&self) -> &'x SharedHeap {
        // SAFETY: see [`Self::new`].
        unsafe { &(*self.interp).heap }
    }

    fn loader<'x>(&self) -> &'x Loader {
        // SAFETY: see [`Self::new`].
        unsafe { &(*self.interp).loader }
    }

    pub(crate) fn types<'x>(&self) -> &'x Types {
        // SAFETY: see [`Self::new`].
        unsafe { &(*self.tables).types }
    }

    pub(crate) fn tables(&self) -> *const Tables {
        self.tables
    }

    fn classes<'x>(&self) -> &'x [Class] {
        // SAFETY: see [`Self::new`].
        unsafe { &(*self.tables).classes }
    }

    /// The full names of the type a cast found and the one it wanted.
    pub fn failed_cast(&self) -> (String, String) {
        let (object, wanted) = self.failed_cast;
        let name = |ty: TypeId| match ty.is_valid() {
            true => self.loader().registry.ty(ty).full_name(),
            false => "System.Object".into(),
        };
        (name(self.type_named(Handle::from_bits(object as u64))), name(wanted))
    }

    /// The type of whatever a handle names.
    fn type_named(&self, handle: Handle) -> TypeId {
        let core = self.loader().core();
        let heap = self.heap();
        heap.with::<ClrObject, _>(handle, |o| o.type_id)
            .or_else(|| heap.with::<ClrBox, _>(handle, |b| b.type_id))
            .or_else(|| heap.with::<ClrArray, _>(handle, |a| a.array_type))
            .or_else(|| heap.with::<ClrString, _>(handle, |_| core.string))
            .or_else(|| heap.with::<ClrDelegate, _>(handle, |_| core.delegate))
            .unwrap_or(TypeId::INVALID)
    }

    /// Has a safe point scan `words` like a frame of its own.
    pub fn scan(&mut self, words: &[i64]) {
        self.scan[self.scans] = (words.as_ptr(), words.len());
        self.scans += 1;
    }

    /// The descriptor of an array: the same address every time for the same
    /// array. `Some(0)` for null, `None` for something that is not an array
    /// compiled code can address.
    ///
    /// `kind` is what the program says is in it. An array that came out of a
    /// native half may be laid out as if nobody knew, and is brought in order.
    pub fn array_of(&mut self, handle: Handle, kind: i64) -> Option<i64> {
        if handle.is_null() {
            return Some(0);
        }
        let bits = handle.to_bits() as i64;
        if let Some(d) = self.near.iter().find(|d| d.handle == bits) {
            return Some(address_of(d));
        }
        if self.arrays.len() <= FEW {
            if let Some(d) = self.arrays.iter().find(|d| d.handle == bits) {
                return Some(address_of(d));
            }
        } else {
            for i in self.indexed..self.arrays.len() {
                self.index.insert(self.arrays[i].handle as u64, i);
            }
            self.indexed = self.arrays.len();
            if let Some(i) = self.index.get(&(bits as u64)) {
                return Some(address_of(&self.arrays[*i]));
            }
        }
        let known = self.heap().with::<ClrArray, _>(handle, |a| storage_extent(&a.storage))?;
        let (data, length, extent) = known.or_else(|| {
            let element = ELEMENTS.get((kind - KIND_ARRAY - 1) as usize).copied();
            self.heap().with_mut::<ClrArray, _>(handle, |a| {
                a.storage.settle(element).then(|| storage_extent(&a.storage))
            })??
        })?;
        Some(self.describe(Descriptor { data, length, handle: bits, extent }))
    }

    fn describe(&mut self, d: Descriptor) -> i64 {
        if let Some(free) = self.near.iter_mut().find(|d| d.handle == 0) {
            *free = d;
            return address_of(free);
        }
        self.arrays.push(Box::new(d));
        address_of(self.arrays.last().expect("just pushed"))
    }

    /// Arrays this call still names.
    pub fn arrays(&self) -> usize {
        self.near.iter().filter(|d| d.handle != 0).count() + self.arrays.len()
    }

    /// Whether less than `margin` bytes of machine stack are left at `here`.
    ///
    /// Emulated code has a stack of its own, which says nothing about this one.
    pub(crate) fn machine_stack_low(&self, here: i64, margin: i64) -> bool {
        self.host_limit != 0 && here - margin < self.host_limit
    }

    /// Asks the next safe point to collect, if the heap wants it.
    pub(crate) fn note_pressure(&mut self) {
        if self.heap().should_collect() {
            self.pressure = 1;
        }
    }

    fn make_object(&mut self, class: usize) -> Option<i64> {
        let class = self.classes().get(class)?;
        let object = ClrObject { type_id: class.type_id, fields: rustclr_core::fields_of(&class.defaults), shown: rustclr_core::types::TypeId::INVALID, monitor: None };
        let handle = self.heap().try_alloc(object)?;
        self.note_pressure();
        Some(handle.to_bits() as i64)
    }

    fn make_array(&mut self, kind: i64, length: usize) -> Option<i64> {
        let (array_type, element_type, storage) = if kind >= ELEMENT_REF {
            let class = self.classes().get((kind - ELEMENT_REF) as usize)?;
            (class.array, class.type_id, ArrayStorage::Refs(vec![Handle::NULL; length]))
        } else {
            // SAFETY: see [`Self::new`].
            let (array, element) = *unsafe { &(*self.tables).elements }.as_ref()?.get(kind as usize)?;
            (array, element, ArrayStorage::zeroed(Some(ELEMENTS[kind as usize]), false, length))
        };
        // Taken before the array moves into the heap: moving a `Vec` does not
        // move what it points at.
        let (data, length, extent) = storage_extent(&storage)?;
        let handle =
            self.heap().try_alloc(ClrArray { array_type, element_type, storage, dimensions: vec![length as u32] })?;
        self.note_pressure();
        Some(self.describe(Descriptor { data, length, handle: handle.to_bits() as i64, extent }))
    }

    /// Lets go of every array none of `live` names, and returns the handles of
    /// the others.
    ///
    /// `live` is every word the frames hold, sorted. An array is named by its
    /// descriptor, by its handle, or by an address inside its elements -- a
    /// `ref int` from `ldelema`, which may be all that is left of it.
    fn prune(&mut self, live: &[i64]) -> Vec<Handle> {
        let mut survivors = Vec::new();
        let mut kept = |d: &Descriptor| {
            let holds = |v: i64| live.binary_search(&v).is_ok();
            let inside = || {
                let at = live.partition_point(|v| *v < d.data);
                live.get(at).is_some_and(|v| *v < d.data + d.extent)
            };
            let keep = holds(address_of(d)) || holds(d.handle) || inside();
            if keep {
                survivors.push(Handle::from_bits(d.handle as u64));
            }
            keep
        };
        for d in self.near.iter_mut().filter(|d| d.handle != 0) {
            if !kept(d) {
                d.handle = 0;
            }
        }
        self.arrays.retain(|d| kept(d));
        self.index.clear();
        self.indexed = 0;
        survivors
    }

    /// Every handle this thread's compiled frames, starting at `record`, keep
    /// alive.
    fn roots(&mut self, record: *const FrameRecord) -> Vec<Handle> {
        let mut live: Vec<i64> = Vec::new();
        for (start, words) in &self.scan[..self.scans] {
            // SAFETY: the tier's own buffers, which outlive the call.
            live.extend_from_slice(unsafe { core::slice::from_raw_parts(*start, *words) });
        }
        let mut current = record;
        while !current.is_null() {
            // SAFETY: each record was written by a prologue whose frame is
            // still active: a frame is only entered from the one its record
            // names, and none of them has returned.
            let frame = unsafe { *current };
            let words = unsafe { core::slice::from_raw_parts(frame.bottom as *const i64, frame.bytes as usize / 8) };
            live.extend_from_slice(words);
            current = frame.parent;
        }
        live.sort_unstable();
        live.dedup();
        let mut roots = self.prune(&live);
        // SAFETY: the interpreter's argument vector, which it keeps until the
        // call returns.
        for value in unsafe { &*self.arguments } {
            value.trace_handles(&mut roots);
        }
        if let Some(ExecutionError::Exception { object, .. }) = &self.pending {
            if !object.is_null() {
                roots.push(*object);
            }
        }
        for word in live {
            let handle = Handle::from_bits(word as u64);
            if !handle.is_null() && self.heap().is_valid(handle) {
                roots.push(handle);
            }
        }
        roots
    }

    /// A value read out of the heap, as compiled code holds it. A struct's
    /// words go to `out` and its address is the answer.
    pub(crate) fn enter_value(&mut self, value: Option<Value>, kind: i64, out: i64) -> i64 {
        let word = match (value, kind) {
            (Some(Value::I32(v)), KIND_I4 | KIND_I8 | KIND_NATIVE) => Some(v as i64),
            (Some(Value::I64(v) | Value::NativeInt(v)), KIND_I8 | KIND_NATIVE) => Some(v),
            // A native half that answers more widely than its signature says.
            (Some(Value::I64(v) | Value::NativeInt(v)), KIND_I4) => Some(v as i32 as i64),
            (Some(Value::F(v)), KIND_R8) => Some(v.to_bits() as i64),
            (Some(Value::I32(v)), KIND_R8) => Some((v as f64).to_bits() as i64),
            (Some(Value::Obj(h)), KIND_REF) => Some(h.to_bits() as i64),
            // A static nobody has written holds this whatever its type, and a
            // null is the zero of every one of them.
            (Some(Value::Null), k) if k < KIND_STRUCT => Some(0),
            (Some(Value::Obj(h)), k) if is_array(k) => self.array_of(h, k),
            (Some(v), k) if k >= KIND_STRUCT && out != 0 => {
                let layout = (k - KIND_STRUCT) as u32;
                match self.types().layouts.get(layout as usize) {
                    Some(l) => {
                        // SAFETY: `out` is an area of the calling frame, sized
                        // for this layout when the method was compiled.
                        let words = unsafe { core::slice::from_raw_parts_mut(out as *mut i64, l.words) };
                        self.types().flatten(layout, &v, words).map(|()| out)
                    }
                    None => None,
                }
            }
            _ => None,
        };
        word.unwrap_or_else(|| {
            self.trap = TRAP_SHAPE;
            0
        })
    }

    /// The other way: a compiled value as a heap slot holds it. For a struct
    /// `word` is the address of its words.
    pub(crate) fn leave_value(&self, word: i64, kind: i64) -> Value {
        match kind {
            KIND_I4 => Value::I32(word as i32),
            KIND_I8 => Value::I64(word),
            KIND_NATIVE => Value::NativeInt(word),
            KIND_R8 => Value::F(f64::from_bits(word as u64)),
            KIND_REF => object(word),
            k if is_array(k) => object(handle_of(word)),
            _ => {
                let layout = (kind - KIND_STRUCT) as u32;
                let words = self.types().layouts[layout as usize].words;
                // SAFETY: a struct value in compiled code is the address of
                // its words, and there are as many as its layout says.
                self.types().rebuild(layout, unsafe { core::slice::from_raw_parts(word as *const i64, words) })
            }
        }
    }
}

fn address_of(d: &Descriptor) -> i64 {
    d as *const Descriptor as i64
}

/// The handle behind an array's descriptor address, or zero for null.
///
/// Sound for exactly the values compiled code holds in an array slot, which
/// are descriptor addresses or zero.
pub fn handle_of(descriptor: i64) -> i64 {
    if descriptor == 0 {
        return 0;
    }
    // SAFETY: see above.
    unsafe { (*(descriptor as *const Descriptor)).handle }
}

fn object(bits: i64) -> Value {
    if bits == 0 { Value::Null } else { Value::Obj(Handle::from_bits(bits as u64)) }
}

/// How a field of this resolved type is stored. `None` when it cannot cross.
pub fn kind_of(sig: &TypeSig) -> Option<i64> {
    use TypeSig as T;
    Some(match sig {
        T::Boolean | T::Char | T::I1 | T::U1 | T::I2 | T::U2 | T::I4 | T::U4 => KIND_I4,
        T::I8 | T::U8 => KIND_I8,
        T::R4 | T::R8 => KIND_R8,
        T::Object => KIND_REF,
        T::SzArray(element) => KIND_ARRAY + element_code(element) as i64,
        T::ValueType(t) => KIND_STRUCT + t.0 as i64,
        _ => return None,
    })
}

// -- the helpers ---------------------------------------------------------------
//
// SAFETY, for all of them: `sink` is the pointer the tier placed in the
// argument array, to a sink that outlives the compiled call. No reference to
// it is held anywhere while compiled code runs.

/// `newobj`'s allocation. Zero, with the trap set, when the heap is full.
pub extern "C" fn alloc_object(sink: *mut AllocSink, class: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    sink.make_object(class as usize).unwrap_or_else(|| {
        sink.trap = TRAP_MEMORY;
        0
    })
}

/// `newarr`: a descriptor's address. A negative length is the program's error,
/// not the heap's, and the emitted code has already told them apart.
pub extern "C" fn alloc_array(sink: *mut AllocSink, kind: i64, length: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    sink.make_array(kind, length as usize).unwrap_or_else(|| {
        sink.trap = TRAP_MEMORY;
        0
    })
}

/// A handle that is an array, as its descriptor's address.
pub extern "C" fn array_of(sink: *mut AllocSink, handle: i64, kind: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    sink.array_of(Handle::from_bits(handle as u64), kind).unwrap_or_else(|| {
        sink.trap = TRAP_SHAPE;
        0
    })
}

/// `ldfld` on a heap object. The emitted code has checked for null.
pub extern "C" fn field_load(sink: *mut AllocSink, receiver: i64, slot: i64, kind: i64, out: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    // A number or a reference is a word already: nothing to copy out first.
    let found = sink.heap().with::<ClrObject, _>(Handle::from_bits(receiver as u64), |o| {
        match (o.fields.get(slot as usize), kind) {
            (Some(Value::Obj(h)), KIND_REF) => Ok(h.to_bits() as i64),
            (Some(Value::Null), KIND_REF) => Ok(0),
            (Some(Value::I32(v)), KIND_I4) => Ok(*v as i64),
            (Some(Value::F(v)), KIND_R8) => Ok(v.to_bits() as i64),
            (value, _) => Err(value.cloned()),
        }
    });
    match found {
        Some(Ok(word)) => word,
        Some(Err(value)) => sink.enter_value(value, kind, out),
        None => sink.enter_value(None, kind, out),
    }
}

/// `stfld` on a heap object, likewise.
pub extern "C" fn field_store(sink: *mut AllocSink, receiver: i64, slot: i64, kind: i64, word: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    let value = sink.leave_value(word, kind);
    let stored = sink.heap().with_mut::<ClrObject, _>(Handle::from_bits(receiver as u64), |o| {
        o.fields.get_mut(slot as usize).map(|f| *f = value).is_some()
    });
    if stored != Some(true) {
        sink.trap = TRAP_SHAPE;
    }
    0
}

/// `ldsfld`. The type's static constructor ran before the method was compiled.
pub extern "C" fn static_load(sink: *mut AllocSink, field: i64, kind: i64, out: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    let value = sink.loader().static_value(FieldId(field as u32));
    sink.enter_value(Some(value), kind, out)
}

pub extern "C" fn static_store(sink: *mut AllocSink, field: i64, kind: i64, word: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    sink.loader().set_static(FieldId(field as u32), sink.leave_value(word, kind));
    0
}

/// The registry index of the receiver's type; -1 for null.
pub extern "C" fn type_of(sink: *mut AllocSink, handle: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    let handle = Handle::from_bits(handle as u64);
    if handle.is_null() {
        return -1;
    }
    sink.heap().with::<ClrObject, _>(handle, |o| o.type_id.index() as i64).unwrap_or(-2)
}

/// `isinst` to a class or interface with metadata: the object, or zero.
///
/// Mostly it is an object with a type of its own, or a boxed value. Strings,
/// arrays and delegates implement nothing a program wrote, but some of what
/// the framework has in C# (`IStructuralComparable`).
pub extern "C" fn is_instance(sink: *mut AllocSink, handle: i64, ty: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    let object = Handle::from_bits(handle as u64);
    if object.is_null() {
        return 0;
    }
    let wanted = TypeId(ty as u32);
    let actual = sink
        .heap()
        .with::<ClrObject, _>(object, |o| o.type_id)
        .or_else(|| sink.heap().with::<ClrBox, _>(object, |b| b.type_id))
        // SAFETY: emitted code passes the running call's sink.
        .or_else(|| unsafe { (*sink.interp).type_of(object) });
    // One another thread made may be of a type this one has not heard of.
    if actual.is_some_and(|t| t.is_valid() && t.index() >= sink.loader().registry.type_count()) {
        // SAFETY: as above.
        unsafe { (*sink.interp).loader.catch_up() };
    }
    match actual {
        Some(t) if t == wanted || sink.loader().registry.is_assignable_to(t, wanted) => handle,
        _ => {
            sink.failed_cast = (handle, wanted);
            0
        }
    }
}

/// `box` of a value type.
pub extern "C" fn make_box(sink: *mut AllocSink, word: i64, kind: i64, ty: i64) -> i64 {
    // SAFETY: emitted code passes the running call's sink.
    unsafe {
        let value = (*sink).leave_value(word, kind);
        let boxed = (*(*sink).interp).box_value(TypeId(ty as u32), value);
        (*sink).note_pressure();
        boxed.to_bits() as i64
    }
}

/// `unbox.any` to a value type. A trap if that is not what is in the box, or if
/// there is none.
pub extern "C" fn open_box(sink: *mut AllocSink, handle: i64, kind: i64, ty: i64) -> i64 {
    // SAFETY: as above.
    unsafe {
        match (*(*sink).interp).unbox_value(Handle::from_bits(handle as u64), TypeId(ty as u32)) {
            Ok(value) => (*sink).enter_value(Some(value), kind, 0),
            Err(e) => crate::trace::note(sink, e),
        }
    }
}

/// `string.Length` of what the emitted code has checked for null.
pub extern "C" fn string_length(sink: *mut AllocSink, handle: i64) -> i64 {
    let sink = unsafe { &mut *sink };
    sink.heap().with::<ClrString, _>(Handle::from_bits(handle as u64), |s| s.units.len() as i64).unwrap_or(0)
}

/// `s[i]`, likewise. A trap if there is no such character.
pub extern "C" fn string_char(sink: *mut AllocSink, handle: i64, index: i64) -> i64 {
    // SAFETY: emitted code passes the running call's sink.
    unsafe {
        let unit = (*sink)
            .heap()
            .with::<ClrString, _>(Handle::from_bits(handle as u64), |s| s.units.get(index as usize).copied())
            .flatten();
        match unit {
            Some(u) => u as i64,
            None => crate::trace::note(sink, rustclr_core::ExecutionError::index_out_of_range(index, 0)),
        }
    }
}

/// The call-table entry a virtual call on this receiver goes to, as an address
/// in `table`. Zero for a type no entry was made for, which the interpreter
/// then resolves. The emitted code has checked for null.
pub extern "C" fn dispatch(sink: *mut AllocSink, receiver: i64, site: *const Site, table: i64) -> i64 {
    // SAFETY: the site belongs to the running method, which is alive.
    let site = unsafe { &*site };
    let ty = type_of(sink, receiver);
    match site.targets.binary_search_by_key(&ty, |(t, _)| *t as i64) {
        Ok(at) => table + 16 * site.targets[at].1 as i64,
        Err(_) => 0,
    }
}

/// A compiled method's safe point: parks if another thread is collecting, and
/// collects if this call's own allocations asked for it.
///
/// Both halves are needed. Without the first a collecting thread waits for
/// ever on one that is spinning; without the second a program with one thread
/// never collects while compiled code runs, because no other thread is there
/// to ask.
pub extern "C" fn safepoint(sink: *mut AllocSink, record: *const FrameRecord) -> i64 {
    // SAFETY: as above. No reference: `roots` comes back to the sink through
    // the interpreter's list of activations.
    unsafe {
        (*sink).record = record;
        (*(*sink).interp).maybe_collect();
        // Cleared even if the heap still wants a collection: polling again
        // without allocating again would collect the same live set for ever.
        (*sink).pressure = 0;
    }
    0
}

/// [`rustclr_core::NativeActivation::roots`] for a sink.
///
/// # Safety
///
/// `context` is a sink whose compiled frames are all suspended.
pub(crate) unsafe fn activation_roots(context: *mut (), out: &mut Vec<Handle>) {
    // SAFETY: the caller's promise, and nothing holds a reference to the sink
    // while the interpreter runs.
    let sink = unsafe { &mut *(context as *mut AllocSink) };
    let record = sink.record;
    out.extend(sink.roots(record));
}

/// `rem` on two doubles, for the machines that have no instruction for it --
/// which is all of them.
pub extern "C" fn float_rem(a: i64, b: i64) -> i64 {
    (f64::from_bits(a as u64) % f64::from_bits(b as u64)).to_bits() as i64
}

// The rest are for a machine without a floating-point unit.

pub extern "C" fn float_add(a: i64, b: i64) -> i64 {
    (f64::from_bits(a as u64) + f64::from_bits(b as u64)).to_bits() as i64
}
pub extern "C" fn float_sub(a: i64, b: i64) -> i64 {
    (f64::from_bits(a as u64) - f64::from_bits(b as u64)).to_bits() as i64
}
pub extern "C" fn float_mul(a: i64, b: i64) -> i64 {
    (f64::from_bits(a as u64) * f64::from_bits(b as u64)).to_bits() as i64
}
pub extern "C" fn float_div(a: i64, b: i64) -> i64 {
    (f64::from_bits(a as u64) / f64::from_bits(b as u64)).to_bits() as i64
}
/// -1, 0 or 1, and 2 when the two are unordered.
pub extern "C" fn float_order(a: i64, b: i64) -> i64 {
    match f64::from_bits(a as u64).partial_cmp(&f64::from_bits(b as u64)) {
        Some(order) => order as i64,
        None => 2,
    }
}
pub extern "C" fn float_from_int(a: i64) -> i64 {
    (a as f64).to_bits() as i64
}
/// Saturating, NaN as zero, as .NET has done since .NET 9.
pub extern "C" fn float_to_long(a: i64) -> i64 {
    f64::from_bits(a as u64) as i64
}
pub extern "C" fn float_to_int(a: i64) -> i64 {
    f64::from_bits(a as u64) as i32 as i64
}

/// A double rounded to a `float`, which is still a double here.
pub extern "C" fn float_round(a: i64) -> i64 {
    (f64::from_bits(a as u64) as f32 as f64).to_bits() as i64
}

/// An element of a `float[]`, whose 32 bits these are.
pub extern "C" fn float_widen(a: i64) -> i64 {
    (f32::from_bits(a as u32) as f64).to_bits() as i64
}

/// The opposite.
pub extern "C" fn float_narrow(a: i64) -> i64 {
    (f64::from_bits(a as u64) as f32).to_bits() as i64
}

/// `ldstr`, the first time. The handle stays in `cell`: the runtime keeps the
/// string of a literal for as long as it runs.
///
/// # Safety
///
/// Called by emitted code only, with a cell of the running method.
pub unsafe extern "C" fn literal(sink: *mut AllocSink, assembly: i64, token: i64, cell: *mut i64) -> i64 {
    // SAFETY: the caller's promise.
    unsafe {
        match (*(*sink).interp).literal(rustclr_core::AssemblyId(assembly as u32), Token(token as u32)) {
            Ok(handle) => {
                *cell = handle.to_bits() as i64;
                (*sink).note_pressure();
                *cell
            }
            Err(e) => crate::trace::note(sink, e),
        }
    }
}

/// Every address emitted code may call, for [`crate::emulate`], which has to
/// tell a helper from a compiled method.
pub fn helpers() -> [usize; 33] {
    [
        make_box as *const () as usize,
        open_box as *const () as usize,
        string_length as *const () as usize,
        string_char as *const () as usize,
        crate::eh::catch as *const () as usize,
        crate::eh::raise_again as *const () as usize,
        crate::trace::raise as *const () as usize,
        float_round as *const () as usize,
        float_widen as *const () as usize,
        float_narrow as *const () as usize,
        literal as *const () as usize,
        crate::host::interpret as *const () as usize,
        crate::host::leave as *const () as usize,
        alloc_object as *const () as usize,
        alloc_array as *const () as usize,
        array_of as *const () as usize,
        field_load as *const () as usize,
        field_store as *const () as usize,
        static_load as *const () as usize,
        static_store as *const () as usize,
        type_of as *const () as usize,
        is_instance as *const () as usize,
        dispatch as *const () as usize,
        safepoint as *const () as usize,
        float_rem as *const () as usize,
        float_add as *const () as usize,
        float_sub as *const () as usize,
        float_mul as *const () as usize,
        float_div as *const () as usize,
        float_order as *const () as usize,
        float_from_int as *const () as usize,
        float_to_long as *const () as usize,
        float_to_int as *const () as usize,
    ]
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Runs `test` with a sink over a fresh heap.
    fn with_sink(test: impl FnOnce(&mut AllocSink)) {
        let mut interp = Interpreter::new();
        let object = interp.loader.core().object;
        let tables = Tables {
            types: Types::default(),
            classes: vec![Class { type_id: object, defaults: vec![Value::I32(0), Value::Null], array: object }],
            elements: Some([(object, object); ELEMENTS.len()]),
            code: BTreeMap::new(),
        };
        test(&mut unsafe { AllocSink::new(&mut interp, &tables) });
    }

    #[test]
    fn emitted_code_finds_the_fields_where_it_looks() {
        assert_eq!(core::mem::offset_of!(AllocSink, stop), SINK_STOP as usize);
        assert_eq!(core::mem::offset_of!(AllocSink, pressure), SINK_PRESSURE as usize);
        assert_eq!(core::mem::offset_of!(AllocSink, trap), SINK_TRAP as usize);
        assert_eq!(core::mem::offset_of!(AllocSink, stack_limit), SINK_LIMIT as usize);
        assert_eq!(core::mem::offset_of!(AllocSink, entry_host), SINK_ENTRY as usize);
        assert_eq!(core::mem::offset_of!(Descriptor, data), DESC_DATA as usize);
        assert_eq!(core::mem::offset_of!(Descriptor, length), DESC_LENGTH as usize);
        assert_eq!(core::mem::offset_of!(Descriptor, handle), DESC_HANDLE as usize);
    }

    #[test]
    fn an_array_can_be_written_and_read_through_its_descriptor() {
        with_sink(|sink| {
            let address = alloc_array(sink, element_kind_of(Primitive::Int32).unwrap(), 4);
            let d = unsafe { *(address as *const Descriptor) };
            assert_eq!((d.length, d.extent), (4, 16));
            unsafe { *((d.data + 8) as *mut i32) = 7 };
            let stored = sink.heap().with::<ClrArray, _>(Handle::from_bits(d.handle as u64), |a| a.storage.get(2));
            assert_eq!(stored, Some(Some(Value::I32(7))));
        });
    }

    /// `a == b` on two arrays compares two addresses.
    #[test]
    fn an_array_has_one_descriptor_however_often_it_is_met() {
        with_sink(|sink| {
            // Past `FEW`, so both ways of looking one up are asked.
            let made: Vec<i64> = (0..3 * FEW as i64).map(|n| alloc_array(sink, 0, n)).collect();
            for d in &made {
                assert_eq!(array_of(sink, handle_of(*d), KIND_ARRAY + 1), *d);
            }
            assert_eq!(sink.arrays(), made.len(), "looking one up must not add another");
            assert_eq!(array_of(sink, 0, KIND_ARRAY), 0, "null stays null");
        });
    }

    #[test]
    fn pruning_keeps_what_the_frames_name_and_nothing_else() {
        with_sink(|sink| {
            let made: Vec<i64> = (0..4).map(|_| alloc_array(sink, 0, 8)).collect();
            let inside = unsafe { *(made[2] as *const Descriptor) }.data + 12;
            let mut live = vec![made[0], handle_of(made[1]), inside];
            live.sort_unstable();
            let kept = sink.prune(&live);
            let expected: Vec<Handle> = made[..3].iter().map(|d| Handle::from_bits(handle_of(*d) as u64)).collect();
            assert_eq!(kept, expected, "by descriptor, by handle and by element address");
            assert_eq!(sink.arrays(), 3);
        });
    }

    #[test]
    fn a_field_crosses_as_the_kind_it_was_stored_as() {
        with_sink(|sink| {
            let object = alloc_object(sink, 0);
            field_store(sink, object, 0, KIND_I4, -5);
            assert_eq!(field_load(sink, object, 0, KIND_I4, 0), -5);
            field_store(sink, object, 0, KIND_R8, 1.5f64.to_bits() as i64);
            assert_eq!(field_load(sink, object, 0, KIND_R8, 0), 1.5f64.to_bits() as i64);
            field_store(sink, object, 1, KIND_REF, object);
            assert_eq!(field_load(sink, object, 1, KIND_REF, 0), object);
            assert_eq!(sink.trap, 0);
            // A number read as a reference is not one that happens to lead
            // nowhere; it is a fault.
            field_store(sink, object, 0, KIND_I4, 1);
            field_load(sink, object, 0, KIND_REF, 0);
            assert_eq!(sink.trap, TRAP_SHAPE);
        });
    }

    #[test]
    fn dispatch_answers_for_the_types_it_knows() {
        with_sink(|sink| {
            let object = alloc_object(sink, 0);
            let ty = type_of(sink, object) as u32;
            let known = Site { targets: vec![(ty, 3)] };
            assert_eq!(dispatch(sink, object, &known, 1000), 1048);
            assert_eq!(dispatch(sink, object, &Site::default(), 1000), 0);
            assert_eq!(sink.trap, 0, "the interpreter can still answer");
        });
    }

    #[test]
    fn a_scanned_word_keeps_its_object_alive() {
        with_sink(|sink| {
            let object = alloc_object(sink, 0);
            let words = [0, object, 12345];
            let record =
                FrameRecord { parent: core::ptr::null(), bottom: words.as_ptr() as i64, bytes: 8 * words.len() as i64 };
            assert_eq!(sink.roots(&record), vec![Handle::from_bits(object as u64)]);
            assert!(sink.roots(core::ptr::null()).is_empty());
            sink.scan(&words);
            assert_eq!(sink.roots(core::ptr::null()).len(), 1, "the tier's own buffers count too");
        });
    }

    #[test]
    fn soft_floats_answer_as_hardware_does() {
        let b = |f: f64| f.to_bits() as i64;
        assert_eq!(float_add(b(1.5), b(2.25)), b(3.75));
        assert_eq!(float_rem(b(-7.5), b(2.0)), b(-1.5), "the sign follows the dividend");
        assert_eq!(float_order(b(1.0), b(2.0)), -1);
        assert_eq!(float_order(b(f64::NAN), b(2.0)), 2);
        assert_eq!(float_to_int(b(3e9)), i32::MAX as i64);
        assert_eq!(float_to_long(b(f64::NAN)), 0);
        assert_eq!(float_from_int(-3), b(-3.0));
    }
}

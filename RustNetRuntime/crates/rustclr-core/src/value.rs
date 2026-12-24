//! Evaluation-stack values.
//!
//! ECMA-335 III.1.1 defines a deliberately small set of stack types: `int32`,
//! `int64`, `native int`, `F`, `O` (object reference), `&` (managed pointer)
//! and user-defined value types. Everything narrower — `bool`, `char`, `int8`,
//! `int16` and their unsigned forms — is widened to `int32` on load and
//! truncated on store, which is why there is no `Value::I8` here.

use crate::types::TypeId;
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

/// Where a managed pointer (`&`) points.
///
/// Interior pointers are represented structurally rather than as raw addresses.
/// A raw pointer into a GC heap would have to be updated by the collector and
/// could dangle; this form is always safe to resolve and always current.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum ByRef {
    /// A local variable of the frame identified by `frame`.
    Local { frame: u32, index: u32 },
    /// An argument of the frame identified by `frame`.
    Arg { frame: u32, index: u32 },
    /// An instance field of a heap object.
    Field { object: Handle, slot: u32 },
    /// A static field of a type.
    Static { type_id: TypeId, slot: u32 },
    /// An element of a single-dimension array.
    ArrayElement { array: Handle, index: u32 },
    /// A field of a value-type instance that is itself addressed by `base`.
    ///
    /// `p.X` where `p` is a struct in a local has no heap object to point at,
    /// so the pointer is a *path*: the pointer to `p`, plus the field slot.
    /// Composing rather than flattening is what lets `a.b.c` work — and it is
    /// the reason `ByRef` is not `Copy`.
    StructField { base: Box<ByRef>, slot: u32 },
    /// The value inside a box: `this` of a value type's method called on a
    /// boxed instance (ECMA-335 I.8.9.7 -- the method sees a managed pointer
    /// to the boxed value, so `ldflda` on `this` and writes through it work,
    /// and land in the box).
    Boxed { object: Handle },
    /// So many bytes into what `base` refers to: a pointer to a variable that
    /// does not lie in memory laid out in bytes, or a reference that sees it
    /// as another type (`(byte*)&number`, `Unsafe.As<float, int>(ref x)`).
    /// What is read is the byte image the variable's own type has.
    ///
    /// `base` refers to a whole variable, never to bytes of one. Of an array
    /// or a buffer inside a struct it is one element, and the others follow.
    Bytes { base: Box<ByRef>, offset: i32 },
}

/// One evaluation-stack slot.
#[derive(Debug, Clone, PartialEq)]
pub enum Value {
    /// The untyped null reference.
    Null,
    /// `int32`, and every narrower integer widened to it.
    I32(i32),
    /// `int64`.
    I64(i64),
    /// `native int`, the width of a pointer on the target.
    NativeInt(i64),
    /// `F`. The CLR has a single floating stack type; `conv.r4` rounds through
    /// `f32` but the slot stays 64-bit.
    F(f64),
    /// `O`: a reference to a heap object.
    Obj(Handle),
    /// `&`: a managed pointer.
    Ref(ByRef),
    /// An unboxed value-type instance living directly in the slot.
    /// Shared until written ([`StructRef::make_mut`]): copying a struct --
    /// a load, an argument, a field read -- is a reference count, not two
    /// allocations.
    Struct(StructRef),
    /// A method pointer produced by `ldftn` / `ldvirtftn`.
    ///
    /// The second is the construction it is a static method of (`Cache<int>`),
    /// which a method shared by all of them cannot tell; invalid without one.
    FnPtr(crate::types::MethodId, crate::types::TypeId),
    /// An unmanaged pointer: a byte offset into a buffer on the managed heap.
    ///
    /// Not an address. C# reaches for one through `stackalloc` or `fixed`, and
    /// both name memory this runtime already owns — `localloc` allocates a byte
    /// array, and `fixed` pins an existing one — so a pointer can be the pair
    /// (buffer, byte offset) and stay inside the handle table. Arithmetic moves
    /// the offset; nothing here can be made to point at memory the runtime does
    /// not own, which is the property that keeps `unsafe` C# safe underneath.
    ///
    /// This is why [`ByRef`] and this are different things. A `ByRef` is a
    /// *path* to a slot — a local, a field, an element — and cannot be
    /// byte-addressed or advanced past its target. `conv.u` on one produces
    /// this, which is exactly what `fixed` compiles to.
    Ptr(RawPtr),
}

/// An unmanaged pointer: a buffer and a byte offset into it.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct RawPtr {
    /// The array the pointer is into. Null for a null pointer.
    pub buffer: Handle,
    /// Bytes from the start of the buffer. Signed, because pointer arithmetic
    /// may legally step outside a buffer as long as nothing dereferences there.
    pub offset: i64,
}

/// Buffers whose pointers have been turned into numbers, so the number can
/// come back as a pointer: `(nint)p`, `IntPtr` fields, `p + (long)n` --
/// System.Reflection.Metadata keeps every metadata block's start this way.
/// A slot holds the buffer's handle bits; the number is
/// `1 << 61 | slot << 40 | offset`. A full table starts over at slot 1 (the
/// oldest conversions then stop mapping back -- a far-off corner: 4095
/// distinct buffers seen as numbers).
#[cfg(target_has_atomic = "64")]
mod pointer_numbers {
    use core::sync::atomic::{AtomicU64, AtomicUsize, Ordering};
    pub(super) const SLOTS: usize = 4096;
    #[allow(clippy::declare_interior_mutable_const)]
    const EMPTY: AtomicU64 = AtomicU64::new(0);
    pub(super) static TABLE: [AtomicU64; SLOTS] = [EMPTY; SLOTS];
    pub(super) static USED: AtomicUsize = AtomicUsize::new(1);

    /// Stretches of memory that are not ours, which pointers of native
    /// libraries point into: where each starts, and the array that stands for
    /// it. Never given up; [`REGION`] bytes apart at least.
    pub(super) static NATIVE: [(AtomicU64, AtomicU64); 128] = [const { (AtomicU64::new(0), AtomicU64::new(0)) }; 128];
    pub(super) static NATIVE_USED: AtomicUsize = AtomicUsize::new(0);

    pub(super) fn native_of(n: u64) -> Option<(u64, u64)> {
        let base = n & !(super::REGION as u64 - 1);
        NATIVE.iter().take(NATIVE_USED.load(Ordering::Acquire).min(NATIVE.len())).find_map(|(at, bits)| {
            (at.load(Ordering::Relaxed) == base).then(|| (base, bits.load(Ordering::Acquire))).filter(|(_, bits)| *bits != 0)
        })
    }

    pub(super) fn native_base(bits: u64) -> Option<u64> {
        NATIVE.iter().take(NATIVE_USED.load(Ordering::Acquire).min(NATIVE.len())).find_map(|(at, of)| (of.load(Ordering::Relaxed) == bits).then(|| at.load(Ordering::Relaxed)))
    }

    pub(super) fn slot_of(bits: u64) -> usize {
        let used = USED.load(Ordering::Acquire).min(SLOTS);
        for (k, t) in TABLE.iter().enumerate().take(used).skip(1) {
            if t.load(Ordering::Relaxed) == bits {
                return k;
            }
        }
        let mut k = USED.fetch_add(1, Ordering::AcqRel);
        if k >= SLOTS {
            k = 1 + k % (SLOTS - 1);
        }
        TABLE[k].store(bits, Ordering::Release);
        k
    }
}

/// Set once the program has called into a native library.
static NATIVE_MEMORY: core::sync::atomic::AtomicBool = core::sync::atomic::AtomicBool::new(false);

/// Numbers that are addresses may be followed from now on: a native library
/// is about to hand some out. Until then such a number is a mistake, and is
/// refused rather than read.
pub fn allow_native_memory() {
    NATIVE_MEMORY.store(true, core::sync::atomic::Ordering::Relaxed);
}

pub(crate) fn native_memory_allowed() -> bool {
    NATIVE_MEMORY.load(core::sync::atomic::Ordering::Relaxed)
}

/// How much memory of others one array stands for ([`RawPtr::adopt`]): it
/// starts at a multiple of this, and goes on for as much again, for what lies
/// across the end.
pub const REGION: usize = 1 << 30;

impl RawPtr {
    /// Makes `array`, which stands for the memory from `base` on, what
    /// pointers with an address there point into. False when there is no room
    /// for another.
    #[cfg(target_has_atomic = "64")]
    pub fn adopt(base: usize, array: Handle) -> bool {
        use core::sync::atomic::Ordering;
        let n = pointer_numbers::NATIVE_USED.fetch_add(1, Ordering::AcqRel);
        let Some((at, bits)) = pointer_numbers::NATIVE.get(n) else { return false };
        at.store(base as u64, Ordering::Relaxed);
        bits.store(array.to_bits(), Ordering::Release);
        true
    }

    pub const NULL: RawPtr = RawPtr { buffer: Handle::NULL, offset: 0 };

    /// This pointer as a number (`(long)p`): its offset when null, else a
    /// stand-in address that is never 0, keeps the distance between two
    /// pointers into one buffer, and [`RawPtr::from_number`] turns back.
    pub fn to_number(&self) -> i64 {
        if self.is_null() {
            return self.offset;
        }
        #[cfg(target_has_atomic = "64")]
        {
            if let Some(base) = pointer_numbers::native_base(self.buffer.to_bits()) {
                return (base as i64).wrapping_add(self.offset);
            }
            let slot = pointer_numbers::slot_of(self.buffer.to_bits()) as i64;
            (1i64 << 61 | slot << 40).wrapping_add(self.offset)
        }
        #[cfg(not(target_has_atomic = "64"))]
        {
            let base = ((self.buffer.to_bits() as i64) & 0xFF_FFFF_FFFF) << 20 | 1 << 61;
            base.wrapping_add(self.offset)
        }
    }

    /// The pointer a number from [`RawPtr::to_number`] stands for.
    pub fn from_number(n: i64) -> Option<RawPtr> {
        #[cfg(target_has_atomic = "64")]
        {
            if (n >> 61) & 0b111 != 1 {
                let (base, bits) = pointer_numbers::native_of(n as u64)?;
                return Some(RawPtr { buffer: Handle::from_bits(bits), offset: n - base as i64 });
            }
            let slot = ((n >> 40) & 0x1F_FFFF) as usize;
            if slot == 0 || slot >= pointer_numbers::SLOTS {
                return None;
            }
            let bits = pointer_numbers::TABLE[slot].load(core::sync::atomic::Ordering::Acquire);
            if bits == 0 {
                return None;
            }
            Some(RawPtr { buffer: Handle::from_bits(bits), offset: n & 0xFF_FFFF_FFFF })
        }
        #[cfg(not(target_has_atomic = "64"))]
        {
            let _ = n;
            None
        }
    }

    pub fn is_null(&self) -> bool {
        self.buffer.is_null()
    }

    pub fn offset_by(self, bytes: i64) -> RawPtr {
        RawPtr { buffer: self.buffer, offset: self.offset + bytes }
    }
}

/// What a [`Value::Struct`] holds: copy on write.
#[cfg(any(feature = "std", feature = "threads"))]
pub type StructRef = alloc::sync::Arc<StructValue>;
/// What a [`Value::Struct`] holds on a chip without threads: a box, copied
/// in full (no atomics for an `Arc`, and the statics that hold values need
/// them `Send`), behind the same `new` / `make_mut` as the shared version.
#[cfg(not(any(feature = "std", feature = "threads")))]
#[derive(Debug, Clone, PartialEq)]
pub struct StructRef(alloc::boxed::Box<StructValue>);

#[cfg(not(any(feature = "std", feature = "threads")))]
impl StructRef {
    pub fn new(v: StructValue) -> Self {
        StructRef(alloc::boxed::Box::new(v))
    }
    pub fn make_mut(this: &mut Self) -> &mut StructValue {
        &mut this.0
    }
}

#[cfg(not(any(feature = "std", feature = "threads")))]
impl core::ops::Deref for StructRef {
    type Target = StructValue;
    fn deref(&self) -> &StructValue {
        &self.0
    }
}

/// The contents of an unboxed value type.
#[derive(Debug, Clone, PartialEq)]
pub struct StructValue {
    pub type_id: TypeId,
    pub fields: Vec<Value>,
}

impl Value {
    /// The zero value for a freshly initialised slot of unknown type.
    pub const ZERO: Value = Value::I32(0);

    pub fn is_null(&self) -> bool {
        matches!(self, Value::Null) || matches!(self, Value::Obj(h) if h.is_null())
    }

    /// Reads the slot as `int32`, widening `native int` where the CLR allows it.
    pub fn as_i32(&self) -> Option<i32> {
        match self {
            Value::I32(v) => Some(*v),
            Value::NativeInt(v) => Some(*v as i32),
            _ => None,
        }
    }

    pub fn as_i64(&self) -> Option<i64> {
        match self {
            Value::I64(v) => Some(*v),
            Value::I32(v) => Some(*v as i64),
            Value::NativeInt(v) => Some(*v),
            _ => None,
        }
    }

    pub fn as_f64(&self) -> Option<f64> {
        match self {
            Value::F(v) => Some(*v),
            _ => None,
        }
    }

    pub fn as_handle(&self) -> Option<Handle> {
        match self {
            Value::Obj(h) => Some(*h),
            Value::Null => Some(Handle::NULL),
            _ => None,
        }
    }

    pub fn as_byref(&self) -> Option<ByRef> {
        match self {
            Value::Ref(r) => Some(r.clone()),
            _ => None,
        }
    }

    /// Truthiness for `brtrue` / `brfalse`: zero, null and NaN-free zero float
    /// are false.
    pub fn is_truthy(&self) -> bool {
        match self {
            Value::Null => false,
            Value::I32(v) => *v != 0,
            Value::I64(v) => *v != 0,
            Value::NativeInt(v) => *v != 0,
            Value::F(v) => *v != 0.0,
            Value::Obj(h) => !h.is_null(),
            Value::Ref(_) | Value::FnPtr(..) => true,
            Value::Struct(_) => true,
            // A null pointer is false, exactly as `brfalse` on one expects.
            Value::Ptr(p) => !p.is_null() || p.offset != 0,
        }
    }

    /// The stack-type name used in verification errors.
    pub fn kind_name(&self) -> &'static str {
        match self {
            Value::Null => "null",
            Value::I32(_) => "int32",
            Value::I64(_) => "int64",
            Value::NativeInt(_) => "native int",
            Value::F(_) => "F",
            Value::Obj(_) => "O",
            Value::Ref(_) => "&",
            Value::Struct(_) => "value type",
            Value::FnPtr(..) => "method pointer",
            Value::Ptr(_) => "native int",
        }
    }

    /// Object handles reachable from this slot, for GC root scanning.
    pub fn trace_handles(&self, out: &mut Vec<Handle>) {
        match self {
            Value::Obj(h) if !h.is_null() => out.push(*h),
            Value::Ref(ByRef::Field { object, .. }) => out.push(*object),
            Value::Ref(ByRef::ArrayElement { array, .. }) => out.push(*array),
            Value::Ref(ByRef::Boxed { object }) => out.push(*object),
            // A raw pointer roots the buffer it points into. `stackalloc`
            // memory has no other reference anywhere, so without this a
            // collection between the `localloc` and the next write frees it.
            Value::Ptr(p) if !p.is_null() => out.push(p.buffer),
            // A pointer into a struct roots whatever its base roots: the
            // struct may live in a field of a heap object that nothing else
            // on the stack refers to.
            Value::Ref(ByRef::StructField { base, .. } | ByRef::Bytes { base, .. }) => {
                Value::Ref((**base).clone()).trace_handles(out)
            }
            Value::Struct(s) => {
                for f in &s.fields {
                    f.trace_handles(out);
                }
            }
            _ => {}
        }
    }
}

impl core::fmt::Display for Value {
    fn fmt(&self, f: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        match self {
            Value::Null => write!(f, "null"),
            Value::I32(v) => write!(f, "{v}"),
            Value::I64(v) => write!(f, "{v}"),
            Value::NativeInt(v) => write!(f, "{v}n"),
            Value::F(v) => write!(f, "{v}"),
            Value::Obj(h) => write!(f, "{h:?}"),
            Value::Ref(r) => write!(f, "&{r:?}"),
            Value::Struct(s) => write!(f, "struct#{}", s.type_id.0),
            Value::FnPtr(m, _) => write!(f, "fn#{}", m.0),
            Value::Ptr(p) => write!(f, "{:?}+{}", p.buffer, p.offset),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn narrow_integers_are_represented_as_int32() {
        assert_eq!(Value::I32(-1).as_i32(), Some(-1));
        assert_eq!(Value::I32(1).as_i64(), Some(1));
    }

    #[test]
    fn truthiness_matches_brtrue_semantics() {
        assert!(!Value::I32(0).is_truthy());
        assert!(Value::I32(-1).is_truthy());
        assert!(!Value::Null.is_truthy());
        assert!(!Value::Obj(Handle::NULL).is_truthy());
        assert!(!Value::F(0.0).is_truthy());
    }

    #[test]
    fn tracing_finds_handles_nested_in_structs() {
        let inner = Value::Struct(StructRef::new(StructValue {
            type_id: TypeId(1),
            fields: vec![Value::I32(3), Value::Obj(Handle::from_bits(0x1_0000_0001))],
        }));
        let mut out = Vec::new();
        inner.trace_handles(&mut out);
        assert_eq!(out.len(), 1);
    }
}

#[cfg(test)]
mod size_tests {
    use super::*;

    /// Every evaluation-stack slot, every local and every argument is a
    /// `Value`, so its width is multiplied by everything the interpreter does.
    /// It is 24 bytes because `ByRef` is 16 and needs a discriminant beside it.
    ///
    /// This is here because adding `Value::Ptr` looked like it should have cost
    /// something and did not: `RawPtr` is a handle and an offset, 16 bytes, so
    /// it fits in the room `ByRef` had already taken. A future variant that is
    /// wider would widen every slot in the runtime, which is worth failing a
    /// test over rather than discovering in a benchmark.
    #[test]
    fn a_value_stays_three_words() {
        assert_eq!(core::mem::size_of::<ByRef>(), 16);
        assert_eq!(core::mem::size_of::<RawPtr>(), 16);
        assert_eq!(core::mem::size_of::<Value>(), 24);
    }
}

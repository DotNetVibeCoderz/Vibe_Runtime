//! Heap object representations.

use crate::types::{MethodId, Primitive, TypeId};
use crate::value::Value;
use rustclr_gc::{GcObject, Handle, Tracer};
use core::any::Any;

#[allow(unused_imports)]
use crate::prelude::*;

/// An object's fields. Two fit inside the object, which is as many as a list's
/// link, a tree's node or a boxed pair has: one allocation instead of two for
/// the objects a program makes the most of.
pub type Fields = smallvec::SmallVec<[Value; 2]>;

/// A copy of `values` as an object's fields. This is most of `newobj`, so the
/// lengths that need no allocation are taken one by one.
#[inline]
pub fn fields_of(values: &[Value]) -> Fields {
    match values {
        [] => Fields::new(),
        [a, b] => Fields::from_buf([a.clone(), b.clone()]),
        [a] => {
            let mut one = Fields::new();
            one.push(a.clone());
            one
        }
        many => Fields::from_vec(many.to_vec()),
    }
}

/// An instance of a reference type: a type id plus its instance-field slots.
#[derive(Debug)]
pub struct ClrObject {
    pub type_id: TypeId,
    /// The construction an object of one of the framework's own generic
    /// classes is of, which is one class for every `T`: `List<int>`, where
    /// `type_id` is `List<>`. What was made from another object - a list's
    /// enumerator, a dictionary's pair - may have that one's, of the same
    /// arguments; `Interpreter::exact_type_of` answers for both. Invalid for
    /// all other classes, and when nobody knows.
    pub shown: TypeId,
    pub fields: Fields,
    /// Monitor state, for `lock` / `Monitor.Enter`.
    pub monitor: Option<Box<MonitorState>>,
}

#[derive(Debug, Default)]
pub struct MonitorState {
    pub owner_thread: u64,
    pub recursion: u32,
}

impl ClrObject {
    pub fn new(type_id: TypeId, field_count: usize) -> Self {
        Self {
            type_id,
            shown: TypeId::INVALID,
            fields: smallvec::smallvec![Value::Null; field_count],
            monitor: None,
        }
    }
}

impl GcObject for ClrObject {
    fn trace(&self, tracer: &mut Tracer) {
        for f in &self.fields {
            f.trace_handles(tracer.list());
        }
    }

    fn size_hint(&self) -> usize {
        let outside = if self.fields.spilled() { self.fields.capacity() } else { 0 };
        core::mem::size_of::<Self>() + outside * core::mem::size_of::<Value>()
    }

    fn type_name(&self) -> &str {
        "object"
    }

    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

/// Backing storage for an array.
///
/// Arrays of primitives are stored unboxed. A `byte[1_000_000]` costs a
/// megabyte here rather than the 24 MB a `Vec<Value>` would need, which matters
/// on the memory-constrained targets this runtime supports.
#[derive(Debug, Clone)]
pub enum ArrayStorage {
    Bool(Vec<bool>),
    I8(Vec<i8>),
    U8(Vec<u8>),
    I16(Vec<i16>),
    U16(Vec<u16>),
    Char(Vec<u16>),
    I32(Vec<i32>),
    U32(Vec<u32>),
    I64(Vec<i64>),
    U64(Vec<u64>),
    F32(Vec<f32>),
    F64(Vec<f64>),
    /// Reference elements.
    Refs(Vec<Handle>),
    /// Value-type elements, or anything without a specialised representation.
    Values(Vec<Value>),
    /// Bytes this runtime did not allocate: what a native library returned a
    /// pointer to. See [`NativeBytes`].
    Native(NativeBytes),
    /// The characters of a string, for a pointer to them. See [`TextUnits`].
    Text(TextUnits),
}

/// The characters of `owner`, a [`ClrString`], and the NUL behind them, where
/// they are: `fixed (char* p = text)`. A library that fills a string it has
/// just made writes them this way, so they are not a copy.
///
/// They stay where they are while the string lives, which this keeps it doing:
/// room for the NUL is made before the address is taken, and nothing adds to a
/// string a program can see (`StringBuilder`'s own is not one).
#[derive(Debug, Clone, Copy)]
pub struct TextUnits {
    owner: Handle,
    base: usize,
    len: usize,
}

impl TextUnits {
    pub fn of(owner: Handle, text: &mut ClrString) -> Self {
        let len = text.units.len();
        text.units.reserve(1);
        // SAFETY: there is room for one more; it is not counted in.
        unsafe { text.units.as_mut_ptr().add(len).write(0) };
        Self { owner, base: text.units.as_mut_ptr() as usize, len: len + 1 }
    }
    fn bytes(&self) -> NativeBytes {
        NativeBytes { base: self.base, len: self.len * 2 }
    }
    fn get(&self, i: usize) -> Option<u16> {
        // SAFETY: inside the string's units, see above.
        (i < self.len).then(|| unsafe { (self.base as *const u16).add(i).read() })
    }
    fn set(&self, i: usize, unit: u16) -> bool {
        if i >= self.len {
            return false;
        }
        // SAFETY: as in `get`.
        unsafe { (self.base as *mut u16).add(i).write(unit) };
        true
    }
    /// Where they are, and how many (the NUL too).
    pub fn extent(&self) -> (usize, usize) {
        (self.base, self.len)
    }
}

/// A stretch of the address space, read and written as the array of bytes it
/// is. A pointer into memory of a native library is a place in one of these,
/// so everything that works on pointers and spans works there too. Whether
/// something is mapped at an address is known to nobody, here as in .NET: a
/// wrong pointer ends the program.
#[derive(Debug, Clone, Copy)]
pub struct NativeBytes {
    pub base: usize,
    pub len: usize,
}

impl NativeBytes {
    fn at(&self, at: usize, count: usize) -> Option<*mut u8> {
        (at.checked_add(count)? <= self.len).then(|| (self.base + at) as *mut u8)
    }
    fn read(&self, at: usize, out: &mut [u8]) -> bool {
        let Some(from) = self.at(at, out.len()) else { return false };
        // SAFETY: that memory is there is what the program says by reading.
        unsafe { core::ptr::copy_nonoverlapping(from, out.as_mut_ptr(), out.len()) };
        true
    }
    fn write(&self, at: usize, bytes: &[u8]) -> bool {
        let Some(to) = self.at(at, bytes.len()) else { return false };
        // SAFETY: as in `read`.
        unsafe { core::ptr::copy(bytes.as_ptr(), to, bytes.len()) };
        true
    }
}

impl ArrayStorage {
    /// Bytes per element, as the CLR lays the array out.
    ///
    /// This is what turns a raw pointer's byte offset back into an index:
    /// `fixed (int* p = values)` gives a pointer into `values`, `p + 1` moves
    /// it four bytes, and reading through it has to land on element one.
    /// `None` for storage whose elements are not a fixed width of bytes —
    /// references and boxed values — where byte addressing has no meaning.
    pub fn element_width(&self) -> Option<usize> {
        Some(match self {
            ArrayStorage::Bool(_) | ArrayStorage::I8(_) | ArrayStorage::U8(_) | ArrayStorage::Native(_) => 1,
            ArrayStorage::I16(_) | ArrayStorage::U16(_) | ArrayStorage::Char(_) | ArrayStorage::Text(_) => 2,
            ArrayStorage::I32(_) | ArrayStorage::U32(_) | ArrayStorage::F32(_) => 4,
            ArrayStorage::I64(_) | ArrayStorage::U64(_) | ArrayStorage::F64(_) => 8,
            ArrayStorage::Refs(_) | ArrayStorage::Values(_) => return None,
        })
    }

    /// Where the elements are, for native code to read and write. They stay
    /// there for as long as the array lives and is not resized.
    pub fn address(&mut self) -> Option<usize> {
        Some(match self {
            Self::Bool(v) => v.as_mut_ptr() as usize,
            Self::I8(v) => v.as_mut_ptr() as usize,
            Self::U8(v) => v.as_mut_ptr() as usize,
            Self::I16(v) => v.as_mut_ptr() as usize,
            Self::U16(v) | Self::Char(v) => v.as_mut_ptr() as usize,
            Self::I32(v) => v.as_mut_ptr() as usize,
            Self::U32(v) => v.as_mut_ptr() as usize,
            Self::I64(v) => v.as_mut_ptr() as usize,
            Self::U64(v) => v.as_mut_ptr() as usize,
            Self::F32(v) => v.as_mut_ptr() as usize,
            Self::F64(v) => v.as_mut_ptr() as usize,
            Self::Native(m) => m.base,
            Self::Text(t) => t.base,
            Self::Refs(_) | Self::Values(_) => return None,
        })
    }

    /// Copies the bytes from byte offset `at` on into `out`, as little-endian
    /// memory would hold the elements. False when there are not that many, or
    /// the elements are not laid out in bytes.
    pub fn read_raw(&self, at: usize, out: &mut [u8]) -> bool {
        macro_rules! wide {
            ($v:expr, $w:literal) => {{
                if at + out.len() > $v.len() * $w {
                    return false;
                }
                let mut done = 0;
                while done < out.len() {
                    let (n, skip) = ((at + done) / $w, (at + done) % $w);
                    let bytes = $v[n].to_le_bytes();
                    let take = ($w - skip).min(out.len() - done);
                    out[done..done + take].copy_from_slice(&bytes[skip..skip + take]);
                    done += take;
                }
                true
            }};
        }
        match self {
            Self::U8(v) => match v.get(at..at + out.len()) {
                Some(bytes) => {
                    out.copy_from_slice(bytes);
                    true
                }
                None => false,
            },
            Self::I8(v) => wide!(v, 1),
            Self::Bool(v) => match v.get(at..at + out.len()) {
                Some(bytes) => {
                    out.iter_mut().zip(bytes).for_each(|(o, b)| *o = *b as u8);
                    true
                }
                None => false,
            },
            Self::I16(v) => wide!(v, 2),
            Self::U16(v) | Self::Char(v) => wide!(v, 2),
            Self::I32(v) => wide!(v, 4),
            Self::U32(v) => wide!(v, 4),
            Self::F32(v) => wide!(v, 4),
            Self::I64(v) => wide!(v, 8),
            Self::U64(v) => wide!(v, 8),
            Self::F64(v) => wide!(v, 8),
            Self::Native(m) => m.read(at, out),
            Self::Text(t) => t.bytes().read(at, out),
            Self::Refs(_) | Self::Values(_) => false,
        }
    }

    /// Writes `bytes` from byte offset `at` on: [`Self::read_raw`] the other
    /// way round.
    pub fn write_raw(&mut self, at: usize, bytes: &[u8]) -> bool {
        macro_rules! wide {
            ($v:expr, $t:ty, $w:literal) => {{
                if at + bytes.len() > $v.len() * $w {
                    return false;
                }
                let mut done = 0;
                while done < bytes.len() {
                    let (n, skip) = ((at + done) / $w, (at + done) % $w);
                    let mut held = $v[n].to_le_bytes();
                    let take = ($w - skip).min(bytes.len() - done);
                    held[skip..skip + take].copy_from_slice(&bytes[done..done + take]);
                    $v[n] = <$t>::from_le_bytes(held);
                    done += take;
                }
                true
            }};
        }
        match self {
            Self::U8(v) => match v.get_mut(at..at + bytes.len()) {
                Some(to) => {
                    to.copy_from_slice(bytes);
                    true
                }
                None => false,
            },
            Self::I8(v) => wide!(v, i8, 1),
            Self::Bool(v) => match v.get_mut(at..at + bytes.len()) {
                Some(to) => {
                    to.iter_mut().zip(bytes).for_each(|(o, b)| *o = *b != 0);
                    true
                }
                None => false,
            },
            Self::I16(v) => wide!(v, i16, 2),
            Self::U16(v) | Self::Char(v) => wide!(v, u16, 2),
            Self::I32(v) => wide!(v, i32, 4),
            Self::U32(v) => wide!(v, u32, 4),
            Self::F32(v) => wide!(v, f32, 4),
            Self::I64(v) => wide!(v, i64, 8),
            Self::U64(v) => wide!(v, u64, 8),
            Self::F64(v) => wide!(v, f64, 8),
            Self::Native(m) => m.write(at, bytes),
            Self::Text(t) => t.bytes().write(at, bytes),
            Self::Refs(_) | Self::Values(_) => false,
        }
    }

    /// Allocates zero-initialised storage of `len` elements.
    pub fn zeroed(primitive: Option<Primitive>, is_reference: bool, len: usize) -> Self {
        match primitive {
            Some(Primitive::Boolean) => Self::Bool(vec![false; len]),
            Some(Primitive::SByte) => Self::I8(vec![0; len]),
            Some(Primitive::Byte) => Self::U8(vec![0; len]),
            Some(Primitive::Int16) => Self::I16(vec![0; len]),
            Some(Primitive::UInt16) => Self::U16(vec![0; len]),
            Some(Primitive::Char) => Self::Char(vec![0; len]),
            Some(Primitive::Int32) => Self::I32(vec![0; len]),
            Some(Primitive::UInt32) => Self::U32(vec![0; len]),
            Some(Primitive::Int64) | Some(Primitive::IntPtr) => Self::I64(vec![0; len]),
            Some(Primitive::UInt64) | Some(Primitive::UIntPtr) => Self::U64(vec![0; len]),
            Some(Primitive::Single) => Self::F32(vec![0.0; len]),
            Some(Primitive::Double) => Self::F64(vec![0.0; len]),
            _ if is_reference => Self::Refs(vec![Handle::NULL; len]),
            _ => Self::Values(vec![Value::I32(0); len]),
        }
    }

    pub fn len(&self) -> usize {
        match self {
            Self::Bool(v) => v.len(),
            Self::I8(v) => v.len(),
            Self::U8(v) => v.len(),
            Self::I16(v) => v.len(),
            Self::U16(v) | Self::Char(v) => v.len(),
            Self::I32(v) => v.len(),
            Self::U32(v) => v.len(),
            Self::I64(v) => v.len(),
            Self::U64(v) => v.len(),
            Self::F32(v) => v.len(),
            Self::F64(v) => v.len(),
            Self::Refs(v) => v.len(),
            Self::Values(v) => v.len(),
            Self::Native(m) => m.len,
            Self::Text(t) => t.len,
        }
    }

    pub fn is_empty(&self) -> bool {
        self.len() == 0
    }

    /// Byte cost of the payload, for heap accounting.
    pub fn byte_size(&self) -> usize {
        match self {
            Self::Bool(v) => v.len(),
            Self::I8(v) => v.len(),
            Self::U8(v) => v.len(),
            Self::I16(v) => v.len() * 2,
            Self::U16(v) | Self::Char(v) => v.len() * 2,
            Self::I32(v) => v.len() * 4,
            Self::U32(v) => v.len() * 4,
            Self::I64(v) => v.len() * 8,
            Self::U64(v) => v.len() * 8,
            Self::F32(v) => v.len() * 4,
            Self::F64(v) => v.len() * 8,
            Self::Refs(v) => v.len() * core::mem::size_of::<Handle>(),
            Self::Values(v) => v.len() * core::mem::size_of::<Value>(),
            Self::Native(_) | Self::Text(_) => 0,
        }
    }

    /// The backing vector, when this is untyped `Values` storage.
    ///
    /// The generic collections resize their storage in place rather than
    /// reallocating an array per growth, which needs the vector itself. Every
    /// other storage kind has a fixed element width and is not resizable this
    /// way, so they answer `None`.
    pub fn values_mut(&mut self) -> Option<&mut Vec<Value>> {
        match self {
            Self::Values(v) => Some(v),
            _ => None,
        }
    }

    /// Lays untyped `Values` storage out as the storage `new T[n]` would have
    /// had, where `primitive` is `T`, or `None` for a reference type. `false`,
    /// with nothing changed, if some element is not a `T`.
    ///
    /// A generic native does not know its `T`, so the `T[]` it answers with
    /// has whatever its elements were. The program sees no difference, but
    /// compiled code, which addresses elements, does.
    pub fn settle(&mut self, primitive: Option<Primitive>) -> bool {
        let Self::Values(values) = self else { return true };
        let mut flat = Self::zeroed(primitive, primitive.is_none(), values.len());
        for (i, value) in values.iter().enumerate() {
            let belongs = match (&flat, value) {
                // What an element nobody wrote holds.
                (_, Value::Null) => continue,
                (Self::Values(_), _) => return false,
                (Self::Refs(_), Value::Obj(_)) => true,
                (Self::F32(_) | Self::F64(_), Value::F(_)) => true,
                (Self::I64(_) | Self::U64(_), Value::I64(_) | Value::NativeInt(_)) => true,
                (Self::Refs(_) | Self::F32(_) | Self::F64(_) | Self::I64(_) | Self::U64(_), _) => false,
                (_, value) => matches!(value, Value::I32(_)),
            };
            if !belongs || !flat.set(i, value) {
                return false;
            }
        }
        *self = flat;
        true
    }

    /// Reads element `i` as an evaluation-stack value.
    pub fn get(&self, i: usize) -> Option<Value> {
        Some(match self {
            Self::Bool(v) => Value::I32(*v.get(i)? as i32),
            Self::I8(v) => Value::I32(*v.get(i)? as i32),
            Self::U8(v) => Value::I32(*v.get(i)? as i32),
            Self::I16(v) => Value::I32(*v.get(i)? as i32),
            Self::U16(v) | Self::Char(v) => Value::I32(*v.get(i)? as i32),
            Self::I32(v) => Value::I32(*v.get(i)?),
            Self::U32(v) => Value::I32(*v.get(i)? as i32),
            Self::I64(v) => Value::I64(*v.get(i)?),
            Self::U64(v) => Value::I64(*v.get(i)? as i64),
            Self::F32(v) => Value::F(*v.get(i)? as f64),
            Self::F64(v) => Value::F(*v.get(i)?),
            Self::Refs(v) => {
                let h = *v.get(i)?;
                if h.is_null() { Value::Null } else { Value::Obj(h) }
            }
            Self::Values(v) => v.get(i)?.clone(),
            Self::Native(m) => {
                let mut byte = [0];
                m.read(i, &mut byte).then_some(Value::I32(byte[0] as i32))?
            }
            Self::Text(t) => Value::I32(t.get(i)? as i32),
        })
    }

    /// Writes element `i`, truncating to the storage width as `stelem` does.
    pub fn set(&mut self, i: usize, value: &Value) -> bool {
        macro_rules! put {
            ($vec:expr, $conv:expr) => {{
                match $vec.get_mut(i) {
                    Some(slot) => {
                        *slot = $conv;
                        true
                    }
                    None => false,
                }
            }};
        }
        match self {
            Self::Bool(v) => put!(v, value.as_i32().unwrap_or(0) != 0),
            Self::I8(v) => put!(v, value.as_i32().unwrap_or(0) as i8),
            Self::U8(v) => put!(v, value.as_i32().unwrap_or(0) as u8),
            Self::I16(v) => put!(v, value.as_i32().unwrap_or(0) as i16),
            Self::U16(v) | Self::Char(v) => put!(v, value.as_i32().unwrap_or(0) as u16),
            Self::I32(v) => put!(v, value.as_i32().unwrap_or(0)),
            Self::U32(v) => put!(v, value.as_i32().unwrap_or(0) as u32),
            Self::I64(v) => put!(v, value.as_i64().unwrap_or(0)),
            Self::U64(v) => put!(v, value.as_i64().unwrap_or(0) as u64),
            Self::F32(v) => put!(v, value.as_f64().unwrap_or(0.0) as f32),
            Self::F64(v) => put!(v, value.as_f64().unwrap_or(0.0)),
            Self::Refs(v) => put!(v, value.as_handle().unwrap_or(Handle::NULL)),
            Self::Values(v) => put!(v, value.clone()),
            Self::Native(m) => m.write(i, &[value.as_i32().unwrap_or(0) as u8]),
            Self::Text(t) => t.set(i, value.as_i32().unwrap_or(0) as u16),
        }
    }
}

/// An array instance.
#[derive(Debug, Clone)]
pub struct ClrArray {
    pub array_type: TypeId,
    pub element_type: TypeId,
    pub storage: ArrayStorage,
    /// Lengths per dimension; a single entry for `T[]`.
    pub dimensions: Vec<u32>,
}

impl ClrArray {
    pub fn len(&self) -> usize {
        self.storage.len()
    }
    pub fn is_empty(&self) -> bool {
        self.storage.is_empty()
    }
}

impl GcObject for ClrArray {
    fn trace(&self, tracer: &mut Tracer) {
        match &self.storage {
            ArrayStorage::Refs(handles) => tracer.edges(handles.iter().copied()),
            ArrayStorage::Values(values) => {
                for v in values {
                    v.trace_handles(tracer.list());
                }
            }
            ArrayStorage::Text(t) => tracer.edges([t.owner]),
            _ => {} // primitive storage holds no references
        }
    }

    fn size_hint(&self) -> usize {
        40 + self.storage.byte_size()
    }

    fn type_name(&self) -> &str {
        "array"
    }

    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

/// A `System.String`.
///
/// .NET strings are sequences of UTF-16 code units and `Length`, indexing and
/// `Substring` are all defined in those units. Storing UTF-8 would make those
/// operations either wrong or O(n), so the payload is `Vec<u16>` and conversion
/// to Rust strings happens only at the boundary.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ClrString {
    pub units: Vec<u16>,
}

impl ClrString {
    pub fn from_str(s: &str) -> Self {
        Self { units: s.encode_utf16().collect() }
    }

    pub fn empty() -> Self {
        Self { units: Vec::new() }
    }

    pub fn to_rust_string(&self) -> String {
        String::from_utf16_lossy(&self.units)
    }

    /// `String.Length`: the number of UTF-16 code units.
    pub fn len(&self) -> usize {
        self.units.len()
    }

    pub fn is_empty(&self) -> bool {
        self.units.is_empty()
    }

    pub fn concat(&self, other: &ClrString) -> ClrString {
        let mut units = Vec::with_capacity(self.units.len() + other.units.len());
        units.extend_from_slice(&self.units);
        units.extend_from_slice(&other.units);
        ClrString { units }
    }

    pub fn char_at(&self, index: usize) -> Option<u16> {
        self.units.get(index).copied()
    }
}

impl GcObject for ClrString {
    fn trace(&self, _tracer: &mut Tracer) {}

    fn size_hint(&self) -> usize {
        24 + self.units.len() * 2
    }

    fn type_name(&self) -> &str {
        "string"
    }

    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

/// A boxed value type.
#[derive(Debug)]
pub struct ClrBox {
    pub type_id: TypeId,
    /// As [`ClrObject::shown`]: a boxed `(int, string)` is a `ValueTuple<,>`.
    pub shown: TypeId,
    pub value: Value,
}

impl GcObject for ClrBox {
    fn trace(&self, tracer: &mut Tracer) {
        self.value.trace_handles(tracer.list());
    }

    fn size_hint(&self) -> usize {
        24 + core::mem::size_of::<Value>()
    }

    fn type_name(&self) -> &str {
        "box"
    }

    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

/// A delegate instance, including its invocation list for multicast.
#[derive(Debug)]
pub struct ClrDelegate {
    pub type_id: TypeId,
    /// As [`ClrObject::shown`]: `Func<int, string>`.
    pub shown: TypeId,
    /// One entry per target. A unicast delegate has exactly one.
    pub targets: Vec<DelegateTarget>,
}

#[derive(Debug, Clone, Copy)]
pub struct DelegateTarget {
    /// `null` for a static method.
    pub receiver: Handle,
    pub method: MethodId,
    /// The generic construction a static method belongs to: `Cache<int>`.
    pub construction: Option<TypeId>,
}

impl GcObject for ClrDelegate {
    fn trace(&self, tracer: &mut Tracer) {
        tracer.edges(self.targets.iter().map(|t| t.receiver));
    }

    fn size_hint(&self) -> usize {
        32 + self.targets.len() * 24
    }

    fn type_name(&self) -> &str {
        "delegate"
    }

    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

/// A managed exception object.
#[derive(Debug)]
pub struct ClrException {
    pub type_id: TypeId,
    pub message: String,
    pub inner: Handle,
    /// Where it has been since it was thrown.
    pub stack_trace: crate::trace::StackTrace,
    /// What the C# side keeps with it: `Data`, `Source` and the like.
    pub more: Handle,
}

impl GcObject for ClrException {
    fn trace(&self, tracer: &mut Tracer) {
        tracer.edge(self.inner);
        tracer.edge(self.more);
    }

    fn size_hint(&self) -> usize {
        64 + self.message.len() + self.stack_trace.size_hint()
    }

    fn type_name(&self) -> &str {
        "exception"
    }

    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn primitive_arrays_use_compact_storage() {
        let bytes = ArrayStorage::zeroed(Some(Primitive::Byte), false, 1000);
        assert_eq!(bytes.byte_size(), 1000);
        assert!(matches!(bytes, ArrayStorage::U8(_)));
    }

    #[test]
    fn storing_into_a_byte_array_truncates_like_stelem_i1() {
        let mut a = ArrayStorage::zeroed(Some(Primitive::Byte), false, 4);
        assert!(a.set(0, &Value::I32(300)));
        assert_eq!(a.get(0), Some(Value::I32(44)));
    }

    #[test]
    fn out_of_range_access_reports_failure_instead_of_panicking() {
        let mut a = ArrayStorage::zeroed(Some(Primitive::Int32), false, 2);
        assert_eq!(a.get(5), None);
        assert!(!a.set(5, &Value::I32(1)));
    }

    #[test]
    fn string_length_counts_utf16_code_units() {
        let s = ClrString::from_str("héllo");
        assert_eq!(s.len(), 5);
        assert_eq!(s.to_rust_string(), "héllo");

        // An astral-plane character is two UTF-16 units, as in .NET.
        let emoji = ClrString::from_str("\u{1F600}");
        assert_eq!(emoji.len(), 2);
    }

    #[test]
    fn reference_arrays_report_their_elements_to_the_collector() {
        let array = ClrArray {
            array_type: TypeId(1),
            element_type: TypeId(2),
            storage: ArrayStorage::Refs(vec![
                Handle::from_bits(0x1_0000_0001),
                Handle::NULL,
                Handle::from_bits(0x2_0000_0001),
            ]),
            dimensions: vec![3],
        };
        let mut tracer = Tracer::default();
        array.trace(&mut tracer);
        // Nulls are dropped by the tracer.
        assert_eq!(tracer.len(), 2);
    }
}

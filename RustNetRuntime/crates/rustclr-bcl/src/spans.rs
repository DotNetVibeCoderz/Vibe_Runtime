//! `Span<T>` and `ReadOnlySpan<T>` over an array.
//!
//! A span is a window: something to look at, an offset into it, and a length.
//! This runtime can represent all three when the thing being looked at is a
//! managed array, which is what collection expressions, `AsSpan` and the
//! spread operator produce. It cannot when the memory is raw — `stackalloc`
//! has nowhere to point — so that still refuses. See `docs/limitations.md`.
//!
//! # Two shapes
//!
//! A span value here is a handle to one of two things:
//!
//! * a **string**, which is the older representation and the one the `s + c`
//!   concatenation path uses — there the string *is* the span, and
//!   [`crate::strings`] reads it directly;
//! * a **window object**, with the array, the start and the length in its
//!   three slots.
//!
//! Every accessor below takes both, because a `ReadOnlySpan<char>` really can
//! arrive as either and refusing one of them would break string building.

#[allow(unused_imports)]
use crate::prelude::*;
use alloc::boxed::Box;
use alloc::format;
use alloc::string::String;
use alloc::vec::Vec;

use rustclr_core::{
    ByRef, ClrArray, ClrExceptionKind, ClrString, ExecResult, ExecutionError, Interpreter, RawPtr,
    TypeId, Value,
};
use rustclr_gc::Handle;

use crate::collections::{field, set_field};
use crate::support::arg;

const SPAN: &str = "System.Span`1";
const READONLY_SPAN: &str = "System.ReadOnlySpan`1";
const MEMORY: &str = "System.Memory`1";
const READONLY_MEMORY: &str = "System.ReadOnlyMemory`1";

/// Slots of a span window object.
const SOURCE: usize = 0;
/// Start, in *elements* of the source array — or in bytes when `WIDTH` says the
/// source is raw memory.
const START: usize = 1;
const LENGTH: usize = 2;
/// Bytes per element, and zero when the source is a typed array read as what
/// it is. Non-zero means memory read as something else than its buffer holds
/// (`stackalloc`, `MemoryMarshal.Cast`), where only `T` knows how many bytes
/// make an element: the low half is their number, the high half `T`.
const WIDTH: usize = 3;

fn width_of(slot: &Value) -> Option<(i32, TypeId)> {
    let n = slot.as_i64()?;
    let of = (n >> 32) as u32;
    Some((n as u32 as i32, if of == 0 { TypeId::INVALID } else { TypeId(of - 1) }))
}

pub fn register(interp: &mut Interpreter) {
    for name in [SPAN, READONLY_SPAN, MEMORY, READONLY_MEMORY] {
        // `new Span<T>(T[])`. The typed key is tried before the arity one, so
        // this wins over the `.ctor/1` that `strings` registers for the
        // character form without displacing it.
        for ctor in [".ctor(!0[])", ".ctor(!0[],int,int)"] {
            interp.register_native(key(name, ctor), |i, a| {
                let array = arg(i, a, 1)?;
                // Nothing of a null array is an empty window; anything else of
                // one is out of range.
                let Some(handle) = array.as_handle().filter(|h| !h.is_null()) else {
                    if a.len() > 3 {
                        bounds(arg(i, a, 2)?.as_i32().unwrap_or(0), arg(i, a, 3)?.as_i32().unwrap_or(0), 0)?;
                    }
                    return write_this(i, a, Handle::NULL);
                };
                let available = array_length(i, handle)?;
                let (start, length) = if a.len() > 3 {
                    (arg(i, a, 2)?.as_i32().unwrap_or(0), arg(i, a, 3)?.as_i32().unwrap_or(0))
                } else {
                    (0, available)
                };
                bounds(start, length, available)?;
                let window = new_window(i, handle, start, length)?;
                write_this(i, a, window)
            });
        }

        // `(Span<T>)array` and `array.AsSpan()` are the same window.
        interp.register_native(key(name, "op_Implicit(!0[])"), |i, a| {
            let Some(handle) = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()) else {
                return Ok(Some(Value::Null));
            };
            match array_length(i, handle) {
                Ok(length) => Ok(Some(Value::Obj(new_window(i, handle, 0, length)?))),
                // Already a span, or a string standing for one: identity.
                Err(_) => Ok(Some(Value::Obj(handle))),
            }
        });

        // `Span<T>` -> `ReadOnlySpan<T>` (and `Memory<T>` -> `ReadOnlyMemory<T>`,
        // `ArraySegment<T>` -> either). The parameter is a generic instance the
        // loader renders as a raw token, so this is the arity key; the typed
        // array key above is tried first and keeps the array form. A window
        // is read-only by how it is typed, not by what it holds, so the same
        // window serves.
        interp.register_native(key(name, "op_Implicit/1"), |i, a| {
            let value = arg(i, a, 0)?;
            if let Value::Struct(_) = value {
                return window_over(i, &[value]);
            }
            let Some(handle) = value.as_handle().filter(|h| !h.is_null()) else {
                return Ok(Some(value));
            };
            match array_length(i, handle) {
                Ok(length) => Ok(Some(Value::Obj(new_window(i, handle, 0, length)?))),
                Err(_) => Ok(Some(Value::Obj(handle))),
            }
        });

        // `fixed (T* p = span)`: a managed pointer to the first element, which
        // the caller converts to a pointer. An empty span pins to null.
        interp.register_native(key(name, "GetPinnableReference()"), |i, a| {
            let (source, start, length) = window_of(i, a, 0)?;
            if length == 0 {
                return Ok(Some(Value::NativeInt(0)));
            }
            Ok(Some(match source {
                Source::Array(array) => Value::Ref(ByRef::ArrayElement { array, index: start as u32 }),
                Source::Raw { buffer, .. } => Value::Ptr(RawPtr { buffer, offset: start as i64 }),
                Source::Place { first, of } => Value::Ref(nth(i, &first, of, start)?),
                Source::Text(units) => Value::Ref(ByRef::ArrayElement { array: settle(i, a, units)?, index: start as u32 }),
            }))
        });
        // The same stretch of the same memory, not the same items.
        interp.register_native(key(name, "op_Equality/2"), |i, a| Ok(Some(Value::I32(same_stretch(i, a)? as i32))));
        interp.register_native(key(name, "op_Inequality/2"), |i, a| Ok(Some(Value::I32(!same_stretch(i, a)? as i32))));
        interp.register_native(key(name, "get_Length()"), |i, a| {
            let (_, _, length) = window_of(i, a, 0)?;
            Ok(Some(Value::I32(length)))
        });
        interp.register_native(key(name, "get_IsEmpty()"), |i, a| {
            let (_, _, length) = window_of(i, a, 0)?;
            Ok(Some(Value::I32((length == 0) as i32)))
        });

        // The indexer returns `ref T`, so the caller does its own `ldind` or
        // `stind`. A path to the element is exactly what `ByRef` is for.
        interp.register_native(key(name, "get_Item(int)"), |i, a| {
            let (source, start, length) = window_of(i, a, 0)?;
            let index = arg(i, a, 1)?.as_i32().unwrap_or(0);
            if index < 0 || index >= length {
                return Err(out_of_range());
            }
            match source {
                Source::Array(array) => Ok(Some(Value::Ref(ByRef::ArrayElement {
                    array,
                    index: (start + index) as u32,
                }))),
                // A `ref T` into raw memory is a pointer. The caller does its
                // own `ldind`/`stind` on it, and those already know the width
                // from the instruction — which is why nothing here has to.
                Source::Raw { buffer, width, .. } => Ok(Some(Value::Ptr(RawPtr {
                    buffer,
                    offset: (start + index * width) as i64,
                }))),
                Source::Place { first, of } => nth(i, &first, of, start + index).map(|r| Some(Value::Ref(r))),
                Source::Text(units) => {
                    let array = settle(i, a, units)?;
                    Ok(Some(Value::Ref(ByRef::ArrayElement { array, index: (start + index) as u32 })))
                }
            }
        });

        for member in ["Slice(int)", "Slice(int,int)"] {
            interp.register_native(key(name, member), |i, a| {
                let (source, start, length) = window_of(i, a, 0)?;
                let offset = arg(i, a, 1)?.as_i32().unwrap_or(0);
                let taken = if a.len() > 2 {
                    arg(i, a, 2)?.as_i32().unwrap_or(0)
                } else {
                    length - offset
                };
                bounds(offset, taken, length)?;
                match source {
                    Source::Array(array) => {
                        Ok(Some(Value::Obj(new_window(i, array, start + offset, taken)?)))
                    }
                    Source::Raw { buffer, width, of } => Ok(Some(Value::Obj(new_raw_window(
                        i,
                        buffer,
                        start + offset * width,
                        taken,
                        width,
                        of,
                    )?))),
                    Source::Place { first, of } => Ok(Some(Value::Obj(new_place_window(i, first, start + offset, taken, of)?))),
                    Source::Text(units) => {
                        let from = (start + offset) as usize;
                        let part = String::from_utf16_lossy(&units[from..from + taken as usize]);
                        let array = crate::support::char_array(i, &part);
                        let length = array_length(i, array)?;
                        Ok(Some(Value::Obj(new_window(i, array, 0, length)?)))
                    }
                }
            });
        }

        interp.register_native(key(name, "CopyTo/1"), |i, a| {
            if !copy_window(i, a)? {
                return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Destination is too short."));
            }
            Ok(None)
        });
        interp.register_native(key(name, "TryCopyTo/1"), |i, a| Ok(Some(Value::I32(copy_window(i, a)? as i32))));

        interp.register_native(key(name, "ToArray()"), |i, a| {
            let (source, start, length) = window_of(i, a, 0)?;
            let element_type = match &source {
                Source::Array(h) if !h.is_null() => i.heap.with::<ClrArray, _>(*h, |x| x.element_type),
                Source::Array(_) => None,
                Source::Raw { of, .. } | Source::Place { of, .. } if of.is_valid() => Some(*of),
                Source::Place { .. } => None,
                Source::Raw { .. } => Some(i.loader.primitive_type(rustclr_core::Primitive::Byte)),
                Source::Text(_) => Some(i.loader.primitive_type(rustclr_core::Primitive::Char)),
            };
            let values = contents(i, source, start, length)?;
            let copy = match element_type {
                Some(t) => i.alloc_array(t, values.len()),
                None => i.alloc_value_array(values.len()),
            };
            for (n, v) in values.into_iter().enumerate() {
                i.heap.with_mut::<ClrArray, _>(copy, |arr| arr.storage.set(n, &v));
            }
            Ok(Some(Value::Obj(copy)))
        });
    }

    // -- reinterpreting references ---------------------------------------
    //
    // `Unsafe.As`, `Unsafe.Add` and `MemoryMarshal.CreateReadOnlySpan` are how
    // .NET 10 lowers `params` and `Task.WaitAll(a, b)`: the arguments go into
    // an `InlineArray<N><T>` buffer, and a span is made over it.
    //
    // A managed reference here is a *path* to a slot, so "reinterpret" and
    // "advance" mean something this runtime can do exactly: `As` keeps the
    // path, and `Add` walks it to the nth field of whatever it names.

    for member in ["As(!!0&)", "As/1", "AsRef(!!0&)", "AsRef/1"] {
        interp.register_native(key("System.Runtime.CompilerServices.Unsafe", member), |i, a| {
            // Identity: the path is unchanged, only the type it is read at.
            let given = args_raw(a, 0).unwrap_or(Value::Null);
            // Unless that is another number of bytes: then the reference is to
            // the bytes of the array it points into.
            if let (Value::Ref(ByRef::ArrayElement { .. }), Some(from), Some(to)) = (&given, crate::extras::type_arg(i, 0), crate::extras::type_arg(i, 1)) {
                if from != to && i.image_size(from).zip(i.image_size(to)).is_some_and(|(x, y)| x != y) {
                    if let Some(p) = i.as_raw_pointer(&given) {
                        return Ok(Some(Value::Ptr(p)));
                    }
                }
            }
            // Except for a buffer inside a struct: the reference is then to
            // its first element, or stepping on from it would walk through
            // whatever lies around it.
            if let Value::Ref(r) = &given {
                let (from, to) = (crate::extras::type_arg(i, 0), crate::extras::type_arg(i, 1));
                if from.is_none() || from != to {
                    if let Ok(Value::Struct(s)) = i.load_indirect_public(r.clone()) {
                        let ty = i.loader.registry.ty(s.type_id);
                        // The other way round, `ImmutableArray<T>` seen as
                        // the `T[]` that is all it holds.
                        let sole = s.fields.len() == 1
                            && to.is_some_and(|t| !i.loader.registry.ty(t).kind.is_value_like())
                            && matches!(s.fields[0], Value::Obj(_) | Value::Null);
                        if sole || ty.inline_length.is_some() || ty.name.contains("InlineArray") {
                            return Ok(Some(Value::Ref(ByRef::StructField { base: alloc::boxed::Box::new(r.clone()), slot: 0 })));
                        }
                    }
                }
            }
            // Seen as another type, it is a reference to the variable's bytes.
            if let (Value::Ref(r), Some(from), Some(to)) = (&given, crate::extras::type_arg(i, 0), crate::extras::type_arg(i, 1)) {
                if seen_differently(i, from, to) {
                    return Ok(Some(Value::Ref(i.as_bytes(r.clone()))));
                }
            }
            Ok(Some(given))
        });
    }

    for member in ["Add(!!0&,int)", "Add/2"] {
        interp.register_native(key("System.Runtime.CompilerServices.Unsafe", member), |i, a| {
            let step = arg(i, a, 1)?.as_i32().unwrap_or(0);
            let base = i.as_pointer_value(args_raw(a, 0).unwrap_or(Value::Null));
            if let Value::Ptr(p) = base {
                let size = crate::extras::type_arg(i, 0).map_or(1, |t| i.size_of_public(t));
                return Ok(Some(Value::Ptr(p.offset_by(step as i64 * size as i64))));
            }
            if let Value::Ref(r @ ByRef::Bytes { .. }) = &base {
                let size = crate::extras::type_arg(i, 0).map_or(1, |t| i.size_of_public(t));
                return Ok(Some(Value::Ref(i.moved(r, step as i64 * size as i64))));
            }
            Ok(Some(advance(base, step)?))
        });
    }

    for member in ["CreateReadOnlySpan/2", "CreateSpan/2"] {
        interp.register_native(key("System.Runtime.InteropServices.MemoryMarshal", member), |i, a| {
            let length = arg(i, a, 1)?.as_i32().unwrap_or(0).max(0);
            let base = i.as_pointer_value(args_raw(a, 0).unwrap_or(Value::Null));
            match (&base, crate::extras::type_arg(i, 0)) {
                (Value::Ref(ByRef::ArrayElement { array, index }), _) if array_length(i, *array)? >= *index as i32 + length => {
                    return Ok(Some(Value::Obj(new_window(i, *array, *index as i32, length)?)));
                }
                (Value::Ptr(p), Some(t)) => {
                    let width = i.size_of_public(t).max(1) as i32;
                    return Ok(Some(Value::Obj(new_raw_window(i, p.buffer, p.offset as i32, length, width, t)?)));
                }
                (Value::Ref(first), of) if length == 1 || matches!(first, ByRef::Bytes { .. }) || declared_buffer(i, first) => {
                    let first = first.clone();
                    return Ok(Some(Value::Obj(new_place_window(i, first, 0, length, of.unwrap_or(TypeId::INVALID))?)));
                }
                _ => {}
            }
            let of = crate::extras::type_arg(i, 0);
            span_over_reference(i, base, length, of)
        });
    }

    // `memory.Equals(other)`: the same source, start and length (.NET
    // compares the object reference, not the elements).
    for name in [MEMORY, READONLY_MEMORY] {
        for member in ["Equals/1", "Equals(object)"] {
            interp.register_native(key(name, member), |i, a| {
                let (s1, st1, l1) = window_of(i, a, 0)?;
                let (s2, st2, l2) = window_of(i, a, 1)?;
                let same = match (&s1, &s2) {
                    (Source::Array(x), Source::Array(y)) => x == y,
                    (Source::Raw { buffer: x, .. }, Source::Raw { buffer: y, .. }) => x == y,
                    (Source::Text(x), Source::Text(y)) => x == y,
                    (Source::Place { first: x, .. }, Source::Place { first: y, .. }) => x == y,
                    _ => false,
                };
                Ok(Some(Value::I32((same && st1 == st2 && l1 == l2) as i32)))
            });
        }
    }

    // `Memory<T>` and its span are the same window, so this is the identity.
    for name in [MEMORY, READONLY_MEMORY] {
        for member in ["get_Span()", "get_Memory()"] {
            interp.register_native(key(name, member), |i, a| Ok(Some(arg(i, a, 0)?)));
        }
    }

    // `MemoryMarshal.AsMemory(readOnly)`, and the memory a `MemoryManager` has
    // from the span it gives: the window again.
    interp.register_native(key("System.Runtime.InteropServices.MemoryMarshal", "AsMemory/1"), |i, a| Ok(Some(arg(i, a, 0)?)));
    interp.register_native(key("System.Buffers.MemoryManager`1", "Window/1"), |i, a| Ok(Some(arg(i, a, 0)?)));

    // `array.AsSpan()` / `AsMemory()`, with or without a range. Static, so
    // argument zero is the array rather than a receiver.
    for member in [
        "AsSpan/1", "AsSpan/2", "AsSpan/3", "AsMemory/1", "AsMemory/2", "AsMemory/3",
    ] {
        interp.register_native(key("System.MemoryExtensions", member), window_over);
    }

    // `ReadOnlySpan<char> x = ['a', 'b']` compiles to a blob in the image plus
    // this call — the same shape as `InitializeArray`, handed back as a span
    // rather than written into an array the caller already made.
    interp.register_native(
        "System.Runtime.CompilerServices.RuntimeHelpers::CreateSpan/1",
        create_span,
    );

    // `Unsafe.InitBlock` and `Unsafe.CopyBlock` are `initblk` and `cpblk` under
    // another name, so they go to the same place the instructions do rather
    // than to a second implementation that could drift from it.
    interp.register_native("System.Runtime.CompilerServices.Unsafe::InitBlock/3", |i, a| {
        let count = arg(i, a, 2)?.as_i64().unwrap_or(0).max(0) as usize;
        let fill = arg(i, a, 1)?.as_i32().unwrap_or(0) as u8;
        let to = arg(i, a, 0)?;
        i.fill_block_public(to, fill, count)?;
        Ok(None)
    });
    interp.register_native("System.Runtime.CompilerServices.Unsafe::CopyBlock/3", |i, a| {
        let count = arg(i, a, 2)?.as_i64().unwrap_or(0).max(0) as usize;
        let from = arg(i, a, 1)?;
        let to = arg(i, a, 0)?;
        i.copy_block_public(to, from, count)?;
        Ok(None)
    });
}

/// The searches of `MemoryExtensions`: `Contains`, `IndexOf`, `LastIndexOf`,
/// `Count`, `StartsWith`, `EndsWith` and `SequenceEqual`. Full tier only: the
/// minimal tier's binding table sits just under a capacity step of the host's
/// map, and a search over arrays is not what a 192 KB board runs.
///
/// `array.Contains(x)` binds to these on .NET 10 (the array converts to a span
/// first), not to LINQ's `Enumerable.Contains` — so `args.Contains("--fast")`
/// landed here. Elements compare the way `EqualityComparer<T>.Default` does,
/// or as the comparer in a third argument says.
pub(crate) fn register_searches(interp: &mut Interpreter) {
    macro_rules! searches {
        ($($name:literal $what:ident),*) => {$(
            interp.register_native(key("System.MemoryExtensions", $name), |i, a| search(i, a, Search::$what));
        )*};
    }
    searches!(
        "Contains/2" Contains, "Contains(!!0)" Contains, "Contains/3" Contains,
        "IndexOf/2" First, "IndexOf/3" First, "LastIndexOf/2" Last, "LastIndexOf/3" Last,
        "Count/2" Count, "Count/3" Count,
        "StartsWith/2" Start, "StartsWith/3" Start, "EndsWith/2" End, "EndsWith/3" End,
        "SequenceEqual/2" Same, "SequenceEqual/3" Same
    );
}

#[derive(Clone, Copy, PartialEq)]
enum Search {
    Contains,
    First,
    Last,
    Count,
    Start,
    End,
    Same,
}

/// The elements of a span argument, or of the array or string it was made from.
pub(crate) fn searched(i: &mut Interpreter, v: &Value) -> Option<Vec<Value>> {
    if let Some(items) = values(i, v) {
        return Some(items);
    }
    match v.as_handle().filter(|h| !h.is_null()) {
        Some(h) if i.heap.with::<ClrArray, _>(h, |_| ()).is_some() => Some(crate::support::array_values(i, h)),
        _ => window_values(i, v.clone()),
    }
}

/// `IndexOf` / `LastIndexOf` / `Contains` / `Count` of one byte or char in a
/// span over a byte or char array or a string, without turning every element
/// into a `Value`: System.Reflection.Metadata looks for the NUL ending each
/// name in a metadata heap of megabytes this way (45 % of a Roslyn compile).
fn search_scalar(i: &mut Interpreter, a: &[Value], what: Search) -> ExecResult<Option<i32>> {
    if a.len() != 2 || !matches!(what, Search::First | Search::Last | Search::Contains | Search::Count) {
        return Ok(None);
    }
    let needle = match arg(i, a, 1)? {
        Value::I32(n) => n as i64,
        Value::I64(n) => n,
        _ => return Ok(None),
    };
    let (source, start, length) = window_of(i, a, 0)?;
    let (s, n) = (start.max(0) as usize, length.max(0) as usize);
    fn answer<T: Copy + PartialEq>(items: &[T], wanted: T, what: Search) -> i32 {
        match what {
            Search::First => items.iter().position(|x| *x == wanted).map_or(-1, |p| p as i32),
            Search::Last => items.iter().rposition(|x| *x == wanted).map_or(-1, |p| p as i32),
            Search::Contains => items.contains(&wanted) as i32,
            _ => items.iter().filter(|x| **x == wanted).count() as i32,
        }
    }
    let found = match source {
        Source::Text(units) => {
            let end = (s + n).min(units.len());
            Some(answer(&units[s.min(end)..end], needle as u16, what))
        }
        Source::Raw { buffer, width: 2, of } if Some(of) == Some(i.loader.primitive_type(rustclr_core::Primitive::Char)) => {
            raw_bytes(i, buffer, start, length * 2).map(|b| {
                let units: Vec<u16> = b.chunks_exact(2).map(|u| u16::from_le_bytes([u[0], u[1]])).collect();
                answer(&units, needle as u16, what)
            })
        }
        Source::Raw { buffer, width: 1, .. } => raw_bytes(i, buffer, start, length).map(|b| answer(&b, needle as u8, what)),
        Source::Array(h) if !h.is_null() => i
            .heap
            .with::<ClrArray, _>(h, |arr| {
                let range = |len: usize| s.min(len)..(s + n).min(len);
                match &arr.storage {
                    rustclr_core::ArrayStorage::U8(v) => Some(answer(&v[range(v.len())], needle as u8, what)),
                    rustclr_core::ArrayStorage::I8(v) => Some(answer(&v[range(v.len())], needle as i8, what)),
                    rustclr_core::ArrayStorage::Char(v) | rustclr_core::ArrayStorage::U16(v) => Some(answer(&v[range(v.len())], needle as u16, what)),
                    rustclr_core::ArrayStorage::I32(v) => Some(answer(&v[range(v.len())], needle as i32, what)),
                    _ => None,
                }
            })
            .flatten(),
        _ => None,
    };
    Ok(found)
}

/// Where in the span of argument 0 the first (or last) element is that `test`
/// takes, read where it stands: a reader asks for the end of the next line once
/// for every line, with the rest of its buffer in the span. `None` when the
/// elements are no whole numbers of up to four bytes.
pub(crate) fn find_number(i: &mut Interpreter, a: &[Value], last: bool, test: impl Fn(i32) -> bool) -> ExecResult<Option<Option<usize>>> {
    use rustclr_core::ArrayStorage as S;
    fn at<T: Copy>(items: &[T], last: bool, test: impl Fn(T) -> bool) -> Option<usize> {
        if last { items.iter().rposition(|x| test(*x)) } else { items.iter().position(|x| test(*x)) }
    }
    let (source, start, length) = window_of(i, a, 0)?;
    let (s, n) = (start.max(0) as usize, length.max(0) as usize);
    let units = |b: Vec<u8>| at(&b.chunks_exact(2).map(|u| u16::from_le_bytes([u[0], u[1]])).collect::<Vec<_>>(), last, |x| test(x as i32));
    Ok(match source {
        Source::Text(text) => {
            let end = (s + n).min(text.len());
            Some(at(&text[s.min(end)..end], last, |x| test(x as i32)))
        }
        Source::Raw { buffer, width: 2, of } if of == i.loader.primitive_type(rustclr_core::Primitive::Char) => raw_bytes(i, buffer, start, length * 2).map(units),
        Source::Raw { buffer, width: 1, of } if of == i.loader.primitive_type(rustclr_core::Primitive::Byte) => {
            raw_bytes(i, buffer, start, length).map(|b| at(&b, last, |x| test(x as i32)))
        }
        Source::Array(h) if !h.is_null() => i
            .heap
            .with::<ClrArray, _>(h, |arr| {
                let r = |len: usize| s.min(len)..(s + n).min(len);
                match &arr.storage {
                    S::U8(v) => Some(at(&v[r(v.len())], last, |x| test(x as i32))),
                    S::I8(v) => Some(at(&v[r(v.len())], last, |x| test(x as i32))),
                    S::I16(v) => Some(at(&v[r(v.len())], last, |x| test(x as i32))),
                    S::Char(v) | S::U16(v) => Some(at(&v[r(v.len())], last, |x| test(x as i32))),
                    S::I32(v) => Some(at(&v[r(v.len())], last, &test)),
                    _ => None,
                }
            })
            .flatten(),
        _ => None,
    })
}

/// `count` elements from the `from`th on of the span in argument `n` as they
/// lie in memory, and how wide one is; whole numbers only, where two are the
/// same when their bytes are.
fn image(i: &mut Interpreter, a: &[Value], n: usize, from: usize, count: usize) -> ExecResult<Option<(Vec<u8>, usize)>> {
    use rustclr_core::ArrayStorage as S;
    let (source, start, _) = window_of(i, a, n)?;
    if let Source::Text(text) = &source {
        let units = &text[start as usize + from..][..count];
        return Ok(Some((units.iter().flat_map(|u| u.to_le_bytes()).collect(), 2)));
    }
    if let Source::Raw { of, .. } = &source {
        if !i.image_primitive(*of).is_some_and(|p| !matches!(p, rustclr_core::Primitive::Single | rustclr_core::Primitive::Double)) {
            return Ok(None);
        }
    }
    let Some((buffer, at, width)) = laid_out(i, &source, start) else { return Ok(None) };
    let whole = i.heap.with::<ClrArray, _>(buffer, |x| matches!(x.storage, S::Bool(_) | S::I8(_) | S::U8(_) | S::I16(_) | S::U16(_) | S::Char(_) | S::I32(_) | S::U32(_) | S::I64(_) | S::U64(_)));
    if whole != Some(true) {
        return Ok(None);
    }
    let bytes = raw_bytes(i, buffer, at + (from as i32) * width, count as i32 * width);
    Ok(bytes.map(|b| (b, width as usize)))
}

/// `StartsWith`, `EndsWith`, `SequenceEqual`, and `IndexOf` / `LastIndexOf` of
/// a run of whole numbers, by their bytes.
fn search_run(i: &mut Interpreter, a: &[Value], what: Search) -> ExecResult<Option<i32>> {
    if a.len() != 2 || matches!(what, Search::Contains | Search::Count) {
        return Ok(None);
    }
    // An element is looked for as itself, not as a run -- a string among
    // strings, say, which would read as a span of characters.
    let needle = arg(i, a, 1)?;
    if needle.as_handle().is_none() || image(i, a, 0, 0, 0)?.is_none() || image(i, a, 1, 0, 0)?.is_none() {
        return Ok(None);
    }
    let (n, m) = (window_of(i, a, 0)?.2 as usize, window_of(i, a, 1)?.2 as usize);
    let none = if matches!(what, Search::First | Search::Last) { -1 } else { 0 };
    let Some(last) = n.checked_sub(m) else { return Ok(Some(none)) };
    if m == 0 || (what == Search::Same && last > 0) {
        return Ok(None);
    }
    let Some((run, width)) = image(i, a, 1, 0, m)? else { return Ok(None) };
    let (from, count) = match what {
        Search::Start | Search::Same => (0, m),
        Search::End => (last, m),
        _ => (0, n),
    };
    let Some((all, of)) = image(i, a, 0, from, count)? else { return Ok(None) };
    if of != width {
        return Ok(None);
    }
    let here = |k: &usize| all[k * width] == run[0] && all[k * width..].starts_with(&run);
    Ok(Some(match what {
        Search::First => (0..=last).find(here).map_or(-1, |k| k as i32),
        Search::Last => (0..=last).rev().find(here).map_or(-1, |k| k as i32),
        _ => (all == run) as i32,
    }))
}

fn search(i: &mut Interpreter, a: &[Value], what: Search) -> ExecResult<Option<Value>> {
    if let Some(found) = search_scalar(i, a, what)? {
        return Ok(Some(Value::I32(found)));
    }
    if let Some(found) = search_run(i, a, what)? {
        return Ok(Some(Value::I32(found)));
    }
    let (subject, needle) = (arg(i, a, 0)?, arg(i, a, 1)?);
    let compare = if a.len() > 2 {
        let third = arg(i, a, 2)?;
        // `StartsWith(span, StringComparison)`: odd members ignore case.
        match third {
            Value::I32(n) => crate::equality::Keying::Text(n % 2 == 1),
            other => crate::equality::Keying::of(i, &other)?,
        }
    } else {
        crate::equality::Keying::Natural
    };
    let items = searched(i, &subject).unwrap_or_default();
    // What is looked for is one element or a run of them. An element is never
    // a span itself.
    let run = matches!(what, Search::Start | Search::End | Search::Same);
    let wanted = match values(i, &needle) {
        Some(w) => w,
        None if run => searched(i, &needle).unwrap_or_default(),
        None => vec![needle],
    };
    let at = |i: &mut Interpreter, start: usize| -> ExecResult<bool> {
        for (n, w) in wanted.iter().enumerate() {
            if !compare.equal(i, &items[start + n], w)? {
                return Ok(false);
            }
        }
        Ok(true)
    };
    let Some(last) = items.len().checked_sub(wanted.len()) else {
        return Ok(Some(Value::I32(if matches!(what, Search::First | Search::Last) { -1 } else { 0 })));
    };
    let answer = match what {
        Search::Start => at(i, 0)? as i32,
        Search::End => at(i, last)? as i32,
        Search::Same => (last == 0 && at(i, 0)?) as i32,
        Search::Count => {
            let (mut n, mut count) = (0, 0);
            while !wanted.is_empty() && n <= last {
                let here = at(i, n)?;
                count += here as i32;
                n += if here { wanted.len() } else { 1 };
            }
            count
        }
        Search::Last => {
            let mut found = -1;
            for n in (0..=last).rev() {
                if at(i, n)? {
                    found = n as i32;
                    break;
                }
            }
            found
        }
        Search::First | Search::Contains => {
            let mut found = -1;
            for n in 0..=last {
                if at(i, n)? {
                    found = n as i32;
                    break;
                }
            }
            if what == Search::Contains { (found >= 0) as i32 } else { found }
        }
    };
    Ok(Some(Value::I32(answer)))
}

/// `new Span<T>(void* pointer, int length)` — a span over `stackalloc` memory.
///
/// The window records the element width, because the buffer cannot supply it:
/// `localloc` allocates bytes, and `T` is what says how many of them make an
/// element. The width comes from the call site's `TypeSpec`, which is the only
/// place it is written down once framework generics are erased.
pub(crate) fn raw_span(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let length = arg(interp, args, 2)?.as_i32().unwrap_or(0);
    let Some(pointer) = args.get(1).and_then(|p| interp.as_raw_pointer(p)) else {
        if let Some(Value::Ref(first)) = args.get(1) {
            let of = interp.current_type_arguments().first().copied().unwrap_or(TypeId::INVALID);
            let first = interp.seen_as(first.clone(), of);
            let window = new_place_window(interp, first, 0, length, of)?;
            return write_this(interp, args, window);
        }
        if length == 0 {
            // `new Span<T>(null, 0)` is an empty one.
            let window = new_window(interp, Handle::NULL, 0, 0)?;
            return write_this(interp, args, window);
        }
        return Err(ExecutionError::null_reference());
    };

    let Some(element) = interp.current_type_arguments().first().copied() else {
        return Err(ExecutionError::Unsupported(
            "a span over stackalloc memory whose element type the call site did not name".into(),
        ));
    };
    let width = interp.size_of_public(element).max(1) as i32;

    let window = new_raw_window(interp, pointer.buffer, pointer.offset as i32, length, width, element)?;
    write_this(interp, args, window)
}

fn key(type_name: &str, member: &str) -> &'static str {
    Box::leak(format!("{type_name}::{member}").into_boxed_str())
}

/// `Span<T>.ToString()`: a span of characters prints as its text, as in .NET;
/// any other span prints its type and length. Bound with the full library
/// (`extras`), not the console subset, which has no use for it.
pub(crate) fn span_to_string(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (source, start, length) = window_of(i, a, 0)?;
    let (start, length) = (start.max(0) as usize, length.max(0) as usize);
    let empty = matches!(source, Source::Array(h) if h.is_null());
    let chars: Option<Vec<u16>> = match source {
        Source::Text(units) => Some(units.iter().skip(start).take(length).copied().collect()),
        Source::Array(array) if !array.is_null() => {
            let char_type = i.loader.primitive_type(rustclr_core::Primitive::Char);
            let is_char = i.heap.with::<ClrArray, _>(array, |x| x.element_type == char_type).unwrap_or(false);
            is_char.then(|| (0..length).map(|n| element(i, array, (start + n) as i32).as_i32().unwrap_or(0) as u16).collect())
        }
        Source::Raw { of, .. } | Source::Place { of, .. } if of == i.loader.primitive_type(rustclr_core::Primitive::Char) => {
            Some(char_units(i, a, 0)?)
        }
        _ => None,
    };
    let text = match chars {
        Some(units) => String::from_utf16_lossy(&units),
        None if empty => String::new(),
        None => format!("System.Span<T>[{length}]"),
    };
    Ok(Some(crate::support::string_value(i, &text)))
}

/// Every element of a span, as values.
///
/// `Task.WaitAll(a, b)` arrives holding one of these rather than an array —
/// .NET 10 lowers it through an `InlineArray2<Task>` — so anything that used to
/// read a params array has to read a span too.
pub(crate) fn values(interp: &mut Interpreter, span: &Value) -> Option<Vec<Value>> {
    let handle = span.as_handle().filter(|h| !h.is_null())?;
    // Only a window object is a span here; an array or a string reaching this
    // is something else's argument, and the caller has its own way to read it.
    let window = interp.type_of(handle).is_some_and(|t| {
        let ty = interp.loader.registry.ty(t);
        ty.namespace == "System" && matches!(ty.name.as_str(), "Span`1" | "ReadOnlySpan`1" | "Memory`1" | "ReadOnlyMemory`1")
    });
    if !window || interp.heap.with::<ClrArray, _>(handle, |_| ()).is_some() {
        return None;
    }
    let (source, start, length) = window_of(interp, &[span.clone()], 0).ok()?;
    contents(interp, source, start, length).ok()
}

/// Argument `n` without dereferencing it.
///
/// [`arg`] loads through a managed pointer, which is right almost everywhere
/// and wrong here: these take the *reference* as their subject.
fn args_raw(args: &[Value], n: usize) -> Option<Value> {
    args.get(n).cloned()
}

/// Walks a reference `step` elements along.
///
/// A reference into an array moves by index. A reference to anything else is
/// read as naming the first element of a buffer whose elements are its fields,
/// which is what an `InlineArray<N><T>` is: `Unsafe.As` hands over the buffer
/// and `Unsafe.Add(n)` is asking for its nth slot.
fn advance(base: Value, step: i32) -> ExecResult<Value> {
    Ok(match base {
        Value::Ref(ByRef::ArrayElement { array, index }) => Value::Ref(ByRef::ArrayElement {
            array,
            index: (index as i32 + step).max(0) as u32,
        }),
        Value::Ref(ByRef::StructField { base, slot }) => Value::Ref(ByRef::StructField {
            base,
            slot: (slot as i32 + step).max(0) as u32,
        }),
        Value::Ref(other) if step == 0 => Value::Ref(other),
        Value::Ref(other) => Value::Ref(ByRef::StructField {
            base: alloc::boxed::Box::new(other),
            slot: step.max(0) as u32,
        }),
        Value::Ptr(p) => Value::Ptr(p.offset_by(step as i64)),
        _ => {
            return Err(ExecutionError::Unsupported(
                "advancing something that is not a reference".into(),
            ))
        }
    })
}

/// The `n`th element from the one `first` refers to.
pub(crate) fn nth(i: &mut Interpreter, first: &ByRef, of: TypeId, n: i32) -> ExecResult<ByRef> {
    if let ByRef::Bytes { .. } = first {
        let size = i.image_size(of).ok_or_else(out_of_range)?;
        return Ok(i.moved(first, n as i64 * size as i64));
    }
    match advance(Value::Ref(first.clone()), n)? {
        Value::Ref(r) => Ok(r),
        _ => Err(out_of_range()),
    }
}

/// Whether the same bytes read as a `to` are something else than as a `from`.
fn seen_differently(i: &Interpreter, from: TypeId, to: TypeId) -> bool {
    use rustclr_core::Primitive as P;
    if from == to {
        return false;
    }
    let (Some(x), Some(y)) = (i.image_size(from), i.image_size(to)) else { return false };
    match (i.image_primitive(from), i.image_primitive(to)) {
        (Some(p), Some(q)) => {
            p != q && (x != y || x < 4 || matches!(p, P::Single | P::Double) || matches!(q, P::Single | P::Double))
        }
        // The same struct in another construction, or of the same name.
        (None, None) => i.loader.registry.ty(from).name != i.loader.registry.ty(to).name,
        _ => true,
    }
}

/// `MemoryMarshal.CreateReadOnlySpan(ref first, length)`.
///
/// **A copy, not a view.** .NET makes a window onto the caller's storage; this
/// reads `length` elements out and makes a window onto an array of them. The
/// two differ only if the source changes while the span is alive, and the
/// callers that reach this — `params` lowering and `Task.WaitAll(a, b)` — build
/// the buffer immediately before and never touch it again. A view of a buffer
/// the program declared is a [`Source::Place`].
fn span_over_reference(
    interp: &mut Interpreter,
    base: Value,
    length: i32,
    of: Option<TypeId>,
) -> ExecResult<Option<Value>> {
    let mut values = Vec::with_capacity(length as usize);
    for n in 0..length {
        let element = advance(base.clone(), n)?;
        values.push(match element {
            Value::Ref(r) => interp.load_indirect_public(r)?,
            Value::Ptr(p) => interp.read_pointer(p, 8)?,
            other => other,
        });
    }
    // `Span<int> a = [3, 1, 2]`: what `a.ToArray()` gives is an `int[]`.
    let array = match of.filter(|t| t.is_valid()) {
        Some(t) => interp.alloc_array(t, values.len()),
        None => interp.alloc_value_array(values.len()),
    };
    for (n, v) in values.into_iter().enumerate() {
        interp.heap.with_mut::<ClrArray, _>(array, |a| a.storage.set(n, &v));
    }
    Ok(Some(Value::Obj(new_window(interp, array, 0, length)?)))
}

/// What a span is looking at.
#[derive(Clone)]
pub(crate) enum Source {
    /// A typed array; `start` counts elements.
    Array(Handle),
    /// The bytes of `stackalloc` memory or of an array of something else;
    /// `start` counts bytes, `width` gives the element size and `of` its type.
    Raw { buffer: Handle, width: i32, of: TypeId },
    /// UTF-16 code units, which is what a span over a string indexes.
    Text(Vec<u16>),
    /// A variable, or the elements of a buffer inside a struct, by a reference
    /// to the first; `start` counts elements.
    Place { first: ByRef, of: TypeId },
}

/// Whether a reference is to an element of a buffer the program declared,
/// `fixed` or `[InlineArray]`. One the compiler makes for a list of arguments
/// nobody can name: a copy of it serves.
fn declared_buffer(i: &mut Interpreter, first: &ByRef) -> bool {
    i.inline_place(first).is_some_and(|(buffer, ..)| !i.loader.registry.ty(buffer).name.starts_with('<') || {
        i.loader.registry.ty(buffer).name.ends_with("e__FixedBuffer")
    })
}

pub(crate) fn element(interp: &mut Interpreter, array: Handle, index: i32) -> Value {
    interp
        .heap
        .with::<ClrArray, _>(array, |a| a.storage.get(index as usize))
        .flatten()
        .unwrap_or(Value::Null)
}

/// `count` bytes from byte `start` of an array of numbers.
pub(crate) fn raw_bytes(interp: &Interpreter, buffer: Handle, start: i32, count: i32) -> Option<Vec<u8>> {
    let mut bytes = vec![0; count.max(0) as usize];
    interp.heap.with::<ClrArray, _>(buffer, |a| a.storage.read_raw(start as usize, &mut bytes)).filter(|read| *read).map(|_| bytes)
}

/// Writes bytes from byte `start` of an array of numbers on.
pub(crate) fn write_raw(interp: &mut Interpreter, buffer: Handle, start: i32, bytes: &[u8]) -> ExecResult<()> {
    match interp.heap.with_mut::<ClrArray, _>(buffer, |a| a.storage.write_raw(start as usize, bytes)) {
        Some(true) => Ok(()),
        _ if bytes.is_empty() => Ok(()),
        _ => Err(out_of_range()),
    }
}

/// The elements a span shows.
pub(crate) fn contents(interp: &mut Interpreter, source: Source, start: i32, length: i32) -> ExecResult<Vec<Value>> {
    match source {
        Source::Array(array) => {
            let slot = |a: &ClrArray, n: i32| a.storage.get((start + n) as usize).unwrap_or(Value::Null);
            let items = interp.heap.with::<ClrArray, _>(array, |a| (0..length).map(|n| slot(a, n)).collect());
            Ok(items.unwrap_or_else(|| vec![Value::Null; length.max(0) as usize]))
        }
        Source::Text(units) => {
            Ok(units.iter().skip(start as usize).take(length as usize).map(|u| Value::I32(*u as i32)).collect())
        }
        Source::Raw { buffer, width, of } => {
            let bytes = raw_bytes(interp, buffer, start, length * width).ok_or_else(out_of_range)?;
            if !of.is_valid() && width == 1 {
                return Ok(bytes.into_iter().map(|b| Value::I32(b as i32)).collect());
            }
            interp
                .values_of_bytes(of, &bytes)
                .ok_or_else(|| ExecutionError::Unsupported("reading memory as a type whose byte layout is unknown".into()))
        }
        Source::Place { first: ByRef::StructField { base, slot }, .. } => {
            let Value::Struct(s) = interp.load_indirect_public(*base)? else { return Err(out_of_range()) };
            let from = slot as usize + start as usize;
            s.fields.get(from..from + length as usize).map(|v| v.to_vec()).ok_or_else(out_of_range)
        }
        Source::Place { first, of } => {
            let mut values = Vec::with_capacity(length.max(0) as usize);
            for n in start..start + length {
                let r = nth(interp, &first, of, n)?;
                values.push(interp.load_as(r, of)?);
            }
            Ok(values)
        }
    }
}

/// Copies the span in argument 0 to the one in argument 1, unless it is too
/// short.
fn copy_window(i: &mut Interpreter, a: &[Value]) -> ExecResult<bool> {
    let (from, from_start, length) = window_of(i, a, 0)?;
    let (to, to_start, room) = window_of(i, a, 1)?;
    if length > room {
        return Ok(false);
    }
    // Memory laid out in the same bytes is copied as bytes. Read before
    // writing: the two may overlap.
    if let (Some((buffer, at, width)), Some((target, into, same))) = (laid_out(i, &from, from_start), laid_out(i, &to, to_start)) {
        if width == same {
            if let Some(bytes) = raw_bytes(i, buffer, at, length * width) {
                return write_raw(i, target, into, &bytes).map(|()| true);
            }
        }
    }
    let values = contents(i, from, from_start, length)?;
    write_window(i, &to, to_start, &values).map(|()| true)
}

/// Where a window's bytes are: the buffer, the first byte and the width of an
/// element. None for references and structs.
pub(crate) fn laid_out(i: &Interpreter, source: &Source, start: i32) -> Option<(Handle, i32, i32)> {
    match *source {
        Source::Array(array) => {
            let width = i.heap.with::<ClrArray, _>(array, |a| a.storage.element_width()).flatten()? as i32;
            Some((array, start * width, width))
        }
        Source::Raw { buffer, width, .. } => Some((buffer, start, width)),
        Source::Text(_) | Source::Place { .. } => None,
    }
}

/// Writes `values` into the window `(source, start)`.
pub(crate) fn write_window(i: &mut Interpreter, source: &Source, start: i32, values: &[Value]) -> ExecResult<()> {
    match *source {
        Source::Place { ref first, of } => {
            for (n, v) in values.iter().enumerate() {
                let r = nth(i, first, of, start + n as i32)?;
                i.store_as(r, of, v.clone())?;
            }
            Ok(())
        }
        Source::Array(array) => {
            let start = start as usize;
            i.heap.with_mut::<ClrArray, _>(array, |arr| {
                for (n, v) in values.iter().enumerate() {
                    arr.storage.set(start + n, v);
                }
            });
            Ok(())
        }
        Source::Raw { buffer, of, .. } => {
            let of = if of.is_valid() { of } else { i.loader.primitive_type(rustclr_core::Primitive::Byte) };
            let bytes = i
                .bytes_of_values(of, values)
                .ok_or_else(|| ExecutionError::Unsupported("writing memory as a type whose byte layout is unknown".into()))?;
            write_raw(i, buffer, start, &bytes)
        }
        Source::Text(_) => Err(ExecutionError::MissingImplementation("writing through a span over a string".into())),
    }
}

/// The characters a span or memory shows, `stackalloc char[]` included.
pub(crate) fn char_units(interp: &mut Interpreter, args: &[Value], index: usize) -> ExecResult<Vec<u16>> {
    let (source, start, length) = window_of(interp, args, index)?;
    if let Source::Raw { buffer, width: 2, .. } = source {
        let bytes = raw_bytes(interp, buffer, start, length * 2).ok_or_else(out_of_range)?;
        return Ok(bytes.chunks_exact(2).map(|u| u16::from_le_bytes([u[0], u[1]])).collect());
    }
    if let Source::Array(array) = source {
        let units = interp.heap.with::<ClrArray, _>(array, |a| match &a.storage {
            rustclr_core::ArrayStorage::Char(v) => v.get(start as usize..(start + length) as usize).map(<[u16]>::to_vec),
            _ => None,
        });
        if let Some(units) = units.flatten() {
            return Ok(units);
        }
    }
    Ok(contents(interp, source, start, length)?.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect())
}

/// `count` characters from the `start`th on of what a `char*` points at.
pub(crate) fn units_at(interp: &mut Interpreter, pointer: &Value, start: i32, count: i32) -> ExecResult<Vec<u16>> {
    let mut units = Vec::with_capacity(count.max(0) as usize);
    let pointer = &interp.as_pointer_value(pointer.clone());
    for n in start..start + count {
        let v = match pointer {
            Value::Ptr(p) => interp.read_pointer(p.offset_by(2 * n as i64), 2)?,
            Value::NativeInt(0) | Value::I32(0) | Value::I64(0) | Value::Null => break,
            Value::Ref(r @ ByRef::Bytes { .. }) => {
                let at = interp.moved(r, 2 * n as i64);
                interp.load_as(at, interp.loader.primitive_type(rustclr_core::Primitive::Char))?
            }
            other => match advance(other.clone(), n)? {
                Value::Ref(r) => interp.load_indirect_public(r)?,
                v => v,
            },
        };
        units.push(v.as_i32().unwrap_or(0) as u16);
    }
    Ok(units)
}

/// Writes characters to the start of the span that is argument `index`.
pub(crate) fn write_units(interp: &mut Interpreter, args: &[Value], index: usize, units: &[u16]) -> ExecResult<()> {
    let (source, start, length) = window_of(interp, args, index)?;
    if units.len() > length.max(0) as usize {
        return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Destination is too short."));
    }
    match source {
        Source::Raw { buffer, width: 2, .. } => {
            let bytes: Vec<u8> = units.iter().flat_map(|u| u.to_le_bytes()).collect();
            write_raw(interp, buffer, start, &bytes)?;
        }
        Source::Raw { buffer, width: 1, .. } => {
            let bytes: Vec<u8> = units.iter().map(|u| *u as u8).collect();
            write_raw(interp, buffer, start, &bytes)?;
        }
        Source::Array(to) => {
            let start = start as usize;
            interp.heap.with_mut::<ClrArray, _>(to, |arr| {
                for (n, u) in units.iter().enumerate() {
                    arr.storage.set(start + n, &Value::I32(*u as i32));
                }
            });
        }
        place @ Source::Place { .. } => {
            let values: Vec<Value> = units.iter().map(|u| Value::I32(*u as i32)).collect();
            write_window(interp, &place, start, &values)?;
        }
        _ => return Err(ExecutionError::MissingImplementation("writing characters to this span".into())),
    }
    Ok(())
}

/// Writes bytes to the start of the span that is argument `index`.
pub(crate) fn write_bytes(interp: &mut Interpreter, args: &[Value], index: usize, bytes: &[u8]) -> ExecResult<()> {
    let units: Vec<u16> = bytes.iter().map(|b| *b as u16).collect();
    write_units(interp, args, index, &units)
}

/// Reads argument `index` as a span: source, start and length.
pub(crate) fn window_of(
    interp: &mut Interpreter,
    args: &[Value],
    index: usize,
) -> ExecResult<(Source, i32, i32)> {
    let value = arg(interp, args, index)?;
    let Some(handle) = value.as_handle().filter(|h| !h.is_null()) else {
        // `default(Span<T>)` is empty rather than absent, exactly as in .NET.
        return Ok((Source::Array(Handle::NULL), 0, 0));
    };

    // A string standing for a span over its own characters.
    if let Some(units) = interp.heap.with::<ClrString, _>(handle, |s| s.units.clone()) {
        let length = units.len() as i32;
        return Ok((Source::Text(units), 0, length));
    }
    // A bare array: the whole of it.
    if let Ok(length) = array_length(interp, handle) {
        return Ok((Source::Array(handle), 0, length));
    }
    // A window object.
    let start = field(interp, handle, START).as_i32().unwrap_or(0);
    let length = field(interp, handle, LENGTH).as_i32().unwrap_or(0);
    let source = field(interp, handle, SOURCE);
    let (width, of) = width_of(&field(interp, handle, WIDTH)).unwrap_or((0, TypeId::INVALID));
    if let Value::Ref(first) = source {
        return Ok((Source::Place { first, of }, start, length));
    }
    let source = source.as_handle().unwrap_or(Handle::NULL);
    let source = if width > 0 {
        Source::Raw { buffer: source, width, of }
    } else {
        Source::Array(source)
    };
    Ok((source, start, length))
}

fn same_stretch(i: &mut Interpreter, a: &[Value]) -> ExecResult<bool> {
    let (x, from_x, n) = window_of(i, a, 0)?;
    let (y, from_y, m) = window_of(i, a, 1)?;
    if n == m && matches!(x, Source::Text(_)) != matches!(y, Source::Text(_)) {
        return Ok(char_units(i, a, 0)? == char_units(i, a, 1)?);
    }
    Ok(n == m
        && match (x, y) {
            _ if n == 0 => true,
            (Source::Array(x), Source::Array(y)) => x == y && from_x == from_y,
            (Source::Raw { buffer: x, .. }, Source::Raw { buffer: y, .. }) => x == y && from_x == from_y,
            // A string's span is the string itself here, so where it began is
            // not kept: its characters answer.
            (Source::Text(x), Source::Text(y)) => x == y,
            (Source::Place { first: x, .. }, Source::Place { first: y, .. }) => x == y && from_x == from_y,
            _ => false,
        })
}

pub(crate) fn array_length(interp: &mut Interpreter, handle: Handle) -> ExecResult<i32> {
    interp
        .heap
        .with::<ClrArray, _>(handle, |a| a.len() as i32)
        .ok_or_else(|| ExecutionError::MissingImplementation("not an array".into()))
}

pub(crate) fn new_window(
    interp: &mut Interpreter,
    array: Handle,
    start: i32,
    length: i32,
) -> ExecResult<Handle> {
    let Some(type_id) = interp.loader.registry.find_type_by_name(SPAN) else {
        return Err(ExecutionError::MissingImplementation(
            "Span`1 is not registered".into(),
        ));
    };
    let window = interp.alloc_object(type_id);
    set_field(interp, window, SOURCE, Value::Obj(array));
    set_field(interp, window, START, Value::I32(start));
    set_field(interp, window, LENGTH, Value::I32(length));
    set_field(interp, window, WIDTH, Value::I32(0));
    Ok(window)
}

/// A window onto raw memory: start is in bytes, `width` is the element size
/// and `of` the type of an element.
pub(crate) fn new_raw_window(
    interp: &mut Interpreter,
    buffer: Handle,
    start: i32,
    length: i32,
    width: i32,
    of: TypeId,
) -> ExecResult<Handle> {
    let window = new_window(interp, buffer, start, length)?;
    let of = if of.is_valid() { of.0 as i64 + 1 } else { 0 };
    set_field(interp, window, WIDTH, Value::I64(of << 32 | width as i64));
    Ok(window)
}

/// A window onto variables by a reference to the first of them.
fn new_place_window(interp: &mut Interpreter, first: ByRef, start: i32, length: i32, of: TypeId) -> ExecResult<Handle> {
    let window = new_window(interp, Handle::NULL, start, length)?;
    let of = if of.is_valid() { of.0 as i64 + 1 } else { 0 };
    set_field(interp, window, SOURCE, Value::Ref(first));
    set_field(interp, window, WIDTH, Value::I64(of << 32));
    Ok(window)
}

/// `MemoryMarshal.Cast<TFrom, TTo>(span)`: the same memory as elements of
/// another type. A string's characters have no such memory: they are copied,
/// which is seen only by who writes through the span.
pub(crate) fn cast_window(interp: &mut Interpreter, args: &[Value], from: Option<TypeId>, to: TypeId) -> ExecResult<Option<Value>> {
    let (source, start, length) = window_of(interp, args, 0)?;
    let size = interp
        .image_size(to)
        .ok_or_else(|| ExecutionError::exception(ClrExceptionKind::Argument, "Cannot use this type: it is a reference or contains references."))? as i32;
    // Structs in an array have a byte image each.
    let place = match &source {
        Source::Place { first, of } => Some((first.clone(), *of)),
        Source::Array(array) if !array.is_null() && laid_out(interp, &source, start).is_none() => {
            from.map(|of| (ByRef::ArrayElement { array: *array, index: 0 }, of))
        }
        _ => None,
    };
    if let Some((first, of)) = place {
        if let Some(width) = interp.image_size(of) {
            let first = nth(interp, &first, of, start)?;
            let first = interp.as_bytes(first);
            let count = length * width as i32 / size;
            return Ok(Some(Value::Obj(new_place_window(interp, first, 0, count, to)?)));
        }
    }
    let (buffer, at, bytes) = match laid_out(interp, &source, start) {
        Some((buffer, at, width)) => (buffer, at, length * width),
        None => {
            let held = match source {
                Source::Array(h) if h.is_null() => Vec::new(),
                Source::Text(units) => units[start as usize..(start + length) as usize].iter().flat_map(|u| u.to_le_bytes()).collect(),
                other => {
                    let values = contents(interp, other, start, length)?;
                    from.and_then(|t| interp.bytes_of_values(t, &values))
                        .ok_or_else(|| ExecutionError::exception(ClrExceptionKind::Argument, "Cannot use this type: it is a reference or contains references."))?
                }
            };
            (crate::support::byte_array(interp, &held), 0, held.len() as i32)
        }
    };
    // Back to what the array holds: a window on its elements.
    let own = interp.heap.with::<ClrArray, _>(buffer, |a| a.element_type);
    if own == Some(to) && at % size == 0 {
        return Ok(Some(Value::Obj(new_window(interp, buffer, at / size, bytes / size)?)));
    }
    Ok(Some(Value::Obj(new_raw_window(interp, buffer, at, bytes / size, size, to)?)))
}

/// A string standing for a span has no elements to refer to. The first time one
/// is asked for, the span the caller holds becomes a window over a copy of the
/// characters; the array is returned.
fn settle(interp: &mut Interpreter, args: &[Value], units: Vec<u16>) -> ExecResult<Handle> {
    let length = units.len() as i32;
    let array = crate::support::char_array_of(interp, units);
    if let Some(Value::Ref(_)) = args.first() {
        let window = new_window(interp, array, 0, length)?;
        write_this(interp, args, window)?;
    }
    Ok(array)
}

/// Writes a constructed span through `this`, which is a managed pointer.
///
/// `newobj` reads the same slot back out of the cell it made, so returning
/// nothing serves both the `newobj` and the `ldloca; call .ctor` shapes.
fn write_this(
    interp: &mut Interpreter,
    args: &[Value],
    window: Handle,
) -> ExecResult<Option<Value>> {
    match args.first() {
        Some(Value::Ref(target)) => {
            interp.store_indirect_public(target.clone(), Value::Obj(window))?;
            Ok(None)
        }
        _ => Ok(Some(Value::Obj(window))),
    }
}

/// `AsSpan` and `AsMemory` of an array, a string or an `ArraySegment`, whole or
/// from a start, a start and a length, an `Index` or a `Range`.
fn window_over(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let whole = arg(i, a, 0)?;
    let (mut handle, base, available, names) = match &whole {
        Value::Struct(segment) => {
            let part = |n: usize| segment.fields.get(n).cloned().unwrap_or(Value::Null);
            (part(0).as_handle().unwrap_or(Handle::NULL), part(1).as_i32().unwrap_or(0), part(2).as_i32().unwrap_or(0), true)
        }
        other => (other.as_handle().unwrap_or(Handle::NULL), 0, -1, false),
    };
    let mut names = names;
    let mut available = available;
    if !handle.is_null() && available < 0 {
        // `"text".AsSpan()`: a string never changes, so a read-only window
        // over a copy of its characters reads exactly as one over the string.
        if let Some(text) = i.heap.with::<ClrString, _>(handle, |s| s.units.clone()) {
            handle = crate::support::char_array_of(i, text);
            names = true;
        }
        available = array_length(i, handle)?;
    }
    let available = available.max(0);
    let out = |name: &str| {
        let name = if names { format!(" (Parameter '{name}')") } else { String::new() };
        ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, format!("Specified argument was out of the range of valid values.{name}"))
    };
    // An `Index` counts from the end as `~n`.
    let place = |v: &Value| v.as_i32().map_or(0, |n| if n < 0 { available + n + 1 } else { n });
    let (start, length) = match a.len() {
        0 | 1 => (0, available),
        2 => match arg(i, a, 1)? {
            Value::Struct(range) => {
                let (from, to) = (range.fields.first().map_or(0, place), range.fields.get(1).map_or(0, place));
                if from < 0 || to > available || from > to {
                    return Err(ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'length')"));
                }
                (from, to - from)
            }
            start => {
                let method = i.current_native_method();
                let number = method.is_some_and(|m| matches!(i.loader.registry.method(m).signature.params.get(1).map(|p| p.unwrap_modifiers()), Some(rustclr_core::metadata::TypeSig::I4)));
                let start = if number { start.as_i32().unwrap_or(0) } else { place(&start) };
                (start, available.wrapping_sub(start))
            }
        },
        _ => (arg(i, a, 1)?.as_i32().unwrap_or(0), arg(i, a, 2)?.as_i32().unwrap_or(0)),
    };
    if start < 0 || start > available {
        return Err(out("start"));
    }
    if length < 0 || length > available - start {
        return Err(out(if matches!(whole, Value::Struct(_)) { "length" } else { "start" }));
    }
    if handle.is_null() {
        return Ok(Some(Value::Null));
    }
    Ok(Some(Value::Obj(new_window(i, handle, base + start, length)?)))
}

fn bounds(start: i32, length: i32, available: i32) -> ExecResult<()> {
    if start < 0 || length < 0 || start + length > available {
        return Err(out_of_range());
    }
    Ok(())
}

fn out_of_range() -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::IndexOutOfRange,
        "Index was outside the bounds of the span.",
    )
}

/// How many bytes of an RVA field's blob actually belong to it.
///
/// Roslyn gives every array initialiser a field whose type is a synthetic
/// struct named `__StaticArrayInitTypeSize=N` — one per distinct size, and the
/// size is in the name because that is the only place it is written down
/// without reading `ClassLayout`. `None` when the name says nothing, which
/// leaves the caller with the whole blob and the same behaviour as before.
fn blob_size(
    interp: &Interpreter,
    assembly: rustclr_core::AssemblyId,
    token: rustclr_core::metadata::Token,
) -> Option<usize> {
    let field = interp
        .loader
        .resolve_field_token(interp.loader.assembly(assembly), token)?;
    // Not `field_type`: `<PrivateImplementationDetails>` and its nested structs
    // are not loaded as runtime types, so that stays `INVALID`. The signature
    // still names the `TypeDef`, which resolves on its own.
    let signature = interp.loader.registry.field(field).signature.clone();
    use rustclr_core::metadata::TypeSig;
    let type_token = match signature.unwrap_modifiers() {
        TypeSig::ValueType(token) => token,
        // Of 1, 2, 4 and 8 bytes there are structs already.
        TypeSig::Boolean | TypeSig::I1 | TypeSig::U1 => return Some(1),
        TypeSig::Char | TypeSig::I2 | TypeSig::U2 => return Some(2),
        TypeSig::I4 | TypeSig::U4 | TypeSig::R4 => return Some(4),
        TypeSig::I8 | TypeSig::U8 | TypeSig::R8 => return Some(8),
        _ => return None,
    };
    let type_id = interp
        .loader
        .resolve_type_token(interp.loader.assembly(assembly), *type_token)?;
    let name = &interp.loader.registry.ty(type_id).name;
    // `__StaticArrayInitTypeSize=4_Align=2` — the trailing `=` belongs to the
    // alignment, so take the digits after `Size=` rather than the last field.
    // Reading the wrong one gave a two-character span a length of one.
    let digits = name.split_once("Size=")?.1;
    let end = digits.find(|c: char| !c.is_ascii_digit()).unwrap_or(digits.len());
    digits[..end].parse().ok()
}

/// `RuntimeHelpers.CreateSpan<T>(fieldHandle)`.
fn create_span(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let raw = arg(interp, args, 0)?.as_i64().unwrap_or(0) as u32;
    let token = rustclr_core::metadata::Token(raw);
    let Some(assembly) = interp.current_assembly() else {
        return Ok(Some(Value::Null));
    };
    // The element width is not in the field handle either: it is `T`, the
    // method's type argument. `[1, 2, 3]` as a `ReadOnlySpan<int>` is this
    // call with `T = int`, and reading it at `char`'s two bytes made six
    // elements of it — `1,0,2,0,3,0` — which is what `ImmutableList.Create`
    // (bound to its span overload by C# 13) built a list from.
    let Some(element) = crate::extras::type_arg(interp, 0) else {
        return Err(ExecutionError::InvalidProgram(String::from(
            "RuntimeHelpers.CreateSpan<T> was called without its type argument",
        )));
    };
    Ok(Some(match constant_window(interp, element, assembly, token, None)? {
        Some(window) => Value::Obj(window),
        None => Value::Null,
    }))
}

/// `"text"u8` and constant byte spans: `ldsflda` of a field whose data lies in
/// the image, its length, and `new ReadOnlySpan<T>(void*, int)`. Such a field
/// is never written, so one copy of the bytes, kept, reads the same.
pub(crate) fn literal_span(
    interp: &mut Interpreter,
    args: &[Value],
    type_id: rustclr_core::types::TypeId,
    slot: u32,
) -> ExecResult<Option<Value>> {
    let length = arg(interp, args, 2)?.as_i32().unwrap_or(0).max(0) as usize;
    // A static reference carries the field's id as its slot.
    let registry = &interp.loader.registry;
    let token = registry.field(rustclr_core::types::FieldId(slot)).token;
    let assembly = registry.ty(type_id).assembly;
    let element = interp.current_type_arguments().first().copied();
    let window = match element {
        Some(element) => constant_window(interp, element, assembly, token, Some(length))?,
        None => None,
    };
    let Some(window) = window else {
        return Err(ExecutionError::Unsupported("a span over a static field that is not constant data".into()));
    };
    write_this(interp, args, window)
}

/// A span over the one value a reference points at. An array element is
/// windowed in place, and so is any other variable.
pub(crate) fn single_span(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Option<Value>>> {
    let Some(Value::Ref(target)) = args.get(1).cloned() else { return Ok(None) };
    let Some(element) = interp.current_type_arguments().first().copied() else { return Ok(None) };
    let window = match target {
        rustclr_core::ByRef::ArrayElement { array, index } => new_window(interp, array, index as i32, 1)?,
        target => new_place_window(interp, target, 0, 1, element)?,
    };
    Ok(Some(write_this(interp, args, window)?))
}

/// A window over the array of `element` with the constant data of a field, of
/// `length` elements or all it has; `None` if the field has none.
///
/// The array is made once. In .NET the data stands in the image, at one
/// address: `static byte* Empty => (byte*)Unsafe.AsPointer(ref
/// MemoryMarshal.GetReference(" "u8))` must be the same pointer every time.
fn constant_window(
    interp: &mut Interpreter,
    element: rustclr_core::types::TypeId,
    assembly: rustclr_core::AssemblyId,
    token: rustclr_core::metadata::Token,
    length: Option<usize>,
) -> ExecResult<Option<Handle>> {
    let key = (assembly.index() as u32, token.row(), element);
    let array = match interp.process.constant(key) {
        Some(array) => array,
        None => {
            let Some(data) = interp.loader.field_initial_data(assembly, token).map(|d| d.to_vec()) else { return Ok(None) };
            let width = element_width(interp, element)?;
            // The blob runs to the end of its section, because metadata does not
            // record an RVA field's length — `InitializeArray` gets away with
            // that because the array it fills bounds the copy, and a span has
            // nothing to bound it. The size comes from the field's *type*:
            // Roslyn emits one synthetic struct per distinct size and puts the
            // size in its name.
            let size = blob_size(interp, assembly, token);
            let bytes = size.or(length.map(|n| n * width)).unwrap_or(data.len()).min(data.len());
            let made = constant_array(interp, element, width, &data[..bytes]);
            match size {
                Some(_) => interp.process.keep_constant(key, made),
                None => made,
            }
        }
    };
    let whole = interp.heap.with::<ClrArray, _>(array, |a| a.len()).unwrap_or(0);
    new_window(interp, array, 0, length.unwrap_or(whole).min(whole) as i32).map(Some)
}

fn constant_array(interp: &mut Interpreter, element: rustclr_core::types::TypeId, width: usize, data: &[u8]) -> Handle {
    let count = data.len() / width;
    let array = interp.alloc_array(element, count);
    let underlying = crate::runtime::enum_underlying(interp, element)
        .filter(|_| interp.loader.registry.ty(element).kind == rustclr_core::types::TypeKind::Enum);
    let blob = &data[..count * width];
    interp.heap.with_mut::<ClrArray, _>(array, |a| match (&mut a.storage, underlying) {
        (rustclr_core::ArrayStorage::Values(values), Some(p)) => crate::runtime::copy_enum_data(values, p, blob),
        (storage, _) => crate::runtime::copy_initial_data(storage, blob),
    });
    array
}

/// Bytes per element of a constant span: a primitive's size, or an enum's
/// underlying one. Roslyn emits `CreateSpan` only for those, so anything else
/// is refused rather than read at a guessed width.
fn element_width(interp: &Interpreter, element: rustclr_core::types::TypeId) -> ExecResult<usize> {
    use rustclr_core::types::{Primitive as P, TypeKind};
    let ty = interp.loader.registry.ty(element);
    let primitive = match ty.primitive {
        Some(p) => Some(p),
        None if ty.kind == TypeKind::Enum => crate::runtime::enum_underlying(interp, element),
        None => None,
    };
    match primitive {
        Some(P::SByte | P::Byte | P::Boolean) => Ok(1),
        Some(P::Int16 | P::UInt16 | P::Char) => Ok(2),
        Some(P::Int32 | P::UInt32 | P::Single) => Ok(4),
        Some(P::Int64 | P::UInt64 | P::Double) => Ok(8),
        _ => Err(ExecutionError::InvalidProgram(format!(
            "RuntimeHelpers.CreateSpan<{}> has no constant-data form this runtime reads",
            ty.full_name()
        ))),
    }
}

/// Every element a span window is looking at.
///
/// Exported because `String.Concat(ReadOnlySpan<string>)` — which is what
/// `string.Concat(a, b, c, d, e)` binds to on .NET 9 and later — needs to read
/// one, and a span is a window rather than an array: source, start, length.
/// Reading `Source` directly from `strings.rs` would put this file's slot
/// layout in two places.
pub fn window_values(interp: &mut Interpreter, window: Value) -> Option<Vec<Value>> {
    let Value::Obj(handle) = window else { return None };
    if handle.is_null() {
        return None;
    }
    // Only a span window has these four slots filled this way; anything else
    // reads as `None` and the caller falls back rather than guessing.
    let fields = interp
        .heap
        .with::<rustclr_core::ClrObject, _>(handle, |o| o.fields.clone())?;
    if fields.len() <= WIDTH {
        return None;
    }
    let nothing = match &fields[SOURCE] {
        Value::Ref(_) => false,
        source => source.as_handle()?.is_null(),
    };
    let length = fields[LENGTH].as_i32().unwrap_or(0);
    if nothing || length < 0 {
        return None;
    }
    values(interp, &Value::Obj(handle))
}

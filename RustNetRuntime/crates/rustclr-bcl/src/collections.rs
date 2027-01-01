//! `System.Collections.Generic`: `List<T>`, `Dictionary<K,V>`, `HashSet<T>`,
//! `Queue<T>` and `Stack<T>`.
//!
//! These are the types that separate "runs a test program" from "runs real
//! code", and none of them can be managed code here — their bodies live in
//! CoreLib, which this runtime does not load. Each is a native type whose state
//! is held in ordinary managed arrays, so the collector traces the elements
//! with no special case and nothing needs pinning.
//!
//! # Why erasure is not a problem for these types
//!
//! Generic *types* are erased: `List<int>` and `List<string>` share one
//! `RuntimeType`, and the binding key for `Add` is
//! `List`1::Add(!0)` whatever `T` is. That would be a correctness problem if
//! storage were typed — but the element storage is `Value`, which already
//! carries its own shape. An `I32` slot and an `Obj` slot are distinguishable
//! without ever consulting a type argument, so `List<int>` holds unboxed
//! integers and `List<string>` holds string references, from the same code.
//!
//! # Hashing
//!
//! `Dictionary` and `HashSet` are chained hash tables: a bucket array of
//! 1-based entry indices, a `next` array threading each chain, and parallel
//! key/value arrays in insertion order. Enumeration walks the entry arrays, so
//! it yields insertion order — which is what .NET does too, absent removals.
//!
//! `Remove` rehashes the whole table rather than keeping a free list. That
//! makes removal O(n) and every other operation O(1), and it keeps enumeration
//! in insertion order after a removal, which .NET does not guarantee. The
//! trade is deliberate: removal is the rare operation, and a predictable
//! iteration order is worth more here than an asymptotically better `Remove`.

use crate::support::*;
use rustclr_core::{
    ClrArray, ClrBox, ClrDelegate, ClrExceptionKind, ClrObject, ClrString, ExecResult,
    ExecutionError, Interpreter, MethodId, MethodKind, TypeId, Value, DEFAULT_COMPARER_FIELD,
};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

const GENERIC: &str = "System.Collections.Generic";

/// .NET's words for an index a `List<T>` has nothing at.
fn outside_list() -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::ArgumentOutOfRange,
        "Index was out of range. Must be non-negative and less than the size of the collection. (Parameter 'index')",
    )
}

fn outside_insert() -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::ArgumentOutOfRange,
        "Index must be within the bounds of the List. (Parameter 'index')",
    )
}

pub fn register(interp: &mut Interpreter) {
    register_list(interp);
    register_dictionary(interp);
    register_hash_set(interp);
    register_queue(interp);
    register_stack(interp);
    register_key_value_pair(interp);
    register_enumerators(interp);
    register_comparers(interp);
}

/// Leaks a stable key string; the native table holds it for the process life.
fn key(type_name: &str, member: &str) -> &'static str {
    Box::leak(format!("{GENERIC}.{type_name}::{member}").into_boxed_str())
}

// -- shared storage plumbing -------------------------------------------------

/// Reads field `slot` of a native collection object.
pub(crate) fn field(interp: &Interpreter, this: Handle, slot: usize) -> Value {
    interp
        .heap.with::<ClrObject, _>(this, |o| o.fields.get(slot).cloned()).flatten()
        .unwrap_or(Value::Null)
}

pub(crate) fn set_field(interp: &mut Interpreter, this: Handle, slot: usize, value: Value) {
    interp.heap.with_mut::<ClrObject, _>(this, |o| {
        if let Some(f) = o.fields.get_mut(slot) {
            *f = value;
        }
    });
}

pub(crate) fn field_handle(interp: &Interpreter, this: Handle, slot: usize) -> Handle {
    match field(interp, this, slot) {
        Value::Obj(h) => h,
        _ => Handle::NULL,
    }
}

/// The elements of a `Values`-backed array.
pub(crate) fn elements(interp: &Interpreter, array: Handle) -> Vec<Value> {
    interp
        .heap
        .with::<ClrArray, _>(array, |a| (0..a.len()).filter_map(|i| a.storage.get(i)).collect())
        .unwrap_or_default()
}

pub(crate) fn element_count(interp: &Interpreter, array: Handle) -> usize {
    interp.heap.with::<ClrArray, _>(array, |a| a.len()).unwrap_or(0)
}

pub(crate) fn element_at(interp: &Interpreter, array: Handle, index: usize) -> Option<Value> {
    interp.heap.with::<ClrArray, _>(array, |a| a.storage.get(index)).flatten()
}

/// Applies `edit` to the backing vector of a `Values` array.
///
/// Returns `None` when the handle is not untyped storage, which can only
/// happen if a collection's field was overwritten from outside — every path in
/// this module allocates with [`Interpreter::alloc_value_array`].
pub(crate) fn with_values<R>(
    interp: &mut Interpreter,
    array: Handle,
    edit: impl FnOnce(&mut Vec<Value>) -> R,
) -> Option<R> {
    // The edit runs *inside* the closure. Returning `values_mut()` and applying
    // `edit` afterwards is the obvious shape and does not compile: the borrow
    // would outlive the lock the heap is held under.
    interp
        .heap
        .with_mut::<ClrArray, _>(array, |a| a.storage.values_mut().map(edit))
        .flatten()
}

/// `this` as a handle, refusing a null receiver the way the CLR does.
pub(crate) fn receiver(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Handle> {
    let h = arg_handle(interp, args, 0)?;
    if h.is_null() {
        return Err(ExecutionError::null_reference());
    }
    Ok(h)
}

pub(crate) fn invalid_operation(message: &str) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::InvalidOperation, message.to_string())
}

/// What a read-only collection answers to being changed.
pub(crate) fn read_only() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::NotSupported, "Collection is read-only.")
}

fn key_not_found(interp: &mut Interpreter, k: &Value) -> ExecutionError {
    let rendered = display(interp, k);
    // .NET's type, not `InvalidOperationException`: a `catch` names the type,
    // and a matching message under the wrong type catches nothing.
    ExecutionError::exception(
        ClrExceptionKind::Managed("System.Collections.Generic.KeyNotFoundException".into()),
        format!("The given key '{rendered}' was not present in the dictionary."),
    )
}

// -- value equality and hashing ----------------------------------------------

/// Whether these are boxes of two types: a boxed `1` is no boxed `1L`, and an
/// enum member not its number.
pub(crate) fn boxed_apart(interp: &Interpreter, a: &Value, b: &Value) -> bool {
    let of = |v: &Value| v.as_handle().filter(|h| !h.is_null()).and_then(|h| interp.heap.with::<ClrBox, _>(h, |b| b.type_id));
    let Some(x) = of(a) else { return false };
    of(b).is_some_and(|y| !interp.loader.registry.same_type(x, y))
}

/// Structural equality for collection elements and dictionary keys.
///
/// Numbers compare by value across the widths the evaluation stack collapses,
/// strings by content, and boxes by the value inside — so `dict[1]` finds the
/// entry added as a boxed `int`. Reference types compare by identity. A type
/// that overrides `Equals` is asked by [`crate::equality::equal`], which is
/// what collections use and which falls back to this.
pub fn values_equal(interp: &Interpreter, a: &Value, b: &Value) -> bool {
    if boxed_apart(interp, a, b) {
        return false;
    }
    let a = unbox(interp, a);
    let b = unbox(interp, b);
    if crate::decimal::is_decimal(interp, &a) || crate::decimal::is_decimal(interp, &b) {
        return crate::decimal::is_decimal(interp, &a)
            && crate::decimal::is_decimal(interp, &b)
            && crate::decimal::decode(&a).cmp(&crate::decimal::decode(&b)).is_eq();
    }
    match (&a, &b) {
        (Value::Null, Value::Null) => true,
        (Value::Null, _) | (_, Value::Null) => false,
        // `Equals`, not `==`: no number is equal to itself.
        (Value::F(x), Value::F(y)) => x == y || (x.is_nan() && y.is_nan()),
        (Value::F(x), other) | (other, Value::F(x)) => {
            as_number(other).map(|y| *x == y).unwrap_or(false)
        }
        (Value::Obj(x), Value::Obj(y)) => {
            if x == y {
                return true;
            }
            // One borrow at a time. Two live at once is the only shape in
            // this runtime that a single heap lock could not serve, so the
            // units are copied out rather than compared in place.
            let left = interp.heap.with::<ClrString, _>(*x, |s| s.units.clone());
            let right = interp.heap.with::<ClrString, _>(*y, |s| s.units.clone());
            match (left, right) {
                (Some(sx), Some(sy)) => sx == sy,
                (None, None) => match (interp.type_from_object(*x), interp.type_from_object(*y)) {
                    (Some(a), Some(b)) => a == b,
                    (None, None) if is_uri(interp, *x) && is_uri(interp, *y) => {
                        crate::uri::identity(interp, *x) == crate::uri::identity(interp, *y)
                    }
                    // Each search makes its own `PropertyInfo`, and two for
                    // the same property are equal.
                    (None, None) => {
                        let member = crate::reflection::member_identity(interp, *x);
                        match member {
                            Some(_) => member == crate::reflection::member_identity(interp, *y),
                            None => crate::extras::delegate_targets(interp, &a).is_some() && crate::extras::delegates_equal(interp, &a, &b),
                        }
                    }
                    _ => false,
                },
                _ => false,
            }
        }
        (Value::Obj(_), _) | (_, Value::Obj(_)) => false,
        _ => match (a.as_i64(), b.as_i64()) {
            (Some(x), Some(y)) => x == y,
            _ => a == b,
        },
    }
}

/// The storage a later change of `source` is written to: a `List<T>`'s, a
/// `T[]` itself, or that of the list a `Collection<T>` holds.
fn live_storage(i: &mut Interpreter, source: Handle) -> Option<Handle> {
    let mut h = source;
    for _ in 0..8 {
        if i.heap.with::<ClrArray, _>(h, |a| a.dimensions.len() == 1).unwrap_or(false) {
            return Some(h);
        }
        let t = i.type_of(h)?;
        let registry = &i.loader.registry;
        let is_a = |namespace: &str, name: &str| registry.base_chain(t).any(|b| registry.ty(b).is_named(namespace, name));
        if is_a("System.Collections.Generic", "List`1") {
            return Some(ensure_list(i, h));
        }
        let wraps = is_a("System.Collections.ObjectModel", "Collection`1") || is_a("System.Collections.ObjectModel", "ReadOnlyCollection`1");
        h = Some(field_handle(i, h, 0)).filter(|inner| wraps && !inner.is_null())?; // its first field is the list
    }
    None
}

/// Whether `array` was made as the storage of a list rather than as a `T[]`.
fn is_list_storage(i: &Interpreter, array: Handle) -> bool {
    let object = i.loader.core().object;
    i.heap.with::<ClrArray, _>(array, |a| a.element_type == object && matches!(a.storage, rustclr_core::ArrayStorage::Values(_))).unwrap_or(false)
}

/// Makes `this`, a new `ReadOnlyCollection<T>`, a view of `source`.
pub(crate) fn read_only_view(i: &mut Interpreter, this: Handle, source: &Value) -> ExecResult<()> {
    let Some(h) = source.as_handle().filter(|h| !h.is_null()) else {
        return Err(ExecutionError::exception(
            ClrExceptionKind::ArgumentNull,
            "Value cannot be null. (Parameter 'list')",
        ));
    };
    let array = if let Some(live) = live_storage(i, h) {
        live
    } else {
        let seed = sequence_values(i, source)?;
        let array = i.alloc_value_array(0);
        with_values(i, array, |v| *v = seed);
        array
    };
    set_field(i, this, LIST_ITEMS, Value::Obj(array));
    Ok(())
}

/// The numeric value of a slot, whatever width it holds.
///
/// `Value::as_f64` deliberately answers only for `F`, because IL conversion
/// and arithmetic must not silently widen an integer. Comparing collection
/// elements is the opposite case: a `List<double>` searched for an `int`
/// literal should find it, so this widens on purpose.
pub(crate) fn as_number(v: &Value) -> Option<f64> {
    match v {
        Value::I32(n) => Some(*n as f64),
        Value::I64(n) | Value::NativeInt(n) => Some(*n as f64),
        Value::F(f) => Some(*f),
        _ => None,
    }
}

/// Unwraps a box so a boxed `int` hashes and compares as the `int` it holds.
fn unbox(interp: &Interpreter, v: &Value) -> Value {
    match v {
        Value::Obj(h) => interp
            .heap
            .with::<ClrBox, _>(*h, |b| b.value.clone())
            .unwrap_or_else(|| v.clone()),
        other => other.clone(),
    }
}

/// A hash consistent with [`values_equal`].
///
/// Anything that compares equal must hash equal, so integers of every width
/// fold to the same `i64` hash and a `double` holding an integral value hashes
/// as that integer.
pub fn value_hash(interp: &Interpreter, v: &Value) -> u64 {
    let v = unbox(interp, v);
    if crate::decimal::is_decimal(interp, &v) {
        return mix(crate::decimal::decode(&v).hash() as u32 as u64);
    }
    match &v {
        Value::Null => 0,
        Value::F(f) => {
            // A `double` that compares equal to an integer must hash with it.
            if crate::fmath::fract(*f) == 0.0 && f.is_finite() && *f >= i64::MIN as f64 && *f <= i64::MAX as f64 {
                mix(*f as i64 as u64)
            } else {
                mix(f.to_bits())
            }
        }
        Value::Obj(h) => match interp.heap.with::<ClrString, _>(*h, |s| s.units.clone()) {
            Some(units) => {
                let mut acc = 0xcbf2_9ce4_8422_2325u64;
                for unit in &units {
                    acc ^= *unit as u64;
                    acc = acc.wrapping_mul(0x0000_0100_0000_01b3);
                }
                acc
            }
            None => match interp.type_from_object(*h) {
                Some(t) => mix(t.index() as u64),
                None if is_uri(interp, *h) => mix(crate::strings::string_hash(&crate::uri::identity(interp, *h)) as u32 as u64),
                None => match crate::reflection::member_identity(interp, *h) {
                    Some((_, id, _)) => mix(id as u32 as u64),
                    None => mix(crate::extras::delegate_hash(interp, *h).unwrap_or(h.to_bits())),
                },
            },
        },
        other => match other.as_i64() {
            Some(n) => mix(n as u64),
            None => 0,
        },
    }
}

/// An address compares by its text. It is the one class here that overrides
/// `Equals` natively, where no managed override can be found.
fn is_uri(interp: &Interpreter, h: Handle) -> bool {
    interp.old_type_of(h).is_some_and(|t| {
        let ty = interp.loader.registry.ty(t);
        ty.name == "Uri" && ty.namespace == "System"
    })
}

fn mix(mut x: u64) -> u64 {
    x ^= x >> 33;
    x = x.wrapping_mul(0xff51_afd7_ed55_8ccd);
    x ^= x >> 33;
    x = x.wrapping_mul(0xc4ce_b9fe_1a85_ec53);
    x ^ (x >> 33)
}

// -- List<T> -----------------------------------------------------------------

/// Slot 0 of a `List<T>`: the backing array, whose length *is* the count.
pub(crate) const LIST_ITEMS: usize = 0;

pub(crate) fn list_items(interp: &Interpreter, this: Handle) -> Handle {
    field_handle(interp, this, LIST_ITEMS)
}

/// Ensures the receiver has storage, so a `List<T>` reached before its
/// constructor ran still behaves as an empty list rather than throwing.
pub(crate) fn ensure_list(interp: &mut Interpreter, this: Handle) -> Handle {
    let existing = list_items(interp, this);
    if !existing.is_null() {
        return existing;
    }
    let array = interp.alloc_value_array(0);
    set_field(interp, this, LIST_ITEMS, Value::Obj(array));
    array
}

fn register_list(interp: &mut Interpreter) {
    for ctor in [".ctor()", ".ctor(int)", ".ctor/0", ".ctor/1"] {
        interp.register_native(key("List`1", ctor), |i, a| {
            let this = receiver(i, a)?;
            let array = i.alloc_value_array(0);
            set_field(i, this, LIST_ITEMS, Value::Obj(array));
            // `new List<T>(otherCollection)` copies the source in.
            if let Some(source) = a.get(1) {
                let seed = sequence_values(i, source)?;
                with_values(i, array, |v| *v = seed);
            }
            Ok(None)
        });
    }

    interp.register_native(key("List`1", "Add(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let array = ensure_list(i, this);
        let item = arg(i, a, 1)?;
        with_values(i, array, |v| v.push(item));
        Ok(None)
    });

    interp.register_native(key("List`1", "AddRange/1"), |i, a| {
        let this = receiver(i, a)?;
        let array = ensure_list(i, this);
        let source = a.get(1).cloned().unwrap_or(Value::Null);
        let extra = sequence_values(i, &source)?;
        with_values(i, array, |v| v.extend(extra));
        Ok(None)
    });

    interp.register_native(key("List`1", "get_Count()"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        Ok(Some(Value::I32(element_count(i, array) as i32)))
    });

    // Capacity is not modelled separately: the backing vector grows on demand,
    // so capacity and count are the same number. Reading it is harmless;
    // setting it is a hint this runtime does not need.
    interp.register_native(key("List`1", "get_Capacity()"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        Ok(Some(Value::I32(element_count(i, array) as i32)))
    });
    interp.register_native(key("List`1", "set_Capacity(int)"), |_, _| Ok(None));

    interp.register_native(key("List`1", "get_Item(int)"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        let index = arg_i32(i, a, 1)?;
        let count = element_count(i, array);
        if index < 0 || index as usize >= count {
            return Err(outside_list());
        }
        Ok(Some(element_at(i, array, index as usize).unwrap_or(Value::Null)))
    });

    interp.register_native(key("List`1", "set_Item(int,!0)"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        let index = arg_i32(i, a, 1)?;
        let item = arg(i, a, 2)?;
        let count = element_count(i, array);
        if index < 0 || index as usize >= count {
            return Err(outside_list());
        }
        with_values(i, array, |v| v[index as usize] = item);
        Ok(None)
    });

    interp.register_native(key("List`1", "Insert(int,!0)"), |i, a| {
        let this = receiver(i, a)?;
        let array = ensure_list(i, this);
        let index = arg_i32(i, a, 1)?;
        let item = arg(i, a, 2)?;
        let count = element_count(i, array);
        if index < 0 || index as usize > count {
            return Err(outside_insert());
        }
        with_values(i, array, |v| v.insert(index as usize, item));
        Ok(None)
    });

    interp.register_native(key("List`1", "RemoveAt(int)"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        let index = arg_i32(i, a, 1)?;
        let count = element_count(i, array);
        if index < 0 || index as usize >= count {
            return Err(outside_list());
        }
        with_values(i, array, |v| v.remove(index as usize));
        Ok(None)
    });

    interp.register_native(key("List`1", "Remove(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        let item = arg(i, a, 1)?;
        match index_of(i, array, &item)? {
            Some(index) => {
                with_values(i, array, |v| v.remove(index));
                Ok(Some(Value::I32(1)))
            }
            None => Ok(Some(Value::I32(0))),
        }
    });

    interp.register_native(key("List`1", "IndexOf(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        let item = arg(i, a, 1)?;
        Ok(Some(Value::I32(index_of(i, array, &item)?.map(|n| n as i32).unwrap_or(-1))))
    });

    interp.register_native(key("List`1", "Contains(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        let item = arg(i, a, 1)?;
        Ok(Some(Value::I32(index_of(i, array, &item)?.is_some() as i32)))
    });

    interp.register_native(key("List`1", "Clear()"), |i, a| {
        let this = receiver(i, a)?;
        let array = ensure_list(i, this);
        with_values(i, array, |v| v.clear());
        Ok(None)
    });

    interp.register_native(key("List`1", "Reverse()"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        with_values(i, array, |v| v.reverse());
        Ok(None)
    });

    // `Sort` with a comparer, which may be a `Comparison<T>` lambda or an
    // `IComparer<T>`. Both bind through arity; `comparison_from` tells them
    // apart by what the object is.
    interp.register_native(key("List`1", "Sort/1"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        let comparer = arg(i, a, 1)?;
        sort_with_comparer(i, array, comparer)
    });

    interp.register_native(key("List`1", "Sort()"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        sort_in_place(i, array)
    });

    interp.register_native(key("List`1", "ToArray()"), |i, a| {
        let this = receiver(i, a)?;
        let array = list_items(i, this);
        // A `T[]` of the element type the call site named: `List<float>`
        // gives a `float[]` (typed storage, `GetType()` says `Single[]`),
        // which is what code handing the array on -- to a P/Invoke, to
        // `Buffer.BlockCopy`, to `is float[]` -- expects. Untyped storage only
        // when the element type is unknown here.
        if let Some(element) = i.current_type_arguments().first().copied() {
            let count = element_count(i, array);
            return Ok(Some(crate::sequence::array_from(i, Some(element), array, 0, count)));
        }
        let values = elements(i, array);
        let copy = i.alloc_value_array(0);
        with_values(i, copy, |v| *v = values);
        Ok(Some(Value::Obj(copy)))
    });

    interp.register_native(key("List`1", "GetEnumerator()"), |i, a| {
        let this = receiver(i, a)?;
        let array = ensure_list(i, this);
        Ok(Some(told_by(new_enumerator(i, "List`1+Enumerator", array), i, this)))
    });

    // `new ReadOnlyCollection<T>(list)` is a view: sharing the storage is what
    // makes a later `list.Add` or `array[i] = x` visible through it. A list of
    // a program's own making is copied.
    interp.register_native("System.Collections.ObjectModel.ReadOnlyCollection`1::.ctor/1", |i, a| {
        let (this, source) = (receiver(i, a)?, arg(i, a, 1)?);
        read_only_view(i, this, &source)?;
        Ok(None)
    });
    // A collection expression for a `List<T>`: the list is sized, then written
    // through a span over its storage.
    interp.register_native("System.Runtime.InteropServices.CollectionsMarshal::SetCount/2", |i, a| {
        let list = crate::support::arg_handle(i, a, 0)?;
        let count = arg_i32(i, a, 1)?.max(0) as usize;
        let zero = crate::extras::default_of_arg(i, 0);
        let array = ensure_list(i, list);
        with_values(i, array, |v| v.resize(count, zero));
        Ok(None)
    });
    interp.register_native("System.Runtime.InteropServices.CollectionsMarshal::AsSpan/1", |i, a| {
        let Some(list) = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()) else {
            return Ok(Some(Value::Null));
        };
        let array = ensure_list(i, list);
        let count = element_count(i, array) as i32;
        Ok(Some(Value::Obj(crate::spans::new_window(i, array, 0, count)?)))
    });

    // Its members are the list's own; nothing else is declared on it.
    for member in ["get_Count()", "get_Item(int)", "IndexOf(!0)", "Contains(!0)", "GetEnumerator()"] {
        if let Some(f) = interp.native(&key("List`1", member)) {
            interp.register_native(format!("System.Collections.ObjectModel.ReadOnlyCollection`1::{member}"), f);
        }
    }
    // What `IList<T>` still offers of it.
    for member in ["Add(!0)", "Insert(int,!0)", "set_Item(int,!0)", "Remove(!0)", "RemoveAt(int)", "Clear()"] {
        interp.register_native(format!("System.Collections.ObjectModel.ReadOnlyCollection`1::{member}"), |_, _| Err(read_only()));
    }
    // For a class derived from it.
    // The list it is a view of, which it may write to.
    interp.register_native("System.Collections.ObjectModel.ReadOnlyCollection`1::get_Items()", |i, a| {
        let this = receiver(i, a)?;
        let items = ensure_list(i, this);
        if !is_list_storage(i, items) {
            return Ok(Some(Value::Obj(items))); // the `T[]` it was made of
        }
        let open = i.loader.registry.find_type_by_name("System.Collections.Generic.List`1").unwrap_or(i.loader.core().object);
        let list = i.alloc_object(open);
        set_field(i, list, LIST_ITEMS, Value::Obj(items));
        Ok(Some(Value::Obj(list)))
    });
    interp.register_native("System.Collections.ObjectModel.ReadOnlyCollection`1::get_Empty()", |i, _| {
        let open = i.loader.registry.find_type_by_name("System.Collections.ObjectModel.ReadOnlyCollection`1").unwrap_or(i.loader.core().object);
        let of = i.current_type_arguments().to_vec();
        let view = i.alloc_object(open);
        if of.len() == 1 {
            let shown = i.loader.construct_generic(open, &of);
            i.show_as(view, shown);
        }
        ensure_list(i, view);
        Ok(Some(Value::Obj(view)))
    });
}

pub(crate) fn index_of(interp: &mut Interpreter, array: Handle, item: &Value) -> ExecResult<Option<usize>> {
    let values = elements(interp, array);
    crate::equality::position(interp, &values, item)
}

/// Sorts untyped storage by the ordering `Comparer<T>.Default` would use.
///
/// Numbers and strings have a path of their own; anything else goes through
/// [`compare_values`], which refuses an unorderable list rather than silently
/// leaving it in an arbitrary order.
fn sort_in_place(interp: &mut Interpreter, array: Handle) -> ExecResult<Option<Value>> {
    let mut values = elements(interp, array);
    if !values.is_empty() && values.iter().all(|v| as_number(v).is_some()) {
        values.sort_by(|a, b| {
            as_number(a)
                .unwrap_or(0.0)
                .partial_cmp(&as_number(b).unwrap_or(0.0))
                .unwrap_or(core::cmp::Ordering::Equal)
        });
    } else if values
        .iter()
        .all(|v| matches!(v, Value::Obj(h) if interp.heap.with::<ClrString, _>(*h, |_| ()).is_some()))
    {
        let mut keyed: Vec<(Vec<u16>, Value)> = values
            .into_iter()
            .map(|v| {
                let units = match &v {
                    Value::Obj(h) => interp
                        .heap.with::<ClrString, _>(*h, |s| s.units.clone())
                        .unwrap_or_default(),
                    _ => Vec::new(),
                };
                (units, v)
            })
            .collect();
        keyed.sort_by(|a, b| a.0.cmp(&b.0));
        values = keyed.into_iter().map(|(_, v)| v).collect();
    } else {
        values = merge_sort_by(interp, values, &mut |i, x, y| Ok(compare_values(i, x, y)?.cmp(&0)))?;
    }
    with_values(interp, array, |v| *v = values);
    Ok(None)
}

/// Orders values with a comparator that is itself managed code.
///
/// `list.Sort((a, b) => ...)` and `list.Sort(myComparer)` both end up here, and
/// so does any LINQ ordering given an `IComparer<T>`. The comparator can run
/// arbitrary IL, allocate, and throw — which rules out handing it to Rust's
/// `sort_by`, whose comparator returns an `Ordering` and cannot fail or borrow
/// the interpreter.
///
/// So this is a merge sort written out, calling back into managed code for each
/// comparison and propagating an exception the moment one escapes. Merge sort
/// rather than something in-place for two reasons: it makes a fixed
/// *n* log *n* number of comparisons whatever the input, so a comparator with
/// side effects sees a predictable number of calls, and it is **stable**.
///
/// Stability is worth stating. .NET's `List<T>.Sort` is an introsort and
/// documents the order of equal elements as unspecified; this keeps them in
/// their original order. A program that depends on the difference is depending
/// on something .NET does not promise — but the two runtimes can disagree
/// there, and that is the one place this is not byte-identical by construction.
/// `OrderBy`, which .NET *does* document as stable, agrees exactly.
pub(crate) fn merge_sort_by(
    interp: &mut Interpreter,
    values: Vec<Value>,
    compare: &mut dyn FnMut(&mut Interpreter, &Value, &Value) -> ExecResult<core::cmp::Ordering>,
) -> ExecResult<Vec<Value>> {
    if values.len() <= 1 {
        return Ok(values);
    }
    let middle = values.len() / 2;
    let mut left = values;
    let right = left.split_off(middle);

    let left = merge_sort_by(interp, left, compare)?;
    let right = merge_sort_by(interp, right, compare)?;

    let mut merged = Vec::with_capacity(left.len() + right.len());
    let mut l = left.into_iter().peekable();
    let mut r = right.into_iter().peekable();
    loop {
        match (l.peek(), r.peek()) {
            (Some(a), Some(b)) => {
                // `Greater` and only `Greater` takes from the right, which is
                // what keeps equal elements in their original order.
                let ordering = compare(interp, a, b)?;
                if ordering == core::cmp::Ordering::Greater {
                    merged.push(r.next().expect("peeked"));
                } else {
                    merged.push(l.next().expect("peeked"));
                }
            }
            (Some(_), None) => merged.push(l.next().expect("peeked")),
            (None, Some(_)) => merged.push(r.next().expect("peeked")),
            (None, None) => break,
        }
    }
    Ok(merged)
}

/// Turns whatever was passed as a comparer into a comparison function.
///
/// Two shapes reach here and they are told apart by what the object *is*, not
/// by which overload was called: a `Comparison<T>` is a delegate, and an
/// `IComparer<T>` is an object with a `Compare` method. Binding by arity means
/// both arrive at the same native, so the distinction has to be made here.
pub(crate) fn comparison_from(
    interp: &mut Interpreter,
    comparer: Value,
) -> ExecResult<Box<dyn FnMut(&mut Interpreter, &Value, &Value) -> ExecResult<core::cmp::Ordering>>>
{
    // A null comparer is the default one: the elements' own ordering.
    let natural = || -> Box<dyn FnMut(&mut Interpreter, &Value, &Value) -> ExecResult<core::cmp::Ordering>> {
        Box::new(|i: &mut Interpreter, a: &Value, b: &Value| Ok(ordering_from(compare_values(i, a, b)?)))
    };
    let Some(handle) = comparer.as_handle().filter(|h| !h.is_null()) else {
        return Ok(natural());
    };

    if interp.heap.with::<ClrDelegate, _>(handle, |_| ()).is_some() {
        let delegate = comparer.clone();
        return Ok(Box::new(move |i: &mut Interpreter, a: &Value, b: &Value| {
            let result = crate::linq::call(i, &delegate, &[a.clone(), b.clone()])?;
            Ok(ordering_from(result.as_i32().unwrap_or(0)))
        }));
    }

    // `StringComparer.Ordinal` and the others have no IL either.
    if let Some(ignore) = crate::extras::string_comparer_ignores_case(interp, &comparer) {
        return Ok(Box::new(move |i: &mut Interpreter, a: &Value, b: &Value| {
            Ok(ordering_from(crate::extras::text_compare(i, a, b, ignore)))
        }));
    }

    // An `IComparer<T>`. `Compare` is found on the object's own type, so a
    // class implementing the interface and a class deriving from `Comparer<T>`
    // both work without either being special-cased.
    let Some(ty) = interp.type_of(handle) else {
        return Err(invalid_operation("Sort was given a comparer with no type."));
    };
    // By name and arity rather than by signature: nothing here says what `T`
    // is, so with several of them the values compared decide.
    let Some(methods) = crate::equality::ComparerMethods::of(interp, ty, "Compare", 2) else {
        // `Comparer<T>.Default` is a framework object with no IL `Compare`:
        // the natural ordering is what it means.
        let framework = interp.loader.registry.base_chain(ty).into_iter().any(|t| {
            interp.loader.registry.ty(t).name == "Comparer`1"
        });
        if framework {
            // One from `Comparer<T>.Create` holds what it compares with.
            return match comparison_of(interp, &comparer) {
                Some(comparison) => comparison_from(interp, comparison),
                None => Ok(natural()),
            };
        }
        return Err(invalid_operation("Sort was given a comparer with no Compare(T, T) method."));
    };
    // A struct comparer (`PooledList<T>.Comparer`) arrives boxed; its method
    // takes `this` as a reference into the box, as for any boxed value type.
    let receiver = if interp.loader.registry.ty(ty).kind.is_value_like()
        && interp.heap.with::<rustclr_core::ClrBox, _>(handle, |_| ()).is_some()
    {
        Value::Ref(rustclr_core::ByRef::Boxed { object: handle })
    } else {
        Value::Obj(handle)
    };
    Ok(Box::new(move |i: &mut Interpreter, a: &Value, b: &Value| {
        let method = methods.for_values(i, a, b);
        let result = i.invoke(method, vec![receiver.clone(), a.clone(), b.clone()])?;
        Ok(ordering_from(result.and_then(|v| v.as_i32()).unwrap_or(0)))
    }))
}

/// .NET comparators return a sign, not an enum.
fn ordering_from(sign: i32) -> core::cmp::Ordering {
    match sign {
        s if s < 0 => core::cmp::Ordering::Less,
        0 => core::cmp::Ordering::Equal,
        _ => core::cmp::Ordering::Greater,
    }
}

/// `List<T>.Sort(comparer)` and `Array.Sort(array, comparer)`.
pub(crate) fn sort_with_comparer(
    interp: &mut Interpreter,
    array: Handle,
    comparer: Value,
) -> ExecResult<Option<Value>> {
    let mut compare = comparison_from(interp, comparer)?;
    let values = elements(interp, array);
    let sorted = merge_sort_by(interp, values, compare.as_mut())?;
    with_values(interp, array, |v| *v = sorted);
    Ok(None)
}

/// Whether an object is a sequence to copy from (a framework collection, or a
/// type with `GetEnumerator`), as opposed to a comparer passed to the same
/// constructor arity.
pub(crate) fn is_collection(interp: &mut Interpreter, h: Handle) -> bool {
    if interp.heap.with::<ClrArray, _>(h, |_| ()).is_some() {
        return true;
    }
    let Some(ty) = interp.type_of(h) else { return false };
    let registry = &interp.loader.registry;
    registry.base_chain(ty).into_iter().any(|t| {
        let info = registry.ty(t);
        (info.namespace == GENERIC
            && matches!(
                info.name.as_str(),
                "List`1" | "Queue`1" | "Stack`1" | "HashSet`1" | "Dictionary`2" | "SortedDictionary`2"
                    | "Dictionary`2+KeyCollection" | "Dictionary`2+ValueCollection"
            ))
            // A framework type RustBCL enumerates natively (`dict.Keys` passed
            // to `new HashSet<T>(...)`: Roslyn's optimizer).
            || interp.has_native(&format!("{}::GetEnumerator()", info.full_name()))
            // An iterator method's object implements it explicitly, under the
            // interface's name.
            || info.methods.iter().any(|m| {
                let name = registry.method(*m).name.as_str();
                name == "GetEnumerator" || name.ends_with(".GetEnumerator")
            })
    })
}

/// Reads anything enumerable into a vector of values.
///
/// The built-in collections are read straight out of their backing arrays,
/// which is both faster and free of allocation. Anything else — a user type
/// implementing `IEnumerable<T>`, including the state machine a `yield return`
/// method compiles to — is driven through the enumerator protocol itself:
/// `GetEnumerator`, then `MoveNext` and `Current` until it stops. That is what
/// lets LINQ and `new List<T>(source)` work over sequences this runtime has
/// never heard of.
///
/// An exception its iterator throws is the caller's to pass on.
pub fn sequence_values(interp: &mut Interpreter, source: &Value) -> ExecResult<Vec<Value>> {
    first_values(interp, source, ENUMERATION_LIMIT)
}

/// The first `limit` values of a sequence, or all there are: no more is asked
/// of an iterator than that, so one without an end can be taken from.
pub(crate) fn first_values(interp: &mut Interpreter, source: &Value, limit: usize) -> ExecResult<Vec<Value>> {
    crate::sequence::first(interp, source, limit)
}

/// The `GetEnumerator` an interface call on `type_id` would reach.
///
/// That is the `IEnumerable<T>` implementation when the type has one of its
/// own — an explicit one is emitted as
/// `System.Collections.Generic.IEnumerable<T>.GetEnumerator` — and the public
/// method only otherwise. The public one is often a struct-returning
/// convenience that implements nothing (`ImmutableArray<T>`'s does not), so
/// preferring it would walk a different enumerator than `foreach` over the
/// interface does.
pub(crate) fn find_get_enumerator(interp: &mut Interpreter, type_id: TypeId) -> Option<MethodId> {
    for qualifier in ["IEnumerable<", "System.Collections.IEnumerable."] {
        for t in interp.loader.registry.base_chain(type_id).collect::<Vec<_>>() {
            for &m in &interp.loader.registry.ty(t).methods {
                let info = interp.loader.registry.method(m);
                if info.signature.params.is_empty() && info.name.ends_with(".GetEnumerator") && info.name.contains(qualifier) {
                    return Some(m);
                }
            }
        }
    }
    find_member(interp, type_id, "GetEnumerator", 0)
}

/// `this` for calling `method` on the object `h`.
///
/// A value type's IL method takes a pointer to its instance, and when the
/// instance is boxed that pointer is into the box — the same rule `call`
/// applies (ECMA-335 I.8.9.7). [`Interpreter::invoke`] passes arguments as
/// given, so the unwrapping is done here.
pub(crate) fn receiver_for(interp: &mut Interpreter, method: MethodId, h: Handle) -> Value {
    let declaring = interp.loader.registry.method(method).declaring_type;
    if !interp.loader.registry.ty(declaring).kind.is_value_like() {
        return Value::Obj(h);
    }
    let is_il = matches!(interp.loader.registry.method(method).kind, rustclr_core::MethodKind::Il(_));
    match interp.heap.with::<rustclr_core::ClrBox, _>(h, |b| b.value.clone()) {
        Some(_) if is_il => Value::Ref(rustclr_core::ByRef::Boxed { object: h }),
        Some(inner) => inner,
        None => Value::Obj(h),
    }
}

/// The point at which an enumerator is treated as non-terminating.
const ENUMERATION_LIMIT: usize = 100_000_000;

/// Finds a zero-or-more-argument member on a type, managed or native.
///
/// Managed methods are preferred; a natively implemented type has none, so its
/// binding is interned on demand — the same mechanism interface dispatch uses.
///
/// An explicit interface implementation is emitted under a qualified name —
/// `System.Collections.Generic.IEnumerator<int>.get_Current` — so the match is
/// on the final segment too. Every `yield return` state machine looks like
/// that, and matching only the bare name would miss all of them.
pub(crate) fn find_member(
    interp: &mut Interpreter,
    type_id: TypeId,
    name: &str,
    params: usize,
) -> Option<MethodId> {
    let suffix = format!(".{name}");
    for t in interp.loader.registry.base_chain(type_id).collect::<Vec<_>>() {
        for m in interp.loader.registry.ty(t).methods.clone() {
            let info = interp.loader.registry.method(m);
            if info.signature.params.len() != params {
                continue;
            }
            if info.name == name || info.name.ends_with(&suffix) {
                return Some(m);
            }
        }
    }
    let full = interp.loader.registry.ty(type_id).full_name();
    let native = format!("{full}::{name}({})", vec!["!0"; params].join(","));
    let native = if params == 0 { format!("{full}::{name}()") } else { native };
    if !interp.has_native(&native) {
        return None;
    }
    let signature = rustclr_core::metadata::MethodSig {
        calling_convention: 0,
        has_this: true,
        explicit_this: false,
        generic_param_count: 0,
        return_type: rustclr_core::metadata::TypeSig::Object,
        params: vec![rustclr_core::metadata::TypeSig::Object; params],
        sentinel_at: None,
    };
    Some(interp.loader.intern_internal_call(type_id, name, signature, native, rustclr_core::AssemblyId(0)))
}

/// Allocates a `List<T>` holding `values`.
///
/// Every LINQ operator returns one of these: a concrete collection the rest of
/// the runtime already knows how to enumerate, index and count.
pub(crate) fn new_list(interp: &mut Interpreter, values: Vec<Value>) -> Value {
    let Some(type_id) = named_type(interp, "List`1") else {
        return Value::Null;
    };
    let handle = interp.alloc_object(type_id);
    let array = interp.alloc_value_array(0);
    with_values(interp, array, |v| *v = values);
    set_field(interp, handle, LIST_ITEMS, Value::Obj(array));
    Value::Obj(handle)
}

// -- Dictionary<K,V> ---------------------------------------------------------

use crate::table;

/// What the constructor arguments after `this` hold: a collection to copy
/// and a comparer, either of which may be missing. A capacity is neither.
fn source_and_comparer(interp: &mut Interpreter, args: &[Value]) -> (Option<Value>, Value) {
    let (mut source, mut comparer) = (None, Value::Null);
    for v in args.iter().skip(1) {
        match v.as_handle().filter(|h| !h.is_null()) {
            Some(h) if is_collection(interp, h) => source = Some(v.clone()),
            Some(_) => comparer = v.clone(),
            None => {}
        }
    }
    (source, comparer)
}

/// `Add`: a key that is already there is an error.
pub(crate) fn dictionary_add(interp: &mut Interpreter, this: Handle, k: Value, v: Value) -> ExecResult<()> {
    if k.is_null() || k.as_handle().is_some_and(|h| h.is_null()) {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'key')"));
    }
    let place = table::locate(interp, this, &k)?;
    if place.index.is_some() {
        let rendered = display(interp, &k);
        return Err(ExecutionError::exception(
            ClrExceptionKind::Argument,
            format!("An item with the same key has already been added. Key: {rendered}"),
        ));
    }
    table::insert(interp, this, place, k, Some(v)).map(|_| ())
}

fn register_dictionary(interp: &mut Interpreter) {
    for ctor in [".ctor()", ".ctor(int)", ".ctor/0"] {
        interp.register_native(key("Dictionary`2", ctor), |i, a| {
            let this = receiver(i, a)?;
            table::reset(i, this, true);
            Ok(None)
        });
    }
    // Natives bind by arity: .ctor/1 is Dictionary(capacity), (comparer) and
    // (IDictionary or IEnumerable<KeyValuePair>), and .ctor/2 adds a comparer.
    // A collection argument is copied; a capacity or a comparer starts empty.
    for ctor in [".ctor/1", ".ctor/2"] {
        interp.register_native(key("Dictionary`2", ctor), |i, a| {
            let this = receiver(i, a)?;
            table::reset(i, this, true);
            let (source, comparer) = source_and_comparer(i, a);
            table::set_comparer(i, this, comparer)?;
            let Some(source) = source else { return Ok(None) };
            for pair in sequence_values(i, &source)? {
                let Some(p) = pair.as_handle().filter(|p| !p.is_null()) else { continue };
                let k = field(i, p, 0);
                let v = field(i, p, 1);
                dictionary_add(i, this, k, v)?;
            }
            Ok(None)
        });
    }

    interp.register_native(key("Dictionary`2", "get_Comparer()"), table_comparer);

    interp.register_native(key("Dictionary`2", "Add(!0,!1)"), |i, a| {
        let this = receiver(i, a)?;
        let k = arg(i, a, 1)?;
        let v = arg(i, a, 2)?;
        dictionary_add(i, this, k, v)?;
        Ok(None)
    });

    // An `ICollection<KeyValuePair<TKey, TValue>>` takes a pair and gives one
    // up, which has to have the value too.
    interp.register_native(key("Dictionary`2", "System.Collections.Generic.ICollection`1.Add(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let pair = arg_handle(i, a, 1)?;
        let (k, v) = (field(i, pair, 0), field(i, pair, 1));
        dictionary_add(i, this, k, v)?;
        Ok(None)
    });
    interp.register_native(key("Dictionary`2", "System.Collections.Generic.ICollection`1.Remove(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let pair = arg_handle(i, a, 1)?;
        let (k, v) = (field(i, pair, 0), field(i, pair, 1));
        let place = table::locate(i, this, &k)?;
        let Some(index) = place.index else { return Ok(Some(Value::I32(0))) };
        let held = table::cell(i, this, table::VALUES, index);
        let same = crate::equality::position(i, &[held], &v)?.is_some();
        if same {
            table::remove(i, this, &place, true);
        }
        Ok(Some(Value::I32(same as i32)))
    });

    interp.register_native(key("Dictionary`2", "set_Item(!0,!1)"), |i, a| {
        let this = receiver(i, a)?;
        let k = arg(i, a, 1)?;
        let v = arg(i, a, 2)?;
        dictionary_set(i, this, k, v)?;
        Ok(None)
    });

    interp.register_native(key("Dictionary`2", "get_Item(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let k = arg(i, a, 1)?;
        match table::find(i, this, &k)? {
            Some(index) => {
                Ok(Some(table::cell(i, this, table::VALUES, index)))
            }
            None => Err(key_not_found(i, &k)),
        }
    });

    interp.register_native(key("Dictionary`2", "TryGetValue(!0,!1&)"), |i, a| {
        let this = receiver(i, a)?;
        let k = arg(i, a, 1)?;
        let found = table::find(i, this, &k)?;
        let result = match found {
            Some(index) => {
                table::cell(i, this, table::VALUES, index)
            }
            // `out int v` is 0, not null.
            None => crate::extras::default_in(i, this, 1),
        };
        if let Some(Value::Ref(target)) = a.get(2) {
            let target = target.clone();
            i.store_indirect_public(target, result)?;
        }
        Ok(Some(Value::I32(found.is_some() as i32)))
    });

    interp.register_native(key("Dictionary`2", "ContainsKey(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let k = arg(i, a, 1)?;
        Ok(Some(Value::I32(table::find(i, this, &k)?.is_some() as i32)))
    });

    interp.register_native(key("Dictionary`2", "ContainsValue(!1)"), |i, a| {
        let this = receiver(i, a)?;
        let needle = arg(i, a, 1)?;
        let values = table::column(i, this, table::VALUES);
        Ok(Some(Value::I32(
            crate::equality::position(i, &values, &needle)?.is_some() as i32,
        )))
    });

    interp.register_native(key("Dictionary`2", "get_Count()"), |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(Value::I32(table::count(i, this) as i32)))
    });

    interp.register_native(key("Dictionary`2", "Remove(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let k = arg(i, a, 1)?;
        let place = table::locate(i, this, &k)?;
        table::remove(i, this, &place, true);
        Ok(Some(Value::I32(place.index.is_some() as i32)))
    });

    // `Remove(key, out value)`: the value it held, or the default, as `TryGetValue` gives it.
    interp.register_native(key("Dictionary`2", "Remove(!0,!1&)"), |i, a| {
        let this = receiver(i, a)?;
        let k = arg(i, a, 1)?;
        let place = table::locate(i, this, &k)?;
        let removed = match place.index {
            Some(index) => table::cell(i, this, table::VALUES, index),
            None => crate::extras::default_in(i, this, 1),
        };
        table::remove(i, this, &place, true);
        if let Some(Value::Ref(target)) = a.get(2) {
            i.store_indirect_public(target.clone(), removed)?;
        }
        Ok(Some(Value::I32(place.index.is_some() as i32)))
    });

    interp.register_native(key("Dictionary`2", "Clear()"), |i, a| {
        let this = receiver(i, a)?;
        table::reset(i, this, true);
        Ok(None)
    });

    interp.register_native(key("Dictionary`2", "GetEnumerator()"), |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(told_by(new_enumerator(i, "Dictionary`2+Enumerator", this), i, this)))
    });

    interp.register_native(key("Dictionary`2", "get_Keys()"), |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(kept_view(i, "Dictionary`2+KeyCollection", this, KEY_VIEW)))
    });
    interp.register_native(key("Dictionary`2", "get_Values()"), |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(kept_view(i, "Dictionary`2+ValueCollection", this, VALUE_VIEW)))
    });

    for view in ["Dictionary`2+KeyCollection", "Dictionary`2+ValueCollection"] {
        interp.register_native(key(view, "get_Count()"), |i, a| {
            let this = receiver(i, a)?;
            let dict = field_handle(i, this, 0);
            Ok(Some(Value::I32(table::count(i, dict) as i32)))
        });
        // the views change with their dictionary only
        for member in ["System.Collections.Generic.ICollection`1.Add(!0)", "System.Collections.Generic.ICollection`1.Remove(!0)", "System.Collections.Generic.ICollection`1.Clear()"] {
            interp.register_native(key(view, member), |_, _| Err(read_only()));
        }
    }
    interp.register_native(key("Dictionary`2+KeyCollection", "GetEnumerator()"), |i, a| view_enumerator(i, a, "Dictionary`2+KeyCollection+Enumerator"));
    interp.register_native(key("Dictionary`2+ValueCollection", "GetEnumerator()"), |i, a| view_enumerator(i, a, "Dictionary`2+ValueCollection+Enumerator"));
}

fn view_enumerator(interp: &mut Interpreter, args: &[Value], enumerator_type: &str) -> ExecResult<Option<Value>> {
    let this = receiver(interp, args)?;
    let dict = field_handle(interp, this, 0);
    Ok(Some(told_by(new_enumerator(interp, enumerator_type, dict), interp, this)))
}

/// Appends to a `Values`-backed array.
pub(crate) fn push_value(interp: &mut Interpreter, array: Handle, value: Value) {
    with_values(interp, array, |v| v.push(value));
}

/// Adds or replaces an entry, as the indexer does.
pub(crate) fn dictionary_set(interp: &mut Interpreter, this: Handle, k: Value, v: Value) -> ExecResult<()> {
    let place = table::locate(interp, this, &k)?;
    match place.index {
        Some(index) => {
            let values = field_handle(interp, this, table::VALUES);
            with_values(interp, values, |vs| vs[index] = v);
        }
        None => {
            table::insert(interp, this, place, k, Some(v))?;
        }
    }
    Ok(())
}

/// Whether a dictionary holds `k`.
pub(crate) fn dict_contains(interp: &mut Interpreter, this: Handle, k: &Value) -> ExecResult<bool> {
    Ok(table::find(interp, this, k)?.is_some())
}

/// The value stored under `k`, if any.
pub(crate) fn dict_get(interp: &mut Interpreter, this: Handle, k: &Value) -> ExecResult<Option<Value>> {
    Ok(table::find(interp, this, k)?.map(|n| table::cell(interp, this, table::VALUES, n)))
}

/// `Comparer` of either hashed collection.
fn table_comparer(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let this = receiver(interp, args)?;
    let comparer = table::comparer(interp, this);
    let default = comparer.as_handle().is_none_or(|h| h.is_null());
    if !default {
        return Ok(Some(comparer));
    }
    // A dictionary knows what its keys are, a set what it holds.
    let made = interp.exact_type_of(this).unwrap_or(TypeId::INVALID);
    let of = if made.is_valid() { interp.loader.registry.ty(made).generic_args.first().copied() } else { None };
    let open = named_type(interp, "EqualityComparer`1");
    if let (Some(of), Some(open)) = (of, open) {
        let made = interp.loader.construct_generic(open, &[of]);
        return Ok(Some(default_of(interp, made)));
    }
    Ok(Some(default_comparer(interp, "EqualityComparer`1")))
}

// -- HashSet<T> --------------------------------------------------------------

fn register_hash_set(interp: &mut Interpreter) {
    for ctor in [".ctor()", ".ctor(int)", ".ctor/0", ".ctor/1", ".ctor/2"] {
        interp.register_native(key("HashSet`1", ctor), |i, a| {
            let this = receiver(i, a)?;
            table::reset(i, this, false);
            let (source, comparer) = source_and_comparer(i, a);
            table::set_comparer(i, this, comparer)?;
            if let Some(source) = source {
                for item in sequence_values(i, &source)? {
                    set_add(i, this, item)?;
                }
            }
            Ok(None)
        });
    }

    interp.register_native(key("HashSet`1", "get_Comparer()"), table_comparer);

    interp.register_native(key("HashSet`1", "Add(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let item = arg(i, a, 1)?;
        Ok(Some(Value::I32(set_add(i, this, item)? as i32)))
    });

    interp.register_native(key("HashSet`1", "Contains(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let item = arg(i, a, 1)?;
        Ok(Some(Value::I32(table::find(i, this, &item)?.is_some() as i32)))
    });

    interp.register_native(key("HashSet`1", "Remove(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let item = arg(i, a, 1)?;
        Ok(Some(Value::I32(set_remove(i, this, &item)? as i32)))
    });

    interp.register_native(key("HashSet`1", "get_Count()"), |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(Value::I32(table::count(i, this) as i32)))
    });

    interp.register_native(key("HashSet`1", "Clear()"), |i, a| {
        let this = receiver(i, a)?;
        table::reset(i, this, false);
        Ok(None)
    });

    interp.register_native(key("HashSet`1", "GetEnumerator()"), |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(told_by(new_enumerator(i, "HashSet`1+Enumerator", this), i, this)))
    });
}

/// Adds `item` unless an equal one is there; whether it was added.
pub(crate) fn set_add(interp: &mut Interpreter, this: Handle, item: Value) -> ExecResult<bool> {
    let place = table::locate(interp, this, &item)?;
    if place.index.is_some() {
        return Ok(false);
    }
    table::insert(interp, this, place, item, None)?;
    Ok(true)
}

/// Takes `item` out; whether it was there.
pub(crate) fn set_remove(interp: &mut Interpreter, this: Handle, item: &Value) -> ExecResult<bool> {
    let place = table::locate(interp, this, item)?;
    table::remove(interp, this, &place, false);
    Ok(place.index.is_some())
}

// -- Queue<T> and Stack<T> ---------------------------------------------------
//
// The two differ only in which end they take from. Native bindings are plain
// function pointers, so the shared behaviour lives in helpers that take that
// choice as an argument, and each type registers thin entry points.

fn register_queue(interp: &mut Interpreter) {
    register_linear_shared(interp, "Queue`1");
    interp.register_native(key("Queue`1", "Enqueue(!0)"), linear_add);
    interp.register_native(key("Queue`1", "Dequeue()"), |i, a| linear_take(i, a, true));
    interp.register_native(key("Queue`1", "Peek()"), |i, a| linear_peek(i, a, true));
    interp.register_native(key("Queue`1", "ToArray()"), |i, a| linear_to_array(i, a, true));
    interp.register_native(key("Queue`1", "GetEnumerator()"), |i, a| {
        linear_enumerator(i, a, "Queue`1+Enumerator")
    });
}

fn register_stack(interp: &mut Interpreter) {
    register_linear_shared(interp, "Stack`1");
    interp.register_native(key("Stack`1", "Push(!0)"), linear_add);
    interp.register_native(key("Stack`1", "Pop()"), |i, a| linear_take(i, a, false));
    interp.register_native(key("Stack`1", "Peek()"), |i, a| linear_peek(i, a, false));
    interp.register_native(key("Stack`1", "ToArray()"), |i, a| linear_to_array(i, a, false));
    interp.register_native(key("Stack`1", "GetEnumerator()"), |i, a| {
        linear_enumerator(i, a, "Stack`1+Enumerator")
    });
}

/// The members a queue and a stack implement identically.
/// Where a queue starts in its array: what was taken before that leaves empty
/// places, closed when they are half of it, so that taking one moves nothing.
const LINEAR_HEAD: usize = 1;
const LINEAR_VERSION: usize = 2;

fn register_linear_shared(interp: &mut Interpreter, type_name: &str) {
    for ctor in [".ctor()", ".ctor(int)", ".ctor/0", ".ctor/1"] {
        interp.register_native(key(type_name, ctor), |i, a| {
            let this = receiver(i, a)?;
            linear_reset(i, this);
            if let Some(source) = a.get(1) {
                let seed = sequence_values(i, source)?;
                let array = field_handle(i, this, 0);
                with_values(i, array, |v| *v = seed);
            }
            Ok(None)
        });
    }

    interp.register_native(key(type_name, "get_Count()"), |i, a| {
        let this = receiver(i, a)?;
        let (array, head) = linear(i, this);
        Ok(Some(Value::I32((element_count(i, array) - head) as i32)))
    });

    interp.register_native(key(type_name, "Contains(!0)"), |i, a| {
        let this = receiver(i, a)?;
        let item = arg(i, a, 1)?;
        let values = linear_order(i, this, true);
        Ok(Some(Value::I32(crate::equality::position(i, &values, &item)?.is_some() as i32)))
    });

    interp.register_native(key(type_name, "Clear()"), |i, a| {
        let this = receiver(i, a)?;
        linear_reset(i, this);
        linear_changed(i, this);
        Ok(None)
    });
}

fn linear_reset(interp: &mut Interpreter, this: Handle) {
    let array = interp.alloc_value_array(0);
    set_field(interp, this, 0, Value::Obj(array));
    set_field(interp, this, LINEAR_HEAD, Value::I32(0));
}

fn linear_changed(interp: &mut Interpreter, this: Handle) {
    let version = linear_version(interp, this);
    set_field(interp, this, LINEAR_VERSION, Value::I32(version.wrapping_add(1)));
}

fn linear_version(interp: &Interpreter, this: Handle) -> i32 {
    field(interp, this, LINEAR_VERSION).as_i32().unwrap_or(0)
}

/// The array of a queue or a stack, and where its elements start in it.
pub(crate) fn linear(interp: &Interpreter, this: Handle) -> (Handle, usize) {
    (field_handle(interp, this, 0), field(interp, this, LINEAR_HEAD).as_i32().unwrap_or(0) as usize)
}

/// `Enqueue` and `Push` both append; only the removing end differs.
fn linear_add(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let this = receiver(interp, args)?;
    let array = field_handle(interp, this, 0);
    let item = arg(interp, args, 1)?;
    with_values(interp, array, |v| v.push(item));
    linear_changed(interp, this);
    Ok(None)
}

fn empty_error(from_front: bool) -> ExecutionError {
    invalid_operation(if from_front { "Queue empty." } else { "Stack empty." })
}

pub(crate) fn linear_take(interp: &mut Interpreter, args: &[Value], from_front: bool) -> ExecResult<Option<Value>> {
    let this = receiver(interp, args)?;
    let (array, head) = linear(interp, this);
    if element_count(interp, array) == head {
        return Err(empty_error(from_front));
    }
    linear_changed(interp, this);
    if !from_front {
        return Ok(with_values(interp, array, |v| v.pop()).flatten());
    }
    let mut start = head + 1;
    let taken = with_values(interp, array, |v| {
        let taken = core::mem::replace(&mut v[head], Value::Null);
        if start * 2 >= v.len() {
            v.drain(..start);
            start = 0;
        }
        taken
    });
    set_field(interp, this, LINEAR_HEAD, Value::I32(start as i32));
    Ok(taken)
}

pub(crate) fn linear_peek(interp: &mut Interpreter, args: &[Value], from_front: bool) -> ExecResult<Option<Value>> {
    let this = receiver(interp, args)?;
    let (array, head) = linear(interp, this);
    let count = element_count(interp, array);
    if count == head {
        return Err(empty_error(from_front));
    }
    let index = if from_front { head } else { count - 1 };
    Ok(Some(element_at(interp, array, index).unwrap_or(Value::Null)))
}

/// A queue yields front-first, a stack top-first — so a stack reverses.
fn linear_order(interp: &mut Interpreter, this: Handle, from_front: bool) -> Vec<Value> {
    let (array, head) = linear(interp, this);
    let mut values = elements(interp, array);
    values.drain(..head);
    if !from_front {
        values.reverse();
    }
    values
}

fn linear_to_array(interp: &mut Interpreter, args: &[Value], from_front: bool) -> ExecResult<Option<Value>> {
    let this = receiver(interp, args)?;
    let values = linear_order(interp, this, from_front);
    let copy = interp.alloc_value_array(0);
    with_values(interp, copy, |v| *v = values);
    Ok(Some(Value::Obj(copy)))
}

fn linear_enumerator(interp: &mut Interpreter, args: &[Value], enumerator_type: &str) -> ExecResult<Option<Value>> {
    let this = receiver(interp, args)?;
    Ok(Some(told_by(new_enumerator(interp, enumerator_type, this), interp, this)))
}

// -- KeyValuePair<K,V> -------------------------------------------------------

fn register_key_value_pair(interp: &mut Interpreter) {
    interp.register_native(key("KeyValuePair`2", ".ctor(!0,!1)"), |i, a| {
        let (k, v) = (arg(i, a, 1)?, arg(i, a, 2)?);
        // `ldloca pair; call .ctor`: the variable holds no pair yet, and one
        // that it holds may be held elsewhere too.
        if let Some(Value::Ref(place)) = a.first().cloned() {
            let pair = new_key_value_pair(i, k, v);
            let of = i.current_type_arguments().to_vec();
            if let (Some(h), 2, Some(open)) = (pair.as_handle(), of.len(), named_type(i, "KeyValuePair`2")) {
                i.with_roots(&[pair.clone()], |i| {
                    let made = i.loader.construct_generic(open, &of);
                    i.show_as(h, made);
                });
            }
            i.store_indirect_public(place, pair)?;
            return Ok(None);
        }
        let this = receiver(i, a)?;
        set_field(i, this, 0, k);
        set_field(i, this, 1, v);
        Ok(None)
    });
    interp.register_native(key("KeyValuePair`2", "get_Key()"), |i, a| Ok(Some(pair_parts(i, a)?.0)));
    interp.register_native(key("KeyValuePair`2", "get_Value()"), |i, a| Ok(Some(pair_parts(i, a)?.1)));
    interp.register_native(key("KeyValuePair`2", "Deconstruct(!0&,!1&)"), |i, a| {
        let (k, v) = pair_parts(i, a)?;
        for (slot, value) in [(1usize, k), (2usize, v)] {
            if let Some(Value::Ref(target)) = a.get(slot) {
                let target = target.clone();
                i.store_indirect_public(target, value)?;
            }
        }
        Ok(None)
    });
    interp.register_native(key("KeyValuePair`2", "ToString()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (k, v) = pair_parts(i, a)?;
        let text = if this.is_null() {
            let of = i.current_type_arguments().to_vec();
            let k = crate::support::display_as(i, &k, of.first().copied());
            let v = crate::support::display_as(i, &v, of.get(1).copied());
            format!("[{k}, {v}]")
        } else {
            pair_text(i, this, &k, &v)
        };
        Ok(Some(string_value(i, &text)))
    });
}

/// The key and the value of the pair a native was called on. A pair is an
/// object here and `default` is no object: that one holds two zeros.
fn pair_parts(i: &mut Interpreter, a: &[Value]) -> ExecResult<(Value, Value)> {
    let this = arg_handle(i, a, 0)?;
    if !this.is_null() {
        return Ok((field(i, this, 0), field(i, this, 1)));
    }
    let of = i.current_type_arguments();
    let zero = |n: usize| of.get(n).map_or(Value::Null, |t| i.zero_of(*t));
    Ok((zero(0), zero(1)))
}

/// `[key, value]`, each through its own type.
pub(crate) fn pair_text(i: &mut Interpreter, pair: Handle, k: &Value, v: &Value) -> String {
    let (key, value) = (i.told_argument(pair, 0), i.told_argument(pair, 1));
    let k = crate::support::display_as(i, k, key);
    let v = crate::support::display_as(i, v, value);
    format!("[{k}, {v}]")
}

pub(crate) fn new_key_value_pair(interp: &mut Interpreter, k: Value, v: Value) -> Value {
    let Some(type_id) = named_type(interp, "KeyValuePair`2") else {
        return Value::Null;
    };
    let handle = interp.alloc_object(type_id);
    set_field(interp, handle, 0, k);
    set_field(interp, handle, 1, v);
    Value::Obj(handle)
}

// -- enumerators -------------------------------------------------------------

const ENUM_SOURCE: usize = 0;
const ENUM_INDEX: usize = 1;
const ENUM_CURRENT: usize = 2;
/// What [`version_of`] said of the source when the enumerator was made.
const ENUM_VERSION: usize = 3;

pub(crate) fn named_type(interp: &Interpreter, name: &str) -> Option<TypeId> {
    // Built on the stack: every `foreach` over a collection asks this.
    let mut buffer = [0u8; 128];
    let (prefix, rest) = (GENERIC.as_bytes(), name.as_bytes());
    let total = prefix.len() + 1 + rest.len();
    if total > buffer.len() {
        return interp.loader.registry.find_type_by_name(&format!("{GENERIC}.{name}"));
    }
    buffer[..prefix.len()].copy_from_slice(prefix);
    buffer[prefix.len()] = b'.';
    buffer[prefix.len() + 1..total].copy_from_slice(rest);
    let full = core::str::from_utf8(&buffer[..total]).ok()?;
    interp.loader.registry.find_type_by_name(full)
}

/// Allocates an enumerator positioned before the first element.
///
/// `source` is whatever the enumerator walks: a list's values array, or any
/// other collection itself.
pub(crate) fn new_enumerator(interp: &mut Interpreter, type_name: &str, source: Handle) -> Value {
    let Some(type_id) = named_type(interp, type_name) else {
        return Value::Null;
    };
    let handle = interp.alloc_object(type_id);
    set_field(interp, handle, ENUM_SOURCE, Value::Obj(source));
    set_field(interp, handle, ENUM_INDEX, Value::I32(-1));
    set_field(interp, handle, ENUM_CURRENT, Value::Null);
    let version = version_of(interp, source);
    set_field(interp, handle, ENUM_VERSION, Value::I32(version));
    Value::Obj(handle)
}

/// A number that changes when a collection does so that a `foreach` over it
/// has to end. For a list it is how many elements there are, which misses one
/// put in the place of another.
fn version_of(interp: &mut Interpreter, source: Handle) -> i32 {
    if let Some(n) = interp.heap.with::<ClrArray, _>(source, |a| a.len()) {
        return n as i32;
    }
    let of = interp.type_of(source);
    let registry = &interp.loader.registry;
    let linear = of.is_some_and(|t| {
        registry.base_chain(t).any(|t| registry.ty(t).namespace == GENERIC && matches!(registry.ty(t).name.as_str(), "Queue`1" | "Stack`1"))
    });
    if linear { linear_version(interp, source) } else { table::version(interp, source) }
}

pub(crate) fn modified() -> ExecutionError {
    invalid_operation("Collection was modified; enumeration operation may not execute.")
}

/// `MoveNext`: `item` finds the next element at a place or after it, `version`
/// what [`version_of`] would say now.
fn step(
    interp: &mut Interpreter,
    args: &[Value],
    version: fn(&Interpreter, Handle) -> i32,
    item: fn(&mut Interpreter, Handle, usize) -> Option<(usize, Value)>,
) -> ExecResult<Option<Value>> {
    let this = receiver(interp, args)?;
    let source = field_handle(interp, this, ENUM_SOURCE);
    if version(interp, source) != field(interp, this, ENUM_VERSION).as_i32().unwrap_or(0) {
        return Err(modified());
    }
    let at = field(interp, this, ENUM_INDEX).as_i32().unwrap_or(-1) + 1;
    let found = item(interp, source, at as usize);
    let more = found.is_some();
    // It stays where it ended.
    let (at, current) = found.map_or((at - 1, Value::Null), |(n, v)| (n as i32, v));
    set_field(interp, this, ENUM_INDEX, Value::I32(at));
    set_field(interp, this, ENUM_CURRENT, current);
    Ok(Some(Value::I32(more as i32)))
}

fn entry(interp: &Interpreter, table: Handle, at: usize, slot: usize) -> Option<(usize, Value)> {
    let n = table::entry_at(interp, table, at)?;
    Some((n, table::cell(interp, table, slot, n)))
}

/// `made`, knowing the type arguments of what it was made from.
pub(crate) fn told_by(made: Value, interp: &mut Interpreter, from: Handle) -> Value {
    if let Value::Obj(h) = &made {
        interp.tell(from, *h);
    }
    made
}

/// The type of what a sequence yields, where it is known: an array's elements,
/// or the `T` of a framework collection. Values are held bare, so nothing but
/// this says that a 1 is `true`.
pub(crate) fn element_type(interp: &mut Interpreter, sequence: Handle) -> Option<TypeId> {
    if sequence.is_null() {
        return None;
    }
    let array = interp.heap.with::<ClrArray, _>(sequence, |a| a.element_type);
    if array.is_some() {
        return array.filter(|t| t.is_valid() && *t != interp.loader.core().object);
    }
    let own = interp.type_of(sequence)?;
    let own = &interp.loader.registry.ty(own).name;
    let n = match own.as_str() {
        // Their elements are pairs, which know.
        "Dictionary`2" | "Dictionary`2+Enumerator" => return None,
        "Grouping`2" => 1,
        name if name.starts_with("Dictionary`2+ValueCollection") => 1,
        _ => 0,
    };
    interp.told_argument(sequence, n)
}

fn new_view(interp: &mut Interpreter, type_name: &str, source: Handle) -> Value {
    let Some(type_id) = named_type(interp, type_name) else {
        return Value::Null;
    };
    let handle = interp.alloc_object(type_id);
    set_field(interp, handle, 0, Value::Obj(source));
    Value::Obj(handle)
}

/// Slots of a `Dictionary` with the views it has handed out.
const KEY_VIEW: usize = 8;
const VALUE_VIEW: usize = 9;

/// `Keys` and `Values`: the same object every time.
fn kept_view(interp: &mut Interpreter, type_name: &str, source: Handle, slot: usize) -> Value {
    let kept = field(interp, source, slot);
    if kept.as_handle().is_some_and(|h| !h.is_null()) {
        return kept;
    }
    let view = told_by(new_view(interp, type_name, source), interp, source);
    set_field(interp, source, slot, view.clone());
    view
}

fn register_enumerators(interp: &mut Interpreter) {
    interp.register_native(key("List`1+Enumerator", "MoveNext()"), |i, a| step(i, a, |i, array| element_count(i, array) as i32, |i, array, n| Some((n, element_at(i, array, n)?))));
    interp.register_native(key("Queue`1+Enumerator", "MoveNext()"), |i, a| {
        step(i, a, linear_version, |i, queue, n| {
            let (array, head) = linear(i, queue);
            Some((n, element_at(i, array, head + n)?))
        })
    });
    interp.register_native(key("Stack`1+Enumerator", "MoveNext()"), |i, a| {
        let moved = step(i, a, linear_version, |i, stack, n| {
            let (array, _) = linear(i, stack);
            Some((n, element_at(i, array, element_count(i, array).checked_sub(n + 1)?)?))
        });
        moved.map_err(|_| invalid_operation("Collection was modified after the enumerator was instantiated."))
    });
    interp.register_native(key("HashSet`1+Enumerator", "MoveNext()"), |i, a| step(i, a, table::version, |i, t, n| entry(i, t, n, table::KEYS)));
    interp.register_native(key("Dictionary`2+KeyCollection+Enumerator", "MoveNext()"), |i, a| {
        step(i, a, table::version, |i, t, n| entry(i, t, n, table::KEYS))
    });
    interp.register_native(key("Dictionary`2+ValueCollection+Enumerator", "MoveNext()"), |i, a| {
        step(i, a, table::version, |i, t, n| entry(i, t, n, table::VALUES))
    });
    interp.register_native(key("Dictionary`2+Enumerator", "MoveNext()"), |i, a| step(i, a, table::version, pair_at));
    for owner in ["List`1", "HashSet`1", "Queue`1", "Stack`1", "Dictionary`2+KeyCollection", "Dictionary`2+ValueCollection", "Dictionary`2"] {
        register_enumerator_tail(interp, &format!("{owner}+Enumerator"));
    }
}

/// The entry of a dictionary at a place or after it, as a pair.
pub(crate) fn pair_at(interp: &mut Interpreter, dict: Handle, at: usize) -> Option<(usize, Value)> {
    let n = table::entry_at(interp, dict, at)?;
    let (k, v) = (table::cell(interp, dict, table::KEYS, n), table::cell(interp, dict, table::VALUES, n));
    Some((n, told_by(new_key_value_pair(interp, k, v), interp, dict)))
}

/// `value` as it must look where the signature says `object`: a primitive or a
/// struct boxed, a reference left alone.
///
/// Compiled code boxes with an explicit `box` before handing a value type to
/// an `object` slot, but natives that answer an `object`-returning member —
/// the non-generic `IEnumerator.Current`, `PropertyInfo.GetValue` — hold the
/// bare value. Left unboxed, `o is double d` and `case int i` see no type at
/// all and fail. `hint` names the value's type when the caller knows it; a
/// bare 32-bit integer is otherwise taken to be an `int`.
pub(crate) fn box_for_object(interp: &mut Interpreter, value: Value, hint: Option<TypeId>) -> Value {
    let registry = &interp.loader.registry;
    let hint = hint.filter(|t| t.is_valid() && registry.ty(*t).kind.is_value_like());
    let named = |name: &str| registry.find_type_by_name(name);
    let type_id = match &value {
        Value::Struct(s) => {
            // A boxed `T?` is the boxed `T`, or null.
            if registry.ty(s.type_id).full_name() == "System.Nullable`1" {
                return match s.fields.first().and_then(Value::as_i32) {
                    Some(0) | None => Value::Null,
                    _ => {
                        let inner = s.fields.get(1).cloned().unwrap_or(Value::Null);
                        let argument = hint.and_then(|t| registry.ty(t).generic_args.first().copied());
                        box_for_object(interp, inner, argument)
                    }
                };
            }
            Some(s.type_id)
        }
        Value::I32(_) => hint.or_else(|| named("System.Int32")),
        Value::I64(_) => hint.or_else(|| named("System.Int64")),
        Value::F(_) => hint.or_else(|| named("System.Double")),
        Value::NativeInt(_) => hint.or_else(|| named("System.IntPtr")),
        // A Guid is a string in its slot, and the empty one is null.
        _ if hint.is_some() && hint == named("System.Guid") => hint,
        _ => None,
    };
    // The zero of a decimal nobody assigned is a plain 0 in its slot.
    let value = if type_id.is_some() && type_id == interp.loader.registry.find_type_by_name("System.Decimal") {
        crate::decimal::as_decimal(interp, value)
    } else {
        value
    };
    match type_id {
        Some(t) => Value::Obj(interp.box_value(t, value)),
        None => value,
    }
}

fn register_enumerator_tail(interp: &mut Interpreter, type_name: &str) {
    interp.register_native(key(type_name, "get_Current()"), |i, a| {
        let this = receiver(i, a)?;
        Ok(Some(field(i, this, ENUM_CURRENT)))
    });
    // The non-generic `IEnumerator.Current` returns `object`, so a value type
    // comes out boxed — typed by the array it was read from, when it was.
    interp.register_native(key(type_name, "System.Collections.IEnumerator.get_Current()"), |i, a| {
        let this = receiver(i, a)?;
        let current = field(i, this, ENUM_CURRENT);
        let source = field_handle(i, this, ENUM_SOURCE);
        let element = element_type(i, source).or_else(|| element_type(i, this));
        Ok(Some(box_for_object(i, current, element)))
    });
    interp.register_native(key(type_name, "Reset()"), |i, a| {
        let this = receiver(i, a)?;
        set_field(i, this, ENUM_INDEX, Value::I32(-1));
        set_field(i, this, ENUM_CURRENT, Value::Null);
        Ok(None)
    });
    // `foreach` compiles to try/finally with a `Dispose` in the finally. These
    // enumerators hold no resource, so it has nothing to do — but it must
    // resolve, or every `foreach` fails on the way out of the loop.
    interp.register_native(key(type_name, "Dispose()"), |_, _| Ok(None));
}

// -- EqualityComparer<T> and Comparer<T> -------------------------------------
//
// A record's compiler-generated `Equals` does not compare fields directly: it
// calls `EqualityComparer<T>.Default.Equals(left.Field, right.Field)` for each
// one. Records therefore do not work at all without these two types, however
// simple the record is.

fn register_comparers(interp: &mut Interpreter) {
    // `((IComparable)boxed).CompareTo(other)` on a primitive, string, enum or
    // decimal. A program's own `IComparable` is found through its vtable
    // before the call ever reaches here; this is the framework types' half.
    interp.register_native("System.IComparable::CompareTo(object)", compare_boxed);
    interp.register_native("System.IComparable`1::CompareTo/1", compare_boxed);
    interp.register_native(key("EqualityComparer`1", "get_Default()"), |i, _a| {
        Ok(Some(default_comparer(i, "EqualityComparer`1")))
    });
    interp.register_native(key("Comparer`1", "get_Default()"), |i, _a| {
        Ok(Some(default_comparer(i, "Comparer`1")))
    });

    // What a comparer class written in C# derives from.
    for name in ["EqualityComparer`1", "Comparer`1"] {
        interp.register_native(key(name, ".ctor()"), |_i, _a| Ok(None));
    }

    interp.register_native(key("EqualityComparer`1", "Equals(!0,!0)"), |i, a| {
        let x = arg(i, a, 1)?;
        let y = arg(i, a, 2)?;
        Ok(Some(Value::I32(equals_dispatch(i, &x, &y)? as i32)))
    });
    interp.register_native(key("EqualityComparer`1", "GetHashCode(!0)"), |i, a| {
        let x = arg(i, a, 1)?;
        Ok(Some(Value::I32(hash_dispatch(i, &x)?)))
    });
    interp.register_native(key("Comparer`1", "Compare(!0,!0)"), |i, a| {
        let this = arg(i, a, 0)?;
        let x = arg(i, a, 1)?;
        let y = arg(i, a, 2)?;
        // A comparer from `Comparer<T>.Create` carries its `Comparison<T>`;
        // `Default` carries nothing and compares the values themselves.
        if let Some(comparison) = comparison_of(i, &this) {
            let result = crate::linq::call(i, &comparison, &[x, y])?;
            return Ok(Some(Value::I32(result.as_i32().unwrap_or(0))));
        }
        Ok(Some(Value::I32(compare_values(i, &x, &y)?)))
    });
    // `Comparer<T>.Create(comparison)`: a comparer that is the delegate.
    interp.register_native(key("Comparer`1", "Create/1"), |i, a| {
        let comparison = arg(i, a, 0)?;
        if comparison.as_handle().is_none_or(|h| h.is_null()) {
            return Err(ExecutionError::exception(
                rustclr_core::ClrExceptionKind::ArgumentNull,
                "Value cannot be null. (Parameter 'comparison')",
            ));
        }
        let Some(type_id) = named_type(i, "Comparer`1") else { return Ok(Some(Value::Null)) };
        let comparer = i.alloc_object(type_id);
        i.heap.with_mut::<rustclr_core::ClrObject, _>(comparer, |o| {
            o.fields.clear();
            o.fields.push(comparison);
        });
        Ok(Some(Value::Obj(comparer)))
    });
}

/// The `Comparison<T>` a comparer made by `Comparer<T>.Create` holds.
fn comparison_of(interp: &Interpreter, comparer: &Value) -> Option<Value> {
    let h = comparer.as_handle().filter(|h| !h.is_null())?;
    let first = interp.heap.with::<rustclr_core::ClrObject, _>(h, |o| o.fields.first().cloned()).flatten()?;
    first.as_handle().filter(|h| !h.is_null()).map(Value::Obj)
}

/// The cached `Default` instance, allocated on first use.
fn default_comparer(interp: &mut Interpreter, type_name: &str) -> Value {
    let Some(type_id) = named_type(interp, type_name) else {
        return Value::Null;
    };
    // Of what, where the call says so.
    let of = interp.current_type_arguments().first().copied();
    let type_id = match of {
        Some(of) if of != interp.loader.core().object => interp.loader.construct_generic(type_id, &[of]),
        _ => type_id,
    };
    default_of(interp, type_id)
}

/// The one `Default` of a comparer type, made on first use.
fn default_of(interp: &mut Interpreter, type_id: TypeId) -> Value {
    let slot = interp
        .loader
        .registry
        .ty(type_id)
        .static_fields
        .iter()
        .copied()
        .find(|f| interp.loader.registry.field(*f).name == DEFAULT_COMPARER_FIELD);
    let Some(slot) = slot else {
        // No cache slot: correctness does not depend on identity, so a fresh
        // instance still behaves correctly.
        return Value::Obj(interp.alloc_object(type_id));
    };
    if let Value::Obj(h) = interp.loader.static_value(slot) {
        if !h.is_null() {
            return Value::Obj(h);
        }
    }
    let handle = interp.alloc_object(type_id);
    interp.loader.set_static(slot, Value::Obj(handle));
    Value::Obj(handle)
}

/// Equality that honours a user-declared `Equals` override.
///
/// A record whose field is itself a record must compare that field by *its*
/// generated `Equals`, not by reference. Structural comparison alone would
/// report two equal nested records as different, so a managed override is
/// called when the receiver declares one.
pub(crate) fn equals_dispatch(interp: &mut Interpreter, x: &Value, y: &Value) -> ExecResult<bool> {
    crate::equality::equal(interp, x, y)
}

/// What `x.GetHashCode()` answers — the hash `EqualityComparer<T>.Default`
/// must give, because a hashed collection written in C# trusts it to agree
/// with `Equals`.
///
/// It used to be [`value_hash`], the runtime's own table hash: an object was
/// hashed by identity whatever it overrode, so two keys equal by their
/// `Equals` landed in different buckets of any managed hash table; and an
/// `int` hashed to a mixed 64-bit value, so a collection ordered by hash —
/// `ImmutableDictionary` is — enumerated in a different order than on .NET.
/// This follows .NET's own rules: an `int` is itself, a `long` and a `double`
/// fold their halves, a string is the runtime's string hash, a type with its
/// own `GetHashCode` is asked, and anything else hashes by identity.
pub(crate) fn hash_dispatch(interp: &mut Interpreter, x: &Value) -> ExecResult<i32> {
    fn fold(bits: i64) -> i32 {
        (bits as i32) ^ ((bits >> 32) as i32)
    }
    fn double_hash(f: f64) -> i32 {
        let mut bits = f.to_bits() as i64;
        // Both zeros, and every NaN, hash alike, as `Double.GetHashCode` makes them.
        if ((bits.wrapping_sub(1)) & 0x7FFF_FFFF_FFFF_FFFF) >= 0x7FEF_FFFF_FFFF_FFFF {
            bits &= 0x7FF0_0000_0000_0000;
        }
        fold(bits)
    }
    Ok(match x {
        Value::Null => 0,
        Value::I32(v) => *v,
        Value::I64(v) | Value::NativeInt(v) => fold(*v),
        Value::F(f) => double_hash(*f),
        Value::Obj(h) if h.is_null() => 0,
        Value::Obj(h) => {
            let h = *h;
            if let Some(text) = interp.heap.with::<ClrString, _>(h, |s| s.to_rust_string()) {
                return Ok(crate::strings::string_hash(&text));
            }
            if let Some(type_id) = interp.type_of(h) {
                if let Some(method) = find_get_hash_code(interp, type_id) {
                    let result = interp.invoke(method, vec![x.clone()])?;
                    return Ok(result.and_then(|v| v.as_i32()).unwrap_or(0));
                }
            }
            if let Some(inner) = interp.heap.with::<ClrBox, _>(h, |b| b.value.clone()) {
                return hash_dispatch(interp, &inner);
            }
            h.identity_hash()
        }
        other => crate::equality::hash(interp, other)? as i32,
    })
}

/// Finds a user-declared `GetHashCode()`, if any.
pub(crate) fn find_get_hash_code(interp: &Interpreter, type_id: TypeId) -> Option<MethodId> {
    interp.loader.registry.overriding(type_id, |info| {
        info.name == "GetHashCode" && info.signature.params.is_empty() && matches!(info.kind, MethodKind::Il(_))
    })
}

/// Finds a user-declared `Equals`: the override of `Equals(object)`, or the
/// `IEquatable<T>` one where a type has only that.
pub(crate) fn find_equals(interp: &Interpreter, type_id: TypeId) -> Option<MethodId> {
    use rustclr_core::metadata::TypeSig;
    let mut typed = None;
    let open = interp.loader.registry.ty(type_id).generic_definition;
    for t in interp.loader.registry.base_chain(type_id) {
        for m in &interp.loader.registry.ty(t).methods {
            let info = interp.loader.registry.method(*m);
            // `bool IEquatable<K>.Equals(K)` implemented explicitly has the
            // interface in its name.
            let explicit = info.name.starts_with("System.IEquatable<") && info.name.ends_with(">.Equals");
            let is_equals = (info.name == "Equals" || explicit) && info.signature.params.len() == 1;
            // One that implements the interface is virtual, if sealed; any
            // other `Equals(T)` is the program's own affair.
            if !is_equals || info.is_static() || !info.is_virtual() || !matches!(info.kind, MethodKind::Il(_)) {
                continue;
            }
            match info.signature.params[0].unwrap_modifiers() {
                // `IEquatable<T>.Equals(T)` of the type itself wins, as with
                // .NET's EqualityComparer<T>.Default: a struct may implement
                // only that and throw from `Equals(object)` (Roslyn's
                // BinderCacheKey does).
                TypeSig::ValueType(tok) | TypeSig::Class(tok) | TypeSig::GenericInst { definition: tok, .. } if t == type_id || Some(t) == open => {
                    // A struct nested in a generic class (Roslyn's
                    // VariableIdentifier) names itself as a generic instance
                    // of its own definition.
                    let own = interp
                        .loader
                        .assembly_opt(info.assembly)
                        .and_then(|a| interp.loader.resolve_type_token(a, *tok))
                        .is_some_and(|p| p == type_id || Some(p) == open);
                    if own {
                        return Some(*m);
                    }
                    typed = typed.or(Some(*m))
                }
                // `Equals(string)` on another type is an ordinary method.
                _ => {}
            }
        }
    }
    find_object_equals(interp, type_id).or(typed)
}

/// The type's own (or inherited) IL `Equals(object)`, if it overrides it.
pub(crate) fn find_object_equals(interp: &Interpreter, type_id: TypeId) -> Option<MethodId> {
    use rustclr_core::metadata::TypeSig;
    interp.loader.registry.overriding(type_id, |info| {
        info.name == "Equals"
            && info.signature.params.len() == 1
            && matches!(info.kind, MethodKind::Il(_))
            && matches!(info.signature.params[0].unwrap_modifiers(), TypeSig::Object)
    })
}

/// `IComparable.CompareTo(object)` with a framework value as the receiver:
/// null sorts first, and a value of another type is an `ArgumentException`,
/// as on .NET.
fn compare_boxed(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let this = arg(interp, args, 0)?;
    let other = arg(interp, args, 1)?;
    let open = |interp: &mut Interpreter, v: &Value| -> (Value, Option<TypeId>) {
        match v {
            Value::Obj(h) if !h.is_null() => match interp.heap.with::<ClrBox, _>(*h, |b| (b.value.clone(), b.type_id)) {
                Some((inner, t)) => (inner, Some(t)),
                None => (v.clone(), interp.type_of(*h)),
            },
            other => (other.clone(), None),
        }
    };
    if matches!(other, Value::Null) || other.as_handle().is_some_and(|h| h.is_null()) {
        return Ok(Some(Value::I32(1)));
    }
    let (a, ta) = open(interp, &this);
    let (b, tb) = open(interp, &other);
    if let (Some(ta), Some(tb)) = (ta, tb) {
        if ta != tb {
            let name = interp.loader.registry.ty(ta).name.clone();
            return Err(ExecutionError::exception(
                ClrExceptionKind::Argument,
                format!("Object must be of type {name}."),
            ));
        }
    }
    Ok(Some(Value::I32(compare_values(interp, &a, &b)?)))
}

/// Ordering for `Comparer<T>.Default`, `OrderBy` and `Sort`: numbers
/// numerically, strings ordinally, a tuple field by field, and any other type
/// by its own `CompareTo`. Null sorts first. A type without one is refused
/// rather than ordered arbitrarily.
pub(crate) fn compare_values(interp: &mut Interpreter, x: &Value, y: &Value) -> ExecResult<i32> {
    let plain = |interp: &Interpreter, v: &Value| -> Value {
        match v {
            // `T?` orders as its value, or as null.
            Value::Struct(s) if s.fields.len() == 2 && interp.loader.registry.ty(s.type_id).full_name() == "System.Nullable`1" => {
                if s.fields[0].is_truthy() { s.fields[1].clone() } else { Value::Null }
            }
            other => unbox(interp, other),
        }
    };
    let (x, y) = (&plain(interp, x), &plain(interp, y));
    let missing = |v: &Value| v.is_null() || v.as_handle().is_some_and(|h| h.is_null());
    match (missing(x), missing(y)) {
        (true, true) => return Ok(0),
        (true, false) => return Ok(-1),
        (false, true) => return Ok(1),
        _ => {}
    }
    if crate::decimal::is_decimal(interp, x) || crate::decimal::is_decimal(interp, y) {
        let (a, b) = (crate::decimal::to_dec(interp, x)?, crate::decimal::to_dec(interp, y)?);
        return Ok(a.cmp(&b) as i32);
    }
    let whole = |v: &Value| match v {
        Value::I32(n) => Some(*n as i64),
        Value::I64(n) | Value::NativeInt(n) => Some(*n),
        _ => None,
    };
    if let (Some(a), Some(b)) = (whole(x), whole(y)) {
        return Ok(a.cmp(&b) as i32);
    }
    if let (Some(a), Some(b)) = (as_number(x), as_number(y)) {
        return Ok(match a.partial_cmp(&b) {
            Some(core::cmp::Ordering::Less) => -1,
            Some(core::cmp::Ordering::Greater) => 1,
            Some(core::cmp::Ordering::Equal) => 0,
            // A NaN sorts before every number.
            None => b.is_nan() as i32 - a.is_nan() as i32,
        });
    }
    if let (Value::Obj(a), Value::Obj(b)) = (x, y) {
        if let (Some(sa), Some(sb)) = (
            interp.heap.with::<ClrString, _>(*a, |s| s.units.clone()),
            interp.heap.with::<ClrString, _>(*b, |s| s.units.clone()),
        ) {
            return Ok(sa.cmp(&sb) as i32);
        }
    }
    let type_id = match x {
        Value::Struct(s) => Some(s.type_id),
        Value::Obj(h) => interp.type_of(*h),
        _ => None,
    };
    if let Some(type_id) = type_id {
        if let (Value::Struct(a), Value::Struct(b)) = (x, y) {
            if interp.loader.registry.ty(type_id).full_name().starts_with("System.ValueTuple`") {
                for (p, q) in a.fields.iter().zip(b.fields.iter()) {
                    let order = compare_values(interp, p, q)?;
                    if order != 0 {
                        return Ok(order);
                    }
                }
                return Ok(0);
            }
        }
        if let Some(method) = find_compare_to(interp, type_id) {
            let this = crate::equality::this_for(interp, x);
            let other = crate::equality::argument_for(interp, method, y);
            return Ok(interp.invoke(method, vec![this, other])?.and_then(|v| v.as_i32()).unwrap_or(0));
        }
    }
    if let (Value::Obj(a), Value::Obj(b)) = (x, y) {
        if a == b {
            return Ok(0);
        }
    }
    Err(ExecutionError::exception(ClrExceptionKind::Argument, "At least one object must implement IComparable."))
}

/// A type's own `CompareTo`, the typed one if it has both.
fn find_compare_to(interp: &Interpreter, type_id: TypeId) -> Option<MethodId> {
    let mut untyped = None;
    for t in interp.loader.registry.base_chain(type_id) {
        for m in &interp.loader.registry.ty(t).methods {
            let info = interp.loader.registry.method(*m);
            let named = info.name == "CompareTo" || info.name.ends_with(".CompareTo");
            if !named || info.signature.params.len() != 1 || info.is_static() || !matches!(info.kind, MethodKind::Il(_)) {
                continue;
            }
            if matches!(info.signature.params[0].unwrap_modifiers(), rustclr_core::metadata::TypeSig::Object) {
                untyped = untyped.or(Some(*m));
            } else {
                return Some(*m);
            }
        }
    }
    untyped
}

#[cfg(test)]
mod tests {
    use super::*;

    fn interpreter() -> Interpreter {
        let mut i = Interpreter::with_host(Box::new(rustclr_core::CaptureHost::new()));
        crate::install(&mut i);
        i
    }

    #[test]
    fn equal_values_hash_equally_across_widths() {
        let i = interpreter();
        assert!(values_equal(&i, &Value::I32(7), &Value::I64(7)));
        assert_eq!(value_hash(&i, &Value::I32(7)), value_hash(&i, &Value::I64(7)));
        // A double holding an integral value must agree with the integer.
        assert!(values_equal(&i, &Value::F(7.0), &Value::I32(7)));
        assert_eq!(value_hash(&i, &Value::F(7.0)), value_hash(&i, &Value::I32(7)));
    }

    #[test]
    fn strings_compare_and_hash_by_content_not_identity() {
        let mut i = interpreter();
        let a = Value::Obj(i.alloc_string("hello"));
        // A second allocation of the same text, bypassing the intern table.
        let b = Value::Obj(i.alloc_clr_string(ClrString {
            units: "hello".encode_utf16().collect(),
        }));
        assert_ne!(a, b, "distinct handles");
        assert!(values_equal(&i, &a, &b));
        assert_eq!(value_hash(&i, &a), value_hash(&i, &b));
    }

    #[test]
    fn the_collection_types_are_registered() {
        let i = interpreter();
        for k in [
            "System.Collections.Generic.List`1::Add(!0)",
            "System.Collections.Generic.List`1::GetEnumerator()",
            "System.Collections.Generic.List`1+Enumerator::MoveNext()",
            "System.Collections.Generic.Dictionary`2::TryGetValue(!0,!1&)",
            "System.Collections.Generic.HashSet`1::Add(!0)",
            "System.Collections.Generic.Queue`1::Enqueue(!0)",
            "System.Collections.Generic.Stack`1::Push(!0)",
        ] {
            assert!(i.has_native(k), "missing native binding: {k}");
        }
    }
}

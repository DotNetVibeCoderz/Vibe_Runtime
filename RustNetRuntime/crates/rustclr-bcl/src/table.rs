//! The hash table under `Dictionary<K,V>` and `HashSet<T>`.
//!
//! It is laid out as .NET's: a table of buckets, each the head of a chain
//! through the entries, and the entries themselves in arrays side by side. An
//! entry that is removed leaves a hole, the next one added fills the last hole
//! made, and enumeration goes past holes. So the order things come out in is
//! .NET's after removals too, a loop may remove what it is looking at, and
//! neither adding nor removing moves anything else.
//!
//! Every array belongs to the managed heap: the collector sees a table as an
//! object with a few arrays.

use crate::collections::{element_at, element_count, elements, field, field_handle, set_field, with_values};
use crate::equality::Keying;
use rustclr_core::{ArrayStorage, ClrArray, ExecResult, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

const BUCKETS: usize = 0;
/// For an entry, one more than the place of the next in its chain, or 0. For a
/// hole, -1 less one more than the place of the hole made before it.
const NEXT: usize = 1;
pub(crate) const KEYS: usize = 2;
/// The `IEqualityComparer<T>`; null is the default one. It survives `Clear`.
const COMPARER: usize = 3;
/// One more than the place of the last hole made, or 0.
const FREE: usize = 4;
const HOLES: usize = 5;
/// Goes up with every entry added, and with nothing else: an enumerator takes
/// a removal without complaint, and an addition not.
const VERSION: usize = 6;
/// Only a dictionary has these.
pub(crate) const VALUES: usize = 7;

const INITIAL_BUCKETS: usize = 8;

/// Where a key is, or where it would go.
pub(crate) struct Place {
    bucket: usize,
    /// One more than the entry before it in the chain, or 0.
    before: i32,
    pub(crate) index: Option<usize>,
}

fn int_at(i: &Interpreter, array: Handle, n: usize) -> i32 {
    element_at(i, array, n).and_then(|v| v.as_i32()).unwrap_or(0)
}

fn set_int(i: &mut Interpreter, array: Handle, n: usize, v: i32) {
    i.heap.with_mut::<ClrArray, _>(array, |a| a.storage.set(n, &Value::I32(v)));
}

fn number(i: &Interpreter, this: Handle, slot: usize) -> i32 {
    field(i, this, slot).as_i32().unwrap_or(0)
}

/// Empties a table, or makes a new object one.
pub(crate) fn reset(i: &mut Interpreter, this: Handle, dictionary: bool) {
    let int = i.loader.primitive_type(rustclr_core::Primitive::Int32);
    let buckets = i.alloc_array(int, INITIAL_BUCKETS);
    set_field(i, this, BUCKETS, Value::Obj(buckets));
    let next = i.alloc_array(int, 0);
    set_field(i, this, NEXT, Value::Obj(next));
    for slot in [KEYS, VALUES].into_iter().take(1 + dictionary as usize) {
        let array = i.alloc_value_array(0);
        set_field(i, this, slot, Value::Obj(array));
    }
    set_field(i, this, FREE, Value::I32(0));
    set_field(i, this, HOLES, Value::I32(0));
}

/// Keeps `comparer`, refusing one that has no `Equals` and `GetHashCode`.
pub(crate) fn set_comparer(i: &mut Interpreter, this: Handle, comparer: Value) -> ExecResult<()> {
    Keying::of(i, &comparer)?;
    set_field(i, this, COMPARER, comparer);
    Ok(())
}

pub(crate) fn comparer(i: &Interpreter, this: Handle) -> Value {
    field(i, this, COMPARER)
}

pub(crate) fn keying(i: &mut Interpreter, this: Handle) -> ExecResult<Keying> {
    let comparer = field(i, this, COMPARER);
    Keying::of_items(i, &comparer, |i| i.told_argument(this, 0))
}

pub(crate) fn count(i: &Interpreter, this: Handle) -> usize {
    element_count(i, field_handle(i, this, KEYS)) - number(i, this, HOLES) as usize
}

pub(crate) fn version(i: &Interpreter, this: Handle) -> i32 {
    number(i, this, VERSION)
}

/// Looks for `k`. Its hash is asked once, here, whatever is done next.
pub(crate) fn locate(i: &mut Interpreter, this: Handle, k: &Value) -> ExecResult<Place> {
    let buckets = field_handle(i, this, BUCKETS);
    if buckets.is_null() {
        return Ok(Place { bucket: 0, before: 0, index: None });
    }
    let keying = keying(i, this)?;
    let hash = keying.hash(i, k)?;
    let bucket = (hash % element_count(i, buckets).max(1) as u64) as usize;
    let (next, keys) = (field_handle(i, this, NEXT), field_handle(i, this, KEYS));
    let (mut before, mut link) = (0, int_at(i, buckets, bucket));
    // Bounded by the entries: a chain an `Equals` damaged cannot go on forever.
    for _ in 0..=element_count(i, keys) {
        if link <= 0 {
            break;
        }
        let index = link as usize - 1;
        let Some(candidate) = element_at(i, keys, index) else { break };
        if keying.equal(i, &candidate, k)? {
            return Ok(Place { bucket, before, index: Some(index) });
        }
        (before, link) = (link, int_at(i, next, index));
    }
    Ok(Place { bucket, before: 0, index: None })
}

pub(crate) fn find(i: &mut Interpreter, this: Handle, k: &Value) -> ExecResult<Option<usize>> {
    Ok(locate(i, this, k)?.index)
}

/// Adds `k`, and `v` in a dictionary, where [`locate`] did not find it.
pub(crate) fn insert(i: &mut Interpreter, this: Handle, mut place: Place, k: Value, v: Option<Value>) -> ExecResult<usize> {
    if field_handle(i, this, BUCKETS).is_null() {
        reset(i, this, v.is_some());
        place = locate(i, this, &k)?;
    }
    let (buckets, next, keys) = (field_handle(i, this, BUCKETS), field_handle(i, this, NEXT), field_handle(i, this, KEYS));
    let changed = number(i, this, VERSION).wrapping_add(1);
    set_field(i, this, VERSION, Value::I32(changed));
    let head = int_at(i, buckets, place.bucket);
    let free = number(i, this, FREE);
    let index = if free > 0 {
        let index = free as usize - 1;
        let before = -int_at(i, next, index) - 1;
        let holes = number(i, this, HOLES);
        set_field(i, this, FREE, Value::I32(before));
        set_field(i, this, HOLES, Value::I32(holes - 1));
        with_values(i, keys, |ks| ks[index] = k);
        set_int(i, next, index, head);
        if let Some(v) = v {
            let values = field_handle(i, this, VALUES);
            with_values(i, values, |vs| vs[index] = v);
        }
        index
    } else {
        let index = element_count(i, keys);
        with_values(i, keys, |ks| ks.push(k));
        i.heap.with_mut::<ClrArray, _>(next, |a| {
            if let ArrayStorage::I32(links) = &mut a.storage {
                links.push(head);
                a.dimensions[0] = links.len() as u32;
            }
        });
        if let Some(v) = v {
            let values = field_handle(i, this, VALUES);
            with_values(i, values, |vs| vs.push(v));
        }
        index
    };
    set_int(i, buckets, place.bucket, index as i32 + 1);
    if index + 1 > element_count(i, buckets) {
        link_again(i, this, (index + 1) * 2)?;
    }
    Ok(index)
}

/// Takes out the entry [`locate`] found.
pub(crate) fn remove(i: &mut Interpreter, this: Handle, place: &Place, dictionary: bool) {
    let Some(index) = place.index else { return };
    let next = field_handle(i, this, NEXT);
    let after = int_at(i, next, index);
    if place.before > 0 {
        set_int(i, next, place.before as usize - 1, after);
    } else {
        let buckets = field_handle(i, this, BUCKETS);
        set_int(i, buckets, place.bucket, after);
    }
    let (free, holes) = (number(i, this, FREE), number(i, this, HOLES));
    set_int(i, next, index, -free - 1);
    set_field(i, this, FREE, Value::I32(index as i32 + 1));
    set_field(i, this, HOLES, Value::I32(holes + 1));
    for slot in [KEYS, VALUES].into_iter().take(1 + dictionary as usize) {
        let array = field_handle(i, this, slot);
        with_values(i, array, |vs| vs[index] = Value::Null);
    }
}

/// Makes a bucket table of `size` for the entries, of which none is a hole.
fn link_again(i: &mut Interpreter, this: Handle, size: usize) -> ExecResult<()> {
    let keys = elements(i, field_handle(i, this, KEYS));
    let keying = keying(i, this)?;
    let size = size.max(INITIAL_BUCKETS);
    let (mut buckets, mut next) = (vec![0i32; size], vec![0i32; keys.len()]);
    for (index, k) in keys.iter().enumerate() {
        let bucket = (keying.hash(i, k)? % size as u64) as usize;
        next[index] = core::mem::replace(&mut buckets[bucket], index as i32 + 1);
    }
    let int = i.loader.primitive_type(rustclr_core::Primitive::Int32);
    for (slot, links) in [(BUCKETS, buckets), (NEXT, next)] {
        let array = i.alloc_array(int, links.len());
        i.heap.with_mut::<ClrArray, _>(array, |a| a.storage = ArrayStorage::I32(links));
        set_field(i, this, slot, Value::Obj(array));
    }
    Ok(())
}

/// `TrimExcess`: closes the holes.
pub(crate) fn trim(i: &mut Interpreter, this: Handle, dictionary: bool) -> ExecResult<()> {
    if number(i, this, HOLES) == 0 {
        return Ok(());
    }
    for slot in [KEYS, VALUES].into_iter().take(1 + dictionary as usize) {
        let left = column(i, this, slot);
        let array = field_handle(i, this, slot);
        with_values(i, array, |vs| *vs = left);
    }
    set_field(i, this, FREE, Value::I32(0));
    set_field(i, this, HOLES, Value::I32(0));
    let size = element_count(i, field_handle(i, this, KEYS));
    link_again(i, this, size)
}

/// The first entry at `from` or after it.
pub(crate) fn entry_at(i: &Interpreter, this: Handle, from: usize) -> Option<usize> {
    let next = field_handle(i, this, NEXT);
    i.heap
        .with::<ClrArray, _>(next, |a| match &a.storage {
            ArrayStorage::I32(links) => (from..links.len()).find(|n| links[*n] >= 0),
            _ => None,
        })
        .flatten()
}

/// The keys or the values, in order.
pub(crate) fn column(i: &Interpreter, this: Handle, slot: usize) -> Vec<Value> {
    let all = elements(i, field_handle(i, this, slot));
    if number(i, this, HOLES) == 0 {
        return all;
    }
    let mut left = Vec::with_capacity(all.len());
    let mut at = 0;
    while let Some(n) = entry_at(i, this, at) {
        left.extend(all.get(n).cloned());
        at = n + 1;
    }
    left
}

/// The key or the value at `n`.
pub(crate) fn cell(i: &Interpreter, this: Handle, slot: usize, n: usize) -> Value {
    element_at(i, field_handle(i, this, slot), n).unwrap_or(Value::Null)
}

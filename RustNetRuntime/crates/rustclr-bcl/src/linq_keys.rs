//! The LINQ operators that work by key: `Distinct`, `Union`, `Intersect`,
//! `Except` and their `By` forms, `GroupBy`, the joins, `ToLookup`,
//! `ToDictionary`, `ToHashSet`, `CountBy`, `AggregateBy`, `Contains` and
//! `SequenceEqual`.
//!
//! Each takes an optional `IEqualityComparer<T>` last. Natives bind by arity,
//! where that comparer and a selector look alike, so what an argument is comes
//! from the call site's own signature ([`declared`]).

use crate::collections::{element_at, element_count, field, field_handle, set_add, set_field, with_values};
use crate::equality::{Keying, Keys};
use crate::linq::{call, declared, given, key, made_of, new_grouping, type_of_argument};
use crate::sequence::{lazy, read, Step};
use crate::support::*;
use rustclr_core::{ExecResult, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

/// The comparer in argument `n`, or null; one that is none is refused now.
fn comparer(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Value> {
    let comparer = if a.len() > n { arg(i, a, n)? } else { Value::Null };
    Keying::of(i, &comparer)?;
    Ok(comparer)
}

/// `selector(v)`, or `v` itself where there is none.
fn selected(i: &mut Interpreter, selector: &Option<Value>, v: &Value) -> ExecResult<Value> {
    match selector {
        Some(s) => call(i, s, &[v.clone()]),
        None => Ok(v.clone()),
    }
}

/// (first[, second][, keySelector][, comparer]); `by` says whether there is a
/// selector. `Union` is what is distinct in both one after the other.
fn set_operator(i: &mut Interpreter, a: &[Value], step: Step, two: bool, by: bool) -> ExecResult<Option<Value>> {
    let first = given(i, a, 0, if two { "first" } else { "source" })?;
    let second = if two { given(i, a, 1, "second")? } else { Value::Null };
    let selector = if by { given(i, a, 1 + two as usize, "keySelector")? } else { Value::Null };
    let comparer = comparer(i, a, 1 + two as usize + by as usize)?;
    if step == Step::Distinct && two {
        let both = lazy(i, Step::Concat, !by as i64, None, &[first, second])?.unwrap_or(Value::Null);
        return lazy(i, step, 0, None, &[both, selector, Value::Null, comparer]);
    }
    lazy(i, step, 0, None, &[first, selector, second, comparer])
}

/// The groups of a sequence, in the order their keys first appeared.
pub(crate) fn grouped(i: &mut Interpreter, source: &Value, key: &Value, element: &Option<Value>, comparer: &Value) -> ExecResult<(Vec<Value>, Vec<Vec<Value>>)> {
    let mut keys = Keys::new(Keying::of(i, comparer)?);
    let mut groups: Vec<Vec<Value>> = Vec::new();
    read(i, source, |i, items| {
        while let Some(v) = items.next(i)? {
            let k = call(i, key, &[v.clone()])?;
            let (n, new) = keys.add(i, k)?;
            if new {
                groups.push(Vec::new());
            }
            let v = selected(i, element, &v)?;
            groups[n].push(v);
        }
        Ok(())
    })?;
    Ok((keys.items, groups))
}

/// (source, key[, element][, result][, comparer]).
fn group_by(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (source, by) = (given(i, a, 0, "source")?, given(i, a, 1, "keySelector")?);
    let (mut element, mut result, mut compare) = (Value::Null, Value::Null, Value::Null);
    for n in 2..a.len() {
        match declared(i, n) {
            3 => result = given(i, a, n, "resultSelector")?,
            2 => element = given(i, a, n, "elementSelector")?,
            _ => compare = comparer(i, a, n)?,
        }
    }
    let types = [type_of_argument(i, 1), type_of_argument(i, if element.is_null() { 0 } else { 2 })];
    let of = made_of(i, "System.Linq.Grouping`2", &types);
    lazy(i, Step::GroupBy, 0, of, &[source, by, element, result, compare])
}

/// The joins: (outer, inner, outerKey, innerKey[, result][, comparer]), those
/// of .NET 11 without a selector yielding `(outer, inner)`, or for `GroupJoin`
/// a grouping by the outer element.
///
/// The order is dotnet/runtime's (`FullJoin.cs`, `LeftJoin.cs`,
/// `RightJoin.cs`): rows follow the probing side — outer, or inner for a right
/// join — each with its matches in the order they appeared, and a full join
/// then adds the unmatched inner elements group by group, groups in the order
/// their key first appeared.
fn join(i: &mut Interpreter, a: &[Value], step: Step) -> ExecResult<Option<Value>> {
    let mut args = Vec::with_capacity(6);
    for (n, name) in ["outer", "inner", "outerKeySelector", "innerKeySelector"].into_iter().enumerate() {
        args.push(given(i, a, n, name)?);
    }
    // A result selector is a `Func<TOuter, TInner, TResult>`: three type
    // arguments, where a comparer has one.
    let (mut result, mut compare) = (Value::Null, Value::Null);
    for n in 4..a.len() {
        if declared(i, n) == 3 {
            result = given(i, a, n, "resultSelector")?;
        } else {
            compare = comparer(i, a, n)?;
        }
    }
    let types = [type_of_argument(i, 0), type_of_argument(i, 1)];
    let of = match step {
        _ if !result.is_null() => None,
        Step::GroupJoin => made_of(i, "System.Linq.Grouping`2", &types),
        _ => made_of(i, "System.ValueTuple`2", &types),
    };
    args.extend([result, compare]);
    // `default(TOuter)` and `default(TInner)` stand for a side without a match.
    let [outer, inner] = types.map(|t| t.map_or(-1, |t| t.0 as i32));
    lazy(i, step, (outer as i64) << 32 | inner as u32 as i64, of, &args)
}

/// (source, key[, element][, comparer]): which of the two a third argument is.
fn element_and_comparer(i: &mut Interpreter, a: &[Value]) -> ExecResult<(Option<Value>, Value)> {
    let (mut element, mut comparer) = (None, Value::Null);
    for n in 2..a.len() {
        if declared(i, n) == 2 {
            element = Some(given(i, a, n, "elementSelector")?);
        } else {
            comparer = arg(i, a, n)?;
        }
    }
    Ok((element, comparer))
}

fn new_dictionary(i: &mut Interpreter, comparer: Value) -> ExecResult<rustclr_gc::Handle> {
    let t = crate::collections::named_type(i, "Dictionary`2")
        .ok_or_else(|| crate::collections::invalid_operation("Dictionary is not available."))?;
    let dict = i.alloc_object(t);
    i.keep(Value::Obj(dict));
    crate::table::reset(i, dict, true);
    crate::table::set_comparer(i, dict, comparer)?;
    Ok(dict)
}

/// The groups are made at once, and found again through a table of their keys.
fn to_lookup(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (source, key) = (given(i, a, 0, "source")?, given(i, a, 1, "keySelector")?);
    let (element, comparer) = element_and_comparer(i, a)?;
    let types = [type_of_argument(i, 1), type_of_argument(i, if element.is_some() { 2 } else { 0 })];
    let (group, told) = (made_of(i, "System.Linq.Grouping`2", &types), made_of(i, "System.Linq.Lookup`2", &types));
    let Some(type_id) = i.loader.registry.find_type_by_name("System.Linq.Lookup`2") else { return Ok(Some(Value::Null)) };
    let table = new_dictionary(i, comparer.clone())?;
    let (keys, members) = grouped(i, &source, &key, &element, &comparer)?;
    let groups = i.alloc_value_array(0);
    i.keep(Value::Obj(groups));
    // A dictionary takes no null, and a lookup does.
    let mut without = -1;
    for (n, (k, members)) in keys.into_iter().zip(members).enumerate() {
        if crate::sequence::is_null(&k) {
            without = n as i32;
        } else {
            crate::collections::dictionary_set(i, table, k.clone(), Value::I32(n as i32))?;
        }
        let group = new_grouping(i, k, members, group);
        with_values(i, groups, |v| v.push(group));
    }
    let lookup = i.alloc_object(type_id);
    for (slot, v) in [Value::Obj(table), Value::Obj(groups), Value::I32(without)].into_iter().enumerate() {
        set_field(i, lookup, slot, v);
    }
    if let Some(of) = told.filter(|t| *t != type_id) {
        i.show_as(lookup, of);
    }
    Ok(Some(Value::Obj(lookup)))
}

/// The group of a key in a lookup.
fn group_in(i: &mut Interpreter, lookup: Handle, k: &Value) -> ExecResult<Option<Value>> {
    let n = if crate::sequence::is_null(k) {
        field(i, lookup, 2).as_i32()
    } else {
        let table = field_handle(i, lookup, 0);
        crate::collections::dict_get(i, table, k)?.and_then(|n| n.as_i32())
    };
    let groups = field_handle(i, lookup, 1);
    Ok(n.and_then(|n| usize::try_from(n).ok()).and_then(|n| element_at(i, groups, n)))
}

fn register_lookup(interp: &mut Interpreter) {
    interp.register_native("System.Linq.Lookup`2::get_Item(!0)", |i, a| {
        let (this, k) = (arg_handle(i, a, 0)?, arg(i, a, 1)?);
        match group_in(i, this, &k)? {
            Some(group) => Ok(Some(group)),
            None => {
                let of = crate::extras::type_arg(i, 1);
                Ok(Some(crate::sequence::array_of(i, of, &[])))
            }
        }
    });
    interp.register_native("System.Linq.Lookup`2::Contains(!0)", |i, a| {
        let (this, k) = (arg_handle(i, a, 0)?, arg(i, a, 1)?);
        Ok(Some(Value::I32(group_in(i, this, &k)?.is_some() as i32)))
    });
    interp.register_native("System.Linq.Lookup`2::get_Count()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let groups = field_handle(i, this, 1);
        Ok(Some(Value::I32(element_count(i, groups) as i32)))
    });
    interp.register_native("System.Linq.Lookup`2::GetEnumerator()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let groups = field_handle(i, this, 1);
        Ok(Some(crate::collections::new_enumerator(i, "List`1+Enumerator", groups)))
    });
}

fn to_dictionary(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    // Without selectors the source is pairs: KeyValuePair objects or tuples.
    if a.len() == 1 || declared(i, 1) == 1 {
        let comparer = if a.len() > 1 { arg(i, a, 1)? } else { Value::Null };
        let dict = new_dictionary(i, comparer)?;
        read(i, &source, |i, items| {
            while let Some(pair) = items.next(i)? {
                let (k, v) = match &pair {
                    Value::Struct(s) => (s.fields.first().cloned(), s.fields.get(1).cloned()),
                    Value::Obj(h) => (Some(crate::collections::field(i, *h, 0)), Some(crate::collections::field(i, *h, 1))),
                    _ => (None, None),
                };
                crate::collections::dictionary_add(i, dict, k.unwrap_or(Value::Null), v.unwrap_or(Value::Null))?;
            }
            Ok(())
        })?;
        return Ok(Some(Value::Obj(dict)));
    }
    let key = given(i, a, 1, "keySelector")?;
    let (element, comparer) = element_and_comparer(i, a)?;
    let dict = new_dictionary(i, comparer)?;
    read(i, &source, |i, items| {
        while let Some(v) = items.next(i)? {
            let k = call(i, &key, &[v.clone()])?;
            let v = selected(i, &element, &v)?;
            crate::collections::dictionary_add(i, dict, k, v)?;
        }
        Ok(())
    })?;
    Ok(Some(Value::Obj(dict)))
}

fn to_hash_set(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    let comparer = if a.len() > 1 { arg(i, a, 1)? } else { Value::Null };
    let Some(t) = crate::collections::named_type(i, "HashSet`1") else { return Ok(Some(Value::Null)) };
    let set = i.alloc_object(t);
    i.keep(Value::Obj(set));
    crate::table::reset(i, set, false);
    crate::table::set_comparer(i, set, comparer)?;
    read(i, &source, |i, items| {
        while let Some(v) = items.next(i)? {
            set_add(i, set, v)?;
        }
        Ok(())
    })?;
    Ok(Some(Value::Obj(set)))
}

/// (source, key, seed or its selector, accumulate[, comparer]).
fn aggregate_by(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (source, by) = (given(i, a, 0, "source")?, given(i, a, 1, "keySelector")?);
    // Both overloads have three type arguments; the seed's selector is a
    // `Func<TKey, TAccumulate>`, the seed itself a bare `TAccumulate`.
    let selects = declared(i, 2) == 2;
    let seed = if selects { given(i, a, 2, "seedSelector")? } else { arg(i, a, 2)? };
    let (f, compare) = (given(i, a, 3, "func")?, comparer(i, a, 4)?);
    let types = [type_of_argument(i, 1), type_of_argument(i, 2)];
    let of = made_of(i, "System.Collections.Generic.KeyValuePair`2", &types);
    lazy(i, Step::AggregateBy, selects as i64, of, &[source, by, seed, f, compare])
}

pub fn register(interp: &mut Interpreter) {
    register_lookup(interp);
    macro_rules! set_operators {
        ($($name:literal $step:ident $two:literal $by:literal),* $(,)?) => {$(
            interp.register_native(key($name), |i, a| set_operator(i, a, Step::$step, $two, $by));
        )*};
    }
    set_operators!(
        "Distinct/1" Distinct false false, "Distinct/2" Distinct false false,
        "DistinctBy/2" Distinct false true, "DistinctBy/3" Distinct false true,
        "Union/2" Distinct true false, "Union/3" Distinct true false,
        "UnionBy/3" Distinct true true, "UnionBy/4" Distinct true true,
        "Intersect/2" Intersect true false, "Intersect/3" Intersect true false,
        "IntersectBy/3" Intersect true true, "IntersectBy/4" Intersect true true,
        "Except/2" Except true false, "Except/3" Except true false,
        "ExceptBy/3" Except true true, "ExceptBy/4" Except true true,
    );
    for name in ["GroupBy/2", "GroupBy/3", "GroupBy/4", "GroupBy/5"] {
        interp.register_native(key(name), group_by);
    }
    macro_rules! joins {
        ($($name:literal $step:ident),* $(,)?) => {$(
            for arity in 4..=6 {
                interp.register_native(key(&format!("{}/{arity}", $name)), |i, a| join(i, a, Step::$step));
            }
        )*};
    }
    joins!("Join" Join, "LeftJoin" LeftJoin, "RightJoin" RightJoin, "FullJoin" FullJoin, "GroupJoin" GroupJoin);
    for name in ["ToLookup/2", "ToLookup/3", "ToLookup/4"] {
        interp.register_native(key(name), to_lookup);
    }
    for name in ["ToDictionary/1", "ToDictionary/2", "ToDictionary/3", "ToDictionary/4"] {
        interp.register_native(key(name), to_dictionary);
    }
    for name in ["ToHashSet/1", "ToHashSet/2"] {
        interp.register_native(key(name), to_hash_set);
    }
    for name in ["CountBy/2", "CountBy/3"] {
        interp.register_native(key(name), |i, a| {
            let (source, by, compare) = (given(i, a, 0, "source")?, given(i, a, 1, "keySelector")?, comparer(i, a, 2)?);
            let types = [type_of_argument(i, 1), Some(i.loader.primitive_type(rustclr_core::Primitive::Int32))];
            let of = made_of(i, "System.Collections.Generic.KeyValuePair`2", &types);
            lazy(i, Step::CountBy, 0, of, &[source, by, compare])
        });
    }
    for name in ["AggregateBy/4", "AggregateBy/5"] {
        interp.register_native(key(name), aggregate_by);
    }
    for name in ["Contains/2", "Contains/3"] {
        interp.register_native(key(name), |i, a| {
            let (source, needle, comparer) = (given(i, a, 0, "source")?, arg(i, a, 1)?, comparer(i, a, 2)?);
            let compare = Keying::of(i, &comparer)?;
            let found = read(i, &source, |i, items| {
                items.hold(&Value::Null);
                while let Some(v) = items.next(i)? {
                    if compare.equal(i, &v, &needle)? {
                        return Ok(true);
                    }
                }
                Ok(false)
            })?;
            Ok(Some(Value::I32(found as i32)))
        });
    }
    for name in ["SequenceEqual/2", "SequenceEqual/3"] {
        interp.register_native(key(name), |i, a| {
            let (first, second, comparer) = (given(i, a, 0, "first")?, given(i, a, 1, "second")?, comparer(i, a, 2)?);
            let compare = Keying::of(i, &comparer)?;
            let same = read(i, &first, |i, xs| {
                read(i, &second, |i, ys| {
                    // Two collections of different lengths need no reading.
                    if let (Some(x), Some(y)) = (xs.stage.remaining(i), ys.stage.remaining(i)) {
                        if x != y {
                            return Ok(false);
                        }
                    }
                    loop {
                        match (xs.next(i)?, ys.next(i)?) {
                            (Some(x), Some(y)) if compare.equal(i, &x, &y)? => {}
                            (None, None) => return Ok(true),
                            _ => return Ok(false),
                        }
                    }
                })
            })?;
            Ok(Some(Value::I32(same as i32)))
        });
    }
}

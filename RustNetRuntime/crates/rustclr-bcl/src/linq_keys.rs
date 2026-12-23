//! The LINQ operators that work by key: `Distinct`, `Union`, `Intersect`,
//! `Except` and their `By` forms, `GroupBy`, `Join`, `GroupJoin`, `ToLookup`,
//! `ToDictionary`, `ToHashSet`, `CountBy`, `Contains` and `SequenceEqual`.
//!
//! Each takes an optional `IEqualityComparer<T>` last. Natives bind by arity,
//! where that comparer and a selector look alike, so what an argument is comes
//! from the call site's own signature: a comparer has one type argument,
//! `Func<T, TResult>` two and `Func<TKey, IEnumerable<T>, TResult>` three.

use crate::collections::{new_list, sequence_values, HASHSET_BUCKETS, HASHSET_ITEMS, HASHSET_NEXT};
use crate::equality::{Keying, Keys};
use crate::linq::{call, new_grouping};
use crate::support::*;
use rustclr_core::metadata::TypeSig;
use rustclr_core::{ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;

/// How many type arguments parameter `n` of the running native was declared
/// with.
fn declared(i: &Interpreter, n: usize) -> usize {
    let Some(m) = i.current_native_method() else { return 0 };
    match i.loader.registry.method(m).signature.params.get(n).map(|p| p.unwrap_modifiers()) {
        Some(TypeSig::GenericInst { args, .. }) => args.len(),
        _ => 0,
    }
}

/// The comparer in argument `n`, if the call has that argument.
fn keying(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Keying> {
    match a.get(n) {
        Some(_) => {
            let comparer = arg(i, a, n)?;
            Keying::of(i, &comparer)
        }
        None => Ok(Keying::Natural),
    }
}

fn items(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<Vec<Value>> {
    let source = arg(i, a, n)?;
    if source.is_null() || source.as_handle().is_some_and(|h| h.is_null()) {
        let name = if n == 0 { "source" } else { "second" };
        return Err(ExecutionError::exception(
            ClrExceptionKind::ArgumentNull,
            format!("Value cannot be null. (Parameter '{name}')"),
        ));
    }
    Ok(sequence_values(i, &source)?)
}

/// `selector(v)`, or `v` itself where there is none.
fn selected(i: &mut Interpreter, selector: &Option<Value>, v: &Value) -> ExecResult<Value> {
    match selector {
        Some(s) => call(i, s, &[v.clone()]),
        None => Ok(v.clone()),
    }
}

#[derive(Clone, Copy, PartialEq)]
enum Op {
    Distinct,
    Union,
    Intersect,
    Except,
}

/// `by` says whether the argument after the sequences selects the key.
fn set_operator(i: &mut Interpreter, a: &[Value], op: Op, by: bool) -> ExecResult<Option<Value>> {
    let sequences = if op == Op::Distinct { 1 } else { 2 };
    let first = items(i, a, 0)?;
    let second = if sequences == 2 { items(i, a, 1)? } else { Vec::new() };
    let selector = if by { Some(arg(i, a, sequences)?) } else { None };
    let mut keys = Keys::new(keying(i, a, sequences + by as usize)?);
    let mut out = Vec::new();
    if matches!(op, Op::Distinct | Op::Union) {
        for v in first.into_iter().chain(second) {
            let k = selected(i, &selector, &v)?;
            if keys.add(i, k)?.1 {
                out.push(v);
            }
        }
        return Ok(Some(new_list(i, out)));
    }
    // `ExceptBy` and `IntersectBy` take the keys themselves second.
    for v in second {
        keys.add(i, v)?;
    }
    for v in first {
        let k = selected(i, &selector, &v)?;
        // Either way a key is given once: adding it, or marking it as taken,
        // keeps a repeat out.
        let give = match op {
            Op::Except => keys.add(i, k)?.1,
            _ => keys.find(i, &k)?.is_some_and(|n| keys.take(n)),
        };
        if give {
            out.push(v);
        }
    }
    Ok(Some(new_list(i, out)))
}

/// The groups of a sequence, in the order their keys first appeared.
fn grouped(
    i: &mut Interpreter,
    values: Vec<Value>,
    key: &Value,
    element: &Option<Value>,
    compare: Keying,
) -> ExecResult<(Vec<Value>, Vec<Vec<Value>>)> {
    let mut keys = Keys::new(compare);
    let mut groups: Vec<Vec<Value>> = Vec::new();
    for v in values {
        let k = call(i, key, &[v.clone()])?;
        let (n, new) = keys.add(i, k)?;
        if new {
            groups.push(Vec::new());
        }
        let v = selected(i, element, &v)?;
        groups[n].push(v);
    }
    Ok((keys.items, groups))
}

fn group_by(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let values = items(i, a, 0)?;
    let key = arg(i, a, 1)?;
    let (mut element, mut result, mut compare) = (None, None, Keying::Natural);
    for n in 2..a.len() {
        match declared(i, n) {
            3 => result = Some(arg(i, a, n)?),
            2 => element = Some(arg(i, a, n)?),
            _ => compare = keying(i, a, n)?,
        }
    }
    let (keys, groups) = grouped(i, values, &key, &element, compare)?;
    let mut out = Vec::with_capacity(keys.len());
    for (k, members) in keys.into_iter().zip(groups) {
        out.push(match &result {
            Some(f) => {
                let members = new_list(i, members);
                call(i, f, &[k, members])?
            }
            None => new_grouping(i, k, members),
        });
    }
    Ok(Some(new_list(i, out)))
}

/// `Join` and `GroupJoin`: (outer, inner, outerKey, innerKey, result[, comparer]).
fn join(i: &mut Interpreter, a: &[Value], whole_groups: bool) -> ExecResult<Option<Value>> {
    let (outer, inner) = (items(i, a, 0)?, items(i, a, 1)?);
    let (outer_key, inner_key, result) = (arg(i, a, 2)?, arg(i, a, 3)?, arg(i, a, 4)?);
    let mut keys = Keys::new(keying(i, a, 5)?);
    let mut groups: Vec<Vec<Value>> = Vec::new();
    for v in inner {
        let k = call(i, &inner_key, &[v.clone()])?;
        // A null key joins with nothing.
        if k.is_null() {
            continue;
        }
        let (n, new) = keys.add(i, k)?;
        if new {
            groups.push(Vec::new());
        }
        groups[n].push(v);
    }
    let mut out = Vec::new();
    for o in outer {
        let k = call(i, &outer_key, &[o.clone()])?;
        let found = if k.is_null() { None } else { keys.find(i, &k)? };
        let matches = found.map(|n| groups[n].clone()).unwrap_or_default();
        if whole_groups {
            let group = new_list(i, matches);
            out.push(call(i, &result, &[o, group])?);
        } else {
            for m in matches {
                out.push(call(i, &result, &[o.clone(), m])?);
            }
        }
    }
    Ok(Some(new_list(i, out)))
}

#[derive(Clone, Copy, PartialEq)]
enum JoinKind {
    Inner,
    Left,
    Right,
    Full,
}

/// `Join`, `LeftJoin`, `RightJoin` and `FullJoin`, each with a result
/// selector or — the .NET 11 overloads — yielding `(outer, inner)` tuples:
/// (outer, inner, outerKey, innerKey[, result][, comparer]).
///
/// The order is dotnet/runtime's (`FullJoin.cs`, `LeftJoin.cs`,
/// `RightJoin.cs`): rows follow the probing side — outer, or inner for a right
/// join — each with its matches in the order they appeared, and a full join
/// then adds the unmatched inner elements group by group, groups in the order
/// their key first appeared. A null key matches nothing; only a full join
/// keeps the inner elements that have one, as unmatched rows.
fn join_rows(i: &mut Interpreter, a: &[Value], kind: JoinKind) -> ExecResult<Option<Value>> {
    for (n, name) in ["outer", "inner", "outerKeySelector", "innerKeySelector"].into_iter().enumerate() {
        if arg(i, a, n)?.is_null() {
            return Err(argument_null(name));
        }
    }
    // A result selector is a `Func<TOuter, TInner, TResult>`: three type
    // arguments, where a comparer has one.
    let (mut result, mut comparer) = (None, Value::Null);
    for n in 4..a.len() {
        if declared(i, n) == 3 {
            let r = arg(i, a, n)?;
            if r.is_null() {
                return Err(argument_null("resultSelector"));
            }
            result = Some(r);
        } else {
            comparer = arg(i, a, n)?;
        }
    }
    let outer_source = arg(i, a, 0)?;
    let outer = sequence_values(i, &outer_source)?;
    let inner_source = arg(i, a, 1)?;
    let inner = sequence_values(i, &inner_source)?;
    let (outer_key, inner_key) = (arg(i, a, 2)?, arg(i, a, 3)?);
    // `default(TOuter)` and `default(TInner)` for the side without a match:
    // `0` for an int, not null.
    let zero = |i: &Interpreter, n: usize| crate::extras::type_arg(i, n).map(|t| i.zero_of(t)).unwrap_or(Value::Null);
    let (outer_default, inner_default) = (zero(i, 0), zero(i, 1));
    let tuple_type = if result.is_none() {
        // The open `ValueTuple`2`, the type a tuple literal has (framework
        // generics are erased), so a joined pair equals `(2, 2)`.
        i.loader.registry.find_type_by_name("System.ValueTuple`2")
    } else {
        None
    };

    // A right join builds its table over the outer side and probes with inner.
    let (probe, build, probe_key, build_key) = if kind == JoinKind::Right {
        (inner, outer, inner_key, outer_key)
    } else {
        (outer, inner, outer_key, inner_key)
    };
    let mut keys = Keys::new(Keying::of(i, &comparer)?);
    let mut groups: Vec<Vec<Value>> = Vec::new();
    let mut group_of_key: Vec<usize> = Vec::new();
    let mut null_group: Option<usize> = None;
    for v in build {
        let k = call(i, &build_key, &[v.clone()])?;
        if k.is_null() {
            if kind == JoinKind::Full {
                let g = *null_group.get_or_insert_with(|| {
                    groups.push(Vec::new());
                    groups.len() - 1
                });
                groups[g].push(v);
            }
            continue;
        }
        let (n, new) = keys.add(i, k)?;
        if new {
            groups.push(Vec::new());
            group_of_key.push(groups.len() - 1);
        }
        groups[group_of_key[n]].push(v);
    }

    let emit = |i: &mut Interpreter, o: Value, n: Value| -> ExecResult<Value> {
        match &result {
            Some(f) => call(i, f, &[o, n]),
            None => Ok(Value::Struct(rustclr_core::StructRef::new(rustclr_core::StructValue {
                type_id: tuple_type.unwrap_or(i.loader.core().object),
                fields: vec![o, n],
            }))),
        }
    };
    let mut matched = vec![false; groups.len()];
    let mut out = Vec::new();
    for p in probe {
        let k = call(i, &probe_key, &[p.clone()])?;
        let found = if k.is_null() { None } else { keys.find(i, &k)?.map(|n| group_of_key[n]) };
        match found {
            Some(g) => {
                matched[g] = true;
                for m in groups[g].clone() {
                    let row = if kind == JoinKind::Right { emit(i, m, p.clone())? } else { emit(i, p.clone(), m)? };
                    out.push(row);
                }
            }
            None if kind == JoinKind::Inner => {}
            None if kind == JoinKind::Right => out.push(emit(i, outer_default.clone(), p)?),
            None => out.push(emit(i, p, inner_default.clone())?),
        }
    }
    if kind == JoinKind::Full {
        for (g, members) in groups.into_iter().enumerate() {
            if !matched[g] {
                for m in members {
                    out.push(emit(i, outer_default.clone(), m)?);
                }
            }
        }
    }
    Ok(Some(new_list(i, out)))
}

/// .NET 11's `GroupJoin(outer, inner, outerKey, innerKey[, comparer])`: one
/// `IGrouping<TOuter, TInner>` per outer element, keyed by the element, empty
/// when nothing matched (`GroupJoin.cs`).
fn group_join_groupings(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    for (n, name) in ["outer", "inner", "outerKeySelector", "innerKeySelector"].into_iter().enumerate() {
        if arg(i, a, n)?.is_null() {
            return Err(argument_null(name));
        }
    }
    let outer_source = arg(i, a, 0)?;
    let outer = sequence_values(i, &outer_source)?;
    let inner_source = arg(i, a, 1)?;
    let inner = sequence_values(i, &inner_source)?;
    let (outer_key, inner_key) = (arg(i, a, 2)?, arg(i, a, 3)?);
    let comparer = if a.len() > 4 { arg(i, a, 4)? } else { Value::Null };
    let mut keys = Keys::new(Keying::of(i, &comparer)?);
    let mut groups: Vec<Vec<Value>> = Vec::new();
    for v in inner {
        let k = call(i, &inner_key, &[v.clone()])?;
        if k.is_null() {
            continue;
        }
        let (n, new) = keys.add(i, k)?;
        if new {
            groups.push(Vec::new());
        }
        groups[n].push(v);
    }
    let mut out = Vec::new();
    for o in outer {
        let k = call(i, &outer_key, &[o.clone()])?;
        let found = if k.is_null() { None } else { keys.find(i, &k)? };
        let members = found.map(|n| groups[n].clone()).unwrap_or_default();
        out.push(new_grouping(i, o, members));
    }
    Ok(Some(new_list(i, out)))
}

fn argument_null(name: &str) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::ArgumentNull, format!("Value cannot be null. (Parameter '{name}')"))
}

/// (source, key[, element][, comparer]): which of the two a third argument is.
fn element_and_comparer(i: &mut Interpreter, a: &[Value]) -> ExecResult<(Option<Value>, Value)> {
    let (mut element, mut comparer) = (None, Value::Null);
    for n in 2..a.len() {
        if declared(i, n) == 2 {
            element = Some(arg(i, a, n)?);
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
    crate::collections::reset_dictionary(i, dict);
    crate::collections::set_comparer(i, dict, comparer)?;
    Ok(dict)
}

/// A lookup is a `Dictionary<TKey, List<TElement>>`, which answers its
/// indexer, `Count` and enumeration.
fn to_lookup(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let values = items(i, a, 0)?;
    let key = arg(i, a, 1)?;
    let (element, comparer) = element_and_comparer(i, a)?;
    let compare = Keying::of(i, &comparer)?;
    let dict = new_dictionary(i, comparer)?;
    let (keys, groups) = grouped(i, values, &key, &element, compare)?;
    for (k, members) in keys.into_iter().zip(groups) {
        let members = new_list(i, members);
        crate::collections::dictionary_set(i, dict, k, members)?;
    }
    Ok(Some(Value::Obj(dict)))
}

fn to_dictionary(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let values = items(i, a, 0)?;
    // Without selectors the source is pairs: KeyValuePair objects or tuples.
    if a.len() == 1 || declared(i, 1) == 1 {
        let comparer = if a.len() > 1 { arg(i, a, 1)? } else { Value::Null };
        let dict = new_dictionary(i, comparer)?;
        for pair in values {
            let (k, v) = match &pair {
                Value::Struct(s) => (s.fields.first().cloned(), s.fields.get(1).cloned()),
                Value::Obj(h) => (Some(crate::collections::field(i, *h, 0)), Some(crate::collections::field(i, *h, 1))),
                _ => (None, None),
            };
            crate::collections::dictionary_add(i, dict, k.unwrap_or(Value::Null), v.unwrap_or(Value::Null))?;
        }
        return Ok(Some(Value::Obj(dict)));
    }
    let key = arg(i, a, 1)?;
    let (element, comparer) = element_and_comparer(i, a)?;
    let dict = new_dictionary(i, comparer)?;
    for v in values {
        let k = call(i, &key, &[v.clone()])?;
        let v = selected(i, &element, &v)?;
        crate::collections::dictionary_add(i, dict, k, v)?;
    }
    Ok(Some(Value::Obj(dict)))
}

pub fn register(interp: &mut Interpreter) {
    const E: &str = "System.Linq.Enumerable";
    let key = |m: &str| -> &'static str { Box::leak(format!("{E}::{m}").into_boxed_str()) };
    macro_rules! set_operators {
        ($($name:literal $op:ident $by:literal),*) => {$(
            interp.register_native(key($name), |i, a| set_operator(i, a, Op::$op, $by));
        )*};
    }
    set_operators!(
        "Distinct/1" Distinct false, "Distinct/2" Distinct false,
        "DistinctBy/2" Distinct true, "DistinctBy/3" Distinct true,
        "Union/2" Union false, "Union/3" Union false, "UnionBy/3" Union true, "UnionBy/4" Union true,
        "Intersect/2" Intersect false, "Intersect/3" Intersect false,
        "IntersectBy/3" Intersect true, "IntersectBy/4" Intersect true,
        "Except/2" Except false, "Except/3" Except false, "ExceptBy/3" Except true, "ExceptBy/4" Except true
    );
    for name in ["GroupBy/2", "GroupBy/3", "GroupBy/4", "GroupBy/5"] {
        interp.register_native(key(name), group_by);
    }
    // `Join/5` is `(…, resultSelector)` or .NET 11's `(…, comparer)` yielding
    // tuples; `join_rows` tells them apart by the declared parameter.
    interp.register_native(key("Join/4"), |i, a| join_rows(i, a, JoinKind::Inner));
    interp.register_native(key("Join/5"), |i, a| join_rows(i, a, JoinKind::Inner));
    interp.register_native(key("Join/6"), |i, a| join_rows(i, a, JoinKind::Inner));
    for name in ["LeftJoin/4", "LeftJoin/5", "LeftJoin/6"] {
        interp.register_native(key(name), |i, a| join_rows(i, a, JoinKind::Left));
    }
    for name in ["RightJoin/4", "RightJoin/5", "RightJoin/6"] {
        interp.register_native(key(name), |i, a| join_rows(i, a, JoinKind::Right));
    }
    for name in ["FullJoin/4", "FullJoin/5", "FullJoin/6"] {
        interp.register_native(key(name), |i, a| join_rows(i, a, JoinKind::Full));
    }
    // `GroupJoin/5` is `(…, resultSelector)` or .NET 11's `(…, comparer)`
    // yielding groupings: a comparer is declared with one type argument.
    interp.register_native(key("GroupJoin/4"), group_join_groupings);
    interp.register_native(key("GroupJoin/5"), |i, a| {
        if declared(i, 4) == 1 {
            group_join_groupings(i, a)
        } else {
            join(i, a, true)
        }
    });
    interp.register_native(key("GroupJoin/6"), |i, a| join(i, a, true));
    for name in ["ToLookup/2", "ToLookup/3", "ToLookup/4"] {
        interp.register_native(key(name), to_lookup);
    }
    for name in ["ToDictionary/1", "ToDictionary/2", "ToDictionary/3", "ToDictionary/4"] {
        interp.register_native(key(name), to_dictionary);
    }
    for name in ["ToHashSet/1", "ToHashSet/2"] {
        interp.register_native(key(name), |i, a| {
            let values = items(i, a, 0)?;
            let comparer = if a.len() > 1 { arg(i, a, 1)? } else { Value::Null };
            let Some(t) = crate::collections::named_type(i, "HashSet`1") else { return Ok(Some(Value::Null)) };
            let set = i.alloc_object(t);
            crate::collections::reset_table(i, set, HASHSET_BUCKETS, HASHSET_NEXT, &[HASHSET_ITEMS]);
            crate::collections::set_comparer(i, set, comparer)?;
            for v in values {
                crate::collections::set_add(i, set, v)?;
            }
            Ok(Some(Value::Obj(set)))
        });
    }
    for name in ["CountBy/2", "CountBy/3"] {
        interp.register_native(key(name), |i, a| {
            let values = items(i, a, 0)?;
            let selector = arg(i, a, 1)?;
            let compare = keying(i, a, 2)?;
            let (keys, groups) = grouped(i, values, &selector, &None, compare)?;
            let pairs = keys
                .into_iter()
                .zip(groups)
                .map(|(k, g)| crate::collections::new_key_value_pair(i, k, Value::I32(g.len() as i32)))
                .collect();
            Ok(Some(new_list(i, pairs)))
        });
    }
    for name in ["Contains/2", "Contains/3"] {
        interp.register_native(key(name), |i, a| {
            let values = items(i, a, 0)?;
            let needle = arg(i, a, 1)?;
            let compare = keying(i, a, 2)?;
            for v in &values {
                if compare.equal(i, v, &needle)? {
                    return Ok(Some(Value::I32(1)));
                }
            }
            Ok(Some(Value::I32(0)))
        });
    }
    for name in ["SequenceEqual/2", "SequenceEqual/3"] {
        interp.register_native(key(name), |i, a| {
            let (xs, ys) = (items(i, a, 0)?, items(i, a, 1)?);
            let compare = keying(i, a, 2)?;
            let mut same = xs.len() == ys.len();
            for (x, y) in xs.iter().zip(&ys) {
                same = same && compare.equal(i, x, y)?;
            }
            Ok(Some(Value::I32(same as i32)))
        });
    }
}

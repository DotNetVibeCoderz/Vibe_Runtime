//! When two values are the same key.
//!
//! `Dictionary`, `HashSet`, `List.Contains` and the LINQ set operators all
//! answer the same question, and answer it as `EqualityComparer<T>.Default`
//! does on .NET: a record or any other type with its own `Equals` is asked,
//! a struct without one compares field by field, and everything else falls to
//! [`values_equal`](crate::collections::values_equal). A collection or an
//! operator given an `IEqualityComparer<T>` asks that instead.
//!
//! Hashes and equality are only used together, from here, so they agree.

use crate::collections::{find_equals, find_get_hash_code, invalid_operation, value_hash, values_equal};
use rustclr_core::metadata::TypeSig;
use rustclr_core::types::{MethodId, MethodKind, TypeId};
use rustclr_core::{ByRef, ClrBox, ClrObject, ClrString, ExecResult, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;
use alloc::collections::BTreeMap;

/// What a managed method of a value runs on: a struct is called through a
/// pointer to a copy of it.
pub(crate) fn this_for(interp: &mut Interpreter, v: &Value) -> Value {
    match v {
        Value::Struct(_) => {
            let object = interp.loader.core().object;
            let mut cell = ClrObject::new(object, 1);
            cell.fields[0] = v.clone();
            Value::Ref(ByRef::Field { object: interp.alloc_clr_object(cell), slot: 0 })
        }
        other => other.clone(),
    }
}

/// `v` as an argument for parameter 0 of `method`, boxed if that is `object`.
pub(crate) fn argument_for(interp: &mut Interpreter, method: MethodId, v: &Value) -> Value {
    let wants_object = matches!(
        interp.loader.registry.method(method).signature.params.first().map(|p| p.unwrap_modifiers()),
        Some(TypeSig::Object)
    );
    match v {
        Value::Struct(s) if wants_object => Value::Obj(interp.box_value(s.type_id, v.clone())),
        other => other.clone(),
    }
}

fn opened(interp: &Interpreter, v: &Value) -> Value {
    match v {
        Value::Obj(h) => interp.heap.with::<ClrBox, _>(*h, |b| b.value.clone()).unwrap_or_else(|| v.clone()),
        other => other.clone(),
    }
}

/// The type that may have its own `Equals`: a struct's, or that of a heap
/// object other than null and a string.
fn own_type(interp: &mut Interpreter, v: &Value) -> Option<rustclr_core::types::TypeId> {
    match v {
        Value::Struct(s) => Some(s.type_id),
        Value::Obj(h) if !h.is_null() && interp.heap.with::<ClrString, _>(*h, |_| ()).is_none() => interp.type_of(*h),
        _ => None,
    }
}

/// The `Equals` to call on a value of type `own` with `y`: its own
/// `IEquatable<T>.Equals(T)` only when `y` is of that type, else
/// `Equals(object)`. With `T` an interface or a base class (Avalonia's
/// `EqualityComparer<IBrush>`) `y` may be another implementation, which a
/// typed `Equals` must never receive.
fn typed_or_object(interp: &mut Interpreter, own: rustclr_core::types::TypeId, y: &Value) -> Option<rustclr_core::MethodId> {
    let method = find_equals(interp, own)?;
    let typed = !matches!(
        interp.loader.registry.method(method).signature.params[0].unwrap_modifiers(),
        rustclr_core::metadata::TypeSig::Object
    );
    if !typed {
        return Some(method);
    }
    let fits = match y {
        Value::Struct(s) => s.type_id == own,
        Value::Obj(h) if !h.is_null() => interp
            .type_of(*h)
            .is_some_and(|t| interp.loader.registry.base_chain(t).any(|b| b == own)),
        // null: the caller answers false before calling anything.
        _ => true,
    };
    if fits {
        Some(method)
    } else {
        crate::collections::find_object_equals(interp, own)
    }
}

/// The parts of a struct whose instances are objects here, a `KeyValuePair`
/// or a `DictionaryEntry`: those are equal when their parts are.
fn held_parts(interp: &mut Interpreter, v: &Value) -> Option<Vec<Value>> {
    let h = v.as_handle().filter(|h| !h.is_null())?;
    let own = interp.type_of(h)?;
    if !interp.loader.registry.ty(own).is_struct_held_as_object() {
        return None;
    }
    interp.heap.with::<ClrObject, _>(h, |o| o.fields.iter().take(2).cloned().collect())
}

/// Whether it is what `default` leaves in a variable.
fn is_zero(v: &Value) -> bool {
    match v {
        Value::Null => true,
        Value::Obj(h) => h.is_null(),
        Value::F(f) => f.to_bits() == 0,
        Value::Struct(s) => s.fields.iter().all(is_zero),
        other => other.as_i64() == Some(0),
    }
}

/// `x.Equals(y)` and the hash that goes with it, for two such objects: `None`
/// when `x` is none.
pub(crate) fn held_equal(interp: &mut Interpreter, x: &Value, y: &Value) -> ExecResult<Option<bool>> {
    if x.is_null() {
        // `default` against one with parts.
        return Ok(held_parts(interp, y).map(|parts| parts.iter().all(is_zero)));
    }
    let Some(a) = held_parts(interp, x) else { return Ok(None) };
    if y.is_null() {
        return Ok(Some(a.iter().all(is_zero)));
    }
    let Some(b) = held_parts(interp, y) else { return Ok(Some(false)) };
    for (p, q) in a.iter().zip(b.iter()) {
        if !equal(interp, p, q)? {
            return Ok(Some(false));
        }
    }
    Ok(Some(true))
}

pub(crate) fn held_hash(interp: &mut Interpreter, x: &Value) -> ExecResult<Option<u64>> {
    let Some(parts) = held_parts(interp, x) else { return Ok(None) };
    if parts.iter().all(is_zero) {
        return Ok(Some(value_hash(interp, &Value::Null)));
    }
    let mut all = 17u64;
    for p in &parts {
        all = all.rotate_left(5).wrapping_mul(0x100_0000_01B3) ^ hash(interp, p)?;
    }
    Ok(Some(all))
}

/// `EqualityComparer<T>.Default.Equals(x, y)`.
pub(crate) fn equal(interp: &mut Interpreter, x: &Value, y: &Value) -> ExecResult<bool> {
    if crate::collections::boxed_apart(interp, x, y) {
        return Ok(false);
    }
    let (x, y) = (opened(interp, x), opened(interp, y));
    if matches!(x, Value::Null | Value::Obj(_)) && matches!(y, Value::Null | Value::Obj(_)) && x != y {
        if let Some(answer) = held_equal(interp, &x, &y)? {
            return Ok(answer);
        }
    }
    let Some(own) = own_type(interp, &x) else { return Ok(values_equal(interp, &x, &y)) };
    if let Some(method) = typed_or_object(interp, own, &y) {
        if matches!(y, Value::Null) || y.as_handle().is_some_and(|h| h.is_null()) {
            return Ok(false);
        }
        let this = this_for(interp, &x);
        let other = argument_for(interp, method, &y);
        return Ok(interp.invoke(method, vec![this, other])?.and_then(|v| v.as_i32()).unwrap_or(0) != 0);
    }
    if let (Value::Struct(a), Value::Struct(b)) = (&x, &y) {
        if !crate::decimal::is_decimal(interp, &x) {
            // A tuple some native made may not know its type.
            if !interp.loader.registry.same_type(a.type_id, b.type_id) || a.fields.len() != b.fields.len() {
                return Ok(false);
            }
            for (p, q) in a.fields.iter().zip(b.fields.iter()) {
                if !equal(interp, p, q)? {
                    return Ok(false);
                }
            }
            return Ok(true);
        }
    }
    Ok(values_equal(interp, &x, &y))
}

/// A hash that agrees with [`equal`].
pub(crate) fn hash(interp: &mut Interpreter, x: &Value) -> ExecResult<u64> {
    let x = opened(interp, x);
    let Some(own) = own_type(interp, &x) else { return Ok(value_hash(interp, &x)) };
    if let Some(method) = find_get_hash_code(interp, own) {
        let this = this_for(interp, &x);
        let code = interp.invoke(method, vec![this])?.and_then(|v| v.as_i32()).unwrap_or(0);
        return Ok(value_hash(interp, &Value::I32(code)));
    }
    if let Some(all) = held_hash(interp, &x)? {
        return Ok(all);
    }
    if let Value::Struct(s) = &x {
        if !crate::decimal::is_decimal(interp, &x) {
            // A struct with an `Equals` but no hash of its own could call two
            // values equal that differ in a field.
            if find_equals(interp, own).is_some() {
                return Ok(0);
            }
            let mut all = 17u64;
            for f in s.fields.iter() {
                all = all.rotate_left(5).wrapping_mul(0x100_0000_01B3) ^ hash(interp, f)?;
            }
            return Ok(all);
        }
    }
    Ok(value_hash(interp, &x))
}

/// Which equality a collection or an operator was given.
pub(crate) enum Keying {
    Natural,
    /// A `StringComparer`; true when it ignores case.
    Text(bool),
    Managed { comparer: Handle, equals: ComparerMethods, hash: ComparerMethods },
}

/// The methods of a comparer that go by one name. A class with
/// `GetHashCode(T)` for `IEqualityComparer<T>` often has `GetHashCode(object)`
/// for `IEqualityComparer` as well, and one class may be the comparer of
/// several types (LiteDB's of strings and of its own values): which method is
/// meant depends on what is compared.
#[derive(Clone)]
pub(crate) struct ComparerMethods(Vec<(MethodId, Option<TypeId>)>);

impl ComparerMethods {
    pub(crate) fn of(interp: &mut Interpreter, t: TypeId, name: &str, count: usize) -> Option<ComparerMethods> {
        let registry = &interp.loader.registry;
        let fits = |m: &MethodId| {
            let info = registry.method(*m);
            let named = info.name == name || info.name.rsplit_once('.').is_some_and(|(_, n)| n == name);
            named && !info.is_static() && info.signature.params.len() == count && matches!(info.kind, MethodKind::Il(_))
        };
        let found: Vec<(TypeId, MethodId)> = registry.base_chain(t).into_iter().flat_map(|t| registry.ty(t).methods.iter().map(move |m| (t, *m))).filter(|(_, m)| fits(m)).collect();
        if found.len() < 2 {
            return found.first().map(|(_, m)| ComparerMethods(vec![(*m, None)]));
        }
        let taken = found.iter().map(|(t, m)| {
            let info = interp.loader.registry.method(*m);
            let (from, sig) = (info.assembly, info.signature.params[0].clone());
            let class = interp.loader.registry.ty(*t).generic_args.clone();
            (*m, interp.loader.reflect_type_sig_with(from, &sig, &class, &[]))
        });
        Some(ComparerMethods(taken.collect()))
    }

    /// The one for `item`s; without one, the first that does not take `object`.
    pub(crate) fn for_type(&self, interp: &mut Interpreter, item: Option<TypeId>) -> MethodId {
        let object = interp.loader.core().object;
        let place = |test: &dyn Fn(TypeId) -> bool| self.0.iter().position(|(_, t)| t.is_some_and(test));
        let exactly = item.and_then(|item| place(&|t| t == item));
        let as_base = match item {
            Some(item) => self.0.iter().position(|(_, t)| t.is_some_and(|t| t != object && interp.loader.reflect_assignable(t, item))),
            None => self.0.iter().position(|(_, t)| *t != Some(object)),
        };
        let n = exactly.or(as_base).or_else(|| self.0.iter().position(|(_, t)| *t == Some(object))).unwrap_or(0);
        self.0[n].0
    }

    /// The one for these values (two, or the same one twice).
    pub(crate) fn for_values(&self, interp: &mut Interpreter, x: &Value, y: &Value) -> MethodId {
        if self.0.len() == 1 {
            return self.0[0].0;
        }
        let x = if matches!(x, Value::Null) || x.as_handle().is_some_and(|h| h.is_null()) { y } else { x };
        let item = match x {
            Value::Obj(h) if !h.is_null() && interp.heap.with::<ClrString, _>(*h, |_| ()).is_some() => Some(interp.loader.core().string),
            // A number says how wide it is and not what it is.
            Value::I32(_) | Value::I64(_) | Value::F(_) => {
                let registry = &interp.loader.registry;
                let number = self.0.iter().find(|(_, t)| t.is_some_and(|t| registry.ty(t).kind.is_value_like()));
                return number.map_or_else(|| self.0[0].0, |(m, _)| *m);
            }
            _ => own_type(interp, x),
        };
        self.for_type(interp, item)
    }

    /// Only the one for `item`s, when they are known.
    fn only(self, interp: &mut Interpreter, item: Option<TypeId>) -> ComparerMethods {
        match item {
            Some(_) if self.0.len() > 1 => ComparerMethods(vec![(self.for_type(interp, item), None)]),
            _ => self,
        }
    }
}

impl Keying {
    /// Reads an `IEqualityComparer<T>` argument; null is the default one.
    pub(crate) fn of(interp: &mut Interpreter, comparer: &Value) -> ExecResult<Keying> {
        Keying::of_items(interp, comparer, |_| None)
    }

    /// The same where the `T` is known: one class may be a comparer of several.
    pub(crate) fn of_items(interp: &mut Interpreter, comparer: &Value, item: impl Fn(&mut Interpreter) -> Option<TypeId>) -> ExecResult<Keying> {
        let Some(h) = comparer.as_handle().filter(|h| !h.is_null()) else { return Ok(Keying::Natural) };
        if let Some(ignore) = crate::extras::string_comparer_ignores_case(interp, comparer) {
            return Ok(Keying::Text(ignore));
        }
        let Some(t) = interp.type_of(h) else { return Ok(Keying::Natural) };
        let equals = ComparerMethods::of(interp, t, "Equals", 2);
        let hash = ComparerMethods::of(interp, t, "GetHashCode", 1);
        let registry = &interp.loader.registry;
        match (equals, hash) {
            (Some(equals), Some(hash)) => {
                let item = if equals.0.len() + hash.0.len() > 2 { item(interp) } else { None };
                Ok(Keying::Managed { comparer: h, equals: equals.only(interp, item), hash: hash.only(interp, item) })
            }
            _ if registry.base_chain(t).into_iter().any(|t| registry.ty(t).name == "EqualityComparer`1") => Ok(Keying::Natural),
            _ => Err(invalid_operation("The comparer has no Equals(T, T) and GetHashCode(T).")),
        }
    }

    pub(crate) fn equal(&self, interp: &mut Interpreter, x: &Value, y: &Value) -> ExecResult<bool> {
        match self {
            Keying::Natural => equal(interp, x, y),
            Keying::Text(ignore) => Ok(crate::extras::text_equal(interp, x, y, *ignore)),
            Keying::Managed { comparer, equals, .. } => {
                let equals = equals.for_values(interp, x, y);
                let answer = interp.invoke(equals, vec![Value::Obj(*comparer), x.clone(), y.clone()])?;
                Ok(answer.and_then(|v| v.as_i32()).unwrap_or(0) != 0)
            }
        }
    }

    pub(crate) fn hash(&self, interp: &mut Interpreter, x: &Value) -> ExecResult<u64> {
        match self {
            Keying::Natural => hash(interp, x),
            Keying::Text(ignore) => Ok(crate::extras::text_hash(interp, x, *ignore) as u32 as u64),
            Keying::Managed { comparer, hash, .. } => {
                let hash = hash.for_values(interp, x, x);
                let code = interp.invoke(hash, vec![Value::Obj(*comparer), x.clone()])?.and_then(|v| v.as_i32());
                Ok(value_hash(interp, &Value::I32(code.unwrap_or(0))))
            }
        }
    }
}

/// Where the first item equal to `item` is.
pub(crate) fn position(interp: &mut Interpreter, items: &[Value], item: &Value) -> ExecResult<Option<usize>> {
    for (n, candidate) in items.iter().enumerate() {
        if equal(interp, candidate, item)? {
            return Ok(Some(n));
        }
    }
    Ok(None)
}

/// Where the last one is.
pub(crate) fn last_position(interp: &mut Interpreter, items: &[Value], item: &Value) -> ExecResult<Option<usize>> {
    for (n, candidate) in items.iter().enumerate().rev() {
        if equal(interp, candidate, item)? {
            return Ok(Some(n));
        }
    }
    Ok(None)
}

/// Distinct keys in the order they first appeared, found by hash: what the set
/// operators of LINQ work with while they run.
pub(crate) struct Keys {
    keying: Keying,
    buckets: BTreeMap<u64, Vec<usize>>,
    pub(crate) items: Vec<Value>,
}

impl Keys {
    pub(crate) fn new(keying: Keying) -> Keys {
        Keys { keying, buckets: BTreeMap::new(), items: Vec::new() }
    }

    fn find_hashed(&self, interp: &mut Interpreter, hash: u64, k: &Value) -> ExecResult<Option<usize>> {
        for n in self.buckets.get(&hash).into_iter().flatten() {
            if self.keying.equal(interp, &self.items[*n], k)? {
                return Ok(Some(*n));
            }
        }
        Ok(None)
    }

    pub(crate) fn find(&self, interp: &mut Interpreter, k: &Value) -> ExecResult<Option<usize>> {
        let hash = self.keying.hash(interp, k)?;
        self.find_hashed(interp, hash, k)
    }

    /// The place of `k`, and whether it was new.
    pub(crate) fn add(&mut self, interp: &mut Interpreter, k: Value) -> ExecResult<(usize, bool)> {
        let hash = self.keying.hash(interp, &k)?;
        if let Some(n) = self.find_hashed(interp, hash, &k)? {
            return Ok((n, false));
        }
        self.buckets.entry(hash).or_default().push(self.items.len());
        self.items.push(k);
        Ok((self.items.len() - 1, true))
    }
}

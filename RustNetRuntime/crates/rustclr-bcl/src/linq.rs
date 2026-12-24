//! `System.Linq.Enumerable`.
//!
//! The operators are ordinary static methods taking an `IEnumerable<T>` and a
//! delegate, so implementing them natively needs two things this runtime
//! already has — a way to read any sequence, and a way to call a delegate.
//!
//! # Binding
//!
//! A LINQ call site is a `MethodSpec` over a `MemberRef`, and its parameter
//! types are generic instantiations whose rendering embeds metadata tokens —
//! unstable between assemblies. So these bind on the *arity* key
//! (`Enumerable::Where/2`) rather than the typed one. Where two overloads share
//! an arity, such as `Select(source, item => …)` and
//! `Select(source, (item, index) => …)`, what the call site declares picks
//! between them ([`declared`]).
//!
//! # Evaluation is lazy
//!
//! What returns a sequence only writes down what it was asked, and the work is
//! done element by element as the result is read: see [`crate::sequence`]. What
//! returns a value reads its source to the end, or to the element that decides
//! the answer.

use crate::collections::{as_number, elements, field, field_handle, invalid_operation, new_list, set_field, with_values};
use crate::sequence::{all, is_null, lazy, read, Step};
use crate::support::*;
use rustclr_core::metadata::TypeSig;
use rustclr_core::{ClrArray, ClrDelegate, ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Primitive, TypeId, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

/// Leaks a stable key string; the native table holds it for the process life.
pub(crate) fn key(member: &str) -> &'static str {
    Box::leak(format!("System.Linq.Enumerable::{member}").into_boxed_str())
}

pub fn register(interp: &mut Interpreter) {
    register_steps(interp);
    register_aggregates(interp);
    register_extremes(interp);
    register_element_access(interp);
    register_ordering(interp);
    register_grouping(interp);
    register_conversions(interp);
    crate::linq_keys::register(interp);
    crate::sequence::register(interp);
}

// -- calling back into managed code ------------------------------------------

/// Invokes a delegate with the given arguments.
///
/// This mirrors the interpreter's own `Invoke` intrinsic: a multicast delegate
/// runs every target and yields the last result, which is what a `Func` used as
/// a selector would do on .NET.
pub(crate) fn call(interp: &mut Interpreter, delegate: &Value, args: &[Value]) -> ExecResult<Value> {
    let handle = delegate.as_handle().filter(|h| !h.is_null()).ok_or_else(|| argument_null("selector"))?;
    let (mut only, mut targets) = (None, Vec::new());
    interp
        .heap
        .with::<ClrDelegate, _>(handle, |d| match &d.targets[..] {
            [one] => only = Some(one.clone()),
            more => targets = more.to_vec(),
        })
        .ok_or_else(ExecutionError::null_reference)?;

    let mut result = Value::Null;
    for target in only.into_iter().chain(targets) {
        let mut call_args = Vec::with_capacity(args.len() + 1);
        if !target.receiver.is_null() {
            call_args.push(interp.delegate_receiver(&target));
        }
        call_args.extend_from_slice(args);
        result = interp.invoke_in_construction(target.method, call_args, target.construction)?.unwrap_or(Value::Null);
    }
    Ok(result)
}

/// How many type arguments parameter `n` of the running native was declared
/// with: a comparer has one, `Func<T, TResult>` two and
/// `Func<T, int, TResult>` three.
pub(crate) fn declared(i: &Interpreter, n: usize) -> usize {
    let Some(m) = i.current_native_method() else { return 0 };
    match i.loader.registry.method(m).signature.params.get(n).map(|p| p.unwrap_modifiers()) {
        Some(TypeSig::GenericInst { args, .. }) => args.len(),
        _ => 0,
    }
}

/// Whether parameter `n` was declared an `Index`, which is a whole number here
/// like any other: one from the end is `~n`.
fn takes_index(i: &Interpreter, n: usize) -> bool {
    let Some(m) = i.current_native_method() else { return false };
    matches!(i.loader.registry.method(m).signature.params.get(n).map(|p| p.unwrap_modifiers()), Some(TypeSig::ValueType(_)))
}

pub(crate) fn argument_null(name: &str) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::ArgumentNull, format!("Value cannot be null. (Parameter '{name}')"))
}

/// Argument `n`, which may not be null.
pub(crate) fn given(i: &mut Interpreter, a: &[Value], n: usize, name: &str) -> ExecResult<Value> {
    let v = arg(i, a, n)?;
    if is_null(&v) && !matches!(v, Value::Struct(_)) {
        return Err(argument_null(name));
    }
    Ok(v)
}

fn none(what: &str) -> ExecutionError {
    invalid_operation(&format!("Sequence contains no {what}"))
}

/// The type a method called with `T1, T2, …` gives a framework generic of those.
pub(crate) fn made_of(i: &mut Interpreter, name: &str, of: &[Option<TypeId>]) -> Option<TypeId> {
    let open = i.loader.registry.find_type_by_name(name)?;
    let of: Option<Vec<TypeId>> = of.iter().copied().collect();
    Some(match of {
        Some(of) => i.loader.construct_generic(open, &of),
        None => open,
    })
}

/// Type argument `n` of the method being run.
pub(crate) fn type_of_argument(i: &Interpreter, n: usize) -> Option<TypeId> {
    i.method_arguments().get(n).copied()
}

/// What the method being run was declared to return.
fn returned(i: &mut Interpreter) -> Option<TypeId> {
    let info = i.loader.registry.method(i.current_native_method()?);
    let (sig, assembly) = (info.signature.return_type.clone(), info.assembly);
    let of = i.method_arguments().to_vec();
    match sig.unwrap_modifiers() {
        TypeSig::MVar(n) => of.get(*n as usize).copied(),
        sig => i.loader.reflect_type_sig_with(assembly, &sig.clone(), &[], &of),
    }
}

/// The `T` of a `T?`, or the type itself, and whether it was a `T?`.
fn plain_type(i: &Interpreter, t: TypeId) -> (TypeId, bool) {
    let ty = i.loader.registry.ty(t);
    let nullable = ty.generic_definition.is_some_and(|d| i.loader.registry.ty(d).is_named("System", "Nullable`1"));
    match ty.generic_args.first() {
        Some(of) if nullable => (*of, true),
        _ => (t, false),
    }
}

/// The value of a `T?`; `None` for one without, and for null.
fn present(i: &Interpreter, v: Value) -> Option<Value> {
    if let Value::Struct(s) = &v {
        if s.fields.len() == 2 {
            let ty = i.loader.registry.ty(s.type_id);
            let open = ty.generic_definition.map_or(ty, |d| i.loader.registry.ty(d));
            if open.is_named("System", "Nullable`1") {
                return s.fields[0].is_truthy().then(|| s.fields[1].clone());
            }
        }
    }
    (!is_null(&v)).then_some(v)
}

/// `v` as the running method returns it: in a `T?` when it is declared so.
fn as_returned(i: &Interpreter, of: Option<TypeId>, v: Option<Value>) -> Value {
    match of.filter(|t| plain_type(i, *t).1) {
        Some(type_id) => {
            let has = Value::I32(v.is_some() as i32);
            let zero = i.zero_of(plain_type(i, type_id).0);
            Value::Struct(rustclr_core::StructRef::new(rustclr_core::StructValue { type_id, fields: vec![has, v.unwrap_or(zero)] }))
        }
        None => v.unwrap_or(Value::Null),
    }
}

// -- what gives a sequence ----------------------------------------------------

fn nothing(i: &mut Interpreter) -> ExecResult<Option<Value>> {
    let of = type_of_argument(i, 0);
    Ok(Some(crate::sequence::array_of(i, of, &[])))
}

/// `Where`, `Select`, `TakeWhile`, `SkipWhile`: a function of the element, or
/// of the element and its index.
fn by_element(i: &mut Interpreter, a: &[Value], name: &str, step: Step, indexed: Step) -> ExecResult<Option<Value>> {
    let (source, f) = (given(i, a, 0, "source")?, given(i, a, 1, name)?);
    let step = if declared(i, 1) == 3 { indexed } else { step };
    lazy(i, step, 0, None, &[source, f])
}

fn many(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    let f = given(i, a, 1, if a.len() > 2 { "collectionSelector" } else { "selector" })?;
    let result = if a.len() > 2 { given(i, a, 2, "resultSelector")? } else { Value::Null };
    let step = if declared(i, 1) == 3 { Step::ManyIndexed } else { Step::Many };
    lazy(i, step, 0, None, &[source, f, result])
}

fn take(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    let Value::Struct(range) = arg(i, a, 1)? else {
        let n = arg_i32(i, a, 1)?;
        return if n <= 0 { nothing(i) } else { lazy(i, Step::Take, n as i64, None, &[source]) };
    };
    let bound = |n: usize| range.fields.get(n).and_then(Value::as_i32).unwrap_or(0);
    let (start, end) = (bound(0), bound(1));
    if start >= 0 && end >= 0 {
        if end <= start {
            return nothing(i);
        }
        let rest = lazy(i, Step::Skip, start as i64, None, &[source])?.unwrap_or(Value::Null);
        return lazy(i, Step::Take, (end - start) as i64, None, &[rest]);
    }
    if start >= 0 && !end == 0 {
        return lazy(i, Step::Skip, start as i64, None, &[source]);
    }
    if start >= 0 {
        let rest = lazy(i, Step::Skip, start as i64, None, &[source])?.unwrap_or(Value::Null);
        return lazy(i, Step::SkipLast, !end as i64, None, &[rest]);
    }
    lazy(i, Step::TakeRange, 0, None, &[source, Value::I32(start), Value::I32(end)])
}

fn zip(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (x, y) = (given(i, a, 0, "first")?, given(i, a, 1, "second")?);
    let third = a.len() > 2 && declared(i, 2) == 1;
    let result = if a.len() > 2 { given(i, a, 2, if third { "third" } else { "resultSelector" })? } else { Value::Null };
    if a.len() > 2 && !third {
        return lazy(i, Step::Zip, 0, None, &[x, y, result]);
    }
    let types: Vec<_> = (0..a.len()).map(|n| type_of_argument(i, n)).collect();
    let of = made_of(i, if third { "System.ValueTuple`3" } else { "System.ValueTuple`2" }, &types);
    lazy(i, Step::Zip, 0, of, &[x, y, Value::Null, result])
}

/// `count` elements from `start`, or as many copies of it.
fn generator(i: &mut Interpreter, a: &[Value], step: Step) -> ExecResult<Option<Value>> {
    let (start, count) = (arg(i, a, 0)?, arg_i32(i, a, 1)?);
    if count < 0 || step == Step::Range && start.as_i64().unwrap_or(0) + count as i64 - 1 > i32::MAX as i64 {
        return Err(out_of_range("count"));
    }
    if count == 0 {
        return nothing_of(i, step);
    }
    lazy(i, step, count as i64, None, &[start])
}

fn nothing_of(i: &mut Interpreter, step: Step) -> ExecResult<Option<Value>> {
    if step == Step::Range {
        let int = i.loader.primitive_type(Primitive::Int32);
        return Ok(Some(crate::sequence::array_of(i, Some(int), &[])));
    }
    nothing(i)
}

fn register_steps(interp: &mut Interpreter) {
    interp.register_native(key("Where/2"), |i, a| by_element(i, a, "predicate", Step::Where, Step::WhereIndexed));
    interp.register_native(key("Select/2"), |i, a| by_element(i, a, "selector", Step::Select, Step::SelectIndexed));
    interp.register_native(key("TakeWhile/2"), |i, a| by_element(i, a, "predicate", Step::TakeWhile, Step::TakeWhileIndexed));
    interp.register_native(key("SkipWhile/2"), |i, a| by_element(i, a, "predicate", Step::SkipWhile, Step::SkipWhileIndexed));
    interp.register_native(key("SelectMany/2"), many);
    interp.register_native(key("SelectMany/3"), many);
    interp.register_native(key("Take/2"), take);
    interp.register_native(key("Skip/2"), |i, a| {
        let (source, n) = (given(i, a, 0, "source")?, arg_i32(i, a, 1)?);
        lazy(i, Step::Skip, n.max(0) as i64, None, &[source])
    });
    interp.register_native(key("TakeLast/2"), |i, a| {
        let (source, n) = (given(i, a, 0, "source")?, arg_i32(i, a, 1)?);
        if n <= 0 { nothing(i) } else { lazy(i, Step::TakeLast, n as i64, None, &[source]) }
    });
    interp.register_native(key("SkipLast/2"), |i, a| {
        let (source, n) = (given(i, a, 0, "source")?, arg_i32(i, a, 1)?);
        lazy(i, if n <= 0 { Step::Skip } else { Step::SkipLast }, n.max(0) as i64, None, &[source])
    });
    interp.register_native(key("Reverse/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        lazy(i, Step::Reverse, 0, None, &[source])
    });
    interp.register_native(key("Shuffle/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        lazy(i, Step::Shuffle, 0, None, &[source])
    });
    interp.register_native(key("Concat/2"), |i, a| {
        let (x, y) = (given(i, a, 0, "first")?, given(i, a, 1, "second")?);
        lazy(i, Step::Concat, 0, None, &[x, y])
    });
    interp.register_native(key("Append/2"), |i, a| {
        let (source, item) = (given(i, a, 0, "source")?, arg(i, a, 1)?);
        lazy(i, Step::Append, 0, None, &[source, item])
    });
    interp.register_native(key("Prepend/2"), |i, a| {
        let (source, item) = (given(i, a, 0, "source")?, arg(i, a, 1)?);
        lazy(i, Step::Prepend, 0, None, &[source, item])
    });
    interp.register_native(key("Zip/2"), zip);
    interp.register_native(key("Zip/3"), zip);
    interp.register_native(key("DefaultIfEmpty/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        let item = crate::extras::default_of_arg(i, 0);
        lazy(i, Step::DefaultIfEmpty, 0, None, &[source, item])
    });
    interp.register_native(key("DefaultIfEmpty/2"), |i, a| {
        let (source, item) = (given(i, a, 0, "source")?, arg(i, a, 1)?);
        lazy(i, Step::DefaultIfEmpty, 0, None, &[source, item])
    });
    interp.register_native(key("Chunk/2"), |i, a| {
        let (source, size) = (given(i, a, 0, "source")?, arg_i32(i, a, 1)?);
        if size < 1 {
            return Err(out_of_range("size"));
        }
        let of = type_of_argument(i, 0);
        lazy(i, Step::Chunk, size as i64, of, &[source])
    });
    interp.register_native(key("Index/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        let types = [Some(i.loader.primitive_type(Primitive::Int32)), type_of_argument(i, 0)];
        let of = made_of(i, "System.ValueTuple`2", &types);
        lazy(i, Step::Index, 0, of, &[source])
    });
    // `Cast` passes everything through that is a T, and `OfType` drops the rest.
    interp.register_native(key("Cast/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        let to = type_of_argument(i, 0);
        lazy(i, Step::Cast, 0, to, &[source])
    });
    interp.register_native(key("OfType/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        let to = type_of_argument(i, 0);
        lazy(i, Step::OfType, 0, to, &[source])
    });
    interp.register_native(key("Range/2"), |i, a| generator(i, a, Step::Range));
    interp.register_native(key("Repeat/2"), |i, a| generator(i, a, Step::Repeat));
    interp.register_native(key("Empty/0"), |i, _| nothing(i));
    // `Sequence(start, endInclusive, step)`, `InfiniteSequence(start, step)`.
    interp.register_native(key("Sequence/3"), |i, a| {
        let (start, last, by) = (arg(i, a, 0)?, arg(i, a, 1)?, arg(i, a, 2)?);
        let (from, to, step) = (as_number(&start).unwrap_or(0.0), as_number(&last).unwrap_or(0.0), as_number(&by).unwrap_or(0.0));
        if step == 0.0 && from != to || step > 0.0 && to < from || step < 0.0 && to > from {
            return Err(out_of_range(if step == 0.0 { "step" } else { "endInclusive" }));
        }
        lazy(i, Step::Steps, 0, None, &[start, by, last])
    });
    interp.register_native(key("InfiniteSequence/2"), |i, a| {
        let (start, by) = (arg(i, a, 0)?, arg(i, a, 1)?);
        lazy(i, Step::Steps, 0, None, &[start, by])
    });
}

// -- aggregation -------------------------------------------------------------

/// Counts the elements `f` accepts.
fn counted(i: &mut Interpreter, a: &[Value]) -> ExecResult<i64> {
    let source = given(i, a, 0, "source")?;
    let f = if a.len() > 1 { Some(given(i, a, 1, "predicate")?) } else { None };
    let source = if f.is_none() { unsorted(i, source) } else { source };
    if f.is_none() {
        if let Some(n) = collected(i, &source) {
            return Ok(n as i64);
        }
    }
    read(i, &source, |i, items| {
        items.hold(&Value::Null);
        let mut n = 0;
        while let Some(v) = items.next(i)? {
            let counts = match &f {
                Some(f) => call(i, f, &[v])?.is_truthy(),
                None => true,
            };
            n += counts as i64;
        }
        Ok(n)
    })
}

/// What a sorted sequence sorts: there are as many of them in any order.
fn unsorted(i: &mut Interpreter, mut source: Value) -> Value {
    while let Some(h) = source.as_handle().filter(|h| !h.is_null()) {
        if !i.type_of(h).is_some_and(|t| i.loader.registry.ty(t).name == "OrderedEnumerable`1") {
            break;
        }
        source = field(i, h, ORDERED_SOURCE);
    }
    source
}

/// How many elements a collection says it has.
fn collected(i: &mut Interpreter, source: &Value) -> Option<usize> {
    let h = source.as_handle().filter(|h| !h.is_null())?;
    if i.type_of(h).is_some_and(|t| i.loader.registry.ty(t).name == "Enumerable+Sequence`1") {
        return None;
    }
    crate::sequence::Stage::over(i, source).ok()?.remaining(i)
}

fn narrow(n: i64) -> ExecResult<Option<Value>> {
    match i32::try_from(n) {
        Ok(n) => Ok(Some(Value::I32(n))),
        Err(_) => Err(overflow()),
    }
}

fn overflow() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::Overflow, "Arithmetic operation resulted in an overflow.")
}

/// The numbers a `Sum` or an `Average` is of: the elements, or what the
/// selector makes of them. Those without a value do not count.
fn numbers(i: &mut Interpreter, a: &[Value], mut f: impl FnMut(&mut Interpreter, Value) -> ExecResult<()>) -> ExecResult<()> {
    let source = given(i, a, 0, "source")?;
    let selector = if a.len() > 1 { Some(given(i, a, 1, "selector")?) } else { None };
    read(i, &source, |i, items| {
        items.hold(&Value::Null);
        while let Some(v) = items.next(i)? {
            let v = match &selector {
                Some(s) => call(i, s, &[v])?,
                None => v,
            };
            if let Some(v) = present(i, v) {
                f(i, v)?;
            }
        }
        Ok(())
    })
}

/// A total in the type the elements have: `new[] { 1, 2 }.Sum()` is `3`, not
/// `3.0`, and money does not pass through `double`.
enum Total {
    Whole(i64),
    Real(f64),
    Money(crate::decimal::Dec),
}

impl Total {
    fn zero(i: &Interpreter, of: TypeId) -> Total {
        let ty = i.loader.registry.ty(of);
        match ty.primitive {
            Some(Primitive::Single | Primitive::Double) => Total::Real(0.0),
            _ if ty.is_named("System", "Decimal") => Total::Money(crate::decimal::Dec::ZERO),
            _ => Total::Whole(0),
        }
    }

    fn add(&mut self, i: &mut Interpreter, v: &Value) -> ExecResult<()> {
        match self {
            Total::Whole(n) => *n = n.checked_add(v.as_i64().unwrap_or(0)).ok_or_else(overflow)?,
            Total::Real(n) => *n += as_number(v).unwrap_or(0.0),
            Total::Money(n) => {
                let v = crate::decimal::to_dec(i, v)?;
                *n = n.add(&v).map_err(|_| ExecutionError::exception(ClrExceptionKind::Overflow, "Value was either too large or too small for a Decimal."))?;
            }
        }
        Ok(())
    }
}

fn sum(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let whole = returned(i);
    let of = whole.map(|t| plain_type(i, t).0).unwrap_or(i.loader.core().object);
    let primitive = i.loader.registry.ty(of).primitive;
    let mut total = Total::zero(i, of);
    numbers(i, a, |i, v| {
        total.add(i, &v)?;
        // Checked at every step, as the additions of .NET are.
        match total {
            Total::Whole(n) if primitive == Some(Primitive::Int32) && i32::try_from(n).is_err() => Err(overflow()),
            _ => Ok(()),
        }
    })?;
    let v = match total {
        Total::Whole(n) if primitive == Some(Primitive::Int32) => Value::I32(n as i32),
        Total::Whole(n) => Value::I64(n),
        Total::Real(n) if primitive == Some(Primitive::Single) => Value::F(n as f32 as f64),
        Total::Real(n) => Value::F(n),
        Total::Money(n) => crate::decimal::encode(i, n),
    };
    // The sum of nothing is zero, for a `T?` as well.
    Ok(Some(as_returned(i, whole, Some(v))))
}

fn average(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let whole = returned(i);
    let (of, nullable) = whole.map(|t| plain_type(i, t)).unwrap_or((i.loader.core().object, false));
    let single = i.loader.registry.ty(of).primitive == Some(Primitive::Single);
    let money = i.loader.registry.ty(of).is_named("System", "Decimal");
    // Whole numbers are summed as such, whatever the average is.
    let mut total: Option<Total> = None;
    let mut n = 0i64;
    numbers(i, a, |i, v| {
        n += 1;
        total
            .get_or_insert_with(|| match v {
                _ if money => Total::Money(crate::decimal::Dec::ZERO),
                Value::F(_) => Total::Real(0.0),
                _ => Total::Whole(0),
            })
            .add(i, &v)
    })?;
    let v = match total {
        None if nullable => return Ok(Some(as_returned(i, whole, None))),
        None => return Err(none("elements")),
        Some(Total::Whole(sum)) => Value::F(sum as f64 / n as f64),
        Some(Total::Real(sum)) if single => Value::F((sum / n as f64) as f32 as f64),
        Some(Total::Real(sum)) => Value::F(sum / n as f64),
        Some(Total::Money(sum)) => {
            let mean = sum.div(&crate::decimal::Dec::from_i64(n)).unwrap_or(sum);
            crate::decimal::encode(i, mean)
        }
    };
    Ok(Some(as_returned(i, whole, Some(v))))
}

/// `Any` and `All`: whether `f` answers `wanted` for some element.
fn finds(i: &mut Interpreter, a: &[Value], wanted: bool) -> ExecResult<bool> {
    let (source, f) = (given(i, a, 0, "source")?, given(i, a, 1, "predicate")?);
    read(i, &source, |i, items| {
        items.hold(&Value::Null);
        while let Some(v) = items.next(i)? {
            if call(i, &f, &[v])?.is_truthy() == wanted {
                return Ok(true);
            }
        }
        Ok(false)
    })
}

/// `Aggregate`, from a seed or from the first element.
fn aggregate(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    let f = given(i, a, if a.len() > 2 { 2 } else { 1 }, "func")?;
    let seed = if a.len() > 2 { Some(arg(i, a, 1)?) } else { None };
    let result = if a.len() > 3 { Some(given(i, a, 3, "resultSelector")?) } else { None };
    let total = read(i, &source, |i, items| {
        let mut total = match seed {
            Some(seed) => seed,
            None => items.next(i)?.ok_or_else(|| none("elements"))?,
        };
        items.hold(&total);
        while let Some(v) = items.next(i)? {
            total = call(i, &f, &[total, v])?;
            items.hold(&total);
        }
        Ok(total)
    })?;
    match result {
        Some(f) => call(i, &f, &[total]).map(Some),
        None => Ok(Some(total)),
    }
}

fn register_aggregates(interp: &mut Interpreter) {
    for name in ["Count/1", "Count/2"] {
        interp.register_native(key(name), |i, a| narrow(counted(i, a)?));
    }
    for name in ["LongCount/1", "LongCount/2"] {
        interp.register_native(key(name), |i, a| Ok(Some(Value::I64(counted(i, a)?))));
    }
    interp.register_native(key("TryGetNonEnumeratedCount/2"), |i, a| {
        let source = given(i, a, 0, "source")?;
        let n = crate::sequence::Stage::over(i, &source)?.remaining(i);
        if let Some(Value::Ref(slot)) = a.get(1) {
            i.store_indirect_public(slot.clone(), Value::I32(n.unwrap_or(0) as i32))?;
        }
        Ok(Some(Value::I32(n.is_some() as i32)))
    });
    interp.register_native(key("Any/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        let source = unsorted(i, source);
        let some = read(i, &source, |i, items| match items.stage.remaining(i) {
            Some(n) => Ok(n > 0),
            None => Ok(items.next(i)?.is_some()),
        })?;
        Ok(Some(Value::I32(some as i32)))
    });
    interp.register_native(key("Any/2"), |i, a| Ok(Some(Value::I32(finds(i, a, true)? as i32))));
    interp.register_native(key("All/2"), |i, a| Ok(Some(Value::I32(!finds(i, a, false)? as i32))));
    for name in ["Sum/1", "Sum/2"] {
        interp.register_native(key(name), sum);
    }
    for name in ["Average/1", "Average/2"] {
        interp.register_native(key(name), average);
    }
    for name in ["Aggregate/2", "Aggregate/3", "Aggregate/4"] {
        interp.register_native(key(name), aggregate);
    }
}

// -- the least and the greatest -----------------------------------------------

/// `Min`, `Max`, `MinBy` and `MaxBy`: (source[, selector][, comparer]). The
/// first of those that compare equal, or null when there are none and the type
/// has a null.
fn extreme(i: &mut Interpreter, a: &[Value], smallest: bool, by: bool) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    let (mut selector, mut comparer) = (None, Value::Null);
    for n in 1..a.len() {
        if declared(i, n) == 1 {
            comparer = arg(i, a, n)?;
        } else {
            selector = Some(given(i, a, n, if by { "keySelector" } else { "selector" })?);
        }
    }
    let mut compare = crate::collections::comparison_from(i, comparer)?;
    let best = read(i, &source, |i, items| {
        // The best element so far and what it is compared by.
        let mut best: Option<(Value, Option<Value>)> = None;
        while let Some(v) = items.next(i)? {
            let k = match &selector {
                Some(f) => call(i, f, &[v.clone()])?,
                None => v.clone(),
            };
            let k = present(i, k);
            let better = match (&best, &k) {
                (None, _) => true,
                (_, None) => false,
                (Some((_, None)), Some(_)) => true,
                (Some((_, Some(old))), Some(new)) => {
                    let order = compare(i, new, old)?;
                    if smallest { order.is_lt() } else { order.is_gt() }
                }
            };
            if better {
                best = Some((if by { v } else { k.clone().unwrap_or(Value::Null) }, k));
            }
        }
        Ok(best)
    })?;
    let of = returned(i);
    match best {
        Some((v, k)) if !by => Ok(Some(as_returned(i, of, k.map(|_| v)))),
        Some((v, _)) => Ok(Some(v)),
        None => {
            let has_null = of.is_none_or(|t| plain_type(i, t).1 || !i.loader.registry.ty(t).kind.is_value_like());
            if has_null { Ok(Some(as_returned(i, of, None))) } else { Err(none("elements")) }
        }
    }
}

fn register_extremes(interp: &mut Interpreter) {
    for name in ["Min/1", "Min/2"] {
        interp.register_native(key(name), |i, a| extreme(i, a, true, false));
    }
    for name in ["Max/1", "Max/2"] {
        interp.register_native(key(name), |i, a| extreme(i, a, false, false));
    }
    for name in ["MinBy/2", "MinBy/3"] {
        interp.register_native(key(name), |i, a| extreme(i, a, true, true));
    }
    for name in ["MaxBy/2", "MaxBy/3"] {
        interp.register_native(key(name), |i, a| extreme(i, a, false, true));
    }
}

// -- element access ----------------------------------------------------------

#[derive(Clone, Copy, PartialEq)]
enum Which {
    First,
    Last,
    Single,
}

/// `First`, `Last`, `Single` and their `OrDefault` forms:
/// (source[, predicate][, default]).
fn pick(i: &mut Interpreter, a: &[Value], which: Which, or_default: bool) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    let predicate = if a.len() > 1 && declared(i, 1) == 2 { Some(given(i, a, 1, "predicate")?) } else { None };
    let rest = 1 + predicate.is_some() as usize;
    let default = if a.len() > rest { Some(arg(i, a, rest)?) } else { None };
    // .NET sorts for `First(predicate)`, and not for the other three.
    let sorted = source.as_handle().filter(|h| (which == Which::Last || which == Which::First && predicate.is_none()) && is_ordered(i, *h));
    let found = if let Some(h) = sorted { end_of(i, h, predicate.as_ref(), which == Which::Last)? } else { read(i, &source, |i, items| {
        // The last of a list is found without making the ones before it.
        if which == Which::Last && predicate.is_none() && items.stage.passes() {
            if let Some(n) = items.stage.remaining(i).filter(|n| *n > 1) {
                items.stage.skip(n as i64 - 1);
            }
        }
        let mut found = None;
        while let Some(v) = items.next(i)? {
            if let Some(f) = &predicate {
                if !call(i, f, &[v.clone()])?.is_truthy() {
                    continue;
                }
            }
            if which == Which::Single && found.is_some() {
                let what = if predicate.is_some() { "matching element" } else { "element" };
                return Err(invalid_operation(&format!("Sequence contains more than one {what}")));
            }
            items.hold(&v);
            found = Some(v);
            if which == Which::First {
                break;
            }
        }
        Ok(found)
    })? };
    match found {
        Some(v) => Ok(Some(v)),
        None if or_default => Ok(Some(match default {
            Some(v) => v,
            None => crate::extras::default_of_arg(i, 0),
        })),
        None => Err(none(if predicate.is_some() { "matching element" } else { "elements" })),
    }
}

/// `ElementAt(int)` and `ElementAt(Index)`.
fn at(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    let n = arg_i32(i, a, 1)?;
    if n < 0 {
        if !takes_index(i, 1) {
            return Ok(None);
        }
        // From the end.
        let items = all(i, &source)?;
        return Ok(items.len().checked_sub(!n as usize).and_then(|n| items.get(n).cloned()));
    }
    read(i, &source, |i, items| {
        items.hold(&Value::Null);
        if items.stage.remaining(i).is_some_and(|left| left <= n as usize) {
            return Ok(None);
        }
        items.stage.skip(n as i64);
        items.next(i)
    })
}

fn register_element_access(interp: &mut Interpreter) {
    for name in ["First/1", "First/2"] {
        interp.register_native(key(name), |i, a| pick(i, a, Which::First, false));
    }
    for name in ["Last/1", "Last/2"] {
        interp.register_native(key(name), |i, a| pick(i, a, Which::Last, false));
    }
    for name in ["Single/1", "Single/2"] {
        interp.register_native(key(name), |i, a| pick(i, a, Which::Single, false));
    }
    for name in ["FirstOrDefault/1", "FirstOrDefault/2", "FirstOrDefault/3"] {
        interp.register_native(key(name), |i, a| pick(i, a, Which::First, true));
    }
    for name in ["LastOrDefault/1", "LastOrDefault/2", "LastOrDefault/3"] {
        interp.register_native(key(name), |i, a| pick(i, a, Which::Last, true));
    }
    for name in ["SingleOrDefault/1", "SingleOrDefault/2", "SingleOrDefault/3"] {
        interp.register_native(key(name), |i, a| pick(i, a, Which::Single, true));
    }
    interp.register_native(key("ElementAt/2"), |i, a| at(i, a)?.map(Some).ok_or_else(|| out_of_range("index")));
    interp.register_native(key("ElementAtOrDefault/2"), |i, a| match at(i, a)? {
        Some(v) => Ok(Some(v)),
        None => Ok(Some(crate::extras::default_of_arg(i, 0))),
    });
}

// -- ordering ----------------------------------------------------------------

const ORDERED_SOURCE: usize = 0;
/// For every level its selector, whether it is descending, and its comparer.
const ORDERED_LEVELS: usize = 1;
const LEVEL: usize = 3;

fn register_ordering(interp: &mut Interpreter) {
    for name in ["OrderBy/2", "OrderBy/3"] {
        interp.register_native(key(name), |i, a| order_by(i, a, false, false));
    }
    for name in ["OrderByDescending/2", "OrderByDescending/3"] {
        interp.register_native(key(name), |i, a| order_by(i, a, true, false));
    }
    for name in ["ThenBy/2", "ThenBy/3"] {
        interp.register_native(key(name), |i, a| order_by(i, a, false, true));
    }
    for name in ["ThenByDescending/2", "ThenByDescending/3"] {
        interp.register_native(key(name), |i, a| order_by(i, a, true, true));
    }
    // An element is its own key: (source[, comparer]).
    for name in ["Order/1", "Order/2"] {
        interp.register_native(key(name), |i, a| order(i, a, false));
    }
    for name in ["OrderDescending/1", "OrderDescending/2"] {
        interp.register_native(key(name), |i, a| order(i, a, true));
    }
}

fn order(i: &mut Interpreter, a: &[Value], descending: bool) -> ExecResult<Option<Value>> {
    let source = given(i, a, 0, "source")?;
    let comparer = if a.len() > 1 { arg(i, a, 1)? } else { Value::Null };
    ordered(i, source, Vec::new(), [Value::Null, Value::I32(descending as i32), comparer])
}

/// Builds or extends an ordering: (source, selector[, comparer]).
///
/// `ThenBy` must *refine* the previous ordering, not replace it, so what each
/// level sorts by is kept and all of them are applied when the result is read.
fn order_by(i: &mut Interpreter, a: &[Value], descending: bool, is_secondary: bool) -> ExecResult<Option<Value>> {
    let (source, selector) = (given(i, a, 0, "source")?, given(i, a, 1, "keySelector")?);
    let comparer = if a.len() > 2 { arg(i, a, 2)? } else { Value::Null };
    let level = [selector, Value::I32(descending as i32), comparer];
    let before = source.as_handle().filter(|h| is_secondary && is_ordered(i, *h));
    match before {
        Some(h) => {
            let levels = elements(i, field_handle(i, h, ORDERED_LEVELS));
            let source = field(i, h, ORDERED_SOURCE);
            ordered(i, source, levels, level)
        }
        None => ordered(i, source, Vec::new(), level),
    }
}

fn ordered(i: &mut Interpreter, source: Value, mut levels: Vec<Value>, level: [Value; LEVEL]) -> ExecResult<Option<Value>> {
    let Some(type_id) = i.loader.registry.find_type_by_name("System.Linq.OrderedEnumerable`1") else {
        return Err(ExecutionError::Unsupported("System.Linq is not loaded".into()));
    };
    levels.extend(level);
    let made = i.alloc_object(type_id);
    let array = i.alloc_value_array(0);
    with_values(i, array, |v| *v = levels);
    set_field(i, made, ORDERED_SOURCE, source);
    set_field(i, made, ORDERED_LEVELS, Value::Obj(array));
    Ok(Some(Value::Obj(made)))
}

fn is_ordered(i: &mut Interpreter, h: Handle) -> bool {
    i.type_of(h).is_some_and(|t| i.loader.registry.ty(t).name == "OrderedEnumerable`1")
}

/// The first or the last of an ordering, which takes one pass and no sort. A
/// level's key is worked out only where the ones before it are equal.
fn end_of(i: &mut Interpreter, handle: Handle, predicate: Option<&Value>, last: bool) -> ExecResult<Option<Value>> {
    fn key(i: &mut Interpreter, selector: &Value, item: &Value) -> ExecResult<Value> {
        if is_null(selector) { Ok(item.clone()) } else { call(i, selector, &[item.clone()]) }
    }
    let source = field(i, handle, ORDERED_SOURCE);
    let mut levels = Vec::new();
    for level in elements(i, field_handle(i, handle, ORDERED_LEVELS)).chunks(LEVEL) {
        levels.push((level[0].clone(), level[1].is_truthy(), crate::collections::comparison_from(i, level[2].clone())?, Value::Null));
    }
    read(i, &source, |i, items| {
        let mut best: Option<Value> = None;
        while let Some(item) = items.next(i)? {
            if let Some(f) = predicate {
                if !call(i, f, &[item.clone()])?.is_truthy() {
                    continue;
                }
            }
            // The level that tells this one from the best, and its key.
            let mut from = if best.is_none() { Some((0, None)) } else { None };
            let mut wins = best.is_none() || last;
            if best.is_some() {
                for (n, (selector, descending, compare, known)) in levels.iter_mut().enumerate() {
                    let new = key(i, selector, &item)?;
                    let order = if *descending { compare(i, known, &new)? } else { compare(i, &new, known)? };
                    if order.is_ne() {
                        wins = order.is_gt() == last;
                        from = wins.then_some((n, Some(new)));
                        break;
                    }
                }
            }
            if let Some((n, mut new)) = from {
                for (selector, _, _, known) in &mut levels[n..] {
                    *known = match new.take() {
                        Some(new) => new,
                        None => key(i, selector, &item)?,
                    };
                }
            }
            if wins {
                best = Some(item);
            }
        }
        Ok(best)
    })
}

/// Reads the source, works out every key and applies the levels, most
/// significant first.
///
/// The sort is stable, so elements equal on every level keep their original
/// order — which is what LINQ guarantees.
pub(crate) fn ordered_values(i: &mut Interpreter, handle: Handle) -> ExecResult<Vec<Value>> {
    let source = field(i, handle, ORDERED_SOURCE);
    let items = all(i, &source)?;
    let mut levels = Vec::new();
    for level in elements(i, field_handle(i, handle, ORDERED_LEVELS)).chunks(LEVEL) {
        let mut keys = Vec::with_capacity(items.len());
        for item in &items {
            keys.push(if is_null(&level[0]) { item.clone() } else { call(i, &level[0], &[item.clone()])? });
        }
        levels.push((keys, level[1].is_truthy(), crate::collections::comparison_from(i, level[2].clone())?));
    }
    let places: Vec<Value> = (0..items.len()).map(|n| Value::I32(n as i32)).collect();
    let sorted = crate::collections::merge_sort_by(i, places, &mut |i, a, b| {
        let (a, b) = (a.as_i32().unwrap_or(0) as usize, b.as_i32().unwrap_or(0) as usize);
        for (keys, descending, compare) in levels.iter_mut() {
            let result = compare(i, &keys[a], &keys[b])?;
            if result.is_ne() {
                return Ok(if *descending { result.reverse() } else { result });
            }
        }
        Ok(core::cmp::Ordering::Equal)
    });
    let sorted = sorted.map_err(|e| crate::sequence::incomparable(i, e))?;
    Ok(sorted.into_iter().filter_map(|n| items.get(n.as_i32()? as usize).cloned()).collect())
}

// -- grouping ----------------------------------------------------------------

fn register_grouping(interp: &mut Interpreter) {
    interp.register_native("System.Linq.Grouping`2::get_Key()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(field(i, this, 0)))
    });
    interp.register_native("System.Linq.Grouping`2::get_Count()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let items = field_handle(i, this, 1);
        let count = i.heap.with::<ClrArray, _>(items, |x| x.len()).unwrap_or(0);
        Ok(Some(Value::I32(count as i32)))
    });
    interp.register_native("System.Linq.Grouping`2::GetEnumerator()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let items = field_handle(i, this, 1);
        Ok(Some(crate::collections::new_enumerator(i, "List`1+Enumerator", items)))
    });
}

/// A group, `of` the type `GroupBy<…>` said its groups have.
pub(crate) fn new_grouping(interp: &mut Interpreter, k: Value, members: Vec<Value>, of: Option<TypeId>) -> Value {
    let Some(type_id) = interp.loader.registry.find_type_by_name("System.Linq.Grouping`2") else {
        return Value::Null;
    };
    let handle = interp.alloc_object(type_id);
    let array = interp.alloc_value_array(0);
    with_values(interp, array, |v| *v = members);
    set_field(interp, handle, 0, k);
    set_field(interp, handle, 1, Value::Obj(array));
    if let Some(of) = of.filter(|t| *t != type_id) {
        interp.show_as(handle, of);
    }
    Value::Obj(handle)
}

// -- materialisation ---------------------------------------------------------

fn register_conversions(interp: &mut Interpreter) {
    // `AsEnumerable` only changes the static type: the source is the result.
    interp.register_native(key("AsEnumerable/1"), |i, a| Ok(Some(arg(i, a, 0)?)));

    interp.register_native(key("ToList/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        let items = all(i, &source)?;
        Ok(Some(new_list(i, items)))
    });

    interp.register_native(key("ToArray/1"), |i, a| {
        let source = given(i, a, 0, "source")?;
        let items = all(i, &source)?;
        let of = type_of_argument(i, 0);
        Ok(Some(crate::sequence::array_of(i, of, &items)))
    });
}

//! Lazy sequences: what `Where`, `Select` and the other operators of LINQ
//! return, and how anything here reads a sequence one element at a time.
//!
//! An operator writes down what it was asked ([`Step`] and its arguments, in a
//! `System.Linq.Enumerable+Sequence<T>`) and does nothing else. Reading that
//! builds a [`Stage`] for every step, each pulling from the one before, so a
//! predicate runs when its element is asked for, and nothing runs that nobody
//! asks for. `foreach` keeps the stages in a `Walk<T>` between two calls of
//! `MoveNext`; an operator that reads a sequence to its end, `Sum` say, keeps
//! them in Rust ([`read`]).
//!
//! # Rooting
//!
//! A stage names what it needs on the heap by handle and keeps nothing there
//! that only it knows of: what grows (the set of `Distinct`, the table of
//! `Join`) is a collection of the program's kind. So the few handles a stage
//! has are all a collection must be told of while it runs.

use crate::collections::{
    dict_get, element_at, element_count, elements, field, field_handle, find_member, invalid_operation, modified, named_type,
    new_key_value_pair, new_list, pair_at, push_value, set_add, set_field, told_by, with_values,
};
use crate::linq::call;
use crate::table;
use crate::support::*;
use rustclr_core::{ClrArray, ClrObject, ClrString, ExecResult, ExecutionError, Interpreter, MethodId, TypeId, Value};
use rustclr_gc::{GcObject, Handle, Tracer};

#[allow(unused_imports)]
use crate::prelude::*;

pub(crate) const SEQUENCE: &str = "System.Linq.Enumerable+Sequence`1";
const WALK: &str = "System.Linq.Enumerable+Walk`1";

macro_rules! steps {
    ($($name:ident),* $(,)?) => {
        /// What an operator does to its source.
        #[derive(Clone, Copy, PartialEq, Debug)]
        pub(crate) enum Step { $($name),* }
        const STEPS: &[Step] = &[$(Step::$name),*];
    };
}
steps!(
    Where, WhereIndexed, Select, SelectIndexed, Many, ManyIndexed, Take, Skip, TakeWhile, TakeWhileIndexed, SkipWhile, SkipWhileIndexed,
    TakeLast, SkipLast, TakeRange, Reverse, Shuffle, Concat, Append, Prepend, Zip, Distinct, Except, Intersect, GroupBy, CountBy, AggregateBy,
    Join, LeftJoin, RightJoin, FullJoin, GroupJoin, Cast, OfType, DefaultIfEmpty, Chunk, Index, Range, Repeat, Steps,
);

/// Where a sequence keeps what it was asked: the step, a number, a type, then
/// the source and up to five more arguments.
const STEP: usize = 0;
const COUNT: usize = 1;
const TYPE: usize = 2;
const ARGS: usize = 3;
const FIELDS: usize = 9;

/// A sequence that does `step` when it is read.
pub(crate) fn lazy(i: &mut Interpreter, step: Step, count: i64, of: Option<TypeId>, args: &[Value]) -> ExecResult<Option<Value>> {
    let Some(type_id) = i.loader.registry.find_type_by_name(SEQUENCE) else {
        return Err(ExecutionError::Unsupported("System.Linq is not loaded".into()));
    };
    let made = i.alloc_object(type_id);
    set_field(i, made, STEP, Value::I32(step as i32));
    set_field(i, made, COUNT, Value::I64(count));
    set_field(i, made, TYPE, Value::I32(of.map_or(-1, |t| t.0 as i32)));
    debug_assert!(ARGS + args.len() <= FIELDS);
    for (n, v) in args.iter().enumerate() {
        set_field(i, made, ARGS + n, v.clone());
    }
    Ok(Some(Value::Obj(made)))
}

struct Plan {
    step: Step,
    count: i64,
    of: Option<TypeId>,
    args: Vec<Value>,
}

impl Plan {
    fn of(i: &Interpreter, sequence: Handle) -> Option<Plan> {
        let fields = i.heap.with::<ClrObject, _>(sequence, |o| o.fields.clone())?;
        let step = *STEPS.get(fields.get(STEP)?.as_i32()? as usize)?;
        let of = fields.get(TYPE)?.as_i32().filter(|t| *t >= 0).map(|t| TypeId(t as u32));
        Some(Plan { step, count: fields.get(COUNT)?.as_i64()?, of, args: fields[ARGS..].to_vec() })
    }

    fn arg(&self, n: usize) -> Value {
        self.args.get(n).cloned().unwrap_or(Value::Null)
    }

    fn given(&self, n: usize) -> Option<Value> {
        Some(self.arg(n)).filter(|v| !is_null(v))
    }
}

pub(crate) fn is_null(v: &Value) -> bool {
    v.is_null() || v.as_handle().is_some_and(|h| h.is_null())
}

type Call = (MethodId, Value);

/// What an enumerator does when it has no more elements.
#[derive(Clone, Copy, PartialEq)]
pub(crate) enum End {
    /// It is disposed at once, as the end of a `foreach` does.
    Closes,
    /// It waits for whoever holds it, which has something to do first.
    Stays,
    Reached,
}

/// One step of reading a sequence.
pub(crate) enum Stage {
    Empty,
    /// Asked for its enumerator when it is asked for its first element.
    Unopened(Value),
    /// The array of a collection. A list says how long it was: one that grows
    /// or shrinks under its reader is an error.
    Items { array: Handle, next: usize, len: Option<usize> },
    Chars { text: Handle, next: usize },
    /// A set, or a dictionary's keys or values: the entries of a table that
    /// has not changed. `slot` is what of them is wanted, all where it is none.
    Table { table: Handle, slot: Option<usize>, next: usize, version: i32 },
    /// A stack, from its end.
    Down { array: Handle, left: usize },
    Enumerator { this: Handle, move_next: Call, current: Call, dispose: Option<Call>, end: End },
    Range { next: i32, left: i64 },
    Repeat { item: Value, left: i64 },
    /// `Sequence` and `InfiniteSequence`.
    Steps { next: Option<Value>, by: Value, last: Option<Value> },
    Where { up: Box<Stage>, f: Value, at: Option<i32> },
    Select { up: Box<Stage>, f: Value, at: Option<i32> },
    Many { up: Box<Stage>, f: Value, result: Option<Value>, at: Option<i32>, item: Value, inner: Box<Stage> },
    Take { up: Box<Stage>, left: i64 },
    Skip { up: Box<Stage>, left: i64 },
    TakeWhile { up: Box<Stage>, f: Value, at: Option<i32> },
    SkipWhile { up: Box<Stage>, f: Value, at: Option<i32>, skipping: bool },
    /// Gives an element once `held` more have come after it.
    SkipLast { up: Box<Stage>, held: usize, ring: Handle, at: usize },
    Concat { up: Box<Stage>, then: Option<Value>, union: bool },
    /// An item before or after the others.
    Append { up: Box<Stage>, item: Option<Value> },
    Prepend { up: Box<Stage>, item: Option<Value> },
    Zip { left: Box<Stage>, right: Box<Stage>, third: Option<Box<Stage>>, result: Option<Value>, of: Option<TypeId> },
    /// Elements whose key was not in `given` before: of `Union` and `Distinct`,
    /// or of `Except`, whose second sequence is in the set to begin with.
    New { up: Box<Stage>, key: Option<Value>, given: Handle, but: Option<Value> },
    /// Elements whose key is in the second sequence, each key once.
    Both { up: Box<Stage>, key: Option<Value>, given: Handle, with: Handle, second: Option<Value> },
    /// Worked out as a whole when its first element is asked for.
    Late(Handle),
    Groups { up: Box<Stage>, result: Value },
    Join(Box<Joining>),
    Cast { up: Box<Stage>, element: Option<TypeId>, to: Option<TypeId> },
    OfType { up: Box<Stage>, element: Option<TypeId>, to: TypeId },
    DefaultIfEmpty { up: Box<Stage>, item: Option<Value> },
    Chunk { up: Box<Stage>, size: usize, of: Option<TypeId> },
    Index { up: Box<Stage>, at: i32, of: Option<TypeId> },
}

pub(crate) struct Joining {
    kind: Step,
    /// The side whose elements are asked for one by one, and the other.
    probe: Stage,
    build: Value,
    probe_key: Value,
    build_key: Value,
    result: Option<Value>,
    comparer: Value,
    of: Option<TypeId>,
    outer_default: Value,
    inner_default: Value,
    /// From a key of the other side to the place of its elements in `groups`.
    table: Handle,
    groups: Handle,
    matched: Vec<bool>,
    /// The element being joined, and what is left to join it with.
    item: Value,
    members: Handle,
    next: usize,
    /// The group a full join gives next once the first side is used up.
    rest: Option<usize>,
}

fn counting(indexed: bool) -> Option<i32> {
    indexed.then_some(0)
}

/// `f(v)`, or `f(v, index)`.
fn ask(i: &mut Interpreter, f: &Value, v: &Value, at: &mut Option<i32>) -> ExecResult<Value> {
    match at {
        Some(n) => {
            let index = *n;
            *n = n.checked_add(1).ok_or_else(overflow)?;
            call(i, f, &[v.clone(), Value::I32(index)])
        }
        None => call(i, f, &[v.clone()]),
    }
}

fn overflow() -> ExecutionError {
    ExecutionError::exception(rustclr_core::ClrExceptionKind::Overflow, "Arithmetic operation resulted in an overflow.")
}

fn new_set(i: &mut Interpreter, comparer: Value) -> ExecResult<Handle> {
    let t = named_type(i, "HashSet`1").ok_or_else(|| invalid_operation("HashSet is not available."))?;
    let set = i.alloc_object(t);
    table::reset(i, set, false);
    table::set_comparer(i, set, comparer)?;
    i.keep(Value::Obj(set));
    Ok(set)
}

fn values(i: &mut Interpreter, items: Vec<Value>) -> Handle {
    let array = i.alloc_value_array(0);
    with_values(i, array, |v| *v = items);
    i.keep(Value::Obj(array));
    array
}

impl Stage {
    /// Reads `source` from its start. Nothing of the program's runs before the
    /// first element is asked for.
    pub(crate) fn over(i: &mut Interpreter, source: &Value) -> ExecResult<Stage> {
        let Some(h) = source.as_handle().filter(|h| !h.is_null()) else {
            // A span is a value.
            return Ok(match crate::spans::values(i, source) {
                Some(items) => Stage::Items { array: values(i, items), next: 0, len: None },
                None => Stage::Empty,
            });
        };
        if i.heap.with::<ClrArray, _>(h, |_| ()).is_some() {
            return Ok(Stage::Items { array: h, next: 0, len: None });
        }
        if i.heap.with::<ClrString, _>(h, |_| ()).is_some() {
            return Ok(Stage::Chars { text: h, next: 0 });
        }
        let Some(type_id) = i.type_of(h) else { return Ok(Stage::Empty) };
        // A program's own `class Props : Dictionary<string, object>` keeps its
        // entries where its native base laid them out, so it reads as that.
        let registry = &i.loader.registry;
        let native = registry.base_chain(type_id).find(|t| {
            let ty = registry.ty(*t);
            ty.namespace == "System.Collections.Generic"
                && matches!(ty.name.as_str(), "List`1" | "Queue`1" | "Stack`1" | "HashSet`1" | "Dictionary`2")
        });
        let ty = registry.ty(native.unwrap_or(type_id));
        let items = |i: &Interpreter, slot: usize| Stage::Items { array: field_handle(i, h, slot), next: 0, len: None };
        Ok(match (ty.namespace.as_str(), ty.name.as_str()) {
            (_, "List`1") if native.is_some() => {
                let array = field_handle(i, h, 0);
                Stage::Items { array, next: 0, len: Some(element_count(i, array)) }
            }
            (_, "Queue`1") if native.is_some() => {
                let (array, next) = crate::collections::linear(i, h);
                Stage::Items { array, next, len: Some(element_count(i, array)) }
            }
            // The last pushed comes first.
            (_, "Stack`1") if native.is_some() => {
                let array = field_handle(i, h, 0);
                Stage::Down { array, left: element_count(i, array) }
            }
            (_, "HashSet`1") if native.is_some() => Stage::entries(i, h, Some(table::KEYS)),
            (_, "Dictionary`2") if native.is_some() => Stage::entries(i, h, None),
            (_, name @ ("Dictionary`2+KeyCollection" | "Dictionary`2+ValueCollection")) => {
                let slot = if name.contains("Key") { table::KEYS } else { table::VALUES };
                Stage::entries(i, field_handle(i, h, 0), Some(slot))
            }
            ("System.Linq", "Grouping`2" | "Lookup`2") => items(i, 1),
            ("System.Text.RegularExpressions", "MatchCollection" | "GroupCollection") => items(i, 0),
            ("System.Linq", "OrderedEnumerable`1") => Stage::Late(h),
            ("System.Linq", "Enumerable+Sequence`1") => Stage::planned(i, h)?,
            ("System", "Span`1" | "ReadOnlySpan`1") => match crate::spans::values(i, source) {
                Some(read) => Stage::Items { array: values(i, read), next: 0, len: None },
                None => Stage::Empty,
            },
            _ => Stage::Unopened(source.clone()),
        })
    }

    fn entries(i: &Interpreter, table: Handle, slot: Option<usize>) -> Stage {
        Stage::Table { table, slot, next: 0, version: table::version(i, table) }
    }

    fn planned(i: &mut Interpreter, sequence: Handle) -> ExecResult<Stage> {
        let Some(plan) = Plan::of(i, sequence) else { return Ok(Stage::Empty) };
        // These have no source.
        match plan.step {
            Step::Range => return Ok(Stage::Range { next: plan.arg(0).as_i32().unwrap_or(0), left: plan.count }),
            Step::Repeat => return Ok(Stage::Repeat { item: plan.arg(0), left: plan.count }),
            Step::Steps => return Ok(Stage::Steps { next: Some(plan.arg(0)), by: plan.arg(1), last: plan.given(2) }),
            Step::TakeLast | Step::Reverse | Step::Shuffle | Step::CountBy | Step::AggregateBy | Step::TakeRange => return Ok(Stage::Late(sequence)),
            Step::GroupBy => {
                let groups = Stage::Late(sequence);
                return Ok(match plan.given(3) {
                    Some(result) => Stage::Groups { up: Box::new(groups), result },
                    None => groups,
                });
            }
            Step::Join | Step::LeftJoin | Step::RightJoin | Step::FullJoin | Step::GroupJoin => return Joining::planned(i, &plan),
            _ => {}
        }
        let source = plan.arg(0);
        let element = source.as_handle().and_then(|h| crate::collections::element_type(i, h));
        let up = Box::new(Stage::over(i, &source)?);
        let f = plan.arg(1);
        let n = plan.count;
        use Step::*;
        Ok(match plan.step {
            Where | WhereIndexed => Stage::Where { up, f, at: counting(plan.step == WhereIndexed) },
            Select | SelectIndexed => Stage::Select { up, f, at: counting(plan.step == SelectIndexed) },
            Many | ManyIndexed => Stage::Many {
                up,
                f,
                result: plan.given(2),
                at: counting(plan.step == ManyIndexed),
                item: Value::Null,
                inner: Box::new(Stage::Empty),
            },
            Take => Stage::Take { up, left: n },
            Skip => Stage::Skip { up, left: n },
            TakeWhile | TakeWhileIndexed => Stage::TakeWhile { up, f, at: counting(plan.step == TakeWhileIndexed) },
            SkipWhile | SkipWhileIndexed => Stage::SkipWhile { up, f, at: counting(plan.step == SkipWhileIndexed), skipping: true },
            SkipLast => Stage::SkipLast { up, held: n as usize, ring: Handle::NULL, at: 0 },
            Concat => Stage::Concat { up, then: Some(f), union: n == 1 },
            Append => Stage::Append { up, item: Some(f) },
            Prepend => Stage::Prepend { up, item: Some(f) },
            Zip => Stage::Zip {
                left: up,
                right: Box::new(Stage::over(i, &f)?),
                third: match plan.given(3) {
                    Some(third) => Some(Box::new(Stage::over(i, &third)?)),
                    None => None,
                },
                result: plan.given(2),
                of: plan.of,
            },
            Distinct | Except => {
                let given = new_set(i, plan.arg(3))?;
                Stage::New { up, key: plan.given(1), given, but: plan.given(2) }
            }
            Intersect => {
                let (given, with) = (new_set(i, plan.arg(3))?, new_set(i, plan.arg(3))?);
                Stage::Both { up, key: plan.given(1), given, with, second: plan.given(2) }
            }
            Cast => Stage::Cast { up, element, to: plan.of },
            OfType => match plan.of {
                Some(to) => Stage::OfType { up, element, to },
                None => *up,
            },
            DefaultIfEmpty => Stage::DefaultIfEmpty { up, item: Some(f) },
            Chunk => Stage::Chunk { up, size: n as usize, of: plan.of },
            Index => Stage::Index { up, at: 0, of: plan.of },
            _ => *up,
        })
    }

    /// Asks the program's own collection for its enumerator.
    fn opened(i: &mut Interpreter, source: Handle) -> ExecResult<Stage> {
        let Some(type_id) = i.type_of(source) else { return Ok(Stage::Empty) };
        let Some(get) = crate::collections::find_get_enumerator(i, type_id) else { return Ok(Stage::Empty) };
        let this = crate::collections::receiver_for(i, get, source);
        // A struct enumerator goes into a box, where `MoveNext` leaves its
        // changes for the next call to find.
        let enumerator = match i.invoke(get, vec![this])? {
            Some(Value::Struct(s)) => {
                let ty = s.type_id;
                i.box_value(ty, Value::Struct(s))
            }
            Some(other) => match other.as_handle().filter(|h| !h.is_null()) {
                Some(h) => h,
                None => return Ok(Stage::Empty),
            },
            None => return Ok(Stage::Empty),
        };
        i.keep(Value::Obj(enumerator));
        // `GetEnumerator() => items.Where(…).GetEnumerator()`: no need to call it.
        if let Some(stage) = taken(i, enumerator) {
            return Ok(stage);
        }
        let Some(ty) = i.type_of(enumerator) else { return Ok(Stage::Empty) };
        let member = |i: &mut Interpreter, name: &str| {
            let method = find_member(i, ty, name, 0)?;
            Some((method, crate::collections::receiver_for(i, method, enumerator)))
        };
        let (Some(move_next), Some(current)) = (member(i, "MoveNext"), member(i, "get_Current")) else { return Ok(Stage::Empty) };
        // Only a type of the program's has something to give back.
        let own = matches!(i.loader.registry.method(move_next.0).kind, rustclr_core::MethodKind::Il(_));
        let dispose = if own { member(i, "Dispose") } else { None };
        Ok(Stage::Enumerator { this: enumerator, move_next, current, dispose, end: End::Closes })
    }

    /// Opens a collection of the program's now, and leaves it open at its end:
    /// for the operators that hold more than one of them at a time.
    fn hold(&mut self, i: &mut Interpreter) -> ExecResult<()> {
        if let Stage::Unopened(source) = self {
            let source = source.as_handle().unwrap_or(Handle::NULL);
            *self = Stage::Empty;
            *self = Stage::opened(i, source)?;
            if let Stage::Enumerator { end, .. } = self {
                *end = End::Stays;
            }
        }
        Ok(())
    }

    /// The next element, or `None` at the end.
    pub(crate) fn next(&mut self, i: &mut Interpreter) -> ExecResult<Option<Value>> {
        match self {
            Stage::Empty => Ok(None),
            Stage::Unopened(source) => {
                let source = source.as_handle().unwrap_or(Handle::NULL);
                *self = Stage::Empty;
                *self = Stage::opened(i, source)?;
                self.next(i)
            }
            Stage::Items { array, next, len } => {
                let (count, item) = i.element(*array, *next);
                if len.is_some_and(|n| n != count) {
                    return Err(modified());
                }
                *next += 1;
                Ok(item)
            }
            Stage::Chars { text, next } => {
                let unit = i.heap.with::<ClrString, _>(*text, |s| s.units.get(*next).copied()).flatten();
                *next += 1;
                Ok(unit.map(|u| Value::I32(u as i32)))
            }
            Stage::Table { table, slot, next, version } => {
                if table::version(i, *table) != *version {
                    return Err(modified());
                }
                let found = match slot {
                    Some(slot) => table::entry_at(i, *table, *next).map(|n| (n, table::cell(i, *table, *slot, n))),
                    None => pair_at(i, *table, *next),
                };
                Ok(found.map(|(n, v)| {
                    *next = n + 1;
                    if slot.is_none() {
                        i.keep(v.clone());
                    }
                    v
                }))
            }
            Stage::Down { array, left } => {
                let Some(n) = left.checked_sub(1) else { return Ok(None) };
                *left = n;
                Ok(element_at(i, *array, n))
            }
            Stage::Enumerator { move_next, current, end, .. } if *end != End::Reached => {
                let (move_next, current) = (move_next.clone(), current.clone());
                if i.invoke(move_next.0, vec![move_next.1])?.is_some_and(|v| v.is_truthy()) {
                    return Ok(Some(i.invoke(current.0, vec![current.1])?.unwrap_or(Value::Null)));
                }
                if *end == End::Stays {
                    *end = End::Reached;
                    return Ok(None);
                }
                self.close(i)?;
                Ok(None)
            }
            Stage::Enumerator { .. } => {
                self.close(i)?;
                Ok(None)
            }
            Stage::Range { next, left } => {
                if *left <= 0 {
                    return Ok(None);
                }
                let v = *next;
                (*next, *left) = (v.wrapping_add(1), *left - 1);
                Ok(Some(Value::I32(v)))
            }
            Stage::Repeat { item, left } => {
                *left -= 1;
                Ok((*left >= 0).then(|| item.clone()))
            }
            Stage::Steps { next, by, last } => {
                let Some(v) = next.clone() else { return Ok(None) };
                let after = plus(&v, by);
                *next = match last {
                    None => Some(after),
                    // It stops where the next one would pass the last, or wrap.
                    Some(last) => {
                        let up = compare(by, &zero_like(by)).is_gt();
                        let onward = if up { compare(&after, &v).is_gt() } else { compare(&after, &v).is_lt() };
                        let within = if up { compare(&after, last).is_le() } else { compare(&after, last).is_ge() };
                        (onward && within).then_some(after)
                    }
                };
                Ok(Some(v))
            }
            Stage::Where { up, f, at } => {
                while let Some(v) = up.next(i)? {
                    if ask(i, f, &v, at)?.is_truthy() {
                        return Ok(Some(v));
                    }
                }
                Ok(None)
            }
            Stage::Select { up, f, at } => match up.next(i)? {
                Some(v) => Ok(Some(ask(i, f, &v, at)?)),
                None => Ok(None),
            },
            Stage::Many { up, f, result, at, item, inner } => loop {
                if let Some(v) = inner.next(i)? {
                    return Ok(Some(match result {
                        Some(result) => call(i, result, &[item.clone(), v])?,
                        None => v,
                    }));
                }
                let Some(v) = up.next(i)? else { return Ok(None) };
                let within = ask(i, f, &v, at)?;
                if is_null(&within) {
                    return Err(ExecutionError::null_reference());
                }
                *item = v;
                **inner = Stage::over(i, &within)?;
            },
            Stage::Take { up, left } => {
                if *left <= 0 {
                    up.close(i)?;
                    return Ok(None);
                }
                *left -= 1;
                up.next(i)
            }
            Stage::Skip { up, left } => {
                if *left > 0 && up.pass(*left) {
                    *left = 0;
                }
                while *left > 0 {
                    *left -= 1;
                    if up.next(i)?.is_none() {
                        *left = 0;
                        return Ok(None);
                    }
                }
                up.next(i)
            }
            Stage::TakeWhile { up, f, at } => {
                if let Some(v) = up.next(i)? {
                    if ask(i, f, &v, at)?.is_truthy() {
                        return Ok(Some(v));
                    }
                }
                self.close(i)?;
                Ok(None)
            }
            Stage::SkipWhile { up, f, at, skipping } => {
                while let Some(v) = up.next(i)? {
                    if !*skipping || !ask(i, f, &v, at)?.is_truthy() {
                        *skipping = false;
                        return Ok(Some(v));
                    }
                }
                Ok(None)
            }
            Stage::SkipLast { up, held, ring, at } => {
                if ring.is_null() {
                    *ring = values(i, Vec::new());
                }
                while let Some(v) = up.next(i)? {
                    if element_count(i, *ring) < *held {
                        push_value(i, *ring, v);
                        continue;
                    }
                    let out = with_values(i, *ring, |r| core::mem::replace(&mut r[*at], v)).unwrap_or(Value::Null);
                    *at = (*at + 1) % *held;
                    i.keep(out.clone());
                    return Ok(Some(out));
                }
                Ok(None)
            }
            Stage::Concat { up, then, union } => loop {
                // A union opens the second before it is done with the first.
                if *union {
                    up.hold(i)?;
                }
                if let Some(v) = up.next(i)? {
                    return Ok(Some(v));
                }
                let mut second = match then.take() {
                    Some(second) => Stage::over(i, &second)?,
                    None => Stage::Empty,
                };
                if *union {
                    second.hold(i)?;
                }
                up.close(i)?;
                **up = second;
                if matches!(**up, Stage::Empty) {
                    return Ok(None);
                }
            },
            Stage::Append { up, item } => match up.next(i)? {
                Some(v) => Ok(Some(v)),
                None => Ok(item.take()),
            },
            Stage::Prepend { up, item } => match item.take() {
                Some(v) => Ok(Some(v)),
                None => up.next(i),
            },
            Stage::Zip { left, right, third, result, of } => {
                // All of them are opened first, and closed when one has ended.
                left.hold(i)?;
                right.hold(i)?;
                if let Some(third) = third {
                    third.hold(i)?;
                }
                let mut both = Vec::with_capacity(3);
                for up in [Some(&mut *left), Some(&mut *right), third.as_mut()].into_iter().flatten() {
                    match up.next(i)? {
                        Some(v) => both.push(v),
                        None => break,
                    }
                }
                if both.len() < 2 + third.is_some() as usize {
                    self.close(i)?;
                    return Ok(None);
                }
                match result {
                    Some(f) => Ok(Some(call(i, f, &both)?)),
                    None => Ok(Some(tuple_of(i, *of, both))),
                }
            }
            Stage::New { up, key, given, but } => {
                if let Some(second) = but.take() {
                    let given = *given;
                    read(i, &second, |i, other| {
                        while let Some(v) = other.next(i)? {
                            set_add(i, given, v)?;
                        }
                        Ok(())
                    })?;
                }
                while let Some(v) = up.next(i)? {
                    let k = key_of(i, key, &v)?;
                    if set_add(i, *given, k)? {
                        return Ok(Some(v));
                    }
                }
                Ok(None)
            }
            Stage::Both { up, key, given, with, second } => {
                if let Some(second) = second.take() {
                    let with = *with;
                    read(i, &second, |i, other| {
                        while let Some(v) = other.next(i)? {
                            set_add(i, with, v)?;
                        }
                        Ok(())
                    })?;
                }
                while let Some(v) = up.next(i)? {
                    let k = key_of(i, key, &v)?;
                    if table::find(i, *with, &k)?.is_some() && set_add(i, *given, k)? {
                        return Ok(Some(v));
                    }
                }
                Ok(None)
            }
            Stage::Late(sequence) => {
                let sequence = *sequence;
                *self = Stage::Empty;
                let items = worked_out(i, sequence)?;
                *self = Stage::Items { array: values(i, items), next: 0, len: None };
                self.next(i)
            }
            Stage::Groups { up, result } => {
                let Some(group) = up.next(i)? else { return Ok(None) };
                let h = group.as_handle().unwrap_or(Handle::NULL);
                let k = field(i, h, 0);
                Ok(Some(call(i, result, &[k, group])?))
            }
            Stage::Join(joining) => joining.next(i),
            Stage::Cast { up, element, to } => match up.next(i)? {
                Some(v) => Ok(Some(cast(i, v, *element, *to)?)),
                None => Ok(None),
            },
            Stage::OfType { up, element, to } => {
                while let Some(v) = up.next(i)? {
                    if let Some(v) = of_type(i, v, *element, *to) {
                        return Ok(Some(v));
                    }
                }
                Ok(None)
            }
            Stage::DefaultIfEmpty { up, item } => {
                if item.is_some() {
                    up.hold(i)?;
                }
                match (up.next(i)?, item.take()) {
                    (None, None) => {
                        up.close(i)?;
                        Ok(None)
                    }
                    (v, item) => Ok(v.or(item)),
                }
            }
            Stage::Chunk { up, size, of } => {
                let mut piece = Vec::new();
                while piece.len() < *size {
                    let Some(v) = up.next(i)? else { break };
                    piece.push(v);
                }
                if piece.is_empty() {
                    return Ok(None);
                }
                Ok(Some(array_of(i, *of, &piece)))
            }
            Stage::Index { up, at, of } => match up.next(i)? {
                Some(v) => {
                    let n = *at;
                    *at = n.checked_add(1).ok_or_else(overflow)?;
                    Ok(Some(tuple_of(i, *of, vec![Value::I32(n), v])))
                }
                None => Ok(None),
            },
        }
    }

    /// Goes past `n` elements without making them, where .NET does: a selector
    /// over a list does not run for what is skipped.
    fn pass(&mut self, n: i64) -> bool {
        match self {
            Stage::Items { next, .. } => {
                *next = next.saturating_add(usize::try_from(n).unwrap_or(usize::MAX));
                true
            }
            Stage::Range { next, left } => {
                *next = next.wrapping_add(n as i32);
                *left -= n;
                true
            }
            Stage::Repeat { left, .. } => {
                *left -= n;
                true
            }
            Stage::Select { up, at: None, .. } => up.pass(n),
            Stage::Skip { up, left } => {
                let passed = up.pass(left.saturating_add(n));
                *left = if passed { 0 } else { *left };
                passed
            }
            Stage::Take { up, left } => {
                let passed = up.pass(n.min(*left));
                *left = if passed { left.saturating_sub(n) } else { *left };
                passed
            }
            _ => false,
        }
    }

    /// Reads a list as it is now, whatever a selector does to it meanwhile:
    /// .NET walks a list's own storage when it makes another one of it.
    fn settle(&mut self) {
        match self {
            Stage::Where { up, .. } | Stage::Select { up, .. } => up.settle(),
            Stage::Items { len, .. } => {
                if let Some(left) = len.take() {
                    let up = Box::new(core::mem::replace(self, Stage::Empty));
                    *self = Stage::Take { up, left: left as i64 };
                }
            }
            _ => {}
        }
    }

    /// The array the elements are in one after the other, where the next one
    /// is and how many there are, when that is how this sequence keeps them.
    fn laid_out(&self, i: &Interpreter) -> Option<(Handle, usize, usize)> {
        match self {
            Stage::Items { array, next, .. } => Some((*array, *next, element_count(i, *array).saturating_sub(*next))),
            _ => None,
        }
    }

    /// Goes past `n` elements before the next one is asked for.
    pub(crate) fn skip(&mut self, n: i64) {
        let up = Box::new(core::mem::replace(self, Stage::Empty));
        *self = Stage::Skip { up, left: n };
    }

    /// How many elements are left, where that is known without reading them.
    pub(crate) fn remaining(&self, i: &Interpreter) -> Option<usize> {
        match self {
            Stage::Empty => Some(0),
            Stage::Items { array, next, .. } => Some(element_count(i, *array).saturating_sub(*next)),
            Stage::Chars { .. } => None,
            Stage::Table { table, next: 0, .. } => Some(table::count(i, *table)),
            Stage::Down { left, .. } => Some(*left),
            Stage::Range { left, .. } | Stage::Repeat { left, .. } => Some((*left).max(0) as usize),
            Stage::Select { up, at: None, .. } => up.remaining(i),
            Stage::Append { up, item: Some(_) } | Stage::Prepend { up, item: Some(_) } => up.remaining(i).map(|n| n + 1),
            Stage::Take { up, left } => up.remaining(i).map(|n| n.min((*left).max(0) as usize)),
            Stage::Skip { up, left } => up.remaining(i).map(|n| n.saturating_sub((*left).max(0) as usize)),
            _ => None,
        }
    }

    /// Whether elements can be gone past without making them.
    pub(crate) fn passes(&self) -> bool {
        match self {
            Stage::Items { .. } | Stage::Range { .. } | Stage::Repeat { .. } => true,
            Stage::Select { up, at: None, .. } => up.passes(),
            Stage::Skip { up, .. } | Stage::Take { up, .. } => up.passes(),
            _ => false,
        }
    }

    /// Gives back what was opened: an iterator's `finally` runs here when it
    /// was not read to its end.
    pub(crate) fn close(&mut self, i: &mut Interpreter) -> ExecResult<()> {
        let mut stages = Vec::new();
        match core::mem::replace(self, Stage::Empty) {
            Stage::Enumerator { dispose: Some((method, this)), .. } => {
                i.invoke(method, vec![this])?;
            }
            Stage::Where { up, .. }
            | Stage::Select { up, .. }
            | Stage::Take { up, .. }
            | Stage::Skip { up, .. }
            | Stage::TakeWhile { up, .. }
            | Stage::SkipWhile { up, .. }
            | Stage::SkipLast { up, .. }
            | Stage::Concat { up, .. }
            | Stage::Append { up, .. }
            | Stage::Prepend { up, .. }
            | Stage::New { up, .. }
            | Stage::Both { up, .. }
            | Stage::Groups { up, .. }
            | Stage::Cast { up, .. }
            | Stage::OfType { up, .. }
            | Stage::DefaultIfEmpty { up, .. }
            | Stage::Chunk { up, .. }
            | Stage::Index { up, .. } => stages.push(*up),
            Stage::Many { up, inner, .. } => stages.extend([*inner, *up]),
            Stage::Zip { left, right, third, .. } => {
                stages.extend(third.map(|t| *t));
                stages.extend([*right, *left]);
            }
            Stage::Join(joining) => stages.push(joining.probe),
            _ => {}
        }
        let mut outcome = Ok(());
        for mut stage in stages {
            let closed = stage.close(i);
            outcome = outcome.and(closed);
        }
        outcome
    }

    /// Everything on the heap this stage needs.
    fn visit(&self, out: &mut Vec<Handle>) {
        let mut value = |v: &Value| v.trace_handles(out);
        match self {
            Stage::Empty | Stage::Range { .. } | Stage::Steps { .. } => {}
            Stage::Unopened(v) | Stage::Repeat { item: v, .. } => value(v),
            Stage::Items { array: h, .. } | Stage::Chars { text: h, .. } | Stage::Table { table: h, .. } | Stage::Down { array: h, .. } | Stage::Late(h) => out.push(*h),
            Stage::Enumerator { this, .. } => out.push(*this),
            Stage::Where { up, f, .. }
            | Stage::Select { up, f, .. }
            | Stage::TakeWhile { up, f, .. }
            | Stage::SkipWhile { up, f, .. }
            | Stage::Groups { up, result: f } => {
                value(f);
                up.visit(out);
            }
            Stage::Many { up, f, result, item, inner, .. } => {
                value(f);
                value(item);
                result.iter().for_each(&mut value);
                up.visit(out);
                inner.visit(out);
            }
            Stage::Take { up, .. } | Stage::Skip { up, .. } | Stage::Cast { up, .. } | Stage::OfType { up, .. } | Stage::Chunk { up, .. } | Stage::Index { up, .. } => up.visit(out),
            Stage::SkipLast { up, ring, .. } => {
                out.push(*ring);
                up.visit(out);
            }
            Stage::Concat { up, then: v, .. } | Stage::Append { up, item: v } | Stage::Prepend { up, item: v } | Stage::DefaultIfEmpty { up, item: v } => {
                v.iter().for_each(&mut value);
                up.visit(out);
            }
            Stage::Zip { left, right, third, result, .. } => {
                result.iter().for_each(&mut value);
                left.visit(out);
                right.visit(out);
                if let Some(third) = third {
                    third.visit(out);
                }
            }
            Stage::New { up, key, given, but } => {
                key.iter().chain(but).for_each(&mut value);
                out.push(*given);
                up.visit(out);
            }
            Stage::Both { up, key, given, with, second } => {
                key.iter().chain(second).for_each(&mut value);
                out.extend([*given, *with]);
                up.visit(out);
            }
            Stage::Join(j) => {
                [&j.build, &j.probe_key, &j.build_key, &j.comparer, &j.outer_default, &j.inner_default, &j.item].into_iter().chain(&j.result).for_each(&mut value);
                out.extend([j.table, j.groups, j.members]);
                j.probe.visit(out);
            }
        }
    }
}

/// What a sort says when a comparison threw: .NET puts that inside its own.
pub(crate) fn incomparable(i: &mut Interpreter, mut error: ExecutionError) -> ExecutionError {
    if !matches!(&error, ExecutionError::Exception { .. }) {
        return error;
    }
    let inner = i.materialise_exception(&mut error);
    let outer = i.with_roots(&[Value::Obj(inner)], |i| {
        crate::tasks::new_exception(i, "System.InvalidOperationException", "Failed to compare two elements in the array.", inner)
    });
    i.exception_from_handle(outer)
}

fn key_of(i: &mut Interpreter, key: &Option<Value>, v: &Value) -> ExecResult<Value> {
    match key {
        Some(f) => call(i, f, &[v.clone()]),
        None => Ok(v.clone()),
    }
}

pub(crate) fn tuple_of(i: &mut Interpreter, of: Option<TypeId>, fields: Vec<Value>) -> Value {
    let type_id = of.unwrap_or(i.loader.core().object);
    let made = Value::Struct(rustclr_core::StructRef::new(rustclr_core::StructValue { type_id, fields }));
    i.keep(made.clone());
    made
}

pub(crate) fn array_of(i: &mut Interpreter, of: Option<TypeId>, items: &[Value]) -> Value {
    let element = of.unwrap_or(i.loader.core().object);
    let array = i.alloc_array(element, items.len());
    i.heap.with_mut::<ClrArray, _>(array, |a| {
        for (n, v) in items.iter().enumerate() {
            a.storage.set(n, v);
        }
    });
    i.keep(Value::Obj(array));
    Value::Obj(array)
}

fn plus(a: &Value, b: &Value) -> Value {
    match (a, b) {
        (Value::I32(a), Value::I32(b)) => Value::I32(a.wrapping_add(*b)),
        (Value::F(a), Value::F(b)) => Value::F(a + b),
        _ => Value::I64(a.as_i64().unwrap_or(0).wrapping_add(b.as_i64().unwrap_or(0))),
    }
}

fn zero_like(v: &Value) -> Value {
    if matches!(v, Value::F(_)) { Value::F(0.0) } else { Value::I64(0) }
}

fn compare(a: &Value, b: &Value) -> core::cmp::Ordering {
    match (a.as_i64(), b.as_i64()) {
        (Some(a), Some(b)) => a.cmp(&b),
        _ => crate::collections::as_number(a).partial_cmp(&crate::collections::as_number(b)).unwrap_or(core::cmp::Ordering::Equal),
    }
}

/// The primitive a value of this type is, for an enum as well.
fn storage(ty: &rustclr_core::RuntimeType) -> Option<rustclr_core::Primitive> {
    ty.primitive.or(ty.underlying)
}

/// `(T)v` for an element of a sequence of `object`, held bare for a `T` that is
/// a value.
fn cast(i: &mut Interpreter, v: Value, element: Option<TypeId>, to: Option<TypeId>) -> ExecResult<Value> {
    let Some(to) = to.filter(|t| *t != i.loader.core().object) else {
        return Ok(kept(i, |i| crate::collections::box_for_object(i, v, element)));
    };
    let kind = &i.loader.registry.ty(to);
    let bare = kind.kind.is_value_like();
    let nullable = kind.full_name() == "System.Nullable`1" || kind.generic_definition.is_some_and(|d| i.loader.registry.ty(d).full_name() == "System.Nullable`1");
    let boxed = v.as_handle().filter(|h| !h.is_null() && matches!(v, Value::Obj(_)));
    if let Some(h) = boxed {
        let actual = i.type_of(h).unwrap_or(i.loader.core().object);
        let inner = i.heap.with::<rustclr_core::ClrBox, _>(h, |b| b.value.clone());
        // An enum and its number unbox as one another.
        let registry = &i.loader.registry;
        let fits = !bare && inner.is_none() && !registry.ty(actual).kind.is_value_like()
            || registry.is_assignable_to(actual, to)
            || bare && inner.is_some() && (nullable || storage(registry.ty(actual)).is_some() && storage(registry.ty(actual)) == storage(registry.ty(to)));
        if !fits {
            let text = format!("Unable to cast object of type '{}' to type '{}'.", registry.text_of(actual), registry.text_of(to));
            return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::InvalidCast, text));
        }
        return Ok(match inner.filter(|_| bare) {
            Some(inner) => inner,
            None => v,
        });
    }
    if bare && !nullable && is_null(&v) && !matches!(v, Value::Struct(_)) {
        return Err(ExecutionError::null_reference());
    }
    Ok(if bare { v } else { kept(i, |i| crate::collections::box_for_object(i, v, element)) })
}

fn kept(i: &mut Interpreter, make: impl FnOnce(&mut Interpreter) -> Value) -> Value {
    let v = make(i);
    i.keep(v.clone());
    v
}

/// `v` as a `T`, if it is one.
fn of_type(i: &mut Interpreter, v: Value, element: Option<TypeId>, to: TypeId) -> Option<Value> {
    let bare = i.loader.registry.ty(to).kind.is_value_like();
    // Elements held bare carry no type of their own: they have the array's
    // element type, or a struct's own.
    let held = match &v {
        Value::Obj(_) | Value::Null => None,
        Value::Struct(s) => Some(s.type_id),
        _ => element,
    };
    if let Some(actual) = held {
        return i.loader.registry.is_assignable_to(actual, to).then(|| {
            if bare { v } else { kept(i, |i| crate::collections::box_for_object(i, v, Some(actual))) }
        });
    }
    let h = v.as_handle().filter(|h| !h.is_null())?;
    if !i.is_a(h, to) {
        return None;
    }
    // A boxed value type comes out unboxed, as a T.
    Some(i.heap.with::<rustclr_core::ClrBox, _>(h, |b| b.value.clone()).filter(|_| bare).unwrap_or(v))
}

/// All elements of a sequence that cannot give one before it has read them all.
fn worked_out(i: &mut Interpreter, sequence: Handle) -> ExecResult<Vec<Value>> {
    if i.type_of(sequence).is_some_and(|t| i.loader.registry.ty(t).name == "OrderedEnumerable`1") {
        return crate::linq::ordered_values(i, sequence);
    }
    let Some(plan) = Plan::of(i, sequence) else { return Ok(Vec::new()) };
    let source = plan.arg(0);
    match plan.step {
        Step::TakeLast => {
            let (n, ring) = (plan.count as usize, values(i, Vec::new()));
            let at = read(i, &source, |i, items| {
                let mut at = 0;
                while let Some(v) = items.next(i)? {
                    if element_count(i, ring) < n {
                        push_value(i, ring, v);
                    } else {
                        with_values(i, ring, |r| r[at] = v);
                        at = (at + 1) % n;
                    }
                }
                Ok(at)
            })?;
            let mut out = elements(i, ring);
            out.rotate_left(at);
            Ok(out)
        }
        Step::Reverse => {
            let mut out = all(i, &source)?;
            out.reverse();
            Ok(out)
        }
        Step::Shuffle => {
            let mut out = all(i, &source)?;
            for n in (1..out.len()).rev() {
                let at = crate::runtime::next_random(i.host.monotonic_nanos()) as usize % (n + 1);
                out.swap(n, at);
            }
            Ok(out)
        }
        // From the end to a place counted from the start.
        Step::TakeRange => {
            let items = all(i, &source)?;
            let at = |n: usize| {
                let encoded = plan.arg(n).as_i64().unwrap_or(0);
                (if encoded < 0 { items.len() as i64 - !encoded } else { encoded }).clamp(0, items.len() as i64) as usize
            };
            let (start, end) = (at(1), at(2));
            Ok(items.get(start..end.max(start)).unwrap_or_default().to_vec())
        }
        Step::GroupBy => {
            let compare = plan.arg(4);
            let (keys, groups) = crate::linq_keys::grouped(i, &source, &plan.arg(1), &plan.given(2), &compare)?;
            Ok(keys.into_iter().zip(groups).map(|(k, members)| kept(i, |i| crate::linq::new_grouping(i, k, members, plan.of))).collect())
        }
        Step::CountBy => {
            let mut keys = crate::equality::Keys::new(crate::equality::Keying::of(i, &plan.arg(2))?);
            let mut counts: Vec<i32> = Vec::new();
            read(i, &source, |i, items| {
                while let Some(v) = items.next(i)? {
                    let k = call(i, &plan.arg(1), &[v])?;
                    let (n, new) = keys.add(i, k)?;
                    if new {
                        counts.push(0);
                    }
                    counts[n] = counts[n].checked_add(1).ok_or_else(overflow)?;
                }
                Ok(())
            })?;
            Ok(keys.items.into_iter().zip(counts).map(|(k, n)| pair(i, k, Value::I32(n), plan.of)).collect())
        }
        // (source, key, seed or its selector, accumulate, comparer): the seed is
        // a selector when `count` says so.
        Step::AggregateBy => {
            let mut keys = crate::equality::Keys::new(crate::equality::Keying::of(i, &plan.arg(4))?);
            let mut held: Vec<Value> = Vec::new();
            read(i, &source, |i, items| {
                while let Some(v) = items.next(i)? {
                    let k = call(i, &plan.arg(1), &[v.clone()])?;
                    let (n, new) = keys.add(i, k.clone())?;
                    if new {
                        held.push(if plan.count == 1 { call(i, &plan.arg(2), &[k])? } else { plan.arg(2) });
                    }
                    held[n] = call(i, &plan.arg(3), &[held[n].clone(), v])?;
                }
                Ok(())
            })?;
            Ok(keys.items.into_iter().zip(held).map(|(k, v)| pair(i, k, v, plan.of)).collect())
        }
        _ => Ok(Vec::new()),
    }
}

fn pair(i: &mut Interpreter, k: Value, v: Value, of: Option<TypeId>) -> Value {
    let pair = new_key_value_pair(i, k, v);
    if let (Value::Obj(h), Some(of)) = (&pair, of) {
        i.show_as(*h, of);
    }
    i.keep(pair.clone());
    pair
}

impl Joining {
    /// (outer, inner, outerKey, innerKey, result, comparer).
    fn planned(i: &mut Interpreter, plan: &Plan) -> ExecResult<Stage> {
        let right = plan.step == Step::RightJoin;
        let (probe, build) = if right { (plan.arg(1), plan.arg(0)) } else { (plan.arg(0), plan.arg(1)) };
        let (probe_key, build_key) = if right { (plan.arg(3), plan.arg(2)) } else { (plan.arg(2), plan.arg(3)) };
        // The type the plan names is the tuple of a join without a selector,
        // or of the groups of a `GroupJoin` without one; `count` packs the two
        // element types, whose defaults stand for a side without a match.
        let default = |i: &Interpreter, t: i64| if t < 0 { Value::Null } else { i.zero_of(TypeId(t as u32)) };
        let (outer, inner) = (plan.count >> 32, plan.count << 32 >> 32);
        Ok(Stage::Join(Box::new(Joining {
            kind: plan.step,
            probe: Stage::over(i, &probe)?,
            build,
            probe_key,
            build_key,
            result: plan.given(4),
            comparer: plan.arg(5),
            of: plan.of,
            outer_default: default(i, outer),
            inner_default: default(i, inner),
            table: Handle::NULL,
            groups: Handle::NULL,
            matched: Vec::new(),
            item: Value::Null,
            members: Handle::NULL,
            next: 0,
            rest: None,
        })))
    }

    /// Reads the other side into groups by key. A null key matches nothing;
    /// only a full join keeps the elements that have one, as rows of their own.
    fn build(&mut self, i: &mut Interpreter) -> ExecResult<()> {
        let t = named_type(i, "Dictionary`2").ok_or_else(|| invalid_operation("Dictionary is not available."))?;
        let table = i.alloc_object(t);
        i.keep(Value::Obj(table));
        table::reset(i, table, true);
        table::set_comparer(i, table, self.comparer.clone())?;
        let groups = values(i, Vec::new());
        (self.table, self.groups) = (table, groups);
        let (key, full) = (self.build_key.clone(), self.kind == Step::FullJoin);
        let mut without: Option<usize> = None;
        let build = self.build.clone();
        read(i, &build, |i, items| {
            while let Some(v) = items.next(i)? {
                let k = call(i, &key, &[v.clone()])?;
                let found = if !is_null(&k) {
                    dict_get(i, table, &k)?.and_then(|n| n.as_i32()).map(|n| n as usize)
                } else if full {
                    without
                } else {
                    continue;
                };
                let n = match found {
                    Some(n) => n,
                    None => {
                        let n = element_count(i, groups);
                        let members = i.alloc_value_array(0);
                        push_value(i, groups, Value::Obj(members));
                        if is_null(&k) {
                            without = Some(n);
                        } else {
                            crate::collections::dictionary_set(i, table, k, Value::I32(n as i32))?;
                        }
                        n
                    }
                };
                let members = element_at(i, groups, n).and_then(|m| m.as_handle()).unwrap_or(Handle::NULL);
                push_value(i, members, v);
            }
            Ok(())
        })?;
        self.matched = vec![false; element_count(i, groups)];
        Ok(())
    }

    fn row(&self, i: &mut Interpreter, outer: Value, inner: Value) -> ExecResult<Value> {
        match &self.result {
            Some(f) => call(i, f, &[outer, inner]),
            None => Ok(tuple_of(i, self.of, vec![outer, inner])),
        }
    }

    fn next(&mut self, i: &mut Interpreter) -> ExecResult<Option<Value>> {
        loop {
            // What is left of the group of the element being joined.
            if !self.members.is_null() {
                if let Some(m) = element_at(i, self.members, self.next) {
                    self.next += 1;
                    let item = self.item.clone();
                    return match self.kind {
                        Step::RightJoin => self.row(i, m, item),
                        _ if self.rest.is_some() => self.row(i, self.outer_default.clone(), m),
                        _ => self.row(i, item, m),
                    }
                    .map(Some);
                }
                self.members = Handle::NULL;
            }
            // A full join ends with what nothing matched.
            if let Some(n) = self.rest {
                if n >= self.matched.len() {
                    return Ok(None);
                }
                self.rest = Some(n + 1);
                if !self.matched[n] {
                    self.members = element_at(i, self.groups, n).and_then(|m| m.as_handle()).unwrap_or(Handle::NULL);
                    self.next = 0;
                }
                continue;
            }
            let Some(v) = self.probe.next(i)? else {
                if self.kind != Step::FullJoin {
                    return Ok(None);
                }
                if self.table.is_null() {
                    self.build(i)?;
                }
                self.rest = Some(0);
                continue;
            };
            if self.table.is_null() {
                self.item = v.clone();
                self.build(i)?;
                if self.kind == Step::Join && self.matched.is_empty() {
                    self.probe.close(i)?;
                    return Ok(None);
                }
            }
            let key = self.probe_key.clone();
            let k = call(i, &key, &[v.clone()])?;
            let found = if is_null(&k) { None } else { dict_get(i, self.table, &k)?.and_then(|n| n.as_i32()).map(|n| n as usize) };
            if let Some(n) = found {
                self.matched[n] = true;
            }
            let members = found.and_then(|n| element_at(i, self.groups, n)).and_then(|m| m.as_handle());
            if self.kind == Step::GroupJoin {
                let members = members.map(|m| elements(i, m)).unwrap_or_default();
                return match &self.result {
                    Some(f) => {
                        let group = kept(i, |i| new_list(i, members));
                        call(i, &f.clone(), &[v, group])
                    }
                    None => Ok(kept(i, |i| crate::linq::new_grouping(i, v, members, self.of))),
                }
                .map(Some);
            }
            match members {
                Some(m) => (self.item, self.members, self.next) = (v, m, 0),
                None if self.kind == Step::Join => {}
                None if self.kind == Step::RightJoin => return self.row(i, self.outer_default.clone(), v).map(Some),
                None => return self.row(i, v, self.inner_default.clone()).map(Some),
            }
        }
    }
}

/// How many values a reader may leave rooted before it lets go of them.
const UNROOT_AFTER: usize = 4096;

/// A sequence being read by a native.
pub(crate) struct Reader {
    pub(crate) stage: Stage,
    mark: usize,
    folds: bool,
    held: Value,
}

impl Reader {
    pub(crate) fn next(&mut self, i: &mut Interpreter) -> ExecResult<Option<Value>> {
        if self.folds && i.kept() > self.mark + UNROOT_AFTER {
            i.release(self.mark);
            let mut handles = Vec::new();
            self.stage.visit(&mut handles);
            self.held.trace_handles(&mut handles);
            handles.into_iter().for_each(|h| i.keep(Value::Obj(h)));
        }
        self.stage.next(i)
    }

    /// Whoever reads keeps no more of what it has read than `v`, so a sequence
    /// may be longer than memory.
    pub(crate) fn hold(&mut self, v: &Value) {
        self.folds = true;
        self.held = v.clone();
    }
}

/// Reads a sequence as `foreach` does: from its start, one element at a time,
/// and closed afterwards however `f` ends.
pub(crate) fn read<R>(i: &mut Interpreter, source: &Value, f: impl FnOnce(&mut Interpreter, &mut Reader) -> ExecResult<R>) -> ExecResult<R> {
    let mark = i.kept();
    let stage = Stage::over(i, source)?;
    let mut reader = Reader { stage, mark, folds: false, held: Value::Null };
    let outcome = f(i, &mut reader);
    let closed = reader.stage.close(i);
    let outcome = outcome?;
    closed?;
    Ok(outcome)
}

/// All elements of a sequence.
pub(crate) fn all(i: &mut Interpreter, source: &Value) -> ExecResult<Vec<Value>> {
    first(i, source, usize::MAX)
}

/// The first `limit` of them; no more than that is asked for.
pub(crate) fn first(i: &mut Interpreter, source: &Value, limit: usize) -> ExecResult<Vec<Value>> {
    read(i, source, |i, items| {
        // Doubling a vector on the way to four million values needs the old one
        // and the new one at once.
        let mut out = Vec::with_capacity(items.stage.laid_out(i).map_or(0, |(_, _, count)| count.min(limit)));
        items.stage.settle();
        while out.len() < limit {
            let Some(v) = items.next(i)? else { break };
            out.push(v);
        }
        Ok(out)
    })
}

/// Values on their way from one array to another at once.
const PIECE: usize = 1024;

/// All elements of a sequence as an `of[]`.
///
/// A [`Value`] is 24 bytes, so an array of four million bytes that went through
/// a vector of them cost 96 MiB for a copy of four.
pub(crate) fn to_array(i: &mut Interpreter, source: &Value, of: Option<TypeId>) -> ExecResult<Value> {
    read(i, source, |i, items| match items.stage.laid_out(i) {
        Some((array, at, count)) => Ok(array_from(i, of, array, at, count)),
        None => {
            items.stage.settle();
            let mut all = Vec::new();
            while let Some(v) = items.next(i)? {
                all.push(v);
            }
            Ok(array_of(i, of, &all))
        }
    })
}

/// `count` elements of the array `from`, which something else holds, as an
/// `of[]`.
pub(crate) fn array_from(i: &mut Interpreter, of: Option<TypeId>, from: Handle, at: usize, count: usize) -> Value {
    let element = of.unwrap_or(i.loader.core().object);
    let array = i.alloc_array(element, count);
    i.keep(Value::Obj(array));
    if !crate::extras::copy_same_storage(i, from, at, array, 0, count) {
        let mut piece = Vec::with_capacity(PIECE.min(count));
        for start in (0..count).step_by(PIECE) {
            let end = count.min(start + PIECE);
            i.heap.with::<ClrArray, _>(from, |a| piece.extend((start..end).map_while(|n| a.storage.get(at + n))));
            i.heap.with_mut::<ClrArray, _>(array, |a| {
                for (n, v) in piece.drain(..).enumerate() {
                    a.storage.set(start + n, &v);
                }
            });
        }
    }
    Value::Obj(array)
}

/// What a `Walk` keeps between two calls of `MoveNext`. Nothing while one runs.
struct Kept(Option<Stage>);

impl GcObject for Kept {
    fn trace(&self, tracer: &mut Tracer) {
        let mut handles = Vec::new();
        if let Some(stage) = &self.0 {
            stage.visit(&mut handles);
        }
        handles.into_iter().for_each(|h| tracer.edge(h));
    }

    fn type_name(&self) -> &str {
        "a sequence being read"
    }

    rustclr_gc::impl_gc_upcasts!();
}

const WALK_STAGE: usize = 0;
const WALK_CURRENT: usize = 1;

/// The stage of a walk nobody has started, to read it from here instead.
fn taken(i: &mut Interpreter, enumerator: Handle) -> Option<Stage> {
    let ty = i.type_of(enumerator)?;
    if i.loader.registry.ty(ty).name != "Enumerable+Walk`1" {
        return None;
    }
    let kept = field_handle(i, enumerator, WALK_STAGE);
    i.heap.with_mut::<Kept, _>(kept, |k| k.0.take()).flatten()
}

/// The enumerator of a lazy sequence.
pub(crate) fn walk(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    let stage = Stage::over(i, &Value::Obj(this))?;
    let Some(ty) = i.loader.registry.find_type_by_name(WALK) else { return Ok(Some(Value::Null)) };
    let made = i.alloc_object(ty);
    let kept = i.heap.alloc(Kept(Some(stage)));
    set_field(i, made, WALK_STAGE, Value::Obj(kept));
    Ok(Some(told_by(Value::Obj(made), i, this)))
}

pub(crate) fn register(interp: &mut Interpreter) {
    let on = |name: &str, member: &str| -> &'static str { Box::leak(format!("{name}::{member}").into_boxed_str()) };
    for sequence in [SEQUENCE, "System.Linq.OrderedEnumerable`1"] {
        interp.register_native(on(sequence, "GetEnumerator()"), walk);
    }
    interp.register_native(on(WALK, "MoveNext()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let kept = field_handle(i, this, WALK_STAGE);
        let Some(mut stage) = i.heap.with_mut::<Kept, _>(kept, |k| k.0.take()).flatten() else { return Ok(Some(Value::I32(0))) };
        let mut handles = Vec::new();
        stage.visit(&mut handles);
        handles.into_iter().for_each(|h| i.keep(Value::Obj(h)));
        let mut next = stage.next(i);
        if let Ok(None) = next {
            next = stage.close(i).map(|()| None);
        }
        i.heap.with_mut::<Kept, _>(kept, |k| k.0 = Some(stage));
        let next = next?;
        let more = next.is_some();
        set_field(i, this, WALK_CURRENT, next.unwrap_or(Value::Null));
        Ok(Some(Value::I32(more as i32)))
    });
    interp.register_native(on(WALK, "get_Current()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(field(i, this, WALK_CURRENT)))
    });
    interp.register_native(on(WALK, "System.Collections.IEnumerator.get_Current()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (current, element) = (field(i, this, WALK_CURRENT), i.told_argument(this, 0));
        Ok(Some(crate::collections::box_for_object(i, current, element)))
    });
    interp.register_native(on(WALK, "Reset()"), |_, _| {
        Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::NotSupported, "Specified method is not supported."))
    });
    interp.register_native(on(WALK, "Dispose()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let kept = field_handle(i, this, WALK_STAGE);
        let stage = i.heap.with_mut::<Kept, _>(kept, |k| k.0.take()).flatten();
        set_field(i, this, WALK_CURRENT, Value::Null);
        if let Some(mut stage) = stage {
            let mut handles = Vec::new();
            stage.visit(&mut handles);
            handles.into_iter().for_each(|h| i.keep(Value::Obj(h)));
            stage.close(i)?;
        }
        Ok(None)
    });
}

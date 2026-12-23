//! `evaluate`: an expression ([`crate::expr`]) read against a stopped
//! frame. Fields and elements come from the heap; anything that needs code --
//! a getter, a method (instance, static, a struct's), a user-defined
//! operator, `ToString()` of an object in a string concatenation -- runs on
//! the stopped thread through [`DebugCommand::Call`], one call at a time.
//!
//! The tree is evaluated again from the top after every call, with the
//! answers of the calls already made kept by node (`Pending::memo`), so an
//! expression may need any number of calls and each runs exactly once.
//! `&&`, `||` and `?:` skip what they do not need, as C# does.

use super::*;
use crate::expr::{dotted, parse, Binary, CastTo, Lit, Node, Parsed, Unary};
use rustclr_core::types::{Primitive, TypeId};

/// What a node evaluated to.
#[derive(Clone)]
enum Ev {
    /// A value, its declared type when known, and what it was read from
    /// (so an editor can open it as that parent's member).
    Val(Value, Option<TypeSig>, Option<(Value, String)>),
    /// A type an expression names (`Math` in `Math.Max(a, b)`).
    Type(TypeId),
    /// A namespace on the way to a type (`System` in `System.Math`).
    Ns(String),
}

/// Why evaluation stopped before an answer.
pub(super) enum Stop {
    /// Run this call; its answer goes into the memo under `key`.
    Call { key: u32, call: DebugCall, returns: TypeSig },
    Error(String),
}

type R<T> = Result<T, Stop>;

fn err<T>(m: impl Into<String>) -> R<T> {
    Err(Stop::Error(m.into()))
}

/// The type a call's answer was declared to have, and the answer.
type Answer = (Result<Option<Value>, String>, TypeSig);

/// A value as evaluation found it: its declared type when known, and the
/// parent and name it was read from.
pub(super) type Found = (Value, Option<TypeSig>, Option<(Value, String)>);

/// An `evaluate` waiting for its call(s).
pub(super) struct Pending {
    request: Json,
    parsed: Parsed,
    frame: usize,
    /// What `this` and bare names are read from, when it is an object and
    /// not a frame (a `DebuggerDisplay` string).
    this: Option<Value>,
    /// Calls made so far: node key -> (answer, its declared type).
    memo: BTreeMap<u32, Answer>,
    /// The call running now.
    key: u32,
    returns: TypeSig,
}

impl Pending {
    /// `parsed`, to be read with `this` as the object.
    pub(super) fn on(this: Value, parsed: Parsed) -> Self {
        Pending { request: Json::obj(), parsed, frame: 0, this: Some(this), memo: BTreeMap::new(), key: 0, returns: TypeSig::Void }
    }

    pub(super) fn waiting_for(self, key: u32, returns: TypeSig) -> Self {
        Pending { key, returns, ..self }
    }

    pub(super) fn answered(&mut self, result: Result<Option<Value>, String>) {
        self.memo.insert(self.key, (result, self.returns.clone()));
    }
}

/// The memo's key of a `ToString()` made of the whole expression's value.
const WHOLE_TEXT: u32 = u32::MAX;

/// A number as the operators see it.
#[derive(Clone, Copy, PartialEq)]
enum Num {
    /// An integer and whether it is 64-bit (`long`).
    I(i64, bool),
    F(f64),
}

fn num_of(v: &Value) -> Option<Num> {
    Some(match v {
        Value::I32(x) => Num::I(*x as i64, false),
        Value::I64(x) | Value::NativeInt(x) => Num::I(*x, true),
        Value::F(x) => Num::F(*x),
        _ => return None,
    })
}

fn num_value(n: Num) -> Value {
    match n {
        Num::I(x, false) => Value::I32(x as i32),
        Num::I(x, true) => Value::I64(x),
        Num::F(x) => Value::F(x),
    }
}

fn bool_ev(b: bool) -> Ev {
    Ev::Val(Value::I32(b as i32), Some(TypeSig::Boolean), None)
}

fn is_bool(sig: &Option<TypeSig>) -> bool {
    matches!(sig.as_ref().map(|s| s.unwrap_modifiers()), Some(TypeSig::Boolean))
}

pub(super) fn is_char(sig: &Option<TypeSig>) -> bool {
    matches!(sig.as_ref().map(|s| s.unwrap_modifiers()), Some(TypeSig::Char))
}

/// C#'s text for a double: `3`, `1.5`, `NaN`, `-Infinity`.
fn double_text(x: f64) -> String {
    if x.is_nan() {
        String::from("NaN")
    } else if x.is_infinite() {
        String::from(if x > 0.0 { "Infinity" } else { "-Infinity" })
    } else {
        format!("{x}")
    }
}

impl Adapter {
    /// Starts an `evaluate`; it may answer at once or park behind a call.
    pub(super) fn evaluate(&mut self, request: &Json, inspect: &Inspector<'_>) -> Option<DebugCommand> {
        let expression = request.path("arguments.expression").and_then(Json::as_str).unwrap_or("").trim().to_string();
        let frame = request.path("arguments.frameId").and_then(Json::as_i64).unwrap_or(0) as usize;
        self.eval_frame = frame;
        match parse(&expression) {
            Ok(parsed) => {
                let pending = Pending { request: request.clone(), parsed, frame, this: None, memo: BTreeMap::new(), key: 0, returns: TypeSig::Void };
                self.run_evaluate(pending, inspect)
            }
            Err(message) => {
                self.fail(request, &format!("cannot evaluate '{expression}': {message}"));
                None
            }
        }
    }

    fn fail(&self, request: &Json, message: &str) {
        if let Ok(mut wire) = self.wire.lock() {
            wire.fail(request, message);
        }
    }

    /// Evaluates the tree once more (with the calls made so far): answers,
    /// fails, or asks for the next call.
    fn run_evaluate(&mut self, pending: Pending, inspect: &Inspector<'_>) -> Option<DebugCommand> {
        let result = self.node(&pending, pending.parsed.root, inspect);
        match result {
            Ok(Ev::Val(value, sig, parent)) => {
                let (text, type_name, reference) = match (&sig, &parent) {
                    (Some(sig), _) => self.shown_sig(inspect, &value, sig),
                    (None, Some((p, name))) => self.shown(inspect, &value, Some((p, name.as_str()))),
                    _ => self.shown(inspect, &value, None),
                };
                self.answer_rows(pending.request, alloc::vec![Row { name: None, text, type_name, reference, value }], inspect)
            }
            Ok(Ev::Type(t)) => {
                let name = inspect.type_display_name(t);
                self.respond(&pending.request, Json::obj().set("result", Json::str(format!("{{{name}}} (a type)"))).set("variablesReference", Json::num(0.0)));
                None
            }
            Ok(Ev::Ns(ns)) => {
                self.respond(&pending.request, Json::obj().set("result", Json::str(format!("namespace {ns}"))).set("variablesReference", Json::num(0.0)));
                None
            }
            Err(Stop::Error(message)) => {
                self.fail(&pending.request, &message);
                None
            }
            Err(Stop::Call { key, call, returns }) => {
                self.call = Some(call);
                self.pending = Some(pending.waiting_for(key, returns));
                Some(DebugCommand::Call)
            }
        }
    }

    /// Picks up an `evaluate` whose call finished.
    pub(super) fn resume_evaluate(&mut self, inspect: &Inspector<'_>) -> Option<DebugCommand> {
        let mut pending = self.pending.take()?;
        let result = self.call_result.take().unwrap_or_else(|| Err(String::from("the call did not run")));
        pending.answered(result);
        self.eval_frame = pending.frame;
        self.run_evaluate(pending, inspect)
    }

    /// The whole expression's value.
    pub(super) fn root_value(&self, p: &Pending, inspect: &Inspector<'_>) -> R<Found> {
        match self.node(p, p.parsed.root, inspect)? {
            Ev::Val(v, sig, parent) => Ok((v, sig, parent)),
            Ev::Type(t) => err(format!("'{}' is a type, not a value", inspect.type_display_name(t))),
            Ev::Ns(ns) => err(format!("'{ns}' is a namespace, not a value")),
        }
    }

    /// What `to_string` answers for `value`.
    pub(super) fn call_text(&self, p: &Pending, to_string: MethodId, value: &Value, inspect: &Inspector<'_>) -> R<Option<String>> {
        match self.call(p, WHOLE_TEXT, to_string, alloc::vec![receiver(value, inspect)], inspect)? {
            Ev::Val(v, _, _) => Ok(inspect.string_text(&v)),
            _ => Ok(None),
        }
    }

    /// The object an expression is read in, and the class whose statics it
    /// sees: a display string's object, else the frame's.
    fn context(&self, p: &Pending, inspect: &Inspector<'_>) -> R<(Option<Value>, Option<TypeId>)> {
        if let Some(this) = &p.this {
            return Ok((Some(this.clone()), inspect.runtime_type(this)));
        }
        let frame = self.frames.get(p.frame).ok_or_else(|| Stop::Error(String::from("no frame")))?;
        let this = frame.arguments.iter().find(|(n, _)| n == "this").map(|(_, v)| v.clone());
        Ok((this, Some(inspect.declaring_type(frame.method))))
    }

    /// A call's answer from the memo, or a request to make it.
    fn call(&self, p: &Pending, key: u32, method: MethodId, args: Vec<Value>, inspect: &Inspector<'_>) -> R<Ev> {
        match p.memo.get(&key) {
            Some((Ok(Some(v)), returns)) => Ok(Ev::Val(v.clone(), Some(returns.clone()), None)),
            Some((Ok(None), _)) => Ok(Ev::Val(Value::Null, Some(TypeSig::Void), None)),
            Some((Err(message), _)) => err(format!("the call threw: {message}")),
            None => Err(Stop::Call { key, call: DebugCall { method, args }, returns: inspect.return_type(method).clone() }),
        }
    }

    fn val(&self, p: &Pending, n: usize, inspect: &Inspector<'_>) -> R<(Value, Option<TypeSig>)> {
        match self.node(p, n, inspect)? {
            Ev::Val(v, sig, _) => Ok((v, sig)),
            Ev::Type(t) => err(format!("'{}' is a type, not a value", inspect.type_display_name(t))),
            Ev::Ns(ns) => err(format!("'{ns}' is a namespace, not a value")),
        }
    }

    fn truthy(&self, p: &Pending, n: usize, inspect: &Inspector<'_>) -> R<bool> {
        match self.val(p, n, inspect)? {
            (Value::I32(x), sig) if is_bool(&sig) => Ok(x != 0),
            (Value::I32(x), None) => Ok(x != 0),
            _ => err("a condition must be a bool"),
        }
    }

    fn node(&self, p: &Pending, n: usize, inspect: &Inspector<'_>) -> R<Ev> {
        let key = (n as u32) * 4;
        match &p.parsed.nodes[n] {
            Node::Lit(l) => Ok(match l {
                Lit::Int(v) => Ev::Val(Value::I32(*v as i32), None, None),
                Lit::Long(v) => Ev::Val(Value::I64(*v), None, None),
                Lit::Double(v) => Ev::Val(Value::F(*v), None, None),
                Lit::Str(s) => Ev::Val(inspect.alloc_string(s), Some(TypeSig::String), None),
                Lit::Char(c) => Ev::Val(Value::I32(*c as i32), Some(TypeSig::Char), None),
                Lit::Bool(b) => bool_ev(*b),
                Lit::Null => Ev::Val(Value::Null, None, None),
            }),
            Node::This => match self.context(p, inspect)?.0 {
                Some(this) => Ok(Ev::Val(this, None, None)),
                None => err("a static method has no 'this'"),
            },
            Node::Name(name) => self.name(p, key, name, inspect),
            Node::Member(base, name) => {
                // a dotted name may be a type or a namespace (`System.Math`)
                let base_ev = match self.node(p, *base, inspect) {
                    Ok(ev) => ev,
                    Err(Stop::Error(e)) => {
                        if let Some(path) = dotted(&p.parsed, n) {
                            if let Some(t) = inspect.find_type(&path) {
                                return Ok(Ev::Type(t));
                            }
                            if inspect.is_namespace(&path) {
                                return Ok(Ev::Ns(path));
                            }
                        }
                        return Err(Stop::Error(e));
                    }
                    Err(call) => return Err(call),
                };
                self.member(p, key, base_ev, name, inspect)
            }
            Node::Index(base, index) => {
                let (value, _) = self.val(p, *base, inspect)?;
                let i = match self.val(p, *index, inspect)?.0 {
                    Value::I32(i) if i >= 0 => i as usize,
                    Value::I64(i) if i >= 0 => i as usize,
                    _ => return err("an index must be a non-negative integer"),
                };
                let element = inspect.element(&value, i).ok_or_else(|| Stop::Error(format!("no element [{i}]")))?;
                Ok(Ev::Val(element, None, Some((value, format!("[{i}]")))))
            }
            Node::Call(target, name, args) => self.call_node(p, key, *target, name, args, inspect),
            Node::Unary(op, x) => self.unary(p, key, *op, *x, inspect),
            Node::Binary(op, l, r) => self.binary(p, key, *op, *l, *r, inspect),
            Node::Cond(c, a, b) => {
                if self.truthy(p, *c, inspect)? {
                    self.node(p, *a, inspect)
                } else {
                    self.node(p, *b, inspect)
                }
            }
            Node::Cast(to, x) => {
                let (v, sig) = self.val(p, *x, inspect)?;
                cast(*to, &v, &sig)
            }
        }
    }

    /// A bare name: a local, an argument, a member of `this`, a static of
    /// the frame's class, a type, a namespace.
    fn name(&self, p: &Pending, key: u32, name: &str, inspect: &Inspector<'_>) -> R<Ev> {
        if let (None, Some(frame)) = (&p.this, self.frames.get(p.frame)) {
            if let Some(i) = frame.locals.iter().position(|(n, _)| n == name) {
                let sig = inspect.local_types(frame.method).get(i).cloned();
                return Ok(Ev::Val(frame.locals[i].1.clone(), sig, None));
            }
            if let Some(i) = frame.arguments.iter().position(|(n, _)| n == name) {
                return Ok(Ev::Val(frame.arguments[i].1.clone(), argument_type(inspect, frame.method, i), None));
            }
        }
        let (this, own) = self.context(p, inspect)?;
        if let Some(this) = this {
            match self.member(p, key, Ev::Val(this, None, None), name, inspect) {
                // a getter that threw is the answer; no such member is not
                Err(Stop::Error(message)) if message.starts_with("the call threw") => return Err(Stop::Error(message)),
                Err(Stop::Error(_)) => {}
                other => return other,
            }
        }
        if let Some(own) = own {
            match self.member(p, key, Ev::Type(own), name, inspect) {
                Err(Stop::Error(_)) => {}
                other => return other,
            }
        }
        if let Some(t) = inspect.find_type(name) {
            return Ok(Ev::Type(t));
        }
        if inspect.is_namespace(name) {
            return Ok(Ev::Ns(String::from(name)));
        }
        if let Some(this) = &p.this {
            let of = inspect.runtime_type(this).map(|t| inspect.type_display_name(t)).unwrap_or_default();
            return err(format!("'{name}' is not a member of {of} or a type"));
        }
        err(format!("'{name}' is not a local, an argument, a member of this or a type"))
    }

    /// `base.name` without a call: a field, an auto-property, `Length`, a
    /// computed property (its getter runs), a static of a type, a nested
    /// type or the next part of a namespace.
    fn member(&self, p: &Pending, key: u32, base: Ev, name: &str, inspect: &Inspector<'_>) -> R<Ev> {
        match base {
            Ev::Ns(ns) => {
                let path = format!("{ns}.{name}");
                if let Some(t) = inspect.find_type(&path) {
                    return Ok(Ev::Type(t));
                }
                if inspect.is_namespace(&path) {
                    return Ok(Ev::Ns(path));
                }
                err(format!("no type or namespace '{path}'"))
            }
            Ev::Type(t) => {
                if let Some((v, ty)) = inspect.static_field(t, name) {
                    let sig = match inspect.primitive_of(ty) {
                        Some(Primitive::Boolean) => Some(TypeSig::Boolean),
                        Some(Primitive::Char) => Some(TypeSig::Char),
                        _ => None,
                    };
                    return Ok(Ev::Val(v, sig, None));
                }
                if let Some(getter) = inspect.methods_named(t, &format!("get_{name}"), 0, true).first() {
                    return self.call(p, key, *getter, Vec::new(), inspect);
                }
                let nested = format!("{}.{}", inspect.type_display_name(t), name);
                if let Some(n) = inspect.find_type(&nested) {
                    return Ok(Ev::Type(n));
                }
                err(format!("'{}' has no static member '{name}'", inspect.type_display_name(t)))
            }
            Ev::Val(value, _, _) => {
                if matches!(value, Value::Null) || matches!(value, Value::Obj(h) if h.is_null()) {
                    return err(format!("NullReferenceException: '.{name}' of null"));
                }
                if let Some(v) = inspect.member(&value, name) {
                    return Ok(Ev::Val(v, None, Some((value, String::from(name)))));
                }
                if let Some(getter) = inspect.find_instance_method(&value, &format!("get_{name}"), 0) {
                    let this = receiver(&value, inspect);
                    return self.call(p, key, getter, alloc::vec![this], inspect);
                }
                err(format!("no member '{name}'"))
            }
        }
    }

    fn call_node(&self, p: &Pending, key: u32, target: Option<usize>, name: &str, args: &[usize], inspect: &Inspector<'_>) -> R<Ev> {
        let mut values = Vec::with_capacity(args.len());
        for a in args {
            values.push(self.val(p, *a, inspect)?);
        }
        // `Helper(x)` inside a class: an instance method of `this`, else a static of the class
        let (receiver_value, ty, is_static) = match target {
            None => {
                let (this, own) = self.context(p, inspect)?;
                let Some(own) = own else { return err(format!("no method '{name}'")) };
                match this {
                    Some(t) if !inspect.methods_named(inspect.runtime_type(&t).unwrap_or(own), name, args.len(), false).is_empty() => {
                        let rt = inspect.runtime_type(&t).unwrap_or(own);
                        (Some(t), rt, false)
                    }
                    _ => (None, own, true),
                }
            }
            Some(t) => match self.node(p, t, inspect).or_else(|e| match e {
                // `System.Math.Max`: the target is a dotted type name
                Stop::Error(m) => dotted(&p.parsed, t)
                    .and_then(|path| inspect.find_type(&path))
                    .map(Ev::Type)
                    .ok_or(Stop::Error(m)),
                call => Err(call),
            })? {
                Ev::Type(t) => (None, t, true),
                Ev::Ns(ns) => return err(format!("'{ns}.{name}' is not a method")),
                Ev::Val(v, sig, _) => {
                    if matches!(v, Value::Null) || matches!(v, Value::Obj(h) if h.is_null()) {
                        return err(format!("NullReferenceException: '.{name}()' on null"));
                    }
                    match inspect.runtime_type(&v) {
                        Some(rt) => (Some(v), rt, false),
                        None if name == "ToString" && args.is_empty() => {
                            // a primitive or an array: the text an editor shows
                            let text = primitive_text(&v, &sig, inspect);
                            return Ok(Ev::Val(inspect.alloc_string(&text), Some(TypeSig::String), None));
                        }
                        None => return err(format!("'{name}' cannot be called on a value like this")),
                    }
                }
            },
        };
        let candidates = inspect.methods_named(ty, name, values.len(), is_static);
        let candidates = if candidates.is_empty() && !is_static && target.is_none() {
            inspect.methods_named(ty, name, values.len(), true)
        } else {
            candidates
        };
        let Some((method, converted)) = best_overload(&candidates, &values, inspect) else {
            if candidates.is_empty() {
                return err(format!(
                    "no {}method '{name}' taking {} argument(s) on {}",
                    if is_static { "static " } else { "" },
                    values.len(),
                    inspect.type_display_name(ty)
                ));
            }
            return err(format!("no overload of '{name}' takes these arguments"));
        };
        let mut call_args = Vec::new();
        if inspect.has_this(method) {
            match receiver_value {
                Some(r) => call_args.push(receiver(&r, inspect)),
                None => return err(format!("'{name}' needs an instance")),
            }
        }
        call_args.extend(converted);
        self.call(p, key, method, call_args, inspect)
    }

    fn unary(&self, p: &Pending, key: u32, op: Unary, x: usize, inspect: &Inspector<'_>) -> R<Ev> {
        let (v, sig) = self.val(p, x, inspect)?;
        if op == Unary::Not {
            if is_bool(&sig) {
                if let Value::I32(b) = v {
                    return Ok(bool_ev(b == 0));
                }
            }
        }
        if let Some(num) = num_of(&v) {
            let r = match (op, num) {
                (Unary::Plus, n) => n,
                (Unary::Neg, Num::I(a, wide)) => Num::I(if wide { a.wrapping_neg() } else { (a as i32).wrapping_neg() as i64 }, wide),
                (Unary::Neg, Num::F(a)) => Num::F(-a),
                (Unary::Complement, Num::I(a, wide)) => Num::I(if wide { !a } else { !(a as i32) as i64 }, wide),
                _ => return err("'!' needs a bool, '~' an integer"),
            };
            return Ok(Ev::Val(num_value(r), None, None));
        }
        let name = match op {
            Unary::Neg => "op_UnaryNegation",
            Unary::Plus => "op_UnaryPlus",
            Unary::Not => "op_LogicalNot",
            Unary::Complement => "op_OnesComplement",
        };
        if let Some(t) = inspect.runtime_type(&v) {
            if let Some((m, args)) = best_overload(&inspect.methods_named(t, name, 1, true), &[(v.clone(), sig)], inspect) {
                return self.call(p, key + 1, m, args, inspect);
            }
        }
        err(format!("the operator is not defined for this value ({name})"))
    }

    fn binary(&self, p: &Pending, key: u32, op: Binary, l: usize, r: usize, inspect: &Inspector<'_>) -> R<Ev> {
        if op == Binary::AndAlso || op == Binary::OrElse {
            let a = self.truthy(p, l, inspect)?;
            if a == (op == Binary::OrElse) {
                return Ok(bool_ev(a));
            }
            return Ok(bool_ev(self.truthy(p, r, inspect)?));
        }
        let (a, sa) = self.val(p, l, inspect)?;
        let (b, sb) = self.val(p, r, inspect)?;
        let a_str = inspect.string_text(&a);
        let b_str = inspect.string_text(&b);
        // string concatenation: the other side's text (an object's ToString)
        if op == Binary::Add && (a_str.is_some() || b_str.is_some()) {
            let left = match a_str {
                Some(t) => t,
                None => self.text_of(p, key + 2, &a, &sa, inspect)?,
            };
            let right = match b_str {
                Some(t) => t,
                None => self.text_of(p, key + 3, &b, &sb, inspect)?,
            };
            return Ok(Ev::Val(inspect.alloc_string(&(left + &right)), Some(TypeSig::String), None));
        }
        if matches!(op, Binary::Eq | Binary::Ne) && (a_str.is_some() || b_str.is_some() || is_null(&a) || is_null(&b)) {
            let same = match (&a_str, &b_str) {
                (Some(x), Some(y)) => x == y,
                _ if is_null(&a) || is_null(&b) => is_null(&a) && is_null(&b),
                _ => false,
            };
            return Ok(bool_ev(same == (op == Binary::Eq)));
        }
        // bools: & | ^ == != work on them as on bits
        if is_bool(&sa) && is_bool(&sb) {
            if let (Value::I32(x), Value::I32(y)) = (&a, &b) {
                let (x, y) = (*x != 0, *y != 0);
                let r = match op {
                    Binary::And => x & y,
                    Binary::Or => x | y,
                    Binary::Xor => x ^ y,
                    Binary::Eq => x == y,
                    Binary::Ne => x != y,
                    _ => return err("this operator does not apply to bools"),
                };
                return Ok(bool_ev(r));
            }
        }
        if let (Some(x), Some(y)) = (num_of(&a), num_of(&b)) {
            let _ = (is_char(&sa), is_char(&sb)); // chars take part as their code, as in C#
            return arith(op, x, y);
        }
        // a user-defined operator on either operand's type
        let name = op.operator_method();
        for v in [&a, &b] {
            let Some(t) = inspect.runtime_type(v) else { continue };
            let found = inspect.methods_named(t, name, 2, true);
            if let Some((m, args)) = best_overload(&found, &[(a.clone(), sa.clone()), (b.clone(), sb.clone())], inspect) {
                return self.call(p, key + 1, m, args, inspect);
            }
        }
        if matches!(op, Binary::Eq | Binary::Ne) {
            // reference equality (structs: no operator defined)
            let same = match (&a, &b) {
                (Value::Obj(x), Value::Obj(y)) => x == y,
                _ => return err("== between these values needs an operator the type does not define"),
            };
            return Ok(bool_ev(same == (op == Binary::Eq)));
        }
        err(format!("the operator is not defined for these values ({name})"))
    }

    /// The text `value` has in a string concatenation.
    fn text_of(&self, p: &Pending, key: u32, value: &Value, sig: &Option<TypeSig>, inspect: &Inspector<'_>) -> R<String> {
        if is_null(value) {
            return Ok(String::new());
        }
        if inspect.runtime_type(value).is_none() || matches!(value, Value::I32(_) | Value::I64(_) | Value::F(_) | Value::NativeInt(_)) {
            return Ok(primitive_text(value, sig, inspect));
        }
        let Some(m) = inspect.find_instance_method(value, "ToString", 0) else {
            return Ok(inspect.describe(value).text);
        };
        match self.call(p, key, m, alloc::vec![receiver(value, inspect)], inspect)? {
            Ev::Val(v, _, _) => Ok(inspect.string_text(&v).unwrap_or_default()),
            _ => Ok(String::new()),
        }
    }
}

pub(super) fn is_null(v: &Value) -> bool {
    matches!(v, Value::Null) || matches!(v, Value::Obj(h) if h.is_null())
}

/// `this` for a call on `value`: a struct goes through a box.
fn receiver(value: &Value, inspect: &Inspector<'_>) -> Value {
    inspect.struct_this(value).unwrap_or_else(|| value.clone())
}

/// A primitive's text as C# writes it (`True`, `'a'` as `a`, `1.5`).
fn primitive_text(v: &Value, sig: &Option<TypeSig>, inspect: &Inspector<'_>) -> String {
    match v {
        Value::I32(x) if is_bool(sig) => String::from(if *x != 0 { "True" } else { "False" }),
        Value::I32(x) if is_char(sig) => char::from_u32(*x as u32).map(String::from).unwrap_or_default(),
        Value::I32(x) => format!("{x}"),
        Value::I64(x) | Value::NativeInt(x) => format!("{x}"),
        Value::F(x) => double_text(*x),
        other => inspect.describe(other).text,
    }
}

fn arith(op: Binary, x: Num, y: Num) -> R<Ev> {
    use Binary::*;
    let float = matches!(x, Num::F(_)) || matches!(y, Num::F(_));
    if float {
        let f = |n: Num| match n {
            Num::F(v) => v,
            Num::I(v, _) => v as f64,
        };
        let (a, b) = (f(x), f(y));
        return Ok(match op {
            Add => Ev::Val(Value::F(a + b), None, None),
            Sub => Ev::Val(Value::F(a - b), None, None),
            Mul => Ev::Val(Value::F(a * b), None, None),
            Div => Ev::Val(Value::F(a / b), None, None),
            Rem => Ev::Val(Value::F(a % b), None, None),
            Lt => bool_ev(a < b),
            Gt => bool_ev(a > b),
            Le => bool_ev(a <= b),
            Ge => bool_ev(a >= b),
            Eq => bool_ev(a == b),
            Ne => bool_ev(a != b),
            _ => return err("this operator needs integers"),
        });
    }
    let (Num::I(a, wa), Num::I(b, wb)) = (x, y) else { unreachable!() };
    let wide = wa || wb;
    let fit = |v: i64| if wide { Num::I(v, true) } else { Num::I(v as i32 as i64, false) };
    let r = match op {
        Add => fit(a.wrapping_add(b)),
        Sub => fit(a.wrapping_sub(b)),
        Mul => fit(if wide { a.wrapping_mul(b) } else { (a as i32).wrapping_mul(b as i32) as i64 }),
        Div | Rem => {
            if b == 0 {
                return err("DivideByZeroException: attempted to divide by zero");
            }
            let v = if wide {
                if op == Div { a.wrapping_div(b) } else { a.wrapping_rem(b) }
            } else if op == Div {
                (a as i32).wrapping_div(b as i32) as i64
            } else {
                (a as i32).wrapping_rem(b as i32) as i64
            };
            fit(v)
        }
        // the shift count is masked to the left operand's width, as in C#
        Shl => {
            if wa { Num::I(a.wrapping_shl((b & 63) as u32), true) } else { Num::I(((a as i32).wrapping_shl((b & 31) as u32)) as i64, false) }
        }
        Shr => {
            if wa { Num::I(a.wrapping_shr((b & 63) as u32), true) } else { Num::I(((a as i32).wrapping_shr((b & 31) as u32)) as i64, false) }
        }
        And => fit(a & b),
        Or => fit(a | b),
        Xor => fit(a ^ b),
        Lt => return Ok(bool_ev(a < b)),
        Gt => return Ok(bool_ev(a > b)),
        Le => return Ok(bool_ev(a <= b)),
        Ge => return Ok(bool_ev(a >= b)),
        Eq => return Ok(bool_ev(a == b)),
        Ne => return Ok(bool_ev(a != b)),
        AndAlso | OrElse => unreachable!(),
    };
    Ok(Ev::Val(num_value(r), None, None))
}

fn cast(to: CastTo, v: &Value, sig: &Option<TypeSig>) -> R<Ev> {
    if to == CastTo::Bool {
        return if is_bool(sig) { Ok(Ev::Val(v.clone(), Some(TypeSig::Boolean), None)) } else { err("only a bool converts to bool") };
    }
    let Some(n) = num_of(v) else { return err("only numbers and chars convert to a number") };
    let as_i = |n: Num| match n {
        Num::I(x, _) => x,
        Num::F(f) => f as i64,
    };
    Ok(match to {
        CastTo::Int => Ev::Val(Value::I32(as_i(n) as i32), None, None),
        CastTo::UInt => Ev::Val(Value::I32(as_i(n) as u32 as i32), None, None),
        CastTo::Short => Ev::Val(Value::I32(as_i(n) as i16 as i32), None, None),
        CastTo::Byte => Ev::Val(Value::I32(as_i(n) as u8 as i32), None, None),
        CastTo::Char => Ev::Val(Value::I32(as_i(n) as u16 as i32), Some(TypeSig::Char), None),
        CastTo::Long | CastTo::ULong => Ev::Val(Value::I64(as_i(n)), None, None),
        CastTo::Double => Ev::Val(Value::F(match n {
            Num::I(x, _) => x as f64,
            Num::F(f) => f,
        }), None, None),
        CastTo::Float => Ev::Val(Value::F(match n {
            Num::I(x, _) => x as f32 as f64,
            Num::F(f) => f as f32 as f64,
        }), None, None),
        CastTo::Bool => unreachable!(),
    })
}

/// How well `value` fits a parameter declared `param`: `Some(2)` exactly,
/// `Some(1)` with a conversion, `None` not at all; and the value to pass.
fn fit(value: &Value, sig: &Option<TypeSig>, param: &TypeSig, inspect: &Inspector<'_>) -> Option<(u8, Value)> {
    let param = param.unwrap_modifiers();
    let num = num_of(value);
    match param {
        TypeSig::Boolean => is_bool(sig).then(|| (2, value.clone())),
        TypeSig::Char => match value {
            Value::I32(_) if is_char(sig) => Some((2, value.clone())),
            _ => None,
        },
        TypeSig::I1 | TypeSig::U1 | TypeSig::I2 | TypeSig::U2 | TypeSig::I4 | TypeSig::U4 => match num {
            Some(Num::I(x, false)) if !is_bool(sig) => Some((if matches!(param, TypeSig::I4) { 2 } else { 1 }, Value::I32(x as i32))),
            _ => None,
        },
        TypeSig::I8 | TypeSig::U8 => match num {
            Some(Num::I(x, wide)) if !is_bool(sig) => Some((if wide { 2 } else { 1 }, Value::I64(x))),
            _ => None,
        },
        TypeSig::IntPtr | TypeSig::UIntPtr => match num {
            Some(Num::I(x, _)) => Some((1, Value::NativeInt(x))),
            _ => None,
        },
        TypeSig::R4 | TypeSig::R8 => match num {
            Some(Num::F(f)) => Some((2, Value::F(f))),
            Some(Num::I(x, _)) if !is_bool(sig) => Some((1, Value::F(x as f64))),
            _ => None,
        },
        TypeSig::String => {
            if inspect.string_text(value).is_some() || is_null(value) {
                Some((2, value.clone()))
            } else {
                None
            }
        }
        TypeSig::Object => match value {
            Value::Obj(_) | Value::Null => Some((1, value.clone())),
            _ => {
                // box a primitive or a struct
                let ty = match (value, sig.as_ref().map(|s| s.unwrap_modifiers())) {
                    (Value::Struct(s), _) => Some(s.type_id),
                    (Value::I32(_), Some(TypeSig::Boolean)) => inspect.find_type("System.Boolean"),
                    (Value::I32(_), Some(TypeSig::Char)) => inspect.find_type("System.Char"),
                    (Value::I32(_), _) => inspect.find_type("System.Int32"),
                    (Value::I64(_), _) => inspect.find_type("System.Int64"),
                    (Value::F(_), _) => inspect.find_type("System.Double"),
                    _ => None,
                }?;
                Some((1, inspect.box_as(value, ty)))
            }
        },
        TypeSig::ValueType(_) | TypeSig::GenericInst { is_value_type: true, .. } => match value {
            Value::Struct(_) => Some((1, value.clone())),
            _ => None,
        },
        TypeSig::Class(_) | TypeSig::SzArray(_) | TypeSig::Array { .. } | TypeSig::GenericInst { .. } => match value {
            Value::Obj(_) | Value::Null => Some((1, value.clone())),
            _ => None,
        },
        TypeSig::Var(_) | TypeSig::MVar(_) => Some((1, value.clone())),
        _ => None,
    }
}

/// The overload whose parameters take `values` best (exact matches count
/// most), with the values converted for it.
fn best_overload(candidates: &[MethodId], values: &[(Value, Option<TypeSig>)], inspect: &Inspector<'_>) -> Option<(MethodId, Vec<Value>)> {
    let mut best: Option<(u32, MethodId, Vec<Value>)> = None;
    'next: for m in candidates {
        let params = inspect.parameters(*m);
        if params.len() != values.len() {
            continue;
        }
        let mut score = 0u32;
        let mut converted = Vec::with_capacity(values.len());
        for ((v, sig), param) in values.iter().zip(params) {
            let Some((s, value)) = fit(v, sig, param, inspect) else { continue 'next };
            score += s as u32;
            converted.push(value);
        }
        if best.as_ref().is_none_or(|(b, _, _)| score > *b) {
            best = Some((score, *m, converted));
        }
    }
    best.map(|(_, m, v)| (m, v))
}

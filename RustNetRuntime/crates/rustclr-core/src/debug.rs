//! Debugger hooks: stopping, stepping, and looking at a stopped program.
//!
//! This is the runtime half of what an editor needs. It does not speak any
//! protocol and knows nothing about VSCode or Rider — it exposes the three
//! things a debug adapter cannot implement for itself, because they need to be
//! *inside* the interpreter:
//!
//! 1. **Stopping** at a chosen instruction, before it runs.
//! 2. **Stepping**, which is a question about frame depth as much as position.
//! 3. **Looking**, at frames and at the values in them.
//!
//! # Why a trait rather than a channel
//!
//! A debugger is consulted synchronously, while the program is stopped and its
//! frames are intact. That is the whole point: a snapshot copied out and
//! inspected later would describe a program that has moved on. So the hook
//! borrows the frames and returns what to do next, and the interpreter does not
//! resume until it answers.
//!
//! # What it costs when nothing is attached
//!
//! One `Option::is_none` per instruction. The location is not built, the
//! breakpoint set is not consulted, and no frames are described — a program run
//! without a debugger pays a branch that predicts perfectly.

use crate::types::MethodId;
use crate::value::Value;
use alloc::boxed::Box;
use alloc::collections::BTreeSet;
use alloc::string::String;
use alloc::vec::Vec;

/// Somewhere a program can be stopped: an instruction of a method.
///
/// IL offset rather than instruction index, because an offset is what metadata
/// speaks and what a portable PDB maps to a source line. An index would be an
/// internal detail leaking into an external interface.
pub type Breakpoint = (MethodId, u32);

/// Breakpoints currently set.
///
/// A sorted set rather than a hash set so that the per-instruction check is a
/// binary search over a small structure with no hashing, and so the collection
/// works without `std`.
#[derive(Default, Debug, Clone)]
pub struct Breakpoints {
    at: BTreeSet<Breakpoint>,
}

impl Breakpoints {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn add(&mut self, method: MethodId, il_offset: u32) {
        self.at.insert((method, il_offset));
    }

    pub fn remove(&mut self, method: MethodId, il_offset: u32) {
        self.at.remove(&(method, il_offset));
    }

    /// Removes every breakpoint in `method`, which is what an editor does when
    /// the breakpoints for a file are replaced wholesale.
    pub fn clear_method(&mut self, method: MethodId) {
        self.at.retain(|(m, _)| *m != method);
    }

    pub fn clear(&mut self) {
        self.at.clear();
    }

    pub fn is_empty(&self) -> bool {
        self.at.is_empty()
    }

    pub fn len(&self) -> usize {
        self.at.len()
    }

    #[inline]
    pub fn contains(&self, method: MethodId, il_offset: u32) -> bool {
        self.at.contains(&(method, il_offset))
    }

    pub fn iter(&self) -> impl Iterator<Item = &Breakpoint> {
        self.at.iter()
    }
}

/// Why the program stopped.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum StopReason {
    /// The first instruction of the first method, before anything runs.
    Entry,
    /// A breakpoint was set here.
    Breakpoint,
    /// A step finished.
    Step,
    /// The debugger asked for a stop while the program ran
    /// ([`Debugger::pause_requested`]): an editor's pause button, or an
    /// adapter that has a request to answer.
    Pause,
}

/// What the debugger wants to happen next.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum DebugCommand {
    /// Run until the next breakpoint, if any.
    Run,
    /// Stop at the very next instruction, wherever it is — including the first
    /// instruction of a method this one calls.
    StepInto,
    /// Stop at the next instruction in this frame or a caller, stepping *over*
    /// anything this instruction calls.
    StepOver,
    /// Run until this frame returns, then stop in the caller.
    StepOut,
    /// Stop debugging; the program runs to completion with no further hooks.
    Detach,
    /// Run [`Debugger::take_call`] while the program stays stopped, hand the
    /// result to [`Debugger::call_finished`], then ask [`Debugger::stopped`]
    /// again at the same place. How an editor's `evaluate` reads a property
    /// through its getter or calls `ToString()`.
    Call,
}

/// A method a debugger wants run while the program is stopped: a getter, a
/// `ToString()`, a method an editor's expression names. `args[0]` is `this`
/// for an instance method.
#[derive(Debug, Clone)]
pub struct DebugCall {
    pub method: MethodId,
    pub args: Vec<Value>,
}

/// How many instructions a [`DebugCall`] may run before it is abandoned: a
/// getter that loops must not hang the debugger with it.
pub const CALL_INSTRUCTION_BUDGET: u64 = 20_000_000;

/// One frame of a stopped program.
///
/// The values are borrowed, not copied: a debugger reads them while the program
/// is stopped, which is the only time they mean anything.
pub struct DebugFrame<'a> {
    pub method: MethodId,
    /// Qualified name, for a debugger that would otherwise have to reach into
    /// the loader to render a stack.
    pub method_name: &'a str,
    /// IL offset of the instruction *about to run*, not the one that ran.
    pub il_offset: u32,
    pub arguments: &'a [Value],
    pub locals: &'a [Value],
    /// The evaluation stack. Rarely interesting to a user and always
    /// interesting when something is wrong with the runtime itself.
    pub stack: &'a [Value],
}

/// What a debugger may change while the program is stopped.
///
/// Passed separately from the frames because it is the *mutable* half: Rust
/// will hand out both at once only because they are different fields, and
/// saying so in the signature is what makes that safe rather than incidental.
pub struct DebugControl<'a> {
    pub breakpoints: &'a mut Breakpoints,
    /// Reads the heap and the type registry, to look inside what the frames'
    /// values point at.
    pub inspect: Inspector<'a>,
}

/// Looks inside values while the program is stopped: an object's fields, an
/// array's elements, a string's text, a boxed or struct value.
///
/// It runs no managed code itself: a property is read through its backing
/// field. A getter, a `ToString()` or a method an editor names runs through
/// [`DebugCommand::Call`], which the interpreter performs between stops.
#[derive(Clone, Copy)]
pub struct Inspector<'a> {
    pub heap: &'a rustclr_gc::SharedHeap,
    pub registry: &'a crate::types::TypeRegistry,
    /// For static fields (`Program.count` in an editor's expression); `None`
    /// where only the heap and the types are at hand.
    pub statics: Option<&'a crate::loader::Loader>,
}

/// A value as a debugger shows it.
pub struct Described {
    /// The value in one line: `42`, `"text"`, `{Point}`, `Int32[3]`.
    pub text: String,
    /// The type's name, when known.
    pub type_name: String,
    /// What it holds, for an editor to expand: fields, elements.
    pub children: Vec<(String, Value)>,
}

/// How a primitive-typed slot reads (a bool and a char are `I32` on the
/// evaluation stack).
#[derive(Clone, Copy, PartialEq)]
enum Shown {
    Plain,
    Bool,
    Char,
}

/// The most elements of an array an editor is handed at once.
pub const MAX_ELEMENTS: usize = 200;

impl<'a> Inspector<'a> {
    /// A type, if the id names one (a field whose type was never loaded
    /// carries a placeholder id).
    fn ty(&self, ty: crate::types::TypeId) -> Option<&crate::types::RuntimeType> {
        (ty.index() < self.registry.type_count()).then(|| self.registry.ty(ty))
    }

    fn type_name(&self, ty: crate::types::TypeId) -> String {
        let Some(t) = self.ty(ty) else { return String::new() };
        // A generic's arity marker (`List`1`) is noise to a reader.
        String::from(t.name.split('`').next().unwrap_or(&t.name))
    }

    fn shown(&self, ty: crate::types::TypeId) -> Shown {
        match self.ty(ty).and_then(|t| t.primitive) {
            Some(crate::types::Primitive::Boolean) => Shown::Bool,
            Some(crate::types::Primitive::Char) => Shown::Char,
            _ => Shown::Plain,
        }
    }

    /// `value`, described.
    pub fn describe(&self, value: &Value) -> Described {
        self.describe_as(value, Shown::Plain)
    }

    /// `value` read as a slot of type `ty` (a field's, an element's).
    pub fn describe_typed(&self, value: &Value, ty: crate::types::TypeId) -> Described {
        self.describe_as(value, self.shown(ty))
    }

    fn scalar(value: &Value, shown: Shown) -> Option<String> {
        Some(match (value, shown) {
            (Value::Null, _) => String::from("null"),
            (Value::I32(v), Shown::Bool) => String::from(if *v != 0 { "true" } else { "false" }),
            (Value::I32(v), Shown::Char) => match char::from_u32(*v as u32) {
                Some(c) if !c.is_control() => alloc::format!("'{c}'"),
                _ => alloc::format!("'\\u{:04x}'", *v as u32),
            },
            (Value::I32(v), _) => alloc::format!("{v}"),
            (Value::I64(v), _) | (Value::NativeInt(v), _) => alloc::format!("{v}"),
            (Value::F(v), _) => alloc::format!("{v}"),
            _ => return None,
        })
    }

    fn describe_as(&self, value: &Value, shown: Shown) -> Described {
        let plain = |text: String| Described { text, type_name: String::new(), children: Vec::new() };
        if let Some(text) = Self::scalar(value, shown) {
            return plain(text);
        }
        match value {
            Value::Struct(s) => {
                let name = self.type_name(s.type_id);
                Described { text: alloc::format!("{{{name}}}"), type_name: name, children: self.fields_of(s.type_id, &s.fields) }
            }
            Value::Obj(handle) => self.describe_object(*handle),
            Value::FnPtr(m, _) => plain(alloc::format!("&{}", self.registry.method(*m).qualified_name)),
            other => plain(alloc::format!("{other:?}")),
        }
    }

    /// The instance fields of a type in the order an object holds them: a
    /// base class's first, as [`crate::Interpreter::instance_fields`] lays
    /// them out. (A field's own `slot` counts within the class it is from.)
    fn all_fields(&self, ty: crate::types::TypeId) -> Vec<crate::types::FieldId> {
        let mut chain: Vec<crate::types::TypeId> = self.registry.base_chain(ty).collect();
        chain.reverse();
        chain.into_iter().filter_map(|t| self.ty(t)).flat_map(|t| t.instance_fields.iter().copied()).collect()
    }

    /// The instance fields of a type over `values` (slot order), named as the
    /// source wrote them: `<Name>k__BackingField` reads `Name`.
    fn fields_of(&self, ty: crate::types::TypeId, values: &[Value]) -> Vec<(String, Value)> {
        self.all_fields(ty)
            .into_iter()
            .zip(values)
            .filter_map(|(f, value)| {
                let field = self.registry.field(f);
                let value = value.clone();
                let name = source_name(&field.name);
                // `[DebuggerBrowsable(DebuggerBrowsableState.Never)]`
                let hidden = self.statics.is_some_and(|l| l.is_debugger_hidden(field.declaring_type, &name));
                (!hidden).then_some((name, value))
            })
            .collect()
    }

    fn describe_object(&self, handle: rustclr_gc::Handle) -> Described {
        use crate::objects::{ClrArray, ClrBox, ClrDelegate, ClrException, ClrObject, ClrString};
        if let Some(text) = self.heap.with::<ClrString, _>(handle, |s| String::from_utf16_lossy(&s.units)) {
            let mut quoted = String::from("\"");
            for c in text.chars() {
                match c {
                    '"' => quoted.push_str("\\\""),
                    '\\' => quoted.push_str("\\\\"),
                    '\n' => quoted.push_str("\\n"),
                    '\r' => quoted.push_str("\\r"),
                    '\t' => quoted.push_str("\\t"),
                    c => quoted.push(c),
                }
            }
            quoted.push('"');
            return Described { text: quoted, type_name: String::from("String"), children: Vec::new() };
        }
        if let Some(d) = self.heap.with::<ClrArray, _>(handle, |a| {
            let element = self.type_name(a.element_type);
            // (an element's bool/char-ness comes back through `child_type`)
            let dims: Vec<String> = a.dimensions.iter().map(|d| alloc::format!("{d}")).collect();
            let children = (0..a.len().min(MAX_ELEMENTS))
                .filter_map(|i| Some((alloc::format!("[{i}]"), a.storage.get(i)?)))
                .collect();
            Described { text: alloc::format!("{element}[{}]", dims.join(",")), type_name: alloc::format!("{element}[]"), children }
        }) {
            return d;
        }
        if let Some(d) = self.heap.with::<ClrBox, _>(handle, |b| {
            let inner = self.describe_typed(&b.value, b.type_id);
            Described { text: inner.text, type_name: self.type_name(b.type_id), children: inner.children }
        }) {
            return d;
        }
        if let Some(d) = self.heap.with::<ClrException, _>(handle, |e| {
            let name = self.type_name(e.type_id);
            let mut children: Vec<(String, Value)> = Vec::new();
            if !e.inner.is_null() {
                children.push((String::from("InnerException"), Value::Obj(e.inner)));
            }
            Described { text: alloc::format!("{{{name}: {}}}", e.message), type_name: name, children }
        }) {
            return d;
        }
        if let Some(d) = self.heap.with::<ClrDelegate, _>(handle, |dg| {
            let name = self.type_name(dg.type_id);
            let target = dg.targets.first().map(|t| self.registry.method(t.method).qualified_name.clone()).unwrap_or_default();
            Described { text: alloc::format!("{{{name}: {target}}}"), type_name: name, children: Vec::new() }
        }) {
            return d;
        }
        if let Some(d) = self.heap.with::<ClrObject, _>(handle, |o| {
            let name = self.type_name(o.type_id);
            Described { text: alloc::format!("{{{name}}}"), type_name: name, children: self.fields_of(o.type_id, &o.fields) }
        }) {
            return d;
        }
        Described { text: String::from("{object}"), type_name: String::new(), children: Vec::new() }
    }

    /// `value`, a child `name` of `parent` (a field, an element), described
    /// as that slot's type reads: a bool field as `true`, a char as `'A'`.
    pub fn describe_child(&self, parent: &Value, name: &str, value: &Value) -> Described {
        use crate::objects::{ArrayStorage, ClrArray, ClrObject};
        let shown = match parent {
            Value::Obj(h) if self.heap.with::<ClrArray, _>(*h, |_| ()).is_some() => self
                .heap
                .with::<ClrArray, _>(*h, |a| match a.storage {
                    ArrayStorage::Bool(_) => Shown::Bool,
                    ArrayStorage::Char(_) => Shown::Char,
                    _ => self.shown(a.element_type),
                })
                .unwrap_or(Shown::Plain),
            _ => {
                let ty = match parent {
                    Value::Struct(s) => Some(s.type_id),
                    Value::Obj(h) => self.heap.with::<ClrObject, _>(*h, |o| o.type_id),
                    _ => None,
                };
                let field = ty.and_then(|ty| {
                    self.all_fields(ty).into_iter().rev().map(|f| self.registry.field(f)).find(|f| source_name(&f.name) == name)
                });
                match field {
                    Some(f) if self.ty(f.field_type).is_some() => self.shown(f.field_type),
                    Some(f) => match f.signature {
                        rustclr_metadata::TypeSig::Boolean => Shown::Bool,
                        rustclr_metadata::TypeSig::Char => Shown::Char,
                        _ => Shown::Plain,
                    },
                    None => Shown::Plain,
                }
            }
        };
        self.describe_as(value, shown)
    }

    /// The `[DebuggerDisplay]` string of the type of `value`, its own or one
    /// it inherits.
    pub fn debugger_display(&self, value: &Value) -> Option<&'a str> {
        let loader = self.statics?;
        self.registry.base_chain(self.runtime_type(value)?).find_map(|id| {
            let t = self.ty(id)?;
            loader.debugger_displays(t.assembly)?.get(&t.token.raw()).map(String::as_str)
        })
    }

    /// The `ToString` the program wrote for the type of `value`: `None` when
    /// it only has the one every object has.
    pub fn own_to_string(&self, value: &Value) -> Option<MethodId> {
        let m = self.find_instance_method(value, "ToString", 0)?;
        let owner = self.ty(self.registry.method(m).declaring_type)?;
        let everyones = owner.namespace == "System" && matches!(owner.name.as_str(), "Object" | "ValueType" | "Enum");
        (!everyones).then_some(m)
    }

    /// The type of the object or struct `value` holds, for finding a method
    /// to call on it. `None` for an array, a primitive or null.
    pub fn runtime_type(&self, value: &Value) -> Option<crate::types::TypeId> {
        use crate::objects::{ClrBox, ClrDelegate, ClrException, ClrObject, ClrString};
        match value {
            Value::Struct(s) => Some(s.type_id),
            Value::Obj(h) if !h.is_null() => self
                .heap
                .with::<ClrObject, _>(*h, |o| o.type_id)
                .or_else(|| self.heap.with::<ClrBox, _>(*h, |b| b.type_id))
                .or_else(|| self.heap.with::<ClrException, _>(*h, |e| e.type_id))
                .or_else(|| self.heap.with::<ClrDelegate, _>(*h, |d| d.type_id))
                .or_else(|| {
                    self.heap
                        .with::<ClrString, _>(*h, |_| ())
                        .and_then(|_| self.registry.find_type_by_name("System.String"))
                }),
            _ => None,
        }
    }

    /// An instance method `name` taking `args` arguments, declared on the
    /// type of `value` or inherited -- the most derived first, so an override
    /// of `ToString` wins over `Object`'s.
    pub fn find_instance_method(&self, value: &Value, name: &str, args: usize) -> Option<MethodId> {
        let ty = self.runtime_type(value)?;
        for id in self.registry.base_chain(ty) {
            let Some(t) = self.ty(id) else { continue };
            for m in &t.methods {
                let info = self.registry.method(*m);
                if info.name == name && !info.is_static() && info.signature.params.len() == args {
                    return Some(*m);
                }
            }
        }
        // A framework method with no managed body (`string.StartsWith`) is a
        // stub the loader made when some IL called it, and it is not in its
        // type's list -- so look through every method for one. Only on an
        // editor's request, so the scan's cost does not matter.
        let chain: Vec<crate::types::TypeId> = self.registry.base_chain(ty).collect();
        (0..self.registry.method_count() as u32).map(MethodId).find(|m| {
            let info = self.registry.method(*m);
            info.name == name
                && !info.is_static()
                && info.signature.params.len() == args
                && chain.contains(&info.declaring_type)
        })
    }

    /// The parameter types of `method` (without `this`).
    pub fn parameters(&self, method: MethodId) -> &[rustclr_metadata::TypeSig] {
        &self.registry.method(method).signature.params
    }

    /// The return type of `method`.
    pub fn return_type(&self, method: MethodId) -> &rustclr_metadata::TypeSig {
        self.registry.method(method).signature.return_type.unwrap_modifiers()
    }

    /// Whether `method` takes `this` as its first argument.
    pub fn has_this(&self, method: MethodId) -> bool {
        !self.registry.method(method).is_static()
    }

    /// A new managed string, for an argument an editor's expression spells
    /// out (`name.StartsWith("a")`). Only reachable from the call it is passed
    /// to; nothing collects while the thread that asked is stopped.
    pub fn alloc_string(&self, text: &str) -> Value {
        Value::Obj(self.heap.alloc(crate::objects::ClrString::from_str(text)))
    }

    /// The declared types of `method`'s locals, when it has an IL body.
    pub fn local_types(&self, method: MethodId) -> &[rustclr_metadata::TypeSig] {
        match &self.registry.method(method).kind {
            crate::types::MethodKind::Il(body) => &body.locals,
            _ => &[],
        }
    }

    /// `value` read as a slot declared `sig`: a `bool` local as `true`, a
    /// `char` as `'A'` (both are `I32` while the program runs).
    pub fn describe_sig(&self, value: &Value, sig: &rustclr_metadata::TypeSig) -> Described {
        let shown = match sig.unwrap_modifiers() {
            rustclr_metadata::TypeSig::Boolean => Shown::Bool,
            rustclr_metadata::TypeSig::Char => Shown::Char,
            _ => Shown::Plain,
        };
        self.describe_as(value, shown)
    }

    /// A member of `value` by the name a source would use: a field, an
    /// auto-property (through its backing field), `Length`/`Count` of an
    /// array, or `[i]` of an array.
    pub fn member(&self, value: &Value, name: &str) -> Option<Value> {
        use crate::objects::{ClrArray, ClrString};
        if let Value::Obj(h) = value {
            if let Some(n) = self.heap.with::<ClrArray, _>(*h, |a| a.len()) {
                if name == "Length" || name == "Count" || name == "LongLength" {
                    return Some(Value::I32(n as i32));
                }
            }
            if let Some(n) = self.heap.with::<ClrString, _>(*h, |s| s.units.len()) {
                if name == "Length" {
                    return Some(Value::I32(n as i32));
                }
            }
        }
        // Hidden or not, and a class's own field before a base's of its name.
        if let Some((ty, values)) = self.held(value) {
            let at = self.all_fields(ty).iter().rposition(|f| source_name(&self.registry.field(*f).name) == name)?;
            return values.get(at).cloned();
        }
        self.describe(value).children.into_iter().find(|(n, _)| n == name).map(|(_, v)| v)
    }

    /// The type and the field values of an object or a struct, boxed or not.
    fn held(&self, value: &Value) -> Option<(crate::types::TypeId, Vec<Value>)> {
        use crate::objects::{ClrBox, ClrObject};
        match value {
            Value::Struct(s) => Some((s.type_id, s.fields.to_vec())),
            Value::Obj(h) => self
                .heap
                .with::<ClrObject, _>(*h, |o| (o.type_id, o.fields.to_vec()))
                .or_else(|| self.heap.with::<ClrBox, _>(*h, |b| b.value.clone()).and_then(|v| self.held(&v))),
            _ => None,
        }
    }

    /// Element `index` of an array (or the char of a string).
    pub fn element(&self, value: &Value, index: usize) -> Option<Value> {
        use crate::objects::{ClrArray, ClrString};
        let Value::Obj(h) = value else { return None };
        if let Some(v) = self.heap.with::<ClrArray, _>(*h, |a| a.storage.get(index)) {
            return v;
        }
        self.heap.with::<ClrString, _>(*h, |s| s.units.get(index).map(|c| Value::I32(*c as i32))).flatten()
    }

    /// A type an expression names: `Math`, `System.Math`, `Program`,
    /// `Outer.Inner`. The full name first, then `System.` + it, then a type
    /// whose own name (generic arity marker aside) is `name` -- a user type
    /// before a framework one.
    pub fn find_type(&self, name: &str) -> Option<crate::types::TypeId> {
        if let Some(t) = self.registry.find_type_by_name(name) {
            return Some(t);
        }
        if let Some(t) = self.registry.find_type_by_name(&alloc::format!("System.{name}")) {
            return Some(t);
        }
        // nested types are registered as Outer/Inner or Outer+Inner
        for sep in ['/', '+'] {
            if let Some(i) = name.rfind('.') {
                let alt = alloc::format!("{}{}{}", &name[..i], sep, &name[i + 1..]);
                if let Some(t) = self.registry.find_type_by_name(&alt) {
                    return Some(t);
                }
            }
        }
        if name.contains('.') {
            return None;
        }
        let mut framework = None;
        for i in 0..self.registry.type_count() {
            let id = crate::types::TypeId(i as u32);
            let t = self.registry.ty(id);
            let own = t.name.split('`').next().unwrap_or(&t.name);
            let own = own.rsplit(['/', '+']).next().unwrap_or(own);
            if own == name && t.generic_args.is_empty() {
                if t.namespace.starts_with("System") || t.namespace.starts_with("Microsoft") {
                    framework.get_or_insert(id);
                } else {
                    return Some(id);
                }
            }
        }
        framework
    }

    /// Whether some loaded type lives in namespace `ns` or below it
    /// (`System`, `System.Collections`).
    pub fn is_namespace(&self, ns: &str) -> bool {
        (0..self.registry.type_count()).any(|i| {
            let n = &self.registry.ty(crate::types::TypeId(i as u32)).namespace;
            n == ns || n.len() > ns.len() && n.starts_with(ns) && n.as_bytes()[ns.len()] == b'.'
        })
    }

    /// The type that declares `method`.
    pub fn declaring_type(&self, method: MethodId) -> crate::types::TypeId {
        self.registry.method(method).declaring_type
    }

    /// The type's name as a reader knows it.
    pub fn type_display_name(&self, ty: crate::types::TypeId) -> String {
        self.type_name(ty)
    }

    /// Every method `name` of `ty` (and its bases) taking `args` arguments,
    /// static or not as asked -- overloads in declaration order. Framework
    /// stubs the loader made for calls in IL are found too.
    pub fn methods_named(&self, ty: crate::types::TypeId, name: &str, args: usize, is_static: bool) -> Vec<MethodId> {
        let chain: Vec<crate::types::TypeId> = self.registry.base_chain(ty).collect();
        let mut found = Vec::new();
        for id in &chain {
            let Some(t) = self.ty(*id) else { continue };
            for m in &t.methods {
                let info = self.registry.method(*m);
                if info.name == name && info.is_static() == is_static && info.signature.params.len() == args && !found.contains(m) {
                    found.push(*m);
                }
            }
        }
        if found.is_empty() {
            for m in (0..self.registry.method_count() as u32).map(MethodId) {
                let info = self.registry.method(m);
                if info.name == name && info.is_static() == is_static && info.signature.params.len() == args && chain.contains(&info.declaring_type) {
                    found.push(m);
                }
            }
        }
        found
    }

    /// A static field of `ty` (or a base) by its source name: the field or
    /// an auto-property's backing field. Needs [`Self::statics`].
    pub fn static_field(&self, ty: crate::types::TypeId, name: &str) -> Option<(Value, crate::types::TypeId)> {
        let loader = self.statics?;
        for id in self.registry.base_chain(ty) {
            let Some(t) = self.ty(id) else { continue };
            for f in &t.static_fields {
                let info = self.registry.field(*f);
                if info.name == name || source_name(&info.name) == name {
                    let value = match &info.constant {
                        Some(c) if info.is_literal => c.clone(),
                        _ => loader.static_value(*f),
                    };
                    return Some((value, info.field_type));
                }
            }
        }
        None
    }

    /// `this` for a method of a value type called on `value` (a struct): a
    /// managed pointer into a box holding a copy, so the method can read
    /// (and write) its fields without touching the stopped frame's copy.
    pub fn struct_this(&self, value: &Value) -> Option<Value> {
        let Value::Struct(s) = value else { return None };
        let handle = self.heap.alloc(crate::objects::ClrBox { type_id: s.type_id, shown: crate::TypeId::INVALID, value: value.clone() });
        Some(Value::Ref(crate::value::ByRef::Boxed { object: handle }))
    }

    /// `value` boxed as an instance of `ty` (an `int` passed where a method
    /// takes `object`).
    pub fn box_as(&self, value: &Value, ty: crate::types::TypeId) -> Value {
        Value::Obj(self.heap.alloc(crate::objects::ClrBox { type_id: ty, shown: crate::TypeId::INVALID, value: value.clone() }))
    }

    /// The text of a managed string (`None` for anything else, null included).
    pub fn string_text(&self, value: &Value) -> Option<String> {
        match value {
            Value::Obj(h) if !h.is_null() => self.heap.with::<crate::objects::ClrString, _>(*h, |s| s.to_rust_string()),
            _ => None,
        }
    }

    /// Whether `value` is an instance of the type `ty` or one derived from it.
    pub fn is_instance(&self, value: &Value, ty: crate::types::TypeId) -> bool {
        self.runtime_type(value).is_some_and(|t| self.registry.base_chain(t).any(|b| b == ty))
    }

    /// The primitive behind a type (`int`, `double`, ...).
    pub fn primitive_of(&self, ty: crate::types::TypeId) -> Option<crate::types::Primitive> {
        self.ty(ty).and_then(|t| t.primitive)
    }

    /// Whether `value` has anything inside to show.
    pub fn expandable(&self, value: &Value) -> bool {
        match value {
            Value::Struct(_) => true,
            Value::Obj(_) => !self.describe(value).children.is_empty(),
            _ => false,
        }
    }
}

/// A field's name as the source spelled it: a compiler-made backing field
/// `<Name>k__BackingField` is the property `Name`.
pub fn source_name(field: &str) -> String {
    match field.strip_prefix('<').and_then(|r| r.split_once(">k__BackingField")) {
        Some((name, "")) => String::from(name),
        _ => String::from(field),
    }
}

/// The hook an editor's adapter implements.
pub trait Debugger: Send {
    /// Called with the program stopped and its frames intact, innermost first.
    ///
    /// Returning is what resumes the program, so an adapter that wants to wait
    /// for a user simply does not return until it has an answer.
    fn stopped(
        &mut self,
        reason: StopReason,
        frames: &[DebugFrame<'_>],
        control: &mut DebugControl<'_>,
    ) -> DebugCommand;

    /// Asked before every instruction while the program runs: true stops it
    /// here with [`StopReason::Pause`]. The default never pauses. Keep it
    /// cheap (an atomic load, or a counter in front of anything costlier).
    fn pause_requested(&mut self) -> bool {
        false
    }

    /// Called once when the program ends, normally or with an exception.
    fn finished(&mut self, _outcome: Result<i32, String>) {}

    /// After [`DebugCommand::Call`]: the call to run. `None` runs nothing.
    fn take_call(&mut self) -> Option<DebugCall> {
        None
    }

    /// What the call returned, or why it failed (an exception's type and
    /// message, or the instruction budget).
    fn call_finished(&mut self, _result: Result<Option<Value>, String>) {}

    /// Asked before each instruction is checked against the breakpoints: a
    /// debugger shared by several threads replaces `breakpoints` here when
    /// the editor changed them while this thread ran. The default keeps them.
    fn refresh_breakpoints(&mut self, _breakpoints: &mut Breakpoints) {}
}

/// What the interpreter is stepping towards, between stops.
///
/// Depth is what distinguishes the three step kinds, and it is why stepping
/// belongs in the runtime: an adapter outside cannot see a frame being pushed.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) enum Stepping {
    /// Stop at the next instruction, whatever the depth.
    Into,
    /// Stop at the next instruction at this depth or shallower.
    Over(usize),
    /// Stop at the next instruction strictly shallower than this.
    Out(usize),
}

impl Stepping {
    /// Whether a stop is due, given the depth now.
    #[inline]
    pub(crate) fn satisfied_at(self, depth: usize) -> bool {
        match self {
            Stepping::Into => true,
            Stepping::Over(from) => depth <= from,
            Stepping::Out(from) => depth < from,
        }
    }
}

/// Where one stop happened, as a scripted run records it.
#[cfg(feature = "std")]
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Stop {
    pub reason: StopReason,
    pub method: String,
    pub il_offset: u32,
    /// How many frames were on the stack, so a test can tell stepping *into* a
    /// call from stepping over it.
    pub depth: usize,
}

/// The log a [`ScriptedDebugger`] writes, readable after the run.
///
/// Shared rather than reachable through the trait object: a debugger is moved
/// into the interpreter, and getting it back out to inspect it would mean
/// downcasting, which is a worse thing to build an interface on than a handle
/// the caller already holds.
#[cfg(feature = "std")]
pub type StopLog = std::sync::Arc<std::sync::Mutex<Vec<Stop>>>;

/// A debugger that runs a fixed script.
///
/// For tests, and for a non-interactive `rustnet debug`. It records every stop
/// so a test can assert on the *sequence* — which is what distinguishes working
/// stepping from stepping that merely terminates.
#[cfg(feature = "std")]
pub struct ScriptedDebugger {
    script: Vec<DebugCommand>,
    next: usize,
    log: StopLog,
}

#[cfg(feature = "std")]
impl ScriptedDebugger {
    /// Returns the debugger and a handle to its log.
    pub fn new(script: Vec<DebugCommand>) -> (Self, StopLog) {
        let log: StopLog = Default::default();
        (Self { script, next: 0, log: log.clone() }, log)
    }
}

#[cfg(feature = "std")]
impl Debugger for ScriptedDebugger {
    fn stopped(
        &mut self,
        reason: StopReason,
        frames: &[DebugFrame<'_>],
        _control: &mut DebugControl<'_>,
    ) -> DebugCommand {
        if let Some(top) = frames.first() {
            if let Ok(mut log) = self.log.lock() {
                log.push(Stop {
                    reason,
                    method: String::from(top.method_name),
                    il_offset: top.il_offset,
                    depth: frames.len(),
                });
            }
        }
        let command = self.script.get(self.next).copied().unwrap_or(DebugCommand::Run);
        self.next += 1;
        command
    }
}

/// Boxed for the interpreter to hold.
pub type BoxedDebugger = Box<dyn Debugger>;

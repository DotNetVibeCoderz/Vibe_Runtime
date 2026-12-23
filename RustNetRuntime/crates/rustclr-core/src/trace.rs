//! Where an exception has been: `Exception.StackTrace`.
//!
//! .NET builds the text while the exception looks for a handler: the frame that
//! raised it first, then each one it leaves, and at last the one whose `catch`
//! takes it. What called *that* is not in it. `throw;` goes on where the text
//! stopped, `throw e;` starts it over, and an exception raised again somewhere
//! else -- an `await` of a task that failed -- gets a line that says so.
//!
//! The whole stack is recorded when the exception is raised, as numbers rather
//! than text, and cut short when a handler takes it. Interpreted and compiled
//! frames are listed in the order they were called; see
//! [`NativeActivation::trace`](crate::NativeActivation).

#[allow(unused_imports)]
use crate::prelude::*;
use crate::{
    ClrException, ClrExceptionKind, ClrObject, ExecutionError, Interpreter, Loader, MethodId, TypeId, TypeKind, Value,
};
use core::any::Any;
use rustclr_gc::{GcObject, Handle, Tracer};
use rustclr_metadata::{Token, TypeSig};

/// A method, and an IL offset in it.
pub type Step = (MethodId, u32);

/// The step between two stacks.
const ELSEWHERE: Step = (MethodId(u32::MAX), 0);

/// The slot of `Exception._stackTrace`, which holds a [`StackTrace`].
const SLOT: usize = 2;

/// The way an exception has come.
#[derive(Debug, Clone, Default)]
pub struct StackTrace {
    /// Innermost first.
    steps: Vec<Step>,
    /// Whether a handler has it, and the frames below that one's are left out.
    caught: bool,
}

impl GcObject for StackTrace {
    fn trace(&self, _: &mut Tracer) {}

    fn size_hint(&self) -> usize {
        32 + self.steps.len() * core::mem::size_of::<Step>()
    }

    fn type_name(&self) -> &str {
        "stack trace"
    }

    fn as_any(&self) -> &dyn Any {
        self
    }
    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}

impl Interpreter {
    /// The object the C# side keeps with an exception; `set` puts one there.
    pub fn exception_more(&mut self, exception: Handle, set: Option<Handle>) -> Handle {
        let kept = self.heap.with_mut::<ClrException, _>(exception, |e| {
            e.more = set.unwrap_or(e.more);
            e.more
        });
        kept.unwrap_or_else(|| {
            let kept = self.heap.with_mut::<ClrObject, _>(exception, |o| {
                if let Some(h) = set {
                    if o.fields.len() <= SLOT + 1 {
                        o.fields.resize(SLOT + 2, Value::Null);
                    }
                    o.fields[SLOT + 1] = Value::Obj(h);
                }
                o.fields.get(SLOT + 1).and_then(|v| v.as_handle())
            });
            kept.flatten().unwrap_or(Handle::NULL)
        })
    }

    /// Every managed call in progress, innermost first.
    pub fn steps(&self) -> Vec<Step> {
        let mut out = Vec::new();
        let mut above = self.frames.len();
        for native in self.native_activations.iter().rev() {
            self.interpreted_steps(native.depth, above, &mut out);
            // SAFETY: an activation is listed for as long as its frames are
            // there, and none of them is running while the interpreter is.
            unsafe { (native.trace)(native.context, &mut out) };
            above = native.depth;
        }
        self.interpreted_steps(0, above, &mut out);
        out
    }

    fn interpreted_steps(&self, from: usize, to: usize, out: &mut Vec<Step>) {
        let frames = self.frames.get(from..to).unwrap_or(&[]);
        out.extend(frames.iter().rev().filter(|f| f.is_a_call()).map(|f| (f.method, f.executing_offset())));
    }

    /// A textual stack trace of the calls in progress, innermost first, with
    /// the IL offset each has got to.
    pub fn stack_trace(&self) -> Vec<String> {
        self.steps().into_iter().map(|s| self.describe_step(s, true)).collect()
    }

    /// The way an exception has come, a line for each step as .NET words it;
    /// empty for one that was never thrown. `offsets` adds the IL offsets.
    pub fn exception_trace(&self, exception: Handle, offsets: bool) -> Vec<String> {
        let steps = self.with_trace(exception, |t| t.steps.clone()).unwrap_or_default();
        steps.into_iter().map(|s| self.describe_step(s, offsets)).collect()
    }

    /// The steps an exception has come, innermost first. One that is not a
    /// step but the seam between two stacks has no method.
    pub fn exception_steps(&self, exception: Handle) -> Vec<(Option<MethodId>, u32)> {
        let steps = self.with_trace(exception, |t| t.steps.clone()).unwrap_or_default();
        steps.into_iter().map(|s| (Some(s.0).filter(|_| s != ELSEWHERE), s.1)).collect()
    }

    fn with_trace<R>(&self, exception: Handle, look: impl Fn(&StackTrace) -> R) -> Option<R> {
        if let Some(found) = self.heap.with::<ClrException, _>(exception, |e| look(&e.stack_trace)) {
            return Some(found);
        }
        self.heap.with::<StackTrace, _>(self.trace_object(exception)?, look)
    }

    /// The object that holds the trace of an exception `newobj` made.
    fn trace_object(&self, exception: Handle) -> Option<Handle> {
        let slot = |o: &ClrObject| o.fields.get(SLOT).and_then(|v| v.as_handle());
        self.heap.with::<ClrObject, _>(exception, slot).flatten().filter(|h| !h.is_null())
    }

    fn set_trace(&mut self, exception: Handle, trace: StackTrace) {
        let mut trace = Some(trace);
        let mut put = |into: &mut StackTrace| *into = trace.take().unwrap_or_default();
        if self.heap.with_mut::<ClrException, _>(exception, |e| put(&mut e.stack_trace)).is_some() {
            return;
        }
        if let Some(object) = self.trace_object(exception) {
            if self.heap.with_mut::<StackTrace, _>(object, put).is_some() {
                return;
            }
        }
        // Whatever else is thrown -- C# throws nothing but exceptions -- has no
        // such field to write.
        if !self.type_of(exception).is_some_and(|t| self.is_exception(t)) {
            return;
        }
        let object = self.with_roots(&[Value::Obj(exception)], |i| i.heap.alloc(trace.unwrap_or_default()));
        self.heap.with_mut::<ClrObject, _>(exception, |o| {
            if o.fields.len() <= SLOT {
                o.fields.resize(SLOT + 1, Value::Null);
            }
            o.fields[SLOT] = Value::Obj(object);
        });
    }

    fn is_exception(&self, ty: TypeId) -> bool {
        self.loader.registry.base_chain(ty).any(|t| t == self.loader.core().exception)
    }

    /// `throw`: the way starts here, whatever came before.
    pub(crate) fn begin_trace(&mut self, exception: Handle) {
        let steps = self.steps();
        self.set_trace(exception, StackTrace { steps, caught: false });
    }

    /// Something other than IL raised this exception, or raises one again that
    /// was caught before. One that is on its way already is left alone.
    pub(crate) fn extend_trace(&mut self, exception: Handle) {
        match self.with_trace(exception, |t| (t.steps.is_empty(), t.caught)) {
            Some((false, false)) => {}
            Some((false, true)) => {
                let mut steps = self.with_trace(exception, |t| t.steps.clone()).unwrap_or_default();
                // .NET leaves the line out where a method is resumed: it is the
                // awaiting method's own code that raises it again.
                if steps.last().is_none_or(|s| !self.is_async_step(*s)) {
                    steps.push(ELSEWHERE);
                }
                steps.append(&mut self.steps());
                self.set_trace(exception, StackTrace { steps, caught: false });
            }
            _ => self.begin_trace(exception),
        }
    }

    /// The method `inside`, which is not IL, raised `error`.
    pub(crate) fn raised_inside(&mut self, inside: MethodId, error: &mut ExecutionError) {
        let ExecutionError::Exception { object, .. } = error else { return };
        let known = !object.is_null() && self.with_trace(*object, |t| !t.steps.is_empty()).unwrap_or(false);
        if known {
            return;
        }
        let exception = self.materialise_exception(error);
        let mut steps = self.steps();
        steps.insert(0, (inside, 0));
        self.set_trace(exception, StackTrace { steps, caught: false });
    }

    /// `throw;`: the way goes on from the innermost frame, which is the last
    /// one it has.
    pub fn resume_trace(&mut self, exception: Handle) {
        let below = self.steps();
        let mut steps = self.with_trace(exception, |t| t.steps.clone()).unwrap_or_default();
        steps.extend(below.into_iter().skip(1));
        self.set_trace(exception, StackTrace { steps, caught: false });
    }

    /// A handler `calls` calls from the bottom of the stack takes the
    /// exception: what called it is not part of the way.
    pub fn end_trace(&mut self, exception: Handle, calls: usize) {
        let cut = |t: &mut StackTrace| {
            if !core::mem::replace(&mut t.caught, true) {
                t.steps.truncate((t.steps.len() + 1).saturating_sub(calls).max(1));
            }
        };
        if self.heap.with_mut::<ClrException, _>(exception, |e| cut(&mut e.stack_trace)).is_none() {
            if let Some(object) = self.trace_object(exception) {
                self.heap.with_mut::<StackTrace, _>(object, cut);
            }
        }
    }

    /// Whether a step is in an `async` method, as the compiler or the runtime
    /// rewrites one.
    fn is_async_step(&self, (method, _): Step) -> bool {
        if method == ELSEWHERE.0 {
            return false;
        }
        self.loader.registry.method(method).is_runtime_async()
            || self.loader.written_as(method).is_some_and(|(_, suffix)| suffix.is_empty())
    }

    /// `   at Type.Method(Type name)`, as .NET prints it.
    fn describe_step(&self, step: Step, offsets: bool) -> String {
        if step == ELSEWHERE {
            return "--- End of stack trace from previous location ---".into();
        }
        let (method, offset) = step;
        let offset = if offsets { format!(" (IL_{offset:04X})") } else { String::new() };
        format!("   at {}{offset}", self.loader.method_display(method))
    }
}

/// The kinds of exception a caller raises before a call happens.
pub(crate) fn is_callers(error: &ExecutionError) -> bool {
    matches!(error, ExecutionError::Exception { kind: ClrExceptionKind::NullReference, .. })
}

impl Loader {
    /// `Namespace.Type.Method[T](Int32 count)`.
    pub fn method_display(&self, method: MethodId) -> String {
        let (method, suffix) = self.written_as(method).unwrap_or((method, ""));
        // `M<int>` is a method of its own here, declared as `M<T>`.
        let info = self.registry.method(method);
        let declared = self.registry.ty(info.declaring_type).methods.iter().map(|m| self.registry.method(*m));
        let info = declared.into_iter().find(|m| m.token == info.token && m.generic_args.is_empty()).unwrap_or(info);
        let own = |names: Option<&Vec<String>>| names.cloned().unwrap_or_default();
        let assembly = self.assembly(info.assembly);
        let of_method = own(assembly.generic_param_names.get(&info.token.raw()));
        let owner = self.registry.ty(info.declaring_type);
        let owner = owner.generic_definition.map_or(owner, |d| self.registry.ty(d));
        let of_type = own(assembly.generic_param_names.get(&owner.token.raw()));
        let params: Vec<String> = info
            .signature
            .params
            .iter()
            .enumerate()
            .map(|(n, sig)| {
                let ty = self.short_sig(info.assembly, sig, &of_type, &of_method);
                match info.param_names.get(n).filter(|name| !name.is_empty()) {
                    Some(name) => format!("{ty} {name}"),
                    None => ty,
                }
            })
            .collect();
        let type_name = match owner.token.is_null() {
            true => owner.full_name(),
            false => self.registry.nested_name(owner.id).map_or_else(|| owner.full_name(), |n| n.replace('+', ".")),
        };
        let generic = if of_method.is_empty() { String::new() } else { format!("[{}]", of_method.join(",")) };
        format!("{type_name}.{}{generic}({}){suffix}", info.name, params.join(", "))
    }

    /// `Type.Name` of what a signature says.
    fn short_sig(&self, assembly: crate::AssemblyId, sig: &TypeSig, ty: &[String], method: &[String]) -> String {
        let inner = |sig: &TypeSig| self.short_sig(assembly, sig, ty, method);
        let named = |token: Token| match self.resolve_type_token(self.assembly(assembly), token) {
            Some(id) => self.registry.ty(id).name.clone(),
            None => "Object".into(),
        };
        let variable = |names: &[String], mark: &str, n: u32| match names.get(n as usize) {
            Some(name) => name.clone(),
            None => format!("{mark}{n}"),
        };
        match sig {
            TypeSig::Void => "Void".into(),
            TypeSig::Boolean => "Boolean".into(),
            TypeSig::Char => "Char".into(),
            TypeSig::I1 => "SByte".into(),
            TypeSig::U1 => "Byte".into(),
            TypeSig::I2 => "Int16".into(),
            TypeSig::U2 => "UInt16".into(),
            TypeSig::I4 => "Int32".into(),
            TypeSig::U4 => "UInt32".into(),
            TypeSig::I8 => "Int64".into(),
            TypeSig::U8 => "UInt64".into(),
            TypeSig::R4 => "Single".into(),
            TypeSig::R8 => "Double".into(),
            TypeSig::String => "String".into(),
            TypeSig::IntPtr => "IntPtr".into(),
            TypeSig::UIntPtr => "UIntPtr".into(),
            TypeSig::Object => "Object".into(),
            TypeSig::TypedByRef => "TypedReference".into(),
            TypeSig::ValueType(token) | TypeSig::Class(token) => named(*token),
            TypeSig::GenericInst { definition, .. } => named(*definition),
            TypeSig::Ptr(to) => format!("{}*", inner(to)),
            TypeSig::ByRef(to) => format!("{}&", inner(to)),
            TypeSig::SzArray(of) => format!("{}[]", inner(of)),
            TypeSig::Array { element, rank, .. } => {
                format!("{}[{}]", inner(element), ",".repeat((*rank as usize).saturating_sub(1)))
            }
            TypeSig::Var(n) => variable(ty, "!", *n),
            TypeSig::MVar(n) => variable(method, "!!", *n),
            TypeSig::FnPtr(_) => "IntPtr".into(),
            TypeSig::Modified { inner: to, .. } | TypeSig::Pinned(to) => inner(to),
        }
    }

    /// The method a state machine's `MoveNext` was written as, and what .NET
    /// adds to its name: nothing for an `async` one.
    fn written_as(&self, method: MethodId) -> Option<(MethodId, &'static str)> {
        let info = self.registry.method(method);
        let machine = self.registry.ty(info.declaring_type);
        if !info.name.ends_with("MoveNext") || machine.kind == TypeKind::Interface || !machine.name.starts_with('<') {
            return None;
        }
        let machine = machine.generic_definition.map_or(machine, |d| self.registry.ty(d));
        let machines = &self.assembly(machine.assembly).state_machines;
        let (token, iterator) = *machines.get(self.registry.nested_name(machine.id)?)?;
        let written = self.registry.find_method_by_token(machine.assembly, token)?;
        Some((written, if iterator { "+MoveNext()" } else { "" }))
    }
}

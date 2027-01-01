//! Tiering: interpret first, compile what turns out to be hot.
//!
//! Compiling costs time and memory, and most methods in a program run once.
//! So nothing is compiled up front. Each call to a method increments a counter,
//! and the [`NativeCodeTier::threshold`]th call triggers compilation; from then
//! on the method runs as machine code. A method with a loop is compiled on its
//! first call, because that one call may be the whole program.
//!
//! # Loops
//!
//! A method that would have the interpreter do most of its work is left to it,
//! and may still have a loop in it that would not: a `Main` that reports what
//! it does and computes something in between. So the interpreter counts the
//! turns of its loops, and offers a frame that has gone round often. The method
//! is then compiled once more, to be entered at that loop ([`Unit::entry`]),
//! and goes on in the frame it had: what the compiled code keeps in registers
//! it reads from there, and the rest stays where it is.
//!
//! # Calls between compiled methods
//!
//! Go through a table each method has of its callees. An entry is empty until
//! the callee is compiled, which happens when *it* has been called often
//! enough; until then, and if that never happens, the interpreter makes the
//! call. Only a callee that is handed the address of one of its caller's
//! variables has to be compiled along with the caller, because the interpreter
//! could not follow such an address ([`NativeBody::must`]).
//!
//! # Running and compiling at once
//!
//! What compiled code has the interpreter do may call another method, which is
//! offered here again, and compiled. So nothing here is borrowed while compiled
//! code runs, and nothing it stands on moves or goes away: methods are boxed,
//! and one that is replaced is kept until no call is under way.

use crate::alloc::{self, AllocSink, ElementTypes, ELEMENTS};
use crate::codepage::CodePage;
use crate::compile::{Arch, Jit, NativeBody};
#[allow(unused_imports)]
use crate::prelude::*;
use crate::sigs::{scalar_word, Types, OPAQUE};
use crate::trace::{self, CodeRange};
use crate::translate::{Elem, TAIL, TAIL_PARENT, TAIL_RESULT, TAIL_SINK, TAIL_TABLE};
use crate::Compiler;
use core::cell::{Cell, RefCell};
use rustclr_core::gc::Handle;
use rustclr_core::opcode::Op;
use rustclr_core::rowmap::Sparse;
use rustclr_core::{
    ByRef, CctorState, ExecResult, Interpreter, Loader, MethodId, MethodKind, NativeActivation, NativeTier, TypeId,
    Value,
};
use rustclr_metadata::{Token, TypeSig};

/// What there is a compiled version of: a method, or the rest of one from the
/// loop at `entry` on.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
struct Unit {
    method: MethodId,
    entry: Option<u32>,
}

impl From<MethodId> for Unit {
    fn from(method: MethodId) -> Self {
        Self { method, entry: None }
    }
}

/// A compiled method.
struct Native {
    unit: Unit,
    page: CodePage,
    body: NativeBody,
    /// The methods the call table leads to, in order.
    calls: Vec<MethodId>,
    /// Two words an entry: the callee's code, and its own table. Allocated at
    /// its final size when the method is compiled, because other tables name
    /// this one by address.
    table: Box<[i64]>,
    /// Whether it can run: everything it must have is compiled too.
    linked: bool,
    /// Words for the structs among its arguments, whatever its `ref` arguments
    /// point at, and a struct result.
    area: usize,
}

/// Where a method stands.
#[derive(Debug, Clone, Copy, PartialEq)]
enum State {
    /// Called this often, and interpreted so far.
    Cold(u32),
    /// Due, but something has to run first. Asked again at once.
    Due,
    /// Compiled and linked: its place in `natives`.
    Ready(u32),
    /// Interpreted when the interpreter calls it, for good. Compiled code may
    /// still have a compiled version of its own.
    Declined,
}

/// What to do about a call.
enum Next {
    Interpret,
    /// Run this type's static constructor and ask again.
    Init(TypeId),
    /// Load the library assemblies the method names and ask again.
    Bind,
    Run(*const Native),
}

/// The interpret-then-compile policy, for one kind of machine code.
pub struct NativeCodeTier<A> {
    /// Calls before a method is compiled.
    pub threshold: u32,
    inner: RefCell<Inner<A>>,
    /// Calls into compiled code that have not returned.
    active: Cell<usize>,
    /// The lowest address this thread's stack may reach, while one has not.
    bottom: Cell<i64>,
}

struct Inner<A> {
    backend: Jit<A>,
    states: Sparse<State>,
    /// Boxed, because calls under way point at them. A place is emptied when
    /// its method is replaced.
    #[allow(clippy::vec_box)]
    natives: Vec<Option<Box<Native>>>,
    by_unit: HashMap<Unit, u32>,
    /// Loops that are not worth compiling, or cannot be.
    declined_loops: HashSet<Unit>,
    /// Replaced, but perhaps still running.
    #[allow(clippy::vec_box)]
    retired: Vec<Box<Native>>,
    /// Every table entry that leads to a method, or will once it is compiled.
    entries: HashMap<MethodId, Vec<*mut i64>>,
    /// How many types were loaded when the assumptions were last checked.
    types_seen: usize,
}

// SAFETY: the pointers are into what the same value owns, and it is only ever
// used by the thread whose interpreter it belongs to.
unsafe impl<A> Send for Inner<A> {}

impl<A: Arch> Default for NativeCodeTier<A> {
    fn default() -> Self {
        Self::new()
    }
}

impl<A: Arch> NativeCodeTier<A> {
    pub fn new() -> Self {
        Self::with_threshold(32)
    }

    /// A threshold of zero compiles on the first call, which is what the
    /// tests and `rustnet jit` want.
    pub fn with_threshold(threshold: u32) -> Self {
        Self {
            threshold,
            inner: RefCell::new(Inner {
                backend: Jit::new(),
                states: Sparse::new(),
                natives: Vec::new(),
                by_unit: HashMap::new(),
                declined_loops: HashSet::new(),
                retired: Vec::new(),
                entries: HashMap::new(),
                types_seen: 0,
            }),
            active: Cell::new(0),
            bottom: Cell::new(0),
        }
    }

    /// Whether the backend inlines small callees. See [`Jit::inline`].
    pub fn set_inline(&mut self, inline: bool) {
        self.inner.get_mut().backend.inline = inline;
    }

    pub fn compiled_count(&self) -> usize {
        self.inner.borrow().by_unit.len()
    }

    pub fn declined_count(&self) -> usize {
        self.inner.borrow().states.values().filter(|s| **s == State::Declined).count()
    }

    /// Compiles `method`, whatever its call count, if it was not yet, and says
    /// why it cannot be if it cannot.
    pub fn compile_now(&self, loader: &Loader, method: MethodId) -> Result<(), String> {
        self.inner.borrow_mut().build(loader, method.into())
    }

    /// What a compiled method leaves to the interpreter: at which offset, and
    /// why.
    pub fn given(&self, method: MethodId) -> Vec<(u32, String)> {
        let inner = self.inner.borrow();
        inner.native(method.into()).map(|n| n.body.given.clone()).unwrap_or_default()
    }

    /// [`AllocSink::tier`]: types were loaded while compiled code was running.
    ///
    /// # Safety
    ///
    /// `tier` is a tier of this type, which nobody holds a borrow of.
    unsafe fn recheck(tier: *const (), loader: &Loader) {
        // SAFETY: the caller's promise.
        unsafe { (*(tier as *const Self)).inner.borrow_mut().types_changed(loader) }
    }

    /// Whether there is so little of the stack left that calls had better be
    /// interpreted: compiled code calling the interpreter calling compiled code
    /// uses a great deal more of it than either alone.
    fn crowded(&self, budget: i64) -> bool {
        let here = 0u8;
        let own = &here as *const u8 as i64 - self.bottom.get() < budget / 2;
        own || A::own_stack().is_some_and(|(here, bottom)| here - bottom < 1 << 20)
    }
}

impl<A: Arch> Inner<A> {
    fn state(&mut self, method: MethodId) -> &mut State {
        self.states.entry(method.index(), || State::Cold(0))
    }

    fn native(&self, unit: Unit) -> Option<&Native> {
        self.natives[*self.by_unit.get(&unit)? as usize].as_deref()
    }

    fn decline(&mut self, unit: Unit) {
        if unit.entry.is_some() {
            self.declined_loops.insert(unit);
        } else {
            self.backend.refused.insert(unit.method);
            *self.state(unit.method) = State::Declined;
        }
    }

    fn build(&mut self, loader: &Loader, unit: Unit) -> Result<(), String> {
        if self.by_unit.contains_key(&unit) {
            return Ok(());
        }
        if !self.backend.can_compile(&loader.registry, unit.method) {
            return Err("a method without IL to compile, or no way to run what comes out".into());
        }
        let code = self.backend.compile_at(loader, unit.method, unit.entry).map_err(|e| e.to_string())?;
        let page = CodePage::commit(&code.bytes).map_err(|e| e.to_string())?;
        let mut body = code.native.ok_or("nothing to run")?;
        if body.entry_only && unit.entry.is_none() {
            self.backend.refused.insert(unit.method);
        }
        // SAFETY: no helper is running.
        let area = area_of(unsafe { &(*self.backend.tables()).types }, &body);
        let table = vec![0; 2 * code.call_table.len()].into_boxed_slice();
        self.by_unit.insert(unit, self.natives.len() as u32);
        let start = page.as_ptr() as usize;
        if let Some(listener) = crate::code_listener() {
            listener(start, code.bytes.len(), &loader.method_display(unit.method));
        }
        let returns = core::mem::take(&mut body.returns);
        let range = CodeRange { host: Arc::clone(&body.host), returns };
        // SAFETY: as above.
        unsafe { (*self.backend.tables()).code.insert(start, range) };
        self.natives.push(Some(Box::new(Native {
            unit,
            page,
            body,
            calls: code.call_table,
            table,
            linked: false,
            area,
        })));
        Ok(())
    }

    /// Compiles `method`, and whatever has to be compiled with it.
    ///
    /// A callee that has to be and cannot is refused, and everything built
    /// around a call of it built again without.
    fn group(&mut self, loader: &Loader, unit: Unit) -> Result<Vec<Unit>, String> {
        'again: loop {
            let mut group = vec![unit];
            let mut next = 0;
            while let Some(&current) = group.get(next) {
                next += 1;
                let built = self.build(loader, current);
                let usable = current == unit || !self.backend.refused.contains(&current.method);
                if built.is_err() || !usable {
                    if current == unit {
                        built?;
                    }
                    self.backend.refused.insert(current.method);
                    self.withdraw(Vec::new(), HashSet::from_iter([current.method]));
                    continue 'again;
                }
                for callee in &self.native(current).expect("just built").body.must {
                    if !group.contains(&(*callee).into()) {
                        group.push((*callee).into());
                    }
                }
            }
            return Ok(group);
        }
    }

    /// Forgets a compiled method. What is running keeps running.
    fn drop_native(&mut self, unit: Unit) {
        let Some(at) = self.by_unit.remove(&unit) else { return };
        let Some(native) = self.natives[at as usize].take() else { return };
        // Who calls it asks the interpreter again: the code goes once nothing
        // runs, and its caller may still be there.
        if unit.entry.is_none() {
            for entry in self.entries.get(&unit.method).into_iter().flatten() {
                // SAFETY: a table's entries are taken out below when it goes.
                unsafe { entry.cast::<[i64; 2]>().write([0, 0]) };
            }
        }
        Self::unlist_table(&mut self.entries, &native);
        if native.linked {
            self.retired.push(native);
        } else {
            self.forget(&native);
        }
    }

    /// Leaves a method's own table as it is from now on, whatever becomes of
    /// its callees.
    fn unlist(&mut self, unit: Unit) {
        if let Some(native) = self.by_unit.get(&unit).and_then(|at| self.natives[*at as usize].as_deref()) {
            Self::unlist_table(&mut self.entries, native);
        }
    }

    fn unlist_table(entries: &mut HashMap<MethodId, Vec<*mut i64>>, native: &Native) {
        let table = native.table.as_ptr_range();
        for callee in &native.calls {
            if let Some(entries) = entries.get_mut(callee) {
                entries.retain(|e| !table.contains(&(*e as *const i64)));
            }
        }
    }

    /// Takes code that is about to go out of the list of what can run.
    fn forget(&self, native: &Native) {
        // SAFETY: no helper is running that looks at it.
        unsafe { (*self.backend.tables()).code.remove(&(native.page.as_ptr() as usize)) };
    }

    /// Lets go of what was replaced, once nothing is running.
    fn clear_retired(&mut self) {
        for native in core::mem::take(&mut self.retired) {
            self.forget(&native);
        }
    }

    /// Gets a method that is due ready to run.
    fn prepare(&mut self, loader: &Loader, unit: Unit, threshold: u32) -> Next {
        let method = unit.method;
        let Ok(group) = self.group(loader, unit) else {
            self.decline(unit);
            return Next::Interpret;
        };
        for m in &group {
            for ty in self.native(*m).expect("in the group").body.inits.clone() {
                match loader.registry.ty(ty).cctor_state {
                    CctorState::Done | CctorState::Running => {}
                    CctorState::NotRun => {
                        if unit.entry.is_none() {
                            *self.state(method) = State::Due;
                        }
                        return Next::Init(ty);
                    }
                    CctorState::Failed => {
                        self.decline(unit);
                        return Next::Interpret;
                    }
                }
            }
        }
        // A method that would spend its time asking the interpreter is better
        // left to it altogether.
        let (own, asked) = self.native(unit).expect("just built").body.work;
        if threshold > 0 && asked > own {
            if self.needed(unit) {
                *self.state(method) = State::Declined;
            } else {
                self.drop_native(unit);
                self.decline(unit);
            }
            return Next::Interpret;
        }
        for m in &group {
            self.link(*m);
        }
        let at = self.by_unit[&unit];
        if unit.entry.is_some() {
            return Next::Run(&**self.natives[at as usize].as_ref().expect("just linked"));
        }
        // The interpreter answers a one-field getter faster than it can enter
        // compiled code. As a callee of compiled code it is compiled.
        if threshold > 0 && is_accessor(loader, method) {
            *self.state(method) = State::Declined;
            return Next::Interpret;
        }
        *self.state(method) = State::Ready(at);
        Next::Run(&**self.natives[at as usize].as_ref().expect("just linked"))
    }

    /// Fills in the table of a method, and every table that leads to it.
    fn link(&mut self, unit: Unit) {
        let at = self.by_unit[&unit] as usize;
        let native = self.natives[at].as_mut().expect("compiled");
        if native.linked {
            return;
        }
        native.linked = true;
        let address = [native.page.as_ptr() as i64, native.table.as_ptr() as i64];
        let calls = native.calls.clone();
        let table = native.table.as_mut_ptr();
        for (i, callee) in calls.iter().enumerate() {
            // SAFETY: the table has two words for each callee.
            let entry = unsafe { table.add(2 * i) };
            let code = match self.native((*callee).into()) {
                Some(n) if n.linked && !n.body.entry_only => [n.page.as_ptr() as i64, n.table.as_ptr() as i64],
                _ => [0, 0],
            };
            // SAFETY: as above.
            unsafe { entry.cast::<[i64; 2]>().write(code) };
            self.entries.entry(*callee).or_default().push(entry);
        }
        if self.native(unit).is_some_and(|n| n.body.entry_only) {
            return;
        }
        for entry in self.entries.get(&unit.method).into_iter().flatten() {
            // SAFETY: `drop_native` takes out the entries of a table that goes.
            unsafe { entry.cast::<[i64; 2]>().write(address) };
        }
    }

    /// Takes in types loaded since the last call.
    fn types_changed(&mut self, loader: &Loader) {
        self.types_seen = loader.registry.growth();
        // An array type may exist now that did not when its element was met.
        // SAFETY: no helper is running.
        let tables = unsafe { &mut *self.backend.tables() };
        if tables.elements.is_none() {
            tables.elements = element_types(loader);
        }
        let base = loader.core().array;
        for (array, element) in tables.elements.iter_mut().flatten() {
            if *array == base {
                *array = loader.registry.find_sz_array(*element).unwrap_or(base);
            }
        }
        for class in &mut tables.classes {
            if class.array == base {
                class.array = loader.registry.find_sz_array(class.type_id).unwrap_or(base);
            }
        }
        if !self.backend.hierarchy.refresh(loader) {
            return;
        }
        // Some virtual call may now reach a method its caller does not know.
        let mut wrong: Vec<Unit> = Vec::new();
        for native in self.natives.iter_mut().flatten() {
            let mut stale = false;
            for a in &native.body.assumptions {
                if !self.backend.hierarchy.holds(loader, a) {
                    stale = true;
                    if let Some(i) = a.entry {
                        native.table[2 * i..2 * i + 2].fill(0);
                    }
                }
            }
            if stale {
                wrong.push(native.unit);
            }
        }
        self.withdraw(wrong, HashSet::new());
    }

    /// Drops these, and what cannot do without them or a method in `gone`: it
    /// has to have a compiled callee, and could not have the interpreter make
    /// the call instead. Whoever is not refused is compiled afresh when it is
    /// called again.
    fn withdraw(&mut self, mut wrong: Vec<Unit>, mut gone: HashSet<MethodId>) {
        gone.extend(wrong.iter().filter(|u| u.entry.is_none()).map(|u| u.method));
        loop {
            let known = wrong.len();
            for native in self.natives.iter().flatten() {
                if native.body.must.iter().any(|m| gone.contains(m)) && !wrong.contains(&native.unit) {
                    wrong.push(native.unit);
                    if native.unit.entry.is_none() {
                        gone.insert(native.unit.method);
                    }
                }
            }
            if wrong.len() == known {
                break;
            }
        }
        // Where one of them is running it goes on with the callees it had,
        // which stay until nothing runs. So their tables first, all of them.
        for unit in &wrong {
            self.unlist(*unit);
        }
        for unit in wrong {
            self.drop_native(unit);
            if unit.entry.is_none() && matches!(self.state(unit.method), State::Ready(_)) {
                *self.state(unit.method) = State::Due;
            }
        }
    }

    /// Whether other compiled code cannot do without this method's.
    fn needed(&self, unit: Unit) -> bool {
        let needs = |n: &Native| n.unit != unit && n.body.must.contains(&unit.method);
        unit.entry.is_none() && self.natives.iter().flatten().any(|n| needs(n))
    }

    /// What to do about a call of `method`, which is counted.
    fn next(&mut self, loader: &Loader, method: MethodId, threshold: u32) -> Next {
        if self.types_seen != loader.registry.growth() {
            self.types_changed(loader);
        }
        let state = self.state(method);
        match *state {
            State::Ready(at) => Next::Run(&**self.natives[at as usize].as_ref().expect("a ready method is compiled")),
            State::Declined => Next::Interpret,
            State::Cold(calls) => {
                *state = State::Cold(calls + 1);
                let long = calls == 0 && threshold != u32::MAX && loops(loader, method);
                if calls + 1 < threshold.max(1) && !long {
                    return Next::Interpret;
                }
                // What it names of libraries nobody loaded yet comes first.
                let waits = loader.assembly_opt(loader.registry.method(method).assembly).is_some_and(|a| a.late.is_some());
                if waits {
                    *state = State::Due;
                    return Next::Bind;
                }
                self.prepare(loader, method.into(), threshold)
            }
            State::Due => self.prepare(loader, method.into(), threshold),
        }
    }

    /// What to do about a loop that has gone round often.
    fn next_loop(&mut self, loader: &Loader, unit: Unit, threshold: u32) -> Next {
        if self.types_seen != loader.registry.growth() {
            self.types_changed(loader);
        }
        match self.declined_loops.contains(&unit) {
            true => Next::Interpret,
            false => self.prepare(loader, unit, threshold),
        }
    }
}

/// Words of memory a call of this method needs besides its argument array.
fn area_of(types: &Types, body: &NativeBody) -> usize {
    let words = |sig: &TypeSig| match sig {
        TypeSig::ByRef(inner) => types.struct_words(inner).unwrap_or(1),
        sig => types.struct_words(sig).unwrap_or(0),
    };
    body.args.iter().map(words).sum::<usize>() + words(&body.ret)
}

/// `T[]` and `T` for every primitive compiled code allocates arrays of. `None`
/// without a framework to look them up in.
fn element_types(loader: &Loader) -> Option<ElementTypes> {
    let mut out = [(TypeId::INVALID, TypeId::INVALID); ELEMENTS.len()];
    for (slot, primitive) in out.iter_mut().zip(ELEMENTS) {
        let element = loader.registry.find_type_by_name(primitive.full_name())?;
        *slot = (loader.registry.find_sz_array(element).unwrap_or(loader.core().array), element);
    }
    Some(out)
}

/// A getter or setter of one field and nothing else.
fn is_accessor(loader: &Loader, method: MethodId) -> bool {
    let MethodKind::Il(body) = &loader.registry.method(method).kind else { return false };
    if body.il.len() > 10 {
        return false;
    }
    let Ok(instructions) = rustclr_core::opcode::decode_all(&body.il) else { return false };
    instructions.len() <= 4 && instructions.iter().any(|i| matches!(i.op, Op::Ldfld | Op::Stfld))
}

/// Whether a method's body can run for a long time in one call.
fn loops(loader: &Loader, method: MethodId) -> bool {
    let MethodKind::Il(body) = &loader.registry.method(method).kind else { return false };
    // Undecodable IL is not compilable either; saying "no loop" leaves the
    // count in charge.
    rustclr_core::opcode::decode_all(&body.il)
        .is_ok_and(|all| all.iter().any(|ins| crate::kinds::targets(ins).into_iter().any(|t| t <= ins.offset)))
}

impl<A: Arch> NativeTier for NativeCodeTier<A> {
    fn name(&self) -> &'static str {
        A::NAME
    }

    fn skips(&self, method: MethodId) -> bool {
        self.inner.borrow().states.get(method.index()) == Some(&State::Declined)
    }

    fn fork(&self) -> Option<Box<dyn NativeTier>> {
        let mut tier = Self::with_threshold(self.threshold);
        let mine = self.inner.borrow();
        tier.set_inline(mine.backend.inline);
        tier.inner.get_mut().backend.hierarchy = mine.backend.hierarchy.fork();
        Some(Box::new(tier))
    }

    fn try_execute(
        &self,
        interp: &mut Interpreter,
        method: MethodId,
        args: &[Value],
        construction: Option<TypeId>,
    ) -> Option<ExecResult<Option<Value>>> {
        self.offer(interp, method.into(), args, construction)
    }

    fn enter_loop(&self, interp: &mut Interpreter) -> Option<ExecResult<Option<Value>>> {
        let (method, entry) = interp.at_loop()?;
        let frame = interp.host(interp.frame_count() - 1);
        let values: Vec<Value> = frame.args.iter().chain(&frame.locals).cloned().collect();
        self.offer(interp, Unit { method, entry: Some(entry) }, &values, None)
    }

    fn stats(&self) -> (usize, usize) {
        let inner = self.inner.borrow();
        (inner.backend.methods_compiled, inner.backend.bytes_emitted)
    }
}

/// Room below a compiled frame that starts at the limit: for the frame itself,
/// and for what it then has the interpreter do.
const MARGIN: i64 = 128 << 10;

impl<A: Arch> NativeCodeTier<A> {
    /// Runs `unit` if there is compiled code for it, or now is the time to make
    /// some.
    fn offer(
        &self,
        interp: &mut Interpreter,
        unit: Unit,
        args: &[Value],
        construction: Option<TypeId>,
    ) -> Option<ExecResult<Option<Value>>> {
        let budget = interp.native_stack.unwrap_or_else(crate::stack_budget) as i64;
        if self.active.get() == 0 {
            let here = 0u8;
            self.bottom.set(&here as *const u8 as i64 - budget);
            self.inner.borrow_mut().clear_retired();
        } else if self.crowded(budget) {
            return None;
        }
        // Asked about every loop at its first turn, whoever asks wants to see
        // them all compiled.
        let every = interp.loop_threshold == 1;
        let native = loop {
            let mut inner = self.inner.borrow_mut();
            let next = match unit.entry {
                None => inner.next(&interp.loader, unit.method, self.threshold),
                Some(_) => inner.next_loop(&interp.loader, unit, if every { 0 } else { self.threshold }),
            };
            drop(inner);
            match next {
                Next::Interpret => return None,
                Next::Run(native) => break native,
                Next::Bind => {
                    if interp.loader.bind_before_running(unit.method).is_err() {
                        self.inner.borrow_mut().decline(unit);
                        return None;
                    }
                }
                Next::Init(ty) => {
                    if interp.ensure_cctor_holding(ty, args).is_err() {
                        // Whoever uses the type raises that again.
                        self.inner.borrow_mut().decline(unit);
                        return None;
                    }
                }
            }
        };
        self.active.set(self.active.get() + 1);
        // SAFETY: a compiled method stays where it is while `active` is not
        // zero, and is not written to but through its table and cells.
        let run = |i: &mut Interpreter| unsafe { self.run(i, &*native, args, construction) };
        // It runs on a copy of what a reference points at, and the copy goes
        // back when it is over: until then nothing else may hold the object
        // that is to go into, a constructor's `this` least of all.
        let outcome = if args.iter().any(|a| matches!(a, Value::Ref(_))) { interp.with_roots(args, run) } else { run(interp) };
        self.active.set(self.active.get() - 1);
        outcome
    }

    /// Runs a compiled method.
    ///
    /// # Safety
    ///
    /// `native` stays compiled until this returns.
    unsafe fn run(
        &self,
        interp: &mut Interpreter,
        native: &Native,
        args: &[Value],
        construction: Option<TypeId>,
    ) -> Option<ExecResult<Option<Value>>> {
        let body = &native.body;
        let n = body.args.len();
        if args.len() != n {
            return None;
        }
        let tables = self.inner.borrow().backend.tables();
        // SAFETY: only added to, and never while a helper or this function has
        // a reference in use: each of these is let go before anything runs.
        let types = || unsafe { &(*tables).types };

        // Compiled code cannot follow a pointer to a frame's variable, a field
        // or a box, so it gets a copy of what is there.
        let copies = !body.entry_only && args.iter().any(|a| matches!(a, Value::Ref(_)));
        let lent = if copies { Some(interp.lend(args, body.touches_fields)?) } else { None };
        let passed: &[Value] = lent.as_deref().unwrap_or(args);

        // Almost every call fits on the stack.
        let mut few_words = [0i64; 16];
        let mut many_words = Vec::new();
        let words: &mut [i64] = if n + TAIL <= few_words.len() {
            &mut few_words[..n + TAIL]
        } else {
            many_words.resize(n + TAIL, 0);
            &mut many_words
        };
        // Structs and `ref` targets. Not touched through this vector again
        // until the call is over: compiled code holds addresses into it.
        let mut area = vec![0i64; native.area];

        let interp: *mut Interpreter = interp;
        // SAFETY: the interpreter and the tables outlive the call.
        let mut sink = unsafe { AllocSink::new(interp, tables) };

        // Refuses, rather than guesses, when a value is not what the signature
        // says; the interpreter then runs the call and reports whatever is odd.
        let mut used = 0;
        let mut writable: Vec<(usize, usize)> = Vec::new();
        for (i, (sig, value)) in body.args.iter().zip(passed).enumerate() {
            let types = types();
            words[i] = match (sig, value) {
                // In the hosted frame, as it came.
                (sig, _) if *sig == OPAQUE || body.entry_only && matches!(sig, TypeSig::ByRef(_)) => 0,
                (sig @ TypeSig::SzArray(_), Value::Obj(h)) => sink.array_of(*h, alloc::kind_of(sig)?)?,
                (TypeSig::SzArray(_), Value::Null) => 0,
                (TypeSig::ValueType(Token(layout)), value) => {
                    let into = &mut area[used..used + types.layouts[*layout as usize].words];
                    types.flatten(*layout, value, into)?;
                    used += into.len();
                    into.as_ptr() as i64
                }
                (TypeSig::ByRef(inner), Value::Ref(ByRef::ArrayElement { array, index })) => {
                    let kind = alloc::KIND_ARRAY + alloc::element_code(inner) as i64;
                    let descriptor = sink.array_of(*array, kind)?;
                    if descriptor == 0 || types.struct_words(inner).is_some() {
                        return None;
                    }
                    // SAFETY: `array_of` answers with the address of a
                    // descriptor the sink owns, or zero.
                    let descriptor = unsafe { *(descriptor as *const alloc::Descriptor) };
                    let width = Elem::of(inner).width() as i64;
                    if *index as i64 >= descriptor.length || descriptor.extent != descriptor.length * width {
                        return None;
                    }
                    descriptor.data + *index as i64 * width
                }
                (TypeSig::ByRef(inner), value) => {
                    let size = types.struct_words(inner).unwrap_or(1);
                    let into = &mut area[used..used + size];
                    match &**inner {
                        TypeSig::ValueType(Token(layout)) => types.flatten(*layout, value, into)?,
                        scalar => into[0] = scalar_word(scalar, value)?,
                    }
                    writable.push((i, used));
                    used += size;
                    into.as_ptr() as i64
                }
                (sig, value) => scalar_word(sig, value)?,
            };
        }
        let before = if writable.is_empty() { Vec::new() } else { area.clone() };

        let going_on = native.unit.entry.is_some();
        // SAFETY: nothing else is using the interpreter.
        let depth = unsafe { (*interp).frame_count() } - going_on as usize;
        if going_on {
            // SAFETY: as above.
            sink.entry_host = unsafe { body.host.adopt(&mut *interp) } as i64 + 1;
        } else if body.entry_only {
            // SAFETY: nothing else is using the interpreter.
            let mut given = unsafe { (*interp).argument_vec() };
            given.extend_from_slice(args);
            // SAFETY: likewise.
            match unsafe { body.host.enter(&mut *interp, given, construction) } {
                Ok(at) => sink.entry_host = at as i64 + 1,
                Err(e) => return Some(Err(e)),
            }
        }
        sink.link = A::LINK as i64;
        sink.host_limit = self.bottom.get();
        sink.stack_limit = A::own_stack().map_or(self.bottom.get() + MARGIN, |(_, bottom)| bottom + (64 << 10));
        sink.arguments = args;
        // SAFETY: as above.
        sink.types_seen = unsafe { (*interp).loader.registry.growth() };
        sink.tier = (self as *const Self as *const (), Self::recheck);
        sink.scan(words);
        sink.scan(&area);
        let context: *mut AllocSink = &mut sink;
        words[n + TAIL_SINK] = context as i64;
        words[n + TAIL_PARENT] = 0;
        words[n + TAIL_TABLE] = native.table.as_ptr() as i64;
        words[n + TAIL_RESULT] = area[used..].as_mut_ptr() as i64;

        // SAFETY: the page holds what this backend emitted for this method,
        // which reads `n` arguments and `TAIL` words of context and no more.
        // Everything they point at -- the sink, the area, the table and the
        // tables behind it -- outlives the call. The interpreter is told of the
        // frames for as long as they are there, and nobody holds a reference to
        // it meanwhile.
        let raw = unsafe {
            (*interp).native_activations.push(NativeActivation {
                context: context as *mut (),
                roots: alloc::activation_roots,
                trace: trace::activation,
                depth,
            });
            let raw = A::run(native.page.as_ptr() as *const u8, words.as_mut_ptr());
            (*interp).native_activations.pop();
            raw
        };
        // Compiled code wrote through the pointers, which the compiler of this
        // function knows nothing about.
        let area = core::hint::black_box(area);
        let sink = core::hint::black_box(&mut sink);
        // SAFETY: the frames are gone, and the reference to it that the caller
        // lent is this function's again.
        let interp = unsafe { &mut *interp };
        let types = types();

        let mut opaque = Value::Null;
        if sink.entry_host != 0 {
            let at = sink.entry_host as usize - 1;
            opaque = core::mem::replace(&mut interp.host(at).locals[body.host.result()], Value::Null);
            // One it had before it came here is the interpreter's to return from.
            if !going_on {
                interp.host_leave(at);
            }
        }
        for (i, at) in writable {
            let TypeSig::ByRef(inner) = &body.args[i] else { continue };
            let size = types.struct_words(inner).unwrap_or(1);
            if area[at..at + size] == before[at..at + size] {
                continue;
            }
            if let Value::Ref(r) = &args[i] {
                if let Err(e) = interp.store_through(r.clone(), value_of(types, inner, &area[at..at + size])) {
                    return Some(Err(e));
                }
            }
        }

        match sink.trap {
            0 => {}
            // It did nothing yet, for want of stack.
            alloc::TRAP_DEEP => return None,
            // Whatever the program answers with is as good as anything: the
            // interpreter looks at its exit code first.
            alloc::TRAP_EXIT => {}
            // Nothing can be re-run now, whatever went wrong: stores that
            // already happened stay done, so a fault is an exception and not a
            // refusal.
            trap => return Some(Err(crate::eh::raised(trap, sink))),
        }
        Some(Ok(match &body.ret {
            TypeSig::Void => None,
            sig if *sig == OPAQUE => Some(opaque),
            TypeSig::SzArray(_) => Some(widen(&TypeSig::Object, alloc::handle_of(raw))),
            sig @ TypeSig::ValueType(_) => Some(value_of(types, sig, &area[used..])),
            sig => Some(widen(sig, raw)),
        }))
    }
}

/// A struct or a scalar out of the words compiled code kept it in.
fn value_of(types: &Types, sig: &TypeSig, words: &[i64]) -> Value {
    match sig {
        TypeSig::ValueType(Token(layout)) => types.rebuild(*layout, words),
        sig => widen(sig, words[0]),
    }
}

/// Rebuilds the evaluation-stack value a resolved type calls for.
///
/// The stack type matters: an `int` result must come back as `Value::I32`, or
/// the very next `add` would promote to 64-bit and diverge from the
/// interpreter. Narrow types are truncated exactly as `conv` would.
pub(crate) fn widen(sig: &TypeSig, raw: i64) -> Value {
    match sig.unwrap_modifiers() {
        TypeSig::Boolean => Value::I32((raw as u8 != 0) as i32),
        TypeSig::I1 => Value::I32(raw as i8 as i32),
        TypeSig::U1 => Value::I32(raw as u8 as i32),
        TypeSig::I2 => Value::I32(raw as i16 as i32),
        TypeSig::U2 | TypeSig::Char => Value::I32(raw as u16 as i32),
        TypeSig::I4 | TypeSig::U4 => Value::I32(raw as i32),
        // A float arrives as its bit pattern, and reading it back as an
        // integer was a silent wrong answer of the worst kind: the *bits* were
        // right, so a method returning 1.0 handed back 4.6e18 and every check
        // downstream compared two numbers that were both wrong in the same way.
        TypeSig::R4 | TypeSig::R8 => Value::F(f64::from_bits(raw as u64)),
        // A handle's bits.
        TypeSig::Object | TypeSig::SzArray(_) if raw == 0 => Value::Null,
        TypeSig::Object | TypeSig::SzArray(_) => Value::Obj(Handle::from_bits(raw as u64)),
        _ => Value::I64(raw),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_narrow_type_comes_back_as_int32() {
        // A compiled body leaves 64 bits in a register; the stack type decides
        // how much of it is the answer.
        assert_eq!(widen(&TypeSig::I4, -1), Value::I32(-1));
        assert_eq!(widen(&TypeSig::I8, -1), Value::I64(-1));
        assert_eq!(widen(&TypeSig::Boolean, 5), Value::I32(1));
        assert_eq!(widen(&TypeSig::U1, 0x1FF), Value::I32(0xFF));
        assert_eq!(widen(&TypeSig::I2, 0xFFFF), Value::I32(-1));
    }

    /// The round trip is what has to hold: whatever goes in as a word must
    /// come back unchanged. Getting one side right and not the other is how a
    /// method returning 1.0 came back as 4.6e18 — correct bits, read as the
    /// wrong kind.
    #[test]
    fn every_scalar_survives_the_round_trip() {
        for value in [0.0, 1.0, -1.0, 0.25, 2.9289682539682538, f64::MIN, f64::MAX] {
            let raw = scalar_word(&TypeSig::R8, &Value::F(value)).expect("a double is a machine word");
            assert_eq!(widen(&TypeSig::R8, raw), Value::F(value), "{value} round-trips");
        }
        let handle = Value::Obj(Handle::from_bits(0x7_0000_0003));
        let raw = scalar_word(&TypeSig::Object, &handle).unwrap();
        assert_eq!(widen(&TypeSig::Object, raw), handle);
        assert_eq!(scalar_word(&TypeSig::I4, &Value::Null), None, "a reference is not a number");
        assert_eq!(scalar_word(&TypeSig::Object, &Value::I32(3)), None, "nor a number a reference");
    }

    #[test]
    fn the_default_threshold_leaves_cold_methods_interpreted() {
        let tier = crate::JitTier::new();
        assert!(tier.threshold > 1, "compiling everything on first call defeats tiering");
        assert_eq!(tier.compiled_count(), 0);
    }
}

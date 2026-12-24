//! What a method's metadata instructions mean in compiled code.
//!
//! A `call`, a `ldfld` or a `newobj` says nothing by itself: its operand is a
//! token, and what it pops, pushes and does is in the tables behind it. This
//! pass looks each one up, once, and leaves an [`Action`] for the walk and an
//! [`Effect`] for the type inference.
//!
//! What compiled code cannot do it leaves to the interpreter ([`crate::host`]):
//! such an instruction has an effect that says why, and no action. Only one
//! whose very effect is unknown declines the method.

use crate::alloc::{self, Class, Site};
use crate::dispatch::{is_overridable, is_plain_class, Assumption, Hierarchy};
use crate::kinds::Effect;
#[allow(unused_imports)]
use crate::prelude::*;
use crate::sigs::{is_supported, Bound, Types, OPAQUE};
use crate::translate::{Action, Callee, Cond, Elem, Place, Pure};
use crate::verify::MethodAnalysis;
use rustclr_core::opcode::{Instruction, Op};
use rustclr_core::{AssemblyId, CctorState, FieldId, Loader, MethodId, MethodInfo, MethodKind, TypeId, TypeKind};
use rustclr_metadata::{TableId, Token, TypeSig};

/// What [`plan`] found.
#[derive(Default)]
pub struct Planned {
    pub actions: BTreeMap<u32, Action>,
    pub effects: BTreeMap<u32, Effect>,
    /// The methods the body calls, in call-table order. An entry is empty
    /// until its method is compiled, and the interpreter makes the call then.
    pub table: Vec<MethodId>,
    /// Those the interpreter cannot be asked to call, because an argument is
    /// the address of something of ours: they have to be compiled first.
    pub must: BTreeSet<MethodId>,
    /// Whether it calls itself directly.
    pub recurses: bool,
    pub sites: Vec<Box<Site>>,
    /// The most arguments any of them takes; `None` when there are none.
    pub widest: Option<usize>,
    pub allocates: bool,
    /// Types whose static constructor runs, if they have one, before the body.
    pub inits: Vec<TypeId>,
    pub assumptions: Vec<Assumption>,
    /// Whether it reads or writes a field of a heap object, or a static.
    pub touches_fields: bool,
    /// The `constrained.` prefix of the call at each offset that has one.
    pub constrained: BTreeMap<u32, Token>,
    /// The string literals it loads.
    pub literals: Vec<Token>,
    /// What the calls spliced in from elsewhere name, and whether the receiver
    /// has a say in it: the interpreter's frame is of another method, and
    /// cannot look their tokens up.
    pub named: BTreeMap<u32, (MethodId, bool)>,
}

/// What the methods of one backend share.
pub struct Shared<'a> {
    pub types: &'a mut Types,
    pub classes: &'a mut Vec<Class>,
    pub hierarchy: &'a mut Hierarchy,
    /// Methods compiled code cannot call: they do not compile, or only the
    /// tier can enter them.
    pub refused: &'a HashSet<MethodId>,
    pub devirtualise: bool,
}

/// What [`plan`] is told about the instructions besides themselves.
pub struct Context<'a> {
    /// See [`crate::kinds::Body::bound`].
    pub bound: &'a dyn Fn(u32) -> bool,
    /// Whether the method may be among the refused itself, though nobody knows
    /// it yet.
    pub alone: bool,
    /// Whether a call of the method itself can go to the code this is for. It
    /// cannot go into the middle of a loop.
    pub whole: bool,
}

/// The number compiled code knows a class by.
pub fn class_index(classes: &mut Vec<Class>, loader: &Loader, ty: TypeId) -> i64 {
    if let Some(n) = classes.iter().position(|c| c.type_id == ty) {
        return n as i64;
    }
    classes.push(describe(loader, ty));
    classes.len() as i64 - 1
}

/// How instances of a class start, and the type of an array of them.
pub fn describe(loader: &Loader, ty: TypeId) -> Class {
    Class {
        type_id: ty,
        defaults: loader.default_instance_fields(ty),
        array: loader.registry.find_sz_array(ty).unwrap_or(loader.core().array),
    }
}

struct Planner<'a, 'b> {
    loader: &'a Loader,
    method: MethodId,
    assembly: AssemblyId,
    shared: &'a mut Shared<'b>,
    context: &'a Context<'a>,
    /// The offset of the instruction being looked up.
    at: u32,
    out: Planned,
}

/// Looks up every reachable instruction that names something in metadata.
pub fn plan(
    loader: &Loader,
    method: MethodId,
    instructions: &[Instruction],
    analysis: &MethodAnalysis,
    shared: &mut Shared<'_>,
    context: &Context<'_>,
) -> Result<Planned, String> {
    let assembly = loader.registry.method(method).assembly;
    let mut p = Planner { loader, method, assembly, shared, context, at: 0, out: Planned::default() };
    let mut constrained = None;
    for (i, ins) in instructions.iter().enumerate() {
        if ins.op == Op::Constrained {
            constrained = ins.operand.as_token();
            continue;
        }
        let constrained = constrained.take();
        if analysis.depth_at.contains_key(&ins.offset) {
            p.at = ins.offset;
            if let Some(token) = constrained {
                p.out.constrained.insert(ins.offset, token);
            }
            p.one(ins, instructions.get(i + 1).filter(|n| !analysis.block_leaders.contains(&n.offset)))?;
        }
    }
    p.out.inits.sort_unstable();
    p.out.inits.dedup();
    Ok(p.out)
}

impl Planner<'_, '_> {
    /// `next` is the instruction that follows and can only be reached from this
    /// one, if there is one.
    fn one(&mut self, ins: &Instruction, next: Option<&Instruction>) -> Result<(), String> {
        let token = || ins.operand.as_token().ok_or_else(|| "an instruction without its token".to_string());
        // What is noted on the way to finding out that it cannot be done.
        let before = (
            self.out.table.len(),
            self.out.sites.len(),
            self.out.inits.len(),
            self.out.widest,
            self.out.allocates,
            self.out.touches_fields,
        );
        let must = self.out.must.clone();
        let native = match ins.op {
            Op::Call | Op::Callvirt if self.out.constrained.contains_key(&ins.offset) => {
                Err("a call through a type parameter or on a boxed copy".into())
            }
            Op::Call | Op::Callvirt => self.call(token()?, ins.op == Op::Callvirt),
            Op::Newobj => self.new_object(token()?),
            Op::Newarr => self.new_array(token()?),
            Op::Ldelema => self.element_address(token()?),
            Op::Ldfld | Op::Ldflda | Op::Stfld => self.field(ins.op, token()?, next),
            Op::Ldsfld | Op::Stsfld => self.static_field(ins.op, token()?),
            Op::Initobj | Op::Ldobj | Op::Stobj => self.whole_struct(ins.op, token()?),
            Op::Isinst | Op::Castclass => self.cast(ins.op, token()?),
            Op::Ldstr => {
                self.out.literals.push(token()?);
                let effect = Effect { pops: Vec::new(), push: Some(TypeSig::Object), given: None };
                Ok((Action::Literal { cell: self.out.literals.len() - 1 }, effect))
            }
            Op::Box | Op::UnboxAny => self.boxing(ins.op, token()?),
            Op::Ldsflda | Op::Unbox | Op::Ldtoken | Op::Ldftn | Op::Ldvirtftn
            | Op::Sizeof | Op::Ldelem | Op::Stelem | Op::Cpobj | Op::Throw | Op::Calli => {
                Err(format!("`{}`", ins.op.name()))
            }
            Op::Jmp | Op::Mkrefany | Op::Refanyval | Op::Refanytype | Op::Arglist | Op::Endfilter => {
                return Err(format!("`{}`", ins.op.name()))
            }
            _ => return Ok(()),
        };
        match native {
            Ok((action, effect)) => {
                self.out.actions.insert(ins.offset, action);
                self.out.effects.insert(ins.offset, effect);
            }
            Err(why) => {
                let (table, sites, inits, widest, allocates, touches_fields) = before;
                self.out.table.truncate(table);
                self.out.sites.truncate(sites);
                self.out.inits.truncate(inits);
                self.out.must = must;
                (self.out.widest, self.out.allocates, self.out.touches_fields) = (widest, allocates, touches_fields);
                let effect = self.given(ins, why)?;
                self.out.effects.insert(ins.offset, effect);
            }
        }
        Ok(())
    }

    // -- what the interpreter does -----------------------------------------

    /// The effect of an instruction the interpreter runs, and `why` it does.
    fn given(&mut self, ins: &Instruction, why: String) -> Result<Effect, String> {
        let anything = |n: usize| vec![OPAQUE; n];
        let token = ins.operand.as_token();
        let (pops, push) = match ins.op {
            Op::Call | Op::Callvirt | Op::Newobj => {
                let token = token.ok_or("a call without its token")?;
                let method = match self.callee(token) {
                    Ok(method) => method,
                    Err(why) => {
                        // `T.Zero`, through `constrained.`.
                        let makes = ins.op == Op::Newobj;
                        let shape = self.loader.unresolved_call(self.assembly, token, makes);
                        let (pops, pushes) = shape.ok_or(why.clone())?;
                        let push = pushes.then_some(OPAQUE);
                        return Ok(Effect { pops: anything(pops), push, given: Some(why) });
                    }
                };
                let info = self.loader.registry.method(method);
                let owner = info.declaring_type;
                if ins.op == Op::Newobj {
                    (info.signature.params.len(), Some(self.shared.types.of_type(self.loader, owner)))
                } else if info.returns_void() {
                    (info.arg_count(), None)
                } else {
                    let named = self.loader.member_ref_type_args(self.assembly, token);
                    let bound = match self.loader.is_open(self.assembly, token) {
                        true => Bound::default(),
                        false => Bound {
                            owner: named.unwrap_or(&self.loader.registry.ty(owner).generic_args),
                            method: &info.generic_args,
                        },
                    };
                    let ret = &info.signature.return_type;
                    (info.arg_count(), Some(self.shared.types.resolve_in(self.loader, info.assembly, ret, bound)))
                }
            }
            Op::Ldfld | Op::Ldsfld => {
                let token = token.ok_or("a field access without its token")?;
                let field = self
                    .loader
                    .resolve_field_token(self.loader.assembly(self.assembly), token)
                    .ok_or("a field that is not loaded")?;
                let info = self.loader.registry.field(field);
                let owner = self.loader.registry.ty(info.declaring_type);
                let named = self.loader.member_ref_type_args(self.assembly, token);
                let bound = match self.loader.is_open(self.assembly, token) {
                    true => Bound::default(),
                    false => Bound { owner: named.unwrap_or(&owner.generic_args), method: &[] },
                };
                let written = self.loader.field_signature(self.assembly, token);
                let (assembly, sig) = written.unwrap_or((owner.assembly, &info.signature));
                // Code made at run time names `Item2` of a tuple, not of which
                // one, and the runtime's own tuple says `object`.
                let sig = match assembly == owner.assembly && self.loader.is_open_tuple(info.declaring_type) {
                    true => OPAQUE,
                    false => self.shared.types.resolve_in(self.loader, assembly, sig, bound),
                };
                ((ins.op == Op::Ldfld) as usize, Some(sig))
            }
            Op::Newarr | Op::UnboxAny | Op::Castclass | Op::Isinst | Op::Ldobj | Op::Ldelem => {
                let named = token.map_or(OPAQUE, |t| self.shown_type(t, ins.op == Op::Newarr));
                let push = match (ins.op, named) {
                    (Op::Newarr, sig) => sig,
                    // What it answers with is an object whatever it asked for.
                    (Op::Isinst | Op::Castclass, sig @ TypeSig::SzArray(_)) => sig,
                    (Op::Isinst | Op::Castclass, _) => TypeSig::Object,
                    (_, sig) => sig,
                };
                (if ins.op == Op::Ldelem { 2 } else { 1 }, Some(push))
            }
            Op::Calli => {
                let assembly = self.loader.assembly(self.assembly);
                let site = token.and_then(|t| self.loader.call_site_signature(assembly, t));
                let site = site.ok_or("a `calli` without a signature")?;
                let bound = Bound { owner: &[], method: &self.loader.registry.method(self.method).generic_args };
                let push = match site.return_type.unwrap_modifiers() {
                    TypeSig::Void => None,
                    ret => Some(self.shared.types.resolve_in(self.loader, self.assembly, ret, bound)),
                };
                (site.params.len() + site.has_this as usize + 1, push)
            }
            Op::Box => (1, Some(TypeSig::Object)),
            Op::Sizeof => (0, Some(TypeSig::I4)),
            Op::Throw => (1, None),
            // The rest makes pointers, tokens and the like, or nothing.
            op => {
                let (pops, push) =
                    crate::verify::stack_effect(op).ok_or_else(|| format!("`{}`", op.name()))?;
                (pops as usize, (push != 0).then_some(OPAQUE))
            }
        };
        // A reference the interpreter hands out is one of its own.
        let push = push.map(|sig| if matches!(sig, TypeSig::ByRef(_)) { OPAQUE } else { sig });
        Ok(Effect { pops: anything(pops), push, given: Some(why) })
    }

    // -- calls -------------------------------------------------------------

    fn callee(&self, token: Token) -> Result<MethodId, String> {
        self.loader
            .resolve_method_token(self.loader.assembly(self.assembly), token)
            .ok_or_else(|| "a call to a method that is not loaded".into())
    }

    /// The same for a call compiled code makes itself.
    fn closed_callee(&self, token: Token) -> Result<MethodId, String> {
        let method = self.callee(token)?;
        if self.loader.is_open(self.assembly, token) {
            let named = &self.loader.registry.method(method).qualified_name;
            return Err(format!("a call to `{named}`, with the caller's own type arguments"));
        }
        Ok(method)
    }

    /// The resolved arguments and result of a method, if all can be carried.
    fn signature(&mut self, info: &MethodInfo) -> Result<(Vec<TypeSig>, TypeSig), String> {
        let args = self.shared.types.args(self.loader, info);
        let ret = self.shared.types.ret(self.loader, info);
        if args.iter().all(is_supported) && (is_supported(&ret) || ret == TypeSig::Void) {
            Ok((args, ret))
        } else {
            Err(format!("a call to `{}`, whose signature the backend cannot carry", info.qualified_name))
        }
    }

    /// A method's place in the call table, once it is known to be callable.
    /// `by_ref` says an argument is an address, and `assumed` that no other
    /// override is loaded yet.
    fn target(&mut self, method: MethodId, args: usize, by_ref: bool, assumed: bool) -> Result<Callee, String> {
        let info = self.loader.registry.method(method);
        let named = &info.qualified_name;
        match &info.kind {
            MethodKind::Il(_) if info.is_runtime_async() => {
                return Err(format!("a call to `{named}`, which is asynchronous"))
            }
            MethodKind::Il(_) => {}
            _ => return Err(format!("a call to `{named}`, which is not IL")),
        }
        let itself = method == self.method && self.context.whole;
        if self.shared.refused.contains(&method) || itself && self.context.alone {
            return Err(format!("a call to `{named}`, which only the interpreter enters"));
        }
        // Each construction of a generic type runs its static constructor for
        // itself, and compiled code does not know which one it is in.
        let owner = self.loader.registry.ty(info.declaring_type);
        if owner.cctor.is_some() && (owner.generic_param_count != 0 || !owner.generic_args.is_empty()) {
            return Err(format!("a call to `{named}`, whose generic type has a static constructor"));
        }
        // Whatever else is called is compiled when it has been called often
        // enough, and by then its type is ready.
        if by_ref {
            self.ready(info.declaring_type)?;
            if !itself {
                self.out.must.insert(method);
            }
        }
        self.out.widest = self.out.widest.max(Some(args));
        if itself && !assumed {
            self.out.recurses = true;
            return Ok(Callee::Itself);
        }
        Ok(Callee::Table(self.entry(method, assumed)))
    }

    /// An entry of its own for each guess, which can then be withdrawn without
    /// touching the calls that are not one.
    fn entry(&mut self, method: MethodId, assumed: bool) -> usize {
        let guesses = |i: usize| self.out.assumptions.iter().any(|a| a.entry == Some(i));
        let known = self.out.table.iter().enumerate().find(|(i, m)| **m == method && !assumed && !guesses(*i));
        if let Some((i, _)) = known {
            return i;
        }
        self.out.table.push(method);
        self.out.table.len() - 1
    }

    /// Whether the static constructor of a type has run, or may as well run
    /// now. One the program spelled out runs when the program first touches
    /// the type and not a moment sooner, so that is left to the interpreter.
    fn ready(&mut self, ty: TypeId) -> Result<(), String> {
        let info = self.loader.registry.ty(ty);
        match info.cctor_state {
            _ if info.cctor.is_none() => Ok(()),
            CctorState::Done | CctorState::Running => Ok(()),
            CctorState::NotRun if info.before_field_init => {
                self.out.inits.push(ty);
                Ok(())
            }
            _ => Err(format!("the first use of `{}`, whose static constructor has to run", info.full_name())),
        }
    }

    fn place(&self, sig: &TypeSig) -> Result<Place, String> {
        let kind = alloc::kind_of(sig).ok_or("a value the backend cannot carry")?;
        Ok(Place { kind, words: self.shared.types.struct_words(sig) })
    }

    fn call(&mut self, token: Token, is_virtual: bool) -> Result<(Action, Effect), String> {
        let method = self.closed_callee(token)?;
        let info = self.loader.registry.method(method);
        // `base()` in a class that derives from `object`, and every other
        // constructor with nothing in it.
        if !is_virtual
            && info.name == ".ctor"
            && self.loader.registry.ty(info.declaring_type).kind == TypeKind::Class
            && (self.loader.registry.ty(info.declaring_type).is_named("System", "Object")
                || self.loader.constructor_does_nothing(method))
        {
            return Ok((Action::Nothing, Effect { pops: vec![TypeSig::Object], push: None, given: None }));
        }
        if let Some(pure) = self.pure(info) {
            return Ok(pure);
        }
        let (args, ret) = self.signature(info)?;
        let returns = if ret == TypeSig::Void { None } else { Some(self.place(&ret)?) };
        let effect = Effect { pops: args.clone(), push: returns.map(|_| ret.clone()), given: None };
        let is_virtual = is_virtual && info.signature.has_this;
        let by_ref = args.iter().any(|a| matches!(a, TypeSig::ByRef(_)));
        if (self.context.bound)(self.at) {
            self.out.named.insert(self.at, (method, is_virtual));
        }

        if is_virtual && self.shared.devirtualise {
            if let Some(cases) = crate::devirt::cases_for(self.loader, method) {
                return Ok((Action::Constant { cases }, effect));
            }
        }
        if !(is_virtual && is_overridable(self.loader, method)) {
            let callee = self.target(method, args.len(), by_ref, false)?;
            return Ok((Action::Call { callee, args: args.len(), returns, null_check: is_virtual }, effect));
        }
        if !self.shared.devirtualise {
            return Err(format!("a virtual call to `{}`", info.qualified_name));
        }
        let targets = self.shared.hierarchy.targets(self.loader, method)?;
        for (_, target) in &targets {
            // An override can return something narrower and take nothing else,
            // which resolves to the same thing here -- or the site is refused.
            let theirs = self.loader.registry.method(*target);
            if self.signature(theirs)? != (args.clone(), ret.clone()) {
                return Err(format!("a virtual call to `{}`, whose override differs", info.qualified_name));
            }
        }
        let first = targets[0].1;
        let mut entry = None;
        let assumed = targets.clone();
        let action = if targets.iter().all(|(_, m)| *m == first) {
            let callee = self.target(first, args.len(), by_ref, true)?;
            if let Callee::Table(i) = callee {
                entry = Some(i);
            }
            Action::Call { callee, args: args.len(), returns, null_check: true }
        } else {
            let mut site = Site::default();
            for (receiver, target) in targets {
                let entry = match self.target(target, args.len(), by_ref, false)? {
                    Callee::Table(i) => i,
                    Callee::Itself => self.entry(target, false),
                };
                site.targets.push((receiver.index() as u32, entry as u32));
            }
            self.out.sites.push(Box::new(site));
            Action::Virtual { site: self.out.sites.len() - 1, args: args.len(), returns }
        };
        self.out.assumptions.push(Assumption { declared: method, targets: assumed, entry });
        Ok((action, effect))
    }

    /// A native half the backend knows how to do in place.
    fn pure(&self, info: &MethodInfo) -> Option<(Action, Effect)> {
        use TypeSig as T;
        let owner = self.loader.registry.ty(info.declaring_type);
        if owner.assembly != AssemblyId(0) || owner.namespace != "System" {
            return None;
        }
        let params: Vec<&T> = info.signature.params.iter().map(|p| p.unwrap_modifiers()).collect();
        let ret = info.signature.return_type.unwrap_modifiers();
        let (pure, pops) = match (owner.name.as_str(), info.name.as_str(), params.as_slice()) {
            ("Math", "Max" | "Min", [a, b]) if a == b && ret == *a => {
                let unsigned = match a {
                    T::I1 | T::I2 | T::I4 | T::I8 => false,
                    T::U1 | T::U2 | T::U4 | T::U8 => true,
                    _ => return None,
                };
                let first_if = match (info.name == "Max", unsigned) {
                    (true, false) => Cond::GreaterOrEqual,
                    (true, true) => Cond::AboveOrEqual,
                    (false, false) => Cond::LessOrEqual,
                    (false, true) => Cond::BelowOrEqual,
                };
                (Pure::Pick(first_if), vec![(*a).clone(), (*b).clone()])
            }
            ("Math", "Abs", [a]) => match a {
                T::I4 => (Pure::Abs { int: true }, vec![T::I4]),
                T::I8 => (Pure::Abs { int: false }, vec![T::I8]),
                T::R8 | T::R4 => (Pure::AbsFloat, vec![(*a).clone()]),
                _ => return None,
            },
            ("String", "get_Length", []) => (Pure::Length, vec![T::Object]),
            ("String", "get_Chars", [T::I4]) => (Pure::Char, vec![T::Object, T::I4]),
            _ => return None,
        };
        Some((Action::Pure(pure), Effect { pops, push: Some(ret.clone()), given: None }))
    }

    // -- making things -----------------------------------------------------

    fn new_object(&mut self, token: Token) -> Result<(Action, Effect), String> {
        let constructor = self.closed_callee(token)?;
        let info = self.loader.registry.method(constructor);
        let ty = info.declaring_type;
        let named = self.loader.registry.ty(ty).full_name();
        if token.table() == Some(TableId::MemberRef)
            && self.loader.member_ref_type_args(self.assembly, token).is_some_and(|a| !a.is_empty())
        {
            return Err(format!("`new {named}`, a generic type"));
        }
        if self.loader.registry.ty(ty).kind == TypeKind::ValueType {
            let layout = self
                .shared
                .types
                .layout_of(self.loader, ty)
                .ok_or_else(|| format!("`new {named}`, a struct the backend cannot carry"))?;
            let sig = TypeSig::ValueType(Token(layout));
            let words = self.shared.types.layouts[layout as usize].words;
            let (args, _) = self.signature(info)?;
            // Spliced in, only compiled code can make it: `this` is an address.
            let by_ref = (self.context.bound)(self.at) || args[1..].iter().any(|a| matches!(a, TypeSig::ByRef(_)));
            let callee = self.target(constructor, args.len(), by_ref, false)?;
            let effect = Effect { pops: args[1..].to_vec(), push: Some(sig), given: None };
            return Ok((Action::NewStruct { callee, args: args.len(), words }, effect));
        }
        let is_object = self.loader.registry.ty(ty).is_named("System", "Object");
        if !is_object && (!is_plain_class(self.loader, ty) || self.loader.registry.ty(ty).is_abstract) {
            return Err(format!("`new {named}`"));
        }
        // Its zero is one of the construction the field names, which only the
        // interpreter makes.
        if self.loader.registry.base_chain(ty).any(|t| {
            self.loader.registry.ty(t).instance_fields.iter().any(|f| {
                let sig = &self.loader.registry.field(*f).signature;
                matches!(sig.unwrap_modifiers(), TypeSig::GenericInst { is_value_type: true, .. })
            })
        }) {
            return Err(format!("`new {named}`, which holds a generic struct"));
        }
        self.out.allocates = true;
        self.ready(ty)?;
        let class = class_index(self.shared.classes, self.loader, ty);
        if is_object || self.loader.constructor_does_nothing(constructor) {
            let effect = Effect { pops: Vec::new(), push: Some(TypeSig::Object), given: None };
            return Ok((Action::NewObject { class, constructor: None }, effect));
        }
        let (args, _) = self.signature(info)?;
        let by_ref = args[1..].iter().any(|a| matches!(a, TypeSig::ByRef(_)));
        let callee = self.target(constructor, args.len(), by_ref, false)?;
        if (self.context.bound)(self.at) {
            self.out.named.insert(self.at, (constructor, false));
        }
        let effect = Effect { pops: args[1..].to_vec(), push: Some(TypeSig::Object), given: None };
        Ok((Action::NewObject { class, constructor: Some((callee, args.len())) }, effect))
    }

    /// The type a token names, or an array of it, as compiled code sees it: the
    /// method's own type arguments count as what they are.
    fn shown_type(&mut self, token: Token, array: bool) -> TypeSig {
        let assembly = self.loader.assembly(self.assembly);
        let types = &mut *self.shared.types;
        if token.table() == Some(TableId::TypeSpec) {
            let Some(raw) = assembly.type_specs.get(&token.row()) else { return OPAQUE };
            let bound = Bound { owner: &[], method: &self.loader.registry.method(self.method).generic_args };
            return match array {
                true => types.resolve_in(self.loader, self.assembly, &TypeSig::SzArray(Box::new(raw.clone())), bound),
                false => types.resolve_in(self.loader, self.assembly, raw, bound),
            };
        }
        match self.loader.resolve_type_token(assembly, token) {
            Some(ty) if array => types.array_of(self.loader, ty),
            Some(ty) => types.of_type(self.loader, ty),
            None => OPAQUE,
        }
    }

    /// The type a token names, as compiled code sees it and as the runtime does.
    fn named_type(&mut self, token: Token) -> Result<(TypeSig, TypeId), String> {
        let assembly = self.loader.assembly(self.assembly);
        let ty = self
            .loader
            .resolve_type_token(assembly, token)
            .ok_or("a type that is not loaded")?;
        let sig = match token.table() {
            Some(TableId::TypeSpec) => {
                let raw = assembly.type_specs.get(&token.row()).ok_or("a type that is not loaded")?;
                if mentions_parameter(raw) {
                    return Err("a type that depends on a type parameter".into());
                }
                self.shared.types.resolve(self.loader, self.assembly, raw)
            }
            _ => self.shared.types.of_type(self.loader, ty),
        };
        if sig == OPAQUE {
            return Err(format!("the type `{}`", self.loader.registry.ty(ty).full_name()));
        }
        Ok((sig, ty))
    }

    fn new_array(&mut self, token: Token) -> Result<(Action, Effect), String> {
        let (sig, ty) = self.named_type(token)?;
        // `new int[4][]`: elements that are `int[]`s, not just arrays.
        let ty = self.loader.vector_spec(self.assembly, token).unwrap_or(ty);
        let info = self.loader.registry.ty(ty);
        let kind = match &sig {
            TypeSig::Object | TypeSig::SzArray(_) if !matches!(info.kind, TypeKind::Enum | TypeKind::ValueType) => {
                alloc::ELEMENT_REF + class_index(self.shared.classes, self.loader, ty)
            }
            // An enum's array is not stored as its underlying integers.
            _ => info
                .primitive
                .filter(|_| info.kind == TypeKind::Primitive)
                .and_then(alloc::element_kind_of)
                .ok_or_else(|| format!("an array of `{}`", info.full_name()))?,
        };
        self.out.allocates = true;
        let effect = Effect { pops: vec![TypeSig::I8], push: Some(TypeSig::SzArray(Box::new(sig))), given: None };
        Ok((Action::NewArray { kind }, effect))
    }

    fn element_address(&mut self, token: Token) -> Result<(Action, Effect), String> {
        let (sig, ty) = self.named_type(token)?;
        let info = self.loader.registry.ty(ty);
        let width = match info.primitive.filter(|_| info.kind == TypeKind::Primitive) {
            Some(p) if alloc::element_kind_of(p).is_some() => Elem::of(&sig).width(),
            _ => return Err(format!("the address of an element of type `{}`", info.full_name())),
        };
        let pops = vec![TypeSig::SzArray(Box::new(sig.clone())), TypeSig::I8];
        Ok((Action::ElementAddress { width }, Effect { pops, push: Some(TypeSig::ByRef(Box::new(sig))), given: None }))
    }

    // -- fields ------------------------------------------------------------

    fn field_of(&mut self, token: Token) -> Result<(FieldId, TypeSig, String), String> {
        let field = self
            .loader
            .resolve_field_token(self.loader.assembly(self.assembly), token)
            .ok_or("a field that is not loaded")?;
        let info = self.loader.registry.field(field);
        let owner = self.loader.registry.ty(info.declaring_type);
        let named = format!("`{}.{}`", owner.full_name(), info.name);
        let written = self.loader.field_signature(self.assembly, token);
        let (assembly, sig) = written.unwrap_or((owner.assembly, &info.signature));
        let sig = self.shared.types.resolve(self.loader, assembly, sig);
        if !is_supported(&sig) {
            return Err(format!("the field {named}, whose type the backend cannot carry"));
        }
        Ok((field, sig, named))
    }

    fn field(&mut self, op: Op, token: Token, next: Option<&Instruction>) -> Result<(Action, Effect), String> {
        let (field, sig, named) = self.field_of(token)?;
        let owner = self.loader.registry.field(field).declaring_type;
        if self.loader.registry.field(field).is_static {
            return Err(format!("the static field {named} reached through an object"));
        }
        let place = self.place(&sig)?;
        if self.loader.registry.ty(owner).kind == TypeKind::ValueType {
            let layout = self
                .shared
                .types
                .layout_of(self.loader, owner)
                .ok_or_else(|| format!("the field {named} of a struct the backend cannot carry"))?;
            let slot = self
                .loader
                .registry
                .ty(owner)
                .instance_fields
                .iter()
                .position(|f| *f == field)
                .ok_or("a field its struct does not have")?;
            let word = self.shared.types.layouts[layout as usize].fields[slot].word;
            let address = TypeSig::ByRef(Box::new(TypeSig::ValueType(Token(layout))));
            return Ok(match op {
                Op::Ldfld => (
                    Action::LoadWord { word, elem: Elem::of(&sig), place },
                    Effect { pops: vec![address], push: Some(sig), given: None },
                ),
                Op::Stfld => (Action::StoreWord { word, place }, Effect { pops: vec![address, sig], push: None, given: None }),
                // A handle in memory, a descriptor in a register: there is no
                // address that is both.
                _ if alloc::is_array(place.kind) || place.kind == alloc::KIND_REF => {
                    return Err(format!("the address of the field {named}"))
                }
                _ => (
                    Action::WordAddress { word },
                    Effect { pops: vec![address], push: Some(TypeSig::ByRef(Box::new(sig))), given: None },
                ),
            });
        }

        let definition = self.loader.registry.ty(owner).generic_definition.unwrap_or(owner);
        let native_base = self
            .loader
            .registry
            .base_chain(definition)
            .any(|t| self.loader.is_framework_type(t) && !self.loader.registry.ty(t).is_named("System", "Object"));
        if self.loader.registry.ty(owner).kind != TypeKind::Class || native_base {
            return Err(format!("the field {named} of a type the runtime implements"));
        }
        let slot = self.loader.instance_field_slot(field).ok_or("a field without a slot")?;
        self.out.touches_fields = true;
        Ok(match op {
            Op::Ldfld => {
                (Action::LoadField { slot, place }, Effect { pops: vec![TypeSig::Object], push: Some(sig), given: None })
            }
            Op::Stfld => {
                (Action::StoreField { slot, place }, Effect { pops: vec![TypeSig::Object, sig], push: None, given: None })
            }
            // `this.position.X`: the address of a struct inside a heap object,
            // which compiled code has no way to hold -- but it is only wanted
            // to read one field, and a copy answers that as well.
            _ if place.words.is_some() && next.is_some_and(|n| n.op == Op::Ldfld) => {
                (Action::LoadField { slot, place }, Effect { pops: vec![TypeSig::Object], push: Some(sig), given: None })
            }
            _ => return Err(format!("the address of the field {named}")),
        })
    }

    fn static_field(&mut self, op: Op, token: Token) -> Result<(Action, Effect), String> {
        let (field, sig, named) = self.field_of(token)?;
        let owner = self.loader.registry.field(field).declaring_type;
        let ty = self.loader.registry.ty(owner);
        if ty.generic_param_count != 0 || !ty.generic_args.is_empty() || self.loader.is_framework_type(owner) {
            return Err(format!("the static field {named}"));
        }
        let place = self.place(&sig)?;
        self.ready(owner)?;
        self.out.touches_fields = true;
        let field = field.index() as i64;
        Ok(if op == Op::Ldsfld {
            (Action::LoadStatic { field, place }, Effect { pops: Vec::new(), push: Some(sig), given: None })
        } else {
            (Action::StoreStatic { field, place }, Effect { pops: vec![sig], push: None, given: None })
        })
    }

    fn whole_struct(&mut self, op: Op, token: Token) -> Result<(Action, Effect), String> {
        let (sig, ty) = self.named_type(token)?;
        let words = self
            .shared
            .types
            .struct_words(&sig)
            .ok_or_else(|| format!("`{}` on `{}`", op.name(), self.loader.registry.ty(ty).full_name()))?;
        let address = TypeSig::ByRef(Box::new(sig.clone()));
        Ok(match op {
            Op::Initobj => (Action::Clear { words }, Effect { pops: vec![address], push: None, given: None }),
            Op::Ldobj => (Action::LoadObject { words }, Effect { pops: vec![address], push: Some(sig), given: None }),
            _ => (Action::StoreObject { words }, Effect { pops: vec![address, sig], push: None, given: None }),
        })
    }

    /// Of a value type, but for a `Nullable<T>`, whose box is one of a `T`.
    fn boxing(&mut self, op: Op, token: Token) -> Result<(Action, Effect), String> {
        let (sig, ty) = self.named_type(token)?;
        let info = self.loader.registry.ty(ty);
        let place = self.place(&sig)?;
        if !info.kind.is_value_like()
            || info.is_named("System", "Nullable`1")
            || (op == Op::UnboxAny && place.words.is_some())
        {
            return Err(format!("`{}` of `{}`", op.name(), info.full_name()));
        }
        let (ty, kind) = (ty.index() as i64, place.kind);
        Ok(if op == Op::Box {
            self.out.allocates = true;
            (Action::Box { ty, kind }, Effect { pops: vec![sig], push: Some(TypeSig::Object), given: None })
        } else {
            (Action::Unbox { ty, kind }, Effect { pops: vec![TypeSig::Object], push: Some(sig), given: None })
        })
    }

    /// Only to a program's own class or interface: the runtime decides about
    /// its own types, arrays and constructions with rules that live in the
    /// interpreter.
    fn cast(&mut self, op: Op, token: Token) -> Result<(Action, Effect), String> {
        let (_, ty) = self.named_type(token)?;
        let info = self.loader.registry.ty(ty);
        if token.table() == Some(TableId::TypeSpec)
            || !matches!(info.kind, TypeKind::Class | TypeKind::Interface)
            || info.generic_param_count != 0
            || self.loader.is_framework_type(ty)
        {
            return Err(format!("`{}` to `{}`", op.name(), info.full_name()));
        }
        let effect = Effect { pops: vec![TypeSig::Object], push: Some(TypeSig::Object), given: None };
        Ok((Action::Cast { ty: ty.index() as i64, must: op == Op::Castclass }, effect))
    }
}

/// Whether a signature names a type parameter anywhere, which erased code
/// cannot put a type to.
fn mentions_parameter(sig: &TypeSig) -> bool {
    match sig.unwrap_modifiers() {
        TypeSig::Var(_) | TypeSig::MVar(_) => true,
        TypeSig::SzArray(inner) | TypeSig::ByRef(inner) | TypeSig::Ptr(inner) => mentions_parameter(inner),
        TypeSig::Array { element, .. } => mentions_parameter(element),
        TypeSig::GenericInst { args, .. } => args.iter().any(mentions_parameter),
        _ => false,
    }
}

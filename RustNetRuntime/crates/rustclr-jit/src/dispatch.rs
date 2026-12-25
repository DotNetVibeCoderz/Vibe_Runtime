//! Which methods a virtual call can reach.
//!
//! Compiled code cannot ask the interpreter to resolve a call, so everything a
//! call site could reach has to be known, and compiled, before the site runs.
//! [`Hierarchy::targets`] works that out from the types that are loaded.
//!
//! # A guess that is checked
//!
//! `Assembly.Load` can bring in another implementation later. Every answer is
//! therefore remembered as an [`Assumption`], and when the registry has grown
//! the tier asks again: if an answer changed, the calls made because of it are
//! handed to the interpreter, and the method is compiled afresh the next time
//! it is called. That may happen while the method runs -- something it had the
//! interpreter do loaded the type -- which is why the calls go through a table
//! that can be changed under it.

#[allow(unused_imports)]
use crate::prelude::*;
use core::cell::UnsafeCell;
use core::sync::atomic::{AtomicBool, Ordering};
use rustclr_core::{Loader, MethodId, MethodKind, TypeId, TypeKind};
use rustclr_metadata::method_attributes;

/// Receiver types one call site may meet. More than this and the site is
/// `object.ToString()` by another name.
const MAX_RECEIVERS: usize = 256;

/// Different methods one call site may reach: each has to be compiled before
/// the caller runs at all.
const MAX_TARGETS: usize = 48;

/// Every receiver type a virtual call can meet and the method it runs.
pub type Targets = Vec<(TypeId, MethodId)>;

/// An answer compiled code was built on.
#[derive(Debug, Clone, PartialEq)]
pub struct Assumption {
    pub declared: MethodId,
    pub targets: Targets,
    /// The call-table entry calls go to because of it, if they do not look at
    /// the receiver first. Emptied when the answer changes: the call is then
    /// the interpreter's.
    pub entry: Option<usize>,
}

/// The concrete types up to some point in the registry, by the program's own
/// classes and interfaces they can be used as.
#[derive(Debug, Default, Clone)]
struct Index {
    /// Types it covers, counted from the start of the registry.
    seen: usize,
    /// Those of them that were only a name then and are more by now.
    seen_later: usize,
    concrete: HashMap<TypeId, Vec<TypeId>>,
}

/// The newest [`Index`] a thread of the program made for all of them. Whoever
/// finds it in use does without: it saves work, and nothing depends on it.
#[derive(Debug, Default)]
struct Newest {
    busy: AtomicBool,
    index: UnsafeCell<Arc<Index>>,
}

// SAFETY: `index` is touched by whoever set `busy`, one at a time.
unsafe impl Sync for Newest {}

impl Newest {
    fn with<R>(&self, f: impl FnOnce(&mut Arc<Index>) -> R) -> Option<R> {
        if self.busy.swap(true, Ordering::Acquire) {
            return None;
        }
        // SAFETY: `busy` was free, and is ours until the store below.
        let r = f(unsafe { &mut *self.index.get() });
        self.busy.store(false, Ordering::Release);
        Some(r)
    }
}

/// How many types a thread indexes for itself before it does so for all.
const FOR_ALL: usize = 256;

/// The loaded concrete types, by everything they can be used as.
///
/// Threads have equal registries (the same growth in the same order), so what
/// one worked out about the first so many types serves the others: `base`. What
/// came since, each has in `since`.
#[derive(Debug, Default)]
pub struct Hierarchy {
    base: Arc<Index>,
    since: Index,
    newest: Arc<Newest>,
    /// What each virtual method resolved to, or why it did not.
    known: HashMap<MethodId, Result<Targets, String>>,
}

/// Whether objects of this class are what they look like: fields in slots, a
/// type id, and no native half. A program's `class Rows : List<int>` is not.
pub fn is_plain_class(loader: &Loader, ty: TypeId) -> bool {
    let info = loader.registry.ty(ty);
    info.kind == TypeKind::Class
        && info.generic_param_count == 0
        && info.generic_args.is_empty()
        && loader.registry.base_chain(ty).all(|t| {
            !loader.is_framework_type(t) || loader.registry.ty(t).is_named("System", "Object")
        })
}

impl Hierarchy {
    /// The one of another thread of the same program.
    pub fn fork(&self) -> Self {
        Self { newest: self.newest.clone(), ..Self::default() }
    }

    /// Forgets what types loaded since may have changed. Answers whether there
    /// was any of that.
    pub fn refresh(&mut self, loader: &Loader) -> bool {
        // Most threads never ask what a virtual call reaches.
        !self.known.is_empty() && self.bring_up_to_date(loader)
    }

    fn bring_up_to_date(&mut self, loader: &Loader) -> bool {
        let count = loader.registry.type_count();
        let later = loader.registry.defined_later();
        if self.since.seen == count && self.since.seen_later == later.len() {
            return false;
        }
        let before = self.known.len();
        if let Some(newest) = self.newest.with(|n| n.clone()) {
            if newest.seen > self.since.seen && newest.seen <= count && newest.seen_later <= later.len() {
                self.since = Index { seen: newest.seen, seen_later: newest.seen_later, concrete: HashMap::new() };
                self.base = newest;
                self.known.clear();
            }
        }
        let since = &mut self.since;
        let mut touched: HashSet<TypeId> = HashSet::new();
        let became = later[since.seen_later..].iter().filter(|t| t.index() < since.seen).map(|t| loader.registry.ty(*t));
        for ty in became.chain(loader.registry.iter_types().skip(since.seen)) {
            if ty.is_abstract || ty.kind == TypeKind::Interface || ty.is_array() {
                continue;
            }
            for usable_as in supertypes(loader, ty.id) {
                // See `resolve`, which has no use for the others.
                if !loader.is_framework_type(usable_as) {
                    since.concrete.entry(usable_as).or_default().push(ty.id);
                    touched.insert(usable_as);
                }
            }
        }
        (since.seen, since.seen_later) = (count, later.len());
        if count - self.base.seen >= FOR_ALL {
            let all = Arc::make_mut(&mut self.base);
            for (usable_as, types) in core::mem::take(&mut since.concrete) {
                all.concrete.entry(usable_as).or_default().extend(types);
            }
            (all.seen, all.seen_later) = (since.seen, since.seen_later);
            let base = &self.base;
            self.newest.with(|n| {
                if n.seen < base.seen {
                    *n = base.clone();
                }
            });
        }
        self.known.retain(|declared, _| !touched.contains(&loader.registry.method(*declared).declaring_type));
        self.known.len() != before
    }

    /// Everything a `callvirt` of `declared` can reach.
    pub fn targets(&mut self, loader: &Loader, declared: MethodId) -> Result<Targets, String> {
        self.bring_up_to_date(loader);
        if let Some(known) = self.known.get(&declared) {
            return known.clone();
        }
        let found = self.resolve(loader, declared);
        self.known.insert(declared, found.clone());
        found
    }

    /// Whether an earlier answer still stands.
    pub fn holds(&mut self, loader: &Loader, assumption: &Assumption) -> bool {
        self.targets(loader, assumption.declared).is_ok_and(|now| now == assumption.targets)
    }

    fn resolve(&self, loader: &Loader, declared: MethodId) -> Result<Targets, String> {
        let info = loader.registry.method(declared);
        let declaring = loader.registry.ty(info.declaring_type);
        let named = || format!("`{}`", info.qualified_name);
        // A framework interface has implementers the runtime provides natively,
        // and a generic one may be implemented several times over.
        if loader.is_framework_type(info.declaring_type) {
            return Err(format!("a virtual call to the framework's {}", named()));
        }
        if declaring.generic_param_count != 0 || !declaring.generic_args.is_empty() {
            return Err(format!("a virtual call to {}, on a generic type", named()));
        }
        let of = |index: &Index| index.concrete.get(&info.declaring_type).cloned().unwrap_or_default();
        let receivers = [of(&self.base), of(&self.since)].concat();
        if receivers.is_empty() {
            return Err(format!("a virtual call to {}, which nothing loaded implements", named()));
        }
        if receivers.len() > MAX_RECEIVERS {
            return Err(format!("a virtual call to {}, which too many types implement", named()));
        }
        let mut targets = Targets::new();
        for receiver in &receivers {
            if !is_plain_class(loader, *receiver) {
                return Err(format!(
                    "a virtual call to {}, which `{}` implements",
                    named(),
                    loader.registry.ty(*receiver).full_name()
                ));
            }
            match implementation(loader, *receiver, declared) {
                Some(m) if matches!(loader.registry.method(m).kind, MethodKind::Il(_)) => {
                    targets.push((*receiver, m));
                }
                _ => return Err(format!("a virtual call to {}, which is not all IL", named())),
            }
        }
        targets.sort_unstable();
        targets.dedup();
        let methods: BTreeSet<MethodId> = targets.iter().map(|(_, m)| *m).collect();
        if methods.len() > MAX_TARGETS {
            return Err(format!("a virtual call to {}, with too many implementations", named()));
        }
        Ok(targets)
    }
}

/// The method a receiver of exactly this type runs. The same steps, in the same
/// order, as the interpreter's `resolve_virtual`, short of its native ones.
fn implementation(loader: &Loader, receiver: TypeId, declared: MethodId) -> Option<MethodId> {
    let info = loader.registry.method(declared);
    if loader.registry.ty(info.declaring_type).kind != TypeKind::Interface {
        return loader.registry.resolve_virtual(receiver, info.vtable_slot?);
    }
    let found = loader
        .explicit_implementation(receiver, declared)
        .or_else(|| loader.implementation_by_name(receiver, declared))?;
    // Matched by name, that can be the base's method where the receiver
    // overrides it.
    let hit = loader.registry.method(found);
    if let (true, Some(slot)) = (hit.is_virtual(), hit.vtable_slot) {
        if let Some(m) = loader.registry.resolve_virtual(receiver, slot) {
            if loader.registry.method(m).name == hit.name {
                return Some(m);
            }
        }
    }
    Some(found)
}

/// Whether a `callvirt` of this method needs the receiver to be resolved.
/// `callvirt` is also how C# spells a null check on an ordinary call.
pub fn is_overridable(loader: &Loader, method: MethodId) -> bool {
    let info = loader.registry.method(method);
    info.is_virtual()
        && info.flags & method_attributes::FINAL == 0
        && !loader.registry.ty(info.declaring_type).is_sealed
}

/// `ty`, its bases, and every interface any of them implements.
fn supertypes(loader: &Loader, ty: TypeId) -> BTreeSet<TypeId> {
    let mut all = BTreeSet::new();
    let mut pending: Vec<TypeId> = loader.registry.base_chain(ty).collect();
    while let Some(next) = pending.pop() {
        if !next.is_valid() || !all.insert(next) {
            continue;
        }
        let info = loader.registry.ty(next);
        pending.extend(info.interfaces.iter().copied());
        // A construction may predate its definition's interface list, and an
        // interface list may name the definition: either stands for the other.
        pending.extend(info.generic_definition);
    }
    all
}

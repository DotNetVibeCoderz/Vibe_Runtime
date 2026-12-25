//! What the threads of one program share besides the heap, the statics and the
//! monitors: which classes have run their constructors, and the objects whose
//! identity a program may rely on.
//!
//! Each thread runs on its own copy of the loader ([`crate::Interpreter::worker`]),
//! taken when the thread starts. A copy that says a class has not been
//! initialised says only that it had not been *then*: a pool worker started
//! before `static readonly Cache Instance = new()` was first touched would make
//! a second instance and put it in the place of the first.

use crate::prelude::*;
use crate::types::TypeId;
use rustclr_gc::Handle;

#[cfg(feature = "threads")]
use rustclr_thread::sync::{Arc, Mutex};
#[cfg(feature = "threads")]
type ThreadId = rustclr_thread::thread::ThreadId;
#[cfg(not(feature = "threads"))]
type ThreadId = ();

#[derive(Debug, Clone, Copy)]
enum Constructor {
    Running(ThreadId),
    Done,
    /// With the `TypeInitializationException` that says so, which every later
    /// use of the class raises again. Null when what went wrong was no
    /// managed exception.
    Failed(Handle),
}

/// What a thread about to use a class has to do.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Turn {
    /// Run its constructor, then say so with [`Process::constructed`].
    Run,
    Ready,
    /// Another thread runs it: wait for that one, then ask again.
    Wait,
    /// Use the class as it is. This thread runs its constructor already, or
    /// runs one that the thread running it waits for (ECMA-335 II.10.5.3.3).
    AsItIs,
    Failed(Handle),
}

#[derive(Default)]
struct State {
    constructors: HashMap<TypeId, Constructor>,
    /// Which class a thread waits for.
    waiting: Vec<(ThreadId, TypeId)>,
    types: HashMap<TypeId, Handle>,
    strings: HashMap<StringKey, Handle>,
    constants: HashMap<ConstantKey, Handle>,
}

/// Data in the image of an assembly: whose, which field's row, and as an array
/// of what.
type ConstantKey = (u32, u32, TypeId);

/// The hash of a string, and how many others with that hash came before it.
/// Not the text: the string that is kept has that already.
type StringKey = (u32, u32);

#[derive(Clone, Default)]
pub struct Process {
    #[cfg(feature = "threads")]
    state: Arc<Mutex<State>>,
    #[cfg(not(feature = "threads"))]
    state: alloc::rc::Rc<core::cell::RefCell<State>>,
}

impl Process {
    fn with<R>(&self, f: impl FnOnce(&mut State) -> R) -> R {
        #[cfg(feature = "threads")]
        return f(&mut self.state.lock().expect("the program's shared state is poisoned"));
        #[cfg(not(feature = "threads"))]
        f(&mut self.state.borrow_mut())
    }

    #[cfg(feature = "threads")]
    fn me() -> ThreadId {
        rustclr_thread::thread::current().id()
    }
    #[cfg(not(feature = "threads"))]
    fn me() -> ThreadId {}

    /// Asks for the constructor of `ty`.
    pub fn construct(&self, ty: TypeId) -> Turn {
        let me = Self::me();
        self.with(|state| {
            let mut owner = match state.constructors.get(&ty) {
                None => {
                    state.constructors.insert(ty, Constructor::Running(me));
                    return Turn::Run;
                }
                Some(Constructor::Done) => return Turn::Ready,
                Some(Constructor::Failed(with)) => return Turn::Failed(*with),
                Some(Constructor::Running(owner)) => *owner,
            };
            loop {
                if owner == me {
                    return Turn::AsItIs;
                }
                let Some((_, ty)) = state.waiting.iter().find(|(thread, _)| *thread == owner) else { break };
                let Some(Constructor::Running(next)) = state.constructors.get(ty) else { break };
                owner = *next;
            }
            state.waiting.push((me, ty));
            Turn::Wait
        })
    }

    /// This thread waits for no class any more.
    pub fn waited(&self) {
        let me = Self::me();
        self.with(|state| state.waiting.retain(|(thread, _)| *thread != me));
    }

    /// The constructor of `ty` has run, or thrown `failed`.
    pub fn constructed(&self, ty: TypeId, failed: Option<Handle>) {
        let now = failed.map_or(Constructor::Done, Constructor::Failed);
        self.with(|state| state.constructors.insert(ty, now));
    }

    /// The one `System.Type` of a type, once any thread has made it.
    pub fn type_object(&self, ty: TypeId) -> Option<Handle> {
        self.with(|state| state.types.get(&ty).copied())
    }

    /// Offers `made` as that object; the answer is the one to use.
    pub fn keep_type_object(&self, ty: TypeId, made: Handle) -> Handle {
        self.with(|state| *state.types.entry(ty).or_insert(made))
    }

    /// The one array with the constant data of a field, once there is one:
    /// `"zstd"u8` stands at one address however often it is asked for, and
    /// programs keep pointers to it.
    pub fn constant(&self, key: ConstantKey) -> Option<Handle> {
        self.with(|state| state.constants.get(&key).copied())
    }

    /// Offers `made` as that array; the answer is the one to use.
    pub fn keep_constant(&self, key: ConstantKey, made: Handle) -> Handle {
        self.with(|state| *state.constants.entry(key).or_insert(made))
    }

    /// The one string with this text. `is` compares one with it, and `make`
    /// makes one or, if it answers `None`, leaves it at that. Neither is
    /// called with the state locked.
    pub fn string(&self, text: &[u16], is: impl Fn(Handle) -> bool, make: impl FnOnce() -> Option<Handle>) -> Option<Handle> {
        let hash = text.iter().fold(0x811c_9dc5u32, |h, c| (h ^ *c as u32).wrapping_mul(0x0100_0193));
        let mut make = Some(make);
        let mut made = None;
        let mut key = (hash, 0);
        loop {
            let known = self.with(|state| match made {
                Some(made) => Some(*state.strings.entry(key).or_insert(made)),
                None => state.strings.get(&key).copied(),
            });
            match known {
                Some(h) if made == Some(h) || is(h) => return known,
                Some(_) => key.1 += 1,
                None => made = Some(make.take()?()?),
            }
        }
    }

    /// Everything here that lives on the heap.
    pub fn roots(&self, out: &mut Vec<Handle>) {
        self.with(|state| {
            out.extend(state.types.values().chain(state.strings.values()).chain(state.constants.values()).copied());
            out.extend(state.constructors.values().filter_map(|c| match c {
                Constructor::Failed(with) if !with.is_null() => Some(*with),
                _ => None,
            }));
        });
    }
}

/// The monitor a class is initialised under. No object has this handle.
pub fn lock_of(ty: TypeId) -> Handle {
    Handle::from_bits(0xffff_fffe_0000_0000 | ty.0 as u64)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_constructor_runs_once_and_may_meet_itself() {
        let process = Process::default();
        let ty = TypeId(7);
        assert_eq!(process.construct(ty), Turn::Run);
        assert_eq!(process.construct(ty), Turn::AsItIs);
        process.constructed(ty, None);
        assert_eq!(process.construct(ty), Turn::Ready);
        process.constructed(ty, Some(Handle::NULL));
        assert_eq!(process.construct(ty), Turn::Failed(Handle::NULL));
    }

    #[cfg(feature = "threads")]
    #[test]
    fn two_threads_that_need_each_others_class_do_not_wait_for_ever() {
        let process = Process::default();
        let (a, b) = (TypeId(1), TypeId(2));
        assert_eq!(process.construct(a), Turn::Run);
        let other = process.clone();
        std::thread::spawn(move || {
            assert_eq!(other.construct(b), Turn::Run);
            assert_eq!(other.construct(a), Turn::Wait);
        })
        .join()
        .unwrap();
        assert_eq!(process.construct(b), Turn::AsItIs);
    }

    #[test]
    fn the_first_object_offered_is_the_one() {
        let process = Process::default();
        let (first, second) = (Handle::from_bits(1 << 32 | 1), Handle::from_bits(1 << 32 | 2));
        let text = [97u16];
        assert_eq!(process.string(&text, |_| unreachable!(), || None), None);
        assert_eq!(process.string(&text, |_| unreachable!(), || Some(first)), Some(first));
        assert_eq!(process.string(&text, |h| h == first, || Some(second)), Some(first));
        // Another text with the same hash.
        assert_eq!(process.string(&text, |_| false, || Some(second)), Some(second));
        assert_eq!(process.string(&text, |h| h == second, || unreachable!()), Some(second));
        assert_eq!(process.keep_type_object(TypeId(3), second), second);
        let mut roots = Vec::new();
        process.roots(&mut roots);
        assert_eq!(roots.len(), 3);
    }
}

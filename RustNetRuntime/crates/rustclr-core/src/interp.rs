//! The IL execution engine.
//!
//! The loop is *iterative*: managed calls push onto an explicit [`Frame`]
//! vector rather than recursing into `execute`. Deeply recursive managed code
//! therefore exhausts a configurable frame budget and throws
//! `StackOverflowException` instead of aborting the process by blowing the
//! native stack.
//!
//! Each method is decoded once into a [`CompiledMethod`] and cached. That
//! prepass is the seam a real JIT plugs into: `rustclr-jit` can swap the
//! interpreted body for native code behind the same interface.

use crate::error::{ClrExceptionKind, ExecResult, ExecutionError};
use crate::host::Host;
#[cfg(feature = "std")]
use crate::host::SystemHost;
use crate::loader::{Implementation, Loader};
use crate::objects::*;
use crate::opcode::{decode_all, Instruction, Op, Operand};
use crate::types::*;
use crate::value::{ByRef, StructValue, Value};
use rustclr_gc::safepoint::{Mutators, Registration};
use rustclr_gc::{GcObject, Handle, SharedHeap};
use rustclr_metadata::{ExceptionClause, HandlerKind, Token, TypeSig};

#[allow(unused_imports)]
use crate::prelude::*;


/// What `enter` knows about a method body it can run without a frame.
#[derive(Clone, Copy, Debug)]
enum Trivial {
    No,
    /// `ldarg.0; ldfld F; ret`
    Get(FieldId),
    /// `ldarg.0; ldarg.1; stfld F; ret`
    Set(FieldId),
}

/// A method decoded and prepared for execution.
#[derive(Debug)]
pub struct CompiledMethod {
    pub method: MethodId,
    pub instructions: Vec<Instruction>,
    /// IL offset to instruction index; branch targets are IL offsets.
    ///
    /// A flat table indexed by offset rather than a map: every taken branch
    /// consults it, and a hash lookup there cost more than the branch itself.
    /// Offsets that start no instruction hold `u32::MAX`.
    pub index_of_offset: Vec<u32>,
    pub max_stack: u16,
    pub local_types: Vec<TypeSig>,
    pub exception_clauses: Vec<ExceptionClause>,
    pub init_locals: bool,
    pub arg_count: usize,
    /// Each local's starting value. It depends only on the local's signature
    /// and the method's assembly, so it is resolved once here rather than on
    /// every call.
    pub local_defaults: Vec<Value>,
    /// Struct locals of a generic type over the method's own type parameters
    /// — an async method's state machine, `Pair<T>` — which only the frame can
    /// zero properly, since their construction depends on the call.
    pub generic_struct_locals: Vec<(usize, TypeSig)>,
    /// Which arithmetic instructions work on `float`, by instruction index, a
    /// bit each; empty when none does, which is nearly every method.
    ///
    /// The evaluation stack holds every floating value as a `double`. .NET
    /// rounds each `float` operation to single precision, and a program sees
    /// the difference: `s += 0.1f` a thousand times, or one printed product.
    /// Rounding the `double` result of one operation on two floats gives
    /// exactly the single-precision answer, so this is all it takes.
    pub single_precision: Vec<u64>,
    /// The fused run each instruction starts, if any (`interp/fused.rs`).
    pub(crate) fused: Vec<fused::Fused>,
    /// The method returns `void`, read by every `ret` (the signature
    /// comparison it replaces was 1-2 % of a call).
    pub returns_void: bool,
    /// A runtime-async method: `ret` completes its task, an exception escaping
    /// it faults the task, and `AsyncHelpers.Await` may park it. See
    /// `interp/runtime_async.rs`.
    pub runtime_async: bool,
}

impl CompiledMethod {
    /// Whether the instruction at `index` is arithmetic on `float`.
    #[inline]
    pub fn is_single(&self, index: usize) -> bool {
        self.single_precision.get(index / 64).is_some_and(|bits| bits >> (index % 64) & 1 != 0)
    }

    fn index_for(&self, offset: u32) -> ExecResult<usize> {
        match self.index_of_offset.get(offset as usize) {
            Some(&i) if i != u32::MAX => Ok(i as usize),
            _ => Err(ExecutionError::InvalidProgram(format!("branch to invalid IL offset {offset:#x}"))),
        }
    }
}

/// One run through a frame's `finally` blocks: on the way out of a `try`, or on
/// the way to a handler.
struct Unwind {
    /// The offset of the block that is running.
    running: u32,
    /// Those still to run after it, in order.
    pending: Vec<u32>,
    /// Where control resumes once every one has run. [`PROPAGATE`] means
    /// "continue unwinding the exception".
    resume: u32,
    /// The exception that is on its way; none for a `leave`.
    exception: Option<Box<ExecutionError>>,
}

/// One activation record.
pub struct Frame {
    pub method: MethodId,
    pub assembly: AssemblyId,
    /// Identity used by managed pointers into this frame.
    pub id: u32,
    code: CodeRef,
    pub args: Vec<Value>,
    pub locals: Vec<Value>,
    pub stack: Vec<Value>,
    /// Index into `code.instructions`.
    pc: usize,
    /// The `finally` blocks this frame is inside, innermost last, each with
    /// what is still to be done once it ends. A stack, because a `finally` can
    /// itself leave a `try`, or throw and catch, while an exception waits.
    unwinds: Vec<Unwind>,
    /// The catch handlers this frame is inside, innermost last: the offset of
    /// each and its exception. `throw;` rethrows the last one.
    handling: Vec<(u32, Box<ExecutionError>)>,
    /// Set once an exception has run this frame's `finally` blocks and goes on
    /// to its caller: nothing here is asked again (a filter would run twice).
    passed_through: bool,
    /// `constrained.` prefix token awaiting the next `callvirt`.
    constrained: Option<Token>,
    /// The closed construction this call was made *through*, when the call site
    /// named one.
    ///
    /// Only a static method on a generic type needs it. An instance method asks
    /// its receiver — `this` is a `Tally<int>` or a `Tally<string>` and those
    /// are different runtime types — but a static method has no receiver, and
    /// the body is shared by every construction. The call site is the one place
    /// that still knows: `call Tally<int>::Add()` is a `MemberRef` whose owner
    /// is the construction, not the definition.
    pub construction: Option<TypeId>,
    /// Object under construction, pushed to the caller when a `.ctor` returns.
    pending_newobj: Option<Handle>,
    /// Set when `pending_newobj` is a one-field cell holding a value type
    /// rather than the instance itself: the caller wants the field, not the box.
    pending_newobj_is_cell: bool,
    /// True for a frame created to evaluate an exception filter.
    ///
    /// It shares the method and code of the frame being unwound, so without
    /// this there is nothing to distinguish the two — and `endfilter` needs to
    /// know it is ending a filter rather than falling through one during
    /// ordinary flow.
    pub(crate) is_filter: bool,
    /// The task a runtime-async frame completes, once it has suspended and so
    /// had to hand its caller one; null until then (and for every other frame).
    pub(crate) async_task: Handle,
    /// Lent to a compiled activation, which is a call of its own.
    hosted: bool,
    /// Loop turns until the native tier is asked about the loop this is in.
    turns_left: u32,
}

impl Frame {
    /// Whether this is one managed call: not one that lends itself to compiled
    /// code, nor a filter's, whose method has a frame already.
    pub(crate) fn is_a_call(&self) -> bool {
        !self.hosted && !self.is_filter
    }

    /// The exceptions this frame holds on to besides its values.
    fn exceptions(&self, out: &mut Vec<Handle>) {
        let waiting = self.unwinds.iter().filter_map(|u| u.exception.as_ref());
        for error in waiting.chain(self.handling.iter().map(|(_, e)| e)) {
            if let ExecutionError::Exception { object, .. } = error.as_ref() {
                out.push(*object);
            }
        }
    }

    /// Forgets the handlers and `finally` blocks that control leaves by going
    /// to `destination`.
    fn settle_handlers(&mut self, destination: u32) {
        if self.unwinds.is_empty() && self.handling.is_empty() {
            return;
        }
        let clauses = &self.code.exception_clauses;
        let inside = |handler: u32| {
            clauses.iter().any(|c| c.handler_offset == handler && c.handler_contains(destination))
        };
        while self.unwinds.last().is_some_and(|u| !inside(u.running)) {
            self.unwinds.pop();
        }
        while self.handling.last().is_some_and(|(at, _)| !inside(*at)) {
            self.handling.pop();
        }
    }
}

/// What the receiver of a [`NativeSite`]'s call has to be.
#[derive(Debug)]
enum Receiver {
    /// The method is static.
    None,
    /// An object of exactly this type: one derived from it may have its own.
    Exactly(TypeId),
    /// A pointer to the struct whose method it is.
    Pointer,
    /// A delegate of one target, which the call goes straight to.
    Delegate,
}

/// A call instruction that reaches the same native half every time it runs. See
/// [`Interpreter::native_site`].
#[derive(Debug)]
pub struct NativeSite {
    method: MethodId,
    /// What the call site says the declaring type's parameters are.
    type_args: Vec<TypeId>,
    receiver: Receiver,
    /// Which instruction of the method it is.
    index: usize,
}

/// Sentinel [`Unwind::resume`] meaning "resume unwinding" rather than "branch".
pub(crate) const PROPAGATE: u32 = u32::MAX;

/// How many instructions run between two looks at `Interpreter::cancel` when
/// nothing else needs per-instruction checks (microseconds of work).
const CANCEL_POLL: u32 = 1024;

/// A frame's compiled method, borrowed from `Interpreter::code_cache`.
///
/// A frame used to hold an `Arc` of it: an atomic increment on every call and
/// an atomic decrement on every return. `compile` keeps every method it
/// compiles in `code_cache` for as long as the interpreter lives (entries are
/// never removed or replaced, and moving the `Arc` within the cache does not
/// move the method), and a frame never outlives its interpreter, so a plain
/// pointer stays valid. `step` relied on this already.
#[derive(Clone, Copy)]
pub(crate) struct CodeRef(*const CompiledMethod);

// SAFETY: a `CompiledMethod` is immutable after `compile` and is itself
// shared between threads through `Arc`; the pointer is only a borrow of it.
unsafe impl Send for CodeRef {}
unsafe impl Sync for CodeRef {}

impl core::ops::Deref for CodeRef {
    type Target = CompiledMethod;
    #[inline]
    fn deref(&self) -> &CompiledMethod {
        // SAFETY: see the type's documentation.
        unsafe { &*self.0 }
    }
}

impl Frame {
    /// Offset of the instruction that is currently executing (pc has already
    /// been advanced past it).
    pub(crate) fn executing_offset(&self) -> u32 {
        let index = self.pc.saturating_sub(1);
        self.code.instructions.get(index).map_or(0, |i| i.offset)
    }
}

/// A code generator the interpreter can hand methods to.
///
/// The interpreter cannot depend on `rustclr-jit` — that crate depends on this
/// one — so the seam is a trait here and the backend is installed by whoever
/// builds the runtime. Declining is the normal answer: a backend that handles
/// only some method shapes is useful immediately, and everything it turns down
/// is interpreted exactly as before.
pub trait NativeTier: Send {
    fn name(&self) -> &'static str;

    /// Offers a call to the backend.
    ///
    /// `None` means "not compiled -- interpret it", and that `args` is still
    /// everything there is to know about the call. `Some(Ok(result))` means the
    /// method ran natively; the inner `Option` is its return value, absent for
    /// a void method. `Some(Err(..))` means it ran and *faulted* -- an array
    /// index out of range, say -- which is not the same as declining: the
    /// method has already had its effects and must not be run again.
    ///
    /// The backend gets the interpreter itself, because compiled code comes
    /// back to it: for a static constructor, for a collection, and for every
    /// instruction it has no code for ([`Interpreter::host_run`]). What the
    /// interpreter then runs may call compiled code again, which is why this
    /// takes `&self`: a backend must hold no borrow of itself across the call.
    ///
    /// `args` lives until the call returns, but in no frame: a backend that can
    /// be collected under reports what they hold ([`NativeActivation`]).
    /// `construction` is the generic construction the call site named, which a
    /// frame made for the call has to be told ([`Interpreter::host_enter`]).
    fn try_execute(
        &self,
        interp: &mut Interpreter,
        method: MethodId,
        args: &[Value],
        construction: Option<TypeId>,
    ) -> Option<ExecResult<Option<Value>>>;

    /// True when `method` will certainly be declined (the backend already
    /// turned it down). Asked before anything is prepared for the call, so it
    /// must be cheap: most calls of a typical program are to methods no
    /// backend takes, and this keeps them at interpreter speed.
    fn skips(&self, _method: MethodId) -> bool {
        false
    }

    /// Offers the top frame, which is at the top of a loop it has gone round
    /// often: the backend may take it over from there (on-stack replacement).
    ///
    /// `None` leaves the frame as it was, to be interpreted on; the offer is
    /// made again after as many turns. Otherwise the outcome is that of the
    /// whole method, as from [`Self::try_execute`]. The frame is still there,
    /// and the interpreter returns from it.
    fn enter_loop(&self, _interp: &mut Interpreter) -> Option<ExecResult<Option<Value>>> {
        None
    }

    /// Methods compiled and bytes emitted, for `--stats`.
    fn stats(&self) -> (usize, usize);

    /// A tier for another thread, configured like this one and sharing
    /// nothing with it.
    ///
    /// Each thread compiles for itself: a compiled method's call table holds
    /// addresses inside its own tier, and sharing one tier between threads
    /// would put a lock on every compiled call. What a thread costs is its own
    /// copy of the code it runs hot, which is small next to the copy of the
    /// loader it already carries. `None` — the default — leaves the thread
    /// interpreting, which is always correct and only slower.
    fn fork(&self) -> Option<Box<dyn NativeTier>> {
        None
    }
}

/// A call into compiled code that has not returned, for the collector.
///
/// Compiled frames are on the machine's stack, where [`Interpreter::roots`]
/// cannot look. Whoever made them says how to: `roots` adds every handle the
/// frames behind `context` keep alive. It is only called while the thread is
/// inside the interpreter or parked, so none of those frames is running.
#[derive(Clone, Copy)]
pub struct NativeActivation {
    pub context: *mut (),
    pub roots: unsafe fn(context: *mut (), out: &mut Vec<Handle>),
    /// Adds the calls the frames stand for, innermost first.
    ///
    /// # Safety
    ///
    /// As for `roots`.
    pub trace: unsafe fn(context: *const (), out: &mut Vec<crate::trace::Step>),
    /// How many frames the interpreter had when compiled code was entered.
    pub depth: usize,
}

// SAFETY: an activation is on the stack of the thread that made it, and the
// interpreter that lists it does not change threads while it is there.
unsafe impl Send for NativeActivation {}

/// A natively implemented method.
///
/// Receives the interpreter — for heap access and re-entrant managed calls —
/// and the argument list including `this`. Returns the value to push, or `None`
/// for a void method.
pub type NativeFn = fn(&mut Interpreter, &[Value]) -> ExecResult<Option<Value>>;

/// What `constrained. T call I::M` runs for one `T`.
#[derive(Clone, Copy)]
pub(crate) enum StaticAnswer {
    Method(MethodId),
    /// A body in another of the type's interfaces, as this construction has it:
    /// `string IA.Name() => "B"` in an `IB : IA`.
    Inherited(MethodId, TypeId),
    /// One of RustBCL's `GenericMath` natives, told the type arguments.
    Number(NativeFn),
}

/// A native that stands in for a method which *has* an IL body.
///
/// A [`NativeFn`] is the only implementation of a method; an intrinsic is a
/// faster second one, and the IL stays the definition. So an intrinsic may
/// **decline**: `Ok(None)` means "not this shape — run the IL", which is how
/// one handles the common case and leaves the rest to the code that defines
/// it, rather than guessing. `Ok(Some(v))` is the method's result (`v` is
/// `None` for a void method).
///
/// `crates/rustclr-bcl/tests/intrinsics.rs` runs every registered intrinsic
/// against its IL body and fails on any difference.
pub type IntrinsicFn = fn(&mut Interpreter, &[Value]) -> ExecResult<Option<Option<Value>>>;

/// Execution limits, so a runaway program fails predictably.
#[derive(Debug, Clone, Copy)]
pub struct Limits {
    pub max_frames: usize,
    /// `None` means unlimited.
    pub max_instructions: Option<u64>,
}

impl Default for Limits {
    fn default() -> Self {
        Self { max_frames: 4096, max_instructions: None }
    }
}

/// Counters surfaced to the profiler and the CLI.
#[derive(Debug, Clone, Copy, Default)]
pub struct ExecutionStats {
    pub instructions_executed: u64,
    pub calls: u64,
    pub native_calls: u64,
    pub allocations: u64,
    pub max_frame_depth: usize,
    pub collections: u64,
    /// Calls that ran as compiled machine code rather than being interpreted.
    pub native_tier_calls: u64,
    /// Calls an intrinsic answered instead of the method's IL.
    pub intrinsic_calls: u64,
    /// Calls to a one-field getter / setter run without a frame.
    pub trivial_calls: u64,
    /// Calls an intrinsic was offered and declined, so the IL ran.
    pub intrinsics_declined: u64,
}

/// Outcome of entering a method.
enum Entered {
    /// A managed frame was pushed; the caller should run the loop.
    Frame,
    /// A native method ran to completion, producing this value.
    Native(Option<Value>),
}

/// What one instruction did to control flow.
enum StepOutcome {
    Continue,
    /// The bottom frame of the current run returned this value.
    Returned(Option<Value>),
}

/// A thread's execution context: what the library hangs the values of an
/// `AsyncLocal` on. Work that is queued, a thread that is started and a method
/// that waits take it along.
#[derive(Clone, Copy, Default)]
pub struct Flow {
    /// Null is the empty one.
    pub context: Handle,
    /// `ExecutionContext.SuppressFlow`: nothing takes it along for now.
    pub suppressed: bool,
    /// `SynchronizationContext.Current`, null for none. It stays with the
    /// thread: an `await` remembers it, to go on there.
    pub posting: Handle,
}

impl Flow {
    /// What goes along with work started now.
    pub fn captured(self) -> Handle {
        if self.suppressed { Handle::NULL } else { self.context }
    }
}

/// `RuntimeHelpers.OffsetToStringData`: from a string's address to its first
/// character.
pub const OFFSET_TO_STRING_DATA: i64 = 12;

/// How long a loop has waited for another thread; see
/// [`Interpreter::wait_a_turn`].
#[cfg(feature = "threads")]
#[derive(Default)]
pub struct Waiting {
    turns: u32,
    since: Option<rustclr_thread::time::Instant>,
    /// What it waits for, when that is a task.
    task: Option<Handle>,
    awaited: Option<crate::pool::AwaitedTask>,
    /// When the waiter gives up: no turn lasts beyond it.
    pub until: Option<rustclr_thread::time::Instant>,
}

#[cfg(feature = "threads")]
impl Waiting {
    pub fn for_task(task: Handle) -> Self {
        Waiting { task: Some(task), ..Waiting::default() }
    }
}

/// The execution engine.
pub struct Interpreter {
    pub loader: Loader,
    /// The managed heap.
    ///
    /// Shared rather than owned: every accessor keeps its borrow inside a
    /// closure, so the heap can sit behind a lock without any call site
    /// noticing. That is the prerequisite for more than one thread running
    /// managed code — see `rustclr_gc::shared` and `rustclr_gc::safepoint`.
    pub heap: SharedHeap,
    /// The threads collecting against `heap`. One, unless something spawned.
    mutators: Mutators,
    /// This interpreter's membership in `mutators`, dropped with it.
    ///
    /// An interpreter *is* a mutator: it is the thing that holds references
    /// into the heap and the thing that can describe its own roots. Registering
    /// per-interpreter rather than per-thread keeps those two facts together.
    _registration: Registration,
    pub host: Box<dyn Host>,
    pub limits: Limits,
    pub stats: ExecutionStats,
    /// Shared with the program's other threads.
    natives: Arc<HashMap<Box<str>, NativeFn>>,
    /// The native bound to each method, by method index, once looked up:
    /// `Some(None)` records a method with no native.
    native_cache: crate::rowmap::Sparse<Option<NativeFn>>,
    /// Per method: whether its body is a trivial field accessor that `enter`
    /// runs without a frame (see `Trivial`). Filled on first call.
    trivial_cache: crate::rowmap::Sparse<Trivial>,
    /// The zero value of each value type, by type index (`zero_of` is called
    /// for every `initobj` and struct `newobj`; a type's layout never changes
    /// once loaded). Interior mutability because `zero_of` takes `&self`.
    pub(crate) zero_cache: core::cell::RefCell<crate::rowmap::Sparse<Value>>,
    /// Natives substituted for methods that have an IL body; see [`IntrinsicFn`].
    intrinsics: HashMap<String, IntrinsicFn>,
    /// [`Self::intrinsics`] by method index, as `native_cache` is.
    intrinsic_cache: crate::rowmap::Sparse<Option<IntrinsicFn>>,
    /// Instance-field slots by type and name, for natives that read a managed
    /// object's own fields; see [`Self::field_slot_named`].
    field_slot_cache: HashMap<(TypeId, &'static str), Option<usize>>,
    /// Whether intrinsics are used at all. Off, every method runs its IL —
    /// which is how a substitution is checked against what it replaces.
    pub intrinsics_enabled: bool,
    /// Whether fused instructions run (see `interp/fused.rs`). Off, every IL
    /// instruction is dispatched by itself -- the reference the fused paths
    /// are checked against (`RUSTCLR_FUSE=0`).
    pub fused_enabled: bool,
    /// Spare frame vectors; see `frame_vec`.
    vec_pool: Vec<Vec<Value>>,
    /// One-slot cells a struct constructor ran against, kept for the next
    /// `newobj` of a value type. Rooted, so the collector leaves them alone.
    pub(crate) struct_cells: Vec<Handle>,
    /// Optional native code generator. `None` means everything is interpreted.
    ///
    /// Not to be replaced while a program runs: calls into it may be under way.
    pub native_tier: Option<Box<dyn NativeTier>>,
    /// How many turns of its loops an interpreted call takes before the native
    /// tier is asked to take it over, and again after that; zero for never.
    pub loop_threshold: u32,
    /// Set, with [`Self::attention`], while a loop waits for that.
    loop_waits: bool,
    /// What the call site about to enter a method named as its construction.
    site_construction: Option<TypeId>,
    /// Calls into compiled code this thread is inside, outermost first.
    pub native_activations: Vec<NativeActivation>,
    /// Bytes of machine stack compiled code may use on this thread, where that
    /// is not the backend's own default: a thread the program started has much
    /// less than the one the program started on.
    pub native_stack: Option<usize>,
    /// The lowest address this thread's machine stack may reach before a call
    /// from a native back into managed code is refused; 0 where nobody said.
    /// Managed calls take no machine stack, but each of those does.
    stack_floor: usize,
    /// How runtime-async methods make and complete tasks. Installed by the
    /// base class library, which owns the task's layout; `None` means a
    /// runtime-async method cannot run, and says so.
    pub async_runtime: Option<runtime_async::AsyncRuntime>,
    /// Frame depth below which a `ret` is returning out of the current
    /// invocation rather than into a managed caller. Zero at the top level;
    /// raised while a native method calls back into managed code.
    frame_floor: usize,
    /// Decoded methods by method index.
    code_cache: crate::rowmap::Sparse<Arc<CompiledMethod>>,
    /// The starting field values for each type, remembered per type.
    ///
    /// Every instance of a type begins identically, and working that out means
    /// walking the base chain, building two vectors and reading a signature per
    /// field. Doing it per *allocation* made `alloc` the slowest row in the
    /// benchmark table by a distance; doing it per type makes an allocation one
    /// vector clone.
    field_defaults: crate::rowmap::Sparse<Vec<Value>>,
    /// The flattened instance-field list for each type, remembered per type.
    ///
    /// The registry stores each type's *own* fields; this is that list
    /// concatenated base-first, which is what slot numbers are relative to.
    instance_field_cache: HashMap<TypeId, Arc<Vec<FieldId>>>,
    /// State a native library keeps for itself, by name: compiled regular
    /// expressions, for one. Native bindings are plain function pointers with
    /// nowhere else to put a cache that outlives a call.
    pub native_state: alloc::collections::BTreeMap<&'static str, Box<dyn core::any::Any + Send>>,
    /// The slot each instance field occupies, remembered per field.
    ///
    /// A field's position does not depend on the receiver's runtime type. The
    /// flattened layout is base-first, so a field declared in `T` sits at the
    /// same index in `T` and in every subclass of `T` — which is what makes
    /// this cacheable by field alone, and what lets a field access skip
    /// reading the object's type at all. That read was a second trip through
    /// the heap's lock for every `ldfld` and `stfld` in the program.
    field_slots: crate::rowmap::Sparse<usize>,
    /// Byte images of the runtime's own structs, by type name.
    native_images: Vec<(&'static str, rawimage::NativeImage)>,
    /// How the structs whose bytes were asked for are laid out.
    layouts: core::cell::RefCell<HashMap<TypeId, Arc<rawimage::Layout>>>,
    /// See `overlaps_of`: by type, and whether there is any.
    overlaps: core::cell::RefCell<HashMap<TypeId, Option<Arc<rawimage::Overlaps>>>>,
    overlaps_seen: core::cell::Cell<bool>,
    /// Who calls into native libraries, if anybody does.
    pub bridge: Option<nativeform::NativeBridge>,
    /// How a thread this program starts gets its console.
    ///
    /// `None` means real stdio, which is right for `rustnet run` and wrong for
    /// `rustnet debug --dap`: there stdout carries the protocol, and a
    /// `Console.WriteLine` from a worker thread landing in the middle of a
    /// framed message corrupts it. The embedder that redirected the main
    /// thread's console has to be able to redirect a spawned thread's too, so
    /// the host is *built by it* rather than assumed here.
    #[cfg(feature = "threads")]
    pub host_factory: Option<alloc::sync::Arc<dyn Fn() -> Box<dyn Host> + Send + Sync>>,
    /// The board underneath, if the embedder installed one.
    ///
    /// `None` is a desktop with no hardware: `RustNet.Hal` calls then fail
    /// with a message saying no board is installed, rather than pretending a
    /// pin was written. The firmware for a real chip installs its own; a test
    /// or the CLI installs the simulator.
    ///
    /// It sits here for the same reason the host does: a native binding is
    /// handed `&mut Interpreter` and nothing else.
    pub board: Option<Box<dyn rustclr_hal::Board>>,
    /// The drawing surface, if a program opened one.
    ///
    /// One per interpreter and not per surface: a 240x240 RGB565 buffer is
    /// 115 KB, which on most of the boards here is the whole heap budget. A
    /// second one would not be a feature, it would be an out-of-memory.
    pub canvas: Option<rustclr_gfx::Framebuffer>,
    /// The MQTT connection, if a program opened one.
    ///
    /// One per interpreter: a device has one broker and a few kilobytes, so a
    /// client pool would be a feature nothing here asked for.
    #[cfg(feature = "std")]
    pub mqtt: Option<rustclr_net::mqtt::MqttClient>,
    /// The attached profiler, if any.
    ///
    /// `None` costs one `is_some` per instruction — the same shape as the
    /// debugger hook, and for the same reason: a program run without one must
    /// not pay for the hook existing.
    pub profiler: Option<crate::profile::Profiler>,
    /// The attached debugger, if any.
    ///
    /// `None` costs one branch per instruction — the location is not built and
    /// the breakpoint set is not consulted — so a program run without one pays
    /// essentially nothing for the hook existing.
    pub debugger: Option<crate::debug::BoxedDebugger>,
    /// Makes the debugger of a thread this program starts (a worker): set by
    /// an adapter that debugs every thread, not only the first.
    #[cfg(feature = "threads")]
    pub debugger_factory: Option<alloc::sync::Arc<dyn Fn() -> crate::debug::BoxedDebugger + Send + Sync>>,

    /// A device service polled while a program runs.
    ///
    /// A board that answers a host tool has to do it *during* the program, not
    /// between programs: the questions worth asking — what is on the screen,
    /// what has it logged, stop it — are only interesting about something that
    /// is running. There is no second thread on these chips to ask from, so
    /// the service is polled from the instruction loop like the profiler.
    ///
    /// See [`DevicePoll`] for why it is handed the whole interpreter.
    pub device: Option<alloc::boxed::Box<dyn DevicePoll>>,

    /// Set from outside to ask the running program to stop.
    ///
    /// Checked once per instruction at the safe point in [`Self::run_until`].
    /// `None` — the default — costs one null check.
    ///
    /// # Why a `&'static` rather than an `Arc`
    ///
    /// `alloc::sync::Arc` does not exist on `thumbv6m` or `riscv32imc`: both
    /// lack compare-and-swap, and a reference count needs it. `AtomicBool`
    /// survives on those targets because plain `load` and `store` do not, and
    /// those are the only two operations this ever needs — it is set once and
    /// read many times, never exchanged.
    ///
    /// A `&'static` is also the shape a firmware wants: the flag is a `static`
    /// in the firmware image, not something allocated per run.
    pub cancel: Option<&'static core::sync::atomic::AtomicBool>,
    /// Something wants a look at every instruction: a debugger, the
    /// profiler, a device service or an instruction budget. Without one, the
    /// instruction loop tests this byte and nothing else, and polls `cancel`
    /// every [`CANCEL_POLL`] instructions instead of on each one -- those
    /// checks were ~20 % of a tight loop. Recomputed by `refresh_attention`
    /// where they can have changed: entering `run_until` and after a native.
    attention: bool,
    /// Where the program should stop.
    pub breakpoints: crate::debug::Breakpoints,
    /// What the interpreter is stepping towards, between stops.
    stepping: Option<crate::debug::Stepping>,
    /// Whether the debugger has been told the program started.
    announced_entry: bool,
    /// Exception objects currently being dispatched.
    ///
    /// A stack rather than one handle: a filter can throw, and its dispatch
    /// nests inside the one already running. Each entry is a root until its
    /// dispatch finishes.
    dispatching: Vec<Handle>,
    /// Values a running native holds only in Rust: its arguments, and what the
    /// managed code it calls back into returns. A native's arguments are popped
    /// off the caller's stack before it runs, so without this a collection
    /// triggered inside a callback (a LINQ predicate that allocates) freed the
    /// very delegate being called, or results a `Select` had gathered so far.
    native_roots: Vec<Value>,
    /// This thread's execution context.
    pub flow: Flow,
    /// Whether what a runtime-async method is about to wait for lets it go on
    /// in its synchronization context: not after `ConfigureAwait(false)`.
    pub await_posts: bool,
    native_depth: usize,
    /// Whether each constructor provably does nothing, remembered per method.
    ///
    /// [`Loader::constructor_does_nothing`] decodes IL to answer, which is far
    /// more expensive than the two frames it saves — so asking it once per
    /// `newobj` would be slower than not asking at all. Memoised here rather
    /// than on the loader because a loader is finished before the first
    /// instruction runs and every thread holds its own copy of it; this is
    /// per-interpreter state and belongs with the other per-interpreter caches.
    trivial_ctors: crate::rowmap::Sparse<bool>,
    /// What answers a static interface member for a type, once asked.
    static_answers: HashMap<(TypeId, MethodId), StaticAnswer>,
    /// The construction of a generic interface a type implements.
    implemented: HashMap<(TypeId, TypeId), Option<TypeId>>,
    /// What a constructor reference of a framework generic makes, by assembly
    /// and row, where every frame means the same by it.
    made_constructions: HashMap<(u32, u32), TypeId>,
    /// The same for the types casts name.
    tested_constructions: HashMap<(u32, u32), TypeId>,
    /// Overrides of virtual generic methods, instantiated per call-site
    /// type arguments. See `resolve_virtual_target`.
    ///
    /// Keyed by the open method, then searched by argument list: a lookup
    /// keyed by `(MethodId, Vec<TypeId>)` had to build that `Vec` on every
    /// generic call just to ask. A method has few instantiations.

    /// Virtual and interface dispatch, remembered per (declared method,
    /// receiver type). The answer is a property of the two types, fixed once
    /// loaded; finding it by name and shape — and, for a natively implemented
    /// receiver, by building binding-key strings — cost more than the call.
    dispatch_cache: HashMap<(MethodId, TypeId), MethodId>,
    /// Same-name overloads a generic interface call may mean on a receiver
    /// type (empty = unambiguous); see `interface_overload_by_argument`.
    overload_candidates: HashMap<(MethodId, TypeId), Vec<MethodId>>,
    /// What a call through a generic interface runs on a receiver type, where
    /// the interface's type arguments have a say; see `interface_variant`.
    interface_choices: HashMap<(MethodId, TypeId), Vec<(Vec<TypeId>, Implementation)>>,
    pub(crate) frames: Vec<Frame>,
    next_frame_id: u32,
    /// `ldstr` results, keyed by assembly index and `#US` offset.
    literal_cache: HashMap<(u32, u32), Handle>,
    /// One `System.Type` instance per runtime type, so `typeof(T) == typeof(T)`
    /// compares equal by reference the way .NET guarantees. Also GC roots.
    type_objects: HashMap<TypeId, Handle>,
    exit_requested: Option<i32>,
    /// Made by [`Self::worker`]: not the program's first thread.
    is_worker: bool,
    /// The monitors of this runtime — what `lock (x)` takes.
    monitors: crate::monitor::Monitors,
    /// Class constructors and identities, of all threads.
    pub process: crate::process::Process,
    /// The class constructors this thread is running.
    constructing: Vec<TypeId>,
    /// The calls in progress when a member nobody has was asked for: the
    /// error is no exception and brings no trace of its own.
    pub missing_trace: Vec<String>,
    /// The threads that run `Task.Run` and `Parallel.*`, started on first use.
    ///
    /// Lazily, because building it copies the loader once per core, and a
    /// program that never starts a task should not pay for that.
    #[cfg(feature = "threads")]
    pool: Option<crate::pool::TaskPool>,
    /// Whether this interpreter *is* a pool worker, rather than one that uses
    /// the pool. Only a worker's blocking should make the pool grow.
    #[cfg(feature = "threads")]
    is_pool_worker: bool,
    /// This worker's slot in the pool's run queue, when it is a pool worker.
    #[cfg(feature = "threads")]
    pool_worker_index: Option<usize>,
    /// The scheduling policy a pool started from this interpreter uses.
    #[cfg(feature = "threads")]
    pub scheduler: rustclr_sched::SchedulerKind,
    /// Threads started by this one, waiting to be joined.
    #[cfg(feature = "threads")]
    threads: HashMap<u64, rustclr_thread::thread::JoinHandle<(ExecResult<()>, bool)>>,
    #[cfg(feature = "threads")]
    next_thread_id: u64,
    /// Method count when this interpreter was made a worker, or zero.
    ///
    /// The tripwire for [`Interpreter::diverged`].
    loaded_size: usize,
    /// Type arguments the call site named for the native being serviced.
    ///
    /// A framework generic is one runtime type for every construction, so the
    /// method cannot be asked what `T` is. The *reference* that reached it can:
    /// `new Span<int>(ptr, 4)` spells `int` out in its `TypeSpec`. Set for the
    /// duration of one native call, like `current_native`.
    current_native_type_args: Vec<TypeId>,
    /// The task whose body this thread runs, and whether it refuses children.
    pub running_task: (Handle, bool),
    /// The type arguments of the running native's method where the frame that
    /// calls it knows more than the instantiation does. See
    /// [`Self::method_arguments`].
    native_method_args: Option<Vec<TypeId>>,
    /// The same for the generic framework method resolved last.
    open_method_args: Option<(MethodId, Vec<TypeId>)>,
    /// Staged by the call site, taken by the next non-IL call.
    pending_type_args: Vec<TypeId>,
    /// Spent type-argument lists, reused by the next call site that names
    /// some. Every call on a `List<T>` or `Dictionary<K,V>` member names its
    /// arguments, and copying them into a fresh `Vec` was an allocation per
    /// call.
    pub(crate) type_args_pool: Vec<Vec<TypeId>>,
    /// Resolved call sites, by method index and then instruction index: the
    /// target and construction of a `call` / `callvirt` whose token means the
    /// same thing every time (see `do_call`).
    pub(crate) site_cache: crate::rowmap::Sparse<Vec<Option<CallSite>>>,
    /// Check every cached call site against a fresh resolution
    /// (`RUSTCLR_SITECHECK=1`; tests).
    site_check: bool,
    /// The method a native handler is currently servicing.
    ///
    /// Native methods are plain `fn` pointers with no user data, so a handler
    /// that needs to know *which* declaration invoked it — the P/Invoke bridge,
    /// above all — reads it from here.
    current_native: Option<MethodId>,
}

#[cfg(feature = "std")]
impl Default for Interpreter {
    fn default() -> Self {
        Self::new()
    }
}

impl Interpreter {
    /// An interpreter on real stdio and the system clock.
    ///
    /// Needs `std`, because [`SystemHost`] does. Without it, construct one with
    /// [`Interpreter::with_host`] and a host of your own — which is what the
    /// board firmwares do.
    #[cfg(feature = "std")]
    pub fn new() -> Self {
        Self::with_host(Box::new(SystemHost::new()))
    }

    pub fn with_host(host: Box<dyn Host>) -> Self {
        let mutators = Mutators::default();
        Self {
            loader: Loader::new(),
            heap: SharedHeap::default(),
            mutators: mutators.clone(),
            _registration: mutators.register(),
            host,
            limits: Limits::default(),
            stats: ExecutionStats::default(),
            natives: Arc::new(HashMap::new()),
            native_cache: crate::rowmap::Sparse::new(),
            trivial_cache: crate::rowmap::Sparse::new(),
            zero_cache: core::cell::RefCell::new(crate::rowmap::Sparse::new()),
            intrinsics: HashMap::new(),
            intrinsic_cache: crate::rowmap::Sparse::new(),
            field_slot_cache: HashMap::new(),
            intrinsics_enabled: intrinsics_from_environment(),
            fused_enabled: fuse_from_environment(),
            vec_pool: Vec::new(),
            struct_cells: Vec::new(),
            site_construction: None,
            native_tier: None,
            loop_threshold: 1024,
            loop_waits: false,
            native_activations: Vec::new(),
            native_stack: None,
            stack_floor: 0,
            async_runtime: None,
            frame_floor: 0,
            code_cache: crate::rowmap::Sparse::new(),
            trivial_ctors: crate::rowmap::Sparse::new(),
            static_answers: HashMap::new(),
            implemented: HashMap::new(),
            made_constructions: HashMap::new(),
            tested_constructions: HashMap::new(),

            dispatch_cache: HashMap::new(),
            overload_candidates: HashMap::new(),
            interface_choices: HashMap::new(),
            field_defaults: crate::rowmap::Sparse::new(),
            field_slots: crate::rowmap::Sparse::new(),
            native_images: Vec::new(),
            layouts: core::cell::RefCell::new(HashMap::new()),
            overlaps: core::cell::RefCell::new(HashMap::new()),
            overlaps_seen: core::cell::Cell::new(false),
            dispatching: Vec::new(),
            native_roots: Vec::new(),
            flow: Flow::default(),
            await_posts: false,
            native_depth: 0,
            board: None,
            canvas: None,
            #[cfg(feature = "std")]
            mqtt: None,
            profiler: None,
            bridge: None,
            #[cfg(feature = "threads")]
            host_factory: None,
            debugger: None,
            #[cfg(feature = "threads")]
            debugger_factory: None,
            cancel: None,
            attention: false,
            device: None,
            breakpoints: crate::debug::Breakpoints::new(),
            stepping: None,
            announced_entry: false,
            instance_field_cache: HashMap::new(),
            native_state: alloc::collections::BTreeMap::new(),
            frames: Vec::new(),
            next_frame_id: 1,
            literal_cache: HashMap::new(),
            type_objects: HashMap::new(),
            exit_requested: None,
            is_worker: false,
            current_native: None,
            monitors: crate::monitor::Monitors::default(),
            process: Default::default(),
            constructing: Vec::new(),
            missing_trace: Vec::new(),
            #[cfg(feature = "threads")]
            pool: None,
            #[cfg(feature = "threads")]
            is_pool_worker: false,
            #[cfg(feature = "threads")]
            pool_worker_index: None,
            #[cfg(feature = "threads")]
            scheduler: rustclr_sched::SchedulerKind::default(),
            #[cfg(feature = "threads")]
            threads: HashMap::new(),
            #[cfg(feature = "threads")]
            next_thread_id: 0,
            loaded_size: 0,
            current_native_type_args: Vec::new(),
            running_task: (Handle::NULL, false),
            native_method_args: None,
            open_method_args: None,
            pending_type_args: Vec::new(),
            type_args_pool: Vec::new(),
            site_cache: crate::rowmap::Sparse::new(),
            site_check: site_check_from_environment(),
        }
    }

    /// Registers a native implementation under a binding key.
    pub fn register_native(&mut self, key: impl Into<String>, f: NativeFn) {
        let key: String = key.into();
        self.loader.note_native_binding(&key);
        // Boxed: a board pays for every byte a `format!` left spare.
        Arc::make_mut(&mut self.natives).insert(key.into_boxed_str(), f);
        // A binding added later can satisfy a method an earlier lookup missed.
        self.native_cache.clear();
    }

    /// Registers a native for every overload with this many parameters, less
    /// those C# was written for: `IndexOfAny/2` is a span and another span,
    /// but not a span and a `SearchValues`.
    pub fn register_loose(&mut self, key: impl Into<String>, f: NativeFn) {
        let key = key.into();
        self.loader.loose_natives.insert(key.clone(), ());
        self.register_native(key, f);
    }

    /// The native bound to `method`, if any.
    fn bound_native(&mut self, method: MethodId) -> Option<NativeFn> {
        let keys = self.loader.native_keys(method);
        let (key, f) = keys.into_iter().find_map(|key| self.natives.get(key.as_str()).copied().map(|f| (key, f)))?;
        if self.loader.loose_natives.contains_key(&key) && self.loader.stand_in(method).is_some() {
            return None;
        }
        Some(f)
    }

    /// Registers an intrinsic: a native used *instead of* the IL body of the
    /// method `key` names, while [`Self::intrinsics_enabled`] is set.
    pub fn register_intrinsic(&mut self, key: impl Into<String>, f: IntrinsicFn) {
        self.intrinsics.insert(key.into(), f);
        self.intrinsic_cache.clear();
    }

    /// Every intrinsic's binding key.
    pub fn intrinsic_keys(&self) -> Vec<String> {
        let mut keys: Vec<String> = self.intrinsics.keys().cloned().collect();
        keys.sort();
        keys
    }

    /// The intrinsic standing in for `method`, if there is one and they are on.
    fn intrinsic_for(&mut self, method: MethodId) -> Option<IntrinsicFn> {
        if !self.intrinsics_enabled || self.intrinsics.is_empty() {
            return None;
        }
        let slot = method.index();
        if let Some(found) = self.intrinsic_cache.get(slot).copied() {
            return found;
        }
        let found = self.loader.native_keys(method).into_iter().find_map(|key| self.intrinsics.get(&key).copied());
        self.intrinsic_cache.insert(slot, found);
        found
    }

    pub fn native_count(&self) -> usize {
        self.natives.len()
    }

    pub fn has_native(&self, key: &str) -> bool {
        self.natives.contains_key(key)
    }

    /// The native registered under a binding key, to call it directly.
    pub fn native(&self, key: &str) -> Option<NativeFn> {
        self.natives.get(key).copied()
    }

    /// Every binding key currently registered.
    ///
    /// For comparing one binding set against another — which is how the
    /// full and minimal tiers are kept in a subset relationship.
    pub fn native_binding_keys(&self) -> Vec<String> {
        self.natives.keys().map(|key| key.to_string()).collect()
    }

    pub fn exit_code(&self) -> Option<i32> {
        self.exit_requested
    }

    /// `Environment.Exit`: this thread stops at its next instruction, and the
    /// program with it. The program's first thread unwinds to
    /// [`Self::run_entry_point`], whose caller may have more to do.
    pub fn request_exit(&mut self, code: i32) {
        self.exit_requested = Some(code);
        self.host.exit(code);
        if self.is_worker {
            self.host.exit_process(code);
        }
    }

    pub fn frame_depth(&self) -> usize {
        self.frames.len()
    }

    /// The method whose native handler is running, if any.
    pub fn current_native_method(&self) -> Option<MethodId> {
        self.current_native
    }

    /// What the running native's method was instantiated with, constructions
    /// of framework generics included: the `List<int>` of `new T()`, where
    /// `generic_args` says `List<>`.
    pub fn method_arguments(&self) -> &[TypeId] {
        let Some(method) = self.current_native else { return &[] };
        self.native_method_args
            .as_ref()
            .or_else(|| self.loader.native_arguments.get(&method))
            .unwrap_or(&self.loader.registry.method(method).generic_args)
    }

    /// Type arguments the call site named, for a native on a framework generic.
    ///
    /// Empty when the call site named none — an ordinary method, or a
    /// construction this runtime gave a runtime type of its own, where the
    /// method already knows.
    pub fn current_type_arguments(&self) -> &[TypeId] {
        &self.current_native_type_args
    }

    /// Assembly of the currently executing frame.
    ///
    /// Native methods need this to interpret a metadata token argument, which
    /// is only meaningful relative to the assembly that emitted it.
    pub fn current_assembly(&self) -> Option<AssemblyId> {
        self.frames.last().map(|f| f.assembly)
    }

    /// Output captured by the host, when it buffers rather than streams.
    pub fn captured_output(&self) -> Option<String> {
        self.host.captured_output().map(str::to_string)
    }

    /// Dereferences a managed pointer. Native methods need this because C#
    /// passes `this` for a value type as a `&`.
    pub fn load_indirect_public(&mut self, r: ByRef) -> ExecResult<Value> {
        self.load_indirect(r)
    }

    /// Writes through a managed pointer, for native methods with `out`/`ref`
    /// parameters such as `int.TryParse`.
    pub fn store_indirect_public(&mut self, r: ByRef, value: Value) -> ExecResult<()> {
        self.store_indirect(r, value)
    }

    // -- heap helpers --------------------------------------------------------

    pub fn alloc_string(&mut self, s: &str) -> Handle {
        self.alloc_clr_string(ClrString::from_str(s))
    }

    pub fn alloc_string_units(&mut self, units: Vec<u16>) -> Handle {
        self.alloc_clr_string(ClrString { units })
    }

    pub fn alloc_clr_string(&mut self, s: ClrString) -> Handle {
        self.stats.allocations += 1;
        self.attribute(self.loader.core().string, s.size_hint());
        self.heap.alloc(s)
    }

    pub fn string_value(&self, handle: Handle) -> Option<String> {
        self.heap.with::<ClrString, _>(handle, |s| s.to_rust_string())
    }

    /// Reads a value expected to be a string. `null` yields `None`.
    pub fn value_as_string(&self, v: &Value) -> Option<String> {
        match v {
            Value::Obj(h) => self.string_value(*h),
            _ => None,
        }
    }

    /// Interns a string, returning the shared instance.
    pub fn intern(&mut self, s: &str) -> Handle {
        self.intern_string(ClrString::from_str(s))
    }

    /// [`Self::intern`] for text that need not be valid UTF-16.
    pub fn intern_string(&mut self, s: ClrString) -> Handle {
        match self.interned(&s) {
            Some(h) => h,
            None => {
                let made = self.alloc_clr_string(s.clone());
                self.shared_string(&s, Some(made)).unwrap_or(made)
            }
        }
    }

    /// The interned string with this text, if there is one.
    pub fn interned(&self, s: &ClrString) -> Option<Handle> {
        self.shared_string(s, None)
    }

    fn shared_string(&self, s: &ClrString, or: Option<Handle>) -> Option<Handle> {
        self.process.string(&s.units, |h| self.heap.with::<ClrString, _>(h, |other| other.units == s.units).unwrap_or(false), || or)
    }

    /// Allocates an instance of a reference type with fields at their defaults.
    pub fn alloc_object(&mut self, type_id: TypeId) -> Handle {
        // Every instance of a type starts the same way, so the starting values
        // are worked out once and copied thereafter.
        let fields = crate::objects::fields_of(self.field_defaults(type_id));
        let obj = ClrObject { type_id, fields, shown: TypeId::INVALID, monitor: None };
        self.stats.allocations += 1;
        self.attribute(type_id, obj.size_hint());
        self.heap.alloc(obj)
    }

    /// Allocates an object that has already been filled in.
    ///
    /// The counted way to put a prepared `ClrObject` on the heap. Reaching for
    /// `heap.alloc` directly skips both the allocation counter and the
    /// profiler's attribution, which is how one `await` site came to be
    /// invisible to `rustnet profile` — the totals stopped adding up, and a
    /// test now says so.
    pub fn alloc_clr_object(&mut self, obj: ClrObject) -> Handle {
        self.stats.allocations += 1;
        self.attribute(obj.type_id, obj.size_hint());
        self.heap.alloc(obj)
    }

    /// The counted way to allocate any other heap object — a delegate, an
    /// exception, a cloned array — charged to `type_id`.
    ///
    /// Every allocation an interpreter makes goes through a function like
    /// this one, so the profiler's attribution and the heap's own count agree;
    /// a site that called `heap.alloc` directly was invisible to both.
    pub fn alloc_counted<T: GcObject>(&mut self, type_id: TypeId, object: T) -> Handle {
        self.stats.allocations += 1;
        self.attribute(type_id, object.size_hint());
        self.heap.alloc(object)
    }

    /// [`Self::alloc_counted`] for an array, charged to its element type.
    pub fn alloc_counted_array(&mut self, array: ClrArray) -> Handle {
        self.stats.allocations += 1;
        self.attribute_array(array.element_type, array.size_hint());
        self.heap.alloc(array)
    }

    /// The value each instance field of `type_id` starts at.
    fn field_defaults(&mut self, type_id: TypeId) -> &[Value] {
        if self.field_defaults.get(type_id.index()).is_none() {
            let fields = self.instance_fields(type_id);
            let mut defaults = Vec::with_capacity(fields.len());
            for field in fields.iter() {
                // A closed generic struct (`ArrayBuilder<OrderedBidiRun> _runs`)
                // starts as a zero of that construction, not of the open
                // definition: its methods resolve `!0` from the instance, and
                // a zero of the definition made every array it allocated an
                // array of the placeholder, through which stores of struct
                // elements were lost (Avalonia's bidi reorderer looped).
                if let Some(t) = self.closed_generic_struct_field(*field) {
                    // Its fields zeroed deeply, like any struct field's.
                    let mut inner = self.instance_fields(t);
                    if inner.is_empty() {
                        if let Some(d) = self.loader.registry.ty(t).generic_definition {
                            inner = self.instance_fields(d);
                        }
                    }
                    if self.loader.registry.ty(t).inline_length.is_some() {
                        defaults.push(self.zero_of(t));
                        continue;
                    }
                    let values: Vec<Value> = inner.iter().map(|f| self.loader.zero_of_field(*f, 1)).collect();
                    defaults.push(Value::Struct(crate::value::StructRef::new(crate::value::StructValue { type_id: t, fields: values })));
                    continue;
                }
                // A struct-typed field starts as a zeroed struct, not a
                // placeholder: it is read through before anything assigns it.
                defaults.push(self.loader.zero_of_field(*field, 0));
            }
            self.field_defaults.insert(type_id.index(), defaults);
        }
        self.field_defaults.get(type_id.index()).map_or(&[], |d| &d[..])
    }

    /// The construction a field of a closed generic user value type names,
    /// e.g. `ArrayBuilder<OrderedBidiRun>`; `None` for anything else.
    fn closed_generic_struct_field(&mut self, field: FieldId) -> Option<TypeId> {
        let info = self.loader.registry.field(field);
        let TypeSig::GenericInst { definition, args, .. } = info.signature.unwrap_modifiers().clone() else {
            return None;
        };
        if args.iter().any(crate::loader::mentions_generic_parameter) {
            return None;
        }
        let assembly = self.loader.registry.ty(info.declaring_type).assembly;
        let loaded = self.loader.assembly_opt(assembly)?;
        let open = self.loader.resolve_type_token(loaded, definition)?;
        let open = self.loader.registry.ty(open).generic_definition.unwrap_or(open);
        if self.loader.is_framework_type(open) || self.loader.registry.ty(open).kind != TypeKind::ValueType {
            return None;
        }
        let mut resolved = Vec::with_capacity(args.len());
        for a in &args {
            let loaded = self.loader.assembly_opt(assembly)?;
            resolved.push(self.loader.resolve_type_sig(loaded, a)?);
        }
        Some(self.loader.construct_generic(open, &resolved))
    }

    /// Instance fields of a type, base-first so slots are stable in subclasses.
    ///
    /// The registry holds each type's own fields; the flattening across the
    /// base chain is this. Kept as a `Vec` return for the callers that want to
    /// own one — [`Self::instance_field_list`] is the allocation-free form the
    /// hot paths use.
    pub fn instance_fields(&self, type_id: TypeId) -> Vec<FieldId> {
        let mut chain: Vec<TypeId> = self.loader.registry.base_chain(type_id).collect();
        chain.reverse();
        let mut out = Vec::new();
        for t in chain {
            out.extend(self.loader.registry.ty(t).instance_fields.iter().copied());
        }
        out
    }

    /// The slot of the instance field `name` in an object of type `type_id` —
    /// the nearest declaration, as a subclass's own field hides a base's.
    ///
    /// For an intrinsic, which knows the managed class it stands in for by
    /// its source and reads that class's fields directly. Cached: the answer
    /// is fixed when the type loads.
    pub fn field_slot_named(&mut self, type_id: TypeId, name: &'static str) -> Option<usize> {
        if let Some(found) = self.field_slot_cache.get(&(type_id, name)) {
            return *found;
        }
        let list = self.instance_field_list(type_id);
        let found = list.iter().rposition(|f| self.loader.registry.field(*f).name == name);
        self.field_slot_cache.insert((type_id, name), found);
        found
    }

    /// [`Self::instance_fields`], computed once per type.
    ///
    /// The answer cannot change: a type's fields are fixed when it loads.
    fn instance_field_list(&mut self, type_id: TypeId) -> Arc<Vec<FieldId>> {
        if let Some(cached) = self.instance_field_cache.get(&type_id) {
            return cached.clone();
        }
        let list = Arc::new(self.instance_fields(type_id));
        self.instance_field_cache.insert(type_id, list.clone());
        list
    }

    /// The slot `field` occupies in any instance that has it.
    ///
    /// `type_id` is the receiver's type when the caller knows it and is only
    /// consulted on a miss — the answer is a property of the field.
    fn field_slot(&mut self, type_id: TypeId, field: FieldId) -> Option<usize> {
        if let Some(&slot) = self.field_slots.get(field.index()) {
            return Some(slot);
        }
        // Resolve against the field's own declaring type rather than the
        // receiver's: a subclass has the same layout for the part it inherits,
        // and the declaring type is the one guaranteed to contain the field.
        let declaring = self.loader.registry.field(field).declaring_type;
        let mut slot = self.slot_within(declaring, field);
        // The receiver's own type is the fallback, for a field whose declaring
        // type does not list it — an explicit-layout or synthesised shape. It
        // is consulted only when it is a real type: callers that have no
        // receiver type pass `TypeId::INVALID`, and indexing the registry with
        // that is a panic rather than a miss. An aggressive collector found
        // that the hard way, on a path that had simply never been reached.
        if slot.is_none() && type_id != TypeId::INVALID && type_id != declaring {
            slot = self.slot_within(type_id, field);
        }
        let slot = slot?;
        self.field_slots.insert(field.index(), slot);
        Some(slot)
    }

    /// Where `field` sits in `owner`'s flattened layout, if it is there at all.
    fn slot_within(&mut self, owner: TypeId, field: FieldId) -> Option<usize> {
        if owner == TypeId::INVALID || owner.index() >= self.loader.registry.type_count() {
            return None;
        }
        self.instance_field_list(owner).iter().position(|f| *f == field)
    }

    /// The initial value of a local, resolving value types to their zero.
    fn default_local(&mut self, assembly: AssemblyId, sig: &TypeSig) -> Value {
        if let TypeSig::ValueType(token) = sig.unwrap_modifiers() {
            if let Some(type_id) = self
                .loader
                .resolve_type_token(self.loader.assembly(assembly), *token)
            {
                return self.zero_of(type_id);
            }
        }
        self.default_value_for(sig)
    }

    pub fn default_value_for(&self, sig: &TypeSig) -> Value {
        match sig.unwrap_modifiers() {
            TypeSig::Boolean
            | TypeSig::Char
            | TypeSig::I1
            | TypeSig::U1
            | TypeSig::I2
            | TypeSig::U2
            | TypeSig::I4
            | TypeSig::U4 => Value::I32(0),
            TypeSig::I8 | TypeSig::U8 => Value::I64(0),
            TypeSig::IntPtr | TypeSig::UIntPtr => Value::NativeInt(0),
            TypeSig::R4 | TypeSig::R8 => Value::F(0.0),
            TypeSig::ValueType(_) => Value::I32(0),
            _ => Value::Null,
        }
    }

    pub fn alloc_array(&mut self, element_type: TypeId, length: usize) -> Handle {
        let ty = self.loader.registry.ty(element_type);
        let primitive = ty.primitive;
        let is_reference = !ty.kind.is_value_like();
        let array_type = self
            .loader
            .registry
            .find_sz_array(element_type)
            .unwrap_or_else(|| self.loader.core().array);
        let storage = ArrayStorage::zeroed(primitive, is_reference, length);
        self.stats.allocations += 1;
        let array = ClrArray {
            array_type,
            element_type,
            storage,
            dimensions: vec![length as u32],
        };
        self.attribute_array(element_type, array.size_hint());
        self.heap.alloc(array)
    }

    /// Allocates an array whose elements are untyped evaluation-stack values.
    ///
    /// This is the storage the generic collections are built on. `object[]`
    /// would force every `int` into a box; `Values` storage holds an `I32` slot
    /// directly, and the collector still traces it because a `Value` reports
    /// the handles it carries.
    pub fn alloc_value_array(&mut self, length: usize) -> Handle {
        let element_type = self.loader.core().object;
        let array_type = self
            .loader
            .registry
            .find_sz_array(element_type)
            .unwrap_or_else(|| self.loader.core().array);
        self.stats.allocations += 1;
        let array = ClrArray {
            array_type,
            element_type,
            storage: ArrayStorage::Values(vec![Value::Null; length]),
            dimensions: vec![length as u32],
        };
        self.attribute_array(element_type, array.size_hint());
        self.heap.alloc(array)
    }

    pub fn box_value(&mut self, type_id: TypeId, value: Value) -> Handle {
        self.stats.allocations += 1;
        let boxed = ClrBox { type_id, shown: TypeId::INVALID, value };
        self.attribute(type_id, boxed.size_hint());
        self.heap.alloc(boxed)
    }

    /// Charges an array to its element type, when something is profiling.
    #[inline]
    fn attribute_array(&mut self, element: TypeId, bytes: usize) {
        if let Some(profiler) = self.profiler.as_mut() {
            profiler.allocated_array(element, bytes);
        }
    }

    /// Charges an allocation to a type, when something is profiling.
    ///
    /// Takes the size the *collector* will account for rather than a size of
    /// its own, so "what allocated the bytes" and "how full the heap is" can
    /// never disagree.
    #[inline]
    fn attribute(&mut self, type_id: TypeId, bytes: usize) {
        if let Some(profiler) = self.profiler.as_mut() {
            profiler.allocated(type_id, bytes);
        }
    }

    /// The type of an object. An object can be here before the news of its
    /// type, when another thread made both: this thread's copy of the registry
    /// knows it afterwards.
    pub fn type_of(&mut self, handle: Handle) -> Option<TypeId> {
        self.peek_type_of(handle).map(|ty| self.known(ty))
    }

    /// A type an object or a struct says it is of, for this thread to look up.
    pub fn known(&mut self, ty: TypeId) -> TypeId {
        if ty.is_valid() && ty.index() >= self.loader.registry.type_count() {
            self.loader.catch_up();
        }
        ty
    }

    /// [`Self::type_of`] for one of the types every thread knows from the
    /// start: `None` when it is one this thread has not heard of.
    pub fn old_type_of(&self, handle: Handle) -> Option<TypeId> {
        self.peek_type_of(handle).filter(|t| t.index() < self.loader.registry.type_count())
    }

    /// [`Self::type_of`] for telling two types apart, not for looking one up.
    pub fn peek_type_of(&self, handle: Handle) -> Option<TypeId> {
        // `with_any` keeps the borrow inside the lock; see `SharedHeap`.
        self.heap.with_any(handle, |obj| {
        let any = obj.as_any();
        if let Some(o) = any.downcast_ref::<ClrObject>() {
            Some(o.type_id)
        } else if any.downcast_ref::<ClrString>().is_some() {
            Some(self.loader.core().string)
        } else if let Some(a) = any.downcast_ref::<ClrArray>() {
            Some(a.array_type)
        } else if let Some(b) = any.downcast_ref::<ClrBox>() {
            Some(b.type_id)
        } else if let Some(d) = any.downcast_ref::<ClrDelegate>() {
            Some(d.type_id)
        } else if let Some(e) = any.downcast_ref::<ClrException>() {
            Some(e.type_id)
        } else {
            Some(self.loader.core().object)
        }
        })
        .flatten()
    }

    /// What `GetType()` answers: [`Self::exact_type_of`], and `int[]` of an
    /// array. Looks into the object once, as this is asked all the time.
    pub fn seen_type_of(&mut self, handle: Handle) -> Option<TypeId> {
        enum Seen {
            Is(TypeId, TypeId),
            Array(TypeId, usize),
            Other,
        }
        let seen = self.heap.with_any(handle, |obj| {
            let any = obj.as_any();
            if let Some(o) = any.downcast_ref::<ClrObject>() {
                Seen::Is(o.type_id, o.shown)
            } else if let Some(b) = any.downcast_ref::<ClrBox>() {
                Seen::Is(b.type_id, b.shown)
            } else if let Some(a) = any.downcast_ref::<ClrArray>() {
                Seen::Array(a.element_type, a.dimensions.len())
            } else {
                Seen::Other
            }
        })?;
        match seen {
            Seen::Is(own, told) if !told.is_valid() => Some(own),
            Seen::Array(element, rank) if rank > 1 => Some(self.loader.grid_type_of(element, rank as u32)),
            Seen::Array(element, _) => Some(self.loader.array_type_of(element)),
            _ => self.exact_type_of(handle),
        }
    }

    /// [`Self::type_of`] as the program sees it: a list is a `List<int>`
    /// when it was made as one.
    pub fn exact_type_of(&mut self, handle: Handle) -> Option<TypeId> {
        let own = self.type_of(handle)?;
        let Some(told) = self.told_type_of(handle) else { return Some(own) };
        let registry = &self.loader.registry;
        let made = registry.ty(told);
        if made.generic_definition == Some(own) {
            return Some(told);
        }
        if !registry.framework_generic(own) || registry.ty(own).generic_param_count as usize != made.generic_args.len() {
            return Some(own);
        }
        let of = made.generic_args.clone();
        Some(self.loader.construct_generic(own, &of))
    }

    /// The `n`th type argument of an object of a framework generic, if it knows.
    pub fn told_argument(&self, handle: Handle, n: usize) -> Option<TypeId> {
        self.loader.registry.ty(self.told_type_of(handle)?).generic_args.get(n).copied()
    }

    /// Lets `to`, made from `from`, know the same type arguments.
    pub fn tell(&mut self, from: Handle, to: Handle) {
        if let Some(told) = self.told_type_of(from) {
            self.show_as(to, told);
        }
    }

    /// The construction an object of a framework generic was made as, if it knows.
    pub fn told_type_of(&self, handle: Handle) -> Option<TypeId> {
        let object = self.heap.with::<ClrObject, _>(handle, |o| o.shown);
        let shown = object
            .or_else(|| self.heap.with::<ClrBox, _>(handle, |b| b.shown))
            .or_else(|| self.heap.with::<ClrDelegate, _>(handle, |d| d.shown));
        shown.filter(|t| t.is_valid())
    }

    /// Notes which construction an object of a framework generic class is.
    pub fn show_as(&mut self, handle: Handle, construction: TypeId) {
        if self.heap.with_mut::<ClrObject, _>(handle, |o| o.shown = construction).is_none()
            && self.heap.with_mut::<ClrBox, _>(handle, |b| b.shown = construction).is_none()
        {
            self.heap.with_mut::<ClrDelegate, _>(handle, |d| d.shown = construction);
        }
    }

    /// [`Self::show_as`] for what a native returned, by what its signature says:
    /// `ToList<T>()` a `List<T>`, and `Select` some sequence of its result.
    fn show_result(&mut self, method: MethodId, args: &[Value], result: Handle) {
        let info = self.loader.registry.method(method);
        if !matches!(info.signature.return_type.unwrap_modifiers(), rustclr_metadata::TypeSig::GenericInst { .. }) {
            return;
        }
        let unnamed = self.heap.with::<ClrObject, _>(result, |o| (!o.shown.is_valid()).then_some(o.type_id)).flatten();
        let Some(made) = unnamed.filter(|t| self.loader.registry.framework_generic(*t)) else { return };
        let (sig, assembly, has_this, of) = (info.signature.return_type.clone(), info.assembly, info.signature.has_this, self.method_arguments().to_vec());
        let receiver = args.first().filter(|_| has_this).and_then(|v| v.as_handle()).filter(|h| !h.is_null());
        let class = receiver.and_then(|h| self.told_type_of(h)).map(|t| self.loader.registry.ty(t).generic_args.clone()).unwrap_or_default();
        let Some(said) = self.loader.reflect_type_sig_with(assembly, &sig, &class, &of) else { return };
        let ty = self.loader.registry.ty(said);
        let shown = if ty.generic_definition == Some(made) {
            said
        } else if ty.kind == TypeKind::Interface && ty.generic_args.len() == 1 && self.loader.registry.ty(made).generic_param_count == 1 {
            let args = ty.generic_args.clone();
            self.loader.construct_generic(made, &args)
        } else {
            return;
        };
        self.show_as(result, shown);
    }

    /// The `System.Type` instance describing `type_id`, allocated once.
    ///
    /// Reflection identity matters: `typeof(int) == typeof(int)` is reference
    /// equality on .NET, and code does rely on it. Interning here gives that
    /// for free and keeps the object reachable for the process's life.
    pub fn type_object(&mut self, type_id: TypeId) -> Handle {
        if let Some(h) = self.type_objects.get(&type_id) {
            if self.heap.is_valid(*h) {
                return *h;
            }
        }
        let Some(type_type) = self.loader.registry.find_type_by_name("System.Type") else {
            return Handle::NULL;
        };
        let handle = self.alloc_object(type_type);
        self.heap.with_mut::<ClrObject, _>(handle, |o| {
            if o.fields.is_empty() {
                o.fields.push(Value::I32(type_id.0 as i32));
            } else {
                o.fields[0] = Value::I32(type_id.0 as i32);
            }
        });
        let handle = self.process.keep_type_object(type_id, handle);
        self.type_objects.insert(type_id, handle);
        handle
    }

    /// The runtime type a `System.Type` instance describes.
    pub fn type_from_object(&self, handle: Handle) -> Option<TypeId> {
        // Copied out rather than held: the borrow ends before the loader is
        // consulted, which is what an accessor behind a lock will require.
        let described = self
            .heap
            .with::<ClrObject, _>(handle, |o| (o.type_id, o.fields.first().and_then(|f| f.as_i32())))?;
        let type_type = self.loader.registry.find_type_by_name("System.Type")?;
        if described.0 != type_type {
            return None;
        }
        let id = described.1?;
        let id = TypeId(id as u32);
        if id.index() < self.loader.registry.type_count() {
            Some(id)
        } else {
            None
        }
    }

    pub fn type_name_of(&self, handle: Handle) -> String {
        self.old_type_of(handle)
            .map(|t| self.loader.registry.ty(t).full_name())
            .unwrap_or_else(|| "<unknown>".into())
    }

    // -- GC ------------------------------------------------------------------

    fn roots(&self) -> Vec<Handle> {
        let mut out = Vec::new();
        for frame in &self.frames {
            for v in frame.args.iter().chain(&frame.locals).chain(&frame.stack) {
                v.trace_handles(&mut out);
            }
            // Two handles a frame holds that are in none of those three.
            //
            // `pending_newobj` is the instance a constructor is running
            // against: allocated, handed to the constructor as `this`, and not
            // yet pushed anywhere. `unwinds` has the exception being
            // dispatched, which lives in a Rust field while filters and
            // finally blocks run — and those run *managed code*, which
            // allocates.
            //
            // Both were invisible to a collection. Neither could be reached
            // before, because a collection only happens where the interpreter
            // asks for one and nothing asked during those windows; an
            // aggressive collector reaches both immediately, and the symptom is
            // a swept exception object surfacing as a type index of -1.
            if let Some(pending) = frame.pending_newobj {
                out.push(pending);
            }
            // A runtime-async frame that has suspended once is the only thing
            // that still knows which task it completes.
            if !frame.async_task.is_null() {
                out.push(frame.async_task);
            }
            frame.exceptions(&mut out);
        }
        out.extend(self.dispatching.iter().copied());
        out.extend(Some(self.running_task.0).filter(|h| !h.is_null()));
        for v in &self.native_roots {
            v.trace_handles(&mut out);
        }
        out.extend([self.flow.context, self.flow.posting].into_iter().filter(|h| !h.is_null()));
        for a in &self.native_activations {
            // SAFETY: whoever listed it takes it off before it returns.
            unsafe { (a.roots)(a.context, &mut out) };
        }
        out.extend(self.struct_cells.iter().copied());
        self.loader.static_roots(&mut out);
        // With what `literal_cache` and `type_objects` name, which are this
        // thread's view of the same objects.
        self.process.roots(&mut out);
        out
    }

    /// Collects if the policy asks for it. Only called between instructions,
    /// where no interior state is mid-update — which is also what makes this
    /// point safe to *stop* at, so it doubles as the safepoint poll.
    ///
    /// The two jobs are deliberately at the same place. A thread that checks
    /// whether it should collect is a thread that has just finished an
    /// instruction, and that is exactly when its roots are describable.
    pub fn maybe_collect(&mut self) {
        // Park here if another thread is collecting. Cheap when nobody is:
        // one relaxed load of the `stopping` flag.
        self.mutators.poll(|| self.roots());

        if self.heap.should_collect() {
            self.force_collect();
        }
    }

    pub fn force_collect(&mut self) {
        let started = self.profiler.as_ref().map(|_| self.host.monotonic_nanos());
        let roots = self.roots();
        // Not a clone: that would say there is a second thread.
        let heap = &self.heap;
        // Every other registered thread parks before `collect` runs, and each
        // hands in its own roots on the way. With one thread this reduces to
        // collecting against `roots` and costs a flag check.
        self.mutators.stop_the_world(roots, |all| heap.collect(all));
        self.stats.collections += 1;
        // The whole stop-the-world, not the marking alone: what a program
        // notices is how long it was not running.
        if let Some(started) = started {
            let elapsed = self.host.monotonic_nanos().saturating_sub(started);
            if let Some(profiler) = self.profiler.as_mut() {
                profiler.collected(elapsed);
            }
        }
    }

    /// An interpreter that runs the same program on another thread.
    ///
    /// Shares the heap, the mutator registry, the native bindings and static
    /// field storage; **copies** the loader. That sounds like two runtimes and
    /// is one, because a loader is finished by the time anything runs: the copy
    /// has the same `TypeId`s and `MethodId`s as the original, so the two read
    /// identical tables and neither pays a lock to do it. See [`Loader`] on why
    /// that holds, and [`Interpreter::diverged`] on what would break it.
    ///
    /// The two are then mutator threads over one object graph: either can
    /// allocate, either can mutate an object the other made, either sees the
    /// other's writes to a static, and a collection on either stops both.
    #[cfg(feature = "threads")]
    pub fn worker(&self, host: Box<dyn Host>) -> Self {
        let mut worker = Self::with_host(host);
        worker.heap = self.heap.clone();
        worker.mutators = self.mutators.clone();
        // Registration follows the registry. Assigning here drops the
        // membership `with_host` took in the throwaway registry it made.
        worker._registration = worker.mutators.register();
        worker.limits = self.limits.clone();
        // Without this every pool worker and every `Thread.Start` thread
        // interpreted: arithmetic that compiled on the main thread ran ~30×
        // slower inside `Parallel.For`.
        worker.native_tier = self.native_tier.as_ref().and_then(|tier| tier.fork());
        worker.loop_threshold = self.loop_threshold;
        // A thread gets 2 MiB of stack from every host here, and the
        // interpreter needs some of it.
        worker.native_stack = Some(1 << 20);

        // One set of monitors, or `lock` would exclude nothing.
        worker.monitors = self.monitors.clone();
        worker.process = self.process.clone();
        // The pool is shared so a worker can queue work and help drain it, but
        // it is *not* started by this: a pool building its own workers would
        // recurse forever.
        worker.pool = self.pool.clone();
        worker.loader = self.loader.clone();
        worker.loader.share_statics_with(&self.loader);
        // Only for this thread may a class be used while its constructor runs.
        for ty in &self.constructing {
            worker.loader.registry.ty_mut(*ty).cctor_state = CctorState::NotRun;
        }
        // The bindings are the same program's, and a native the parent
        // registered has to be reachable from the worker or the two would run
        // different code.
        worker.natives = self.natives.clone();
        // So are the byte images: without them a `Guid` read through a pointer
        // was its reference on every thread but the first.
        worker.native_images = self.native_images.clone();
        worker.async_runtime = self.async_runtime;
        worker.bridge = self.bridge;
        worker.intrinsics = self.intrinsics.clone();
        worker.intrinsics_enabled = self.intrinsics_enabled;
        worker.fused_enabled = self.fused_enabled;
        // Interned strings and `System.Type` instances are identity-bearing:
        // `typeof(T) == typeof(T)` and `ReferenceEquals` on an interned string
        // must hold across threads, so the caches come across rather than being
        // rebuilt into different objects.
        worker.literal_cache = self.literal_cache.clone();
        worker.type_objects = self.type_objects.clone();
        worker.loaded_size = self.loader.registry.method_count() - self.loader.logged_method_count();
        // A thread this worker starts in turn gets the same console.
        worker.host_factory = self.host_factory.clone();
        worker.is_worker = true;
        // Debugged too, when the debugger debugs every thread: no entry stop
        // (the program already started), the breakpoints as they are now.
        if let Some(factory) = &self.debugger_factory {
            worker.debugger = Some(factory());
            worker.debugger_factory = Some(factory.clone());
            worker.announced_entry = true;
            worker.breakpoints = self.breakpoints.clone();
        }
        worker
    }

    /// A console for a thread this program is about to start.
    ///
    /// Real stdio unless the embedder said otherwise. Every place that starts a
    /// managed thread goes through this, so redirecting the console redirects
    /// *all* of it rather than only the thread that happened to be first.
    #[cfg(feature = "threads")]
    pub fn new_host(&self) -> Box<dyn Host> {
        match &self.host_factory {
            Some(build) => build(),
            #[cfg(feature = "std")]
            None => Box::new(crate::host::SystemHost::new()),
            // Without `std` there is no stdio to fall back to: an embedder
            // that starts threads installs a `host_factory`; otherwise the
            // thread's output is kept, not lost.
            #[cfg(not(feature = "std"))]
            None => Box::new(crate::host::CaptureHost::new()),
        }
    }

    /// Runs `body` on a real OS thread and returns a token for joining it.
    ///
    /// The thread gets a worker: same heap, same statics, same bindings, its
    /// own frames. It is a *managed* thread in every sense that matters — it
    /// allocates into the same object graph, it is stopped by a collection, and
    /// what it writes to a static is what the starting thread reads.
    #[cfg(feature = "threads")]
    pub fn spawn(
        &mut self,
        host: Box<dyn Host>,
        body: impl FnOnce(&mut Interpreter) -> ExecResult<()> + Send + 'static,
    ) -> ExecResult<u64> {
        let mut worker = self.worker(host);
        let started = rustclr_thread::thread::Builder::new().spawn(move || {
            worker.set_stack(rustclr_thread::thread::DEFAULT_STACK);
            let result = body(&mut worker);
            // The worker's loader is dropped here, and with it its registration
            // in the mutator registry — a collection will stop waiting for a
            // thread that has gone.
            (result, worker.diverged())
        });
        // The system has no room for one more: an exception, as on .NET, which
        // the program may answer by waiting for some of those it has.
        let handle = started.map_err(|_| {
            ExecutionError::exception(
                ClrExceptionKind::OutOfMemory,
                "Insufficient memory to continue the execution of the program.",
            )
        })?;
        self.next_thread_id = self.next_thread_id.wrapping_add(1).max(1);
        let id = self.next_thread_id;
        self.threads.insert(id, handle);
        Ok(id)
    }

    /// How many other mutators are registered.
    ///
    /// Zero means nothing else is running managed code, so a task still pending
    /// will stay that way — which is the difference between waiting and
    /// hanging.
    pub fn other_threads_running(&self) -> usize {
        self.mutators.registered().saturating_sub(1)
    }

    /// Whether this interpreter started the thread with that id.
    ///
    /// Join handles belong to the interpreter that spawned them, so a thread
    /// waiting on a task another thread started has to watch instead of join.
    #[cfg(feature = "threads")]
    pub fn owns_thread(&self, id: u64) -> bool {
        self.threads.contains_key(&id)
    }

    /// Waits for a thread started by [`Interpreter::spawn`].
    ///
    /// Waiting reaches no safe point, so it is done inside [`Self::blocking`]:
    /// a collection on the thread being waited for would otherwise wait for
    /// this one forever. That deadlock is not hypothetical — it is the first
    /// thing the safepoint protocol got wrong.
    #[cfg(feature = "threads")]
    pub fn join(&mut self, id: u64) -> ExecResult<()> {
        let Some(handle) = self.threads.remove(&id) else {
            return Ok(());
        };
        let joined = self.blocking(|_| handle.join());
        // The joined thread may have grown the registry; its results can name
        // what it grew.
        self.loader.catch_up();
        match joined {
            Ok((result, diverged)) => {
                if diverged {
                    return Err(ExecutionError::Unsupported(
                        "a thread grew the type registry while another was running: this runtime                          gives each thread an identical copy of the loader, and one that grows is                          no longer identical. See docs/limitations.md."
                            .into(),
                    ));
                }
                result
            }
            // A panic in managed code is a runtime bug, not a program error.
            Err(_) => Err(ExecutionError::InvalidProgram(
                "a managed thread panicked".into(),
            )),
        }
    }

    /// The task pool, started on first use.
    #[cfg(feature = "threads")]
    pub fn task_pool(&mut self) -> crate::pool::TaskPool {
        if let Some(pool) = &self.pool {
            return pool.clone();
        }
        // The pool's workers get whatever console this interpreter hands out,
        // so a redirected console reaches `Task.Run` as well as `Main`.
        let factory = self.host_factory.clone();
        let pool = crate::pool::TaskPool::start(self, self.scheduler, move || match &factory {
            Some(build) => build(),
            None => crate::pool::default_host(),
        });
        self.pool = Some(pool.clone());
        pool
    }

    /// The threads the pool has now: none before the first task.
    #[cfg(feature = "threads")]
    pub fn pool_threads(&self) -> usize {
        self.pool.as_ref().map_or(0, |p| p.worker_count())
    }

    /// Queues managed work on the pool.
    #[cfg(feature = "threads")]
    pub fn queue_work(
        &mut self,
        job: Box<dyn FnOnce(&mut Interpreter) + Send>,
    ) {
        let job = self.carrying(self.flow.captured(), job);
        let worker = self.pool_worker_index();
        let pool = self.task_pool();
        pool.submit(job, worker, self);
    }

    /// This thread's slot in the pool's run queue, if it is a pool worker.
    #[cfg(feature = "threads")]
    pub fn pool_worker_index(&self) -> Option<usize> {
        if self.is_pool_worker { self.pool_worker_index } else { None }
    }

    /// Queues managed work to run after a delay.
    #[cfg(feature = "threads")]
    pub fn queue_work_after(
        &mut self,
        delay: core::time::Duration,
        job: Box<dyn FnOnce(&mut Interpreter) + Send>,
    ) {
        let job = self.carrying(self.flow.captured(), job);
        let pool = self.task_pool();
        pool.schedule(delay, job, self);
    }

    /// `job`, to run in `context` whichever thread runs it: a pool worker, or
    /// one that waits for a task and helps meanwhile, whose own context must
    /// still be there afterwards.
    #[cfg(feature = "threads")]
    fn carrying(&mut self, context: Handle, job: Box<dyn FnOnce(&mut Interpreter) + Send>) -> Box<dyn FnOnce(&mut Interpreter) + Send> {
        // A queue holds it where no collection looks.
        if !context.is_null() {
            self.heap.pin(context);
        }
        Box::new(move |worker| {
            worker.with_flows(Flow { context, ..Flow::default() }, job);
            if !context.is_null() {
                worker.heap.unpin(context);
            }
        })
    }

    /// Announces this thread blocked until the guard drops.
    ///
    /// For a pool worker waiting for work: it is between jobs, so its frames
    /// are empty and there is next to nothing for a collection to keep.
    #[cfg(feature = "threads")]
    pub fn blocked_now(&self) -> rustclr_gc::safepoint::Blocked {
        // What it does keep between two jobs: its `[ThreadStatic]` values, and
        // the cells the next struct is made in, which would otherwise be swept
        // while it sleeps and used after.
        let mut kept = self.struct_cells.clone();
        self.loader.thread_roots(&mut kept);
        self.mutators.blocked_with(kept)
    }

    /// Keeps a runtime failure that happened where nothing could return it —
    /// inside a pool job — so the program stops with it instead of losing it.
    ///
    /// A managed exception is not kept: it has an object, and the task it
    /// faults carries it to whoever awaits. Everything else — an unresolvable
    /// token, a missing native — has no object, and faulting a task with
    /// nothing is how it used to disappear.
    #[cfg(feature = "threads")]
    pub fn report_fatal(&self, error: &ExecutionError) {
        if matches!(error, ExecutionError::Exception { .. }) {
            return;
        }
        if let Some(pool) = &self.pool {
            pool.record_fatal(error.clone());
        }
    }

    /// The same for an exception nobody will ever be handed, which ends a .NET
    /// program: one that left a `ThreadPool.QueueUserWorkItem` callback.
    #[cfg(feature = "threads")]
    pub fn report_unhandled(&self, error: &ExecutionError) {
        if let ExecutionError::Exception { object, .. } = error {
            if !object.is_null() {
                self.heap.pin(*object);
            }
        }
        if let Some(pool) = &self.pool {
            pool.record_fatal(error.clone());
        }
    }

    /// A failure some pool job recorded with [`Self::report_fatal`].
    #[cfg(feature = "threads")]
    pub fn fatal_error(&self) -> Option<ExecutionError> {
        self.pool.as_ref().and_then(|p| p.fatal())
    }

    /// Runs one queued job here, if there is one. Used by a thread that would
    /// otherwise idle waiting for a task.
    #[cfg(feature = "threads")]
    pub fn help_with_queued_work(&mut self) -> bool {
        let Some(pool) = self.pool.clone() else { return false };
        // A helped job is a unit of work of its own, run from inside whatever
        // native is waiting — for the main thread, `GetResult` on `Main`'s
        // task, which lasts the whole program. Every value managed code hands
        // back while a native is running is kept as a root until that native
        // returns, so without this cut a job's results would outlive it for as
        // long as the wait lasts, held alive and walked by every root scan.
        // Nothing the waiting native holds is above the mark, so dropping what
        // the job added is safe.
        let mark = self.native_roots.len();
        let ran = pool.run_one(self);
        self.native_roots.truncate(mark);
        ran
    }

    /// Whether anything could still complete a pending task.
    ///
    /// Pool workers are always registered, so counting mutators alone would say
    /// "yes" forever. What matters is whether work is outstanding, or a thread
    /// that is not a pool worker is running.
    #[cfg(feature = "threads")]
    pub fn work_may_still_arrive(&self) -> bool {
        let pooled = self.pool.as_ref().map(|p| p.worker_count()).unwrap_or(0);
        let outstanding = self.pool.as_ref().map(|p| p.outstanding()).unwrap_or(0);
        outstanding > 0 || self.mutators.registered().saturating_sub(1 + pooled) > 0
    }

    /// Takes the monitor on `object` — the `Enter` half of `lock (object)`.    /// Takes the monitor on `object` — the `Enter` half of `lock (object)`.
    ///
    /// Blocks until it is free. The wait is announced to the collector, since
    /// a thread queued on a lock reaches no safe point of its own.
    pub fn monitor_enter(&mut self, object: Handle) {
        let monitors = self.monitors.clone();
        let mutators = self.mutators.clone();
        {
            // Roots only if this actually has to wait: an uncontended lock —
            // nearly every one, and every interlocked step — never needs them,
            // and gathering them walks every frame.
            let this: &Self = self;
            monitors.enter(object, &mut |wait| {
                let guard = mutators.blocked_with(this.roots());
                #[cfg(feature = "threads")]
                let pool = this.pool.clone().filter(|_| this.is_pool_worker);
                #[cfg(feature = "threads")]
                let _away = pool.as_ref().map(|p| p.worker_blocking(this));
                wait();
                drop(guard);
            });
        }
        // Taking a lock is how another thread's objects reach this one, so
        // this is where this copy of the registry catches up with theirs.
        self.loader.catch_up();
    }

    /// `Monitor.Wait` — releases the monitor, waits for a pulse, retakes it.
    ///
    /// `false` when this thread does not hold the monitor.
    pub fn monitor_wait(
        &mut self,
        object: Handle,
        timeout: Option<core::time::Duration>,
    ) -> crate::monitor::Wait {
        let monitors = self.monitors.clone();
        let mutators = self.mutators.clone();
        let roots = self.roots();
        // A worker that waits for a pulse is lost to the pool like one in any
        // other wait, and the job that pulses may still be queued.
        #[cfg(feature = "threads")]
        let pool = self.pool.clone().filter(|_| self.is_pool_worker);
        monitors.wait(object, timeout, &mut |wait| {
            let guard = mutators.blocked_with(roots.clone());
            #[cfg(feature = "threads")]
            let _away = pool.as_ref().map(|p| p.worker_blocking(self));
            wait();
            drop(guard);
        })
    }

    /// `Monitor.Pulse` — lets waiters on `object` re-check.
    pub fn monitor_pulse(&mut self, object: Handle) {
        self.monitors.pulse(object);
    }

    /// Releases one level of the monitor on `object`, if this thread holds it.
    pub fn monitor_exit(&mut self, object: Handle) -> bool {
        self.monitors.exit(object)
    }

    /// Whether this thread holds the monitor on `object`.
    pub fn monitor_held(&self, object: Handle) -> bool {
        self.monitors.holds(object)
    }

    /// Runs `f` with no other thread inside an interlocked operation.
    ///
    /// `Interlocked.Increment` is a read, an add and a write, and each of those
    /// takes the heap or statics lock separately — so without this, two threads
    /// interleave between them and one increment is lost. The lock is the
    /// monitor on a handle no object can have, which reuses machinery that
    /// already announces itself to the collector.
    pub fn interlocked<R>(&mut self, f: impl FnOnce(&mut Self) -> R) -> R {
        self.monitor_enter(Handle::NULL);
        let out = f(self);
        self.monitor_exit(Handle::NULL);
        out
    }

    /// Whether this interpreter's loader has grown since it was copied.
    ///
    /// Two loaders that were identical stay identical only while neither adds
    /// to its registry, and a `MethodId` minted on one thread means nothing on
    /// another — it would name a different method, or none. Growth is rare and
    /// bounded: an interface stub for a native implementation, or
    /// `MakeGenericType`. This is how a thread notices it happened.
    pub fn diverged(&self) -> bool {
        // Logged growth is shared by every copy, so only growth that bypassed
        // the log — loading an assembly on a worker — makes copies disagree.
        self.loaded_size != 0
            && self.loader.registry.method_count() - self.loader.logged_method_count() != self.loaded_size
    }

    /// Bytes an instance of `type_id` occupies, for marshalling.
    pub fn size_of_public(&self, type_id: TypeId) -> usize {
        self.size_of(type_id)
    }

    /// A pointer to a fresh byte buffer of `size` bytes.
    pub fn alloc_pointer(&mut self, size: usize) -> crate::value::RawPtr {
        let buffer = self.alloc_byte_buffer(size);
        crate::value::RawPtr { buffer, offset: 0 }
    }

    /// Reads `width` bytes through a pointer.
    pub fn read_pointer(
        &mut self,
        p: crate::value::RawPtr,
        width: usize,
    ) -> ExecResult<Value> {
        self.load_pointer_sized(p, width)
    }

    /// Writes `width` bytes through a pointer.
    pub fn write_pointer(
        &mut self,
        p: crate::value::RawPtr,
        value: Value,
        width: usize,
    ) -> ExecResult<()> {
        let op = match width {
            1 => Op::StindI1,
            2 => Op::StindI2,
            8 => Op::StindI8,
            _ => Op::StindI4,
        };
        self.store_through_pointer(p, value, op)
    }

    /// `cpblk`, for the BCL's `Unsafe.CopyBlock`.
    pub fn copy_block_public(&mut self, to: Value, from: Value, count: usize) -> ExecResult<()> {
        self.copy_block(to, from, count)
    }

    /// `initblk`, for the BCL's `Unsafe.InitBlock`.
    pub fn fill_block_public(&mut self, to: Value, fill: u8, count: usize) -> ExecResult<()> {
        self.fill_block(to, fill, count)
    }

    /// The mutator registry this interpreter belongs to.
    ///
    /// A second interpreter built on the same registry and the same
    /// [`SharedHeap`] is a second mutator thread: allocation is serialised by
    /// the heap lock, and collection stops both.
    pub fn mutators(&self) -> &Mutators {
        &self.mutators
    }

    /// Marks a stretch of work that reaches no safepoint — a blocking call,
    /// or native code the runtime cannot interrupt.
    ///
    /// A collection may proceed while this is held; the thread's roots were
    /// recorded when it entered. Dropping the guard is itself a safepoint, so
    /// a thread that returns mid-collection waits rather than running on a
    /// heap being swept.
    pub fn blocking<R>(&mut self, f: impl FnOnce(&mut Self) -> R) -> R {
        // The roots go with it. A thread waiting in `Join` still holds every
        // local in its frames, and a collection that ran while it was away used
        // to sweep them.
        let guard = self.mutators.blocked_with(self.roots());
        // A pool worker that blocks is a worker the pool has lost for the
        // duration, so it says so — and the pool starts another if that leaves
        // queued work with nobody to run it.
        #[cfg(feature = "threads")]
        let pool = self.pool.clone().filter(|_| self.is_pool_worker);
        #[cfg(feature = "threads")]
        let _away = pool.as_ref().map(|p| p.worker_blocking(self));

        let out = f(self);
        drop(guard);
        out
    }

    /// Has the host do something that may take long. A collection goes on
    /// meanwhile, as with [`Self::blocking`], but the roots are only gathered
    /// if there is one: a program may ask thousands of times a second.
    pub fn ask_host<R>(&mut self, f: impl FnOnce(&mut dyn Host) -> R) -> R {
        #[cfg(feature = "threads")]
        let pool = self.pool.clone().filter(|_| self.is_pool_worker);
        #[cfg(feature = "threads")]
        let _slot = pool.as_ref().map(|p| p.worker_blocking(self));
        let host: *mut dyn Host = &mut *self.host;
        // SAFETY: nothing but the host is used before the guard drops, and the
        // collector, which then looks at this interpreter, leaves that alone.
        let _away = unsafe { self.leave() };
        f(unsafe { &mut *host })
    }

    /// This thread goes into native code, and may be there for long: until the
    /// guard drops a collection goes on without it. Its roots are looked for
    /// here only if there is one, so that a short call costs next to nothing.
    ///
    /// # Safety
    ///
    /// Until then nothing may use this interpreter, and it may not move. A
    /// call back into managed code drops the guard first and takes another
    /// one after.
    pub unsafe fn leave(&self) -> rustclr_gc::safepoint::Blocked {
        fn roots(whom: usize) -> Vec<Handle> {
            // SAFETY: see above; the collector holds the registry's lock, so
            // the thread cannot come back while it looks.
            unsafe { &*(whom as *const Interpreter) }.roots()
        }
        unsafe { self.mutators.blocked_by(roots, self as *const Self as usize) }
    }

    /// Gives up the core for a moment, for a loop waiting on another thread.
    ///
    /// Not [`blocking`](Self::blocking): that publishes this thread's roots —
    /// every frame and every static, under the statics lock — on the way in,
    /// which is right for a wait of unknown length and ruinous for a loop that
    /// yields thousands of times a second. A `Task.Wait` loop doing that held
    /// the statics lock nearly all the time, and the worker it was waiting for
    /// queued on that lock: Roslyn's concurrent build stalled for minutes.
    /// A yield is short, so polling the safe point before it is enough to keep
    /// a collection from waiting on this thread.
    pub fn yield_briefly(&mut self) {
        self.mutators.poll(|| self.roots());
        #[cfg(feature = "threads")]
        rustclr_thread::thread::yield_now();
    }

    /// One turn of a loop that waits for another thread's work.
    ///
    /// The first turns are yields: what such a loop waits for is mostly about
    /// to finish. Later ones sleep, until the task it waits for ends, and for a
    /// sixteenth of the time waited so far at most, so that a wait for
    /// something else ends late by little and a long one leaves the processor
    /// alone. `Main` of a server is such a wait, from start to end: yielding
    /// all the way, it took most of a core from the requests.
    ///
    /// A pool worker that sleeps here does not run what is queued, and the pool
    /// is told so.
    #[cfg(feature = "threads")]
    pub fn wait_a_turn(&mut self, wait: &mut Waiting) {
        use core::time::Duration;
        const YIELDS: u32 = 64;
        wait.turns = wait.turns.saturating_add(1);
        if wait.turns <= YIELDS {
            return self.yield_briefly();
        }
        if let (None, Some(task), Some(pool)) = (&wait.awaited, wait.task, &self.pool) {
            wait.awaited = Some(pool.await_task(task));
            return; // it may have ended just before
        }
        let now = rustclr_thread::time::Instant::now();
        let since = *wait.since.get_or_insert(now);
        let most = Duration::from_millis(if wait.awaited.is_some() { 50 } else { 10 });
        let nap = (now.saturating_duration_since(since) / 16).clamp(Duration::from_micros(100), most);
        let nap = wait.until.map_or(nap, |at| nap.min(at.saturating_duration_since(now)));
        let pool = self.pool.clone().filter(|_| self.is_pool_worker);
        let _slot = pool.as_ref().map(|p| p.worker_blocking(self));
        // SAFETY: nothing below uses the interpreter before the guard drops.
        let _away = unsafe { self.leave() };
        match &mut wait.awaited {
            Some(task) => task.sleep(nap),
            None => rustclr_thread::thread::sleep(nap),
        }
    }

    /// `task` has its final state: whoever sleeps for it wakes.
    #[cfg(feature = "threads")]
    pub fn task_ended(&self, task: Handle) {
        if let Some(pool) = &self.pool {
            pool.task_ended(task);
        }
    }

    /// Marks this interpreter as one of the pool's own workers.
    #[cfg(feature = "threads")]
    pub fn mark_as_pool_worker(&mut self, pool: crate::pool::TaskPool, index: usize) {
        self.pool = Some(pool);
        self.is_pool_worker = true;
        self.pool_worker_index = Some(index);
    }

    // -- compilation ---------------------------------------------------------

    pub fn compile(&mut self, method: MethodId) -> ExecResult<Arc<CompiledMethod>> {
        if let Some(c) = self.code_cache.get(method.index()) {
            return Ok(c.clone());
        }
        self.loader.bind_before_running(method)?;
        let info = self.loader.registry.method(method);
        let MethodKind::Il(body) = &info.kind else {
            return Err(ExecutionError::MissingImplementation(format!(
                "{} has no IL body",
                info.qualified_name
            )));
        };

        let instructions = decode_all(&body.il)?;
        let end = instructions.last().map(|l| l.next_offset() as usize).unwrap_or(0);
        let mut index_of_offset = vec![u32::MAX; end + 1];
        for (i, ins) in instructions.iter().enumerate() {
            index_of_offset[ins.offset as usize] = i as u32;
        }
        // Branching to the end of the method falls out of it.
        index_of_offset[end] = instructions.len() as u32;

        let assembly = info.assembly;
        // `[SkipLocalsInit]`, which .NET builds its own libraries with, only
        // promises that nobody reads a local before writing it. A struct is
        // still written field by field through its address, so every local
        // starts out as a zero of its type all the same.
        let local_sigs = body.locals.clone();
        let local_defaults: Vec<Value> = local_sigs.iter().map(|t| self.default_local(assembly, t)).collect();
        let info = self.loader.registry.method(method);
        let MethodKind::Il(body) = &info.kind else { unreachable!("checked above") };
        let generic_struct_locals: Vec<(usize, TypeSig)> = local_sigs
            .iter()
            .enumerate()
            .filter(|(_, t)| {
                matches!(t.unwrap_modifiers(), TypeSig::GenericInst { is_value_type: true, .. })
                    && crate::loader::mentions_generic_parameter(t)
            })
            .map(|(i, t)| (i, t.clone()))
            .collect();
        let single_precision = self.single_precision(assembly, info, body, &instructions);
        let fused = fused::fuse(&instructions);
        let runtime_async = info.is_runtime_async();
        // A runtime-async `Task` method's IL `ret` carries nothing, whatever
        // its signature says; a `Task<T>` method's carries the `T`.
        let returns_void = if runtime_async { !info.runtime_async_returns_value() } else { info.returns_void() };
        let compiled = Arc::new(CompiledMethod {
            runtime_async,
            returns_void,
            single_precision,
            fused,
            local_defaults,
            generic_struct_locals,
            method,
            instructions,
            index_of_offset,
            max_stack: body.max_stack,
            local_types: body.locals.clone(),
            exception_clauses: body.exception_clauses.clone(),
            init_locals: body.init_locals,
            arg_count: info.arg_count(),
        });
        self.code_cache.insert(method.index(), compiled.clone());
        Ok(compiled)
    }

    /// See [`CompiledMethod::single_precision`]. Both operands of C# float
    /// arithmetic are `float`, and the right one is what the instruction just
    /// before left on the stack, so that instruction's result type decides.
    fn single_precision(
        &self,
        assembly: crate::AssemblyId,
        info: &crate::types::MethodInfo,
        body: &crate::types::IlBody,
        instructions: &[Instruction],
    ) -> Vec<u64> {
        use crate::opcode::Op::*;
        let is_r4 = |sig: &TypeSig| matches!(sig.unwrap_modifiers(), TypeSig::R4);
        let local = |n: u32| body.locals.get(n as usize).is_some_and(is_r4);
        let argument = |n: u32| {
            let n = if info.is_static() { Some(n as usize) } else { (n as usize).checked_sub(1) };
            n.and_then(|n| info.signature.params.get(n)).is_some_and(is_r4)
        };
        let here = self.loader.assembly(assembly);
        let mut single = false;
        let mut bits: Vec<u64> = Vec::new();
        for (i, ins) in instructions.iter().enumerate() {
            // `single` is still about the previous instruction here.
            single = match ins.op {
                Add | Sub | Mul | Div | Rem => {
                    if single {
                        if bits.is_empty() {
                            bits = vec![0; instructions.len().div_ceil(64)];
                        }
                        bits[i / 64] |= 1 << (i % 64);
                    }
                    single
                }
                Neg | Dup | Nop => single,
                LdcR4 | ConvR4 | LdelemR4 | LdindR4 => true,
                Ldloc0 => local(0),
                Ldloc1 => local(1),
                Ldloc2 => local(2),
                Ldloc3 => local(3),
                LdlocS | Ldloc => ins.operand.as_var().is_some_and(local),
                Ldarg0 => argument(0),
                Ldarg1 => argument(1),
                Ldarg2 => argument(2),
                Ldarg3 => argument(3),
                LdargS | Ldarg => ins.operand.as_var().is_some_and(argument),
                Ldfld | Ldsfld => ins
                    .operand
                    .as_token()
                    .and_then(|t| self.loader.resolve_field_token(here, t))
                    .is_some_and(|f| is_r4(&self.loader.registry.field(f).signature)),
                Call | Callvirt => ins
                    .operand
                    .as_token()
                    .and_then(|t| self.loader.resolve_method_token(here, t))
                    .is_some_and(|m| is_r4(&self.loader.registry.method(m).signature.return_type)),
                Ldobj | Ldelem => ins
                    .operand
                    .as_token()
                    .and_then(|t| self.loader.resolve_type_token(here, t))
                    .is_some_and(|t| t == self.loader.primitive_type(crate::types::Primitive::Single)),
                _ => false,
            };
        }
        bits
    }

    // -- entry points --------------------------------------------------------

    /// Says that the calling thread's stack has `bytes` below here.
    #[inline(never)]
    pub fn set_stack(&mut self, bytes: usize) {
        let here = 0u8;
        // What the deepest native, and the exception it ends in, still need.
        const ROOM: usize = 256 << 10;
        self.stack_floor = (core::ptr::addr_of!(here) as usize).saturating_sub(bytes.saturating_sub(ROOM));
    }

    /// Whether another call from a native would run off the stack.
    #[inline(always)]
    fn stack_is_low(&self) -> bool {
        let here = 0u8;
        (core::hint::black_box(core::ptr::addr_of!(here)) as usize) < self.stack_floor
    }

    /// Runs a method to completion and returns its result.
    pub fn invoke(&mut self, method: MethodId, args: Vec<Value>) -> ExecResult<Option<Value>> {
        if self.stack_is_low() {
            return Err(self.out_of_stack());
        }
        // What a native calls (a delegate, a continuation) may come from
        // another thread, and be of a type or an instantiation made there.
        self.loader.catch_up();
        let base = self.frames.len();
        // Mark the floor for this invocation. A method returning *to* the floor
        // is returning to this call, not to the managed frame underneath it —
        // without which its result would be pushed onto an unrelated
        // evaluation stack and lost to the caller here.
        let previous_floor = core::mem::replace(&mut self.frame_floor, base);
        let result = match self.enter(method, args) {
            Ok(Entered::Native(v)) => Ok(v),
            Ok(Entered::Frame) => self.run_until(base),
            Err(e) => Err(e),
        };
        self.frame_floor = previous_floor;
        self.root_callback_result(&result);
        result
    }

    /// Runs `f` with `context` as this thread's execution context, and gives
    /// the thread its own back after.
    pub fn with_flow<R>(&mut self, context: Handle, f: impl FnOnce(&mut Self) -> R) -> R {
        let posting = self.flow.posting;
        self.with_flows(Flow { context, suppressed: false, posting }, f)
    }

    fn with_flows<R>(&mut self, flow: Flow, f: impl FnOnce(&mut Self) -> R) -> R {
        let before = core::mem::replace(&mut self.flow, flow);
        self.native_roots.extend([Value::Obj(before.context), Value::Obj(before.posting)]);
        let mark = self.native_roots.len();
        let out = f(self);
        self.native_roots.truncate(mark - 2);
        self.flow = before;
        out
    }

    /// Keeps `values` reachable while `f` runs, which may run managed code and
    /// therefore collect.
    ///
    /// For a native holding handles only in Rust locals across a call back
    /// into managed code — a list of continuations being resumed one by one,
    /// say, where resuming the first must not sweep the rest.
    pub fn with_roots<R>(&mut self, values: &[Value], f: impl FnOnce(&mut Self) -> R) -> R {
        let mark = self.native_roots.len();
        self.native_roots.extend(values.iter().cloned());
        let out = f(self);
        self.native_roots.truncate(mark);
        out
    }

    /// Keeps `v` reachable until the running native returns, or until
    /// [`Self::release`] lets go of it.
    pub fn keep(&mut self, v: Value) {
        if self.native_depth > 0 {
            self.native_roots.push(v);
        }
    }

    /// The same whether or not a native is running, for whoever releases it
    /// for certain.
    pub fn hold(&mut self, v: Value) {
        self.native_roots.push(v);
    }

    /// How many values are kept now.
    pub fn kept(&self) -> usize {
        self.native_roots.len()
    }

    /// Lets go of what was kept since there were `mark` of them.
    pub fn release(&mut self, mark: usize) {
        self.native_roots.truncate(mark);
    }

    /// A value managed code hands back to a running native lives only in that
    /// native's Rust locals until it returns, so it is kept as a root until then.
    fn root_callback_result(&mut self, result: &ExecResult<Option<Value>>) {
        if self.native_depth > 0 {
            if let Ok(Some(v)) = result {
                // Structs carry handles too; tracing ignores what holds none.
                self.native_roots.push(v.clone());
            }
        }
    }

    /// [`Self::invoke`], with the frame told which generic construction it
    /// runs for.
    pub fn invoke_in_construction(
        &mut self,
        method: MethodId,
        args: Vec<Value>,
        construction: Option<TypeId>,
    ) -> ExecResult<Option<Value>> {
        if self.stack_is_low() {
            return Err(self.out_of_stack());
        }
        let base = self.frames.len();
        let previous_floor = core::mem::replace(&mut self.frame_floor, base);
        self.site_construction = construction;
        let result = match self.enter(method, args) {
            Ok(Entered::Native(v)) => Ok(v),
            Ok(Entered::Frame) => {
                if construction.is_some() {
                    self.frame().construction = construction;
                }
                self.run_until(base)
            }
            Err(e) => Err(e),
        };
        self.frame_floor = previous_floor;
        self.root_callback_result(&result);
        result
    }

    /// Runs the entry point of an assembly and returns its exit code.
    pub fn run_entry_point(&mut self, assembly: AssemblyId) -> ExecResult<i32> {
        let entry = self.loader.assembly(assembly).entry_point.ok_or_else(|| {
            ExecutionError::MissingImplementation("assembly has no entry point".into())
        })?;

        let method = self
            .loader
            .resolve_method_token(self.loader.assembly(assembly), entry)
            .ok_or(ExecutionError::UnresolvedToken {
                token: entry,
                context: "entry point".into(),
            })?;

        let takes_args = !self.loader.registry.method(method).signature.params.is_empty();
        let args = if takes_args {
            let string_type = self.loader.core().string;
            let host_args: Vec<String> = self.host.args().to_vec();
            let array = self.alloc_array(string_type, host_args.len());
            for (i, a) in host_args.iter().enumerate() {
                let s = self.alloc_string(a);
                self.heap.with_mut::<ClrArray, _>(array, |arr| {
                    arr.storage.set(i, &Value::Obj(s));
                });
            }
            vec![Value::Obj(array)]
        } else {
            Vec::new()
        };

        let module = self.loader.module_initialisers.iter().find(|m| m.0 == assembly).map(|m| m.1);
        let ready = module.map_or(Ok(()), |module| self.ensure_cctor_holding(module, &args));
        let result = ready.and_then(|()| self.invoke(method, args));
        // A failure on a pool thread outranks however `Main` itself ended:
        // it is usually *why* `Main` ended — a continuation that never ran.
        #[cfg(feature = "threads")]
        if let Some(fatal) = self.fatal_error() {
            return Err(fatal);
        }
        // `Environment.Exit` under an `async Main` leaves its task unfinished,
        // which is no error of the program's.
        if let Some(code) = self.exit_requested {
            return Ok(code);
        }
        let result = result?;
        Ok(match result {
            Some(Value::I32(v)) => v,
            Some(Value::I64(v)) => v as i32,
            _ => 0,
        })
    }

    /// Enters a method: either pushes a frame or runs it natively.
    /// True when `method` has no IL body here (a native binding / internal call).
    pub(crate) fn is_native_method(&self, method: MethodId) -> bool {
        !matches!(self.loader.registry.method(method).kind, MethodKind::Il(_))
    }

    /// The arguments of a call with each managed pointer replaced by what it
    /// points at, for a tier that cannot follow one.
    ///
    /// `None` when the copy could come to differ from the original while the
    /// call runs: two pointers into one variable, or a pointer to a field and
    /// a method that looks at fields (`aliased`). What the call leaves behind
    /// the copy goes back with [`Self::store_through`].
    pub fn lend(&mut self, args: &[Value], aliased: bool) -> Option<Vec<Value>> {
        /// The variable a pointer leads into, and whether it is in a frame.
        fn variable(r: &ByRef) -> (bool, u64, u64) {
            match r {
                ByRef::Local { frame, index } => (true, *frame as u64, 2 * *index as u64),
                ByRef::Arg { frame, index } => (true, *frame as u64, 2 * *index as u64 + 1),
                ByRef::Field { object, .. } | ByRef::Boxed { object } => (false, object.to_bits(), 0),
                ByRef::ArrayElement { array, index } => (true, array.to_bits(), *index as u64),
                ByRef::Static { slot, .. } => (false, u64::MAX, *slot as u64),
                ByRef::StructField { base, .. } | ByRef::Bytes { base, .. } => variable(base),
            }
        }
        let mut seen = Vec::new();
        let mut out = args.to_vec();
        for value in &mut out {
            let Value::Ref(r) = value else { continue };
            if let ByRef::Bytes { .. } = r {
                return None;
            }
            if let ByRef::ArrayElement { array, .. } = r {
                // Compiled code addresses a primitive element where it is.
                let flat = self.heap.with::<ClrArray, _>(*array, |a| a.storage.element_width().is_some());
                if flat == Some(true) {
                    continue;
                }
            }
            let place = variable(r);
            if seen.contains(&place) || (aliased && !place.0) {
                return None;
            }
            seen.push(place);
            let r = r.clone();
            *value = self.load_indirect(r).ok()?;
        }
        Some(out)
    }

    fn enter(&mut self, method: MethodId, args: Vec<Value>) -> ExecResult<Entered> {
        self.stats.calls += 1;
        // Taken first: what follows may enter other methods.
        let construction = self.site_construction.take();

        let declaring = self.loader.registry.method(method).declaring_type;
        self.ensure_cctor_holding(declaring, &args)?;

        let kind_is_il = matches!(self.loader.registry.method(method).kind, MethodKind::Il(_));
        if !kind_is_il {
            let value = self.call_non_il(method, &args);
            // a native may have attached a debugger, a profiler or a device
            self.refresh_attention();
            self.recycle(args);
            return Ok(Entered::Native(value?));
        }

        // A runtime-async method returns its *result* from IL; only a frame
        // knows to turn that into a task, so no shortcut below may run one.
        let runtime_async = self.loader.registry.method(method).is_runtime_async();

        if let Some(f) = self.intrinsic_for(method).filter(|_| !runtime_async) {
            let mark = self.native_roots.len();
            self.native_roots.extend(args.iter().cloned());
            self.native_depth += 1;
            let outcome = f(self, &args);
            self.native_depth -= 1;
            self.native_roots.truncate(mark);
            match outcome {
                Ok(Some(value)) => {
                    self.stats.intrinsic_calls += 1;
                    self.recycle(args);
                    return Ok(Entered::Native(value));
                }
                // Declined: the IL runs, with the arguments untouched.
                Ok(None) => self.stats.intrinsics_declined += 1,
                Err(e) => {
                    self.recycle(args);
                    return Err(e);
                }
            }
        }

        // Offer the call to the code generator before building a frame, which
        // is where the saving is: no frame, no locals vector, no decode loop.
        if !runtime_async {
            if let Some(tier) = self.native_tier.as_deref().filter(|t| !t.skips(method)) {
                let tier: *const dyn NativeTier = tier;
                // SAFETY: the tier is not replaced while a program runs, and a
                // `Box` does not move what it holds. It is reached through a
                // pointer because the interpreter it belongs to is lent to it.
                if let Some(outcome) = unsafe { (*tier).try_execute(self, method, &args, construction) } {
                    self.stats.native_tier_calls += 1;
                    self.recycle(args);
                    return outcome.map(Entered::Native);
                }
            }
        }

        if self.frames.len() >= self.limits.max_frames {
            return Err(self.too_deep());
        }

        let code = match self.code_cache.get(method.index()) {
            Some(c) => CodeRef(Arc::as_ptr(c)),
            _ => CodeRef(Arc::as_ptr(&self.compile(method)?)),
        };
        let info = self.loader.registry.method(method);
        let assembly = info.assembly;

        // A property getter / setter whose body is one field access runs
        // without a frame: building and tearing down a frame (locals, stack,
        // pending lists) cost far more than the `ldfld` it wraps, and C# code
        // is full of them. Same field resolution (the method's own assembly)
        // and the same load / store as the instructions; on any error the
        // call falls through to a real frame, so exceptions and stack traces
        // are what they were. Not while a debugger is attached (it must be
        // able to step into the accessor).
        if self.debugger.is_none() && !runtime_async {
            if let Some(result) = self.try_trivial(method, &code, assembly, &args) {
                if self.profiler.is_some() {
                    if let Some(profiler) = self.profiler.as_mut() {
                        profiler.entered(method);
                    }
                }
                self.stats.trivial_calls += 1;
                self.recycle(args);
                return Ok(Entered::Native(result));
            }
        }

        self.push_frame(method, code, args);
        Ok(Entered::Frame)
    }

    /// Makes a frame for `method`, ready to run its first instruction.
    fn push_frame(&mut self, method: MethodId, code: CodeRef, args: Vec<Value>) {
        let assembly = self.loader.registry.method(method).assembly;
        // Missing arguments are a verifier error, but tolerate them as defaults
        // so a malformed call reports as a stack imbalance rather than panicking.
        let mut args = args;
        args.resize(code.arg_count.max(args.len()), Value::Null);

        // Value-type locals need their real zero, resolved once per method
        // when it was compiled.
        let mut locals = self.frame_vec();
        locals.extend_from_slice(&code.local_defaults);
        let stack = self.frame_vec();

        let id = self.next_frame_id;
        self.next_frame_id = self.next_frame_id.wrapping_add(1).max(1);
        let generic_locals = if code.generic_struct_locals.is_empty() { None } else { Some(code.generic_struct_locals.clone()) };

        self.frames.push(Frame {
            method,
            assembly,
            id,
            code,
            args,
            locals,
            stack,
            pc: 0,
            unwinds: Vec::new(),
            handling: Vec::new(),
            passed_through: false,
            constrained: None,
            construction: None,
            pending_newobj: None,
            pending_newobj_is_cell: false,
            is_filter: false,
            async_task: Handle::NULL,
            hosted: false,
            turns_left: self.loop_threshold,
        });
        self.stats.max_frame_depth = self.stats.max_frame_depth.max(self.frames.len());
        // Zero generic struct locals as the construction this call names, so
        // a state machine's `MoveNext` can answer `typeof(T)`.
        if let Some(generic_locals) = generic_locals {
            for (index, sig) in generic_locals {
                let Some(t) = self.frame_type_of_sig(&sig) else { continue };
                if self.loader.registry.ty(t).generic_definition.is_none() {
                    continue;
                }
                let zero = self.zero_of(t);
                if let Some(slot) = self.frames.last_mut().and_then(|f| f.locals.get_mut(index)) {
                    *slot = zero;
                }
            }
        }
        if let Some(profiler) = self.profiler.as_mut() {
            profiler.entered(method);
        }
    }

    // -- hosting compiled code ------------------------------------------------
    //
    // A compiled method has no frame here. When it meets an instruction it has
    // no code for, it borrows one: a frame of its own method, whose evaluation
    // stack gets the operands, in which that single instruction runs and from
    // whose stack the result is taken. Everything an instruction may ask of
    // its frame -- the assembly its tokens belong to, where an exception
    // happened -- is then what it would have been.

    /// Makes a frame for a compiled activation of `method`. Answers where it is
    /// among [`Self::frames`]; it stays there until [`Self::host_leave`].
    ///
    /// `construction` is what the call site named, if the activation was
    /// entered from one that named any.
    pub fn host_enter(
        &mut self,
        method: MethodId,
        args: Vec<Value>,
        construction: Option<TypeId>,
    ) -> ExecResult<usize> {
        if self.frames.len() >= self.limits.max_frames {
            return Err(self.too_deep());
        }
        let code = match self.code_cache.get(method.index()) {
            Some(c) => CodeRef(Arc::as_ptr(c)),
            _ => CodeRef(Arc::as_ptr(&self.compile(method)?)),
        };
        self.push_frame(method, code, args);
        let frame = self.frame();
        frame.hosted = true;
        if construction.is_some() {
            frame.construction = construction;
        }
        Ok(self.frames.len() - 1)
    }

    /// Drops the frame at `at`, which has to be the last one.
    pub fn host_leave(&mut self, at: usize) {
        debug_assert_eq!(self.frames.len(), at + 1, "a hosted frame outlived the one below it");
        self.frames.truncate(at + 1);
        if let Some(frame) = self.frames.pop() {
            self.recycle(frame.args);
            self.recycle(frame.locals);
            self.recycle(frame.stack);
        }
    }

    /// How many frames there are.
    pub fn frame_count(&self) -> usize {
        self.frames.len()
    }

    /// Lends the top frame, which was interpreted until now, to a compiled
    /// activation that goes on with it. Answers where it is.
    pub fn host_adopt(&mut self) -> usize {
        let at = self.frames.len() - 1;
        self.frames[at].hosted = true;
        at
    }

    /// The method of the top frame, and the offset of its next instruction.
    pub fn at_loop(&self) -> Option<(MethodId, u32)> {
        let frame = self.frames.last()?;
        Some((frame.method, frame.code.instructions.get(frame.pc)?.offset))
    }

    /// The frame [`Self::host_enter`] made.
    #[inline]
    pub fn host(&mut self, at: usize) -> &mut Frame {
        &mut self.frames[at]
    }

    /// Runs the instruction at IL offset `offset` in the frame at `at`, and
    /// whatever it calls, to the end. Its operands are on the frame's
    /// evaluation stack and its result is left there. `constrained` is the
    /// prefix before it, if it has one.
    ///
    /// Answers whether control goes on to the next instruction: `false` after
    /// a branch that was taken.
    ///
    /// An exception the instruction raises comes back as the error, whatever
    /// handlers the method has: finding the one that applies is the compiled
    /// code's business. The frame is the last one again either way.
    pub fn host_run(&mut self, at: usize, offset: u32, constrained: Option<Token>) -> ExecResult<bool> {
        debug_assert_eq!(self.frames.len(), at + 1, "only the last frame can run");
        // What `run_until` looks at between instructions, which a compiled
        // loop around this one would otherwise never do.
        if let Some(cancel) = self.cancel.as_ref() {
            if cancel.load(core::sync::atomic::Ordering::Relaxed) {
                return Err(ExecutionError::Cancelled);
            }
        }
        if let Some(budget) = self.limits.max_instructions {
            if self.stats.instructions_executed >= budget {
                return Err(ExecutionError::InstructionBudgetExceeded(budget));
            }
        }
        let frame = &mut self.frames[at];
        let index = frame.code.index_for(offset)?;
        // Not `code_cache`'s borrow but the method's own: see `step`.
        let code: *const CompiledMethod = frame.code.0;
        frame.pc = index + 1;
        frame.constrained = constrained;
        // SAFETY: as in `step`: a compiled method lives as long as the
        // interpreter.
        let instruction = unsafe { &(&*code).instructions[index] };
        if self.attention {
            self.watch_step(at, instruction, false);
        }
        self.stats.instructions_executed += 1;

        // Returning into this frame is returning to managed code, so results
        // are pushed on its stack; returning out of it is not possible.
        let base = at + 1;
        let previous_floor = core::mem::replace(&mut self.frame_floor, at);
        let outcome = match self.execute(instruction) {
            Ok(_) if self.frames.len() > base => self.run_until(base),
            Ok(_) => Ok(None),
            // Thrown on the way into a call, by a frame that was pushed.
            Err(e) if e.is_managed_exception() && self.frames.len() > base => {
                match self.dispatch_exception(e, base) {
                    Ok(None) if self.frames.len() > base => self.run_until(base),
                    other => other,
                }
            }
            Err(e) => Err(e),
        };
        self.frame_floor = previous_floor;
        self.frames.truncate(base);
        match outcome {
            Ok(value) => {
                // A runtime-async callee that parked, or faulted: its task.
                if let Some(value) = value {
                    self.frames[at].stack.push(value);
                }
                Ok(self.frames[at].pc == index + 1)
            }
            Err(e) => Err(e),
        }
    }

    /// The call at IL offset `offset` of the method hosted at `at`, if it is of
    /// a native half and nothing about it depends on who is calling or, short
    /// of its receiver's type, on what with. [`Self::host_native`] then makes
    /// the call without looking any of that up again.
    pub fn native_site(&mut self, at: usize, offset: u32) -> Option<NativeSite> {
        debug_assert_eq!(self.frames.len(), at + 1, "only the last frame can run");
        let index = self.frames[at].code.index_for(offset).ok()?;
        let instruction = &self.frames[at].code.instructions[index];
        if !matches!(instruction.op, Op::Call | Op::Callvirt) {
            return None;
        }
        let token = instruction.operand.as_token()?;
        let method = self.fixed_native(token)?;
        let info = self.loader.registry.method(method);
        let (declaring, has_this) = (info.declaring_type, info.signature.has_this);
        let kind = self.loader.registry.ty(declaring).kind;
        let receiver = match kind {
            _ if !has_this => Receiver::None,
            TypeKind::Delegate if info.name == "Invoke" => {
                return Some(NativeSite { method, type_args: Vec::new(), receiver: Receiver::Delegate, index });
            }
            TypeKind::Interface | TypeKind::Delegate => return None,
            _ if kind.is_value_like() => Receiver::Pointer,
            _ => Receiver::Exactly(declaring),
        };
        if !self.loader.native_keys(method).iter().any(|key| self.natives.contains_key(key.as_str())) {
            self.loader.stand_in(method)?;
        }
        self.ensure_cctor(declaring).ok()?;
        let type_args = self.call_site_type_arguments(token);
        Some(NativeSite { method, type_args, receiver, index })
    }

    /// Makes the call of `site`, in the frame hosted at `at`. `Err` gives the
    /// arguments back: this time it is not so simple, and the instruction has
    /// to run.
    pub fn host_native(
        &mut self,
        at: usize,
        site: &NativeSite,
        args: Vec<Value>,
    ) -> Result<ExecResult<Option<Value>>, Vec<Value>> {
        debug_assert_eq!(self.frames.len(), at + 1, "only the last frame can run");
        if matches!(site.receiver, Receiver::Delegate) {
            return self.host_delegate(at, site, args);
        }
        let simple = !self.attention
            && match site.receiver {
                Receiver::None => true,
                Receiver::Exactly(ty) => {
                    let object = args.first().and_then(|v| v.as_handle());
                    object.is_some_and(|h| !h.is_null() && self.type_of(h) == Some(ty))
                }
                Receiver::Pointer => matches!(args.first(), Some(Value::Ref(_))),
                Receiver::Delegate => false,
            };
        if !simple {
            return Err(args);
        }
        if self.cancel.as_ref().is_some_and(|c| c.load(core::sync::atomic::Ordering::Relaxed)) {
            return Ok(Err(ExecutionError::Cancelled));
        }
        self.frames[at].pc = site.index + 1;
        self.stats.instructions_executed += 1;
        self.stats.calls += 1;
        if !site.type_args.is_empty() {
            let mut staged = self.type_args_pool.pop().unwrap_or_default();
            staged.extend_from_slice(&site.type_args);
            self.stage_type_arguments(staged);
        }
        let previous_floor = core::mem::replace(&mut self.frame_floor, at);
        let result = self.call_non_il(site.method, &args);
        self.frame_floor = previous_floor;
        // A native may have attached a debugger, a profiler or a device.
        self.refresh_attention();
        self.recycle(args);
        Ok(result)
    }

    /// [`Self::host_native`] of a delegate's `Invoke`.
    fn host_delegate(
        &mut self,
        at: usize,
        site: &NativeSite,
        mut args: Vec<Value>,
    ) -> Result<ExecResult<Option<Value>>, Vec<Value>> {
        let target = match args.first() {
            Some(Value::Obj(h)) if !self.attention => self.only_target(*h),
            _ => None,
        };
        let Some(target) = target else {
            return Err(args);
        };
        if self.cancel.as_ref().is_some_and(|c| c.load(core::sync::atomic::Ordering::Relaxed)) {
            return Ok(Err(ExecutionError::Cancelled));
        }
        self.frames[at].pc = site.index + 1;
        self.stats.instructions_executed += 1;
        self.stats.calls += 1;
        if target.receiver.is_null() {
            args.remove(0);
        } else {
            args[0] = self.delegate_receiver(&target);
        }
        Ok(self.invoke_in_construction(target.method, args, target.construction))
    }

    /// The target of a delegate that has one.
    fn only_target(&self, delegate: Handle) -> Option<DelegateTarget> {
        self.heap.with::<ClrDelegate, _>(delegate, |d| (d.targets.len() == 1).then(|| d.targets[0])).flatten()
    }

    /// What a delegate's target gets as `this`. A delegate over a struct's
    /// method (`Action a = point.Show`) holds the struct in a box; the method
    /// takes a pointer into it, a native one the value itself.
    pub fn delegate_receiver(&self, target: &DelegateTarget) -> Value {
        let method = self.loader.registry.method(target.method);
        if method.signature.has_this && self.loader.registry.ty(method.declaring_type).kind.is_value_like() {
            let inner = self.heap.with::<ClrBox, _>(target.receiver, |b| b.value.clone());
            match inner {
                Some(inner) if self.is_native_method(target.method) => return inner,
                Some(_) => return Value::Ref(ByRef::Boxed { object: target.receiver }),
                None => {}
            }
        }
        Value::Obj(target.receiver)
    }

    /// An empty vector for a call's arguments, out of the pool.
    pub fn argument_vec(&mut self) -> Vec<Value> {
        self.frame_vec()
    }

    fn too_deep(&self) -> ExecutionError {
        ExecutionError::exception(
            ClrExceptionKind::StackOverflow,
            format!("managed call depth exceeded {} frames", self.limits.max_frames),
        )
    }

    fn out_of_stack(&self) -> ExecutionError {
        ExecutionError::exception(ClrExceptionKind::StackOverflow, "calls between managed and native code ran out of stack")
    }

    /// Writes a value through a managed pointer.
    pub fn store_through(&mut self, r: ByRef, value: Value) -> ExecResult<()> {
        self.store_indirect(r, value)
    }

    /// Type arguments for the *next* non-IL call, taken from its call site.
    ///
    /// Consumed by `call_non_il`, so they belong to one call and cannot leak
    /// into the next one.
    pub(crate) fn stage_type_arguments(&mut self, args: Vec<TypeId>) {
        let spent = core::mem::replace(&mut self.pending_type_args, args);
        self.recycle_type_args(spent);
    }

    /// Returns a spent type-argument list to the pool.
    #[inline]
    pub(crate) fn recycle_type_args(&mut self, mut v: Vec<TypeId>) {
        if v.capacity() > 0 && self.type_args_pool.len() < 64 {
            v.clear();
            self.type_args_pool.push(v);
        }
    }

    fn call_non_il(&mut self, method: MethodId, args: &[Value]) -> ExecResult<Option<Value>> {
        let bytes = args.iter().any(|a| matches!(a, Value::Ref(ByRef::Bytes { .. })));
        let mut result = if bytes { self.run_on_bytes(method, args) } else { self.run_non_il(method, args) };
        if let Err(error) = &mut result {
            // A null receiver is the caller's fault, and a delegate is no
            // method of its own.
            let declaring = self.loader.registry.method(method).declaring_type;
            let delegate = self.loader.registry.ty(declaring).kind == TypeKind::Delegate;
            if error.is_managed_exception() && !delegate && !crate::trace::is_callers(error) {
                self.raised_inside(method, error);
            }
        }
        result
    }

    /// A native call some argument of which is a pointer to bytes of a
    /// variable: a native reads and writes a variable of its parameter's type,
    /// so it is given one, and what it leaves there goes back.
    #[cold]
    #[inline(never)]
    fn run_on_bytes(&mut self, method: MethodId, args: &[Value]) -> ExecResult<Option<Value>> {
        let info = self.loader.registry.method(method);
        let (owner, signature, assembly) = (info.declaring_type, info.signature.clone(), info.assembly);
        let ty = self.loader.registry.ty(owner);
        // Those that are about references themselves know what one is.
        if matches!(ty.name.as_str(), "Unsafe" | "MemoryMarshal" | "Span`1" | "ReadOnlySpan`1") {
            return self.run_non_il(method, args);
        }
        let this = signature.has_this as usize;
        let mut given = args.to_vec();
        let mut lent = Vec::new();
        let mark = self.native_roots.len();
        for (n, arg) in args.iter().enumerate() {
            let Value::Ref(r @ ByRef::Bytes { .. }) = arg else { continue };
            let t = match n.checked_sub(this).and_then(|p| signature.params.get(p)).map(|p| p.unwrap_modifiers()) {
                None if n < this => Some(owner),
                Some(TypeSig::ByRef(of)) => match of.unwrap_modifiers() {
                    TypeSig::MVar(k) => self.pending_type_args.get(*k as usize).copied(),
                    TypeSig::Var(_) => None,
                    of => self.loader.assembly_opt(assembly).and_then(|a| self.loader.resolve_type_sig(a, of)),
                },
                _ => None,
            };
            let Some(t) = t else { continue };
            given[n] = match self.settled(r.clone(), t) {
                ByRef::Bytes { .. } => {
                    let v = self.load_as(r.clone(), t)?;
                    let object = self.box_value(t, v.clone());
                    self.native_roots.push(Value::Obj(object));
                    lent.push((r.clone(), t, object, v));
                    Value::Ref(ByRef::Boxed { object })
                }
                whole => Value::Ref(whole),
            };
        }
        let result = self.run_non_il(method, &given);
        for (r, t, object, before) in lent {
            let after = self.heap.with::<ClrBox, _>(object, |b| b.value.clone());
            if let Some(after) = after.filter(|v| *v != before) {
                self.store_as(r, t, after)?;
            }
        }
        self.native_roots.truncate(mark);
        result
    }

    fn run_non_il(&mut self, method: MethodId, args: &[Value]) -> ExecResult<Option<Value>> {
        let info = self.loader.registry.method(method);

        match &info.kind {
            MethodKind::InternalCall | MethodKind::RuntimeProvided | MethodKind::Abstract => {
                self.stats.native_calls += 1;
                // The binding for a method never changes once found, so it is
                // looked up by name once and then by index: building both key
                // strings and searching a string-keyed table on every call
                // cost more than most of the natives themselves.
                let slot = method.index();
                let cached = match self.native_cache.get(slot).copied() {
                    Some(found) => found,
                    None => {
                        let found = self.bound_native(method);
                        self.native_cache.insert(slot, found);
                        found
                    }
                };
                {
                    if let Some(f) = cached {
                        let previous = self.current_native.replace(method);
                        let previous_args = core::mem::take(&mut self.pending_type_args);
                        let previous_args =
                            core::mem::replace(&mut self.current_native_type_args, previous_args);
                        let exact = self.open_method_args.take().filter(|(m, _)| *m == method).map(|(_, exact)| exact);
                        let previous_exact = core::mem::replace(&mut self.native_method_args, exact);
                        let mark = self.native_roots.len();
                        self.native_roots.extend(args.iter().cloned());
                        self.native_depth += 1;
                        let timed = self.profiler.is_some() && self.profile_native_start(method);
                        let started = if timed { self.host.monotonic_nanos() } else { 0 };
                        let mut result = f(self, args);
                        if timed {
                            self.profile_native_end(method, started);
                        }
                        if let Ok(Some(Value::Obj(h))) = &result {
                            self.show_result(method, args, *h);
                        }
                        self.native_method_args = previous_exact;
                        self.native_depth -= 1;
                        // A void method has nothing to push. A native that
                        // answers one anyway leaves a value on the caller's
                        // evaluation stack, which is never popped: the stack of
                        // a loop's frame grows by one per call, silently, and
                        // every root scan walks it. Found as a `ValueTask`
                        // await that made a channel stream five times slower
                        // by its end than at its start.
                        //
                        // A constructor is the exception: it is void in
                        // metadata, but a native one may build its object —
                        // `new string('x', 48)` — and `newobj` takes that as
                        // the result.
                        if matches!(result, Ok(Some(_))) {
                            let info = self.loader.registry.method(method);
                            if info.returns_void() && info.name != ".ctor" {
                                result = Ok(None);
                            }
                        }
                        self.native_roots.truncate(mark);
                        self.current_native = previous;
                        let spent = core::mem::replace(&mut self.current_native_type_args, previous_args);
                        self.recycle_type_args(spent);
                        return result;
                    }
                }
                if let Some(accessor) = self.accessor(method) {
                    return self.run_accessor(method, &accessor, args);
                }
                // Delegate `Invoke` and array accessors are provided by the
                // runtime itself rather than the native table.
                if let Some(v) = self.try_runtime_intrinsic(method, args)? {
                    return Ok(v);
                }
                if let Some(stand_in) = self.loader.stand_in(method) {
                    return self.call_stand_in(method, stand_in, args);
                }
                // An interface member the receiver's type has in C# only.
                let on = args.first().and_then(|v| v.as_handle()).and_then(|h| self.type_of(h));
                if let Some(stand_in) = on.and_then(|on| self.loader.stand_in_on(on, method)) {
                    let mut args = args.to_vec();
                    // A number's takes the number, which came here in a box.
                    if on.is_some_and(|on| self.loader.registry.ty(on).kind.is_value_like()) {
                        let inner = args[0].as_handle().and_then(|h| self.heap.with::<ClrBox, _>(h, |b| b.value.clone()));
                        args[0] = inner.unwrap_or_else(|| args[0].clone());
                    }
                    return self.invoke(stand_in, args);
                }
                Err(self.missing(method, args))
            }
            MethodKind::PInvoke { library, entry_point, .. } => {
                let key = format!("pinvoke:{library}!{entry_point}");
                // One that a host answers itself, else whoever answers them all.
                if let Some(f) = self.natives.get(key.as_str()).or_else(|| self.natives.get("pinvoke:*")).copied() {
                    self.stats.native_calls += 1;
                    let previous = self.current_native.replace(method);
                    let timed = self.profiler.is_some() && self.profile_native_start(method);
                    let started = if timed { self.host.monotonic_nanos() } else { 0 };
                    let mark = self.native_roots.len();
                    self.native_roots.extend(args.iter().cloned());
                    let result = f(self, args);
                    self.native_roots.truncate(mark);
                    if timed {
                        self.profile_native_end(method, started);
                    }
                    self.current_native = previous;
                    return result;
                }
                Err(ExecutionError::exception(
                    ClrExceptionKind::EntryPointNotFound,
                    format!("Unable to find an entry point named '{entry_point}' in DLL '{library}'."),
                ))
            }
            MethodKind::Il(_) => unreachable!("checked by the caller"),
        }
    }

    /// Runs the C# written for a framework member. See [`Loader::stand_in`].
    fn call_stand_in(&mut self, method: MethodId, stand_in: MethodId, args: &[Value]) -> ExecResult<Option<Value>> {
        let info = self.loader.registry.method(method);
        let (has_this, declaring) = (info.signature.has_this, info.declaring_type);
        let value = has_this && self.loader.registry.ty(declaring).kind.is_value_like();
        let constructs = (value || declaring == self.loader.core().string) && info.name == ".ctor";
        let mut of = core::mem::take(&mut self.pending_type_args);
        let own = self
            .open_method_args
            .take()
            .filter(|(m, _)| *m == method)
            .map(|(_, exact)| exact)
            .or_else(|| self.loader.native_arguments.get(&method).cloned())
            .unwrap_or_else(|| self.loader.registry.method(method).generic_args.clone());
        let wanted = self.loader.registry.method(stand_in).signature.generic_param_count as usize;
        if wanted > 0 {
            let class = wanted.saturating_sub(own.len());
            if of.len() != class {
                of.clear();
                let told = args.first().and_then(|v| v.as_handle()).filter(|h| has_this && !h.is_null()).and_then(|h| self.exact_type_of(h));
                of.extend_from_slice(&self.loader.registry.ty(told.unwrap_or(declaring)).generic_args);
                of.resize(class, self.loader.core().object);
            }
            of.extend_from_slice(&own);
        }
        let target = if wanted == 0 { stand_in } else { self.loader.instantiate_method(stand_in, &of) };
        self.recycle_type_args(of);

        let mut given = self.frame_vec();
        given.extend_from_slice(if constructs { &args[1..] } else { args });
        if value && !constructs {
            // The receiver comes by reference; most of these want the value.
            let by_ref = matches!(self.loader.registry.method(stand_in).signature.params.first(), Some(rustclr_metadata::TypeSig::ByRef(_)));
            if let (false, Some(Value::Ref(r))) = (by_ref, given.first().cloned()) {
                given[0] = self.load_indirect(r)?;
            }
        }
        // Where a constructor's answer goes is in none of its arguments, and may
        // be a cell nothing else holds: a collection meanwhile must find it.
        let mark = self.native_roots.len();
        self.native_roots.extend(args.first().filter(|_| constructs).cloned());
        let made = self.invoke(target, given);
        self.native_roots.truncate(mark);
        let made = made?;
        if let (true, Some(value), Some(Value::Ref(r))) = (constructs, &made, args.first()) {
            self.store_through(r.clone(), value.clone())?;
            return Ok(None);
        }
        Ok(made)
    }

    /// Handles members the runtime implements structurally.
    fn try_runtime_intrinsic(
        &mut self,
        method: MethodId,
        args: &[Value],
    ) -> ExecResult<Option<Option<Value>>> {
        let info = self.loader.registry.method(method);
        let is_delegate = matches!(self.loader.registry.ty(info.declaring_type).kind, TypeKind::Delegate);

        if is_delegate && info.name == "Invoke" {
            let Some(Value::Obj(h)) = args.first() else {
                return Err(ExecutionError::null_reference());
            };
            if let Some(target) = self.only_target(*h) {
                let mut call_args = self.frame_vec();
                if !target.receiver.is_null() {
                    call_args.push(self.delegate_receiver(&target));
                }
                call_args.extend_from_slice(&args[1..]);
                return Ok(Some(self.invoke_in_construction(target.method, call_args, target.construction)?));
            }
            let targets = self
                .heap
                .with::<ClrDelegate, _>(*h, |d| d.targets.clone())
                .ok_or_else(ExecutionError::null_reference)?;

            // The invocation list is a snapshot: a handler may unsubscribe the
            // ones after it, leaving this delegate — and their receivers —
            // reachable only from here. Root the delegate and the arguments
            // until the last target returns, or a collection during an early
            // handler frees a later one's receiver (Rustzor: a page leaving on
            // `LocationChanged` had its own handler run on a reused handle).
            let mark = self.native_roots.len();
            self.native_roots.extend(args.iter().cloned());
            self.native_roots.extend(targets.iter().filter(|t| !t.receiver.is_null()).map(|t| Value::Obj(t.receiver)));
            let mut result = Ok(None);
            for target in targets {
                let mut call_args = Vec::with_capacity(args.len());
                if !target.receiver.is_null() {
                    call_args.push(self.delegate_receiver(&target));
                }
                call_args.extend_from_slice(&args[1..]);
                // A multicast delegate returns the last invocation's result.
                result = self.invoke_in_construction(target.method, call_args, target.construction);
                if result.is_err() {
                    break;
                }
            }
            self.native_roots.truncate(mark);
            return Ok(Some(result?));
        }

        Ok(None)
    }

    /// Runs the static constructor of a type if it has not run yet.
    /// The same, on the way into a call whose arguments are in no frame yet.
    /// A static constructor is managed code: it allocates, and may collect.
    pub fn ensure_cctor_holding(&mut self, type_id: TypeId, args: &[Value]) -> ExecResult<()> {
        if type_id.is_valid() && self.loader.registry.ty(type_id).cctor_state != CctorState::NotRun {
            return self.ensure_cctor(type_id);
        }
        let mark = self.native_roots.len();
        self.native_roots.extend(args.iter().cloned());
        let outcome = self.ensure_cctor(type_id);
        self.native_roots.truncate(mark);
        outcome
    }

    pub fn ensure_cctor(&mut self, type_id: TypeId) -> ExecResult<()> {
        if !type_id.is_valid() {
            return Ok(());
        }
        let ty = self.loader.registry.ty(type_id);
        // An open generic definition is never initialised by itself: each
        // construction has its own statics and runs the constructor for
        // them, which `do_call` arranges from the call site.
        if ty.generic_param_count > 0 && ty.generic_args.is_empty() {
            return Ok(());
        }
        if matches!(ty.cctor_state, CctorState::Done | CctorState::Running) {
            return Ok(());
        }
        let (cctor, assembly) = (ty.cctor, ty.assembly);
        if let Some(&(_, module)) = self.loader.module_initialisers.iter().find(|m| m.0 == assembly && m.1 != type_id) {
            self.ensure_cctor(module)?;
        }
        let Some(cctor) = cctor else {
            self.loader.registry.ty_mut(type_id).cctor_state = CctorState::Done;
            return Ok(());
        };

        use crate::process::Turn;
        let lock = crate::process::lock_of(type_id);
        loop {
            let state = match self.process.construct(type_id) {
                Turn::Run => break,
                Turn::Ready => CctorState::Done,
                Turn::AsItIs => CctorState::Running,
                Turn::Wait => {
                    // Whoever runs it holds this until it has.
                    self.monitor_enter(lock);
                    self.monitor_exit(lock);
                    self.process.waited();
                    continue;
                }
                Turn::Failed(with) => {
                    self.loader.registry.ty_mut(type_id).cctor_state = CctorState::Failed;
                    return Err(match with.is_null() {
                        true => self.failed_initialiser(type_id),
                        false => self.exception_from_handle(with),
                    });
                }
            };
            self.loader.registry.ty_mut(type_id).cctor_state = state;
            return Ok(());
        }

        self.monitor_enter(lock);
        self.loader.registry.ty_mut(type_id).cctor_state = CctorState::Running;
        self.constructing.push(type_id);
        // A generic type's static constructor runs once per construction
        // and has no receiver, so the frame is told which construction it
        // is initialising -- otherwise `static int N = typeof(T).Name.Length`
        // has nothing to read `T` from.
        let construction = (!self.loader.registry.ty(type_id).generic_args.is_empty()).then_some(type_id);
        let outcome = self.invoke_in_construction(cctor, Vec::new(), construction).map(|_| ());
        self.constructing.retain(|t| *t != type_id);
        let (state, failed, outcome) = match outcome {
            Ok(()) => (CctorState::Done, None, Ok(())),
            Err(mut error) => {
                let inner = self.materialise_exception(&mut error);
                if !inner.is_null() {
                    error = self.failed_initialiser(type_id);
                    let outer = self.materialise_exception(&mut error);
                    self.heap.with_mut::<ClrException, _>(outer, |e| e.inner = inner);
                }
                let with = match &error {
                    ExecutionError::Exception { object, .. } => *object,
                    _ => Handle::NULL,
                };
                (CctorState::Failed, Some(with), Err(error))
            }
        };
        self.process.constructed(type_id, failed);
        self.loader.registry.ty_mut(type_id).cctor_state = state;
        self.monitor_exit(lock);
        outcome
    }

    #[cold]
    fn missing(&mut self, method: MethodId, args: &[Value]) -> ExecutionError {
        self.missing_trace = self.stack_trace();
        let m = self.loader.registry.method(method);
        let mut name = m.qualified_name.clone();
        let interface = self.loader.registry.ty(m.declaring_type).kind == crate::types::TypeKind::Interface;
        if let Some(of) = args.first().filter(|_| interface || m.is_abstract()).and_then(|v| v.as_handle()).and_then(|h| self.type_of(h)) {
            name = format!("{name} on {}", self.loader.registry.ty(of).full_name());
        }
        ExecutionError::MissingImplementation(name)
    }

    fn failed_initialiser(&self, type_id: TypeId) -> ExecutionError {
        ExecutionError::exception(
            ClrExceptionKind::Managed("System.TypeInitializationException".into()),
            format!("The type initializer for '{}' threw an exception.", self.loader.registry.ty(type_id).full_name()),
        )
    }

    // -- the loop ------------------------------------------------------------

    /// Takes a sample if a sampling period has passed.
    ///
    /// Cold and never inlined, for the reason the debug hook is: without it,
    /// the branch and its registers get hoisted into the loop that runs every
    /// instruction and cost something even when it does nothing.
    #[cold]
    #[inline(never)]
    fn profile_poll(&mut self) {
        let Some(profiler) = self.profiler.as_mut() else { return };
        if !profiler.tick() {
            return;
        }
        let now = self.host.monotonic_nanos();
        // The stack is copied out because `sample` needs `&mut` on the
        // profiler while it reads the frames. It happens once per interval,
        // not once per instruction.
        let stack: Vec<crate::MethodId> = self.frames.iter().map(|f| f.method).collect();
        if let Some(profiler) = self.profiler.as_mut() {
            profiler.sample(now, &stack);
        }
    }

    /// Runs `method` as a trivial accessor when its body is one, else `None`.
    fn try_trivial(&mut self, method: MethodId, code: &CompiledMethod, assembly: crate::AssemblyId, args: &[Value]) -> Option<Option<Value>> {
        let slot = method.index();
        let kind = match self.trivial_cache.get(slot).copied() {
            Some(k) => k,
            None => {
                let k = self.classify_trivial(code, assembly);
                self.trivial_cache.insert(slot, k);
                k
            }
        };
        match kind {
            Trivial::No => None,
            Trivial::Get(field) => {
                let this = args.first()?;
                if matches!(this, Value::Null) || this.as_handle().is_some_and(|h| h.is_null()) {
                    return None;
                }
                self.load_field_id(this, field).ok().map(Some)
            }
            Trivial::Set(field) => {
                let (this, value) = (args.first()?, args.get(1)?);
                if matches!(this, Value::Null) || this.as_handle().is_some_and(|h| h.is_null()) {
                    return None;
                }
                self.store_field_id(this, field, value.clone()).ok().map(|_| None)
            }
        }
    }

    fn classify_trivial(&self, code: &CompiledMethod, assembly: crate::AssemblyId) -> Trivial {
        use crate::opcode::Op;
        let ins = &code.instructions;
        if !code.exception_clauses.is_empty() {
            return Trivial::No;
        }
        let field_of = |i: &crate::opcode::Instruction| {
            let token = i.operand.as_token()?;
            let field = self.loader.resolve_field_token(self.loader.assembly(assembly), token)?;
            if self.loader.registry.field(field).is_static { None } else { Some(field) }
        };
        let ops: Vec<Op> = ins.iter().map(|i| i.op).collect();
        match ops.as_slice() {
            [Op::Ldarg0, Op::Ldfld, Op::Ret] if code.arg_count == 1 => {
                field_of(&ins[1]).map(Trivial::Get).unwrap_or(Trivial::No)
            }
            [Op::Ldarg0, Op::Ldarg1, Op::Stfld, Op::Ret] if code.arg_count == 2 => {
                field_of(&ins[2]).map(Trivial::Set).unwrap_or(Trivial::No)
            }
            _ => Trivial::No,
        }
    }

    /// Before a native call while profiling: counts it and says whether to
    /// time it (natives that keep finishing quickly stop being timed: two
    /// clock reads around every `Math.Max` cost more than the call).
    #[cold]
    #[inline(never)]
    fn profile_native_start(&mut self, native: crate::MethodId) -> bool {
        match self.profiler.as_mut() {
            Some(profiler) => {
                profiler.entered(native);
                profiler.times_native(native)
            }
            None => false,
        }
    }

    /// After a timed native call: a long one is charged to the native itself
    /// (see `Profiler::native_call`).
    #[cold]
    #[inline(never)]
    fn profile_native_end(&mut self, native: crate::MethodId, started: u64) {
        let now = self.host.monotonic_nanos();
        let frames = &self.frames;
        if let Some(profiler) = self.profiler.as_mut() {
            profiler.native_call(native, started, now, || frames.iter().map(|f| f.method).collect());
        }
    }

    /// Decides whether to stop here, and stops if so.
    ///
    /// `cold` and never inlined: this is called from the instruction loop and
    /// answers "no" on every instruction of every program that is not being
    /// debugged. Letting it be inlined puts its registers and its code in the
    /// hot path for the benefit of a branch that is essentially never taken.
    ///
    /// Only called with a debugger attached. Everything expensive — describing
    /// frames, naming methods — happens after the decision, never before it.
    #[cold]
    #[inline(never)]
    fn debug_poll(&mut self, il_offset: u32) {
        if let Some(debugger) = self.debugger.as_mut() {
            debugger.refresh_breakpoints(&mut self.breakpoints);
        }
        let depth = self.frames.len();
        let method = self.frame_ref().method;

        let reason = if !self.announced_entry {
            self.announced_entry = true;
            crate::debug::StopReason::Entry
        } else if self.breakpoints.contains(method, il_offset) {
            crate::debug::StopReason::Breakpoint
        } else if self.stepping.is_some_and(|s| s.satisfied_at(depth)) {
            crate::debug::StopReason::Step
        } else if self.debugger.as_mut().is_some_and(|d| d.pause_requested()) {
            crate::debug::StopReason::Pause
        } else {
            return;
        };

        self.debug_stop(reason, il_offset, depth);
    }

    /// Whether a debugger is attached. With `stop`, it is stopped for as soon
    /// as the method running now has returned: `Debugger.Break()`.
    pub fn debugged(&mut self, stop: bool) -> bool {
        if stop && self.debugger.is_some() {
            self.stepping = Some(crate::debug::Stepping::Out(self.frames.len()));
        }
        self.debugger.is_some()
    }

    /// Describes the stopped program, asks the debugger, and records what it
    /// said to do next.
    fn debug_stop(&mut self, reason: crate::debug::StopReason, il_offset: u32, depth: usize) {
        // The debugger is moved out for the call. It needs the frames and the
        // breakpoints at the same time, and they are different fields of the
        // same struct — taking the debugger out is what lets the borrow
        // checker see that, rather than a lock or a copy.
        let Some(mut debugger) = self.debugger.take() else { return };

        // `Call` comes back here: the debugger asked for a method to run while
        // the program stays stopped (a getter, a `ToString`), and is asked
        // again, at the same place, once it has the answer.
        let kept = self.native_roots.len();
        let command = loop {
        let frames: Vec<crate::debug::DebugFrame<'_>> = self
            .frames
            .iter()
            .enumerate()
            .rev()
            .map(|(index, frame)| {
                // The innermost frame is stopped *before* `il_offset`; every
                // caller is stopped at the call it is in the middle of, whose
                // offset is the instruction its pc last passed.
                let offset = if index + 1 == depth {
                    il_offset
                } else {
                    frame
                        .code
                        .instructions
                        .get(frame.pc.saturating_sub(1))
                        .map(|i| i.offset)
                        .unwrap_or(0)
                };
                crate::debug::DebugFrame {
                    method: frame.method,
                    method_name: &self.loader.registry.method(frame.method).qualified_name,
                    il_offset: offset,
                    arguments: &frame.args,
                    locals: &frame.locals,
                    stack: &frame.stack,
                }
            })
            .collect();

        let mut control = crate::debug::DebugControl {
            breakpoints: &mut self.breakpoints,
            inspect: crate::debug::Inspector { heap: &self.heap, registry: &self.loader.registry, statics: Some(&self.loader) },
        };
        let command = debugger.stopped(reason, &frames, &mut control);
        drop(frames);
        if command != crate::debug::DebugCommand::Call {
            break command;
        }
        if let Some(call) = debugger.take_call() {
            // Only the debugger holds what it passes and what comes back, and
            // the next call may collect: both stay alive until it moves on.
            self.native_roots.extend(call.args.iter().cloned());
            let result = self.run_debug_call(call);
            if let Ok(Some(value)) = &result {
                self.native_roots.push(value.clone());
            }
            debugger.call_finished(result);
        }
        };
        self.native_roots.truncate(kept);

        self.stepping = match command {
            crate::debug::DebugCommand::Run => None,
            crate::debug::DebugCommand::StepInto => Some(crate::debug::Stepping::Into),
            crate::debug::DebugCommand::StepOver => Some(crate::debug::Stepping::Over(depth)),
            crate::debug::DebugCommand::StepOut => Some(crate::debug::Stepping::Out(depth)),
            crate::debug::DebugCommand::Detach | crate::debug::DebugCommand::Call => None,
        };
        // Detaching drops the debugger rather than leaving it attached and
        // ignored, so the per-instruction branch goes back to costing nothing.
        if command != crate::debug::DebugCommand::Detach {
            self.debugger = Some(debugger);
        }
        // A call the debugger ran re-read `attention` without a debugger.
        self.refresh_attention();
    }

    /// Runs a method for a stopped debugger, nested on this thread.
    ///
    /// The debugger is out of `self` while this runs, so a breakpoint inside
    /// the getter does not stop it and a step in progress is not disturbed.
    /// Bounded by [`crate::debug::CALL_INSTRUCTION_BUDGET`]: a getter that
    /// never returns must not take the debugger down with it.
    fn run_debug_call(&mut self, call: crate::debug::DebugCall) -> Result<Option<Value>, String> {
        let limit = self.limits.max_instructions;
        let budget = self.stats.instructions_executed.saturating_add(crate::debug::CALL_INSTRUCTION_BUDGET);
        self.limits.max_instructions = Some(limit.map_or(budget, |l| l.min(budget)));
        let stepping = self.stepping.take();
        let depth = self.frames.len();
        let result = self.invoke(call.method, call.args);
        // An exception unwinds only the frames the call pushed; anything left
        // above them belongs to it too.
        self.frames.truncate(depth);
        self.stepping = stepping;
        self.limits.max_instructions = limit;
        match result {
            Ok(v) => Ok(v),
            Err(ExecutionError::InstructionBudgetExceeded(_)) => {
                Err(String::from("the call ran too long and was abandoned"))
            }
            Err(e) => Err(self.describe_debug_error(&e)),
        }
    }

    fn describe_debug_error(&self, error: &ExecutionError) -> String {
        if let ExecutionError::Exception { kind, message, object } = error {
            let mut message = message.clone();
            let name = if object.is_null() {
                String::new()
            } else {
                let inspect = crate::debug::Inspector { heap: &self.heap, registry: &self.loader.registry, statics: Some(&self.loader) };
                let exception = Value::Obj(*object);
                // a managed `throw` keeps its message in the object
                if message.is_empty() {
                    for field in ["_message", "Message", "message"] {
                        if let Some(Value::Obj(h)) = inspect.member(&exception, field) {
                            if let Some(text) = self.string_value(h) {
                                message = text;
                                break;
                            }
                        }
                    }
                }
                inspect.describe(&exception).type_name
            };
            let name = if name.is_empty() { String::from(kind.type_name()) } else { name };
            return if message.is_empty() { name } else { alloc::format!("{name}: {message}") };
        }
        alloc::format!("{error}")
    }

    /// Attaches a debugger. The program stops before its first instruction.
    /// Lets the device service look at the running program.
    ///
    /// Cold and never inlined, for the reason the debug and profile hooks are:
    /// without it the branch and its registers get hoisted into the loop that
    /// runs every instruction and cost something even when nothing is
    /// attached.
    ///
    /// The service is **taken out and put back** rather than borrowed, because
    /// it needs `&mut Interpreter` — the canvas, the board, the statistics —
    /// and it cannot borrow the interpreter while living inside it. Taking it
    /// also means a service that somehow re-entered here would find nothing to
    /// call rather than recursing.
    #[cold]
    #[inline(never)]
    fn device_poll(&mut self) {
        let Some(mut service) = self.device.take() else { return };
        service.poll(self);
        self.device = Some(service);
    }

    pub fn attach_debugger(&mut self, debugger: crate::debug::BoxedDebugger) {
        self.debugger = Some(debugger);
        self.announced_entry = false;
        self.stepping = None;
    }

    /// Re-reads whether anything needs per-instruction checks (see `attention`).
    #[inline]
    pub(crate) fn refresh_attention(&mut self) {
        self.attention = self.debugger.is_some()
            || self.profiler.is_some()
            || self.device.is_some()
            || self.limits.max_instructions.is_some();
    }

    fn run_until(&mut self, base_depth: usize) -> ExecResult<Option<Value>> {
        let mut result = None;
        self.refresh_attention();
        let mut tick: u32 = 0;

        while self.frames.len() > base_depth {
            // Between instructions, where every live value is rooted and no
            // frame is mid-update -- the same property that makes this a safe
            // point for collection makes it the only safe place to abandon a
            // program from outside it.
            let poll_cancel = if self.attention {
                if let Some(budget) = self.limits.max_instructions {
                    if self.stats.instructions_executed >= budget {
                        return Err(ExecutionError::InstructionBudgetExceeded(budget));
                    }
                }
                true
            } else {
                tick = tick.wrapping_add(1);
                tick % CANCEL_POLL == 0
            };
            if poll_cancel {
                if let Some(cancel) = self.cancel.as_ref() {
                    if cancel.load(core::sync::atomic::Ordering::Relaxed) {
                        return Err(ExecutionError::Cancelled);
                    }
                }
            }

            match self.step() {
                Ok(StepOutcome::Continue) => {}
                Ok(StepOutcome::Returned(v)) => {
                    if self.frames.len() == base_depth {
                        result = v;
                    }
                }
                Err(e) if e.is_managed_exception() => {
                    // An exception escaping a runtime-async frame becomes its
                    // faulted task, which is a *return*: when that frame was
                    // this invocation's own, the task is the result.
                    if let Some(v) = self.dispatch_exception(e, base_depth)? {
                        if self.frames.len() == base_depth {
                            result = Some(v);
                        }
                    }
                }
                Err(ExecutionError::Suspend { waiter, wants_result }) => {
                    if let Some(v) = self.suspend_top(waiter, wants_result)? {
                        if self.frames.len() == base_depth {
                            result = Some(v);
                        }
                    }
                }
                Err(e) => return Err(e),
            }

            if self.exit_requested.is_some() {
                self.frames.truncate(base_depth);
                break;
            }
        }

        Ok(result)
    }

    fn step(&mut self) -> ExecResult<StepOutcome> {
        let top = self.frames.len() - 1;
        let pc = self.frames[top].pc;
        // Borrow the instruction in place: cloning the `Arc` here was an
        // atomic increment and decrement on every instruction, and cloning the
        // instruction a copy plus the operand's drop glue.
        let code: *const CompiledMethod = self.frames[top].code.0;
        // SAFETY: every `CompiledMethod` a frame runs comes from `compile`,
        // which keeps it in `code_cache` for as long as the interpreter lives
        // (entries are never removed or replaced), so the instruction outlives
        // this step even when `execute` pops the frame (`ret`, an exception)
        // or grows `frames`. Nothing mutates a compiled method after `compile`.
        debug_assert!(self.code_cache.get(self.frames[top].method.index()).is_some_and(|c| Arc::as_ptr(c) == code));
        let Some(instruction) = (unsafe { &*code }).instructions.get(pc) else {
            // Falling off the end without `ret` is invalid IL; return void
            // rather than spinning.
            return self.do_return(None);
        };

        // Debugger, profiler and device hooks: one predictable branch when none
        // is attached.
        let mut fuse = self.fused_enabled;
        if self.attention {
            if self.loop_waits {
                if let Some(outcome) = self.replace_frame() {
                    return outcome;
                }
            }
            fuse = self.watch_step(top, instruction, fuse);
        }

        if fuse {
            // SAFETY: as for `instruction` above
            let code = unsafe { &*code };
            let f = code.fused[pc];
            if f != fused::Fused::None && self.run_fused(f, pc, code)? {
                return Ok(StepOutcome::Continue);
            }
        }

        self.stats.instructions_executed += 1;
        self.frames[top].pc = pc + 1;
        self.execute(instruction)
    }

    /// The per-instruction hooks, run only while `attention` is set. Returns
    /// whether fused runs may still be used for this instruction.
    #[cold]
    #[inline(never)]
    fn watch_step(&mut self, top: usize, instruction: &crate::opcode::Instruction, mut fuse: bool) -> bool {
        // The debug hook, before the instruction rather than after: a
        // breakpoint means "stop *at* this", and a debugger that saw it having
        // already run could not step into the call it makes.
        if self.debugger.is_some() {
            // a debugger stops on every instruction: no runs
            fuse = false;
            self.debug_poll(instruction.offset);
        }
        // The profiler's own check is a decrement and a compare; the clock is
        // only read when that says an interval has passed.
        if self.profiler.is_some() {
            self.profile_poll();
            let frame = self.frames[top].id;
            if let Some(ops) = self.profiler.as_mut().and_then(|p| p.ops.as_mut()) {
                // counting IL opcodes: each one dispatched by itself
                fuse = false;
                ops.count(frame, instruction.op);
            }
        }
        // The device service is polled on the same principle.
        if self.device.is_some() {
            self.device_poll();
        }
        fuse
    }

    // -- frame accessors -----------------------------------------------------

    #[inline]
    fn frame(&mut self) -> &mut Frame {
        self.frames.last_mut().expect("a frame is active")
    }

    #[inline]
    fn frame_ref(&self) -> &Frame {
        self.frames.last().expect("a frame is active")
    }

    #[inline]
    fn push(&mut self, v: Value) {
        self.frame().stack.push(v);
    }

    #[inline]
    fn pop(&mut self) -> ExecResult<Value> {
        match self.frame().stack.pop() {
            Some(v) => Ok(v),
            None => Err(self.empty_stack()),
        }
    }

    /// The error of a pop from an empty stack, out of line: the method's name
    /// was looked up on every pop when it sat in the happy path.
    #[cold]
    #[inline(never)]
    fn empty_stack(&self) -> ExecutionError {
        let method = self.frame_ref().method;
        ExecutionError::StackImbalance {
            at: self.loader.registry.method(method).qualified_name.clone(),
            detail: "pop from an empty evaluation stack".into(),
        }
    }

    #[inline]
    fn pop2(&mut self) -> ExecResult<(Value, Value)> {
        let stack = &mut self.frame().stack;
        if stack.len() >= 2 {
            let b = stack.pop().expect("two values");
            let a = stack.pop().expect("two values");
            return Ok((a, b));
        }
        Err(self.empty_stack())
    }

    /// The two top values as integers, when both are `int32` (the common
    /// case of arithmetic and comparisons), without popping them.
    #[inline]
    fn top_two_i32(&mut self) -> Option<(i32, i32)> {
        let stack = &self.frame_ref().stack;
        match stack.len().checked_sub(2).map(|n| (&stack[n], &stack[n + 1])) {
            Some((Value::I32(a), Value::I32(b))) => Some((*a, *b)),
            _ => None,
        }
    }

    fn branch_to(&mut self, offset: u32) -> ExecResult<()> {
        let index = self.frame_ref().code.index_for(offset)?;
        // `pc` already names the next instruction, so a target before it is a
        // loop back-edge.
        let backward = index < self.frame_ref().pc;
        self.frame().pc = index;
        if backward {
            self.back_edge();
        }
        Ok(())
    }

    /// The safe point at a loop back-edge: park if another thread is
    /// collecting. One relaxed load when nobody is.
    ///
    /// `ret`, `newobj` and `newarr` poll too, but a loop needs none of them —
    /// `while (Volatile.Read(ref flag) == 0) { }` is arithmetic and a native
    /// call — and a thread spinning like that while another waited for it to
    /// park stopped both for good. Roslyn's concurrent build did exactly that.
    #[inline]
    pub(crate) fn back_edge(&mut self) {
        self.mutators.poll(|| self.roots());
        let frame = self.frame();
        frame.turns_left = frame.turns_left.wrapping_sub(1);
        if frame.turns_left == 0 {
            self.hot_loop();
        }
    }

    /// The top frame has gone round its loop often. Has [`Self::step`] ask the
    /// native tier about it, before it runs the next instruction.
    #[cold]
    #[inline(never)]
    fn hot_loop(&mut self) {
        let turns = self.loop_threshold;
        let frame = self.frame();
        frame.turns_left = turns;
        // What is attached wants to see every instruction. And a loop inside a
        // handler has an exception, or somewhere to go on to, that only the
        // interpreter knows of.
        let plain = frame.is_a_call() && frame.stack.is_empty() && frame.unwinds.is_empty() && frame.handling.is_empty();
        if plain && turns != 0 && self.native_tier.is_some() && !self.attention {
            self.attention = true;
            self.loop_waits = true;
        }
    }

    /// Offers the top frame to the native tier ([`NativeTier::enter_loop`]).
    #[cold]
    #[inline(never)]
    fn replace_frame(&mut self) -> Option<ExecResult<StepOutcome>> {
        self.loop_waits = false;
        self.refresh_attention();
        let tier: *const dyn NativeTier = self.native_tier.as_deref()?;
        let at = self.frames.len() - 1;
        let locals = self.frames[at].locals.len();
        // SAFETY: as in `enter`.
        let outcome = unsafe { (*tier).enter_loop(self) };
        debug_assert_eq!(self.frames.len(), at + 1, "a frame that is not back where it was");
        let frame = &mut self.frames[at];
        frame.hosted = false;
        let Some(outcome) = outcome else {
            frame.locals.truncate(locals);
            return None;
        };
        self.stats.native_tier_calls += 1;
        Some(match outcome {
            Ok(value) => self.do_return(value),
            // Its handlers have had their chance.
            Err(e) => {
                frame.passed_through = true;
                Err(e)
            }
        })
    }

    // -- returning -----------------------------------------------------------

    /// A vector for a frame's arguments, locals or evaluation stack, reused
    /// from a returned frame when one is spare: a call used to cost three
    /// allocations before its first instruction ran.
    #[inline]
    pub(crate) fn frame_vec(&mut self) -> Vec<Value> {
        self.vec_pool.pop().unwrap_or_else(|| Vec::with_capacity(8))
    }

    #[inline]
    pub fn recycle(&mut self, mut v: Vec<Value>) {
        if self.vec_pool.len() < 256 && v.capacity() <= 256 {
            v.clear();
            self.vec_pool.push(v);
        }
    }

    fn do_return(&mut self, value: Option<Value>) -> ExecResult<StepOutcome> {
        let finished = self.frames.pop();
        let below_floor = self.frames.len() <= self.frame_floor;
        // A runtime-async method's caller gets a task, not the IL's result.
        let value = match &finished {
            Some(f) if f.code.runtime_async && !f.is_filter => {
                let (method, task) = (f.method, f.async_task);
                Some(self.finish_async(method, task, value)?)
            }
            _ => value,
        };
        // A `.ctor` returns void, but `newobj` must leave the new instance on
        // the caller's stack.
        let value = value.or_else(|| match &finished {
            Some(frame) => match (frame.pending_newobj, frame.pending_newobj_is_cell) {
                // A value type was constructed into a temporary cell; hand the
                // caller the constructed value, not the cell.
                (Some(cell), true) => {
                    let v = self
                        .heap
                        .with_mut::<ClrObject, _>(cell, |o| o.fields.first_mut().map(|f| core::mem::replace(f, Value::Null)))
                        .flatten();
                    // Nothing can hold the cell now — C# cannot let `this`
                    // escape a struct constructor — so it serves the next one.
                    if self.struct_cells.len() < 64 {
                        self.struct_cells.push(cell);
                    }
                    v
                }
                (Some(handle), false) => Some(Value::Obj(handle)),
                _ => None,
            },
            None => None,
        });
        if let Some(frame) = finished {
            self.recycle(frame.args);
            self.recycle(frame.locals);
            self.recycle(frame.stack);
        }
        // Returning to or below the floor hands the value back to whoever
        // started this invocation — the top-level runner, or a native method
        // that called into managed code.
        if below_floor {
            return Ok(StepOutcome::Returned(value));
        }
        match (self.frames.last_mut(), value) {
            (Some(caller), Some(v)) => {
                caller.stack.push(v);
                Ok(StepOutcome::Continue)
            }
            (Some(_), None) => Ok(StepOutcome::Continue),
            (None, v) => Ok(StepOutcome::Returned(v)),
        }
    }
}

// Instruction dispatch and exception handling live in submodules purely to
// keep this file navigable; they extend `Interpreter` in place.
mod accessor;
mod arith;
mod eh;
pub mod runtime_async;
mod exec;
mod fused;
pub mod nativeform;
mod rawimage;
pub use rawimage::NativeImage;

/// A service polled from the interpreter's instruction loop.
///
/// Given the whole [`Interpreter`] because everything it is asked about lives
/// there: the framebuffer for a screenshot, the statistics for a performance
/// reading, the board for the UART it answers on and the flash it stores
/// applications in.
///
/// It runs *between* instructions, where every live value is rooted and no
/// frame is mid-update — the same property that makes that point safe for a
/// collection. It must not block: on these chips this is the same thread the
/// program runs on, so time spent here is time the program is not running.
pub trait DevicePoll: Send {
    fn poll(&mut self, interp: &mut Interpreter);

    /// The service as its own type again.
    ///
    /// A firmware hands its service to the interpreter for the duration of one
    /// program and wants it back afterwards -- the log, the uptime and the
    /// application list belong to the *board*, and starting the next program
    /// must not look like a reboot to whoever is watching. The same
    /// `as_any`-shaped escape hatch [`rustclr_gc::GcObject`] uses, for the
    /// same reason: this trait is deliberately narrow, and downcasting is
    /// cheaper than widening it with methods only one implementor wants.
    fn into_any(self: alloc::boxed::Box<Self>) -> alloc::boxed::Box<dyn core::any::Any>;
}

/// `RUSTCLR_TRACE_THROW=1`: print every managed `throw` with the stack at that
/// point (first chance, before any catch) -- for finding where a library
/// throws when the exception reaches the program without a stack.
#[cfg(feature = "std")]
pub(crate) fn trace_throw_from_environment() -> bool {
    static FLAG: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *FLAG.get_or_init(|| matches!(std::env::var("RUSTCLR_TRACE_THROW").as_deref(), Ok("1") | Ok("on")))
}

/// Intrinsics are on unless `RUSTCLR_INTRINSICS=0`.
fn site_check_from_environment() -> bool {
    #[cfg(feature = "std")]
    {
        matches!(std::env::var("RUSTCLR_SITECHECK").as_deref(), Ok("1") | Ok("on"))
    }
    #[cfg(not(feature = "std"))]
    {
        false
    }
}

/// A call site resolved once: what `do_call` would work out from its token
/// every time, for tokens that cannot mean anything else on a second call.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct CallSite {
    pub(crate) declared: MethodId,
    pub(crate) construction: Option<TypeId>,
}

fn fuse_from_environment() -> bool {
    #[cfg(feature = "std")]
    {
        !matches!(std::env::var("RUSTCLR_FUSE").as_deref(), Ok("0") | Ok("off"))
    }
    #[cfg(not(feature = "std"))]
    {
        true
    }
}

fn intrinsics_from_environment() -> bool {
    #[cfg(feature = "std")]
    {
        !matches!(std::env::var("RUSTCLR_INTRINSICS").as_deref(), Ok("0") | Ok("off"))
    }
    #[cfg(not(feature = "std"))]
    {
        true
    }
}

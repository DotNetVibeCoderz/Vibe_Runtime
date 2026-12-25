//! Functions of a managed program that native code calls.
//!
//! Native code wants an address with code at it, one for every delegate or
//! method it is given. There are [`COUNT`] of them, all the same few
//! instructions: they note which one was called and go on to a common part
//! that keeps the registers the arguments are in and calls [`answer`]. So
//! nothing has to be generated at run time, on systems that would not allow
//! it either.

use alloc::boxed::Box;
use alloc::collections::BTreeMap;
use alloc::sync::Arc;
use alloc::vec;
use alloc::vec::Vec;

use crate::abi::{Abi, Place, Places, Shape, HERE};
use crate::call::{boxed, piece, set_piece};
use crate::marshal::{self, Plan};
use rustclr_core::{ClrExceptionKind, ExecResult, ExecutionError, Interpreter, MethodId, Value};
use rustclr_gc::Handle;
use rustclr_thread::sync::Mutex;

/// How many functions native code can have at a time.
pub const COUNT: usize = 2048;

/// What was in the registers, and what is to be in them afterwards.
#[repr(C)]
pub struct Regs {
    ints: [u64; 8],
    floats: [u64; 8],
    stack: *const u64,
    /// An address in the function that was called.
    called: u64,
    int_results: [u64; 2],
    float_results: [u64; 4],
    /// Where a large struct is to be returned, on AArch64.
    result_at: u64,
}

/// What answers a function.
struct Entry {
    /// Which program it belongs to.
    heap: usize,
    /// The delegate, or null for a method. It is the program's to keep; when
    /// it is collected the function is free for another one.
    delegate: Handle,
    /// The method, or the delegate's `Invoke`.
    method: MethodId,
    plan: Arc<Plan>,
}

struct Table {
    entries: Vec<Option<Arc<Entry>>>,
    /// By program, and delegate or method.
    known: BTreeMap<(usize, u64, u32), usize>,
    free: Vec<usize>,
}

static TABLE: Mutex<Table> = Mutex::new(Table { entries: Vec::new(), known: BTreeMap::new(), free: Vec::new() });

/// Interpreters for threads that native code started.
#[cfg(feature = "threads")]
static SPARE: Mutex<Vec<Spare>> = Mutex::new(Vec::new());

#[cfg(feature = "threads")]
struct Spare {
    heap: usize,
    interp: Box<Interpreter>,
    /// A thread that is nowhere must not keep a collection waiting.
    away: rustclr_gc::safepoint::Blocked,
}

// SAFETY: an interpreter goes from thread to thread as a whole.
#[cfg(feature = "threads")]
unsafe impl Send for Spare {}

fn table<R>(f: impl FnOnce(&mut Table) -> R) -> R {
    f(&mut TABLE.lock().unwrap_or_else(|e| e.into_inner()))
}

fn addresses() -> (usize, usize) {
    #[cfg(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "riscv64"))]
    return (core::ptr::addr_of!(rustclr_functions) as usize, STEP);
    #[cfg(not(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "riscv64")))]
    (0, 1)
}

/// The address of a function that calls `delegate`, or `method` if that is
/// null.
pub fn function(interp: &mut Interpreter, delegate: Handle, method: MethodId, plan: impl FnOnce(&mut Interpreter) -> ExecResult<Arc<Plan>>) -> ExecResult<i64> {
    if !crate::call::AVAILABLE {
        return Err(marshal::refused("a function"));
    }
    let heap = interp.heap.key();
    let key = (heap, delegate.to_bits(), if delegate.is_null() { method.0 } else { 0 });
    let (first, step) = addresses();
    if let Some(at) = table(|t| t.known.get(&key).copied()) {
        return Ok((first + at * step) as i64);
    }
    let plan = plan(interp)?;
    #[cfg(feature = "threads")]
    spare_for_later(interp, heap);
    let entry = Arc::new(Entry { heap, delegate, method, plan });
    for attempt in 0..2 {
        let place = table(|t| {
            let at = match t.free.pop() {
                Some(at) => at,
                None if t.entries.len() < COUNT => {
                    t.entries.push(None);
                    t.entries.len() - 1
                }
                None => return None,
            };
            t.entries[at] = Some(entry.clone());
            t.known.insert(key, at);
            Some(at)
        });
        if let Some(at) = place {
            return Ok((first + at * step) as i64);
        }
        if attempt == 0 {
            // Those of delegates that are gone.
            interp.with_roots(&[Value::Obj(delegate)], |i| i.force_collect());
            table(|t| {
                let Table { entries, known, free } = t;
                known.retain(|(of, handle, _), at| {
                    let gone = *of == heap && *handle != 0 && !interp.heap.is_valid(Handle::from_bits(*handle));
                    if gone {
                        entries[*at] = None;
                        free.push(*at);
                    }
                    !gone
                });
            });
        }
    }
    Err(ExecutionError::exception(ClrExceptionKind::OutOfMemory, "Native code holds more functions of this program than there can be."))
}

/// The delegate behind an address that [`function`] gave out.
pub fn delegate_at(interp: &Interpreter, address: i64) -> Option<Handle> {
    let (first, step) = addresses();
    let at = (address as usize).checked_sub(first)? / step;
    let entry = table(|t| t.entries.get(at).cloned()).flatten()?;
    (entry.heap == interp.heap.key() && !entry.delegate.is_null() && interp.heap.is_valid(entry.delegate)).then_some(entry.delegate)
}

#[cfg(feature = "threads")]
fn spare_for_later(interp: &mut Interpreter, heap: usize) {
    let have = SPARE.lock().unwrap_or_else(|e| e.into_inner()).iter().any(|s| s.heap == heap);
    if !have {
        let spare = Box::new(interp.worker(interp.new_host()));
        keep_spare(heap, spare);
    }
}

#[cfg(feature = "threads")]
fn keep_spare(heap: usize, interp: Box<Interpreter>) {
    // SAFETY: it stays in its box, and whoever takes it drops the guard first.
    let away = unsafe { interp.leave() };
    SPARE.lock().unwrap_or_else(|e| e.into_inner()).push(Spare { heap, interp, away });
}

/// A thread that native code started comes to the program for the first time,
/// or again.
#[cfg(feature = "threads")]
fn on_a_foreign_thread(entry: &Entry, regs: &mut Regs) {
    /// Of a stack of unknown size.
    const STACK: usize = 512 << 10;
    let taken = {
        let mut spares = SPARE.lock().unwrap_or_else(|e| e.into_inner());
        let at = spares.iter().rposition(|s| s.heap == entry.heap);
        at.map(|at| spares.remove(at))
    };
    let Some(Spare { mut interp, away, .. }) = taken else { return };
    drop(away);
    interp.set_stack(STACK);
    // Another may come while this one is here.
    spare_for_later(&mut interp, entry.heap);
    if let Err(e) = answer(&mut interp, entry, regs) {
        // There is nobody above who could catch it.
        interp.host.write_err(&alloc::format!("Unhandled exception. {e}\n"));
    }
    keep_spare(entry.heap, interp);
}

/// Runs what was called. Everything about the call is in `regs`.
extern "C" fn called(regs: *mut Regs) {
    // SAFETY: the common part made it on the stack, for this call.
    let regs = unsafe { &mut *regs };
    (regs.int_results, regs.float_results) = ([0; 2], [0; 4]);
    let (first, step) = addresses();
    let Some(entry) = table(|t| t.entries.get((regs.called as usize - first) / step).cloned()).flatten() else { return };
    let away = crate::here::get();
    if away.is_null() {
        #[cfg(feature = "threads")]
        on_a_foreign_thread(&entry, regs);
        return;
    }
    // SAFETY: this thread put it there when it called out, and waits below.
    let away = unsafe { &mut *away };
    drop(away.guard.take());
    let error = (away.platform.error)();
    // SAFETY: as above; nothing else uses the interpreter until the guard is
    // back.
    let interp = unsafe { &mut *away.interp };
    if let Err(e) = answer(interp, &entry, regs) {
        // It goes on where the program called out. .NET would end here.
        if away.thrown.is_none() {
            if let ExecutionError::Exception { object, .. } = &e {
                interp.hold(Value::Obj(*object));
            }
            away.thrown = Some(e);
        }
    }
    (away.platform.set_error)(error);
    // SAFETY: native code goes on; see `call_out`.
    away.guard = Some(unsafe { interp.leave() });
}

fn answer(interp: &mut Interpreter, entry: &Entry, regs: &mut Regs) -> ExecResult<()> {
    let mark = interp.kept();
    let outcome = answer_with(interp, entry, regs);
    let object = match &outcome {
        Err(ExecutionError::Exception { object, .. }) => Some(*object),
        _ => None,
    };
    interp.release(mark);
    if let Some(object) = object {
        interp.hold(Value::Obj(object));
    }
    outcome
}

fn answer_with(interp: &mut Interpreter, entry: &Entry, regs: &mut Regs) -> ExecResult<()> {
    let plan = &*entry.plan;
    let mut places = Places::new(HERE);
    let elsewhere = matches!(plan.result.shape, Shape::Memory { .. } | Shape::Pointer { .. });
    let mut result_at = regs.result_at;
    let at = |regs: &Regs, place| match place {
        Place::Int(n) => regs.ints[n],
        Place::Float(n) => regs.floats[n],
        // SAFETY: the caller put as many there as the declaration says.
        Place::Stack(n) => unsafe { core::ptr::read_volatile(regs.stack.add(n)) },
    };
    if elsewhere && HERE.result_address_is_argument() {
        result_at = places.next(&Shape::Int).first().map_or(0, |(_, p)| at(regs, *p));
    }
    let mut words: Vec<Vec<u64>> = Vec::with_capacity(plan.args.len());
    for arg in &plan.args {
        let size = match &arg.shape {
            Shape::Parts { size, .. } | Shape::Memory { size } | Shape::Pointer { size } => *size,
            _ => 8,
        };
        let mut held = vec![0u64; size.div_ceil(8).max(1)];
        for (part, place) in places.next(&arg.shape) {
            let bits = at(regs, place);
            match &arg.shape {
                // SAFETY: the caller made a copy of the struct for us.
                Shape::Pointer { size } => {
                    let bytes = unsafe { rustclr_core::nativeform::bytes_at(bits as i64, *size) };
                    bytes.iter().enumerate().for_each(|(n, b)| set_piece(&mut held, n, 1, *b as u64));
                }
                _ => set_piece(&mut held, part.at, part.size, bits),
            }
        }
        words.push(held);
    }

    // The delegate itself is the first argument of its `Invoke`.
    let mut args = Vec::with_capacity(plan.args.len() + 1);
    if !entry.delegate.is_null() {
        if !interp.heap.is_valid(entry.delegate) {
            return Err(ExecutionError::exception(ClrExceptionKind::InvalidOperation, "A callback was made on a garbage collected delegate."));
        }
        args.push(Value::Obj(entry.delegate));
        interp.hold(Value::Obj(entry.delegate));
    }
    let own = args.len();
    let mut cells = Vec::new();
    for n in 0..plan.args.len() {
        // SAFETY: the declaration says what the caller gives.
        let (v, cell) = unsafe { marshal::received(interp, plan, n, &words) }?;
        interp.hold(v.clone());
        args.push(v);
        cells.push(cell);
    }
    let given = args[own..].to_vec();
    let result = interp.invoke(entry.method, args)?.unwrap_or(Value::Null);
    interp.hold(result.clone());
    for ((arg, given), (words, cell)) in plan.args.iter().zip(&given).zip(words.iter().zip(cells)) {
        // SAFETY: as above.
        unsafe { marshal::left(interp, arg, words[0] as i64, given, cell) }?;
    }

    let words = marshal::returned(interp, &plan.result, &result)?;
    if elsewhere {
        if let Shape::Memory { size } | Shape::Pointer { size } = plan.result.shape {
            let bytes: Vec<u8> = words.iter().flat_map(|w| w.to_le_bytes()).take(size).collect();
            // SAFETY: the caller said where.
            unsafe { rustclr_core::nativeform::put_bytes(result_at as i64, &bytes) };
        }
        regs.int_results[0] = result_at;
        return Ok(());
    }
    let single = matches!(&plan.result.way, marshal::Way::Value(form) if form.size() == 4);
    for (part, place) in HERE.result(&plan.result.shape) {
        let bits = piece(&words, part.at, part.size);
        match place {
            Place::Int(n) => regs.int_results[n] = bits,
            Place::Float(n) => regs.float_results[n] = boxed(bits, if single { 4 } else { part.size }),
            Place::Stack(_) => {}
        }
    }
    Ok(())
}

/// The registers of all four conventions fit.
const _: () = assert!(core::mem::size_of::<Regs>() == 200 && matches!(HERE, Abi::Win64 | Abi::SysV | Abi::Arm64 | Abi::RiscV));

#[cfg(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "riscv64"))]
unsafe extern "C" {
    // The name as it is, also where C has an underscore before it.
    #[link_name = "\u{1}rustclr_functions"]
    static rustclr_functions: [u8; 0];
}

/// From one function to the next.
#[cfg(target_arch = "x86_64")]
const STEP: usize = 16;
#[cfg(any(target_arch = "aarch64", target_arch = "riscv64"))]
const STEP: usize = 8;

// Offsets in `Regs`: ints 0, floats 64, stack 128, called 136, int_results
// 144, float_results 160, result_at 192.

#[cfg(all(target_arch = "x86_64", windows))]
core::arch::global_asm!(
    ".balign 16",
    "2: push rbp",
    "mov rbp, rsp",
    "sub rsp, 240",
    "mov [rsp + 32], rcx",
    "mov [rsp + 40], rdx",
    "mov [rsp + 48], r8",
    "mov [rsp + 56], r9",
    "movsd qword ptr [rsp + 96], xmm0",
    "movsd qword ptr [rsp + 104], xmm1",
    "movsd qword ptr [rsp + 112], xmm2",
    "movsd qword ptr [rsp + 120], xmm3",
    // Above the saved register, the return address and 32 bytes of ours.
    "lea rcx, [rbp + 48]",
    "mov [rsp + 160], rcx",
    "mov [rsp + 168], rax",
    "lea rcx, [rsp + 32]",
    "call {called}",
    "mov rax, [rsp + 176]",
    "movsd xmm0, qword ptr [rsp + 192]",
    "leave",
    "ret",
    ".balign 16",
    ".globl rustclr_functions",
    "rustclr_functions:",
    ".rept {count}",
    "lea rax, [rip]",
    "jmp 2b",
    ".balign 16",
    ".endr",
    called = sym called,
    count = const COUNT,
);

#[cfg(all(target_arch = "x86_64", not(windows)))]
core::arch::global_asm!(
    ".balign 16",
    "2: push rbp",
    "mov rbp, rsp",
    "sub rsp, 208",
    "mov [rsp], rdi",
    "mov [rsp + 8], rsi",
    "mov [rsp + 16], rdx",
    "mov [rsp + 24], rcx",
    "mov [rsp + 32], r8",
    "mov [rsp + 40], r9",
    "movsd qword ptr [rsp + 64], xmm0",
    "movsd qword ptr [rsp + 72], xmm1",
    "movsd qword ptr [rsp + 80], xmm2",
    "movsd qword ptr [rsp + 88], xmm3",
    "movsd qword ptr [rsp + 96], xmm4",
    "movsd qword ptr [rsp + 104], xmm5",
    "movsd qword ptr [rsp + 112], xmm6",
    "movsd qword ptr [rsp + 120], xmm7",
    "lea rdi, [rbp + 16]",
    "mov [rsp + 128], rdi",
    "mov [rsp + 136], rax",
    "mov rdi, rsp",
    "call {called}",
    "mov rax, [rsp + 144]",
    "mov rdx, [rsp + 152]",
    "movsd xmm0, qword ptr [rsp + 160]",
    "movsd xmm1, qword ptr [rsp + 168]",
    "leave",
    "ret",
    ".balign 16",
    ".globl rustclr_functions",
    "rustclr_functions:",
    ".rept {count}",
    "lea rax, [rip]",
    "jmp 2b",
    ".balign 16",
    ".endr",
    called = sym called,
    count = const COUNT,
);

#[cfg(target_arch = "aarch64")]
core::arch::global_asm!(
    ".balign 16",
    "2: stp x29, x30, [sp, #-16]!",
    "mov x29, sp",
    "sub sp, sp, #208",
    "stp x0, x1, [sp]",
    "stp x2, x3, [sp, #16]",
    "stp x4, x5, [sp, #32]",
    "stp x6, x7, [sp, #48]",
    "stp d0, d1, [sp, #64]",
    "stp d2, d3, [sp, #80]",
    "stp d4, d5, [sp, #96]",
    "stp d6, d7, [sp, #112]",
    "add x9, x29, #16",
    "stp x9, x16, [sp, #128]",
    "str x8, [sp, #192]",
    "mov x0, sp",
    "bl {called}",
    "ldp x0, x1, [sp, #144]",
    "ldp d0, d1, [sp, #160]",
    "ldp d2, d3, [sp, #176]",
    "mov sp, x29",
    "ldp x29, x30, [sp], #16",
    "ret",
    ".balign 16",
    ".globl rustclr_functions",
    "rustclr_functions:",
    ".rept {count}",
    "adr x16, .",
    "b 2b",
    ".endr",
    called = sym called,
    count = const COUNT,
);

#[cfg(target_arch = "riscv64")]
core::arch::global_asm!(
    ".option push",
    ".option arch, +d",
    ".option norvc",
    ".balign 16",
    "2: addi sp, sp, -224",
    "sd ra, 216(sp)",
    "sd s0, 208(sp)",
    "addi s0, sp, 224",
    "sd a0, 0(sp)",
    "sd a1, 8(sp)",
    "sd a2, 16(sp)",
    "sd a3, 24(sp)",
    "sd a4, 32(sp)",
    "sd a5, 40(sp)",
    "sd a6, 48(sp)",
    "sd a7, 56(sp)",
    "fsd fa0, 64(sp)",
    "fsd fa1, 72(sp)",
    "fsd fa2, 80(sp)",
    "fsd fa3, 88(sp)",
    "fsd fa4, 96(sp)",
    "fsd fa5, 104(sp)",
    "fsd fa6, 112(sp)",
    "fsd fa7, 120(sp)",
    "sd s0, 128(sp)",
    "sd t1, 136(sp)",
    "mv a0, sp",
    "call {called}",
    "ld a0, 144(sp)",
    "ld a1, 152(sp)",
    "fld fa0, 160(sp)",
    "fld fa1, 168(sp)",
    "ld ra, 216(sp)",
    "ld s0, 208(sp)",
    "addi sp, sp, 224",
    "ret",
    ".balign 16",
    ".globl rustclr_functions",
    "rustclr_functions:",
    ".rept {count}",
    "auipc t1, 0",
    "j 2b",
    ".endr",
    ".option pop",
    called = sym called,
    count = const COUNT,
);

/// The common part, called as native code would, without a program.
#[cfg(test)]
pub(crate) fn function_for_test(at: usize) -> usize {
    let (first, step) = addresses();
    first + at * step
}

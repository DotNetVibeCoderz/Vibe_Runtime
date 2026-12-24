//! Calls a C function known only by its address and the registers it wants.
//!
//! The C calling conventions pass whole numbers and floating-point numbers in
//! two separate sets of registers and the rest on the stack, so a call is
//! three lists, filled in by [`Call::with`], and one piece of assembly per
//! processor that loads them. No table of signatures, and no limit on how
//! many arguments there are.

use crate::library::Symbol;

/// What goes into the registers, and what came back.
#[repr(C)]
#[derive(Debug)]
pub struct Call {
    target: Symbol,
    ints: [u64; 8],
    floats: [u64; 8],
    stack: *const u64,
    on_stack: u64,
    /// The result as a whole number, and as the bits of a floating-point one.
    pub int_result: u64,
    pub float_result: u64,
}

/// One argument: its bits, and which set of registers it belongs in. A
/// `float` is the bits of the `float`, not of a `double`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Slot {
    Int(u64),
    Float(u64),
}

/// Whether this processor and system can make calls.
pub const AVAILABLE: bool = cfg!(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "riscv64"));

impl Call {
    /// Sorts the arguments into registers and `stack`, which has to live for
    /// as long as the call does.
    pub fn with(target: Symbol, args: &[Slot], stack: &mut Vec<u64>) -> Self {
        let (mut ints, mut floats) = ([0; 8], [0; 8]);
        stack.clear();
        if cfg!(windows) && cfg!(target_arch = "x86_64") {
            // The first four by position, whichever set they are in; a
            // function with `...` looks for its floats among the numbers.
            for (n, a) in args.iter().enumerate() {
                let (Slot::Int(bits) | Slot::Float(bits)) = *a;
                match n < 4 {
                    true => (ints[n], floats[n]) = (bits, bits),
                    false => stack.push(bits),
                }
            }
        } else {
            let registers = if cfg!(target_arch = "x86_64") { 6 } else { 8 };
            let (mut i, mut f) = (0, 0);
            for a in args {
                match *a {
                    Slot::Float(bits) if f < 8 => {
                        // Narrower than the register: RISC-V wants the rest set.
                        floats[f] = if cfg!(target_arch = "riscv64") && bits <= u32::MAX as u64 { bits | 0xFFFF_FFFF_0000_0000 } else { bits };
                        f += 1;
                    }
                    // RISC-V goes on in the other set when one is full.
                    Slot::Int(bits) | Slot::Float(bits) if i < registers && (matches!(a, Slot::Int(_)) || cfg!(target_arch = "riscv64")) => {
                        ints[i] = bits;
                        i += 1;
                    }
                    Slot::Int(bits) | Slot::Float(bits) => stack.push(bits),
                }
            }
        }
        Call { target, ints, floats, stack: stack.as_ptr(), on_stack: stack.len() as u64, int_result: 0, float_result: 0 }
    }

    /// # Safety
    ///
    /// The target has to be a function that takes these arguments.
    pub unsafe fn make(&mut self) {
        #[cfg(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "riscv64"))]
        unsafe {
            rustclr_call(self)
        }
    }
}

#[cfg(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "riscv64"))]
unsafe extern "C" {
    fn rustclr_call(call: *mut Call);
}

// Offsets in `Call`: target 0, ints 8, floats 72, stack 136, on_stack 144,
// int_result 152, float_result 160.

#[cfg(all(target_arch = "x86_64", windows))]
core::arch::global_asm!(
    ".globl rustclr_call",
    "rustclr_call:",
    "push rbp",
    "mov rbp, rsp",
    "push rbx",
    "push rsi",
    "mov rbx, rcx",
    // What does not fit in registers, above the 32 bytes the callee may use.
    "mov rcx, [rbx + 144]",
    "lea rax, [rcx * 8 + 47]",
    "and rax, -16",
    "sub rsp, rax",
    "mov rsi, [rbx + 136]",
    "2: test rcx, rcx",
    "jz 3f",
    "dec rcx",
    "mov rax, [rsi + rcx * 8]",
    "mov [rsp + rcx * 8 + 32], rax",
    "jmp 2b",
    "3: movsd xmm0, qword ptr [rbx + 72]",
    "movsd xmm1, qword ptr [rbx + 80]",
    "movsd xmm2, qword ptr [rbx + 88]",
    "movsd xmm3, qword ptr [rbx + 96]",
    "mov rcx, [rbx + 8]",
    "mov rdx, [rbx + 16]",
    "mov r8, [rbx + 24]",
    "mov r9, [rbx + 32]",
    "call qword ptr [rbx]",
    "mov [rbx + 152], rax",
    "movsd qword ptr [rbx + 160], xmm0",
    "lea rsp, [rbp - 16]",
    "pop rsi",
    "pop rbx",
    "pop rbp",
    "ret",
);

#[cfg(all(target_arch = "x86_64", not(windows)))]
core::arch::global_asm!(
    ".globl rustclr_call",
    "rustclr_call:",
    "push rbp",
    "mov rbp, rsp",
    "push rbx",
    "push r12",
    "mov rbx, rdi",
    "mov rcx, [rbx + 144]",
    "lea rax, [rcx * 8 + 15]",
    "and rax, -16",
    "sub rsp, rax",
    "mov r12, [rbx + 136]",
    "2: test rcx, rcx",
    "jz 3f",
    "dec rcx",
    "mov rax, [r12 + rcx * 8]",
    "mov [rsp + rcx * 8], rax",
    "jmp 2b",
    "3: movsd xmm0, qword ptr [rbx + 72]",
    "movsd xmm1, qword ptr [rbx + 80]",
    "movsd xmm2, qword ptr [rbx + 88]",
    "movsd xmm3, qword ptr [rbx + 96]",
    "movsd xmm4, qword ptr [rbx + 104]",
    "movsd xmm5, qword ptr [rbx + 112]",
    "movsd xmm6, qword ptr [rbx + 120]",
    "movsd xmm7, qword ptr [rbx + 128]",
    "mov rdi, [rbx + 8]",
    "mov rsi, [rbx + 16]",
    "mov rdx, [rbx + 24]",
    "mov rcx, [rbx + 32]",
    "mov r8, [rbx + 40]",
    "mov r9, [rbx + 48]",
    // How many of the xmm registers a function with `...` has to save.
    "mov eax, 8",
    "call qword ptr [rbx]",
    "mov [rbx + 152], rax",
    "movsd qword ptr [rbx + 160], xmm0",
    "lea rsp, [rbp - 16]",
    "pop r12",
    "pop rbx",
    "pop rbp",
    "ret",
);

#[cfg(target_arch = "aarch64")]
core::arch::global_asm!(
    ".globl rustclr_call",
    "rustclr_call:",
    "stp x29, x30, [sp, #-32]!",
    "mov x29, sp",
    "str x19, [sp, #16]",
    "mov x19, x0",
    "ldr x9, [x19, #144]",
    "ldr x10, [x19, #136]",
    "add x11, x9, #1",
    "lsr x11, x11, #1",
    "sub sp, sp, x11, lsl #4",
    "2: cbz x9, 3f",
    "sub x9, x9, #1",
    "ldr x11, [x10, x9, lsl #3]",
    "str x11, [sp, x9, lsl #3]",
    "b 2b",
    "3: ldp d0, d1, [x19, #72]",
    "ldp d2, d3, [x19, #88]",
    "ldp d4, d5, [x19, #104]",
    "ldp d6, d7, [x19, #120]",
    "ldr x16, [x19]",
    "ldp x0, x1, [x19, #8]",
    "ldp x2, x3, [x19, #24]",
    "ldp x4, x5, [x19, #40]",
    "ldp x6, x7, [x19, #56]",
    "blr x16",
    "str x0, [x19, #152]",
    "str d0, [x19, #160]",
    "mov sp, x29",
    "ldr x19, [sp, #16]",
    "ldp x29, x30, [sp], #32",
    "ret",
);

#[cfg(target_arch = "riscv64")]
core::arch::global_asm!(
    ".globl rustclr_call",
    "rustclr_call:",
    "addi sp, sp, -32",
    "sd ra, 24(sp)",
    "sd s0, 16(sp)",
    "sd s1, 8(sp)",
    "mv s0, sp",
    "mv s1, a0",
    "ld t0, 144(s1)",
    "ld t1, 136(s1)",
    "addi t2, t0, 1",
    "srli t2, t2, 1",
    "slli t2, t2, 4",
    "sub sp, sp, t2",
    "2: beqz t0, 3f",
    "addi t0, t0, -1",
    "slli t2, t0, 3",
    "add t3, t1, t2",
    "ld t3, 0(t3)",
    "add t2, sp, t2",
    "sd t3, 0(t2)",
    "j 2b",
    "3:",
    ".option push",
    ".option arch, +d",
    "fld fa0, 72(s1)",
    "fld fa1, 80(s1)",
    "fld fa2, 88(s1)",
    "fld fa3, 96(s1)",
    "fld fa4, 104(s1)",
    "fld fa5, 112(s1)",
    "fld fa6, 120(s1)",
    "fld fa7, 128(s1)",
    "ld t0, 0(s1)",
    "ld a0, 8(s1)",
    "ld a1, 16(s1)",
    "ld a2, 24(s1)",
    "ld a3, 32(s1)",
    "ld a4, 40(s1)",
    "ld a5, 48(s1)",
    "ld a6, 56(s1)",
    "ld a7, 64(s1)",
    "jalr t0",
    "sd a0, 152(s1)",
    "fsd fa0, 160(s1)",
    ".option pop",
    "mv sp, s0",
    "ld ra, 24(sp)",
    "ld s0, 16(sp)",
    "ld s1, 8(sp)",
    "addi sp, sp, 32",
    "ret",
);

#[cfg(test)]
mod tests {
    use super::*;

    extern "C" fn mixed(a: i64, b: f64, c: i32, d: f32, e: i64, f: f64, g: i64, h: i64, i: i64, j: f64, k: i64) -> f64 {
        a as f64 + b * 10.0 + c as f64 * 100.0 + d as f64 * 1e3 + e as f64 * 1e4 + f * 1e5 + g as f64 * 1e6 + h as f64 * 1e7 + i as f64 * 1e8 + j * 1e9 + k as f64 * 1e10
    }

    extern "C" fn many(a: i64, b: i64, c: i64, d: i64, e: i64, f: i64, g: i64, h: i64, i: i64, j: i64, k: i64, l: i64) -> i64 {
        [a, b, c, d, e, f, g, h, i, j, k, l].iter().fold(0, |sum, n| sum * 3 + n)
    }

    extern "C" fn floats(a: f32, b: f64, c: f32, d: f64, e: f32, f: f64, g: f32, h: f64, i: f32, j: f64) -> f32 {
        [a as f64, b, c as f64, d, e as f64, f, g as f64, h, i as f64, j].iter().fold(0.0, |sum, n| sum * 2.0 + n) as f32
    }

    extern "C" fn nothing() -> i64 {
        -7
    }

    fn call(target: Symbol, args: &[Slot]) -> Call {
        let mut stack = Vec::new();
        let mut c = Call::with(target, args, &mut stack);
        unsafe { c.make() };
        c
    }

    #[test]
    fn numbers_of_both_kinds_arrive_in_order() {
        let (i, d, f) = (|n: i64| Slot::Int(n as u64), |n: f64| Slot::Float(n.to_bits()), |n: f32| Slot::Float(n.to_bits() as u64));
        let args = [i(1), d(2.0), i(3), f(4.0), i(5), d(6.0), i(7), i(8), i(9), d(1.0), i(2)];
        assert_eq!(f64::from_bits(call(mixed as Symbol, &args).float_result), 21_987_654_321.0);
    }

    #[test]
    fn more_than_the_registers_hold_go_on_the_stack() {
        let args: Vec<i64> = (1..=12).map(|n| if n % 2 == 0 { -n } else { n }).collect();
        let slots: Vec<Slot> = args.iter().map(|n| Slot::Int(*n as u64)).collect();
        assert_eq!(call(many as Symbol, &slots).int_result as i64, args.iter().fold(0, |sum, n| sum * 3 + n));
        let slots: Vec<Slot> = (1..=10).map(|n| if n % 2 == 1 { Slot::Float((n as f32).to_bits() as u64) } else { Slot::Float((n as f64).to_bits()) }).collect();
        assert_eq!(f32::from_bits(call(floats as Symbol, &slots).float_result as u32), (1..=10).fold(0.0, |sum, n| sum * 2.0 + n as f32));
        assert_eq!(call(nothing as Symbol, &[]).int_result as i64, -7);
    }
}

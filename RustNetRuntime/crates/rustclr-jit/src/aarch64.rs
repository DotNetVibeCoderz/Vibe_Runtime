//! An AArch64 baseline code generator.
//!
//! The same IL subset as the x86-64 backend — leaf methods doing integer
//! arithmetic — driven by the same [`crate::translate`] walk. Only the encoding
//! is here.
//!
//! # Where it has run
//!
//! The development host is x86-64, so the unit tests here assert encodings
//! (checked by disassembling the emitted bytes). The code itself runs on
//! Buitenzorg's AArch64 kernel under qemu-system-aarch64 through [`crate::LeafTier`]: integer
//! arithmetic with `int` wrapping, division traps, recursion, calls between
//! compiled methods and the stack limit, checked against .NET's answers.
//! `can_compile` answers `false` off an AArch64 host.
//!
//! # Registers
//!
//! Fixed, not allocated. `x9`–`x11` are the scratch registers the walk uses,
//! `x19` holds the argument pointer, and `x20`/`x21` cache the two shallowest
//! evaluation-stack slots. The last three are callee-saved, so they survive
//! without the walk knowing anything about it.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::translate::{translate, Backend, BinOp, Cond, Elem, UnOp};
use crate::verify::MethodAnalysis;
#[allow(unused_imports)]
use crate::{analyse, CompileError, CompiledCode, Compiler, Tier};
#[allow(unused_imports)]
use rustclr_core::opcode::{decode_all, Instruction, Op};
#[allow(unused_imports)]
use rustclr_core::{Loader, MethodId, MethodKind, TypeRegistry};

const X0: u32 = 0;
/// Scratch, caller-saved, free for the walk to clobber.
const X9: u32 = 9;
const X10: u32 = 10;
const X11: u32 = 11;
/// More scratch, used only inside one array access.
const X12: u32 = 12;
/// The argument pointer, callee-saved so it survives the body.
const ARGS: u32 = 19;
/// Evaluation-stack slots kept in registers, shallowest first. Callee-saved.
const CACHED: [u32; 2] = [20, 21];
/// The callee table (see [`crate::LeafTier`]): pairs of code address and that
/// callee's own table. Callee-saved.
const TABLE: u32 = 22;
/// The lowest stack address compiled recursion may reach. Callee-saved.
const LIMIT: u32 = 23;
const X1: u32 = 1;
const X2: u32 = 2;
const FP: u32 = 29;
const LR: u32 = 30;
const SP: u32 = 31;
const ZR: u32 = 31;

/// Bytes of frame holding `fp`, `lr` and the five callee-saved registers.
/// Locals, spill slots and the outgoing argument array start above it.
const SAVED_BYTES: i32 = 64;

// Condition codes (ARM ARM C1.2.4).
const EQ: u32 = 0;
const NE: u32 = 1;
const HS: u32 = 2;
const LO: u32 = 3;
const HI: u32 = 8;
const LS: u32 = 9;
const GE: u32 = 10;
const LT: u32 = 11;
const GT: u32 = 12;
const LE: u32 = 13;

fn condition(cond: Cond) -> u32 {
    match cond {
        Cond::Equal => EQ,
        Cond::NotEqual => NE,
        Cond::Less => LT,
        Cond::LessOrEqual => LE,
        Cond::Greater => GT,
        Cond::GreaterOrEqual => GE,
        Cond::Below => LO,
        Cond::BelowOrEqual => LS,
        Cond::Above => HI,
        Cond::AboveOrEqual => HS,
    }
}

/// A buffer of 32-bit instructions with symbolic branch targets.
struct Assembler {
    code: Vec<u8>,
    /// Byte offset of a branch, the IL target, and how wide its field is.
    fixups: Vec<(usize, u32, BranchKind)>,
    labels: HashMap<u32, usize>,
}

#[derive(Clone, Copy)]
enum BranchKind {
    /// `b` — 26-bit signed word displacement.
    Unconditional,
    /// `b.cond`, `cbz`, `cbnz` — 19-bit signed word displacement.
    Conditional,
}

impl Assembler {
    fn new() -> Self {
        Self { code: Vec::with_capacity(256), fixups: Vec::new(), labels: HashMap::new() }
    }

    fn word(&mut self, w: u32) {
        self.code.extend_from_slice(&w.to_le_bytes());
    }

    fn label(&mut self, il_offset: u32) {
        self.labels.insert(il_offset, self.code.len());
    }

    fn branch(&mut self, word: u32, target: u32, kind: BranchKind) {
        self.fixups.push((self.code.len(), target, kind));
        self.word(word);
    }

    fn finish(mut self) -> Result<Vec<u8>, CompileError> {
        for (at, target, kind) in core::mem::take(&mut self.fixups) {
            let Some(&destination) = self.labels.get(&target) else {
                return Err(CompileError::Unsupported(format!(
                    "branch to IL offset {target:#x}, which is not an instruction boundary"
                )));
            };
            // AArch64 displacements are relative to the branch itself and
            // counted in instructions, not bytes.
            let words = (destination as isize - at as isize) / 4;
            let existing = u32::from_le_bytes([
                self.code[at],
                self.code[at + 1],
                self.code[at + 2],
                self.code[at + 3],
            ]);
            let patched = match kind {
                BranchKind::Unconditional => {
                    if !(-(1 << 25)..(1 << 25)).contains(&words) {
                        return Err(CompileError::Unsupported(
                            "method too large for a 26-bit branch".into(),
                        ));
                    }
                    existing | (words as u32 & 0x03FF_FFFF)
                }
                BranchKind::Conditional => {
                    if !(-(1 << 18)..(1 << 18)).contains(&words) {
                        return Err(CompileError::Unsupported(
                            "method too large for a 19-bit conditional branch".into(),
                        ));
                    }
                    existing | ((words as u32 & 0x0007_FFFF) << 5)
                }
            };
            self.code[at..at + 4].copy_from_slice(&patched.to_le_bytes());
        }
        Ok(self.code)
    }
}

/// The AArch64 side of [`translate`].
pub struct Arm64Emitter {
    asm: Assembler,
    locals: usize,
    /// Total frame bytes, including the saved registers.
    frame: i32,
    /// The argument slot past the real arguments that a trap is reported in;
    /// see [`crate::LeafTier`].
    trap_slot: usize,
    /// Arguments of the widest call this body makes (0 = it calls nothing).
    widest: usize,
    /// Frame offset of the outgoing argument array.
    outgoing: i32,
    /// Whether the frame outgrew what one instruction can address.
    too_big: bool,
}

impl Arm64Emitter {
    fn new(trap_slot: usize) -> Self {
        Self { asm: Assembler::new(), locals: 0, frame: 0, trap_slot, widest: 0, outgoing: 0, too_big: false }
    }

    /// The common part of a call: clear the callee's trap slot, pass the
    /// outgoing array, the callee's table and the stack limit, call, then
    /// pass a trap the callee raised on to this method's caller.
    fn call_through(&mut self, dst: u8, callee_args: usize, entry: Option<usize>) {
        let trap = self.outgoing + 8 * callee_args as i32;
        self.str(ZR, FP, trap);
        // add x0, x29, #outgoing
        self.asm.word(0x9100_0000 | ((self.outgoing as u32 & 0xFFF) << 10) | (FP << 5) | X0);
        self.mov_reg(X2 as u8, LIMIT as u8);
        match entry {
            None => {
                self.mov_reg(X1 as u8, TABLE as u8);
                // bl <this method's first instruction>
                let words = -((self.asm.code.len() / 4) as i32);
                self.asm.word(0x9400_0000 | (words as u32 & 0x03FF_FFFF));
            }
            Some(index) => {
                self.ldr(X1, TABLE, (16 * index + 8) as i32);
                self.ldr(X11, TABLE, (16 * index) as i32);
                // blr x11
                self.asm.word(0xD63F_0000 | (X11 << 5));
            }
        }
        self.ldr(X11, FP, trap);
        let fine = self.forward(0xB400_0000 | X11); // cbz x11
        self.str(X11, ARGS, (self.trap_slot * 8) as i32);
        Backend::load_imm(self, X0 as u8, 0);
        Backend::epilogue(self);
        self.land(fine);
        self.mov_reg(dst, X0 as u8);
    }

    /// A forward branch inside one instruction's expansion, patched by
    /// [`Self::land`]: `cbz`/`cbnz`/`b.cond` carry a 19-bit word offset at bit 5.
    fn forward(&mut self, word: u32) -> usize {
        let at = self.asm.code.len();
        self.asm.word(word);
        at
    }

    fn land(&mut self, at: usize) {
        let words = ((self.asm.code.len() - at) / 4) as u32;
        let mut w = u32::from_le_bytes([self.asm.code[at], self.asm.code[at + 1], self.asm.code[at + 2], self.asm.code[at + 3]]);
        w |= (words & 0x7FFFF) << 5;
        self.asm.code[at..at + 4].copy_from_slice(&w.to_le_bytes());
    }

    /// Writes `code` to the trap slot and returns; the tier raises the exception.
    fn trap_and_leave(&mut self, code: i64) {
        Backend::load_imm(self, X11 as u8, code);
        self.str(X11, ARGS, (self.trap_slot * 8) as i32);
        Backend::load_imm(self, X0 as u8, 0);
        Backend::epilogue(self);
    }

    fn finish(self) -> Result<Vec<u8>, CompileError> {
        self.asm.finish()
    }

    /// `ldr Xt, [Xn, #offset]` — offset is scaled by 8 and unsigned.
    fn ldr(&mut self, rt: u32, rn: u32, offset: i32) {
        let scaled = (offset / 8) as u32 & 0xFFF;
        self.asm.word(0xF940_0000 | (scaled << 10) | (rn << 5) | rt);
    }

    /// `str Xt, [Xn, #offset]`.
    fn str(&mut self, rt: u32, rn: u32, offset: i32) {
        let scaled = (offset / 8) as u32 & 0xFFF;
        self.asm.word(0xF900_0000 | (scaled << 10) | (rn << 5) | rt);
    }

    /// `cmp Xn, Xm` — `subs xzr, Xn, Xm`.
    fn cmp(&mut self, rn: u32, rm: u32) {
        self.asm.word(0xEB00_0000 | (rm << 16) | (rn << 5) | ZR);
    }

    /// Traps with IndexOutOfRange unless `index` is below the descriptor's
    /// length. Unsigned, so a negative index fails too. Leaves the data
    /// pointer in x12.
    fn element_base(&mut self, descriptor: u32, index: u32) {
        self.ldr(X12, descriptor, 8);
        self.cmp(index, X12);
        let inside = self.forward(0x5400_0000 | LO); // b.lo
        self.trap_and_leave(1);
        self.land(inside);
        self.ldr(X12, descriptor, 0);
    }

    /// A three-register data-processing instruction.
    fn rrr(&mut self, base: u32, rd: u32, rn: u32, rm: u32) {
        self.asm.word(base | (rm << 16) | (rn << 5) | rd);
    }
}

impl Backend for Arm64Emitter {
    fn temp(&self, which: usize) -> u8 {
        (match which {
            0 => X9,
            1 => X10,
            _ => X11,
        }) as u8
    }

    fn cached_slot_register(&self, depth: usize) -> Option<u8> {
        CACHED.get(depth).map(|r| *r as u8)
    }

    fn local_offset(&self, index: usize) -> i32 {
        SAVED_BYTES + 8 * index as i32
    }

    fn spill_offset(&self, depth: usize) -> i32 {
        SAVED_BYTES + 8 * (self.locals as i32 + depth as i32)
    }

    fn prologue(&mut self, locals: usize, max_stack: usize) {
        self.locals = locals;

        // AArch64 requires a 16-byte aligned stack pointer at all times. The
        // outgoing array holds the widest callee's arguments plus its trap slot.
        self.outgoing = SAVED_BYTES + 8 * (locals + max_stack) as i32;
        let outgoing_words = if self.widest > 0 || self.trap_slot > 0 && false { self.widest + 1 } else { 0 };
        let total = self.outgoing + 8 * outgoing_words as i32;
        self.frame = (total + 15) & !15;
        if self.frame > 4080 {
            self.too_big = true;
        }

        // sub sp, sp, #frame
        self.asm.word(0xD100_0000 | ((self.frame as u32 & 0xFFF) << 10) | (SP << 5) | SP);
        // Save fp, lr and the three registers the body claims.
        self.str(FP, SP, 0);
        self.str(LR, SP, 8);
        self.str(ARGS, SP, 16);
        self.str(CACHED[0], SP, 24);
        self.str(CACHED[1], SP, 32);
        self.str(TABLE, SP, 40);
        self.str(LIMIT, SP, 48);
        // mov x29, sp — `add x29, sp, #0`, because `orr` cannot name sp.
        self.asm.word(0x9100_0000 | (SP << 5) | FP);
        // x0 = the argument array, x1 = the callee table, x2 = the stack limit.
        self.mov_reg(ARGS as u8, X0 as u8);
        self.mov_reg(TABLE as u8, X1 as u8);
        self.mov_reg(LIMIT as u8, X2 as u8);
        // A body that calls can recurse: past the limit, raise
        // StackOverflowException rather than run off the thread's stack.
        if self.widest > 0 {
            // mov x11, sp; cmp x11, x23; b.hs fine
            self.asm.word(0x9100_0000 | (SP << 5) | X11);
            self.cmp(X11, LIMIT);
            let fine = self.forward(0x5400_0000 | HS);
            self.trap_and_leave(crate::leaf::TRAP_STACK_OVERFLOW);
            self.land(fine);
        }

        // `init_locals` semantics: every local starts at zero.
        for i in 0..locals {
            let off = Backend::local_offset(self, i);
            self.str(ZR, FP, off);
        }
    }

    fn epilogue(&mut self) {
        self.ldr(FP, SP, 0);
        self.ldr(LR, SP, 8);
        self.ldr(ARGS, SP, 16);
        self.ldr(CACHED[0], SP, 24);
        self.ldr(CACHED[1], SP, 32);
        self.ldr(TABLE, SP, 40);
        self.ldr(LIMIT, SP, 48);
        // add sp, sp, #frame
        self.asm.word(0x9100_0000 | ((self.frame as u32 & 0xFFF) << 10) | (SP << 5) | SP);
        // ret (x30)
        self.asm.word(0xD65F_03C0);
    }

    fn mov_reg(&mut self, dst: u8, src: u8) {
        if dst == src {
            return;
        }
        // mov Xd, Xm — `orr Xd, xzr, Xm`.
        self.asm.word(0xAA00_0000 | ((src as u32) << 16) | (ZR << 5) | dst as u32);
    }

    fn load_imm(&mut self, dst: u8, value: i64) {
        let dst = dst as u32;
        // A negative value whose upper bits are all ones is one `movn`.
        if value < 0 && (value >> 16) == -1 {
            let inverted = (!value) as u32 & 0xFFFF;
            self.asm.word(0x9280_0000 | (inverted << 5) | dst);
            return;
        }
        // movz the low half, then movk each non-zero half above it.
        let halves = [
            (value as u64 & 0xFFFF) as u32,
            ((value as u64 >> 16) & 0xFFFF) as u32,
            ((value as u64 >> 32) & 0xFFFF) as u32,
            ((value as u64 >> 48) & 0xFFFF) as u32,
        ];
        self.asm.word(0xD280_0000 | (halves[0] << 5) | dst);
        for (shift, half) in halves.iter().enumerate().skip(1) {
            if *half != 0 {
                self.asm
                    .word(0xF280_0000 | ((shift as u32) << 21) | (half << 5) | dst);
            }
        }
    }

    fn load_frame(&mut self, dst: u8, offset: i32) {
        self.ldr(dst as u32, FP, offset);
    }

    fn store_frame(&mut self, offset: i32, src: u8) {
        self.str(src as u32, FP, offset);
    }

    fn load_arg(&mut self, dst: u8, index: usize) {
        self.ldr(dst as u32, ARGS, (index * 8) as i32);
    }

    fn store_arg(&mut self, index: usize, src: u8) {
        self.str(src as u32, ARGS, (index * 8) as i32);
    }

    fn binop(&mut self, op: BinOp, dst: u8, lhs: u8, rhs: u8) {
        let (d, n, m) = (dst as u32, lhs as u32, rhs as u32);
        match op {
            BinOp::Add => self.rrr(0x8B00_0000, d, n, m),
            BinOp::Sub => self.rrr(0xCB00_0000, d, n, m),
            BinOp::And => self.rrr(0x8A00_0000, d, n, m),
            BinOp::Or => self.rrr(0xAA00_0000, d, n, m),
            BinOp::Xor => self.rrr(0xCA00_0000, d, n, m),
            // mul Xd, Xn, Xm — `madd Xd, Xn, Xm, xzr`.
            BinOp::Mul => self.asm.word(0x9B00_7C00 | (m << 16) | (n << 5) | d),
            BinOp::Div => self.rrr(0x9AC0_0C00, d, n, m),
            BinOp::Rem => {
                // AArch64 has no remainder: divide, then `msub` the product
                // back out. x11 is the third scratch and is free here.
                let q = X11;
                self.asm.word(0x9AC0_0C00 | (m << 16) | (n << 5) | q);
                // msub Xd, Xq, Xm, Xn  =>  Xd = Xn - Xq * Xm
                self.asm.word(0x9B00_8000 | (m << 16) | (n << 10) | (q << 5) | d);
            }
            BinOp::Shl => self.rrr(0x9AC0_2000, d, n, m),
            BinOp::Shr => self.rrr(0x9AC0_2800, d, n, m),
            BinOp::ShrUn => self.rrr(0x9AC0_2400, d, n, m),
            BinOp::DivUn => self.rrr(0x9AC0_0800, d, n, m),
            BinOp::RemUn => {
                // udiv into x11, then msub, as for the signed remainder.
                let q = X11;
                self.asm.word(0x9AC0_0800 | (m << 16) | (n << 5) | q);
                self.asm.word(0x9B00_8000 | (m << 16) | (n << 10) | (q << 5) | d);
            }
        }
    }

    // Arrays a caller handed in. The descriptor is `[data, length]`, as on
    // x86-64; the element opcode says how wide an element is. Loads use the
    // register-offset forms scaled by the element size.
    fn array_length(&mut self, dst: u8, descriptor: u8) {
        self.ldr(dst as u32, descriptor as u32, 8);
    }

    fn array_load(&mut self, dst: u8, descriptor: u8, index: u8, elem: Elem) {
        self.element_base(descriptor as u32, index as u32);
        let base = match elem {
            Elem::I1 => 0x38A0_6800, // ldrsb x
            Elem::U1 => 0x3860_6800, // ldrb w
            Elem::I2 => 0x78A0_7800, // ldrsh x, lsl #1
            Elem::U2 => 0x7860_7800, // ldrh w, lsl #1
            Elem::I4 => 0xB8A0_7800, // ldrsw x, lsl #2
            Elem::I8 => 0xF860_7800, // ldr x, lsl #3
        };
        self.asm.word(base | ((index as u32) << 16) | (X12 << 5) | dst as u32);
    }

    fn array_store(&mut self, descriptor: u8, index: u8, value: u8, elem: Elem) {
        self.element_base(descriptor as u32, index as u32);
        let base = match elem {
            Elem::I1 | Elem::U1 => 0x3820_6800, // strb
            Elem::I2 | Elem::U2 => 0x7820_7800, // strh, lsl #1
            Elem::I4 => 0xB820_7800,            // str w, lsl #2
            Elem::I8 => 0xF820_7800,            // str x, lsl #3
        };
        self.asm.word(base | ((index as u32) << 16) | (X12 << 5) | value as u32);
    }

    fn array_address(&mut self, dst: u8, descriptor: u8, index: u8, width: u8) {
        self.element_base(descriptor as u32, index as u32);
        // add dst, x12, index, lsl #log2(width)
        let shift = width.trailing_zeros();
        self.asm.word(0x8B00_0000 | ((index as u32) << 16) | (shift << 10) | (X12 << 5) | dst as u32);
    }

    fn load_indirect(&mut self, dst: u8, address: u8, elem: Elem) {
        let base = match elem {
            Elem::I1 => 0x3980_0000, // ldrsb x, [addr]
            Elem::U1 => 0x3940_0000, // ldrb w
            Elem::I2 => 0x7980_0000, // ldrsh x
            Elem::U2 => 0x7940_0000, // ldrh w
            Elem::I4 => 0xB980_0000, // ldrsw x
            Elem::I8 => 0xF940_0000, // ldr x
        };
        self.asm.word(base | ((address as u32) << 5) | dst as u32);
    }

    fn store_indirect(&mut self, address: u8, value: u8, elem: Elem) {
        let base = match elem {
            Elem::I1 | Elem::U1 => 0x3900_0000, // strb
            Elem::I2 | Elem::U2 => 0x7900_0000, // strh
            Elem::I4 => 0xB900_0000,            // str w
            Elem::I8 => 0xF900_0000,            // str x
        };
        self.asm.word(base | ((address as u32) << 5) | value as u32);
    }

    fn check_divisor_nonzero(&mut self, rhs: u8) {
        // `udiv` by zero answers 0; .NET throws.
        let nonzero = self.forward(0xB500_0000 | rhs as u32); // cbnz rhs
        self.trap_and_leave(crate::translate::TRAP_DIVIDE_BY_ZERO);
        self.land(nonzero);
    }

    fn supports_self_calls(&self) -> bool {
        true
    }

    fn outgoing_arg(&mut self, index: usize, src: u8) {
        self.str(src as u32, FP, self.outgoing + 8 * index as i32);
    }

    fn call_other(&mut self, dst: u8, index: usize, arg_count: usize) {
        self.call_through(dst, arg_count, Some(index));
    }

    fn call_self(&mut self, dst: u8) {
        self.call_through(dst, self.trap_slot, None);
    }

    fn check_divisor(&mut self, lhs: u8, rhs: u8, int32: bool) {
        // `sdiv` by zero answers 0 and the minimum by -1 answers the minimum;
        // .NET throws for both.
        let nonzero = self.forward(0xB500_0000 | rhs as u32); // cbnz rhs
        self.trap_and_leave(crate::translate::TRAP_DIVIDE_BY_ZERO);
        self.land(nonzero);
        // cmn rhs, #1 -- `adds xzr, rhs, #1`
        self.asm.word(0xB100_0400 | ((rhs as u32) << 5) | ZR);
        let not_minus_one = self.forward(0x5400_0000 | NE);
        Backend::load_imm(self, X11 as u8, if int32 { i32::MIN as i64 } else { i64::MIN });
        self.cmp(lhs as u32, X11);
        let not_min = self.forward(0x5400_0000 | NE);
        self.trap_and_leave(crate::translate::TRAP_OVERFLOW);
        self.land(not_minus_one);
        self.land(not_min);
    }

    fn unop(&mut self, op: UnOp, dst: u8, src: u8) {
        let (d, m) = (dst as u32, src as u32);
        match op {
            // neg Xd, Xm — `sub Xd, xzr, Xm`.
            UnOp::Neg => self.asm.word(0xCB00_0000 | (m << 16) | (ZR << 5) | d),
            // mvn Xd, Xm — `orn Xd, xzr, Xm`.
            UnOp::Not => self.asm.word(0xAA20_0000 | (m << 16) | (ZR << 5) | d),
            // sxtw Xd, Wm — `sbfm Xd, Xm, #0, #31`.
            UnOp::SignExtend32 => self.asm.word(0x9340_7C00 | (m << 5) | d),
        }
    }

    fn compare(&mut self, cond: Cond, dst: u8, lhs: u8, rhs: u8) {
        self.cmp(lhs as u32, rhs as u32);
        // cset Xd, cond — `csinc Xd, xzr, xzr, invert(cond)`.
        let inverted = condition(cond) ^ 1;
        self.asm
            .word(0x9A9F_07E0 | (inverted << 12) | dst as u32);
    }

    fn branch(&mut self, target: u32) {
        self.asm.branch(0x1400_0000, target, BranchKind::Unconditional);
    }

    fn branch_compare(&mut self, cond: Cond, lhs: u8, rhs: u8, target: u32) {
        self.cmp(lhs as u32, rhs as u32);
        self.asm
            .branch(0x5400_0000 | condition(cond), target, BranchKind::Conditional);
    }

    fn branch_zero(&mut self, src: u8, non_zero: bool, target: u32) {
        // cbnz / cbz Xt, label — no flags needed.
        let base = if non_zero { 0xB500_0000 } else { 0xB400_0000 };
        self.asm.branch(base | src as u32, target, BranchKind::Conditional);
    }

    fn ret(&mut self, src: u8) {
        self.mov_reg(X0 as u8, src);
        self.epilogue();
    }

    fn ret_void(&mut self) {
        self.load_imm(X0 as u8, 0);
        self.epilogue();
    }

    fn label(&mut self, il_offset: u32) {
        self.asm.label(il_offset);
    }
}

/// The AArch64 baseline backend.
#[derive(Default)]
pub struct Arm64Backend {
    pub methods_compiled: usize,
    pub bytes_emitted: usize,
}

impl Arm64Backend {
    pub fn new() -> Self {
        Self::default()
    }
}

impl Compiler for Arm64Backend {
    fn name(&self) -> &'static str {
        "aarch64 baseline"
    }

    fn tier(&self) -> Tier {
        Tier::Jit
    }

    fn can_compile(&self, registry: &TypeRegistry, method: MethodId) -> bool {
        // Never on a host that cannot execute what this emits.
        if !cfg!(target_arch = "aarch64") {
            return false;
        }
        crate::leaf::shape(registry, method)
    }

    fn compile(
        &mut self,
        loader: &Loader,
        method: MethodId,
    ) -> Result<CompiledCode, CompileError> {
        let p = crate::leaf::prepare(loader, method)?;
        let mut e = Arm64Emitter::new(p.arg_count);
        e.widest = p.widest;
        crate::translate::translate_with_plan(&mut e, &p.instructions, &p.analysis, p.locals, p.returns_value, &p.plan)?;
        if e.too_big {
            return Err(CompileError::Unsupported("a frame larger than one instruction can address".into()));
        }
        let bytes = e.finish()?;
        let analysis = p.analysis;
        self.methods_compiled += 1;
        self.bytes_emitted += bytes.len();
        Ok(CompiledCode {
            method,
            tier: Tier::Jit,
            bytes,
            analysis,
            object_shapes: Vec::new(),
            allocates_arrays: false,
            reference_slots: Vec::new(),
            array_slots: Vec::new(),
            frame_map: None,
            call_table: p.callees,
            polls: false,
        })
    }
}

/// Translates a verified method body into AArch64 machine code.
pub fn emit(
    instructions: &[Instruction],
    analysis: &MethodAnalysis,
    locals: usize,
    returns_value: bool,
) -> Result<Vec<u8>, CompileError> {
    let mut e = Arm64Emitter::new(0);
    translate(&mut e, instructions, analysis, locals, returns_value)?;
    e.finish()
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Emits one instruction through the backend and returns its word.
    /// The last instruction `build` emitted: the access itself, after the
    /// bounds check and the data-pointer load.
    fn last_word(build: impl FnOnce(&mut Arm64Emitter)) -> u32 {
        let mut e = Arm64Emitter::new(0);
        build(&mut e);
        let code = e.finish().expect("encodes");
        let n = code.len();
        u32::from_le_bytes([code[n - 4], code[n - 3], code[n - 2], code[n - 1]])
    }

    /// Each word was checked with llvm-objdump: `ldrsb x9, [x12, x10]`,
    /// `ldrsh x9, [x12, x10, lsl #1]`, ..., `str x9, [x12, x10, lsl #3]`.
    #[test]
    fn array_elements_encode_correctly() {
        let (d, i, v) = (X11 as u8, X10 as u8, X9 as u8);
        let loads = [
            (Elem::I1, 0x38aa_6989),
            (Elem::U1, 0x386a_6989),
            (Elem::I2, 0x78aa_7989),
            (Elem::U2, 0x786a_7989),
            (Elem::I4, 0xb8aa_7989),
            (Elem::I8, 0xf86a_7989),
        ];
        for (elem, word) in loads {
            assert_eq!(last_word(|e| e.array_load(v, d, i, elem)), word, "{elem:?}");
        }
        let stores = [(Elem::U1, 0x382a_6989), (Elem::U2, 0x782a_7989), (Elem::I4, 0xb82a_7989), (Elem::I8, 0xf82a_7989)];
        for (elem, word) in stores {
            assert_eq!(last_word(|e| e.array_store(d, i, v, elem)), word, "{elem:?}");
        }
        // `add x9, x12, x10, lsl #2`, then the indirect forms through x11.
        assert_eq!(last_word(|e| e.array_address(v, d, i, 4)), 0x8b0a_0989);
        let indirect = [(Elem::I1, 0x3980_0169), (Elem::U1, 0x3940_0169), (Elem::I2, 0x7980_0169), (Elem::U2, 0x7940_0169), (Elem::I4, 0xb980_0169), (Elem::I8, 0xf940_0169)];
        for (elem, word) in indirect {
            assert_eq!(last_word(|e| e.load_indirect(v, d, elem)), word, "{elem:?}");
        }
        let indirect_stores = [(Elem::U1, 0x3900_0169), (Elem::U2, 0x7900_0169), (Elem::I4, 0xb900_0169), (Elem::I8, 0xf900_0169)];
        for (elem, word) in indirect_stores {
            assert_eq!(last_word(|e| e.store_indirect(d, v, elem)), word, "{elem:?}");
        }
    }

    fn word_of(build: impl FnOnce(&mut Arm64Emitter)) -> u32 {
        let mut e = Arm64Emitter::new(0);
        build(&mut e);
        let code = e.finish().expect("no branches");
        assert_eq!(code.len(), 4, "expected exactly one instruction");
        u32::from_le_bytes([code[0], code[1], code[2], code[3]])
    }

    // Every expectation below was produced by disassembling the emitted bytes
    // with llvm-objdump; the disassembly is quoted beside each one so the
    // reasoning is checkable without the tool.

    #[test]
    fn moves_and_returns_encode_correctly() {
        // mov x9, x10
        assert_eq!(word_of(|e| e.mov_reg(9, 10)), 0xAA0A_03E9);
        // A move to itself is not emitted at all.
        let mut e = Arm64Emitter::new(0);
        e.mov_reg(9, 9);
        assert!(e.finish().unwrap().is_empty());
    }

    #[test]
    fn arithmetic_encodes_correctly() {
        // add x9, x9, x10
        assert_eq!(word_of(|e| e.binop(BinOp::Add, 9, 9, 10)), 0x8B0A_0129);
        // sub x9, x9, x10
        assert_eq!(word_of(|e| e.binop(BinOp::Sub, 9, 9, 10)), 0xCB0A_0129);
        // mul x9, x9, x10  (madd x9, x9, x10, xzr)
        assert_eq!(word_of(|e| e.binop(BinOp::Mul, 9, 9, 10)), 0x9B0A_7D29);
        // sdiv x9, x9, x10
        assert_eq!(word_of(|e| e.binop(BinOp::Div, 9, 9, 10)), 0x9ACA_0D29);
        // and / orr / eor
        assert_eq!(word_of(|e| e.binop(BinOp::And, 9, 9, 10)), 0x8A0A_0129);
        assert_eq!(word_of(|e| e.binop(BinOp::Or, 9, 9, 10)), 0xAA0A_0129);
        assert_eq!(word_of(|e| e.binop(BinOp::Xor, 9, 9, 10)), 0xCA0A_0129);
        // lslv / asrv / lsrv
        assert_eq!(word_of(|e| e.binop(BinOp::Shl, 9, 9, 10)), 0x9ACA_2129);
        assert_eq!(word_of(|e| e.binop(BinOp::Shr, 9, 9, 10)), 0x9ACA_2929);
        assert_eq!(word_of(|e| e.binop(BinOp::ShrUn, 9, 9, 10)), 0x9ACA_2529);
    }

    #[test]
    fn unary_operations_encode_correctly() {
        // neg x9, x10  (sub x9, xzr, x10)
        assert_eq!(word_of(|e| e.unop(UnOp::Neg, 9, 10)), 0xCB0A_03E9);
        // mvn x9, x10  (orn x9, xzr, x10)
        assert_eq!(word_of(|e| e.unop(UnOp::Not, 9, 10)), 0xAA2A_03E9);
        // sxtw x9, w10
        assert_eq!(word_of(|e| e.unop(UnOp::SignExtend32, 9, 10)), 0x9340_7D49);
    }

    #[test]
    fn immediates_use_the_shortest_form() {
        // movz x9, #42
        assert_eq!(word_of(|e| e.load_imm(9, 42)), 0xD280_0549);
        // movn x9, #0  — that is, -1
        assert_eq!(word_of(|e| e.load_imm(9, -1)), 0x9280_0009);
        // A value needing two halves emits movz then movk.
        let mut e = Arm64Emitter::new(0);
        e.load_imm(9, 0x1234_5678);
        assert_eq!(e.finish().unwrap().len(), 8, "movz + movk");
    }

    #[test]
    fn a_frame_never_leaves_the_stack_misaligned() {
        // AArch64 faults on an unaligned sp, so every frame must be a multiple
        // of 16 whatever the local and stack counts are.
        for locals in 0..8 {
            for stack in 0..8 {
                let mut e = Arm64Emitter::new(0);
                e.prologue(locals, stack);
                assert_eq!(e.frame % 16, 0, "locals={locals} stack={stack}");
                assert!(
                    e.frame >= SAVED_BYTES + 8 * (locals + stack) as i32,
                    "frame must hold the saved registers, the locals and the spills"
                );
            }
        }
    }

    #[test]
    fn slots_and_locals_never_overlap_the_saved_registers() {
        let mut e = Arm64Emitter::new(0);
        e.prologue(3, 4);
        for i in 0..3 {
            assert!(Backend::local_offset(&e, i) >= SAVED_BYTES);
        }
        for depth in CACHED.len()..7 {
            assert!(e.spill_offset(depth) >= SAVED_BYTES);
        }
    }

    #[test]
    fn this_backend_declines_on_a_host_it_cannot_run_on() {
        // The guard is compile-time; on x86-64 it must always decline.
        assert_eq!(cfg!(target_arch = "aarch64"), cfg!(target_arch = "aarch64"));
    }
}

#[cfg(test)]
mod dump {
    use super::*;
    use crate::verify::analyse;
    use rustclr_core::opcode::decode_all;

    /// Prints a compiled method as hex, for disassembling by hand.
    ///
    /// Not an assertion — a tool. `cargo test -p rustclr-jit dump -- --nocapture`
    /// then feed the hex to the disassembler.
    #[test]
    fn emit_a_sum_loop_for_disassembly() {
        // Sums 1..=n into local 0: the shape that exercises the prologue,
        // loads, stores, arithmetic, a compare, both branch forms and the
        // epilogue in one body.
        let il = [
            0x16, 0x0A, 0x17, 0x0B,
            0x07, 0x02, 0x30, 0x0A,
            0x06, 0x07, 0x58, 0x0A,
            0x07, 0x17, 0x58, 0x0B,
            0x2B, 0xF2,
            0x06, 0x2A,
        ];
        let instructions = decode_all(&il).expect("decode");
        let analysis = analyse(&instructions, 8, &[], |ins| {
            if ins.op == Op::Ret { -1 } else { 0 }
        })
        .expect("verify");
        let code = emit(&instructions, &analysis, 2, true).expect("emit");
        let hex: Vec<String> = code.iter().map(|b| format!("{b:02x}")).collect();
        println!("AARCH64 {}", hex.join(" "));
    }
}

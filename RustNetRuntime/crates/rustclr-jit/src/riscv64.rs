//! A RISC-V (RV64I/M) baseline code generator.
//!
//! The same IL subset as the other two backends, driven by the same
//! [`crate::translate`] walk. Only the encoding is here.
//!
//! # Where it has run
//!
//! The development host is x86-64, so the unit tests here assert encodings
//! (checked by disassembling the emitted bytes). The code itself runs on
//! Buitenzorg's RISC-V kernel under qemu-system-riscv64 through [`crate::LeafTier`]: integer
//! arithmetic with `int` wrapping, division traps, recursion, calls between
//! compiled methods and the stack limit, checked against .NET's answers.
//! `can_compile` answers `false` off an RISC-V host.
//!
//! # Registers
//!
//! Fixed, not allocated. `t0`–`t2` are scratch, `s1` holds the argument
//! pointer, and `s2`/`s3` cache the two shallowest evaluation-stack slots. The
//! last three are callee-saved.
//!
//! # What RISC-V does not have
//!
//! No flags register, so a comparison is a `slt`/`sltu` producing 0 or 1
//! directly — which is exactly what `ceq` and friends want, and cheaper than
//! the compare-then-materialise dance x86 needs. There is also no `bgt`: the
//! greater-than branches are `blt` with the operands swapped, which the
//! assembler here does explicitly rather than pretending a pseudo-instruction
//! exists.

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

const ZERO: u32 = 0;
const RA: u32 = 1;
const SP: u32 = 2;
/// Scratch, caller-saved.
const T0: u32 = 5;
const T1: u32 = 6;
const T2: u32 = 7;
/// More scratch (`t3`, `t4`), used only inside one array access.
const T3: u32 = 28;
const T4: u32 = 29;
const FP: u32 = 8;
/// The argument pointer, callee-saved so it survives the body.
const ARGS: u32 = 9;
const A0: u32 = 10;
/// Evaluation-stack slots kept in registers, shallowest first. Callee-saved.
const CACHED: [u32; 2] = [18, 19];
/// The callee table (see [`crate::LeafTier`]): pairs of code address and that
/// callee's own table. `s4`, callee-saved.
const TABLE: u32 = 20;
/// The lowest stack address compiled recursion may reach. `s5`, callee-saved.
const LIMIT: u32 = 21;
const A1: u32 = 11;
const A2: u32 = 12;

/// Bytes of frame holding `ra`, `fp` and the five callee-saved registers.
const SAVED_BYTES: i32 = 56;

/// A buffer of 32-bit instructions with symbolic branch targets.
struct Assembler {
    code: Vec<u8>,
    fixups: Vec<(usize, u32, BranchKind)>,
    labels: HashMap<u32, usize>,
}

#[derive(Clone, Copy)]
enum BranchKind {
    /// `jal` — 20-bit signed, ±1 MB.
    Jump,
    /// `beq`/`bne`/`blt`/… — 12-bit signed, ±4 KB.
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
            let offset = destination as isize - at as isize;
            let existing = u32::from_le_bytes([
                self.code[at],
                self.code[at + 1],
                self.code[at + 2],
                self.code[at + 3],
            ]);
            let patched = match kind {
                BranchKind::Jump => {
                    if !(-(1 << 20)..(1 << 20)).contains(&offset) {
                        return Err(CompileError::Unsupported(
                            "method too large for a 20-bit jump".into(),
                        ));
                    }
                    existing | encode_j(offset as i32)
                }
                BranchKind::Conditional => {
                    if !(-(1 << 12)..(1 << 12)).contains(&offset) {
                        return Err(CompileError::Unsupported(
                            "method too large for a 12-bit conditional branch".into(),
                        ));
                    }
                    existing | encode_b(offset as i32)
                }
            };
            self.code[at..at + 4].copy_from_slice(&patched.to_le_bytes());
        }
        Ok(self.code)
    }
}

/// B-type immediate, which RISC-V scatters across the word.
///
/// `imm[12]` at bit 31, `imm[10:5]` at 30..25, `imm[4:1]` at 11..8 and
/// `imm[11]` at bit 7. Bit 0 is always zero and is not stored.
fn encode_b(offset: i32) -> u32 {
    let v = offset as u32;
    ((v >> 12) & 1) << 31
        | ((v >> 5) & 0x3F) << 25
        | ((v >> 1) & 0xF) << 8
        | ((v >> 11) & 1) << 7
}

/// J-type immediate: `imm[20]` at bit 31, `imm[10:1]` at 30..21, `imm[11]` at
/// bit 20 and `imm[19:12]` at 19..12.
fn encode_j(offset: i32) -> u32 {
    let v = offset as u32;
    ((v >> 20) & 1) << 31
        | ((v >> 1) & 0x3FF) << 21
        | ((v >> 11) & 1) << 20
        | ((v >> 12) & 0xFF) << 12
}

fn r_type(funct7: u32, rs2: u32, rs1: u32, funct3: u32, rd: u32, opcode: u32) -> u32 {
    (funct7 << 25) | (rs2 << 20) | (rs1 << 15) | (funct3 << 12) | (rd << 7) | opcode
}

fn i_type(imm: i32, rs1: u32, funct3: u32, rd: u32, opcode: u32) -> u32 {
    ((imm as u32 & 0xFFF) << 20) | (rs1 << 15) | (funct3 << 12) | (rd << 7) | opcode
}

fn s_type(imm: i32, rs2: u32, rs1: u32, funct3: u32, opcode: u32) -> u32 {
    let v = imm as u32;
    ((v >> 5) & 0x7F) << 25 | (rs2 << 20) | (rs1 << 15) | (funct3 << 12) | ((v & 0x1F) << 7)
        | opcode
}

/// The RISC-V side of [`translate`].
pub struct RiscVEmitter {
    asm: Assembler,
    locals: usize,
    frame: i32,
    /// The argument slot past the real arguments that a trap is reported in;
    /// see [`crate::LeafTier`].
    trap_slot: usize,
    /// Arguments of the widest call this body makes (0 = it calls nothing).
    widest: usize,
    /// Frame offset of the outgoing argument array.
    outgoing: i32,
    /// Whether the frame outgrew a 12-bit immediate.
    too_big: bool,
}

impl RiscVEmitter {
    fn new(trap_slot: usize) -> Self {
        Self { asm: Assembler::new(), locals: 0, frame: 0, trap_slot, widest: 0, outgoing: 0, too_big: false }
    }

    /// A conditional branch forward with `funct3`, patched by [`Self::land`].
    fn forward_b(&mut self, funct3: u32, rs1: u32, rs2: u32) -> usize {
        let at = self.asm.code.len();
        self.asm.word((rs2 << 20) | (rs1 << 15) | (funct3 << 12) | 0x63);
        at
    }

    /// See the AArch64 backend's `call_through`.
    fn call_through(&mut self, dst: u8, callee_args: usize, entry: Option<usize>) {
        let trap = self.outgoing + 8 * callee_args as i32;
        self.sd(ZERO, FP, trap);
        self.addi(A0, FP, self.outgoing);
        self.addi(A2, LIMIT, 0);
        match entry {
            None => {
                self.addi(A1, TABLE, 0);
                // jal ra, <this method's first instruction>
                let offset = -(self.asm.code.len() as i32);
                self.asm.word(encode_j(offset) | (RA << 7) | 0x6F);
            }
            Some(index) => {
                self.ld(A1, TABLE, (16 * index + 8) as i32);
                self.ld(T2, TABLE, (16 * index) as i32);
                // jalr ra, 0(t2)
                self.asm.word(i_type(0, T2, 0b000, RA, 0x67));
            }
        }
        self.ld(T2, FP, trap);
        let fine = self.forward_b(0b000, T2, ZERO); // beqz t2
        self.sd(T2, ARGS, (self.trap_slot * 8) as i32);
        self.addi(A0, ZERO, 0);
        Backend::epilogue(self);
        self.land(fine);
        self.mov_reg(dst, A0 as u8);
    }

    /// `bne rs1, rs2` forward inside one instruction's expansion, patched by
    /// [`Self::land`].
    fn forward_bne(&mut self, rs1: u32, rs2: u32) -> usize {
        let at = self.asm.code.len();
        self.asm.word((rs2 << 20) | (rs1 << 15) | (0b001 << 12) | 0x63);
        at
    }

    fn land(&mut self, at: usize) {
        let offset = (self.asm.code.len() - at) as i32;
        let mut w = u32::from_le_bytes([self.asm.code[at], self.asm.code[at + 1], self.asm.code[at + 2], self.asm.code[at + 3]]);
        w |= encode_b(offset);
        self.asm.code[at..at + 4].copy_from_slice(&w.to_le_bytes());
    }

    /// Writes `code` to the trap slot and returns; the tier raises the exception.
    fn trap_and_leave(&mut self, code: i64) {
        Backend::load_imm(self, T2 as u8, code);
        self.sd(T2, ARGS, (self.trap_slot * 8) as i32);
        self.addi(A0, ZERO, 0);
        Backend::epilogue(self);
    }

    fn finish(self) -> Result<Vec<u8>, CompileError> {
        self.asm.finish()
    }

    /// `ld rd, offset(rs1)`.
    fn ld(&mut self, rd: u32, rs1: u32, offset: i32) {
        self.asm.word(i_type(offset, rs1, 0b011, rd, 0x03));
    }

    /// `sd rs2, offset(rs1)`.
    fn sd(&mut self, rs2: u32, rs1: u32, offset: i32) {
        self.asm.word(s_type(offset, rs2, rs1, 0b011, 0x23));
    }

    /// Traps with IndexOutOfRange unless `index` is below the descriptor's
    /// length (unsigned, so a negative index fails too), then leaves the
    /// element's address in t3.
    fn element_address(&mut self, descriptor: u32, index: u32, shift: u32) {
        self.ld(T3, descriptor, 8);
        let inside = self.forward_b(0b110, index, T3); // bltu
        self.trap_and_leave(1);
        self.land(inside);
        self.ld(T3, descriptor, 0);
        // slli t4, index, shift; add t3, t3, t4
        self.asm.word(i_type(shift as i32, index, 0b001, T4, 0x13));
        self.asm.word(r_type(0, T4, T3, 0b000, T3, 0x33));
    }

    /// `addi rd, rs1, imm`.
    fn addi(&mut self, rd: u32, rs1: u32, imm: i32) {
        self.asm.word(i_type(imm, rs1, 0b000, rd, 0x13));
    }

    /// `slt` / `sltu rd, rs1, rs2`.
    fn slt(&mut self, rd: u32, rs1: u32, rs2: u32, unsigned: bool) {
        let funct3 = if unsigned { 0b011 } else { 0b010 };
        self.asm.word(r_type(0, rs2, rs1, funct3, rd, 0x33));
    }

    /// `xori rd, rs1, 1` — flips a 0/1 result.
    fn flip(&mut self, rd: u32) {
        self.asm.word(i_type(1, rd, 0b100, rd, 0x13));
    }
}

impl Backend for RiscVEmitter {
    fn temp(&self, which: usize) -> u8 {
        (match which {
            0 => T0,
            1 => T1,
            _ => T2,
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

        // The RISC-V ABI wants a 16-byte aligned stack pointer. The outgoing
        // array holds the widest callee's arguments plus its trap slot.
        self.outgoing = SAVED_BYTES + 8 * (locals + max_stack) as i32;
        let outgoing_words = if self.widest > 0 { self.widest + 1 } else { 0 };
        let total = self.outgoing + 8 * outgoing_words as i32;
        self.frame = (total + 15) & !15;
        if self.frame > 2032 {
            self.too_big = true;
        }

        self.addi(SP, SP, -self.frame);
        self.sd(RA, SP, 0);
        self.sd(FP, SP, 8);
        self.sd(ARGS, SP, 16);
        self.sd(CACHED[0], SP, 24);
        self.sd(CACHED[1], SP, 32);
        self.sd(TABLE, SP, 40);
        self.sd(LIMIT, SP, 48);
        // mv fp, sp
        self.addi(FP, SP, 0);
        // a0 = the argument array, a1 = the callee table, a2 = the stack limit.
        self.addi(ARGS, A0, 0);
        self.addi(TABLE, A1, 0);
        self.addi(LIMIT, A2, 0);
        // A body that calls can recurse: past the limit, raise
        // StackOverflowException rather than run off the thread's stack.
        if self.widest > 0 {
            let fine = self.forward_b(0b111, SP, LIMIT); // bgeu sp, s5
            self.trap_and_leave(crate::leaf::TRAP_STACK_OVERFLOW);
            self.land(fine);
        }

        // `init_locals` semantics: every local starts at zero. `x0` reads as
        // zero, so no register has to be set up first.
        for i in 0..locals {
            let off = Backend::local_offset(self, i);
            self.sd(ZERO, FP, off);
        }
    }

    fn epilogue(&mut self) {
        self.ld(RA, SP, 0);
        self.ld(FP, SP, 8);
        self.ld(ARGS, SP, 16);
        self.ld(CACHED[0], SP, 24);
        self.ld(CACHED[1], SP, 32);
        self.ld(TABLE, SP, 40);
        self.ld(LIMIT, SP, 48);
        self.addi(SP, SP, self.frame);
        // ret — `jalr x0, 0(ra)`.
        self.asm.word(i_type(0, RA, 0b000, ZERO, 0x67));
    }

    fn mov_reg(&mut self, dst: u8, src: u8) {
        if dst == src {
            return;
        }
        self.addi(dst as u32, src as u32, 0);
    }

    fn load_imm(&mut self, dst: u8, value: i64) {
        let dst = dst as u32;
        // A 12-bit signed value is one `addi` from zero.
        if (-2048..2048).contains(&value) {
            self.addi(dst, ZERO, value as i32);
            return;
        }
        // A 32-bit signed value is `lui` plus `addi`, with the `lui` half
        // adjusted because the `addi` immediate is signed.
        if let Ok(v) = i32::try_from(value) {
            let upper = ((v as u32).wrapping_add(0x800) >> 12) & 0xFFFFF;
            let lower = v - ((upper << 12) as i32);
            self.asm.word((upper << 12) | (dst << 7) | 0x37); // lui
            if lower != 0 {
                self.asm.word(i_type(lower, dst, 0b000, dst, 0x1B)); // addiw
            }
            return;
        }
        // Anything wider: the value without its low 12 bits (sign-extended,
        // as `addi` will add them back), loaded the same way, shifted up by
        // 12, then the low 12 bits added. No scratch register: `dst` may be
        // any of the temporaries, t2 included.
        let low = (value << 52) >> 52;
        let high = (value - low) >> 12;
        Backend::load_imm(self, dst as u8, high);
        self.asm.word(i_type(12, dst, 0b001, dst, 0x13)); // slli dst, dst, 12
        if low != 0 {
            self.addi(dst, dst, low as i32);
        }
    }

    fn load_frame(&mut self, dst: u8, offset: i32) {
        self.ld(dst as u32, FP, offset);
    }

    fn store_frame(&mut self, offset: i32, src: u8) {
        self.sd(src as u32, FP, offset);
    }

    fn load_arg(&mut self, dst: u8, index: usize) {
        self.ld(dst as u32, ARGS, (index * 8) as i32);
    }

    fn store_arg(&mut self, index: usize, src: u8) {
        self.sd(src as u32, ARGS, (index * 8) as i32);
    }

    fn binop(&mut self, op: BinOp, dst: u8, lhs: u8, rhs: u8) {
        let (d, n, m) = (dst as u32, lhs as u32, rhs as u32);
        // (funct7, funct3) — the M extension supplies mul/div/rem at funct7 = 1.
        let (funct7, funct3) = match op {
            BinOp::Add => (0, 0b000),
            BinOp::Sub => (0x20, 0b000),
            BinOp::Mul => (1, 0b000),
            BinOp::Div => (1, 0b100),
            BinOp::Rem => (1, 0b110),
            BinOp::And => (0, 0b111),
            BinOp::Or => (0, 0b110),
            BinOp::Xor => (0, 0b100),
            BinOp::Shl => (0, 0b001),
            BinOp::Shr => (0x20, 0b101),
            BinOp::ShrUn => (0, 0b101),
            BinOp::DivUn => (1, 0b101),
            BinOp::RemUn => (1, 0b111),
        };
        self.asm.word(r_type(funct7, m, n, funct3, d, 0x33));
    }

    fn supports_self_calls(&self) -> bool {
        true
    }

    fn outgoing_arg(&mut self, index: usize, src: u8) {
        self.sd(src as u32, FP, self.outgoing + 8 * index as i32);
    }

    fn call_other(&mut self, dst: u8, index: usize, arg_count: usize) {
        self.call_through(dst, arg_count, Some(index));
    }

    fn call_self(&mut self, dst: u8) {
        self.call_through(dst, self.trap_slot, None);
    }

    // Arrays a caller handed in: descriptor `[data, length]`, element width
    // from the opcode.
    fn array_length(&mut self, dst: u8, descriptor: u8) {
        self.ld(dst as u32, descriptor as u32, 8);
    }

    fn array_load(&mut self, dst: u8, descriptor: u8, index: u8, elem: Elem) {
        let (shift, funct3) = match elem {
            Elem::I1 => (0, 0b000), // lb
            Elem::U1 => (0, 0b100), // lbu
            Elem::I2 => (1, 0b001), // lh
            Elem::U2 => (1, 0b101), // lhu
            Elem::I4 => (2, 0b010), // lw
            Elem::I8 => (3, 0b011), // ld
        };
        self.element_address(descriptor as u32, index as u32, shift);
        self.asm.word(i_type(0, T3, funct3, dst as u32, 0x03));
    }

    fn array_store(&mut self, descriptor: u8, index: u8, value: u8, elem: Elem) {
        let (shift, funct3) = match elem {
            Elem::I1 | Elem::U1 => (0, 0b000), // sb
            Elem::I2 | Elem::U2 => (1, 0b001), // sh
            Elem::I4 => (2, 0b010),            // sw
            Elem::I8 => (3, 0b011),            // sd
        };
        self.element_address(descriptor as u32, index as u32, shift);
        self.asm.word(s_type(0, value as u32, T3, funct3, 0x23));
    }

    fn array_address(&mut self, dst: u8, descriptor: u8, index: u8, width: u8) {
        self.element_address(descriptor as u32, index as u32, width.trailing_zeros());
        self.addi(dst as u32, T3, 0);
    }

    fn load_indirect(&mut self, dst: u8, address: u8, elem: Elem) {
        let funct3 = match elem {
            Elem::I1 => 0b000,
            Elem::U1 => 0b100,
            Elem::I2 => 0b001,
            Elem::U2 => 0b101,
            Elem::I4 => 0b010,
            Elem::I8 => 0b011,
        };
        self.asm.word(i_type(0, address as u32, funct3, dst as u32, 0x03));
    }

    fn store_indirect(&mut self, address: u8, value: u8, elem: Elem) {
        let funct3 = match elem {
            Elem::I1 | Elem::U1 => 0b000,
            Elem::I2 | Elem::U2 => 0b001,
            Elem::I4 => 0b010,
            Elem::I8 => 0b011,
        };
        self.asm.word(s_type(0, value as u32, address as u32, funct3, 0x23));
    }

    fn check_divisor_nonzero(&mut self, rhs: u8) {
        // `divu` by zero answers all ones; .NET throws.
        let nonzero = self.forward_bne(rhs as u32, ZERO);
        self.trap_and_leave(crate::translate::TRAP_DIVIDE_BY_ZERO);
        self.land(nonzero);
    }

    fn check_divisor(&mut self, lhs: u8, rhs: u8, int32: bool) {
        // `div` by zero answers -1 and the minimum by -1 answers the minimum;
        // .NET throws for both.
        let nonzero = self.forward_bne(rhs as u32, ZERO);
        self.trap_and_leave(crate::translate::TRAP_DIVIDE_BY_ZERO);
        self.land(nonzero);
        self.addi(T2, ZERO, -1);
        let not_minus_one = self.forward_bne(rhs as u32, T2);
        Backend::load_imm(self, T2 as u8, if int32 { i32::MIN as i64 } else { i64::MIN });
        let not_min = self.forward_bne(lhs as u32, T2);
        self.trap_and_leave(crate::translate::TRAP_OVERFLOW);
        self.land(not_minus_one);
        self.land(not_min);
    }

    fn unop(&mut self, op: UnOp, dst: u8, src: u8) {
        let (d, m) = (dst as u32, src as u32);
        match op {
            // neg rd, rs — `sub rd, x0, rs`.
            UnOp::Neg => self.asm.word(r_type(0x20, m, ZERO, 0b000, d, 0x33)),
            // not rd, rs — `xori rd, rs, -1`.
            UnOp::Not => self.asm.word(i_type(-1, m, 0b100, d, 0x13)),
            // sext.w rd, rs — `addiw rd, rs, 0`.
            UnOp::SignExtend32 => self.asm.word(i_type(0, m, 0b000, d, 0x1B)),
        }
    }

    fn compare(&mut self, cond: Cond, dst: u8, lhs: u8, rhs: u8) {
        let (d, n, m) = (dst as u32, lhs as u32, rhs as u32);
        // No flags register: `slt` yields the 0 or 1 the IL wants directly.
        match cond {
            Cond::Equal => {
                self.asm.word(r_type(0x20, m, n, 0b000, d, 0x33)); // sub
                self.asm.word(i_type(1, d, 0b011, d, 0x13)); // sltiu d, d, 1
            }
            Cond::NotEqual => {
                self.asm.word(r_type(0x20, m, n, 0b000, d, 0x33)); // sub
                self.slt(d, ZERO, d, true); // snez
            }
            Cond::Less => self.slt(d, n, m, false),
            Cond::Greater => self.slt(d, m, n, false),
            Cond::LessOrEqual => {
                self.slt(d, m, n, false);
                self.flip(d);
            }
            Cond::GreaterOrEqual => {
                self.slt(d, n, m, false);
                self.flip(d);
            }
            Cond::Below => self.slt(d, n, m, true),
            Cond::Above => self.slt(d, m, n, true),
            Cond::BelowOrEqual => {
                self.slt(d, m, n, true);
                self.flip(d);
            }
            Cond::AboveOrEqual => {
                self.slt(d, n, m, true);
                self.flip(d);
            }
        }
    }

    fn branch(&mut self, target: u32) {
        // j label — `jal x0, offset`.
        self.asm.branch(ZERO << 7 | 0x6F, target, BranchKind::Jump);
    }

    fn branch_compare(&mut self, cond: Cond, lhs: u8, rhs: u8, target: u32) {
        let (n, m) = (lhs as u32, rhs as u32);
        // RISC-V has no `bgt`/`ble`: those are the `blt`/`bge` forms with the
        // operands swapped, done explicitly here.
        let (funct3, rs1, rs2) = match cond {
            Cond::Equal => (0b000, n, m),
            Cond::NotEqual => (0b001, n, m),
            Cond::Less => (0b100, n, m),
            Cond::GreaterOrEqual => (0b101, n, m),
            Cond::Greater => (0b100, m, n),
            Cond::LessOrEqual => (0b101, m, n),
            Cond::Below => (0b110, n, m),
            Cond::AboveOrEqual => (0b111, n, m),
            Cond::Above => (0b110, m, n),
            Cond::BelowOrEqual => (0b111, m, n),
        };
        let word = (rs2 << 20) | (rs1 << 15) | (funct3 << 12) | 0x63;
        self.asm.branch(word, target, BranchKind::Conditional);
    }

    fn branch_zero(&mut self, src: u8, non_zero: bool, target: u32) {
        // beqz / bnez rs, label — compare against x0.
        let funct3 = if non_zero { 0b001 } else { 0b000 };
        let word = (ZERO << 20) | ((src as u32) << 15) | (funct3 << 12) | 0x63;
        self.asm.branch(word, target, BranchKind::Conditional);
    }

    fn ret(&mut self, src: u8) {
        self.mov_reg(A0 as u8, src);
        self.epilogue();
    }

    fn ret_void(&mut self) {
        self.addi(A0, ZERO, 0);
        self.epilogue();
    }

    fn label(&mut self, il_offset: u32) {
        self.asm.label(il_offset);
    }
}

/// The RISC-V baseline backend.
#[derive(Default)]
pub struct RiscVBackend {
    pub methods_compiled: usize,
    pub bytes_emitted: usize,
}

impl RiscVBackend {
    pub fn new() -> Self {
        Self::default()
    }
}

impl Compiler for RiscVBackend {
    fn name(&self) -> &'static str {
        "riscv64 baseline"
    }

    fn tier(&self) -> Tier {
        Tier::Jit
    }

    fn can_compile(&self, registry: &TypeRegistry, method: MethodId) -> bool {
        // Never on a host that cannot execute what this emits. RV32 is excluded
        // too: the slot model is 64-bit throughout.
        if !cfg!(target_arch = "riscv64") {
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
        let mut e = RiscVEmitter::new(p.arg_count);
        e.widest = p.widest;
        crate::translate::translate_with_plan(&mut e, &p.instructions, &p.analysis, p.locals, p.returns_value, &p.plan)?;
        if e.too_big {
            return Err(CompileError::Unsupported("a frame larger than a 12-bit immediate".into()));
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

/// Translates a verified method body into RISC-V machine code.
pub fn emit(
    instructions: &[Instruction],
    analysis: &MethodAnalysis,
    locals: usize,
    returns_value: bool,
) -> Result<Vec<u8>, CompileError> {
    let mut e = RiscVEmitter::new(0);
    translate(&mut e, instructions, analysis, locals, returns_value)?;
    e.finish()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn last_words(build: impl FnOnce(&mut RiscVEmitter), n: usize) -> Vec<u32> {
        let mut e = RiscVEmitter::new(0);
        build(&mut e);
        let code = e.finish().expect("encodes");
        code[code.len() - 4 * n..].chunks(4).map(|c| u32::from_le_bytes([c[0], c[1], c[2], c[3]])).collect()
    }

    /// Checked with llvm-objdump: `slli t4, t1, 3; add t3, t3, t4; ld t0, 0(t3)`
    /// and the other widths.
    #[test]
    fn array_elements_encode_correctly() {
        let (d, i) = (T2 as u8, T1 as u8);
        assert_eq!(
            last_words(|e| e.array_load(T0 as u8, d, i, Elem::I8), 3),
            vec![0x0033_1e93, 0x01de_0e33, 0x000e_3283]
        );
        let loads = [(Elem::I1, 0x000e_0283), (Elem::U1, 0x000e_4283), (Elem::I2, 0x000e_1283), (Elem::U2, 0x000e_5283), (Elem::I4, 0x000e_2283)];
        for (elem, word) in loads {
            assert_eq!(last_words(|e| e.array_load(T0 as u8, d, i, elem), 1), vec![word], "{elem:?}");
        }
        let stores = [(Elem::U1, 0x007e_0023), (Elem::U2, 0x007e_1023), (Elem::I4, 0x007e_2023), (Elem::I8, 0x007e_3023)];
        for (elem, word) in stores {
            assert_eq!(last_words(|e| e.array_store(T0 as u8, i, T2 as u8, elem), 1), vec![word], "{elem:?}");
        }
    }

    fn word_of(build: impl FnOnce(&mut RiscVEmitter)) -> u32 {
        let mut e = RiscVEmitter::new(0);
        build(&mut e);
        let code = e.finish().expect("no branches");
        assert_eq!(code.len(), 4, "expected exactly one instruction");
        u32::from_le_bytes([code[0], code[1], code[2], code[3]])
    }

    // Every expectation below was produced by disassembling the emitted bytes
    // with llvm-objdump; the disassembly is quoted beside each one.

    #[test]
    fn arithmetic_encodes_correctly() {
        // add t0, t0, t1
        assert_eq!(word_of(|e| e.binop(BinOp::Add, 5, 5, 6)), 0x0062_82B3);
        // sub t0, t0, t1
        assert_eq!(word_of(|e| e.binop(BinOp::Sub, 5, 5, 6)), 0x4062_82B3);
        // mul t0, t0, t1
        assert_eq!(word_of(|e| e.binop(BinOp::Mul, 5, 5, 6)), 0x0262_82B3);
        // div t0, t0, t1
        assert_eq!(word_of(|e| e.binop(BinOp::Div, 5, 5, 6)), 0x0262_C2B3);
        // rem t0, t0, t1
        assert_eq!(word_of(|e| e.binop(BinOp::Rem, 5, 5, 6)), 0x0262_E2B3);
        // and / or / xor
        assert_eq!(word_of(|e| e.binop(BinOp::And, 5, 5, 6)), 0x0062_F2B3);
        assert_eq!(word_of(|e| e.binop(BinOp::Or, 5, 5, 6)), 0x0062_E2B3);
        assert_eq!(word_of(|e| e.binop(BinOp::Xor, 5, 5, 6)), 0x0062_C2B3);
        // sll / sra / srl
        assert_eq!(word_of(|e| e.binop(BinOp::Shl, 5, 5, 6)), 0x0062_92B3);
        assert_eq!(word_of(|e| e.binop(BinOp::Shr, 5, 5, 6)), 0x4062_D2B3);
        assert_eq!(word_of(|e| e.binop(BinOp::ShrUn, 5, 5, 6)), 0x0062_D2B3);
    }

    #[test]
    fn unary_operations_encode_correctly() {
        // neg t0, t1  (sub t0, x0, t1)
        assert_eq!(word_of(|e| e.unop(UnOp::Neg, 5, 6)), 0x4060_02B3);
        // not t0, t1  (xori t0, t1, -1)
        assert_eq!(word_of(|e| e.unop(UnOp::Not, 5, 6)), 0xFFF3_4293);
        // sext.w t0, t1  (addiw t0, t1, 0)
        assert_eq!(word_of(|e| e.unop(UnOp::SignExtend32, 5, 6)), 0x0003_029B);
    }

    #[test]
    fn small_immediates_are_a_single_addi() {
        // li t0, 42  (addi t0, x0, 42)
        assert_eq!(word_of(|e| e.load_imm(5, 42)), 0x02A0_0293);
        // li t0, -1
        assert_eq!(word_of(|e| e.load_imm(5, -1)), 0xFFF0_0293);
        // A 32-bit value needs lui + addiw.
        let mut e = RiscVEmitter::new(0);
        e.load_imm(5, 0x1234_5678);
        assert_eq!(e.finish().unwrap().len(), 8, "lui + addiw");
    }

    /// A 64-bit constant, rebuilt by interpreting the emitted `lui`/`addiw`/
    /// `addi`/`slli` words -- including with t2 (x7) as the destination, the
    /// temporary the old version clobbered as its own scratch.
    #[test]
    fn wide_constants_rebuild_exactly() {
        fn run(words: &[u32]) -> i64 {
            let mut r = [0i64; 32];
            for w in words {
                let rd = ((w >> 7) & 31) as usize;
                let rs1 = ((w >> 15) & 31) as usize;
                let imm = (*w as i32) >> 20;
                match (w & 0x7F, (w >> 12) & 7) {
                    (0x37, _) => r[rd] = (w & 0xFFFF_F000) as i32 as i64,
                    (0x1B, 0) => r[rd] = (r[rs1] as i32).wrapping_add(imm) as i64,
                    (0x13, 0) => r[rd] = r[rs1].wrapping_add(imm as i64),
                    (0x13, 1) => r[rd] = r[rs1] << (imm & 63),
                    other => panic!("unexpected {other:?}"),
                }
                r[0] = 0;
            }
            r[7]
        }
        for v in [i64::MIN, i64::MAX, 0xFFFF_FFFF, 0x1_0000_0000, -0x1_0000_0001, 0x7FFF_FFFF, -0x8000_0000, 0x1234_5678_9ABC_DEF0, 2047, -2048] {
            let mut e = RiscVEmitter::new(0);
            e.load_imm(7, v);
            let words: Vec<u32> = e.asm.code.chunks(4).map(|c| u32::from_le_bytes([c[0], c[1], c[2], c[3]])).collect();
            assert_eq!(run(&words), v, "{v:#x}");
        }
    }

    #[test]
    fn the_immediate_scramblers_round_trip() {
        // The B and J immediate layouts are the easiest thing on this
        // architecture to get quietly wrong, so check the bit placement
        // directly rather than only through a whole method.
        for offset in [4i32, -4, 2048, -2048, 4094, -4096] {
            let w = encode_b(offset);
            let recovered = (((w >> 31) & 1) << 12
                | ((w >> 25) & 0x3F) << 5
                | ((w >> 8) & 0xF) << 1
                | ((w >> 7) & 1) << 11) as i32;
            let signed = (recovered << 19) >> 19;
            assert_eq!(signed, offset, "B-type {offset}");
        }
        for offset in [4i32, -4, 1 << 19, -(1 << 19)] {
            let w = encode_j(offset);
            let recovered = (((w >> 31) & 1) << 20
                | ((w >> 21) & 0x3FF) << 1
                | ((w >> 20) & 1) << 11
                | ((w >> 12) & 0xFF) << 12) as i32;
            let signed = (recovered << 11) >> 11;
            assert_eq!(signed, offset, "J-type {offset}");
        }
    }

    #[test]
    fn a_frame_never_leaves_the_stack_misaligned() {
        for locals in 0..8 {
            for stack in 0..8 {
                let mut e = RiscVEmitter::new(0);
                e.prologue(locals, stack);
                assert_eq!(e.frame % 16, 0, "locals={locals} stack={stack}");
                assert!(e.frame >= SAVED_BYTES + 8 * (locals + stack) as i32);
            }
        }
    }

    #[test]
    fn slots_and_locals_never_overlap_the_saved_registers() {
        let mut e = RiscVEmitter::new(0);
        e.prologue(3, 4);
        for i in 0..3 {
            assert!(Backend::local_offset(&e, i) >= SAVED_BYTES);
        }
        for depth in CACHED.len()..7 {
            assert!(e.spill_offset(depth) >= SAVED_BYTES);
        }
    }
}

#[cfg(test)]
mod dump {
    use super::*;
    use crate::verify::analyse;
    use rustclr_core::opcode::decode_all;

    /// Prints a compiled method as hex, for disassembling by hand.
    #[test]
    fn emit_a_sum_loop_for_disassembly() {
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
        println!("RISCV64 {}", hex.join(" "));
    }
}

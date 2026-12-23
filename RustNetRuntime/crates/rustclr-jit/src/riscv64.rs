//! RISC-V code generation, for RV64IMD and for RV64IM.
//!
//! An emitter and nothing else, like [`crate::x64`]: the walk over the IL and
//! the calling convention are in [`crate::translate`].
//!
//! # Registers
//!
//! | register | use |
//! |---|---|
//! | `s1` | the argument array |
//! | `s2`, `s3` | the two shallowest evaluation-stack slots |
//! | `s4`–`s11` | the method's busiest locals and arguments |
//! | `t0`–`t4` | temporaries |
//! | `t5`, `t6` | inside one operation |
//! | `sp` | the frame |
//!
//! The first three rows are callee-saved under the standard ABI, so they
//! survive a call to a helper.
//!
//! # With and without a floating-point unit
//!
//! A `double` lives in the integer registers, like everything else here, and
//! moves to `ft0` and `ft1` for an operation. On a machine without the D
//! extension the operation is a call to a helper instead ([`RiscV64Soft`]).
//! That is the generator's own knowledge: compiled code and what calls it only
//! ever pass each other integers.
//!
//! # Where it has run
//!
//! As for [`crate::aarch64`]: disassembled with LLVM's tools, run under
//! [`crate::emulate`] on the development host, and for real on Buitenzorg's
//! RISC-V kernel.

use crate::alloc;
use crate::code::{set_word, word_at, Code, Label};
#[allow(unused_imports)]
use crate::prelude::*;
use crate::translate::{Arg, Backend, Base, BinOp, Cond, Elem, Frame, Reg, UnOp, Width};
use crate::{Arch, CompileError};

const ZERO: Reg = 0;
const RA: Reg = 1;
const SP: Reg = 2;
const T0: Reg = 5;
const T1: Reg = 6;
const T2: Reg = 7;
const ARGS: Reg = 9;
const A0: Reg = 10;
const T3: Reg = 28;
const T4: Reg = 29;
const T5: Reg = 30;
const T6: Reg = 31;

// Major opcodes.
const LOAD: u32 = 0x03;
const OP_IMM: u32 = 0x13;
const OP_IMM_32: u32 = 0x1B;
const STORE: u32 = 0x23;
const OP: u32 = 0x33;
const LUI: u32 = 0x37;
const BRANCH: u32 = 0x63;
const JALR: u32 = 0x67;
const JAL: u32 = 0x6F;

/// How a displacement is encoded: `jal`'s 21 bits, a branch's 13.
const FAR: u8 = 0;
const NEAR: u8 = 1;

/// B-type immediate, which RISC-V scatters across the word.
///
/// `imm[12]` at bit 31, `imm[10:5]` at 30..25, `imm[4:1]` at 11..8 and
/// `imm[11]` at bit 7. Bit 0 is always zero and is not stored.
fn encode_b(offset: i64) -> u32 {
    let v = offset as u32;
    ((v >> 12) & 1) << 31 | ((v >> 5) & 0x3F) << 25 | ((v >> 1) & 0xF) << 8 | ((v >> 11) & 1) << 7
}

/// J-type immediate: `imm[20]` at bit 31, `imm[10:1]` at 30..21, `imm[11]` at
/// bit 20 and `imm[19:12]` at 19..12.
fn encode_j(offset: i64) -> u32 {
    let v = offset as u32;
    ((v >> 20) & 1) << 31 | ((v >> 1) & 0x3FF) << 21 | ((v >> 11) & 1) << 20 | ((v >> 12) & 0xFF) << 12
}

/// The branch taken when `cond` holds, and whether its operands are swapped:
/// there is no "greater than", only "less than" the other way round.
fn branch_of(cond: Cond) -> (u32, bool) {
    match cond {
        Cond::Equal => (0b000, false),
        Cond::NotEqual => (0b001, false),
        Cond::Less => (0b100, false),
        Cond::GreaterOrEqual => (0b101, false),
        Cond::Greater => (0b100, true),
        Cond::LessOrEqual => (0b101, true),
        Cond::Below => (0b110, false),
        Cond::AboveOrEqual => (0b111, false),
        Cond::Above => (0b110, true),
        Cond::BelowOrEqual => (0b111, true),
    }
}

fn load_width(elem: Elem) -> u32 {
    match elem {
        Elem::I1 => 0b000,
        Elem::U1 => 0b100,
        Elem::I2 => 0b001,
        Elem::U2 => 0b101,
        Elem::I4 => 0b010,
        Elem::I8 => 0b011,
    }
}

// Double-precision operations, with everything but the registers. The rounding
// mode is in them: to nearest, and towards zero for a conversion to an integer.
const OP_FP: u32 = 0x53;
const FMV_D_X: u32 = 0xF200_0000 | OP_FP;
const FMV_X_D: u32 = 0xE200_0000 | OP_FP;
const FMV_W_X: u32 = 0xF000_0000 | OP_FP;
const FMV_X_W: u32 = 0xE000_0000 | OP_FP;
const FCVT_S_D: u32 = 0x4010_0000 | OP_FP;
const FCVT_D_S: u32 = 0x4200_0000 | OP_FP;
const FCVT_D_L: u32 = 0xD220_0000 | OP_FP;
const FCVT_L_D: u32 = 0xC220_1000 | OP_FP;
const FCVT_W_D: u32 = 0xC200_1000 | OP_FP;
const FLE_D: u32 = 0xA200_0000 | OP_FP;
const FLT_D: u32 = 0xA200_1000 | OP_FP;
const FEQ_D: u32 = 0xA200_2000 | OP_FP;

/// Floating-point temporaries. No helper preserves them and nothing is left in
/// one across an operation.
const FT0: Reg = 0;
const FT1: Reg = 1;

/// The RISC-V code generator. `D` is whether it may use the D extension.
pub struct RiscV<const D: bool> {
    code: Code,
    frame: Frame,
    /// Whether a conditional branch goes around a jump rather than reaching
    /// only 4 KiB by itself.
    long: bool,
}

/// For a machine with a floating-point unit, which is every one that runs a
/// full operating system.
pub type RiscV64 = RiscV<true>;
/// For one without.
pub type RiscV64Soft = RiscV<false>;

impl<const D: bool> RiscV<D> {
    fn r(&mut self, funct7: u32, funct3: u32, rd: Reg, rs1: Reg, rs2: Reg) {
        self.code.word(funct7 << 25 | (rs2 as u32) << 20 | (rs1 as u32) << 15 | funct3 << 12 | (rd as u32) << 7 | OP);
    }

    fn i(&mut self, opcode: u32, funct3: u32, rd: Reg, rs1: Reg, imm: i32) {
        debug_assert!((-2048..2048).contains(&imm));
        self.code.word((imm as u32 & 0xFFF) << 20 | (rs1 as u32) << 15 | funct3 << 12 | (rd as u32) << 7 | opcode);
    }

    fn addi(&mut self, rd: Reg, rs1: Reg, imm: i32) {
        self.i(OP_IMM, 0b000, rd, rs1, imm);
    }

    fn register(&self, base: Base) -> Reg {
        match base {
            Base::Frame => SP,
            Base::Args => ARGS,
            Base::Reg(r) => r,
        }
    }

    /// A base and offset that fit an instruction, through `t6` if they have to.
    fn reach(&mut self, base: Base, offset: i32) -> (Reg, i32) {
        let base = self.register(base);
        if (-2048..2048).contains(&offset) {
            return (base, offset);
        }
        self.imm(T6, offset as i64);
        self.r(0, 0b000, T6, T6, base);
        (T6, 0)
    }

    fn branch(&mut self, funct3: u32, rs1: Reg, rs2: Reg, to: Label) {
        let word = |f: u32| (rs2 as u32) << 20 | (rs1 as u32) << 15 | f << 12 | BRANCH;
        if self.long {
            // Flipping the low bit inverts the condition. Over the jump: 8.
            self.code.word(word(funct3 ^ 1) | encode_b(8));
            return self.jump(to);
        }
        self.code.refer(to, NEAR);
        self.code.word(word(funct3));
    }

    fn fp(&mut self, op: u32, rd: Reg, rs1: Reg, rs2: Reg) {
        self.code.word(op | (rs2 as u32) << 20 | (rs1 as u32) << 15 | (rd as u32) << 7);
    }

    /// Sets `dst` to whether `cond` holds for two doubles.
    fn float_test(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg) {
        self.fp(FMV_D_X, FT0, lhs, 0);
        self.fp(FMV_D_X, FT1, rhs, 0);
        // Each of the three is false for a NaN, so one that has to be true is
        // the opposite of its opposite.
        let (op, a, b, not) = match cond {
            Cond::Equal => (FEQ_D, FT0, FT1, false),
            Cond::NotEqual => (FEQ_D, FT0, FT1, true),
            Cond::Less => (FLT_D, FT0, FT1, false),
            Cond::LessOrEqual => (FLE_D, FT0, FT1, false),
            Cond::Greater => (FLT_D, FT1, FT0, false),
            Cond::GreaterOrEqual => (FLE_D, FT1, FT0, false),
            Cond::Below => (FLE_D, FT1, FT0, true),
            Cond::BelowOrEqual => (FLT_D, FT1, FT0, true),
            Cond::Above => (FLE_D, FT0, FT1, true),
            Cond::AboveOrEqual => (FLT_D, FT0, FT1, true),
        };
        self.fp(op, dst, a, b);
        if not {
            self.i(OP_IMM, 0b100, dst, dst, 1); // xori
        }
    }

    /// Calls a helper on up to two operands. Whatever was in a temporary is
    /// gone; the walk holds nothing in one across a `double` operation.
    fn soft(&mut self, helper: usize, operands: &[Reg]) {
        let at = self.frame.scratch + 16;
        for (i, r) in operands.iter().enumerate() {
            self.store(Base::Frame, at + 8 * i as i32, *r, Elem::I8);
        }
        let args = [Arg::Frame(at), Arg::Frame(at + 8)];
        self.call_helper(helper, &args[..operands.len()]);
    }

    /// Leaves zero in `a0` when `cond` fails for two doubles, and something
    /// else when it holds.
    fn float_order(&mut self, cond: Cond, lhs: Reg, rhs: Reg) {
        self.soft(alloc::float_order as *const () as usize, &[lhs, rhs]);
        // -1, 0 or 1, or 2 when they are unordered.
        let less_than = |b: &mut Self, n| b.i(OP_IMM, 0b010, A0, A0, n); // slti
        let flip = |b: &mut Self| b.i(OP_IMM, 0b100, A0, A0, 1); // xori
        match cond {
            Cond::NotEqual => {}
            Cond::Equal => self.i(OP_IMM, 0b011, A0, A0, 1), // sltiu
            Cond::Less => less_than(self, 0),
            Cond::LessOrEqual => less_than(self, 1),
            // Unsigned, so that -1 is not below it.
            Cond::GreaterOrEqual => self.i(OP_IMM, 0b011, A0, A0, 2),
            Cond::Greater => {
                self.addi(A0, A0, -1);
                self.i(OP_IMM, 0b011, A0, A0, 1);
            }
            // The two with bit 1 set are -1 and 2.
            Cond::Below => self.i(OP_IMM, 0b111, A0, A0, 2), // andi
            Cond::BelowOrEqual => self.addi(A0, A0, -1),
            Cond::Above => {
                less_than(self, 1);
                flip(self);
            }
            Cond::AboveOrEqual => {
                less_than(self, 0);
                flip(self);
            }
        }
    }

    /// The registers the prologue saves above the pinned ones, and where.
    fn saved(&self) -> impl Iterator<Item = (Reg, i32)> {
        let top = self.frame.bytes;
        let cached = Self::CACHED.iter().take(self.frame.cached).copied();
        [RA, ARGS].into_iter().chain(cached).enumerate().map(move |(i, r)| (r, top - 8 - 8 * i as i32))
    }

    fn pinned(&self) -> impl Iterator<Item = (Reg, i32)> {
        let from = self.frame.pin_save;
        Self::PINS.iter().take(self.frame.pinned).enumerate().map(move |(i, r)| (*r, from + 8 * i as i32))
    }
}

impl<const D: bool> Arch for RiscV<D> {
    const NAME: &'static str = if D { "RISC-V baseline JIT" } else { "RISC-V baseline JIT without floating point" };

    fn runnable() -> bool {
        cfg!(target_arch = "riscv64") || cfg!(feature = "emulate")
    }

    #[cfg(all(not(target_arch = "riscv64"), feature = "emulate"))]
    fn own_stack() -> Option<(i64, i64)> {
        Some(crate::emulate::own_stack())
    }

    #[cfg(target_arch = "riscv64")]
    unsafe fn run(entry: *const u8, words: *mut i64) -> i64 {
        // SAFETY: the caller's to promise. `entry` takes one pointer and
        // answers in `a0`: the standard ABI, for a function of this type.
        let f: extern "C" fn(*mut i64) -> i64 = unsafe { core::mem::transmute(entry) };
        f(words)
    }

    #[cfg(all(not(target_arch = "riscv64"), feature = "emulate"))]
    unsafe fn run(entry: *const u8, words: *mut i64) -> i64 {
        // SAFETY: the caller's to promise.
        unsafe { crate::emulate::riscv64(entry, words) }
    }

    #[cfg(all(not(target_arch = "riscv64"), not(feature = "emulate")))]
    unsafe fn run(_: *const u8, _: *mut i64) -> i64 {
        unreachable!("RISC-V code on another machine")
    }
}

impl<const D: bool> Backend for RiscV<D> {
    const TEMPS: [Reg; 5] = [T0, T1, T2, T3, T4];
    const CACHED: &'static [Reg] = &[18, 19];
    const PINS: &'static [Reg] = &[20, 21, 22, 23, 24, 25, 26, 27];
    const RESULT: Reg = A0;
    const SAVED: usize = 4;
    const LINK: i32 = -8;
    const CALL_AREA: usize = 0;

    fn new(frame: Frame, long: bool) -> Self {
        Self { code: Code::default(), frame, long }
    }

    fn frame(&self) -> &Frame {
        &self.frame
    }

    fn code(&mut self) -> &mut Code {
        &mut self.code
    }

    fn finish(self) -> Result<Vec<u8>, CompileError> {
        let long = self.long;
        self.code.resolve(|code, at, distance, kind| {
            let reach = if kind == FAR { 1i64 << 20 } else { 1 << 12 };
            if !(-reach..reach).contains(&distance) {
                return Err(if kind == NEAR && !long {
                    CompileError::TooFar
                } else {
                    CompileError::Unsupported("a branch further than its field reaches".into())
                });
            }
            let field = if kind == FAR { encode_j(distance) } else { encode_b(distance) };
            set_word(code, at, word_at(code, at) | field);
            Ok(())
        })
    }

    fn prologue(&mut self) {
        let bytes = self.frame.bytes;
        if bytes <= 2048 {
            self.addi(SP, SP, -bytes);
        } else {
            self.imm(T0, -bytes as i64);
            self.r(0, 0b000, SP, SP, T0);
        }
        let saves: Vec<_> = self.saved().chain(self.pinned()).collect();
        for (r, at) in saves {
            self.store(Base::Frame, at, r, Elem::I8);
        }
        self.mov(ARGS, A0);
    }

    fn epilogue(&mut self) {
        let saves: Vec<_> = self.saved().chain(self.pinned()).collect();
        for (r, at) in saves {
            self.load(r, Base::Frame, at, Elem::I8);
        }
        self.address(SP, Base::Frame, self.frame.bytes);
        self.i(JALR, 0, ZERO, RA, 0); // ret
    }

    fn mov(&mut self, dst: Reg, src: Reg) {
        if dst != src {
            self.addi(dst, src, 0);
        }
    }

    fn imm(&mut self, dst: Reg, value: i64) {
        // A 12-bit signed value is one `addi` from zero.
        if (-2048..2048).contains(&value) {
            return self.addi(dst, ZERO, value as i32);
        }
        // A 32-bit one is `lui` plus `addiw`, with the upper part adjusted
        // because the lower is signed.
        if let Ok(v) = i32::try_from(value) {
            let upper = (v as u32).wrapping_add(0x800) >> 12;
            let lower = v.wrapping_sub((upper << 12) as i32);
            self.code.word(upper << 12 | (dst as u32) << 7 | LUI);
            if lower != 0 {
                self.i(OP_IMM_32, 0b000, dst, dst, lower);
            }
            return;
        }
        // Anything wider: everything above the low 12 bits, loaded the same
        // way and shifted up, and then those. No scratch register.
        let low = (value << 52) >> 52;
        let rest = value.wrapping_sub(low);
        let shift = rest.trailing_zeros().min(63) as i32;
        self.imm(dst, rest >> shift);
        self.i(OP_IMM, 0b001, dst, dst, shift); // slli
        if low != 0 {
            self.addi(dst, dst, low as i32);
        }
    }

    fn load(&mut self, dst: Reg, base: Base, offset: i32, elem: Elem) {
        let (base, offset) = self.reach(base, offset);
        self.i(LOAD, load_width(elem), dst, base, offset);
    }

    fn store(&mut self, base: Base, offset: i32, src: Reg, elem: Elem) {
        let (base, offset) = self.reach(base, offset);
        let (v, width) = (offset as u32, elem.width().trailing_zeros());
        self.code.word(
            ((v >> 5) & 0x7F) << 25 | (src as u32) << 20 | (base as u32) << 15 | width << 12 | (v & 0x1F) << 7 | STORE,
        );
    }

    fn address(&mut self, dst: Reg, base: Base, offset: i32) {
        let (base, offset) = self.reach(base, offset);
        self.addi(dst, base, offset);
    }

    fn element_load(&mut self, dst: Reg, data: Reg, index: Reg, elem: Elem) {
        self.element_address(T6, data, index, elem.width());
        self.i(LOAD, load_width(elem), dst, T6, 0);
    }

    fn element_store(&mut self, data: Reg, index: Reg, src: Reg, elem: Elem) {
        self.element_address(T6, data, index, elem.width());
        self.store(Base::Reg(T6), 0, src, elem);
    }

    fn element_address(&mut self, dst: Reg, data: Reg, index: Reg, width: u8) {
        let mut scaled = index;
        if width > 1 {
            self.i(OP_IMM, 0b001, T5, index, width.trailing_zeros() as i32); // slli
            scaled = T5;
        }
        self.r(0, 0b000, dst, data, scaled);
    }

    fn binop(&mut self, op: BinOp, dst: Reg, lhs: Reg, rhs: Reg) {
        // Multiplication and division are the M extension, at funct7 = 1.
        let (funct7, funct3) = match op {
            BinOp::Add => (0, 0b000),
            BinOp::Sub => (0x20, 0b000),
            BinOp::Mul => (1, 0b000),
            BinOp::Div => (1, 0b100),
            BinOp::Rem => (1, 0b110),
            BinOp::DivUn => (1, 0b101),
            BinOp::RemUn => (1, 0b111),
            BinOp::And => (0, 0b111),
            BinOp::Or => (0, 0b110),
            BinOp::Xor => (0, 0b100),
            BinOp::Shl => (0, 0b001),
            BinOp::Shr => (0x20, 0b101),
            BinOp::ShrUn => (0, 0b101),
        };
        self.r(funct7, funct3, dst, lhs, rhs);
    }

    fn unop(&mut self, op: UnOp, dst: Reg, src: Reg) {
        match op {
            UnOp::Neg => self.r(0x20, 0b000, dst, ZERO, src),
            UnOp::Not => self.i(OP_IMM, 0b100, dst, src, -1), // xori
            UnOp::SignExtend32 => self.i(OP_IMM_32, 0b000, dst, src, 0), // addiw
        }
    }

    fn compare(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg) {
        // `slt` and `sltu`; the rest are those two swapped or flipped.
        let slt = |b: &mut Self, unsigned: bool, x, y| b.r(0, if unsigned { 0b011 } else { 0b010 }, dst, x, y);
        match cond {
            Cond::Equal | Cond::NotEqual => {
                self.r(0, 0b100, dst, lhs, rhs); // xor
                if cond == Cond::Equal {
                    self.i(OP_IMM, 0b011, dst, dst, 1); // sltiu: is it zero
                } else {
                    slt(self, true, ZERO, dst);
                }
            }
            Cond::Less => slt(self, false, lhs, rhs),
            Cond::Greater => slt(self, false, rhs, lhs),
            Cond::Below => slt(self, true, lhs, rhs),
            Cond::Above => slt(self, true, rhs, lhs),
            Cond::GreaterOrEqual | Cond::AboveOrEqual | Cond::LessOrEqual | Cond::BelowOrEqual => {
                let unsigned = matches!(cond, Cond::AboveOrEqual | Cond::BelowOrEqual);
                if matches!(cond, Cond::GreaterOrEqual | Cond::AboveOrEqual) {
                    slt(self, unsigned, lhs, rhs);
                } else {
                    slt(self, unsigned, rhs, lhs);
                }
                self.i(OP_IMM, 0b100, dst, dst, 1); // xori: the opposite
            }
        }
    }

    fn jump(&mut self, to: Label) {
        self.code.refer(to, FAR);
        self.code.word(JAL);
    }

    fn jump_if(&mut self, cond: Cond, lhs: Reg, rhs: Reg, to: Label) {
        let (funct3, swapped) = branch_of(cond);
        let (a, b) = if swapped { (rhs, lhs) } else { (lhs, rhs) };
        self.branch(funct3, a, b, to);
    }

    fn jump_zero(&mut self, src: Reg, non_zero: bool, to: Label) {
        self.branch(non_zero as u32, src, ZERO, to);
    }

    fn jump_if_stack_below(&mut self, limit: Reg, to: Label) {
        self.branch(0b110, SP, limit, to);
    }

    fn float_binop(&mut self, op: BinOp, dst: Reg, lhs: Reg, rhs: Reg) {
        if D {
            let funct7 = match op {
                BinOp::Add => 0x01,
                BinOp::Sub => 0x05,
                BinOp::Mul => 0x09,
                BinOp::Div => 0x0D,
                _ => unreachable!("the walk only asks for the four with an instruction"),
            };
            self.fp(FMV_D_X, FT0, lhs, 0);
            self.fp(FMV_D_X, FT1, rhs, 0);
            self.fp(funct7 << 25 | OP_FP, FT0, FT0, FT1);
            return self.fp(FMV_X_D, dst, FT0, 0);
        }
        let helper = match op {
            BinOp::Add => alloc::float_add as *const () as usize,
            BinOp::Sub => alloc::float_sub as *const () as usize,
            BinOp::Mul => alloc::float_mul as *const () as usize,
            BinOp::Div => alloc::float_div as *const () as usize,
            _ => unreachable!("the walk only asks for the four with an instruction"),
        };
        self.soft(helper, &[lhs, rhs]);
        self.mov(dst, A0);
    }

    fn float_compare(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg) {
        if D {
            return self.float_test(cond, dst, lhs, rhs);
        }
        self.float_order(cond, lhs, rhs);
        self.r(0, 0b011, dst, ZERO, A0); // sltu: is it anything but zero
    }

    fn float_jump_if(&mut self, cond: Cond, lhs: Reg, rhs: Reg, to: Label) {
        if D {
            self.float_test(cond, T5, lhs, rhs);
            return self.jump_zero(T5, true, to);
        }
        self.float_order(cond, lhs, rhs);
        self.jump_zero(A0, true, to);
    }

    fn int_to_float(&mut self, dst: Reg, src: Reg) {
        if D {
            self.fp(FCVT_D_L, FT0, src, 0);
            return self.fp(FMV_X_D, dst, FT0, 0);
        }
        self.soft(alloc::float_from_int as *const () as usize, &[src]);
        self.mov(dst, A0);
    }

    fn float_width(&mut self, how: Width, dst: Reg, src: Reg) {
        if D {
            if how == Width::Widen {
                self.fp(FMV_W_X, FT0, src, 0);
            } else {
                self.fp(FMV_D_X, FT0, src, 0);
                self.fp(FCVT_S_D, FT0, FT0, 0);
            }
            if how == Width::Narrow {
                return self.fp(FMV_X_W, dst, FT0, 0);
            }
            self.fp(FCVT_D_S, FT0, FT0, 0);
            return self.fp(FMV_X_D, dst, FT0, 0);
        }
        let helper = match how {
            Width::Round => alloc::float_round as *const () as usize,
            Width::Widen => alloc::float_widen as *const () as usize,
            Width::Narrow => alloc::float_narrow as *const () as usize,
        };
        self.soft(helper, &[src]);
        self.mov(dst, A0);
    }

    fn float_to_int(&mut self, dst: Reg, src: Reg, wide: bool) {
        if D {
            self.fp(FMV_D_X, FT0, src, 0);
            // Saturating, but a NaN is the largest there is, and has to be
            // zero: the conversion is masked with whether it equals itself.
            self.fp(FEQ_D, T5, FT0, FT0);
            self.r(0x20, 0b000, T5, ZERO, T5); // neg
            self.fp(if wide { FCVT_L_D } else { FCVT_W_D }, dst, FT0, 0);
            return self.r(0, 0b111, dst, dst, T5); // and
        }
        let helper = if wide { alloc::float_to_long as *const () } else { alloc::float_to_int as *const () };
        self.soft(helper as usize, &[src]);
        self.mov(dst, A0);
    }

    fn call_helper(&mut self, helper: usize, args: &[Arg]) {
        // Nothing an argument is read from is an argument register, so the
        // order does not matter.
        for (i, arg) in args.iter().enumerate() {
            let r = A0 + i as Reg;
            match arg {
                Arg::Imm(v) => self.imm(r, *v),
                Arg::Frame(at) => self.load(r, Base::Frame, *at, Elem::I8),
                Arg::Address(at) => self.address(r, Base::Frame, *at),
                Arg::Incoming(n) => self.load(r, Base::Args, 8 * *n as i32, Elem::I8),
            }
        }
        self.imm(T6, helper as i64);
        self.i(JALR, 0, RA, T6, 0);
    }

    fn call_code(&mut self, target: Option<Reg>) {
        let outgoing = self.frame.outgoing();
        self.address(A0, Base::Frame, outgoing);
        match target {
            Some(t) => self.i(JALR, 0, RA, t, 0),
            None => {
                self.code.refer(Label::Start, FAR);
                self.code.word((RA as u32) << 7 | JAL);
            }
        }
    }
}

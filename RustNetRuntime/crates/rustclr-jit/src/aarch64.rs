//! AArch64 code generation.
//!
//! An emitter and nothing else, like [`crate::x64`]: the walk over the IL and
//! the calling convention are in [`crate::translate`].
//!
//! # Registers
//!
//! | register | use |
//! |---|---|
//! | `x19` | the argument array |
//! | `x20`, `x21` | the two shallowest evaluation-stack slots |
//! | `x22`–`x28` | the method's busiest locals and arguments |
//! | `x9`–`x13` | temporaries |
//! | `x16`, `x17` | inside one operation |
//! | `sp` | the frame |
//!
//! The first three rows are callee-saved under AAPCS64, so they survive a call
//! to a helper.
//!
//! # Where it has run
//!
//! The development host is x86-64. The encodings were checked against LLVM's
//! disassembler; the code runs there under [`crate::emulate`], and for real on
//! Buitenzorg's AArch64 kernel.

use crate::code::{set_word, word_at, Code, Label};
#[allow(unused_imports)]
use crate::prelude::*;
use crate::translate::{Arg, Backend, Base, BinOp, Cond, Elem, Frame, Reg, UnOp, Width};
use crate::{Arch, CompileError};

const X0: Reg = 0;
const X9: Reg = 9;
const X10: Reg = 10;
const X11: Reg = 11;
const X12: Reg = 12;
const X13: Reg = 13;
const X16: Reg = 16;
const X17: Reg = 17;
const ARGS: Reg = 19;
const LR: Reg = 30;
/// Register 31 is the stack pointer in an address or an immediate addition,
/// and reads as zero everywhere else.
const SP: Reg = 31;
const ZR: Reg = 31;

const D0: Reg = 0;
const D1: Reg = 1;

// Condition codes (ARM ARM C1.2.4).
const EQ: u32 = 0;
const NE: u32 = 1;
const HS: u32 = 2;
const LO: u32 = 3;
const MI: u32 = 4;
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

/// The same after `fcmp`, which sets carry and overflow for a NaN: each of
/// these is false for one, or true, as [`Cond`] promises.
fn float_condition(cond: Cond) -> u32 {
    match cond {
        Cond::Equal => EQ,
        Cond::NotEqual => NE,
        Cond::Less => MI,
        Cond::LessOrEqual => LS,
        Cond::Greater => GT,
        Cond::GreaterOrEqual => GE,
        Cond::Below => LT,
        Cond::BelowOrEqual => LE,
        Cond::Above => HI,
        Cond::AboveOrEqual => HS,
    }
}

/// A word displacement in the low 26 bits: `b`, `bl`.
const FAR: u8 = 0;
/// One in 19 bits from bit 5: `b.cond`, `cbz`, `cbnz`.
const NEAR: u8 = 1;

/// The AArch64 code generator.
pub struct Arm64 {
    code: Code,
    frame: Frame,
}

impl Arm64 {
    /// Three registers: `rd = rn op rm`.
    fn rrr(&mut self, op: u32, rd: Reg, rn: Reg, rm: Reg) {
        self.code.word(op | (rm as u32) << 16 | (rn as u32) << 5 | rd as u32);
    }

    /// `subs xzr, rn, rm`.
    fn cmp(&mut self, rn: Reg, rm: Reg) {
        self.rrr(0xEB00_0000, ZR, rn, rm);
    }

    /// `rd = rn + n`, either of which may be `sp`. Through nothing but `rd`.
    fn add_imm(&mut self, rd: Reg, rn: Reg, n: i32) {
        let op = if n < 0 { 0xD100_0000 } else { 0x9100_0000 };
        let n = n.unsigned_abs();
        debug_assert!(n < 1 << 24);
        let (high, low) = (n >> 12, n & 0xFFF);
        let mut from = rn;
        if high != 0 {
            self.code.word(op | 1 << 22 | high << 10 | (from as u32) << 5 | rd as u32);
            from = rd;
        }
        if low != 0 || high == 0 {
            self.code.word(op | low << 10 | (from as u32) << 5 | rd as u32);
        }
    }

    fn register(&self, base: Base) -> Reg {
        match base {
            Base::Frame => SP,
            Base::Args => ARGS,
            Base::Reg(r) => r,
        }
    }

    /// A load or store with its scaled 12-bit offset, or through `x17` when
    /// the offset does not fit one.
    fn access(&mut self, op: u32, rt: Reg, base: Base, offset: i32, elem: Elem) {
        let mut base = self.register(base);
        let width = elem.width() as i32;
        let mut scaled = offset / width;
        if offset % width != 0 || !(0..4096).contains(&scaled) {
            self.add_imm(X17, base, offset);
            (base, scaled) = (X17, 0);
        }
        self.code.word(op | (scaled as u32) << 10 | (base as u32) << 5 | rt as u32);
    }

    fn b_cond(&mut self, cc: u32, to: Label) {
        self.code.refer(to, NEAR);
        self.code.word(0x5400_0000 | cc);
    }

    fn set(&mut self, cc: u32, dst: Reg) {
        // cset: `csinc rd, xzr, xzr, !cc`
        self.code.word(0x9A9F_07E0 | (cc ^ 1) << 12 | dst as u32);
    }

    fn fcmp(&mut self, lhs: Reg, rhs: Reg) {
        self.to_double(D0, lhs);
        self.to_double(D1, rhs);
        self.rrr(0x1E60_2000, 0, D0, D1);
    }

    /// `fmov dN, xN`, and back.
    fn to_double(&mut self, d: Reg, x: Reg) {
        self.rrr(0x9E67_0000, d, x, 0);
    }
    fn from_double(&mut self, x: Reg, d: Reg) {
        self.rrr(0x9E66_0000, x, d, 0);
    }

    /// The registers the prologue saves above the pinned ones, and where.
    fn saved(&self) -> impl Iterator<Item = (Reg, i32)> {
        let top = self.frame.bytes;
        let cached = Self::CACHED.iter().take(self.frame.cached).copied();
        [LR, ARGS].into_iter().chain(cached).enumerate().map(move |(i, r)| (r, top - 8 - 8 * i as i32))
    }

    fn pinned(&self) -> impl Iterator<Item = (Reg, i32)> {
        let from = self.frame.pin_save;
        Self::PINS.iter().take(self.frame.pinned).enumerate().map(move |(i, r)| (*r, from + 8 * i as i32))
    }
}

/// `ldr` with a scaled immediate, extended to 64 bits.
fn load_op(elem: Elem) -> u32 {
    match elem {
        Elem::I1 => 0x3980_0000, // ldrsb x
        Elem::U1 => 0x3940_0000, // ldrb w
        Elem::I2 => 0x7980_0000, // ldrsh x
        Elem::U2 => 0x7940_0000, // ldrh w
        Elem::I4 => 0xB980_0000, // ldrsw x
        Elem::I8 => 0xF940_0000, // ldr x
    }
}

fn store_op(elem: Elem) -> u32 {
    match elem.width() {
        1 => 0x3900_0000,
        2 => 0x7900_0000,
        4 => 0xB900_0000,
        _ => 0xF900_0000,
    }
}

/// From a scaled immediate to a register index, shifted by the access's size
/// where that is more than a byte.
fn indexed(op: u32, elem: Elem) -> u32 {
    let shifted = if elem.width() == 1 { 0 } else { 1 << 12 };
    (op & !0x0100_0000) | 0x0020_6800 | shifted
}

impl Arch for Arm64 {
    const NAME: &'static str = "AArch64 baseline JIT";

    fn runnable() -> bool {
        cfg!(target_arch = "aarch64") || cfg!(feature = "emulate")
    }

    #[cfg(all(not(target_arch = "aarch64"), feature = "emulate"))]
    fn own_stack() -> Option<(i64, i64)> {
        Some(crate::emulate::own_stack())
    }

    #[cfg(target_arch = "aarch64")]
    unsafe fn run(entry: *const u8, words: *mut i64) -> i64 {
        // SAFETY: the caller's to promise. `entry` takes one pointer and
        // answers in `x0`: AAPCS64, for a function of this type.
        let f: extern "C" fn(*mut i64) -> i64 = unsafe { core::mem::transmute(entry) };
        f(words)
    }

    #[cfg(all(not(target_arch = "aarch64"), feature = "emulate"))]
    unsafe fn run(entry: *const u8, words: *mut i64) -> i64 {
        // SAFETY: the caller's to promise.
        unsafe { crate::emulate::arm64(entry, words) }
    }

    #[cfg(all(not(target_arch = "aarch64"), not(feature = "emulate")))]
    unsafe fn run(_: *const u8, _: *mut i64) -> i64 {
        unreachable!("AArch64 code on another machine")
    }
}

impl Backend for Arm64 {
    const TEMPS: [Reg; 5] = [X9, X10, X11, X12, X13];
    const CACHED: &'static [Reg] = &[20, 21];
    const PINS: &'static [Reg] = &[22, 23, 24, 25, 26, 27, 28];
    const RESULT: Reg = X0;
    const SAVED: usize = 4;
    const LINK: i32 = -8;
    const CALL_AREA: usize = 0;

    fn new(frame: Frame, _long: bool) -> Self {
        Self { code: Code::default(), frame }
    }

    fn frame(&self) -> &Frame {
        &self.frame
    }

    fn code(&mut self) -> &mut Code {
        &mut self.code
    }

    fn finish(self) -> Result<Vec<u8>, CompileError> {
        self.code.resolve(|code, at, distance, kind| {
            let (bits, shift) = if kind == FAR { (26, 0) } else { (19, 5) };
            let words = distance / 4;
            if !(-(1i64 << (bits - 1))..1 << (bits - 1)).contains(&words) {
                return Err(CompileError::Unsupported("a branch further than its field reaches".into()));
            }
            let field = (words as u32 & ((1 << bits) - 1)) << shift;
            set_word(code, at, word_at(code, at) | field);
            Ok(())
        })
    }

    fn prologue(&mut self) {
        self.add_imm(SP, SP, -self.frame.bytes);
        let saves: Vec<_> = self.saved().chain(self.pinned()).collect();
        for (r, at) in saves {
            self.store(Base::Frame, at, r, Elem::I8);
        }
        self.mov(ARGS, X0);
    }

    fn epilogue(&mut self) {
        let saves: Vec<_> = self.saved().chain(self.pinned()).collect();
        for (r, at) in saves {
            self.load(r, Base::Frame, at, Elem::I8);
        }
        self.add_imm(SP, SP, self.frame.bytes);
        self.code.word(0xD65F_03C0); // ret
    }

    fn mov(&mut self, dst: Reg, src: Reg) {
        if dst != src {
            self.rrr(0xAA00_0000, dst, ZR, src); // orr rd, xzr, rm
        }
    }

    fn imm(&mut self, dst: Reg, value: i64) {
        // Whichever of all zeros and all ones is the better start; then one
        // instruction for each half that still differs.
        let halves = [0, 16, 32, 48].map(|s| (value as u64 >> s) as u32 & 0xFFFF);
        let count = |background| halves.iter().filter(|h| **h != background).count();
        let (background, start) = if count(0xFFFF) < count(0) { (0xFFFF, 0x9280_0000) } else { (0, 0xD280_0000) };
        let mut fresh = true;
        for (i, half) in halves.into_iter().enumerate().filter(|(_, h)| *h != background) {
            let (op, half) = if fresh { (start, half ^ background) } else { (0xF280_0000, half) };
            self.code.word(op | (i as u32) << 21 | half << 5 | dst as u32);
            fresh = false;
        }
        if fresh {
            self.code.word(start | dst as u32);
        }
    }

    fn load(&mut self, dst: Reg, base: Base, offset: i32, elem: Elem) {
        self.access(load_op(elem), dst, base, offset, elem);
    }

    fn store(&mut self, base: Base, offset: i32, src: Reg, elem: Elem) {
        self.access(store_op(elem), src, base, offset, elem);
    }

    fn address(&mut self, dst: Reg, base: Base, offset: i32) {
        let base = self.register(base);
        self.add_imm(dst, base, offset);
    }

    fn element_load(&mut self, dst: Reg, data: Reg, index: Reg, elem: Elem) {
        self.rrr(indexed(load_op(elem), elem), dst, data, index);
    }

    fn element_store(&mut self, data: Reg, index: Reg, src: Reg, elem: Elem) {
        self.rrr(indexed(store_op(elem), elem), src, data, index);
    }

    fn element_address(&mut self, dst: Reg, data: Reg, index: Reg, width: u8) {
        self.rrr(0x8B00_0000 | width.trailing_zeros() << 10, dst, data, index);
    }

    fn binop(&mut self, op: BinOp, dst: Reg, lhs: Reg, rhs: Reg) {
        let op = match op {
            BinOp::Add => 0x8B00_0000,
            BinOp::Sub => 0xCB00_0000,
            BinOp::Mul => 0x9B00_7C00,
            BinOp::And => 0x8A00_0000,
            BinOp::Or => 0xAA00_0000,
            BinOp::Xor => 0xCA00_0000,
            BinOp::Shl => 0x9AC0_2000,
            BinOp::Shr => 0x9AC0_2800,
            BinOp::ShrUn => 0x9AC0_2400,
            BinOp::Div => 0x9AC0_0C00,
            BinOp::DivUn => 0x9AC0_0800,
            BinOp::Rem | BinOp::RemUn => {
                self.binop(if op == BinOp::Rem { BinOp::Div } else { BinOp::DivUn }, X17, lhs, rhs);
                // msub rd, x17, rhs, lhs: lhs - x17 * rhs
                return self.rrr(0x9B00_8000 | (lhs as u32) << 10, dst, X17, rhs);
            }
        };
        self.rrr(op, dst, lhs, rhs);
    }

    fn unop(&mut self, op: UnOp, dst: Reg, src: Reg) {
        match op {
            UnOp::Neg => self.rrr(0xCB00_0000, dst, ZR, src),
            UnOp::Not => self.rrr(0xAA20_0000, dst, ZR, src), // orn
            UnOp::SignExtend32 => self.code.word(0x9340_7C00 | (src as u32) << 5 | dst as u32), // sxtw
        }
    }

    fn compare(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg) {
        self.cmp(lhs, rhs);
        self.set(condition(cond), dst);
    }

    fn jump(&mut self, to: Label) {
        self.code.refer(to, FAR);
        self.code.word(0x1400_0000);
    }

    fn jump_if(&mut self, cond: Cond, lhs: Reg, rhs: Reg, to: Label) {
        self.cmp(lhs, rhs);
        self.b_cond(condition(cond), to);
    }

    fn jump_zero(&mut self, src: Reg, non_zero: bool, to: Label) {
        self.code.refer(to, NEAR);
        self.code.word(if non_zero { 0xB500_0000 } else { 0xB400_0000 } | src as u32);
    }

    fn jump_if_stack_below(&mut self, limit: Reg, to: Label) {
        self.rrr(0xEB20_6000, ZR, SP, limit); // cmp sp, limit
        self.b_cond(LO, to);
    }

    fn float_binop(&mut self, op: BinOp, dst: Reg, lhs: Reg, rhs: Reg) {
        let op = match op {
            BinOp::Add => 0x1E60_2800,
            BinOp::Sub => 0x1E60_3800,
            BinOp::Mul => 0x1E60_0800,
            BinOp::Div => 0x1E60_1800,
            _ => unreachable!("the walk only asks for the four with an instruction"),
        };
        self.to_double(D0, lhs);
        self.to_double(D1, rhs);
        self.rrr(op, D0, D0, D1);
        self.from_double(dst, D0);
    }

    fn float_compare(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg) {
        self.fcmp(lhs, rhs);
        self.set(float_condition(cond), dst);
    }

    fn float_jump_if(&mut self, cond: Cond, lhs: Reg, rhs: Reg, to: Label) {
        self.fcmp(lhs, rhs);
        self.b_cond(float_condition(cond), to);
    }

    fn int_to_float(&mut self, dst: Reg, src: Reg) {
        self.rrr(0x9E62_0000, D0, src, 0); // scvtf d0, x
        self.from_double(dst, D0);
    }

    fn float_width(&mut self, how: Width, dst: Reg, src: Reg) {
        self.to_double(D0, src);
        if how != Width::Widen {
            self.rrr(0x1E62_4000, D0, D0, 0); // fcvt s0, d0
        }
        if how != Width::Narrow {
            self.rrr(0x1E22_C000, D0, D0, 0); // fcvt d0, s0
        }
        self.from_double(dst, D0);
    }

    fn float_to_int(&mut self, dst: Reg, src: Reg, wide: bool) {
        self.to_double(D0, src);
        // Saturating, with NaN as zero, by definition.
        self.rrr(if wide { 0x9E78_0000 } else { 0x1E78_0000 }, dst, D0, 0); // fcvtzs
        if !wide {
            self.unop(UnOp::SignExtend32, dst, dst);
        }
    }

    fn call_helper(&mut self, helper: usize, args: &[Arg]) {
        // Nothing an argument is read from is an argument register, so the
        // order does not matter.
        for (i, arg) in args.iter().enumerate() {
            let r = X0 + i as Reg;
            match arg {
                Arg::Imm(v) => self.imm(r, *v),
                Arg::Frame(at) => self.load(r, Base::Frame, *at, Elem::I8),
                Arg::Address(at) => self.address(r, Base::Frame, *at),
                Arg::Incoming(n) => self.load(r, Base::Args, 8 * *n as i32, Elem::I8),
            }
        }
        self.imm(X16, helper as i64);
        self.code.word(0xD63F_0000 | (X16 as u32) << 5); // blr x16
    }

    fn call_code(&mut self, target: Option<Reg>) {
        let outgoing = self.frame.outgoing();
        self.address(X0, Base::Frame, outgoing);
        match target {
            Some(t) => self.code.word(0xD63F_0000 | (t as u32) << 5),
            None => {
                self.code.refer(Label::Start, FAR);
                self.code.word(0x9400_0000); // bl
            }
        }
    }
}

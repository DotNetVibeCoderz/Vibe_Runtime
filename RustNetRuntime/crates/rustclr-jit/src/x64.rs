//! x86-64 code generation.
//!
//! An emitter and nothing else: the walk over the IL, the calling convention
//! and the frame are in [`crate::translate`], and what a method needs before it
//! can be walked is in [`crate::compile`].
//!
//! # Registers
//!
//! | register | use |
//! |---|---|
//! | `rbx` | the argument array |
//! | `r14`, `r15` | the two shallowest evaluation-stack slots |
//! | `r12`, `r13` | the method's busiest locals and arguments |
//! | `rax`, `rcx`, `rdx`, `r10`, `r11` | temporaries |
//! | `rbp` | the frame |
//!
//! All of the first three rows are callee-saved under both conventions this
//! runs on -- Microsoft's and System V's -- so a value in one survives a call
//! to a helper, and nothing here has to know which convention is in force
//! except the two functions that place arguments.

use crate::code::{Code, Label};
use crate::translate::{Arg, Backend, Base, BinOp, Cond, Elem, Frame, Reg, UnOp, Width};
use crate::{Arch, CompileError};
#[allow(unused_imports)]
use crate::prelude::*;

const RAX: Reg = 0;
const RCX: Reg = 1;
const RDX: Reg = 2;
const RBX: Reg = 3;
const RSP: Reg = 4;
const RBP: Reg = 5;
#[cfg(not(windows))]
const RSI: Reg = 6;
#[cfg(not(windows))]
const RDI: Reg = 7;
const R8: Reg = 8;
const R9: Reg = 9;
const R10: Reg = 10;
const R11: Reg = 11;
const R12: Reg = 12;
const R13: Reg = 13;
const R14: Reg = 14;
const R15: Reg = 15;

const XMM0: Reg = 0;
const XMM1: Reg = 1;

/// Integer argument registers, in order.
#[cfg(windows)]
const PARAMETERS: [Reg; 4] = [RCX, RDX, R8, R9];
#[cfg(not(windows))]
const PARAMETERS: [Reg; 6] = [RDI, RSI, RDX, RCX, R8, R9];

/// The size of a guard page's reach: a frame larger than this has to be
/// touched page by page, or the first store in it could land beyond the page
/// the system grows the stack by.
const PAGE: i32 = 4096;

// Condition codes, as the low nibble of `jcc` and `setcc`.
const CC_B: u8 = 0x2;
const CC_AE: u8 = 0x3;
const CC_E: u8 = 0x4;
const CC_NE: u8 = 0x5;
const CC_BE: u8 = 0x6;
const CC_A: u8 = 0x7;
const CC_P: u8 = 0xA;
const CC_L: u8 = 0xC;
const CC_GE: u8 = 0xD;
const CC_LE: u8 = 0xE;
const CC_G: u8 = 0xF;
const CC_NO: u8 = 0x1;

/// Emits x86-64 from the shared walk.
pub struct X64 {
    code: Code,
    frame: Frame,
}

/// Mandatory prefix and size of one instruction form.
#[derive(Clone, Copy)]
struct Form {
    prefix: Option<u8>,
    wide: bool,
    /// The register operand is a byte register, whose encodings 4 to 7 mean
    /// `ah`..`bh` unless a REX prefix is present.
    byte: bool,
}

const WIDE: Form = Form { prefix: None, wide: true, byte: false };
const NARROW: Form = Form { prefix: None, wide: false, byte: false };

impl X64 {
    // -- encoding ----------------------------------------------------------

    fn head(&mut self, form: Form, reg: Reg, index: Reg, rm: Reg, opcode: &[u8]) {
        if let Some(p) = form.prefix {
            self.code.byte(p);
        }
        let rex = 0x40 | (form.wide as u8) << 3 | (reg >> 3) << 2 | (index >> 3) << 1 | rm >> 3;
        if rex != 0x40 || form.byte {
            self.code.byte(rex);
        }
        self.code.bytes.extend_from_slice(opcode);
    }

    /// `op reg, rm`, both registers.
    fn rr(&mut self, form: Form, opcode: &[u8], reg: Reg, rm: Reg) {
        self.head(form, reg, 0, rm, opcode);
        self.code.byte(0xC0 | (reg & 7) << 3 | rm & 7);
    }

    /// `op reg, [base + disp]`.
    fn rm(&mut self, form: Form, opcode: &[u8], reg: Reg, base: Reg, disp: i32) {
        self.head(form, reg, 0, base, opcode);
        // `rbp` and `r13` cannot be a base without a displacement: that
        // encoding means something else.
        let mode = match disp {
            0 if base & 7 != RBP => 0x00,
            -128..=127 => 0x40,
            _ => 0x80,
        };
        self.code.byte(mode | (reg & 7) << 3 | base & 7);
        // Nor `rsp` and `r12` without a scale byte.
        if base & 7 == RSP {
            self.code.byte(0x24);
        }
        match mode {
            0x40 => self.code.byte(disp as u8),
            0x80 => self.code.word(disp as u32),
            _ => {}
        }
    }

    /// `op reg, [base + index * width]`.
    fn rx(&mut self, form: Form, opcode: &[u8], reg: Reg, base: Reg, index: Reg, width: u8) {
        self.head(form, reg, index, base, opcode);
        let mode = if base & 7 == RBP { 0x40 } else { 0x00 };
        self.code.byte(mode | (reg & 7) << 3 | 4);
        self.code.byte((width.trailing_zeros() as u8) << 6 | (index & 7) << 3 | base & 7);
        if mode == 0x40 {
            self.code.byte(0);
        }
    }

    /// The register and displacement behind a [`Base`].
    fn at(&self, base: Base, offset: i32) -> (Reg, i32) {
        match base {
            // `rbp` is the frame's top, where the busy slots are, so most
            // displacements fit a byte.
            Base::Frame => (RBP, offset - self.frame.bytes),
            Base::Args => (RBX, offset),
            Base::Reg(r) => (r, offset),
        }
    }

    fn cmp(&mut self, lhs: Reg, rhs: Reg) {
        self.rr(WIDE, &[0x39], rhs, lhs);
    }

    fn jcc(&mut self, cc: u8, to: Label) {
        self.code.bytes.extend_from_slice(&[0x0F, 0x80 | cc]);
        self.code.refer(to, 0);
        self.code.word(0);
    }

    /// `setcc` and widen, without touching the flags' other readers.
    fn set(&mut self, cc: u8, dst: Reg) {
        self.rr(Form { byte: true, ..NARROW }, &[0x0F, 0x90 | cc], 0, dst);
        self.rr(Form { byte: true, ..NARROW }, &[0x0F, 0xB6], dst, dst);
    }

    // -- floating point ----------------------------------------------------

    /// `op xmm, xmm` on scalar doubles, or packed ones without the prefix.
    fn sse(&mut self, prefix: u8, opcode: u8, dst: Reg, src: Reg) {
        self.rr(Form { prefix: Some(prefix), ..NARROW }, &[0x0F, opcode], dst, src);
    }

    fn to_xmm(&mut self, xmm: Reg, gp: Reg) {
        self.rr(Form { prefix: Some(0x66), ..WIDE }, &[0x0F, 0x6E], xmm, gp);
    }

    fn from_xmm(&mut self, gp: Reg, xmm: Reg) {
        self.rr(Form { prefix: Some(0x66), ..WIDE }, &[0x0F, 0x7E], xmm, gp);
    }

    /// Compares two doubles, leaving the flags that `cc` -- the answer --
    /// reads. An unordered pair sets carry, zero and parity together, so the
    /// operands are swapped until the right codes come out true or false for
    /// one: `above` is false, `below` is true.
    fn ucomi(&mut self, cond: Cond, lhs: Reg, rhs: Reg) -> u8 {
        let (swap, cc) = match cond {
            Cond::Greater => (false, CC_A),
            Cond::GreaterOrEqual => (false, CC_AE),
            Cond::Less => (true, CC_A),
            Cond::LessOrEqual => (true, CC_AE),
            Cond::Below => (false, CC_B),
            Cond::BelowOrEqual => (false, CC_BE),
            Cond::Above => (true, CC_B),
            Cond::AboveOrEqual => (true, CC_BE),
            // The caller also looks at parity.
            Cond::Equal => (false, CC_E),
            Cond::NotEqual => (false, CC_NE),
        };
        let (first, second) = if swap { (rhs, lhs) } else { (lhs, rhs) };
        self.to_xmm(XMM0, first);
        self.to_xmm(XMM1, second);
        self.sse(0x66, 0x2E, XMM0, XMM1);
        cc
    }
}

fn condition(cond: Cond) -> u8 {
    match cond {
        Cond::Equal => CC_E,
        Cond::NotEqual => CC_NE,
        Cond::Less => CC_L,
        Cond::LessOrEqual => CC_LE,
        Cond::Greater => CC_G,
        Cond::GreaterOrEqual => CC_GE,
        Cond::Below => CC_B,
        Cond::BelowOrEqual => CC_BE,
        Cond::Above => CC_A,
        Cond::AboveOrEqual => CC_AE,
    }
}

/// How a value of this shape is read, extended to 64 bits.
fn load_form(elem: Elem) -> (Form, &'static [u8]) {
    match elem {
        Elem::I1 => (WIDE, &[0x0F, 0xBE]),
        Elem::U1 => (NARROW, &[0x0F, 0xB6]),
        Elem::I2 => (WIDE, &[0x0F, 0xBF]),
        Elem::U2 => (NARROW, &[0x0F, 0xB7]),
        Elem::I4 => (WIDE, &[0x63]),
        Elem::I8 => (WIDE, &[0x8B]),
    }
}

fn store_form(elem: Elem) -> (Form, &'static [u8]) {
    match elem {
        Elem::I1 | Elem::U1 => (Form { byte: true, ..NARROW }, &[0x88]),
        Elem::I2 | Elem::U2 => (Form { prefix: Some(0x66), ..NARROW }, &[0x89]),
        Elem::I4 => (NARROW, &[0x89]),
        Elem::I8 => (WIDE, &[0x89]),
    }
}

impl Arch for X64 {
    const NAME: &'static str = "x86-64 baseline JIT";

    fn runnable() -> bool {
        cfg!(target_arch = "x86_64")
    }

    #[cfg(target_arch = "x86_64")]
    unsafe fn run(entry: *const u8, words: *mut i64) -> i64 {
        // SAFETY: the caller's to promise. `entry` takes one pointer and
        // answers in the register an `i64` comes back in, under either
        // convention: see the module documentation.
        let f: extern "C" fn(*mut i64) -> i64 = unsafe { core::mem::transmute(entry) };
        f(words)
    }

    #[cfg(not(target_arch = "x86_64"))]
    unsafe fn run(_: *const u8, _: *mut i64) -> i64 {
        unreachable!("x86-64 code on another machine")
    }
}

impl Backend for X64 {
    const TEMPS: [Reg; 5] = [RAX, RCX, RDX, R10, R11];
    const CACHED: &'static [Reg] = &[R14, R15];
    const PINS: &'static [Reg] = &[R12, R13];
    const RESULT: Reg = RAX;
    const SAVED: usize = 3;
    const LINK: i32 = 8;
    // Microsoft's convention wants 32 bytes the callee may spill its register
    // arguments to, and passes the fifth above them.
    const CALL_AREA: usize = if cfg!(windows) { 5 } else { 0 };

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
        self.code.resolve(|code, at, distance, _| {
            let relative = i32::try_from(distance - 4)
                .map_err(|_| CompileError::Unsupported("a branch further than 2 GiB".into()))?;
            code[at..at + 4].copy_from_slice(&relative.to_le_bytes());
            Ok(())
        })
    }

    fn prologue(&mut self) {
        let bytes = self.frame.bytes;
        self.code.byte(0x55); // push rbp
        self.mov(RBP, RSP);
        for page in 1..=bytes / PAGE {
            self.rm(NARROW, &[0x85], RAX, RSP, -page * PAGE); // test [rsp - n], eax
        }
        self.rr(WIDE, &[0x81], 5, RSP); // sub rsp, bytes
        self.code.word(bytes as u32);
        self.store(Base::Frame, bytes - 8, RBX, Elem::I8);
        for (i, r) in Self::CACHED.iter().take(self.frame.cached).enumerate() {
            self.store(Base::Frame, bytes - 16 - 8 * i as i32, *r, Elem::I8);
        }
        for (i, r) in Self::PINS.iter().take(self.frame.pinned).enumerate() {
            self.store(Base::Frame, self.frame.pin_save + 8 * i as i32, *r, Elem::I8);
        }
        self.mov(RBX, PARAMETERS[0]);
    }

    fn epilogue(&mut self) {
        let bytes = self.frame.bytes;
        for (i, r) in Self::PINS.iter().take(self.frame.pinned).enumerate() {
            self.load(*r, Base::Frame, self.frame.pin_save + 8 * i as i32, Elem::I8);
        }
        for (i, r) in Self::CACHED.iter().take(self.frame.cached).enumerate() {
            self.load(*r, Base::Frame, bytes - 16 - 8 * i as i32, Elem::I8);
        }
        self.load(RBX, Base::Frame, bytes - 8, Elem::I8);
        self.code.byte(0xC9); // leave
        self.code.byte(0xC3); // ret
    }

    fn mov(&mut self, dst: Reg, src: Reg) {
        if dst != src {
            self.rr(WIDE, &[0x89], src, dst);
        }
    }

    fn imm(&mut self, dst: Reg, value: i64) {
        if value == 0 {
            self.rr(NARROW, &[0x31], dst, dst); // xor clears the whole register
        } else if let Ok(v) = u32::try_from(value) {
            self.head(NARROW, 0, 0, dst, &[0xB8 | dst & 7]); // zero-extends
            self.code.word(v);
        } else if let Ok(v) = i32::try_from(value) {
            self.rr(WIDE, &[0xC7], 0, dst); // sign-extends
            self.code.word(v as u32);
        } else {
            self.head(WIDE, 0, 0, dst, &[0xB8 | dst & 7]);
            self.code.bytes.extend_from_slice(&value.to_le_bytes());
        }
    }

    fn load(&mut self, dst: Reg, base: Base, offset: i32, elem: Elem) {
        let (form, opcode) = load_form(elem);
        let (base, disp) = self.at(base, offset);
        self.rm(form, opcode, dst, base, disp);
    }

    fn store(&mut self, base: Base, offset: i32, src: Reg, elem: Elem) {
        let (form, opcode) = store_form(elem);
        let (base, disp) = self.at(base, offset);
        self.rm(form, opcode, src, base, disp);
    }

    fn address(&mut self, dst: Reg, base: Base, offset: i32) {
        let (base, disp) = self.at(base, offset);
        self.rm(WIDE, &[0x8D], dst, base, disp);
    }

    fn element_load(&mut self, dst: Reg, data: Reg, index: Reg, elem: Elem) {
        let (form, opcode) = load_form(elem);
        self.rx(form, opcode, dst, data, index, elem.width());
    }

    fn element_store(&mut self, data: Reg, index: Reg, src: Reg, elem: Elem) {
        let (form, opcode) = store_form(elem);
        self.rx(form, opcode, src, data, index, elem.width());
    }

    fn element_address(&mut self, dst: Reg, data: Reg, index: Reg, width: u8) {
        self.rx(WIDE, &[0x8D], dst, data, index, width);
    }

    fn binop(&mut self, op: BinOp, dst: Reg, lhs: Reg, rhs: Reg) {
        debug_assert!(dst == lhs || dst != rhs, "the right operand would be overwritten first");
        let shift = match op {
            BinOp::Div | BinOp::Rem | BinOp::DivUn | BinOp::RemUn => {
                debug_assert!(rhs != RAX && rhs != RDX);
                self.mov(RAX, lhs);
                if matches!(op, BinOp::Div | BinOp::Rem) {
                    self.code.bytes.extend_from_slice(&[0x48, 0x99]); // cqo
                    self.rr(WIDE, &[0xF7], 7, rhs); // idiv
                } else {
                    self.imm(RDX, 0);
                    self.rr(WIDE, &[0xF7], 6, rhs); // div
                }
                let answer = if matches!(op, BinOp::Div | BinOp::DivUn) { RAX } else { RDX };
                return self.mov(dst, answer);
            }
            BinOp::Shl => 4,
            BinOp::Shr => 7,
            BinOp::ShrUn => 5,
            BinOp::Mul => {
                self.mov(dst, lhs);
                return self.rr(WIDE, &[0x0F, 0xAF], dst, rhs);
            }
            BinOp::Add | BinOp::Sub | BinOp::And | BinOp::Or | BinOp::Xor => {
                let opcode = match op {
                    BinOp::Add => 0x01,
                    BinOp::Sub => 0x29,
                    BinOp::And => 0x21,
                    BinOp::Or => 0x09,
                    _ => 0x31,
                };
                self.mov(dst, lhs);
                return self.rr(WIDE, &[opcode], rhs, dst);
            }
        };
        // A variable count has to be in `cl`, which takes it modulo 64.
        debug_assert!(dst != RCX);
        self.mov(dst, lhs);
        self.mov(RCX, rhs);
        self.rr(WIDE, &[0xD3], shift, dst);
    }

    fn unop(&mut self, op: UnOp, dst: Reg, src: Reg) {
        match op {
            UnOp::SignExtend32 => self.rr(WIDE, &[0x63], dst, src),
            UnOp::Neg | UnOp::Not => {
                self.mov(dst, src);
                self.rr(WIDE, &[0xF7], if op == UnOp::Neg { 3 } else { 2 }, dst);
            }
        }
    }

    fn compare(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg) {
        self.cmp(lhs, rhs);
        self.set(condition(cond), dst);
    }

    fn jump(&mut self, to: Label) {
        self.code.byte(0xE9);
        self.code.refer(to, 0);
        self.code.word(0);
    }

    fn jump_if(&mut self, cond: Cond, lhs: Reg, rhs: Reg, to: Label) {
        self.cmp(lhs, rhs);
        self.jcc(condition(cond), to);
    }

    fn jump_zero(&mut self, src: Reg, non_zero: bool, to: Label) {
        self.rr(WIDE, &[0x85], src, src);
        self.jcc(if non_zero { CC_NE } else { CC_E }, to);
    }

    fn jump_if_stack_below(&mut self, limit: Reg, to: Label) {
        self.cmp(RSP, limit);
        self.jcc(CC_B, to);
    }

    fn float_binop(&mut self, op: BinOp, dst: Reg, lhs: Reg, rhs: Reg) {
        let opcode = match op {
            BinOp::Add => 0x58,
            BinOp::Mul => 0x59,
            BinOp::Sub => 0x5C,
            BinOp::Div => 0x5E,
            _ => unreachable!("the walk only asks for the four with an instruction"),
        };
        self.to_xmm(XMM0, lhs);
        self.to_xmm(XMM1, rhs);
        self.sse(0xF2, opcode, XMM0, XMM1);
        self.from_xmm(dst, XMM0);
    }

    fn float_compare(&mut self, cond: Cond, dst: Reg, lhs: Reg, rhs: Reg) {
        match cond {
            // Two flags decide these; `cmpsd` answers in one mask.
            Cond::Equal | Cond::NotEqual => {
                self.to_xmm(XMM0, lhs);
                self.to_xmm(XMM1, rhs);
                self.sse(0xF2, 0xC2, XMM0, XMM1);
                self.code.byte(if cond == Cond::Equal { 0 } else { 4 });
                self.from_xmm(dst, XMM0);
                self.rr(NARROW, &[0x83], 4, dst); // and dst, 1
                self.code.byte(1);
            }
            _ => {
                let cc = self.ucomi(cond, lhs, rhs);
                self.set(cc, dst);
            }
        }
    }

    fn float_jump_if(&mut self, cond: Cond, lhs: Reg, rhs: Reg, to: Label) {
        let cc = self.ucomi(cond, lhs, rhs);
        match cond {
            // Unordered sets the zero flag too, and is not equal.
            Cond::Equal => {
                let apart = self.code.fresh();
                self.jcc(CC_P, apart);
                self.jcc(cc, to);
                self.code.bind(apart);
            }
            Cond::NotEqual => {
                self.jcc(CC_P, to);
                self.jcc(cc, to);
            }
            _ => self.jcc(cc, to),
        }
    }

    fn int_to_float(&mut self, dst: Reg, src: Reg) {
        // Cleared first: the conversion writes only the low half, and would
        // otherwise wait for whatever wrote the register before.
        self.sse(0x66, 0x57, XMM0, XMM0);
        self.rr(Form { prefix: Some(0xF2), ..WIDE }, &[0x0F, 0x2A], XMM0, src);
        self.from_xmm(dst, XMM0);
    }

    fn float_width(&mut self, how: Width, dst: Reg, src: Reg) {
        self.to_xmm(XMM0, src);
        if how != Width::Widen {
            self.sse(0xF2, 0x5A, XMM0, XMM0); // cvtsd2ss
        }
        if how != Width::Narrow {
            self.sse(0xF3, 0x5A, XMM0, XMM0); // cvtss2sd
        }
        self.from_xmm(dst, XMM0);
    }

    fn float_to_int(&mut self, dst: Reg, src: Reg, wide: bool) {
        self.to_xmm(XMM0, src);
        self.rr(Form { prefix: Some(0xF2), ..WIDE }, &[0x0F, 0x2C], dst, XMM0);
        let (done, nan) = (self.code.fresh(), self.code.fresh());
        // Anything that does not fit comes back as the most negative number,
        // the only value subtracting one from overflows.
        self.rr(WIDE, &[0x83], 7, dst); // cmp dst, 1
        self.code.byte(1);
        self.jcc(CC_NO, done);
        self.sse(0x66, 0x57, XMM1, XMM1);
        self.sse(0x66, 0x2E, XMM0, XMM1);
        self.jcc(CC_P, nan);
        self.jcc(CC_B, done); // too negative: already right
        self.imm(dst, i64::MAX);
        self.jump(done);
        self.code.bind(nan);
        self.imm(dst, 0);
        self.code.bind(done);
        if !wide {
            for (bound, cc) in [(i32::MAX as i64, CC_G), (i32::MIN as i64, CC_L)] {
                self.imm(R11, bound);
                self.cmp(dst, R11);
                self.rr(WIDE, &[0x0F, 0x40 | cc], dst, R11); // cmovcc
            }
        }
    }

    fn call_helper(&mut self, helper: usize, args: &[Arg]) {
        // Nothing an argument is read from is an argument register, so the
        // order does not matter.
        for (i, arg) in args.iter().enumerate() {
            let on_stack = i >= PARAMETERS.len();
            let r = if on_stack { RAX } else { PARAMETERS[i] };
            match arg {
                Arg::Imm(v) => self.imm(r, *v),
                Arg::Frame(at) => self.load(r, Base::Frame, *at, Elem::I8),
                Arg::Address(at) => self.address(r, Base::Frame, *at),
                Arg::Incoming(n) => self.load(r, Base::Args, 8 * *n as i32, Elem::I8),
            }
            if on_stack {
                self.store(Base::Frame, 8 * i as i32, r, Elem::I8);
            }
        }
        self.imm(RAX, helper as i64);
        self.rr(NARROW, &[0xFF], 2, RAX);
    }

    fn call_code(&mut self, target: Option<Reg>) {
        let outgoing = self.frame.outgoing();
        // Out of the way first: it may be the register the argument goes in.
        if let Some(t) = target {
            self.mov(RAX, t);
        }
        self.address(PARAMETERS[0], Base::Frame, outgoing);
        match target {
            Some(_) => self.rr(NARROW, &[0xFF], 2, RAX),
            None => {
                self.code.byte(0xE8);
                self.code.refer(Label::Start, 0);
                self.code.word(0);
            }
        }
    }
}

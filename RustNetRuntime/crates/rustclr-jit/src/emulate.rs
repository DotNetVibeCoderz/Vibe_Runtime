//! Runs AArch64 and RISC-V code on a machine that is neither.
//!
//! The development host is x86-64, and a code generator nobody can run is a
//! code generator nobody has tested. These two interpreters execute exactly the
//! instructions [`crate::aarch64`] and [`crate::riscv64`] emit -- anything else
//! panics, with the word -- on the process's own memory, so the same programs,
//! the same heap and the same helpers run through the other machines' code.
//!
//! They are stricter than hardware where that catches mistakes: every register
//! a call may clobber is overwritten after one, the stack pointer has to be
//! aligned, and the registers a callee must preserve are checked on the way
//! out.
//!
//! What this cannot show is anything the hardware does beyond the
//! architecture's text: caches that need flushing, the kernel's page tables.
//! That is what running on the machine is for.

use crate::alloc;
use std::cell::{Cell, RefCell};

/// Machine stack for emulated code, per thread. The tier's own limit is
/// smaller: see [`stack_limit`].
const STACK: usize = 4 << 20;
/// Where the outermost call returns to.
const HOME: u64 = 0x0DDC_0DE0_0000_0000;
/// What a clobbered register holds.
const JUNK: u64 = 0xBAD0_BAD0_BAD0_BAD8;

thread_local! {
    static STACK_MEMORY: RefCell<Vec<u128>> = const { RefCell::new(Vec::new()) };
    /// The stack pointer the next call starts from; 0 for the top.
    static STACK_AT: Cell<u64> = const { Cell::new(0) };
}

fn stack_bounds() -> (u64, u64) {
    STACK_MEMORY.with(|s| {
        let mut s = s.borrow_mut();
        if s.is_empty() {
            s.resize(STACK / 16, 0);
        }
        let low = s.as_ptr() as u64;
        (low, low + STACK as u64)
    })
}

/// Where the next call would start, and the lowest address it may reach.
pub fn own_stack() -> (i64, i64) {
    let (low, high) = stack_bounds();
    let at = STACK_AT.get();
    (if at == 0 { high } else { at } as i64, low as i64)
}

/// Runs `body` with a stack pointer below whatever is already running.
fn on_stack(body: impl FnOnce(u64) -> i64) -> i64 {
    let before = STACK_AT.get();
    let sp = if before == 0 { stack_bounds().1 } else { before };
    let out = body(sp);
    STACK_AT.set(before);
    out
}

/// Calls the helper at `target` if it is one.
///
/// # Safety
///
/// `arguments` are what emitted code passed a helper.
unsafe fn helper(target: u64, arguments: [u64; 6], sp: u64) -> Option<u64> {
    if !alloc::helpers().contains(&(target as usize)) {
        return None;
    }
    assert_eq!(sp % 16, 0, "a helper called with a misaligned stack");
    STACK_AT.set(sp);
    // SAFETY: `target` is one of the crate's own helpers. They take at most
    // six integers and answer with one; passing more than one takes is
    // harmless under every C convention.
    let f: extern "C" fn(u64, u64, u64, u64, u64, u64) -> u64 = unsafe { core::mem::transmute(target as usize) };
    let [a, b, c, d, e, g] = arguments;
    Some(f(a, b, c, d, e, g))
}

/// SAFETY: emitted code only addresses its frame, its arguments and what the
/// runtime handed it.
unsafe fn read(at: u64, width: u32) -> u64 {
    assert!(at > 0xFFFF, "a read through null ({at:#x})");
    unsafe {
        match width {
            0 => (at as *const u8).read() as u64,
            1 => (at as *const u16).read_unaligned() as u64,
            2 => (at as *const u32).read_unaligned() as u64,
            _ => (at as *const u64).read_unaligned(),
        }
    }
}

/// SAFETY: as for [`read`].
unsafe fn write(at: u64, width: u32, value: u64) {
    assert!(at > 0xFFFF, "a write through null ({at:#x})");
    unsafe {
        match width {
            0 => (at as *mut u8).write(value as u8),
            1 => (at as *mut u16).write_unaligned(value as u16),
            2 => (at as *mut u32).write_unaligned(value as u32),
            _ => (at as *mut u64).write_unaligned(value),
        }
    }
}

/// The low `bits` of `v`, sign-extended.
fn signed(v: u64, bits: u32) -> i64 {
    ((v << (64 - bits)) as i64) >> (64 - bits)
}

/// Runs AArch64 code from `entry` on an argument array.
///
/// # Safety
///
/// See [`crate::Arch::run`].
pub unsafe fn arm64(entry: *const u8, words: *mut i64) -> i64 {
    on_stack(|top| {
        // x0-x30, and `sp` or zero at 31, depending on who asks.
        let mut x = [0u64; 31];
        for (i, r) in x.iter_mut().enumerate() {
            *r = JUNK + i as u64;
        }
        let mut sp = top;
        let mut d = [0f64; 2];
        let (mut n, mut z, mut c, mut v) = (false, false, false, false);
        x[0] = words as u64;
        x[30] = HOME;
        let mut pc = entry as u64;
        loop {
            // SAFETY: control only reaches words this crate emitted.
            let w = unsafe { read(pc, 2) } as u32;
            let (rd, rn, rm) = ((w & 31) as usize, (w >> 5 & 31) as usize, (w >> 16 & 31) as usize);
            macro_rules! get {
                ($r:expr) => {
                    if $r == 31 { 0 } else { x[$r] }
                };
            }
            macro_rules! base {
                ($r:expr) => {
                    if $r == 31 { sp } else { x[$r] }
                };
            }
            macro_rules! set {
                ($r:expr, $value:expr) => {{
                    let value = $value;
                    if $r != 31 {
                        x[$r] = value;
                    }
                }};
            }
            let mut next = pc.wrapping_add(4);
            let holds = |cc: u32, n: bool, z: bool, c: bool, v: bool| {
                let base = match cc >> 1 {
                    0 => z,
                    1 => c,
                    2 => n,
                    3 => v,
                    4 => c && !z,
                    5 => n == v,
                    6 => n == v && !z,
                    _ => true,
                };
                base != (cc & 1 == 1)
            };
            let mut transfer = false;
            if w & 0xBF80_0000 == 0x9100_0000 || w & 0xBF80_0000 == 0x9180_0000 {
                // add/sub immediate
                let imm = ((w >> 10 & 0xFFF) as u64) << (if w >> 22 & 1 == 1 { 12 } else { 0 });
                let value = if w >> 30 & 1 == 1 { base!(rn).wrapping_sub(imm) } else { base!(rn).wrapping_add(imm) };
                if rd == 31 {
                    sp = value;
                    assert_eq!(sp % 16, 0, "a misaligned stack pointer");
                } else {
                    x[rd] = value;
                }
            } else if w & 0x9F80_0000 == 0x9280_0000 {
                // movn, movz, movk
                let shift = (w >> 21 & 3) * 16;
                let imm = ((w >> 5 & 0xFFFF) as u64) << shift;
                match w >> 29 & 3 {
                    0 => x[rd] = !imm,
                    2 => x[rd] = imm,
                    3 => x[rd] = x[rd] & !(0xFFFF << shift) | imm,
                    _ => panic!("unknown AArch64 instruction {w:#010x}"),
                }
            } else if w & 0xFFE0_FFFF == 0xEB20_63FF {
                // cmp sp, xm
                let (a, b) = (sp, get!(rm));
                let r = a.wrapping_sub(b);
                (n, z, c) = ((r as i64) < 0, r == 0, a >= b);
                v = ((a ^ b) & (a ^ r)) >> 63 == 1;
            } else if w & 0xFFE0_FC00 == 0xAA20_0000 {
                set!(rd, get!(rn) | !get!(rm));
            } else if matches!(w >> 24, 0x8A | 0xAA | 0xCA | 0x8B | 0xCB | 0xEB) && w & 0x00E0_0000 == 0 {
                let (a, b) = (get!(rn), get!(rm) << (w >> 10 & 63));
                let r = match w >> 24 {
                    0x8A => a & b,
                    0xAA => a | b,
                    0xCA => a ^ b,
                    0x8B => a.wrapping_add(b),
                    _ => a.wrapping_sub(b),
                };
                if w >> 24 == 0xEB {
                    (n, z, c) = ((r as i64) < 0, r == 0, a >= b);
                    v = ((a ^ b) & (a ^ r)) >> 63 == 1;
                }
                set!(rd, r);
            } else if w & 0xFFE0_0000 == 0x9AC0_0000 {
                let (a, b) = (get!(rn), get!(rm));
                let r = match w >> 10 & 63 {
                    2 => a.checked_div(b).unwrap_or(0),
                    3 if b == 0 => 0,
                    3 => (a as i64).wrapping_div(b as i64) as u64,
                    8 => a << (b & 63),
                    9 => a >> (b & 63),
                    10 => ((a as i64) >> (b & 63)) as u64,
                    _ => panic!("unknown AArch64 instruction {w:#010x}"),
                };
                set!(rd, r);
            } else if w & 0xFFE0_0000 == 0x9B00_0000 {
                let ra = (w >> 10 & 31) as usize;
                let product = get!(rn).wrapping_mul(get!(rm));
                let r = if w >> 15 & 1 == 1 { get!(ra).wrapping_sub(product) } else { get!(ra).wrapping_add(product) };
                set!(rd, r);
            } else if w & 0xFFE0_0C00 == 0x9A80_0400 {
                // csinc
                let r = if holds(w >> 12 & 15, n, z, c, v) { get!(rn) } else { get!(rm).wrapping_add(1) };
                set!(rd, r);
            } else if w & 0xFFFF_FC00 == 0x9340_7C00 {
                set!(rd, get!(rn) as i32 as i64 as u64);
            } else if w & 0x3F00_0000 == 0x3900_0000 || w & 0x3F20_FC00 == 0x3820_6800 || w & 0x3F20_FC00 == 0x3820_7800 {
                // load and store: a scaled immediate, or an index
                let size = w >> 30;
                let offset = if w & 0x0100_0000 != 0 {
                    ((w >> 10 & 0xFFF) as u64) << size
                } else {
                    get!(rm) << (if w >> 12 & 1 == 1 { size } else { 0 })
                };
                let at = base!(rn).wrapping_add(offset);
                // SAFETY: see `read`.
                unsafe {
                    match w >> 22 & 3 {
                        0 => write(at, size, get!(rd)),
                        1 => set!(rd, read(at, size)),
                        2 if size < 3 => set!(rd, signed(read(at, size), 8 << size) as u64),
                        _ => panic!("unknown AArch64 instruction {w:#010x}"),
                    }
                }
            } else if w & 0x7C00_0000 == 0x1400_0000 {
                // b, bl
                if w >> 31 == 1 {
                    x[30] = next;
                }
                next = pc.wrapping_add((signed(w as u64, 26) * 4) as u64);
            } else if w & 0xFF00_0010 == 0x5400_0000 {
                if holds(w & 15, n, z, c, v) {
                    next = pc.wrapping_add((signed((w >> 5) as u64, 19) * 4) as u64);
                }
            } else if w & 0xFE00_0000 == 0xB400_0000 {
                if (get!(rd) != 0) == (w >> 24 & 1 == 1) {
                    next = pc.wrapping_add((signed((w >> 5) as u64, 19) * 4) as u64);
                }
            } else if w & 0xFFFF_FC1F == 0xD63F_0000 {
                x[30] = next;
                next = x[rn];
                transfer = true;
            } else if w == 0xD65F_03C0 {
                next = x[30];
                if next == HOME {
                    break;
                }
            } else {
                match w & 0xFFFF_FC00 {
                    0x9E67_0000 => d[rd] = f64::from_bits(get!(rn)),
                    0x9E66_0000 => set!(rd, d[rn].to_bits()),
                    0x9E62_0000 => d[rd] = get!(rn) as i64 as f64,
                    // `fcvt`: a `float` is the low half of the register.
                    0x1E62_4000 => d[rd] = f64::from_bits((d[rn] as f32).to_bits() as u64),
                    0x1E22_C000 => d[rd] = f32::from_bits(d[rn].to_bits() as u32) as f64,
                    0x9E78_0000 => set!(rd, d[rn] as i64 as u64),
                    0x1E78_0000 => set!(rd, d[rn] as i32 as u32 as u64),
                    _ => match w & 0xFFE0_FC00 {
                        0x1E60_2800 => d[rd] = d[rn] + d[rm],
                        0x1E60_3800 => d[rd] = d[rn] - d[rm],
                        0x1E60_0800 => d[rd] = d[rn] * d[rm],
                        0x1E60_1800 => d[rd] = d[rn] / d[rm],
                        0x1E60_2000 => {
                            (n, z, c, v) = match d[rn].partial_cmp(&d[rm]) {
                                Some(core::cmp::Ordering::Less) => (true, false, false, false),
                                Some(core::cmp::Ordering::Equal) => (false, true, true, false),
                                Some(core::cmp::Ordering::Greater) => (false, false, true, false),
                                None => (false, false, true, true),
                            }
                        }
                        _ => panic!("unknown AArch64 instruction {w:#010x}"),
                    },
                }
            }
            if transfer {
                // SAFETY: the arguments are those of the call being made.
                if let Some(answer) = unsafe { helper(next, [x[0], x[1], x[2], x[3], x[4], x[5]], sp) } {
                    next = x[30];
                    x[1..18].fill(JUNK);
                    d = [f64::from_bits(JUNK); 2];
                    x[0] = answer;
                }
            }
            pc = next;
        }
        assert_eq!(sp, top, "the stack pointer was not restored");
        for (i, r) in x.iter().enumerate().take(29).skip(19) {
            assert_eq!(*r, JUNK + i as u64, "x{i} was not restored");
        }
        x[0] as i64
    })
}

/// Runs RISC-V code from `entry` on an argument array.
///
/// # Safety
///
/// See [`crate::Arch::run`].
pub unsafe fn riscv64(entry: *const u8, words: *mut i64) -> i64 {
    /// `sp`, and the registers a callee preserves.
    const KEPT: [usize; 13] = [2, 8, 9, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27];
    on_stack(|top| {
        let mut x = [0u64; 32];
        for (i, r) in x.iter_mut().enumerate() {
            *r = JUNK + i as u64;
        }
        x[2] = top;
        x[10] = words as u64;
        x[1] = HOME;
        x[0] = 0;
        let mut f = [JUNK; 32];
        let before = x;
        let mut pc = entry as u64;
        loop {
            // SAFETY: control only reaches words this crate emitted.
            let w = unsafe { read(pc, 2) } as u32;
            let (rd, a, b) = ((w >> 7 & 31) as usize, x[(w >> 15 & 31) as usize], x[(w >> 20 & 31) as usize]);
            let (funct3, funct7) = (w >> 12 & 7, w >> 25);
            let imm = (w as i32 >> 20) as i64 as u64;
            let mut next = pc.wrapping_add(4);
            let mut transfer = false;
            let unknown = || -> ! { panic!("unknown RISC-V instruction {w:#010x}") };
            match w & 0x7F {
                0x37 => x[rd] = (w & 0xFFFF_F000) as i32 as i64 as u64,
                0x13 => {
                    x[rd] = match funct3 {
                        0 => a.wrapping_add(imm),
                        1 if funct7 >> 1 == 0 => a << (imm & 63),
                        2 => ((a as i64) < imm as i64) as u64,
                        3 => (a < imm) as u64,
                        4 => a ^ imm,
                        6 => a | imm,
                        7 => a & imm,
                        _ => unknown(),
                    }
                }
                0x1B if funct3 == 0 => x[rd] = a.wrapping_add(imm) as i32 as i64 as u64,
                0x33 => {
                    let (sa, sb) = (a as i64, b as i64);
                    x[rd] = match (funct7, funct3) {
                        (0, 0) => a.wrapping_add(b),
                        (0x20, 0) => a.wrapping_sub(b),
                        (0, 1) => a << (b & 63),
                        (0, 2) => (sa < sb) as u64,
                        (0, 3) => (a < b) as u64,
                        (0, 4) => a ^ b,
                        (0, 5) => a >> (b & 63),
                        (0x20, 5) => (sa >> (b & 63)) as u64,
                        (0, 6) => a | b,
                        (0, 7) => a & b,
                        (1, 0) => a.wrapping_mul(b),
                        (1, 4) => if b == 0 { u64::MAX } else { sa.wrapping_div(sb) as u64 },
                        (1, 5) => a.checked_div(b).unwrap_or(u64::MAX),
                        (1, 6) => if b == 0 { a } else { sa.wrapping_rem(sb) as u64 },
                        (1, 7) => a.checked_rem(b).unwrap_or(a),
                        _ => unknown(),
                    }
                }
                // SAFETY, for both: see `read`.
                0x03 => {
                    let raw = unsafe { read(a.wrapping_add(imm), funct3 & 3) };
                    x[rd] = if funct3 < 3 { signed(raw, 8 << funct3) as u64 } else { raw };
                }
                0x23 => {
                    let offset = signed((funct7 << 5 | w >> 7 & 31) as u64, 12) as u64;
                    unsafe { write(a.wrapping_add(offset), funct3, b) };
                }
                0x63 => {
                    let taken = match funct3 {
                        0 => a == b,
                        1 => a != b,
                        4 => (a as i64) < b as i64,
                        5 => a as i64 >= b as i64,
                        6 => a < b,
                        7 => a >= b,
                        _ => unknown(),
                    };
                    if taken {
                        let v = (w >> 31) << 12 | (w >> 7 & 1) << 11 | (w >> 25 & 0x3F) << 5 | (w >> 8 & 15) << 1;
                        next = pc.wrapping_add(signed(v as u64, 13) as u64);
                    }
                }
                0x6F => {
                    let v = (w >> 31) << 20 | (w >> 12 & 0xFF) << 12 | (w >> 20 & 1) << 11 | (w >> 21 & 0x3FF) << 1;
                    x[rd] = next;
                    next = pc.wrapping_add(signed(v as u64, 21) as u64);
                }
                0x53 => {
                    let (rs1, rs2) = ((w >> 15 & 31) as usize, (w >> 20 & 31) as usize);
                    let (l, r) = (f64::from_bits(f[rs1]), f64::from_bits(f[rs2]));
                    // A `float` in a register has every bit above it set.
                    const BOX: u64 = 0xFFFF_FFFF << 32;
                    match (funct7, rs2, funct3) {
                        (0x01, _, 0) => f[rd] = (l + r).to_bits(),
                        (0x05, _, 0) => f[rd] = (l - r).to_bits(),
                        (0x09, _, 0) => f[rd] = (l * r).to_bits(),
                        (0x0D, _, 0) => f[rd] = (l / r).to_bits(),
                        (0x51, _, 0) => x[rd] = (l <= r) as u64,
                        (0x51, _, 1) => x[rd] = (l < r) as u64,
                        (0x51, _, 2) => x[rd] = (l == r) as u64,
                        (0x79, 0, 0) => f[rd] = a,
                        (0x71, 0, 0) => x[rd] = f[rs1],
                        (0x78, 0, 0) => f[rd] = BOX | a & 0xFFFF_FFFF,
                        (0x70, 0, 0) => x[rd] = f[rs1] as i32 as i64 as u64,
                        (0x20, 1, 0) => f[rd] = BOX | (l as f32).to_bits() as u64,
                        (0x21, 0, 0) => {
                            assert_eq!(f[rs1] & BOX, BOX, "a double where a float belongs");
                            f[rd] = (f32::from_bits(f[rs1] as u32) as f64).to_bits();
                        }
                        (0x69, 2, 0) => f[rd] = (a as i64 as f64).to_bits(),
                        // Unlike Rust's, a NaN comes out as the largest.
                        (0x61, 2, 1) => x[rd] = if l.is_nan() { i64::MAX } else { l as i64 } as u64,
                        (0x61, 0, 1) => x[rd] = if l.is_nan() { i32::MAX } else { l as i32 } as i64 as u64,
                        _ => unknown(),
                    }
                }
                0x67 if funct3 == 0 => {
                    x[rd] = next;
                    next = a.wrapping_add(imm);
                    transfer = rd == 1;
                }
                _ => unknown(),
            }
            x[0] = 0;
            if next == HOME {
                break;
            }
            if transfer {
                // SAFETY: the arguments are those of the call being made.
                if let Some(answer) = unsafe { helper(next, [x[10], x[11], x[12], x[13], x[14], x[15]], x[2]) } {
                    next = x[1];
                    for r in (5..8).chain(11..18).chain(28..32) {
                        x[r] = JUNK;
                    }
                    f = [JUNK; 32];
                    x[10] = answer;
                }
            }
            pc = next;
        }
        for r in KEPT {
            assert_eq!(x[r], before[r], "x{r} was not restored");
        }
        x[10] as i64
    })
}

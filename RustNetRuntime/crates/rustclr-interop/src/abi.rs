//! Where the C calling conventions put an argument.
//!
//! One set of rules serves both directions: a call out of the runtime writes
//! its arguments to these places, and a call back into it reads them there.
//! All four conventions are here on every machine, so that they can all be
//! tested on one.

use alloc::vec::Vec;

/// A 64-bit calling convention.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Abi {
    /// Windows on x86-64.
    Win64,
    /// Everything else on x86-64.
    SysV,
    /// AArch64 (AAPCS64).
    Arm64,
    /// RISC-V with hardware `double` (LP64D).
    RiscV,
}

/// The one of this machine.
pub const HERE: Abi = if cfg!(target_arch = "aarch64") {
    Abi::Arm64
} else if cfg!(target_arch = "riscv64") {
    Abi::RiscV
} else if cfg!(windows) {
    Abi::Win64
} else {
    Abi::SysV
};

/// A register, by its number in its set, or a word of the stack.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Place {
    Int(usize),
    Float(usize),
    Stack(usize),
}

/// Some bytes of a struct that travel together.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Part {
    pub float: bool,
    pub at: usize,
    pub size: usize,
}

/// A number in a struct: where it is, how wide, and of which kind.
pub type Field = (usize, usize, bool);

/// How a type is passed.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Shape {
    Int,
    Float,
    /// In registers, or on the stack when there are not enough.
    Parts { size: usize, parts: Vec<Part> },
    /// All of it on the stack.
    Memory { size: usize },
    /// The address of a copy; as a result, the caller says where.
    Pointer { size: usize },
}

fn words(size: usize) -> impl Iterator<Item = Part> {
    (0..size.div_ceil(8)).map(move |n| Part { float: false, at: n * 8, size: (size - n * 8).min(8) })
}

impl Abi {
    /// How a struct of `size` bytes with these numbers in it is passed.
    pub fn of_struct(self, size: usize, fields: &[Field]) -> Shape {
        let floats = !fields.is_empty() && fields.iter().all(|f| f.2);
        match self {
            Abi::Win64 => match size {
                1 | 2 | 4 | 8 => Shape::Parts { size, parts: words(size).collect() },
                _ => Shape::Pointer { size },
            },
            Abi::SysV if size > 16 || fields.iter().any(|(at, width, _)| at % width != 0) => Shape::Memory { size },
            Abi::SysV => {
                let float = |n: usize| fields.iter().any(|f| f.0 / 8 == n) && fields.iter().all(|f| f.0 / 8 != n || f.2);
                Shape::Parts { size, parts: words(size).enumerate().map(|(n, w)| Part { float: float(n), ..w }).collect() }
            }
            // One to four of the same floating-point type, each in a register.
            Abi::Arm64 if floats && fields.len() <= 4 && fields.iter().all(|f| f.1 == fields[0].1) => {
                Shape::Parts { size, parts: fields.iter().map(|&(at, size, float)| Part { float, at, size }).collect() }
            }
            Abi::Arm64 | Abi::RiscV if size > 16 => Shape::Pointer { size },
            // One or two numbers, at least one of them floating-point.
            Abi::RiscV if matches!(fields.len(), 1 | 2) && fields.iter().any(|f| f.2) => {
                Shape::Parts { size, parts: fields.iter().map(|&(at, size, float)| Part { float, at, size }).collect() }
            }
            Abi::Arm64 | Abi::RiscV => Shape::Parts { size, parts: words(size).collect() },
        }
    }

    fn int_registers(self) -> usize {
        match self {
            Abi::Win64 => 4,
            Abi::SysV => 6,
            Abi::Arm64 | Abi::RiscV => 8,
        }
    }

    /// Where the parts of a result come back. A [`Shape::Pointer`] or a
    /// [`Shape::Memory`] is written where the caller said instead.
    pub fn result(self, shape: &Shape) -> Vec<(Part, Place)> {
        let (mut ints, mut floats) = (0, 0);
        let mut next = |p: Part| {
            let n = if p.float { &mut floats } else { &mut ints };
            *n += 1;
            (p, if p.float { Place::Float(*n - 1) } else { Place::Int(*n - 1) })
        };
        match shape {
            Shape::Int => [next(Part { float: false, at: 0, size: 8 })].into(),
            Shape::Float => [next(Part { float: true, at: 0, size: 8 })].into(),
            Shape::Parts { parts, .. } => parts.iter().copied().map(next).collect(),
            Shape::Memory { .. } | Shape::Pointer { .. } => Vec::new(),
        }
    }

    /// Whether the address for a result is the first argument; on AArch64 it
    /// has a register of its own.
    pub fn result_address_is_argument(self) -> bool {
        self != Abi::Arm64
    }
}

/// Gives out the places, one argument after another.
#[derive(Debug, Clone, Copy)]
pub struct Places {
    abi: Abi,
    ints: usize,
    floats: usize,
    stack: usize,
}

impl Places {
    pub fn new(abi: Abi) -> Self {
        Places { abi, ints: 0, floats: 0, stack: 0 }
    }

    /// Words of the stack in use.
    pub fn on_stack(&self) -> usize {
        self.stack
    }

    fn push(&mut self) -> Place {
        self.stack += 1;
        Place::Stack(self.stack - 1)
    }

    fn one(&mut self, float: bool) -> Place {
        let registers = self.abi.int_registers();
        if self.abi == Abi::Win64 {
            // By position, whichever set it is in.
            let n = self.ints;
            self.ints += 1;
            return match (n < registers, float) {
                (false, _) => self.push(),
                (true, false) => Place::Int(n),
                (true, true) => Place::Float(n),
            };
        }
        if float && self.floats < 8 {
            self.floats += 1;
            return Place::Float(self.floats - 1);
        }
        // RISC-V goes on in the other set when one is full.
        if self.ints < registers && (!float || self.abi == Abi::RiscV) {
            self.ints += 1;
            return Place::Int(self.ints - 1);
        }
        self.push()
    }

    /// The places of the next argument.
    pub fn next(&mut self, shape: &Shape) -> Vec<(Part, Place)> {
        let whole = |float| Part { float, at: 0, size: 8 };
        match shape {
            Shape::Int | Shape::Pointer { .. } => [(whole(false), self.one(false))].into(),
            Shape::Float => [(whole(true), self.one(true))].into(),
            Shape::Memory { size } => words(*size).map(|p| (p, self.push())).collect(),
            Shape::Parts { size, parts } => {
                let floats = parts.iter().filter(|p| p.float).count();
                let ints = parts.len() - floats;
                let room = self.floats + floats <= 8 && self.ints + ints <= self.abi.int_registers();
                match self.abi {
                    _ if room => parts.iter().map(|p| (*p, self.one(p.float))).collect(),
                    Abi::Win64 => parts.iter().map(|p| (*p, self.push())).collect(),
                    Abi::SysV => words(*size).map(|p| (p, self.push())).collect(),
                    Abi::Arm64 => {
                        // What did not fit closes that set of registers.
                        if floats > 0 {
                            self.floats = 8;
                        } else {
                            self.ints = 8;
                        }
                        words(*size).map(|p| (p, self.push())).collect()
                    }
                    // As whole numbers, and the last may be half in a register.
                    Abi::RiscV => words(*size).map(|p| (p, self.one(false))).collect(),
                }
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use Place::{Float as F, Int as I, Stack as S};

    fn places(abi: Abi, shapes: &[Shape]) -> Vec<Vec<Place>> {
        let mut at = Places::new(abi);
        shapes.iter().map(|s| at.next(s).into_iter().map(|p| p.1).collect()).collect()
    }

    const DOUBLES: [Field; 2] = [(0, 8, true), (8, 8, true)];
    const MIXED: [Field; 2] = [(0, 8, true), (8, 4, false)];

    #[test]
    fn small_structs_travel_in_registers() {
        let two = |abi: Abi, f: &[Field]| places(abi, &[Shape::Int, abi.of_struct(16, f), Shape::Float]);
        assert_eq!(two(Abi::SysV, &DOUBLES), [[I(0)].to_vec(), [F(0), F(1)].to_vec(), [F(2)].to_vec()]);
        assert_eq!(two(Abi::Arm64, &DOUBLES), [[I(0)].to_vec(), [F(0), F(1)].to_vec(), [F(2)].to_vec()]);
        assert_eq!(two(Abi::RiscV, &DOUBLES), [[I(0)].to_vec(), [F(0), F(1)].to_vec(), [F(2)].to_vec()]);
        // Windows passes the address of a copy.
        assert_eq!(two(Abi::Win64, &DOUBLES), [[I(0)].to_vec(), [I(1)].to_vec(), [F(2)].to_vec()]);
        assert_eq!(two(Abi::SysV, &MIXED), [[I(0)].to_vec(), [F(0), I(1)].to_vec(), [F(1)].to_vec()]);
        assert_eq!(two(Abi::Arm64, &MIXED), [[I(0)].to_vec(), [I(1), I(2)].to_vec(), [F(0)].to_vec()]);
        assert_eq!(two(Abi::RiscV, &MIXED), [[I(0)].to_vec(), [F(0), I(1)].to_vec(), [F(1)].to_vec()]);
    }

    #[test]
    fn two_floats_share_a_register_on_one_system_only() {
        let f = [(0, 4, true), (4, 4, true)];
        assert_eq!(places(Abi::SysV, &[Abi::SysV.of_struct(8, &f)]), [[F(0)].to_vec()]);
        assert_eq!(places(Abi::Arm64, &[Abi::Arm64.of_struct(8, &f)]), [[F(0), F(1)].to_vec()]);
        assert_eq!(places(Abi::RiscV, &[Abi::RiscV.of_struct(8, &f)]), [[F(0), F(1)].to_vec()]);
        assert_eq!(places(Abi::Win64, &[Abi::Win64.of_struct(8, &f)]), [[I(0)].to_vec()]);
    }

    #[test]
    fn a_struct_that_does_not_fit_goes_on_the_stack() {
        let ints = [(0, 8, false), (8, 8, false)];
        let args = |abi: Abi, before: usize| {
            let mut shapes: Vec<Shape> = (0..before).map(|_| Shape::Int).collect();
            shapes.extend([abi.of_struct(16, &ints), Shape::Int]);
            places(abi, &shapes).split_off(before)
        };
        // The register that was left is used by the next one ...
        assert_eq!(args(Abi::SysV, 5), [[S(0), S(1)].to_vec(), [I(5)].to_vec()]);
        // ... or by nobody ...
        assert_eq!(args(Abi::Arm64, 7), [[S(0), S(1)].to_vec(), [S(2)].to_vec()]);
        // ... or by the first half.
        assert_eq!(args(Abi::RiscV, 7), [[I(7), S(0)].to_vec(), [S(1)].to_vec()]);
        assert_eq!(args(Abi::Win64, 4), [[S(0)].to_vec(), [S(1)].to_vec()]);
    }

    #[test]
    fn large_structs() {
        let f: Vec<Field> = (0..4).map(|n| (n * 8, 8, true)).collect();
        assert_eq!(Abi::SysV.of_struct(32, &f), Shape::Memory { size: 32 });
        assert_eq!(Abi::Win64.of_struct(32, &f), Shape::Pointer { size: 32 });
        assert_eq!(Abi::RiscV.of_struct(32, &f), Shape::Pointer { size: 32 });
        assert_eq!(places(Abi::Arm64, &[Abi::Arm64.of_struct(32, &f)]), [[F(0), F(1), F(2), F(3)].to_vec()]);
        assert_eq!(places(Abi::SysV, &[Shape::Int, Shape::Memory { size: 20 }, Shape::Int]), [[I(0)].to_vec(), [S(0), S(1), S(2)].to_vec(), [I(1)].to_vec()]);
    }

    #[test]
    fn results() {
        let at = |abi: Abi, size, f: &[Field]| abi.result(&abi.of_struct(size, f)).into_iter().map(|p| p.1).collect::<Vec<_>>();
        assert_eq!(at(Abi::SysV, 16, &MIXED), [F(0), I(0)]);
        assert_eq!(at(Abi::Arm64, 16, &DOUBLES), [F(0), F(1)]);
        assert_eq!(at(Abi::RiscV, 16, &MIXED), [F(0), I(0)]);
        assert_eq!(at(Abi::Win64, 16, &MIXED), []);
    }
}

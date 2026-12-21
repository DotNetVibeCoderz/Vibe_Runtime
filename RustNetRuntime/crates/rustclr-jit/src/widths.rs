//! Which integer instructions operate on 32-bit values.
//!
//! Compiled code keeps every integer in a 64-bit register, an `int` as its
//! sign extension. That is exact for loads, stores, comparisons and the
//! bitwise operations, but not for arithmetic that can leave the 32-bit
//! range: `int.MaxValue + 1` is `int.MinValue` in C#, and `2147483648` in a
//! 64-bit register -- so `x + 1 < 0` answered false, and a hash computed as
//! `h * 31 + c` came out different from the interpreter's. Shifts differ too
//! (`1 << 33` is `2` on an `int`), and so does `>>>` of a negative `int`.
//!
//! This pass finds the arithmetic whose operands are 32-bit, so the walk can
//! narrow the result back to a sign-extended `int` (and mask the shift count,
//! and zero-extend before an unsigned shift).
//!
//! It is best-effort on purpose. It follows the opcodes whose result type it
//! knows from the opcode and the signature; anything else (a call, a field,
//! an object) leaves its results `Unknown`, sized by the verifier's stack
//! depth at the next instruction. An instruction with an `Unknown` operand
//! is not marked, which compiles it the way it always was: the pass can make
//! code more correct, never decline a method.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::verify::MethodAnalysis;
use rustclr_core::opcode::{Instruction, Op};
use rustclr_metadata::TypeSig;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum W {
    I32,
    I64,
    F,
    Unknown,
}

/// The 32-bit integer instructions of a method, by IL offset.
#[derive(Debug, Default, Clone)]
pub struct Widths {
    int32_ops: BTreeSet<u32>,
    /// Instructions whose operands are known to be 64-bit. Only the unsigned
    /// operations ask: for them "not 32-bit" is not good enough, because an
    /// operand this pass could not follow may well be a `uint`.
    int64_ops: BTreeSet<u32>,
}

impl Widths {
    /// Whether the integer instruction at `offset` works on `int`s.
    pub fn is_int32(&self, offset: u32) -> bool {
        self.int32_ops.contains(&offset)
    }

    /// Whether the instruction at `offset` is known to work on 64-bit values.
    pub fn is_int64(&self, offset: u32) -> bool {
        self.int64_ops.contains(&offset)
    }

    /// How many instructions were found to be 32-bit.
    pub fn len(&self) -> usize {
        self.int32_ops.len()
    }

    pub fn is_empty(&self) -> bool {
        self.int32_ops.is_empty()
    }
}

fn width_of(sig: &TypeSig) -> W {
    match sig.unwrap_modifiers() {
        TypeSig::Boolean | TypeSig::Char | TypeSig::I1 | TypeSig::U1 | TypeSig::I2 | TypeSig::U2 | TypeSig::I4 | TypeSig::U4 => W::I32,
        TypeSig::R4 | TypeSig::R8 => W::F,
        TypeSig::I8 | TypeSig::U8 => W::I64,
        // References, arrays, pointers: a machine word, never arithmetic on `int`s.
        _ => W::I64,
    }
}

fn merge(a: &[W], b: &[W]) -> Vec<W> {
    if a.len() != b.len() {
        return vec![W::Unknown; a.len().max(b.len())];
    }
    a.iter().zip(b).map(|(x, y)| if x == y { *x } else { W::Unknown }).collect()
}

/// Finds the 32-bit integer arithmetic of a method. Never fails: what it
/// cannot follow stays unmarked.
pub fn infer(instructions: &[Instruction], analysis: &MethodAnalysis, params: &[TypeSig], locals: &[TypeSig]) -> Widths {
    let mut out = Widths::default();
    let param_w: Vec<W> = params.iter().map(width_of).collect();
    let local_w: Vec<W> = locals.iter().map(width_of).collect();
    let mut stack: Vec<W> = Vec::new();
    let mut at_target: BTreeMap<u32, Vec<W>> = BTreeMap::new();
    let mut reachable = true;

    for (k, ins) in instructions.iter().enumerate() {
        let depth = analysis.depth_at.get(&ins.offset).copied().unwrap_or(-1);
        if depth < 0 {
            // Not reached by the verifier (dead code): nothing to mark.
            reachable = false;
            continue;
        }
        let depth = depth as usize;
        // The stack arriving here: the fall-through path's, merged with every
        // branch recorded so far; sized to the verifier's depth either way.
        let mut here = if reachable { core::mem::take(&mut stack) } else { Vec::new() };
        if let Some(t) = at_target.get(&ins.offset) {
            here = if reachable { merge(&here, t) } else { t.clone() };
        }
        if here.len() != depth {
            here = vec![W::Unknown; depth];
        }
        stack = here;
        reachable = true;

        let pop = |n: usize, s: &mut Vec<W>| -> Vec<W> {
            let at = s.len().saturating_sub(n);
            let mut v = s.split_off(at);
            while v.len() < n {
                v.insert(0, W::Unknown);
            }
            v
        };
        let record = |at_target: &mut BTreeMap<u32, Vec<W>>, target: u32, s: &[W]| {
            let merged = match at_target.get(&target) {
                Some(existing) => merge(existing, s),
                None => s.to_vec(),
            };
            at_target.insert(target, merged);
        };

        use Op::*;
        match ins.op {
            Nop | Break => {}
            LdcI4M1 | LdcI40 | LdcI41 | LdcI42 | LdcI43 | LdcI44 | LdcI45 | LdcI46 | LdcI47 | LdcI48 | LdcI4S | LdcI4 => stack.push(W::I32),
            LdcI8 => stack.push(W::I64),
            LdcR4 | LdcR8 => stack.push(W::F),
            Ldnull => stack.push(W::I64),
            Ldarg0 | Ldarg1 | Ldarg2 | Ldarg3 | LdargS | Ldarg => {
                let index = match ins.op {
                    Ldarg0 => Some(0),
                    Ldarg1 => Some(1),
                    Ldarg2 => Some(2),
                    Ldarg3 => Some(3),
                    _ => ins.operand.as_var().map(|v| v as usize),
                };
                // An instance method's argument 0 is `this`; the signature
                // lists only the others, so `params` is offset by the caller.
                stack.push(index.and_then(|i| param_w.get(i).copied()).unwrap_or(W::Unknown));
            }
            Ldloc0 | Ldloc1 | Ldloc2 | Ldloc3 | LdlocS | Ldloc => {
                let index = match ins.op {
                    Ldloc0 => Some(0),
                    Ldloc1 => Some(1),
                    Ldloc2 => Some(2),
                    Ldloc3 => Some(3),
                    _ => ins.operand.as_var().map(|v| v as usize),
                };
                stack.push(index.and_then(|i| local_w.get(i).copied()).unwrap_or(W::Unknown));
            }
            StargS | Starg | Stloc0 | Stloc1 | Stloc2 | Stloc3 | StlocS | Stloc | Pop => {
                pop(1, &mut stack);
            }
            Dup => {
                let top = stack.last().copied().unwrap_or(W::Unknown);
                stack.push(top);
            }
            Add | Sub | Mul | Div | Rem | DivUn | RemUn | AddOvf | AddOvfUn | SubOvf | SubOvfUn | MulOvf | MulOvfUn => {
                let o = pop(2, &mut stack);
                let w = match (o[0], o[1]) {
                    (W::I32, W::I32) => {
                        out.int32_ops.insert(ins.offset);
                        W::I32
                    }
                    (W::I64, W::I64) => {
                        out.int64_ops.insert(ins.offset);
                        W::I64
                    }
                    (W::I32, W::I64) | (W::I64, W::I32) => W::I64,
                    (W::F, W::F) => W::F,
                    _ => W::Unknown,
                };
                stack.push(w);
            }
            Neg | Not => {
                let w = stack.last().copied().unwrap_or(W::Unknown);
                if w == W::I32 && ins.op == Neg {
                    out.int32_ops.insert(ins.offset);
                }
            }
            And | Or | Xor => {
                let o = pop(2, &mut stack);
                stack.push(match (o[0], o[1]) {
                    (W::I32, W::I32) => W::I32,
                    (W::Unknown, _) | (_, W::Unknown) => W::Unknown,
                    _ => W::I64,
                });
            }
            Shl | Shr | ShrUn => {
                let o = pop(2, &mut stack);
                if o[0] == W::I32 {
                    out.int32_ops.insert(ins.offset);
                }
                stack.push(o[0]);
            }
            ConvI1 | ConvI2 | ConvI4 | ConvU1 | ConvU2 | ConvU4 => {
                pop(1, &mut stack);
                stack.push(W::I32);
            }
            ConvI8 | ConvU8 | ConvI | ConvU => {
                let o = pop(1, &mut stack);
                // `conv.u8` of an `int32` zero-extends; of a 64-bit value it
                // is a no-op. The walk needs to know which.
                match o[0] {
                    W::I32 => {
                        out.int32_ops.insert(ins.offset);
                    }
                    W::I64 => {
                        out.int64_ops.insert(ins.offset);
                    }
                    _ => {}
                }
                stack.push(W::I64);
            }
            ConvOvfI | ConvOvfI8 | ConvOvfU | ConvOvfU8 | ConvOvfIUn | ConvOvfI8Un | ConvOvfUUn | ConvOvfU8Un => {
                pop(1, &mut stack);
                stack.push(W::I64);
            }
            ConvOvfI1 | ConvOvfI2 | ConvOvfI4 | ConvOvfU1 | ConvOvfU2 | ConvOvfU4 | ConvOvfI1Un | ConvOvfI2Un
            | ConvOvfI4Un | ConvOvfU1Un | ConvOvfU2Un | ConvOvfU4Un => {
                pop(1, &mut stack);
                stack.push(W::I32);
            }
            ConvR4 | ConvR8 | ConvRUn => {
                pop(1, &mut stack);
                stack.push(W::F);
            }
            Ceq | Cgt | CgtUn | Clt | CltUn => {
                pop(2, &mut stack);
                stack.push(W::I32);
            }
            Beq | BeqS | BneUn | BneUnS | Bge | BgeS | Bgt | BgtS | Ble | BleS | Blt | BltS | BgeUn | BgeUnS | BgtUn | BgtUnS | BleUn | BleUnS
            | BltUn | BltUnS => {
                pop(2, &mut stack);
                if let Some(t) = ins.operand.as_target() {
                    record(&mut at_target, t, &stack);
                }
            }
            Brtrue | BrtrueS | Brfalse | BrfalseS => {
                pop(1, &mut stack);
                if let Some(t) = ins.operand.as_target() {
                    record(&mut at_target, t, &stack);
                }
            }
            Br | BrS => {
                if let Some(t) = ins.operand.as_target() {
                    record(&mut at_target, t, &stack);
                }
                reachable = false;
            }
            Ret | Throw | Rethrow => {
                stack.clear();
                reachable = false;
            }
            LdelemI1 | LdelemU1 | LdelemI2 | LdelemU2 | LdelemI4 | LdelemU4 => {
                pop(2, &mut stack);
                stack.push(W::I32);
            }
            LdelemI8 | LdelemI => {
                pop(2, &mut stack);
                stack.push(W::I64);
            }
            LdelemR4 | LdelemR8 => {
                pop(2, &mut stack);
                stack.push(W::F);
            }
            // An element address is a machine word.
            Ldelema => {
                pop(2, &mut stack);
                stack.push(W::I64);
            }
            LdindI1 | LdindU1 | LdindI2 | LdindU2 | LdindI4 | LdindU4 => {
                pop(1, &mut stack);
                stack.push(W::I32);
            }
            LdindI8 | LdindI => {
                pop(1, &mut stack);
                stack.push(W::I64);
            }
            LdindR4 | LdindR8 => {
                pop(1, &mut stack);
                stack.push(W::F);
            }
            StindI1 | StindI2 | StindI4 | StindI8 | StindI | StindR4 | StindR8 | StindRef => {
                pop(2, &mut stack);
            }
            StelemI1 | StelemI2 | StelemI4 | StelemI8 | StelemI | StelemR4 | StelemR8 | StelemRef => {
                pop(3, &mut stack);
            }
            Ldlen => {
                pop(1, &mut stack);
                stack.push(W::I64);
            }
            // Everything else: the verifier knows how deep the stack is
            // afterwards, not what is on it.
            _ => {
                if matches!(ins.op, Leave | LeaveS | Endfinally | Endfilter | Switch) {
                    if let Some(t) = ins.operand.as_target() {
                        record(&mut at_target, t, &vec![W::Unknown; 0]);
                    }
                }
                let next = instructions.get(k + 1).and_then(|n| analysis.depth_at.get(&n.offset).copied()).unwrap_or(0).max(0) as usize;
                stack = vec![W::Unknown; next];
            }
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;
    use rustclr_core::opcode::decode_all;

    fn analysis_of(ins: &[Instruction], ret: bool) -> MethodAnalysis {
        crate::analyse(ins, 8, &[], |i| if i.op == Op::Ret && ret { -1 } else { 0 }).expect("valid")
    }

    #[test]
    fn int_add_is_marked_long_add_is_not() {
        // ldarg.0; ldarg.1; add; ret
        let ins = decode_all(&[0x02, 0x03, 0x58, 0x2A]).unwrap();
        let a = analysis_of(&ins, true);
        assert!(infer(&ins, &a, &[TypeSig::I4, TypeSig::I4], &[]).is_int32(2));
        assert!(!infer(&ins, &a, &[TypeSig::I8, TypeSig::I8], &[]).is_int32(2));
        assert!(!infer(&ins, &a, &[TypeSig::R8, TypeSig::R8], &[]).is_int32(2));
    }

    #[test]
    fn a_shift_of_an_int_is_marked() {
        // ldarg.0; ldc.i4.1; shl; ret
        let ins = decode_all(&[0x02, 0x17, 0x62, 0x2A]).unwrap();
        let a = analysis_of(&ins, true);
        assert!(infer(&ins, &a, &[TypeSig::I4], &[]).is_int32(2));
        assert!(!infer(&ins, &a, &[TypeSig::I8], &[]).is_int32(2));
    }

    #[test]
    fn a_local_keeps_its_width_across_a_store() {
        // ldarg.0; stloc.0; ldloc.0; ldc.i4.1; add; ret
        let ins = decode_all(&[0x02, 0x0A, 0x06, 0x17, 0x58, 0x2A]).unwrap();
        let a = analysis_of(&ins, true);
        assert!(infer(&ins, &a, &[TypeSig::I4], &[TypeSig::I4]).is_int32(4));
    }
}

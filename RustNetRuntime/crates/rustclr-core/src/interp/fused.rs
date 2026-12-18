//! Fused instructions: register-style operands for the commonest IL runs.
//!
//! IL is a stack machine, so `x = a + b` is four dispatches -- two loads that
//! copy values onto the evaluation stack, the add, and the store that copies
//! the result back off it. Measured over Buitenzorg's apps and the conformance
//! suite (`rustnet profile --ops`), loads of locals, arguments and constants
//! are ~45 % of everything executed, and a handful of short runs (`ldarg.0;
//! ldfld`, load-load-op-store, load-load-compare-branch, `stloc x; ldloc x`)
//! cover a large share of the rest.
//!
//! When a method is compiled, each instruction that starts such a run gets a
//! [`Fused`] entry naming the locals, arguments or constants directly, the way
//! a register machine's instruction names its registers. The IL instructions
//! themselves stay where they are: a branch into the middle of a run, an
//! exception handler, a stack trace or a debugger all see the original
//! instructions and offsets. Executing a fused entry is a fast path only --
//! when its preconditions do not hold (an operand is not an `int32`, a
//! receiver is not an object), it declines and the first instruction runs the
//! ordinary way. So the semantics are the plain interpreter's by construction.
//!
//! Instruction counts are unchanged: a fused entry adds the number of IL
//! instructions it stands for. Off while a debugger is attached (it must stop
//! on every instruction) and while `--ops` counts opcodes.

use super::*;

/// An operand a fused instruction reads directly.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Src {
    Local(u16),
    Arg(u16),
    Const(i32),
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum BinOp {
    Add,
    Sub,
    Mul,
    And,
    Or,
    Xor,
    Shl,
    Shr,
    ShrUn,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Cond {
    Eq,
    NeUn,
    Ge,
    Gt,
    Le,
    Lt,
    GeUn,
    GtUn,
    LeUn,
    LtUn,
}

/// The run an instruction starts, if any. Each names how many IL
/// instructions it covers (see [`Fused::len`]).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Fused {
    None,
    /// `load a; load b; op; stloc dst` on two `int32`s.
    BinStore { a: Src, b: Src, op: BinOp, dst: u16 },
    /// `load a; load b; op` on two `int32`s (the result stays on the stack).
    Bin { a: Src, b: Src, op: BinOp },
    /// `load a; load b; b<cond> target` on two `int32`s.
    CmpBr { a: Src, b: Src, cond: Cond },
    /// `load a; brtrue / brfalse target` (`when` = branch on true).
    TestBr { a: Src, when: bool },
    /// `ldarg.0; ldfld field` with an object in `this`.
    ThisField,
    /// `stloc x; ldloc x`: store and keep the value.
    StoreLoad(u16),
    /// `load a; load b`.
    Load2(Src, Src),
}

impl Fused {
    /// IL instructions covered.
    pub(crate) const fn len(self) -> usize {
        match self {
            Fused::None => 1,
            Fused::BinStore { .. } => 4,
            Fused::Bin { .. } | Fused::CmpBr { .. } => 3,
            Fused::TestBr { .. } | Fused::ThisField | Fused::StoreLoad(_) | Fused::Load2(..) => 2,
        }
    }
}

fn src(ins: &Instruction) -> Option<Src> {
    let var = |i: &Instruction| i.operand.as_var().filter(|v| *v <= u16::MAX as u32).map(|v| v as u16);
    Some(match ins.op {
        Op::Ldloc0 => Src::Local(0),
        Op::Ldloc1 => Src::Local(1),
        Op::Ldloc2 => Src::Local(2),
        Op::Ldloc3 => Src::Local(3),
        Op::LdlocS | Op::Ldloc => Src::Local(var(ins)?),
        Op::Ldarg0 => Src::Arg(0),
        Op::Ldarg1 => Src::Arg(1),
        Op::Ldarg2 => Src::Arg(2),
        Op::Ldarg3 => Src::Arg(3),
        Op::LdargS | Op::Ldarg => Src::Arg(var(ins)?),
        Op::LdcI4M1 => Src::Const(-1),
        Op::LdcI40 => Src::Const(0),
        Op::LdcI41 => Src::Const(1),
        Op::LdcI42 => Src::Const(2),
        Op::LdcI43 => Src::Const(3),
        Op::LdcI44 => Src::Const(4),
        Op::LdcI45 => Src::Const(5),
        Op::LdcI46 => Src::Const(6),
        Op::LdcI47 => Src::Const(7),
        Op::LdcI48 => Src::Const(8),
        Op::LdcI4S | Op::LdcI4 => match ins.operand {
            Operand::I32(v) => Src::Const(v),
            _ => return None,
        },
        _ => return None,
    })
}

fn stloc(ins: &Instruction) -> Option<u16> {
    match ins.op {
        Op::Stloc0 => Some(0),
        Op::Stloc1 => Some(1),
        Op::Stloc2 => Some(2),
        Op::Stloc3 => Some(3),
        Op::StlocS | Op::Stloc => ins.operand.as_var().filter(|v| *v <= u16::MAX as u32).map(|v| v as u16),
        _ => None,
    }
}

fn ldloc(ins: &Instruction) -> Option<u16> {
    match src(ins)? {
        Src::Local(i) => Some(i),
        _ => None,
    }
}

fn binop(op: Op) -> Option<BinOp> {
    Some(match op {
        Op::Add => BinOp::Add,
        Op::Sub => BinOp::Sub,
        Op::Mul => BinOp::Mul,
        Op::And => BinOp::And,
        Op::Or => BinOp::Or,
        Op::Xor => BinOp::Xor,
        Op::Shl => BinOp::Shl,
        Op::Shr => BinOp::Shr,
        Op::ShrUn => BinOp::ShrUn,
        _ => return None,
    })
}

fn cond(op: Op) -> Option<Cond> {
    Some(match op {
        Op::Beq | Op::BeqS => Cond::Eq,
        Op::BneUn | Op::BneUnS => Cond::NeUn,
        Op::Bge | Op::BgeS => Cond::Ge,
        Op::Bgt | Op::BgtS => Cond::Gt,
        Op::Ble | Op::BleS => Cond::Le,
        Op::Blt | Op::BltS => Cond::Lt,
        Op::BgeUn | Op::BgeUnS => Cond::GeUn,
        Op::BgtUn | Op::BgtUnS => Cond::GtUn,
        Op::BleUn | Op::BleUnS => Cond::LeUn,
        Op::BltUn | Op::BltUnS => Cond::LtUn,
        _ => return None,
    })
}

/// The fused entry of every instruction (most are [`Fused::None`]).
pub(crate) fn fuse(code: &[Instruction]) -> Vec<Fused> {
    let mut out = vec![Fused::None; code.len()];
    for i in 0..code.len() {
        let at = |k: usize| code.get(i + k);
        out[i] = 'pick: {
            if let (Some(a), Some(b)) = (at(0).and_then(src), at(1).and_then(src)) {
                if let Some(op) = at(2).and_then(|x| binop(x.op)) {
                    if let Some(dst) = at(3).and_then(stloc) {
                        break 'pick Fused::BinStore { a, b, op, dst };
                    }
                    break 'pick Fused::Bin { a, b, op };
                }
                if let Some(c) = at(2).and_then(|x| cond(x.op)) {
                    break 'pick Fused::CmpBr { a, b, cond: c };
                }
            }
            if let Some(a) = at(0).and_then(src) {
                match at(1).map(|x| x.op) {
                    Some(Op::Brtrue | Op::BrtrueS) => break 'pick Fused::TestBr { a, when: true },
                    Some(Op::Brfalse | Op::BrfalseS) => break 'pick Fused::TestBr { a, when: false },
                    _ => {}
                }
            }
            if at(0).map(|x| x.op) == Some(Op::Ldarg0) && at(1).map(|x| x.op) == Some(Op::Ldfld) {
                break 'pick Fused::ThisField;
            }
            if let (Some(s), Some(l)) = (at(0).and_then(stloc), at(1).and_then(ldloc)) {
                if s == l {
                    break 'pick Fused::StoreLoad(s);
                }
            }
            if let (Some(a), Some(b)) = (at(0).and_then(src), at(1).and_then(src)) {
                break 'pick Fused::Load2(a, b);
            }
            Fused::None
        };
    }
    out
}

#[inline]
fn read_i32(f: &Frame, s: Src) -> Option<i32> {
    match s {
        Src::Const(c) => Some(c),
        Src::Local(i) => match f.locals.get(i as usize) {
            Some(Value::I32(v)) => Some(*v),
            _ => None,
        },
        Src::Arg(i) => match f.args.get(i as usize) {
            Some(Value::I32(v)) => Some(*v),
            _ => None,
        },
    }
}

#[inline]
fn read(f: &Frame, s: Src) -> Option<Value> {
    match s {
        Src::Const(c) => Some(Value::I32(c)),
        Src::Local(i) => f.locals.get(i as usize).cloned(),
        Src::Arg(i) => f.args.get(i as usize).cloned(),
    }
}

#[inline]
fn apply(op: BinOp, x: i32, y: i32) -> i32 {
    match op {
        BinOp::Add => x.wrapping_add(y),
        BinOp::Sub => x.wrapping_sub(y),
        BinOp::Mul => x.wrapping_mul(y),
        BinOp::And => x & y,
        BinOp::Or => x | y,
        BinOp::Xor => x ^ y,
        // the shift amount masked to the width, as `shift` does
        BinOp::Shl => x.wrapping_shl((y as u32) & 31),
        BinOp::Shr => x.wrapping_shr((y as u32) & 31),
        BinOp::ShrUn => ((x as u32).wrapping_shr((y as u32) & 31)) as i32,
    }
}

#[inline]
fn test(c: Cond, x: i32, y: i32) -> bool {
    match c {
        Cond::Eq => x == y,
        Cond::NeUn => x != y,
        Cond::Ge => x >= y,
        Cond::Gt => x > y,
        Cond::Le => x <= y,
        Cond::Lt => x < y,
        Cond::GeUn => (x as u32) >= (y as u32),
        Cond::GtUn => (x as u32) > (y as u32),
        Cond::LeUn => (x as u32) <= (y as u32),
        Cond::LtUn => (x as u32) < (y as u32),
    }
}

impl Interpreter {
    /// Run the fused entry `f` of instruction `pc` in the top frame. `Ok(false)`
    /// = it declined (the instruction runs the ordinary way); `Ok(true)` = done,
    /// the frame's pc and the instruction count already moved past the run.
    #[inline]
    pub(super) fn run_fused(&mut self, f: Fused, pc: usize, code: &CompiledMethod) -> ExecResult<bool> {
        let top = self.frames.len() - 1;
        let n = f.len();
        let mut backward = false;
        match f {
            Fused::None => return Ok(false),
            Fused::BinStore { a, b, op, dst } => {
                let fr = &mut self.frames[top];
                let (Some(x), Some(y)) = (read_i32(fr, a), read_i32(fr, b)) else { return Ok(false) };
                let Some(slot) = fr.locals.get_mut(dst as usize) else { return Ok(false) };
                *slot = Value::I32(apply(op, x, y));
                fr.pc = pc + n;
            }
            Fused::Bin { a, b, op } => {
                let fr = &mut self.frames[top];
                let (Some(x), Some(y)) = (read_i32(fr, a), read_i32(fr, b)) else { return Ok(false) };
                fr.stack.push(Value::I32(apply(op, x, y)));
                fr.pc = pc + n;
            }
            Fused::CmpBr { a, b, cond: c } => {
                let fr = &mut self.frames[top];
                let (Some(x), Some(y)) = (read_i32(fr, a), read_i32(fr, b)) else { return Ok(false) };
                fr.pc = if test(c, x, y) {
                    let Some(t) = code.instructions[pc + 2].operand.as_target() else { return Ok(false) };
                    let index = code.index_for(t)?;
                    backward = index <= pc;
                    index
                } else {
                    pc + n
                };
            }
            Fused::TestBr { a, when } => {
                let fr = &mut self.frames[top];
                let Some(v) = read(fr, a) else { return Ok(false) };
                fr.pc = if v.is_truthy() == when {
                    let Some(t) = code.instructions[pc + 1].operand.as_target() else { return Ok(false) };
                    let index = code.index_for(t)?;
                    backward = index <= pc;
                    index
                } else {
                    pc + n
                };
            }
            Fused::ThisField => {
                let this = match self.frames[top].args.first() {
                    Some(v @ Value::Obj(h)) if !h.is_null() => v.clone(),
                    _ => return Ok(false),
                };
                let Some(token) = code.instructions[pc + 1].operand.as_token() else { return Ok(false) };
                // as if `ldarg.0` ran: an exception from the load belongs to the `ldfld`
                self.frames[top].pc = pc + n;
                self.stats.instructions_executed += n as u64;
                let v = self.load_field(&this, token)?;
                self.frames[top].stack.push(v);
                return Ok(true);
            }
            Fused::StoreLoad(x) => {
                let fr = &mut self.frames[top];
                if (x as usize) >= fr.locals.len() {
                    return Ok(false);
                }
                let Some(v) = fr.stack.last() else { return Ok(false) };
                fr.locals[x as usize] = v.clone();
                fr.pc = pc + n;
            }
            Fused::Load2(a, b) => {
                let fr = &mut self.frames[top];
                let (Some(x), Some(y)) = (read(fr, a), read(fr, b)) else { return Ok(false) };
                fr.stack.push(x);
                fr.stack.push(y);
                fr.pc = pc + n;
            }
        }
        self.stats.instructions_executed += n as u64;
        if backward {
            self.back_edge();
        }
        Ok(true)
    }
}

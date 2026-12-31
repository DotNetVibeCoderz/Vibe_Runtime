//! Instruction dispatch.
//!
//! One `match` over [`Op`] covering the IL subset RustCLR executes. Numeric
//! behaviour follows ECMA-335 III.1.5 (binary numeric promotion) and III.3
//! (per-instruction semantics); where this runtime deliberately narrows the
//! spec, the arm says so.

use super::*;
use crate::value::RawPtr;
use rustclr_metadata::TableId;

#[allow(unused_imports)]
use crate::prelude::*;

impl Interpreter {
    pub(super) fn execute(&mut self, ins: &Instruction) -> ExecResult<StepOutcome> {
        // The `constrained.` prefix applies to the next call only.
        // (read before taking: a store per instruction for a prefix that
        // nearly never is there)
        let constrained = if ins.op == Op::Constrained || self.frame_ref().constrained.is_none() {
            None
        } else {
            self.frame().constrained.take()
        };

        match ins.op {
            // -- no-ops and prefixes -----------------------------------------
            // What a volatile read finds may have been made on another thread.
            Op::Volatile => self.loader.catch_up(),
            Op::Nop | Op::Break | Op::Readonly | Op::Tail | Op::Unaligned
            | Op::No => {}

            Op::Constrained => {
                self.frame().constrained = ins.operand.as_token();
            }

            // -- constants ----------------------------------------------------
            Op::Ldnull => self.push(Value::Null),
            Op::LdcI4M1 => self.push(Value::I32(-1)),
            Op::LdcI40 => self.push(Value::I32(0)),
            Op::LdcI41 => self.push(Value::I32(1)),
            Op::LdcI42 => self.push(Value::I32(2)),
            Op::LdcI43 => self.push(Value::I32(3)),
            Op::LdcI44 => self.push(Value::I32(4)),
            Op::LdcI45 => self.push(Value::I32(5)),
            Op::LdcI46 => self.push(Value::I32(6)),
            Op::LdcI47 => self.push(Value::I32(7)),
            Op::LdcI48 => self.push(Value::I32(8)),
            Op::LdcI4S | Op::LdcI4 => {
                let v = ins.operand.as_i32().unwrap_or(0);
                self.push(Value::I32(v));
            }
            Op::LdcI8 => {
                let Operand::I64(v) = ins.operand else {
                    return Err(self.bad_operand(ins));
                };
                self.push(Value::I64(v));
            }
            Op::LdcR4 | Op::LdcR8 => {
                let Operand::F64(v) = ins.operand else {
                    return Err(self.bad_operand(ins));
                };
                self.push(Value::F(v));
            }

            Op::Ldstr => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let handle = self.load_literal(token)?;
                self.push(Value::Obj(handle));
            }

            // -- stack manipulation -------------------------------------------
            Op::Dup => {
                let v = self.pop()?;
                self.push(v.clone());
                self.push(v);
            }
            Op::Pop => {
                self.pop()?;
            }

            // -- arguments and locals ------------------------------------------
            Op::Ldarg0 => self.load_arg(0)?,
            Op::Ldarg1 => self.load_arg(1)?,
            Op::Ldarg2 => self.load_arg(2)?,
            Op::Ldarg3 => self.load_arg(3)?,
            Op::LdargS | Op::Ldarg => {
                let i = ins.operand.as_var().ok_or_else(|| self.bad_operand(ins))?;
                self.load_arg(i as usize)?;
            }
            Op::StargS | Op::Starg => {
                let i = ins.operand.as_var().ok_or_else(|| self.bad_operand(ins))? as usize;
                let v = self.pop()?;
                let f = self.frame();
                if i < f.args.len() {
                    f.args[i] = v;
                }
            }
            Op::LdargaS | Op::Ldarga => {
                let i = ins.operand.as_var().ok_or_else(|| self.bad_operand(ins))?;
                let frame = self.frame_ref().id;
                self.push(Value::Ref(ByRef::Arg { frame, index: i }));
            }

            Op::Ldloc0 => self.load_local(0)?,
            Op::Ldloc1 => self.load_local(1)?,
            Op::Ldloc2 => self.load_local(2)?,
            Op::Ldloc3 => self.load_local(3)?,
            Op::LdlocS | Op::Ldloc => {
                let i = ins.operand.as_var().ok_or_else(|| self.bad_operand(ins))?;
                self.load_local(i as usize)?;
            }
            Op::Stloc0 => self.store_local(0)?,
            Op::Stloc1 => self.store_local(1)?,
            Op::Stloc2 => self.store_local(2)?,
            Op::Stloc3 => self.store_local(3)?,
            Op::StlocS | Op::Stloc => {
                let i = ins.operand.as_var().ok_or_else(|| self.bad_operand(ins))?;
                self.store_local(i as usize)?;
            }
            Op::LdlocaS | Op::Ldloca => {
                let i = ins.operand.as_var().ok_or_else(|| self.bad_operand(ins))?;
                let frame = self.frame_ref().id;
                self.push(Value::Ref(ByRef::Local { frame, index: i }));
            }

            // -- arithmetic -----------------------------------------------------
            Op::Add => self.binary_numeric(ins.op, false)?,
            Op::Sub => self.binary_numeric(ins.op, false)?,
            Op::Mul => self.binary_numeric(ins.op, false)?,
            Op::Div => self.binary_numeric(ins.op, false)?,
            Op::Rem => self.binary_numeric(ins.op, false)?,
            Op::DivUn | Op::RemUn => self.binary_numeric(ins.op, true)?,
            Op::And | Op::Or | Op::Xor => self.binary_integer(ins.op)?,
            Op::Shl | Op::Shr | Op::ShrUn => self.shift(ins.op)?,
            Op::AddOvf | Op::SubOvf | Op::MulOvf => self.binary_checked(ins.op, false)?,
            Op::AddOvfUn | Op::SubOvfUn | Op::MulOvfUn => self.binary_checked(ins.op, true)?,

            Op::Neg => {
                let v = self.pop()?;
                let out = match v {
                    Value::I32(a) => Value::I32(a.wrapping_neg()),
                    Value::I64(a) => Value::I64(a.wrapping_neg()),
                    Value::NativeInt(a) => Value::NativeInt(a.wrapping_neg()),
                    Value::F(a) => Value::F(-a),
                    other => return Err(self.type_error("neg", &other)),
                };
                self.push(out);
            }
            Op::Not => {
                let v = self.pop()?;
                let out = match v {
                    Value::I32(a) => Value::I32(!a),
                    Value::I64(a) => Value::I64(!a),
                    Value::NativeInt(a) => Value::NativeInt(!a),
                    other => return Err(self.type_error("not", &other)),
                };
                self.push(out);
            }

            Op::Ckfinite => {
                let v = self.pop()?;
                match v {
                    Value::F(f) if f.is_finite() => self.push(Value::F(f)),
                    Value::F(_) => {
                        return Err(ExecutionError::exception(
                            ClrExceptionKind::Arithmetic,
                            "Value is not a finite number.",
                        ))
                    }
                    other => return Err(self.type_error("ckfinite", &other)),
                }
            }

            // -- conversions -----------------------------------------------------
            Op::ConvI1 | Op::ConvI2 | Op::ConvI4 | Op::ConvI8 | Op::ConvU1 | Op::ConvU2
            | Op::ConvU4 | Op::ConvU8 | Op::ConvI | Op::ConvU | Op::ConvR4 | Op::ConvR8
            | Op::ConvRUn => {
                let v = self.pop()?;
                let out = self.convert(ins.op, &v)?;
                self.push(out);
            }
            Op::ConvOvfI1 | Op::ConvOvfI2 | Op::ConvOvfI4 | Op::ConvOvfI8 | Op::ConvOvfU1
            | Op::ConvOvfU2 | Op::ConvOvfU4 | Op::ConvOvfU8 | Op::ConvOvfI | Op::ConvOvfU
            | Op::ConvOvfI1Un | Op::ConvOvfI2Un | Op::ConvOvfI4Un | Op::ConvOvfI8Un
            | Op::ConvOvfU1Un | Op::ConvOvfU2Un | Op::ConvOvfU4Un | Op::ConvOvfU8Un
            | Op::ConvOvfIUn | Op::ConvOvfUUn => {
                let v = self.pop()?;
                let out = self.convert_checked(ins.op, &v)?;
                self.push(out);
            }

            // -- comparison ------------------------------------------------------
            Op::Ceq => {
                let (a, b) = self.pop2()?;
                let r = self.compare_equal(&a, &b);
                self.push(Value::I32(r as i32));
            }
            Op::Cgt => {
                let (a, b) = self.pop2()?;
                let r = self.compare_ordered(&a, &b, false)? == Some(core::cmp::Ordering::Greater);
                self.push(Value::I32(r as i32));
            }
            Op::CgtUn => {
                let (a, b) = self.pop2()?;
                // `cgt.un` on floats is true when unordered, which is how
                // `!(a <= b)` is compiled.
                let r = match self.compare_ordered(&a, &b, true)? {
                    Some(core::cmp::Ordering::Greater) => true,
                    None => true,
                    _ => false,
                };
                self.push(Value::I32(r as i32));
            }
            Op::Clt => {
                let (a, b) = self.pop2()?;
                let r = self.compare_ordered(&a, &b, false)? == Some(core::cmp::Ordering::Less);
                self.push(Value::I32(r as i32));
            }
            Op::CltUn => {
                let (a, b) = self.pop2()?;
                let r = match self.compare_ordered(&a, &b, true)? {
                    Some(core::cmp::Ordering::Less) => true,
                    None => true,
                    _ => false,
                };
                self.push(Value::I32(r as i32));
            }

            // -- branches ---------------------------------------------------------
            Op::Br | Op::BrS => {
                let t = ins.operand.as_target().ok_or_else(|| self.bad_operand(ins))?;
                self.branch_to(t)?;
            }
            Op::Brtrue | Op::BrtrueS => {
                let v = self.pop()?;
                if v.is_truthy() {
                    let t = ins.operand.as_target().ok_or_else(|| self.bad_operand(ins))?;
                    self.branch_to(t)?;
                }
            }
            Op::Brfalse | Op::BrfalseS => {
                let v = self.pop()?;
                if !v.is_truthy() {
                    let t = ins.operand.as_target().ok_or_else(|| self.bad_operand(ins))?;
                    self.branch_to(t)?;
                }
            }
            Op::Beq | Op::BeqS | Op::BneUn | Op::BneUnS | Op::Bge | Op::BgeS | Op::Bgt
            | Op::BgtS | Op::Ble | Op::BleS | Op::Blt | Op::BltS | Op::BgeUn | Op::BgeUnS
            | Op::BgtUn | Op::BgtUnS | Op::BleUn | Op::BleUnS | Op::BltUn | Op::BltUnS => {
                // two int32s: compare without the general promotion (a loop's
                // `i < n` is this, every iteration)
                if let Some((x, y)) = self.top_two_i32() {
                    let taken = match ins.op {
                        Op::Beq | Op::BeqS => x == y,
                        Op::BneUn | Op::BneUnS => x != y,
                        Op::Bge | Op::BgeS => x >= y,
                        Op::Bgt | Op::BgtS => x > y,
                        Op::Ble | Op::BleS => x <= y,
                        Op::Blt | Op::BltS => x < y,
                        Op::BgeUn | Op::BgeUnS => (x as u32) >= (y as u32),
                        Op::BgtUn | Op::BgtUnS => (x as u32) > (y as u32),
                        Op::BleUn | Op::BleUnS => (x as u32) <= (y as u32),
                        _ => (x as u32) < (y as u32),
                    };
                    let stack = &mut self.frame().stack;
                    let n = stack.len() - 2;
                    stack.truncate(n);
                    if taken {
                        let t = ins.operand.as_target().ok_or_else(|| self.bad_operand(ins))?;
                        self.branch_to(t)?;
                    }
                    return Ok(StepOutcome::Continue);
                }
                let (a, b) = self.pop2()?;
                if self.conditional_branch_taken(ins.op, &a, &b)? {
                    let t = ins.operand.as_target().ok_or_else(|| self.bad_operand(ins))?;
                    self.branch_to(t)?;
                }
            }
            Op::Switch => {
                let Operand::Targets(targets) = &ins.operand else {
                    return Err(self.bad_operand(ins));
                };
                let index = self.pop()?.as_i32().unwrap_or(-1);
                if index >= 0 && (index as usize) < targets.len() {
                    let t = targets[index as usize];
                    self.branch_to(t)?;
                }
                // Out of range falls through, as the spec requires.
            }

            // -- calls -------------------------------------------------------------
            Op::Call => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                // `constrained. T call I::M` is how a static abstract or
                // static virtual interface member is called (C# 11).
                return self.do_call(token, false, constrained);
            }
            Op::Callvirt => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                return self.do_call(token, true, constrained);
            }
            Op::Calli => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                return self.do_calli(token);
            }
            Op::Newobj => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                return self.do_newobj(token);
            }
            Op::Ret => {
                // Collect *before* popping: once the return value is in a local
                // Rust variable nothing roots it, and a collection here would
                // reclaim the object about to be handed to the caller.
                self.maybe_collect();

                let returns_void = self.frame_ref().code.returns_void;
                let value = if returns_void { None } else { Some(self.pop()?) };
                return self.do_return(value);
            }
            Op::Ldftn => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let m = self.resolve_method(token)?;
                let of = match self.loader.registry.method(m).is_static() {
                    true => self.frame_construction(token).or_else(|| self.constructed_owner(token)),
                    false => None,
                };
                let made = Value::FnPtr(m, of.unwrap_or(TypeId::INVALID));
                let made = match self.bridge {
                    // `[UnmanagedCallersOnly]`: what is wanted is an address.
                    Some(bridge) if self.loader.is_for_native_callers(m) => (bridge.entry)(self, m)?,
                    _ => made,
                };
                self.push(made);
            }
            Op::Ldvirtftn => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let obj = self.pop()?;
                let declared = self.resolve_method(token)?;
                let target = match obj.as_handle() {
                    Some(h) if !h.is_null() => {
                        let args = self.call_site_type_arguments(token);
                        match self.interface_variant(h, declared, token, &args) {
                            Some(m) => m,
                            None => self.resolve_virtual_target(h, declared)?,
                        }
                    }
                    _ => declared,
                };
                self.push(Value::FnPtr(target, TypeId::INVALID));
            }

            // -- fields --------------------------------------------------------------
            Op::Ldfld => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let mut obj = self.pop()?;
                // `ptr[i].X` with `T* ptr = stackalloc T[n]`: the struct's
                // byte image at the pointer.
                if let Some(p) = self.pointed(&obj) {
                    let field = self.resolve_field(token)?;
                    let (at, of) = self.laid_member(token, field)?;
                    let v = self.load_image(p.offset_by(at as i64), of)?;
                    self.push(v);
                    return Ok(StepOutcome::Continue);
                } else if let Value::Ref(r @ ByRef::Bytes { .. }) = &obj {
                    let field = self.resolve_field(token)?;
                    let owner = self.field_owner(token, field);
                    match self.settled(r.clone(), owner) {
                        ByRef::Bytes { base, offset } if self.member_of(token, field).is_some() => {
                            let (at, of) = self.laid_member(token, field)?;
                            let v = self.load_as(ByRef::Bytes { base, offset: offset + at as i32 }, of)?;
                            self.push(v);
                            return Ok(StepOutcome::Continue);
                        }
                        _ => obj = self.load_as(r.clone(), owner)?,
                    }
                }
                let v = self.load_field(&obj, token)?;
                self.push(v);
            }
            Op::Stfld => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let value = self.pop()?;
                let mut obj = self.pop()?;
                if let Some(p) = self.pointed(&obj) {
                    let field = self.resolve_field(token)?;
                    let (at, of) = self.laid_member(token, field)?;
                    self.store_image(p.offset_by(at as i64), of, &value)?;
                    return Ok(StepOutcome::Continue);
                }
                if let Value::Ref(r @ ByRef::Bytes { .. }) = &obj {
                    let field = self.resolve_field(token)?;
                    let owner = self.field_owner(token, field);
                    let r = self.settled(r.clone(), owner);
                    if let ByRef::Bytes { base, offset } = r {
                        let (at, of) = self.member_of(token, field).ok_or_else(untyped)?;
                        self.store_as(ByRef::Bytes { base, offset: offset + at as i32 }, of, value)?;
                        return Ok(StepOutcome::Continue);
                    }
                    obj = Value::Ref(r);
                }
                self.store_field(&obj, token, value)?;
            }
            Op::Ldflda => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let mut obj = self.pop()?;
                let field = self.resolve_field(token)?;
                if let Value::Ref(r @ ByRef::Bytes { .. }) = &obj {
                    let owner = self.field_owner(token, field);
                    let r = self.settled(r.clone(), owner);
                    if let ByRef::Bytes { base, offset } = r {
                        let (at, _) = self.member_of(token, field).ok_or_else(untyped)?;
                        self.push(Value::Ref(ByRef::Bytes { base, offset: offset + at as i32 }));
                        return Ok(StepOutcome::Continue);
                    }
                    obj = Value::Ref(r);
                }

                // The receiver is either a heap object, or a managed pointer to
                // a value type — `p.X` where `p` is a struct local compiles to
                // `ldloca p; ldflda X`, and there is no object to point at.
                let address = match &obj {
                    // `&ptr[i].X`: the field's place in the struct's image.
                    v if self.pointed(v).is_some() => {
                        let p = self.pointed(v).unwrap_or(RawPtr::NULL);
                        let (at, _) = self.laid_member(token, field)?;
                        self.push(Value::Ptr(p.offset_by(at as i64)));
                        return Ok(StepOutcome::Continue);
                    }
                    Value::Ref(base) => {
                        let loaded = self.load_indirect(base.clone())?;
                        let container = self.promote_collapsed(loaded.clone(), field);
                        if container != loaded {
                            // Written back, so the pointer handed out below
                            // addresses a struct that has the field.
                            self.store_indirect(base.clone(), container.clone())?;
                        }
                        if let Some((member, _)) = self.union_member(base, field) {
                            self.push(Value::Ref(member));
                            return Ok(StepOutcome::Continue);
                        }
                        match container {
                            Value::Struct(s) => {
                                let slot = self
                                    .field_slot(s.type_id, field)
                                    .ok_or_else(|| self.missing_field(field))?
                                    as u32;
                                if self.loader.registry.field(field).offset.is_some() {
                                    self.overlaps_of(s.type_id);
                                }
                                ByRef::StructField { base: Box::new(base.clone()), slot }
                            }
                            // A pointer to a slot holding a reference: the
                            // field lives on the object it refers to.
                            Value::Obj(h) if !h.is_null() => {
                                let type_id = self.type_of(h).unwrap_or(TypeId::INVALID);
                                let slot = self
                                    .field_slot(type_id, field)
                                    .ok_or_else(|| self.missing_field(field))?
                                    as u32;
                                ByRef::Field { object: h, slot }
                            }
                            _ => return Err(ExecutionError::null_reference()),
                        }
                    }
                    _ => {
                        let handle = obj
                            .as_handle()
                            .filter(|h| !h.is_null())
                            .ok_or_else(ExecutionError::null_reference)?;
                        let type_id = self.type_of(handle).unwrap_or(TypeId::INVALID);
                        let slot = self
                            .field_slot(type_id, field)
                            .ok_or_else(|| self.missing_field(field))?
                            as u32;
                        ByRef::Field { object: handle, slot }
                    }
                };
                self.push(Value::Ref(address));
            }
            Op::Ldsfld => {
                // A static is shared, so what it holds may have been made on
                // another thread; one atomic load when nothing has grown.
                self.loader.catch_up();
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let field = self.resolve_field(token)?;
                let (field, owner) = self.static_target(token, field);
                self.ensure_cctor(owner)?;
                let v = self.loader.static_value(field).clone();
                self.push(v);
            }
            Op::Stsfld => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let field = self.resolve_field(token)?;
                let (field, owner) = self.static_target(token, field);
                self.ensure_cctor(owner)?;
                let v = self.pop()?;
                self.loader.set_static(field, v);
            }
            Op::Ldsflda => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let field = self.resolve_field(token)?;
                let (field, owner) = self.static_target(token, field);
                let type_id = self.loader.registry.field(field).declaring_type;
                self.ensure_cctor(owner)?;
                self.push(Value::Ref(ByRef::Static { type_id, slot: field.0 }));
            }

            // -- indirect access -------------------------------------------------------
            Op::LdindI1 | Op::LdindU1 | Op::LdindI2 | Op::LdindU2 | Op::LdindI4 | Op::LdindU4
            | Op::LdindI8 | Op::LdindI | Op::LdindR4 | Op::LdindR8 | Op::LdindRef => {
                let addr = self.pop()?;
                // A raw pointer is byte-addressed; a managed one is a path.
                let v = match addr {
                    Value::Ptr(p) => self.load_through_pointer(p, ins.op)?,
                    Value::NativeInt(n) | Value::I64(n) if self.pointer_from(n).is_some() => {
                        self.load_through_pointer(self.pointer_from(n).unwrap_or(RawPtr::NULL), ins.op)?
                    }
                    other => {
                        let r = other.as_byref().ok_or_else(ExecutionError::null_reference)?;
                        match &r {
                            ByRef::Bytes { .. } => self.load_bytes_of(&r, ins.op)?,
                            _ => self.load_indirect(r)?,
                        }
                    }
                };
                self.push(self.narrow_for_ldind(ins.op, v));
            }
            Op::StindI1 | Op::StindI2 | Op::StindI4 | Op::StindI8 | Op::StindI | Op::StindR4
            | Op::StindR8 | Op::StindRef => {
                let value = self.pop()?;
                let addr = self.pop()?;
                let narrowed = self.narrow_for_stind(ins.op, value);
                match addr {
                    Value::Ptr(p) => self.store_through_pointer(p, narrowed, ins.op)?,
                    Value::NativeInt(n) | Value::I64(n) if self.pointer_from(n).is_some() => {
                        self.store_through_pointer(self.pointer_from(n).unwrap_or(RawPtr::NULL), narrowed, ins.op)?
                    }
                    other => {
                        let r = other.as_byref().ok_or_else(ExecutionError::null_reference)?;
                        match r {
                            ByRef::Bytes { .. } => self.store_bytes_of(r, narrowed, ins.op)?,
                            _ => self.store_indirect(r, narrowed)?,
                        }
                    }
                }
            }

            // -- objects ------------------------------------------------------------------
            Op::Initobj => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let addr = self.pop()?;
                let type_id = self.resolve_type(token)?;
                let tuple = self.loader.registry.ty(type_id).name.starts_with("ValueTuple`");
                let made = if tuple { self.boxed_construction(token, type_id) } else { None };
                let zero = self.zero_of(made.unwrap_or(type_id));
                if let Some(p) = self.pointed(&addr) {
                    let type_id = self.image_type(token)?;
                    self.store_image(p, type_id, &zero)?;
                } else {
                    let r = addr.as_byref().ok_or_else(ExecutionError::null_reference)?;
                    let type_id = if let ByRef::Bytes { .. } = r { self.image_type(token)? } else { type_id };
                    self.store_as(r, type_id, zero)?;
                }
            }
            Op::Ldobj => {
                let addr = self.pop()?;
                if let Some(p) = self.pointed(&addr) {
                    let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                    let type_id = self.image_type(token)?;
                    let v = self.load_image(p, type_id)?;
                    self.push(v);
                } else {
                    let r = addr.as_byref().ok_or_else(ExecutionError::null_reference)?;
                    let v = match r {
                        ByRef::Bytes { .. } => {
                            let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                            let type_id = self.image_type(token)?;
                            self.load_as(r, type_id)?
                        }
                        _ => self.load_indirect(r)?,
                    };
                    let v = match (&v, ins.operand.as_token()) {
                        // `Unsafe.As<T[], ImmutableArray<T>>(ref array)`: the
                        // slot has the array, what is asked for is the struct
                        // that holds nothing else.
                        (Value::Obj(h), Some(token)) if !h.is_null() && self.heap.with::<ClrBox, _>(*h, |_| ()).is_none() => {
                            let type_id = self.image_type(token)?;
                            self.wrapped(v, type_id)
                        }
                        _ => v,
                    };
                    self.push(v);
                }
            }
            Op::Stobj => {
                let value = self.pop()?;
                let addr = self.pop()?;
                if let Some(p) = self.pointed(&addr) {
                    let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                    let type_id = self.image_type(token)?;
                    self.store_image(p, type_id, &value)?;
                } else {
                    let r = addr.as_byref().ok_or_else(ExecutionError::null_reference)?;
                    if let ByRef::Bytes { .. } = r {
                        let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                        let type_id = self.image_type(token)?;
                        self.store_as(r, type_id, value)?;
                    } else {
                        self.store_indirect(r, value)?;
                    }
                }
            }
            Op::Cpobj => {
                let src = self.pop()?;
                let dst = self.pop()?;
                let sr = src.as_byref().ok_or_else(ExecutionError::null_reference)?;
                let dr = dst.as_byref().ok_or_else(ExecutionError::null_reference)?;
                let v = self.load_indirect(sr)?;
                self.store_indirect(dr, v)?;
            }

            Op::Box => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let v = self.pop()?;
                let type_id = self.resolve_type(token)?;
                // Boxing a `Nullable<T>` boxes the `T`, or gives null when
                // there is none (III.4.1). Without this `(object)(int?)5`
                // was a box of the two-field struct and printed its type name.
                if self.loader.registry.ty(type_id).is_named("System", "Nullable`1") {
                    let (has_value, inner) = match &v {
                        Value::Struct(s) => (
                            s.fields.first().map(|f| f.is_truthy()).unwrap_or(false),
                            s.fields.get(1).cloned().unwrap_or(Value::Null),
                        ),
                        _ => (false, Value::Null),
                    };
                    if !has_value {
                        self.push(Value::Null);
                    } else {
                        let underlying = self.frame_nullable_argument(token).unwrap_or_else(|| match &inner {
                            Value::I64(_) => self.loader.primitive_type(Primitive::Int64),
                            Value::F(_) => self.loader.primitive_type(Primitive::Double),
                            Value::Struct(s) => self.known(s.type_id),
                            _ => self.loader.primitive_type(Primitive::Int32),
                        });
                        if self.loader.registry.ty(underlying).kind.is_value_like() {
                            let h = self.box_value(underlying, inner);
                            self.push(Value::Obj(h));
                        } else {
                            self.push(inner);
                        }
                    }
                    return Ok(StepOutcome::Continue);
                }
                // Boxing a reference type is a no-op per III.4.1.
                if self.loader.registry.ty(type_id).kind.is_value_like() {
                    let shown = self.boxed_construction(token, type_id);
                    let h = self.box_value(type_id, v);
                    if let Some(shown) = shown {
                        self.show_as(h, shown);
                    }
                    self.push(Value::Obj(h));
                } else if v.is_null() && self.loader.registry.ty(type_id).is_struct_held_as_object() {
                    let zeros = self.zeros_held_as_object(token, type_id);
                    self.push(zeros);
                } else {
                    self.push(v);
                }
            }
            Op::Unbox | Op::UnboxAny => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let v = self.pop()?;
                let type_id = self.resolve_type(token)?;
                // Framework generics are erased, so the `T` of a `Nullable<T>`
                // target is only written in the token.
                let wrapped = if self.loader.registry.ty(type_id).is_named("System", "Nullable`1") {
                    self.frame_nullable_argument(token)
                } else {
                    None
                };
                let out = self.unbox(v, type_id, ins.op == Op::UnboxAny, wrapped)?;
                self.push(out);
            }
            Op::Castclass => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let v = self.pop()?;
                let target = self.resolve_tested_type(token)?;
                match v.as_handle() {
                    Some(h) if h.is_null() => self.push(Value::Null),
                    Some(h) => {
                        let actual = self.type_of(h).unwrap_or(TypeId::INVALID);
                        // A native that knows no better makes an `object[]`
                        // where the program was promised a `string[]`.
                        let vague = |core: &Self| {
                            let object = core.loader.core().object;
                            core.heap.with::<ClrArray, _>(h, |a| a.element_type == object && a.dimensions.len() <= 1) == Some(true)
                                && (core.loader.registry.ty(target).kind == TypeKind::SzArray || core.is_instance(h, actual, target))
                        };
                        if self.is_named_instance(token, h, actual, target) || vague(self) {
                            self.push(Value::Obj(h));
                        } else {
                            let from = self.seen_type_of(h).map_or_else(|| "<unknown>".into(), |t| self.loader.registry.text_of(t));
                            let assembly = self.frame_ref().assembly;
                            let spec = self.loader.assembly(assembly).type_specs.get(&token.row()).filter(|_| token.table() == Some(TableId::TypeSpec)).cloned();
                            let named = spec.and_then(|sig| self.frame_argument_of_sig(&sig)).unwrap_or(target);
                            let to = self.loader.registry.text_of(named);
                            return Err(ExecutionError::invalid_cast(&from, &to));
                        }
                    }
                    None => self.push(v),
                }
            }
            Op::Isinst => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let v = self.pop()?;
                let mut target = self.resolve_tested_type(token)?;
                // There is no boxed `T?`: an object is one when it is a `T`.
                if self.loader.registry.ty(target).is_named("System", "Nullable`1") {
                    target = self.frame_nullable_argument(token).unwrap_or(target);
                }
                match v.as_handle() {
                    Some(h) if !h.is_null() => {
                        let actual = self.type_of(h).unwrap_or(TypeId::INVALID);
                        if self.is_named_instance(token, h, actual, target) {
                            self.push(Value::Obj(h));
                        } else {
                            self.push(Value::Null);
                        }
                    }
                    _ => self.push(Value::Null),
                }
            }

            // -- arrays ----------------------------------------------------------------------
            Op::Newarr => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let count = self.pop()?.as_i64().unwrap_or(-1);
                if count < 0 {
                    return Err(ExecutionError::overflow());
                }
                let element = self.resolve_vector_or_type(token)?;
                let h = self.alloc_array(element, count as usize);
                // An element nobody wrote is `(0, null)`, and only the site
                // says which tuple. What a cast asks, it says of others too.
                if self.loader.registry.is_open_struct(element) {
                    if let Some(made) = self.boxed_construction(token, element) {
                        self.heap.with_mut::<ClrArray, _>(h, |a| a.element_type = made);
                    }
                }
                self.push(Value::Obj(h));
                self.maybe_collect();
            }
            Op::Ldlen => {
                let v = self.pop()?;
                let h = v.as_handle().filter(|h| !h.is_null()).ok_or_else(
                    ExecutionError::null_reference,
                )?;
                let len = self
                    .heap.with::<ClrArray, _>(h, |a| a.len())
                    .ok_or_else(ExecutionError::null_reference)?;
                self.push(Value::NativeInt(len as i64));
            }
            Op::LdelemI1 | Op::LdelemU1 | Op::LdelemI2 | Op::LdelemU2 | Op::LdelemI4
            | Op::LdelemU4 | Op::LdelemI8 | Op::LdelemI | Op::LdelemR4 | Op::LdelemR8
            | Op::LdelemRef | Op::Ldelem => {
                let (array, index) = self.pop2()?;
                let v = self.load_element(&array, &index)?;
                self.push(v);
            }
            Op::StelemI1 | Op::StelemI2 | Op::StelemI4 | Op::StelemI8 | Op::StelemI
            | Op::StelemR4 | Op::StelemR8 | Op::StelemRef | Op::Stelem => {
                let value = self.pop()?;
                let index = self.pop()?;
                let array = self.pop()?;
                self.store_element(&array, &index, value)?;
            }
            Op::Ldelema => {
                let (array, index) = self.pop2()?;
                let h = array.as_handle().filter(|h| !h.is_null()).ok_or_else(
                    ExecutionError::null_reference,
                )?;
                let i = index.as_i64().unwrap_or(-1);
                let len = self.heap.with::<ClrArray, _>(h, |a| a.len()).unwrap_or(0);
                if i < 0 || i as usize >= len {
                    return Err(ExecutionError::index_out_of_range(i, len));
                }
                self.push(Value::Ref(ByRef::ArrayElement { array: h, index: i as u32 }));
            }

            // -- exceptions --------------------------------------------------------------------
            Op::Throw => {
                let v = self.pop()?;
                let h = v.as_handle().filter(|h| !h.is_null()).ok_or_else(
                    ExecutionError::null_reference,
                )?;
                self.begin_trace(h);
                let error = self.exception_from_handle(h);
                #[cfg(feature = "std")]
                if super::trace_throw_from_environment() {
                    // RUSTCLR_TRACE_THROW=1: every managed throw (first chance) with its stack
                    std::eprintln!("[throw] {}", error);
                    for line in self.stack_trace() {
                        std::eprintln!("{line}");
                    }
                }
                return Err(error);
            }
            Op::Rethrow => {
                return Err(match self.frame_ref().handling.last().cloned() {
                    Some((_, e)) => {
                        if let ExecutionError::Exception { object, .. } = &*e {
                            self.resume_trace(*object);
                        }
                        *e
                    }
                    None => ExecutionError::exception(
                        ClrExceptionKind::InvalidOperation,
                        "rethrow outside of a catch handler",
                    ),
                });
            }
            Op::Leave | Op::LeaveS => {
                let target = ins.operand.as_target().ok_or_else(|| self.bad_operand(ins))?;
                return self.do_leave(target);
            }
            Op::Endfinally => {
                return self.do_endfinally();
            }
            Op::Endfilter => {
                // Ends the filter and hands its verdict back to the unwind.
                //
                // `do_return` is what carries it: the filter frame sits at the
                // frame floor `run_filter` established, so returning a value
                // from it goes to that caller rather than onto the evaluation
                // stack of the frame being unwound.
                let verdict = self.pop()?;
                if self.frame_ref().is_filter {
                    // The filter ran over a copy of the unwinding frame's
                    // locals; write them back so anything it changed survives.
                    //
                    // `catch (E e) when (Log(ref buffer))` is the case that
                    // needs this: the `ref` points into the filter frame's
                    // copy, and without the write-back the append vanishes and
                    // the filter looks as though it never ran. The frame
                    // underneath is the one being unwound — `run_filter` pushes
                    // this frame directly onto it.
                    let locals = self.frame_ref().locals.clone();
                    let depth = self.frames.len();
                    if depth >= 2 {
                        self.frames[depth - 2].locals = locals;
                    }
                    return self.do_return(Some(verdict));
                }
                // Reached outside a filter frame, which means the IL fell into
                // a filter block during ordinary flow. That is malformed, and
                // dropping the value is what the previous behaviour did.
            }

            // -- metadata ------------------------------------------------------------------------
            Op::Ldtoken => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                // A *type* handle is resolved here rather than carried as a raw
                // token, because a token only means anything relative to the
                // assembly that emitted it — and the handle may be stored in a
                // local and consumed somewhere else entirely. `typeof(T)`
                // becomes `ldtoken T; call Type::GetTypeFromHandle`, and after
                // this the second call is the identity function.
                //
                // Field and method handles stay raw: `InitializeArray` wants
                // the token, and resolves it against the current assembly at
                // the point of use.
                let is_type_token = matches!(
                    token.table(),
                    Some(TableId::TypeDef) | Some(TableId::TypeRef) | Some(TableId::TypeSpec)
                );
                if is_type_token {
                    // `typeof(T)` on a generic parameter has no answer here:
                    // the argument was erased, and `resolve_type` would report
                    // `System.Object`. That is a plausible-looking wrong answer
                    // — the worst kind — so it is refused instead.
                    // A type parameter is answerable when the frame can name
                    // it — a method one from the instantiation, a class one
                    // from the receiver. `resolve_type` handles both above.
                    // What is left is a class parameter in a *static* method,
                    // where there is no receiver to ask.
                    if self.frame_generic_argument(token).is_none()
                        && self.token_names_a_generic_parameter(token)
                    {
                        return Err(ExecutionError::exception(
                            ClrExceptionKind::NotSupported,
                            "typeof(T) cannot name a generic parameter on this runtime: type arguments are erased. See docs/limitations.md.",
                        ));
                    }
                    // `typeof(float[])` is the vector type `Single[]`, the
                    // same object `GetType()` returns for a `float[]`, and
                    // `typeof(List<Item>)` knows its `Item` - also through a
                    // `T` that is one. Execution erases both.
                    if let (Some(TableId::TypeSpec), Some(assembly)) = (token.table(), self.current_assembly()) {
                        let sig = self.loader.assembly(assembly).type_specs.get(&token.row()).cloned();
                        let named = match sig.as_ref().map(|s| s.unwrap_modifiers()) {
                            // `typeof(int[,])`
                            Some(TypeSig::Array { element, rank, .. }) => self.frame_argument_of_sig(element).map(|e| self.loader.grid_type_of(e, *rank)),
                            Some(sig) => self.frame_argument_of_sig(sig),
                            None => None,
                        };
                        if let Some(type_id) = named {
                            let handle = self.type_object(type_id);
                            self.push(Value::Obj(handle));
                            return Ok(StepOutcome::Continue);
                        }
                    }
                    let assembly = self.frame_ref().assembly;
                    let type_id = match self.loader.missing_type_at(assembly, token) {
                        Some(stand_in) => stand_in,
                        None => self.resolve_type(token)?,
                    };
                    let handle = self.type_object(type_id);
                    self.push(Value::Obj(handle));
                    return Ok(StepOutcome::Continue);
                }
                self.push(Value::I32(token.raw() as i32));
            }
            Op::Sizeof => {
                let token = ins.operand.as_token().ok_or_else(|| self.bad_operand(ins))?;
                let type_id = self.image_type(token)?;
                self.push(Value::I32(self.size_of(type_id) as i32));
            }

            // -- raw memory ---------------------------------------------------------------
            //
            // `stackalloc` asks for a byte range. It gets one on the managed
            // heap rather than the native stack: the pointer that comes back
            // roots it, so it lives exactly as long as something can reach it,
            // which is a stronger guarantee than the stack frame it would have
            // had. Nothing observable depends on where it lives.
            Op::Localloc => {
                let size = self.pop()?.as_i64().unwrap_or(0).max(0) as usize;
                let buffer = self.alloc_byte_buffer(size);
                self.push(Value::Ptr(RawPtr { buffer, offset: 0 }));
            }
            Op::Cpblk => {
                let count = self.pop()?.as_i64().unwrap_or(0).max(0) as usize;
                let from = self.pop()?;
                let to = self.pop()?;
                self.copy_block(to, from, count)?;
            }
            Op::Initblk => {
                let count = self.pop()?.as_i64().unwrap_or(0).max(0) as usize;
                let fill = self.pop()?.as_i32().unwrap_or(0) as u8;
                let to = self.pop()?;
                self.fill_block(to, fill, count)?;
            }

            // -- deliberately unsupported ---------------------------------------------------------
            Op::Arglist
            | Op::Mkrefany
            | Op::Refanyval
            | Op::Refanytype
            | Op::Jmp => {
                return Err(ExecutionError::Unsupported(format!(
                    "`{}` is not implemented by this runtime",
                    ins.op.name()
                )));
            }
        }

        Ok(StepOutcome::Continue)
    }

    // -- diagnostics helpers -------------------------------------------------

    fn bad_operand(&self, ins: &Instruction) -> ExecutionError {
        ExecutionError::InvalidProgram(format!(
            "`{}` at IL_{:04X} has a malformed operand",
            ins.op.name(),
            ins.offset
        ))
    }

    fn type_error(&self, op: &str, v: &Value) -> ExecutionError {
        ExecutionError::InvalidProgram(format!("`{op}` cannot operate on {}", v.kind_name()))
    }

    fn missing_field(&self, field: FieldId) -> ExecutionError {
        ExecutionError::exception(
            ClrExceptionKind::MissingField,
            format!("Field '{}' was not found on the instance.", self.loader.registry.field(field).name),
        )
    }

    // -- locals and arguments -------------------------------------------------

    fn load_arg(&mut self, index: usize) -> ExecResult<()> {
        let v = self
            .frame_ref()
            .args
            .get(index)
            .cloned()
            .ok_or_else(|| ExecutionError::InvalidProgram(format!("argument {index} is out of range")))?;
        self.push(v);
        Ok(())
    }

    fn load_local(&mut self, index: usize) -> ExecResult<()> {
        let v = self
            .frame_ref()
            .locals
            .get(index)
            .cloned()
            .ok_or_else(|| ExecutionError::InvalidProgram(format!("local {index} is out of range")))?;
        self.push(v);
        Ok(())
    }

    fn store_local(&mut self, index: usize) -> ExecResult<()> {
        let v = self.pop()?;
        let f = self.frame();
        if index >= f.locals.len() {
            f.locals.resize(index + 1, Value::Null);
        }
        f.locals[index] = v;
        Ok(())
    }

    // -- literals ---------------------------------------------------------------

    fn load_literal(&mut self, token: Token) -> ExecResult<Handle> {
        let assembly = self.frame_ref().assembly;
        self.literal(assembly, token)
    }

    /// The string a literal's token names in `assembly`: the same one every
    /// time, for as long as the runtime runs.
    pub fn literal(&mut self, assembly: crate::AssemblyId, token: Token) -> ExecResult<Handle> {
        let key = (assembly.0, token.row());
        if let Some(h) = self.literal_cache.get(&key) {
            if self.heap.is_valid(*h) {
                return Ok(*h);
            }
        }
        let heap_bytes = &self.loader.assembly(assembly).user_strings;
        let units = rustclr_metadata::heaps::UserStringHeap(heap_bytes)
            .units(token.row())
            .map_err(ExecutionError::Metadata)?;
        let handle = self.intern_string(crate::ClrString { units });
        self.literal_cache.insert(key, handle);
        Ok(handle)
    }

    // -- token resolution ---------------------------------------------------------

    pub(super) fn resolve_type(&mut self, token: Token) -> ExecResult<TypeId> {
        // A `!!N` in the executing method's own body names one of *its* type
        // arguments, and the instantiation being run knows what those are even
        // though the shared body does not. Consulting it here is what makes
        // `typeof(T)`, `default(T)` and `x is T` work inside a generic method.
        if let Some(resolved) = self.frame_generic_argument(token) {
            // A vector stays one: `x is T` with `T = string[]` has to tell an
            // `int[]` from it.
            let vector = self.loader.registry.ty(resolved).kind == TypeKind::SzArray;
            return Ok(if vector { resolved } else { self.loader.execution_type(resolved) });
        }
        let assembly = self.frame_ref().assembly;
        // `(ComponentStore<T>)x` inside a generic method: a program's own
        // generic type over the frame's type parameters is the construction
        // those parameters name now, not the placeholder loading made.
        if token.table() == Some(TableId::TypeSpec) {
            let sig = self.loader.assembly(assembly).type_specs.get(&token.row());
            if let Some(sig @ TypeSig::GenericInst { .. }) = sig.filter(|s| crate::loader::mentions_generic_parameter(s)) {
                let sig = sig.clone();
                if let Some(t) = self.frame_type_of_sig(&sig) {
                    if self.loader.registry.ty(t).generic_definition.is_some_and(|d| !self.loader.is_framework_type(d)) {
                        return Ok(t);
                    }
                }
            }
            // `x as T[]` inside a generic method: the array of the frame's `T`.
            // Resolved at load time it was an array of nothing in particular,
            // which every array is assignable to — so `strings.As<Point>()`
            // answered with the strings.
            let sig = self.loader.assembly(assembly).type_specs.get(&token.row());
            if let Some(TypeSig::SzArray(element)) = sig.filter(|s| crate::loader::mentions_generic_parameter(s)) {
                let element = (**element).clone();
                if let Some(e) = self.frame_type_of_sig(&element) {
                    return Ok(self.loader.array_type_of(e));
                }
            }
        }
        self.loader
            .resolve_type_token(self.loader.assembly(assembly), token)
            .ok_or_else(|| ExecutionError::UnresolvedToken { token, context: "type".into() })
    }

    /// [`Self::resolve_type`], but `int[]` is a vector of `int`s and not just an
    /// array.
    fn resolve_vector_or_type(&mut self, token: Token) -> ExecResult<TypeId> {
        match self.loader.vector_spec(self.frame_ref().assembly, token) {
            Some(vector) => Ok(vector),
            None => self.resolve_type(token),
        }
    }

    /// [`Self::resolve_vector_or_type`], for a cast, a test or a `typeof`:
    /// these also take a type that is nowhere, which no object is of.
    fn resolve_tested_type(&mut self, token: Token) -> ExecResult<TypeId> {
        let assembly = self.frame_ref().assembly;
        match self.loader.missing_type_at(assembly, token) {
            Some(t) => Ok(t),
            None => self.resolve_vector_or_type(token),
        }
    }

    /// The element type and rank when `token` names a member of `T[,]`.
    fn md_array_ref(&self, token: Token) -> Option<(TypeId, u32)> {
        if token.table() != Some(TableId::MemberRef) {
            return None;
        }
        let assembly = self.frame_ref().assembly;
        self.loader.assembly(assembly).md_array_refs.get(&token.row()).copied()
    }

    /// `newobj T[,]::.ctor(int, int)`: lengths, or (lower bound, length)
    /// pairs when there are twice as many arguments as dimensions. Lower bounds
    /// other than zero are refused rather than ignored.
    fn md_array_newobj(&mut self, token: Token) -> ExecResult<Option<StepOutcome>> {
        let Some((element, rank)) = self.md_array_ref(token) else { return Ok(None) };
        let method = self.resolve_method(token)?;
        let count = self.loader.registry.method(method).signature.params.len();
        let mut args = Vec::with_capacity(count);
        for _ in 0..count {
            args.push(self.pop()?.as_i64().unwrap_or(0));
        }
        args.reverse();
        let lengths: Vec<i64> = if count == 2 * rank as usize {
            if args.iter().step_by(2).any(|lower| *lower != 0) {
                return Err(ExecutionError::Unsupported("arrays with non-zero lower bounds".into()));
            }
            args.iter().skip(1).step_by(2).copied().collect()
        } else {
            args
        };
        if lengths.iter().any(|n| *n < 0) {
            return Err(ExecutionError::exception(ClrExceptionKind::Overflow, "Arithmetic operation resulted in an overflow."));
        }
        let dims: Vec<u32> = lengths.iter().map(|n| *n as u32).collect();
        let array = self.alloc_grid(element, dims);
        self.push(Value::Obj(array));
        Ok(Some(StepOutcome::Continue))
    }

    /// `new T[2, 3]`: an array of these lengths.
    pub fn alloc_grid(&mut self, element: TypeId, lengths: Vec<u32>) -> Handle {
        let array = self.alloc_array(element, lengths.iter().map(|n| *n as usize).product());
        self.heap.with_mut::<ClrArray, _>(array, |a| a.dimensions = lengths);
        array
    }

    /// `T[,]::Get`, `Set` and `Address`: row-major indexing.
    fn md_array_call(&mut self, token: Token) -> ExecResult<Option<StepOutcome>> {
        let Some((_, rank)) = self.md_array_ref(token) else { return Ok(None) };
        let method = self.resolve_method(token)?;
        let name = self.loader.registry.method(method).name.clone();
        let rank = rank as usize;
        let value = if name == "Set" { Some(self.pop()?) } else { None };
        let mut indices = Vec::with_capacity(rank);
        for _ in 0..rank {
            indices.push(self.pop()?.as_i64().unwrap_or(0));
        }
        indices.reverse();
        let array = self.pop()?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
        let dims = self.heap.with::<ClrArray, _>(array, |a| a.dimensions.clone()).unwrap_or_default();
        let mut flat: usize = 0;
        for (n, index) in indices.iter().enumerate() {
            let length = dims.get(n).copied().unwrap_or(0) as i64;
            if *index < 0 || *index >= length {
                return Err(ExecutionError::exception(ClrExceptionKind::IndexOutOfRange, "Index was outside the bounds of the array."));
            }
            flat = flat * length as usize + *index as usize;
        }
        match name.as_str() {
            "Get" => {
                let v = self.heap.with::<ClrArray, _>(array, |a| a.storage.get(flat)).flatten().unwrap_or(Value::Null);
                self.push(v);
            }
            "Set" => {
                let v = value.unwrap_or(Value::Null);
                self.heap.with_mut::<ClrArray, _>(array, |a| {
                    a.storage.set(flat, &v);
                });
            }
            "Address" => self.push(Value::Ref(ByRef::ArrayElement { array, index: flat as u32 })),
            _ => return Ok(None),
        }
        Ok(Some(StepOutcome::Continue))
    }

    /// The type whose class constructor guards a static field access: the
    /// construction the token names (`Cache<int>::Count`), or the one the
    /// running frame belongs to, or the declaring type.
    /// The static field a `ldsfld`/`stsfld`/`ldsflda` reaches, and the type
    /// whose constructor must have run first.
    ///
    /// `Cache<T>.Empty` named inside a generic *method* is a reference to
    /// `Cache<!!0>`, whose argument exists only in the executing frame. The
    /// load-time binding cannot know it, and resolved the reference to a
    /// construction with no real argument — so `Empty` was built with a `T[]`
    /// of `object`, and an `int` stored in it read back as nothing. That is
    /// how `ImmutableHashSet.CreateRange(ints)`, which is
    /// `ImmutableHashSet<T>.Empty.Union(items)`, came out empty.
    fn static_target(&mut self, token: Token, field: FieldId) -> (FieldId, TypeId) {
        if let Some(construction) = self.frame_construction(token) {
            let name = &self.loader.registry.field(field).name;
            let own = self
                .loader
                .registry
                .ty(construction)
                .static_fields
                .iter()
                .copied()
                .find(|f| self.loader.registry.field(*f).name == *name);
            if let Some(own) = own {
                return (own, construction);
            }
        }
        let field = self.static_in_construction(field);
        (field, self.static_owner(token, field))
    }

    /// [`Self::is_instance`] for a cast to the type `token` names, resolved as
    /// `target` -- which for an `int[,]` is no more than `System.Array`.
    fn is_named_instance(&mut self, token: Token, h: Handle, actual: TypeId, target: TypeId) -> bool {
        if let Some((element, rank)) = self.loader.grid_spec(self.frame_ref().assembly, token) {
            let shape = self.heap.with::<ClrArray, _>(h, |a| (a.element_type, a.dimensions.len()));
            return shape.is_some_and(|(of, n)| n == rank as usize && self.loader.is_element_compatible(of, element));
        }
        let want = self.tested_construction(token);
        if let Some(known) = want.and_then(|w| self.known_to_be(h, actual, w)) {
            return known;
        }
        // `KeyValuePair<int, string>[]`: exactly that, if the array says.
        let element = |t: TypeId| self.loader.registry.ty(t).element_type;
        if let Some(wanted) = want.and_then(element).filter(|t| self.loader.registry.is_generic_struct(*t)) {
            let has = self.heap.with::<ClrArray, _>(h, |a| (a.element_type, a.dimensions.len()));
            let (object, array) = (self.loader.core().object, self.loader.core().array);
            return has.is_some_and(|(has, rank)| {
                // One a native made may know nothing of what is in it.
                rank < 2 && (has == object || has == array || self.loader.may_be_same(has, wanted))
            });
        }
        self.is_instance(h, actual, target) && want.is_none_or(|w| self.is_told_as(h, w))
    }

    /// The type a token names, for reading or writing its bytes: a tuple with
    /// what it is a tuple of.
    fn image_type(&mut self, token: Token) -> ExecResult<TypeId> {
        let t = self.resolve_type(token)?;
        let ty = self.loader.registry.ty(t);
        Ok(if ty.generic_param_count > 0 && ty.generic_args.is_empty() { self.boxed_construction(token, t).unwrap_or(t) } else { t })
    }

    /// The type a field token names a field of, with its type arguments.
    fn field_owner(&mut self, token: Token, field: FieldId) -> TypeId {
        let declaring = self.loader.registry.field(field).declaring_type;
        if token.table() != Some(TableId::MemberRef) || self.loader.registry.ty(declaring).generic_param_count == 0 {
            return declaring;
        }
        let loaded = self.loader.assembly(self.frame_ref().assembly);
        let row = token.row();
        // `Pair<T>` in code generic itself, or a tuple.
        let spec = loaded.member_ref_open_class.get(&row).or_else(|| loaded.made_class.get(&row)).copied();
        let owner = loaded.member_ref_owner.get(&row).copied();
        match spec {
            Some(spec) => self.image_type(spec).unwrap_or(declaring),
            None => owner.unwrap_or(declaring),
        }
    }

    /// [`Self::member_of`], or why there is no such place.
    fn laid_member(&mut self, token: Token, field: FieldId) -> ExecResult<(usize, TypeId)> {
        if let Some(found) = self.member_of(token, field) {
            return Ok(found);
        }
        let owner = self.field_owner(token, field);
        let names = &self.loader.registry;
        Err(ExecutionError::Unsupported(format!(
            "the field {} of {} through a pointer: the layout of that struct is not known",
            names.field(field).name,
            names.ty(owner).full_name()
        )))
    }

    /// The place and the type of a field in the bytes of its struct.
    fn member_of(&mut self, token: Token, field: FieldId) -> Option<(usize, TypeId)> {
        let owner = self.field_owner(token, field);
        let slot = self.field_slot(owner, field)?;
        self.member_at(owner, slot)
    }

    /// `default(KeyValuePair<K, V>)` where an object has to be seen.
    fn zeros_held_as_object(&mut self, token: Token, type_id: TypeId) -> Value {
        let shown = self.boxed_construction(token, type_id);
        let zeros: Vec<Value> = match shown {
            Some(t) => self.loader.registry.ty(t).generic_args.clone().into_iter().map(|t| self.zero_of(t)).collect(),
            None => Vec::new(),
        };
        let h = self.alloc_object(type_id);
        self.heap.with_mut::<ClrObject, _>(h, |o| {
            for (field, zero) in o.fields.iter_mut().zip(zeros) {
                *field = zero;
            }
        });
        if let Some(shown) = shown {
            self.show_as(h, shown);
        }
        Value::Obj(h)
    }

    /// The construction a `box` of a framework's generic struct names, or an
    /// `initobj` of a tuple.
    fn boxed_construction(&mut self, token: Token, ty: TypeId) -> Option<TypeId> {
        if token.table() != Some(TableId::TypeSpec) || !self.loader.registry.framework_generic(ty) {
            return None;
        }
        let sig = self.loader.assembly(self.frame_ref().assembly).type_specs.get(&token.row())?.clone();
        self.frame_argument_of_sig(&sig)
    }

    /// The construction a `newobj` of a framework generic names: `List<int>`,
    /// or `List<T>` for the `T` the executing frame runs for.
    fn made_construction(&mut self, token: Token) -> Option<TypeId> {
        if token.table() != Some(TableId::MemberRef) {
            return None;
        }
        let assembly = self.frame_ref().assembly;
        let user = self.loader.assembly(assembly);
        let class = *user.made_class.get(&token.row())?;
        let site = (assembly.index() as u32, token.row());
        if let Some(&known) = self.made_constructions.get(&site) {
            return Some(known);
        }
        let open = user.member_ref_open_class.contains_key(&token.row());
        let sig = user.type_specs.get(&class.row())?.clone();
        let construction = self.frame_argument_of_sig(&sig)?;
        if !open {
            self.made_constructions.insert(site, construction);
        }
        Some(construction)
    }

    /// The construction a type test names, when it is one no open type
    /// parameter is left in: `x is List<string>`, `x is IEnumerable<Fruit>`.
    fn tested_construction(&mut self, token: Token) -> Option<TypeId> {
        if token.table() != Some(TableId::TypeSpec) {
            return None;
        }
        let assembly = self.frame_ref().assembly;
        let site = (assembly.index() as u32, token.row());
        if let Some(&known) = self.tested_constructions.get(&site) {
            return Some(known);
        }
        let sig = self.loader.assembly(assembly).type_specs.get(&token.row())?.clone();
        let want = self.frame_argument_of_sig(&sig).filter(|t| !self.is_unbound(*t))?;
        if !crate::loader::mentions_generic_parameter(&sig) {
            self.tested_constructions.insert(site, want);
        }
        Some(want)
    }

    /// Whether the object is a `want`, a construction, where that can be told:
    /// a class with metadata says of what its interfaces and its base are, and
    /// an array what it holds. `None` for the framework's own objects, which
    /// may not know their type arguments.
    fn known_to_be(&mut self, h: Handle, actual: TypeId, want: TypeId) -> Option<bool> {
        let registry = &self.loader.registry;
        let wanted = registry.ty(want);
        let &of = wanted.generic_args.first()?;
        let own = registry.ty(actual);
        if own.assembly != AssemblyId(0) {
            let erased = own.generic_param_count > 0 && own.generic_args.is_empty();
            return if erased { None } else { Some(self.loader.reflect_assignable(want, actual)) };
        }
        if own.is_struct_or_primitive() && own.generic_param_count == 0 && own.namespace == "System" || own.kind == TypeKind::String {
            return Some(self.loader.reflect_assignable(want, actual));
        }
        let shape = self.heap.with::<ClrArray, _>(h, |a| {
            (a.element_type, matches!(a.storage, crate::ArrayStorage::Values(_)), a.dimensions.len())
        });
        let (element, erased, rank) = shape?;
        // A native that knows no better makes an `object[]`.
        if erased && element == self.loader.core().object {
            return None;
        }
        let list = rank <= 1 && matches!(wanted.name.as_str(), "IList`1" | "ICollection`1" | "IEnumerable`1" | "IReadOnlyList`1" | "IReadOnlyCollection`1");
        Some(list && (registry.same_type(element, of) || self.loader.is_element_compatible(element, of)))
    }

    /// Whether the object is a `want`, as `is` answers.
    pub fn is_a(&mut self, h: Handle, want: TypeId) -> bool {
        let Some(actual) = self.type_of(h) else { return false };
        match self.known_to_be(h, actual, want) {
            Some(known) => known,
            None => self.is_instance(h, actual, want) && self.is_told_as(h, want),
        }
    }

    /// Whether what an object says it was made as allows it to be a `want`,
    /// when it is an instance of the definition of `want`.
    pub fn is_told_as(&mut self, h: Handle, want: TypeId) -> bool {
        if self.told_type_of(h).is_none_or(|t| t == want) {
            return true;
        }
        let Some(shown) = self.exact_type_of(h).filter(|t| *t != want) else { return true };
        self.loader.registry.framework_definition(want).is_none() || self.loader.reflect_assignable(want, shown)
    }

    /// Whether a type parameter nobody filled in stands in it.
    fn is_unbound(&self, ty: TypeId) -> bool {
        if !ty.is_valid() || self.loader.parameter_owner(ty).is_some() {
            return true;
        }
        let ty = self.loader.registry.ty(ty);
        ty.element_type.is_some_and(|t| self.is_unbound(t)) || ty.generic_args.iter().any(|t| self.is_unbound(*t))
    }

    /// Whether the object `h`, of runtime type `actual`, is a `target`.
    ///
    /// An array's runtime type here is `System.Array` whatever it holds — its
    /// element type is recorded on the array, not in a type per element — so
    /// a cast to a particular `T[]` is decided by the elements, as the CLR
    /// decides it: the same element type, or for references one assignable to
    /// it (array covariance, ECMA-335 I.8.7.1). A natively built array whose
    /// elements were erased to `object` is accepted, since what it holds is
    /// whatever the program put there.
    pub fn is_instance(&self, h: Handle, actual: TypeId, target: TypeId) -> bool {
        let wanted = {
            let t = self.loader.registry.ty(target);
            (t.kind == TypeKind::SzArray).then_some(t.element_type).flatten()
        };
        if let Some(wanted) = wanted {
            let shape = self
                .heap
                .with::<ClrArray, _>(h, |a| {
                    (a.element_type, matches!(a.storage, crate::ArrayStorage::Values(_)), a.dimensions.len())
                });
            if let Some((element, erased, rank)) = shape {
                if rank > 1 {
                    return false;
                }
                let core = self.loader.core();
                if erased && element == core.object {
                    return true;
                }
                // The elements of a natively built `int[][]` are arrays, and
                // that is all it says.
                let registry = &self.loader.registry;
                if element == core.array && registry.ty(wanted).kind == TypeKind::SzArray {
                    return true;
                }
                // Either side may name no more than the definition: a `T[]`
                // for a `T` that is a framework's generic struct. An array of
                // structs is no array of anything else, objects least of all.
                return registry.same_type(element, wanted)
                    || !registry.is_generic_struct(element) && self.loader.is_element_compatible(element, wanted);
            }
        }
        self.loader.registry.is_assignable_to(actual, target)
    }

    fn static_owner(&self, token: Token, field: FieldId) -> TypeId {
        if let Some(owner) = self.constructed_owner(token) {
            return owner;
        }
        let declaring = self.loader.registry.field(field).declaring_type;
        let ty = self.loader.registry.ty(declaring);
        if ty.generic_param_count > 0 && ty.generic_args.is_empty() {
            if let Some(c) = self.frames.last().and_then(|f| f.construction) {
                return c;
            }
        }
        declaring
    }

    /// A static field of an open generic definition, as the field of the
    /// construction the current frame runs for.
    ///
    /// Inside `Cache<T>`, `Count` is named through `Cache<!0>`, which resolves
    /// to the definition's field. Each construction has its own copy, so the
    /// access is moved to the one belonging to `Cache<string>` -- known from
    /// the frame's construction, or from the receiver of an instance method.
    fn static_in_construction(&mut self, field: FieldId) -> FieldId {
        let declaring = self.loader.registry.field(field).declaring_type;
        let ty = self.loader.registry.ty(declaring);
        if ty.generic_param_count == 0 || !ty.generic_args.is_empty() {
            return field;
        }
        let Some(frame) = self.frames.last() else { return field };
        let construction = frame.construction.or_else(|| {
            let info = self.loader.registry.method(frame.method);
            if !info.signature.has_this {
                return None;
            }
            let h = frame.args.first()?.as_handle().filter(|h| !h.is_null())?;
            self.peek_type_of(h)
        });
        let Some(construction) = construction.map(|t| self.known(t)) else { return field };
        // Walk up from the receiver's type to the construction of this definition.
        let mut candidate = Some(construction);
        while let Some(c) = candidate {
            let cty = self.loader.registry.ty(c);
            if cty.generic_definition == Some(declaring) {
                // By name: the reference may already be a clone, made for the
                // `Cache<!0>` the IL names, rather than the definition's field.
                let name = &self.loader.registry.field(field).name;
                return cty
                    .static_fields
                    .iter()
                    .copied()
                    .find(|f| self.loader.registry.field(*f).name == *name)
                    .unwrap_or(field);
            }
            candidate = cty.base;
        }
        field
    }

    /// The `T` of a `Nullable<T>` named by a `TypeSpec`, or by a type parameter
    /// that stands for one. Framework generics
    /// are erased, so the argument is read from the signature itself -- in the
    /// executing frame, so the `T` of `(T?)o` is what `T` is here.
    fn frame_nullable_argument(&mut self, token: Token) -> Option<TypeId> {
        if token.table() != Some(TableId::TypeSpec) {
            return None;
        }
        let assembly = self.frame_ref().assembly;
        let argument = match self.loader.assembly(assembly).type_specs.get(&token.row())? {
            TypeSig::GenericInst { args, .. } => args.first()?.clone(),
            sig @ (TypeSig::Var(_) | TypeSig::MVar(_)) => {
                let sig = sig.clone();
                let nullable = self.frame_argument_of_sig(&sig)?;
                let ty = self.loader.registry.ty(nullable);
                return ty.is_named("System", "Nullable`1").then(|| ty.generic_args.first().copied()).flatten();
            }
            _ => return None,
        };
        self.frame_type_of_sig(&argument)
    }

    /// Type arguments the call site's `TypeSpec` names, for a framework generic.
    pub(super) fn call_site_type_arguments(&mut self, token: Token) -> Vec<TypeId> {
        let Some(assembly) = self.current_assembly() else { return Vec::new() };
        // `items.ToArray()` on a `List<T>` field inside `Box<T>`: the reference
        // names `List<!0>`, which load time could only bind to a placeholder.
        // A native that builds a `T[]` from that placeholder made an array of
        // the wrong element type, and every `int` stored into it read back as
        // zero. The executing frame knows what `!0` is.
        if let Some(args) = self.frame_type_arguments_of(token) {
            return args;
        }
        let mut out = match self.loader.member_ref_type_args(assembly, token) {
            Some(a) if !a.is_empty() => self.type_args_pool.pop().unwrap_or_default(),
            _ => return Vec::new(),
        };
        if let Some(a) = self.loader.member_ref_type_args(assembly, token) {
            out.extend_from_slice(a);
        }
        out
    }

    /// The type arguments of a member reference's declaring `TypeSpec`,
    /// resolved against the executing frame. `None` when the reference names
    /// no type parameter, or when one of them cannot be resolved here.
    fn frame_type_arguments_of(&mut self, token: Token) -> Option<Vec<TypeId>> {
        if token.table() != Some(TableId::MemberRef) {
            return None;
        }
        let assembly = self.frame_ref().assembly;
        let loaded = self.loader.assembly(assembly);
        let class = *loaded.member_ref_open_class.get(&token.row())?;
        let TypeSig::GenericInst { args, .. } = loaded.type_specs.get(&class.row())?.clone() else {
            return None;
        };
        let mut out = self.type_args_pool.pop().unwrap_or_default();
        out.clear();
        for arg in &args {
            match self.frame_type_of_sig(arg) {
                Some(t) if self.loader.registry.is_open_struct(t) => out.push(self.frame_argument_of_sig(arg).unwrap_or(t)),
                Some(t) => out.push(t),
                None => {
                    self.recycle_type_args(out);
                    return None;
                }
            }
        }
        Some(out)
    }

    /// The construction a member reference names in terms of the executing
    /// frame's own type parameters: `new ComponentStore<T>()` inside
    /// `World.Store<T>()`. Loading bound such a reference to a placeholder
    /// construction (`ComponentStore<object>`), whose `T[]` then held
    /// references — so a struct stored into it read back as null. The real
    /// arguments exist only now, in the frame.
    fn frame_construction(&mut self, token: Token) -> Option<TypeId> {
        let row = self.member_row(token)?;
        let assembly = self.frame_ref().assembly;
        let loaded = self.loader.assembly(assembly);
        let class = *loaded.member_ref_open_class.get(&row)?;
        let sig = loaded.type_specs.get(&class.row())?.clone();
        let constructed = self.frame_type_of_sig(&sig)?;
        // Framework generics are erased by design; only a program's own
        // generic types get a construction per argument list.
        let open = self.loader.registry.ty(constructed).generic_definition?;
        (!self.loader.is_framework_type(open)).then_some(constructed)
    }

    /// A signature resolved against the executing frame, `!n` and `!!n` included.
    pub(super) fn frame_type_of_sig(&mut self, sig: &TypeSig) -> Option<TypeId> {
        match sig.unwrap_modifiers() {
            TypeSig::MVar(_) | TypeSig::Var(_) => {
                let argument = self.frame_argument_of_sig(sig)?;
                Some(self.loader.execution_type(argument))
            }
            TypeSig::SzArray(element) if crate::loader::mentions_generic_parameter(element) => {
                let element = (**element).clone();
                let e = self.frame_type_of_sig(&element)?;
                Some(self.loader.array_type_of(e))
            }
            TypeSig::GenericInst { definition, args, .. } => {
                let assembly = self.frame_ref().assembly;
                let open = self.loader.resolve_type_token(self.loader.assembly(assembly), *definition)?;
                let open = self.loader.registry.ty(open).generic_definition.unwrap_or(open);
                if self.loader.is_framework_type(open) {
                    return Some(open);
                }
                // On the stack for the usual arity: this runs per call.
                if args.len() <= 4 {
                    let mut inline = [TypeId::INVALID; 4];
                    for (n, a) in args.iter().enumerate() {
                        inline[n] = self.frame_argument_of_sig(a)?;
                    }
                    return Some(self.loader.construct_generic(open, &inline[..args.len()]));
                }
                let mut resolved = Vec::with_capacity(args.len());
                for a in args {
                    resolved.push(self.frame_argument_of_sig(a)?);
                }
                Some(self.loader.construct_generic(open, &resolved))
            }
            other => {
                let assembly = self.frame_ref().assembly;
                self.loader.resolve_type_sig(self.loader.assembly(assembly), other)
            }
        }
    }

    /// [`Self::frame_type_of_sig`] for a type in argument position, which keeps
    /// what execution erases. See `Loader::argument_type_sig`.
    fn frame_argument_of_sig(&mut self, sig: &TypeSig) -> Option<TypeId> {
        match sig.unwrap_modifiers() {
            TypeSig::MVar(index) => {
                let method = self.frame_ref().method;
                self.loader.registry.method(method).generic_args.get(*index as usize).copied()
            }
            TypeSig::Var(index) => self.frame_class_argument(*index),
            TypeSig::SzArray(element) => {
                let e = self.frame_argument_of_sig(element)?;
                Some(self.loader.array_type_of(e))
            }
            TypeSig::GenericInst { definition, args, .. } => {
                let assembly = self.frame_ref().assembly;
                let open = self.loader.resolve_type_token(self.loader.assembly(assembly), *definition)?;
                let open = self.loader.registry.ty(open).generic_definition.unwrap_or(open);
                let mut inline = [TypeId::INVALID; 4];
                let mut spilled = Vec::new();
                for (n, a) in args.iter().enumerate() {
                    let t = self.frame_argument_of_sig(a)?;
                    if args.len() <= inline.len() { inline[n] = t } else { spilled.push(t) }
                }
                let resolved = if spilled.is_empty() { &inline[..args.len()] } else { &spilled[..] };
                Some(self.loader.construct_generic(open, resolved))
            }
            other => {
                let assembly = self.frame_ref().assembly;
                self.loader.resolve_type_sig(self.loader.assembly(assembly), other)
            }
        }
    }

    /// The closed construction a member reference names, if it names one.
    fn constructed_owner(&self, token: Token) -> Option<TypeId> {
        let row = self.member_row(token)?;
        let assembly = self.frame_ref().assembly;
        self.loader.assembly(assembly).member_ref_owner.get(&row).copied()
    }

    /// The `MemberRef` row that names the method's class: the token's own, or
    /// of a `MethodSpec` the one it instantiates.
    fn member_row(&self, token: Token) -> Option<u32> {
        match token.table()? {
            TableId::MemberRef => Some(token.row()),
            TableId::MethodSpec => self.loader.assembly(self.frame_ref().assembly).method_spec_refs.get(&token.row()).copied(),
            _ => None,
        }
    }

    /// The type a `!!N` or `!N` token stands for in the frame currently
    /// executing.
    ///
    /// Two sources, and they are different in kind:
    ///
    /// * `!!N` — a **method** type parameter. The call site's `MethodSpec`
    ///   carried the argument and the instantiation recorded it, so the
    ///   executing method knows it directly.
    /// * `!N` — a **class** type parameter. The body is shared by every
    ///   construction, so the method cannot know; the *receiver* can. `this`
    ///   is an instance of `Box<int>` or of `Box<string>`, and those are
    ///   different runtime types carrying different arguments.
    ///
    /// `None` when neither source has an answer — a `!N` in a static method on
    /// a generic type, where there is no receiver to ask, and a `!!N` reached
    /// without a `MethodSpec`. Both still refuse rather than guessing.
    fn frame_generic_argument(&mut self, token: Token) -> Option<TypeId> {
        if token.table() != Some(TableId::TypeSpec) {
            return None;
        }
        let assembly = self.frame_ref().assembly;
        let sig = self.loader.assembly(assembly).type_specs.get(&token.row())?;

        match sig {
            TypeSig::MVar(index) => {
                let method = self.frame_ref().method;
                self.loader
                    .registry
                    .method(method)
                    .generic_args
                    .get(*index as usize)
                    .copied()
            }
            TypeSig::Var(index) => self.frame_class_argument(*index),
            _ => None,
        }
    }

    /// The `!index` class type argument in the executing frame: from the
    /// receiver's construction, or for a static method from the construction
    /// the call site named.
    fn frame_class_argument(&mut self, index: u32) -> Option<TypeId> {
        // The receiver is argument 0 of an instance method.
        let info = self.loader.registry.method(self.frame_ref().method);
        let declaring = info.declaring_type;
        if !info.signature.has_this {
            // A static method has no receiver, so the answer comes from
            // the construction the call site named. Still `None` when
            // the call site named the definition, which is the case
            // that has to keep refusing.
            let construction = self.frame_ref().construction?;
            return self
                .loader
                .registry
                .ty(construction)
                .generic_args
                .get(index as usize)
                .copied();
        }
        // An instance method of a struct — every async state machine's
        // `MoveNext` — receives `this` as a managed pointer, so the
        // construction is read from the struct it points at.
        // The construction the call site named, when it is one of the method's
        // own declaring type: what a struct constructor called as `ldloca;
        // call SegmentedArray<int>::.ctor` has to go by, because the local it
        // initialises holds no struct of that construction yet (`new T[n]`
        // inside it made an `object[]`, and ints stored there were lost).
        let named = self.frame_ref().construction.filter(|c| {
            let ty = self.loader.registry.ty(*c);
            *c == declaring || ty.generic_definition == Some(declaring)
        });
        let receiver = match self.frame_ref().args.first().cloned() {
            Some(Value::Obj(h)) if !h.is_null() => self.type_of(h),
            Some(Value::Struct(s)) => Some(self.known(s.type_id)),
            Some(Value::Ref(r)) => match self.load_indirect(r).ok() {
                Some(Value::Struct(s)) => Some(self.known(s.type_id)),
                Some(Value::Obj(h)) if !h.is_null() => self.type_of(h),
                _ => None,
            },
            _ => None,
        };
        let receiver = match (receiver, named) {
            // A struct of the open definition (a zeroed local) says nothing.
            (Some(r), Some(c)) if r == declaring || self.loader.registry.ty(r).generic_args.is_empty() && r != c => {
                return self.loader.registry.ty(c).generic_args.get(index as usize).copied();
            }
            (Some(r), _) => r,
            (None, Some(c)) => return self.loader.registry.ty(c).generic_args.get(index as usize).copied(),
            (None, None) => return None,
        };
        // The receiver may be a subclass of the construction: `C :
        // B<string>` calling `B<T>.Init`. The arguments belong to the
        // construction of the method's own declaring type, found by
        // walking up from the receiver.
        let mut current = Some(receiver);
        while let Some(t) = current {
            let ty = self.loader.registry.ty(t);
            if t == declaring || ty.generic_definition == Some(declaring) {
                return ty.generic_args.get(index as usize).copied();
            }
            current = ty.base;
        }
        // A body an interface has: `T` is what the receiver implements it for.
        if self.loader.registry.ty(declaring).kind == TypeKind::Interface {
            let of = match named {
                Some(c) => c,
                None => self.implemented_as(receiver, declaring)?,
            };
            return self.loader.registry.ty(of).generic_args.get(index as usize).copied();
        }
        self.loader
            .registry
            .ty(receiver)
            .generic_args
            .get(index as usize)
            .copied()
    }

    /// The construction of `interface` that `receiver` implements.
    fn implemented_as(&mut self, receiver: TypeId, interface: TypeId) -> Option<TypeId> {
        if let Some(known) = self.implemented.get(&(receiver, interface)) {
            return *known;
        }
        let of = self.loader.reflect_interfaces(receiver).into_iter().find(|i| *i == interface || self.loader.registry.ty(*i).generic_definition == Some(interface));
        self.implemented.insert((receiver, interface), of);
        of
    }

    pub(super) fn resolve_method(&mut self, token: Token) -> ExecResult<MethodId> {
        let assembly = self.frame_ref().assembly;
        // A generic call whose arguments are the caller's own type parameters
        // is instantiated with what those parameters are in this frame;
        // loading could only guess `object`.
        if token.table() == Some(TableId::MethodSpec) {
            // Read one argument at a time rather than cloning the list: this
            // runs on every generic call, and a `TypeSig` other than a
            // `GenericInst` clones without allocating.
            let row = token.row();
            let spec = self.loader.assembly(assembly).method_spec_open.get(&row).map(|(open, a)| (*open, a.len()));
            if let Some((open, count)) = spec {
                let mut inline = [TypeId::INVALID; 8];
                let mut spilled = Vec::new();
                let mut complete = true;
                // A native asks only which erased type it was given.
                let native = self.loader.is_framework_type(self.loader.registry.method(open).declaring_type);
                for n in 0..count {
                    let sig = self.loader.assembly(assembly).method_spec_open.get(&row).map(|(_, a)| a[n].clone());
                    let resolved = sig.and_then(|sig| {
                        if !native {
                            return self.frame_argument_of_sig(&sig);
                        }
                        // But of a `T?` it has to know the `T`, to print one.
                        let erased = self.frame_type_of_sig(&sig)?;
                        if self.loader.registry.ty(erased).is_named("System", "Nullable`1") {
                            return self.frame_argument_of_sig(&sig);
                        }
                        Some(erased)
                    });
                    match resolved {
                        Some(t) if count <= inline.len() => inline[n] = t,
                        Some(t) => spilled.push(t),
                        None => {
                            complete = false;
                            break;
                        }
                    }
                }
                if complete {
                    let resolved = if count <= inline.len() { &inline[..count] } else { &spilled[..] };
                    let method = self.instantiate_like(open, resolved);
                    let core_array = self.loader.core().array;
                    let less = |t: &TypeId| *t == core_array || self.loader.registry.framework_generic(*t);
                    self.open_method_args = None;
                    if native && resolved.iter().any(less) {
                        let sigs = self.loader.assembly(assembly).method_spec_open.get(&row).map(|(_, a)| a.clone()).unwrap_or_default();
                        let exact: Option<Vec<TypeId>> = sigs.iter().map(|sig| self.frame_argument_of_sig(sig)).collect();
                        self.open_method_args = exact.map(|exact| (method, exact));
                    }
                    return Ok(method);
                }
            }
        }
        self.loader
            .resolve_method_token(self.loader.assembly(assembly), token)
            .ok_or_else(|| self.unresolved(assembly, token, "method"))
    }

    /// The method a token of the running code means, for a native: an expression
    /// tree in a generic method names `Contains<T>` by one.
    pub fn method_named(&mut self, token: Token) -> Option<MethodId> {
        let method = self.resolve_method(token).ok();
        self.open_method_args = None;
        method
    }

    /// The error for a member that is nowhere, with its name where that is kept,
    /// and else with whose token it is.
    fn unresolved(&self, assembly: AssemblyId, token: Token, what: &str) -> ExecutionError {
        let known = self.loader.assembly_opt(assembly).filter(|_| token.table() == Some(TableId::MemberRef));
        let name = known.and_then(|a| a.unresolved_members.get(&token.row()));
        let context = match (name, self.loader.assembly_opt(assembly)) {
            (Some(name), _) => alloc::format!("{what} {name}"),
            (None, Some(user)) => {
                let running = self.frames.last().map(|f| self.loader.registry.method(f.method));
                let running = running.filter(|m| m.assembly == assembly).map_or("", |m| &m.qualified_name);
                alloc::format!("{what} in {} {running}", user.name)
            }
            (None, None) => what.into(),
        };
        ExecutionError::UnresolvedToken { token, context }
    }

    pub(super) fn resolve_field(&mut self, token: Token) -> ExecResult<FieldId> {
        let assembly = self.frame_ref().assembly;
        let known = self.loader.resolve_field_token(self.loader.assembly(assembly), token);
        match known.or_else(|| self.loader.stand_in_field(assembly, token)) {
            Some(field) => Ok(field),
            None => Err(self.unresolved(assembly, token, "field")),
        }
    }

    // -- calls -------------------------------------------------------------------

    /// `calli`: an indirect call through a function pointer.
    ///
    /// The pointer is whatever `ldftn` or `ldvirtftn` pushed — a [`Value::FnPtr`]
    /// naming a method, not a machine address. That is the whole reason this is
    /// short: the hard part of an indirect call on a real runtime is deciding
    /// what a raw address refers to, and here the answer was never thrown away.
    ///
    /// The operand is a `StandAloneSig` describing the *call site*, not the
    /// callee. It is what says how many arguments to pop, and it can disagree
    /// with the callee's own signature — a mismatch is a malformed program, and
    /// reporting it is better than popping the wrong number of values and
    /// corrupting the evaluation stack underneath.
    fn do_calli(&mut self, token: Token) -> ExecResult<StepOutcome> {
        let site = self.call_site_signature(token)?;
        let arg_count = site.params.len() + usize::from(site.has_this);

        let pointer = self.pop()?;
        // One to a managed method names it, also as a number. Any other is
        // the address of native code.
        let Some((method, of)) = self.function_from(&pointer) else {
            let target = match pointer {
                Value::Ptr(p) => self.number_of(p),
                Value::NativeInt(n) | Value::I64(n) => n,
                _ => 0,
            };
            let mut args = Vec::with_capacity(arg_count);
            for _ in 0..arg_count {
                args.push(self.pop()?);
            }
            args.reverse();
            if target == 0 {
                return Err(ExecutionError::null_reference());
            }
            let Some(bridge) = self.bridge else {
                return Err(ExecutionError::Unsupported("`calli` on an address, without native calls".into()));
            };
            let assembly = self.frame_ref().assembly;
            let mark = self.native_roots.len();
            self.native_roots.extend(args.iter().cloned());
            let result = (bridge.call)(self, assembly, &site, target, &args);
            self.native_roots.truncate(mark);
            if let Some(v) = result?.filter(|_| !matches!(site.return_type.unwrap_modifiers(), TypeSig::Void)) {
                self.push(v);
            }
            return Ok(StepOutcome::Continue);
        };

        let expected = self.loader.registry.method(method).arg_count();
        if expected != arg_count {
            return Err(ExecutionError::InvalidProgram(format!(
                "calli site takes {arg_count} argument(s) but {} takes {expected}",
                self.loader.registry.method(method).qualified_name
            )));
        }

        let mut args = Vec::with_capacity(arg_count);
        for _ in 0..arg_count {
            args.push(self.pop()?);
        }
        args.reverse();

        let construction = of.is_valid().then_some(of);
        self.site_construction = construction;
        match self.enter(method, args)? {
            Entered::Native(value) => {
                if let Some(v) = value {
                    self.push(v);
                }
                Ok(StepOutcome::Continue)
            }
            Entered::Frame => {
                if construction.is_some() {
                    self.frame().construction = construction;
                }
                Ok(StepOutcome::Continue)
            }
        }
    }

    /// The signature a `calli` operand names.
    fn call_site_signature(&self, token: Token) -> ExecResult<rustclr_metadata::MethodSig> {
        let assembly = self.frame_ref().assembly;
        self.loader
            .call_site_signature(self.loader.assembly(assembly), token)
            .ok_or_else(|| ExecutionError::UnresolvedToken {
                token,
                context: "calli call-site signature".into(),
            })
    }

    /// `constrained. T call I::M` where `I` is a framework interface RustBCL
    /// does not define — the generic-math interfaces, `INumberBase<T>` and
    /// the rest. The reference cannot bind, but `T` can answer it:
    ///
    /// - a primitive through RustBCL's `GenericMath::{member}/{arity}`
    ///   natives, which read `T` as their first type argument;
    /// - any other type through its own static method of that name and arity.
    ///
    /// `None` when the reference did bind (the ordinary path handles it).
    /// Neither answer existing is the "could not resolve token" error the
    /// reference always gave.
    fn static_member_of_unloaded_interface(&mut self, token: Token, ct: Token) -> ExecResult<Option<StepOutcome>> {
        let assembly = self.frame_ref().assembly;
        let loaded = self.loader.assembly(assembly);
        let (row, method_args) = match token.table() {
            Some(TableId::MemberRef) => (token.row(), Vec::new()),
            Some(TableId::MethodSpec) => match loaded.unresolved_method_specs.get(&token.row()) {
                Some((row, args)) => (*row, args.clone()),
                None => return Ok(None),
            },
            _ => return Ok(None),
        };
        let Some((name, arity, ..)) = loaded.unresolved_method_shapes.get(&row).cloned() else { return Ok(None) };
        let type_id = self.resolve_type(ct)?;
        let mut type_args = vec![type_id];
        for sig in &method_args {
            let resolved = match self.frame_argument_of_sig(sig) {
                Some(t) => t,
                None => return Ok(None),
            };
            type_args.push(resolved);
        }
        let native = if type_args.iter().all(|t| self.loader.registry.ty(*t).kind == TypeKind::Primitive) {
            self.native(&alloc::format!("GenericMath::{name}/{arity}"))
        } else {
            None
        };
        let user = match native {
            Some(_) => None,
            None => self.loader.registry.ty(type_id).methods.iter().copied().find(|m| {
                let info = self.loader.registry.method(*m);
                // `INumberBase<Money>.get_Zero` is that, implemented explicitly.
                let named = info.name == name || info.name.strip_suffix(name.as_str()).is_some_and(|before| before.ends_with(">."));
                named && !info.signature.has_this && info.signature.params.len() == arity
            }),
        };
        let native = match (native, user) {
            (None, None) => {
                let key = alloc::format!("{}::{name}/{arity}", self.loader.registry.ty(type_id).full_name());
                self.native(&key)
            }
            _ => native,
        };
        let user = match (native, user) {
            (None, None) => self.loader.static_stand_in_named(type_id, &name, arity, &type_args[1..]),
            _ => user.map(|m| self.instantiate_like(m, &type_args[1..])),
        };
        if native.is_none() && user.is_none() {
            return Ok(None);
        }
        let mut args = Vec::with_capacity(arity);
        {
            let stack = &mut self.frames.last_mut().expect("a frame is active").stack;
            if stack.len() < arity {
                return Err(self.empty_stack());
            }
            let from = stack.len() - arity;
            args.extend(stack.drain(from..));
        }
        if let Some(m) = user {
            self.ensure_cctor(type_id)?;
            let mut frame_args = self.frame_vec();
            frame_args.extend(args);
            return Ok(Some(match self.enter(m, frame_args)? {
                Entered::Native(Some(v)) => {
                    self.push(v);
                    StepOutcome::Continue
                }
                Entered::Frame | Entered::Native(None) => StepOutcome::Continue,
            }));
        }
        let f = native.expect("checked above");
        Ok(Some(self.answer_as_number(f, args, type_args)?))
    }

    /// Runs one of the `GenericMath` natives for `type_args[0]`.
    fn answer_as_number(&mut self, f: NativeFn, args: Vec<Value>, type_args: Vec<TypeId>) -> ExecResult<StepOutcome> {
        let previous_native = self.current_native.take();
        let previous_args = core::mem::replace(&mut self.current_native_type_args, type_args);
        let mark = self.native_roots.len();
        self.native_roots.extend(args.iter().cloned());
        let result = f(self, &args);
        self.native_roots.truncate(mark);
        self.current_native = previous_native;
        self.current_native_type_args = previous_args;
        self.recycle(args);
        if let Some(v) = result? {
            self.push(v);
        }
        Ok(StepOutcome::Continue)
    }

    /// What runs for a static member of an interface when `T` is `type_id`: a
    /// native for a primitive's arithmetic, its own method or native, the C#
    /// that stands in for one, or the interface's own body.
    fn static_answer(&mut self, type_id: TypeId, declared: MethodId) -> ExecResult<StaticAnswer> {
        if let Some(known) = self.static_answers.get(&(type_id, declared)) {
            return Ok(*known);
        }
        let info = self.loader.registry.method(declared);
        let (name, arity, generic_args, interface) = (info.name.clone(), info.signature.params.len(), info.generic_args.clone(), info.declaring_type);
        let mut answer = None;
        // `int.CreateChecked<decimal>` is not theirs.
        let primitive = |t: &TypeId| self.loader.registry.ty(*t).kind == TypeKind::Primitive;
        if primitive(&type_id) && generic_args.iter().all(primitive) && self.loader.registry.ty(interface).namespace == "System.Numerics" {
            answer = self.native(&alloc::format!("GenericMath::{name}/{arity}")).map(StaticAnswer::Number);
        }
        let answer = match answer {
            Some(a) => a,
            None => {
                let found = self.resolve_virtual_uncached(type_id, declared)?;
                let found = if found != declared {
                    self.instantiate_like(found, &generic_args)
                } else if let Some(own) = self.loader.static_stand_in(type_id, declared) {
                    own
                } else if let Some((body, of)) = self.loader.inherited_implementation(type_id, declared) {
                    let answer = StaticAnswer::Inherited(self.instantiate_like(body, &generic_args), of);
                    self.static_answers.insert((type_id, declared), answer);
                    return Ok(answer);
                } else {
                    declared
                };
                if found == declared && self.is_native_method(declared) {
                    let (ty, of) = (self.loader.registry.ty(type_id).full_name(), self.loader.registry.ty(interface).full_name());
                    return Err(ExecutionError::exception(ClrExceptionKind::NotSupported, &alloc::format!("{ty} has no {of}.{name} in RustBCL.")));
                }
                StaticAnswer::Method(found)
            }
        };
        self.static_answers.insert((type_id, declared), answer);
        Ok(answer)
    }

    fn do_call(
        &mut self,
        token: Token,
        virtual_call: bool,
        constrained: Option<Token>,
    ) -> ExecResult<StepOutcome> {
        // Read before entering: these ask the *calling* frame which assembly
        // the token belongs to.
        // The site seen before: a token that means the same thing on every
        // call (see `site_is_fixed`) was resolved the first time.
        let (method_index, site) = {
            let f = self.frame_ref();
            (f.method.index(), f.pc.wrapping_sub(1))
        };
        let cached = self.site_cache.get(method_index).and_then(|v| v.get(site)).copied().flatten();
        if let (Some(ct), false, None) = (constrained, virtual_call, cached) {
            if let Some(outcome) = self.static_member_of_unloaded_interface(token, ct)? {
                return Ok(outcome);
            }
        }
        let (declared, construction, call_site_args) = match cached {
            Some(c) if !self.site_check => (c.declared, c.construction, Vec::new()),
            _ => {
                if let Some(outcome) = self.md_array_call(token)? {
                    return Ok(outcome);
                }
                // A call written inside a generic type to one of its own statics —
                // `Box<T>.Check(k)` from `Box<T>.Add` — names `Box<!0>`, which only the
                // calling frame can close. Loading bound it to a placeholder,
                // `Box<object>`, so the callee boxed `!0` as nothing and `k == null`
                // was true for `0`. The frame's answer comes first, the load-time
                // one only for a reference that was closed already.
                let construction = match self.frame_construction(token) {
                    Some(c) => Some(c),
                    None => self.constructed_owner(token),
                };
                let call_site_args = self.call_site_type_arguments(token);
                let declared = self.resolve_method(token)?;
                let fresh = CallSite { declared, construction };
                if let Some(c) = cached {
                    assert_eq!(c, fresh, "cached call site {token:?} at {method_index}:{site} disagrees with a fresh resolution");
                } else if call_site_args.is_empty() && self.site_is_fixed(token) {
                    let len = self.frame_ref().code.instructions.len();
                    let sites = self.site_cache.entry(method_index, Vec::new);
                    if sites.len() < len {
                        sites.resize(len, None);
                    }
                    if let Some(slot) = sites.get_mut(site) {
                        *slot = Some(fresh);
                    }
                }
                (declared, construction, call_site_args)
            }
        };
        // `Cache<string>.N()` resolves to the definition's method; the
        // construction the call site named is the type to initialise.
        if let Some(construction) = construction {
            self.ensure_cctor(construction)?;
        }
        let info = self.loader.registry.method(declared);
        let arg_count = info.arg_count();
        let has_this = info.signature.has_this;
        let returns_void = info.returns_void();

        // the arguments are the top `arg_count` values, first argument deepest:
        // moved over in one copy, already in order
        let mut args = self.frame_vec();
        {
            let stack = &mut self.frames.last_mut().expect("a frame is active").stack;
            if stack.len() < arg_count {
                return Err(self.empty_stack());
            }
            let from = stack.len() - arg_count;
            // A bitwise move rather than `extend(drain(..))`, which moved them
            // one at a time behind a drop guard: 8 % of a static call.
            args.reserve(arg_count);
            // SAFETY: the values are copied into `args`' spare capacity and
            // then forgotten by `stack`, so each is owned exactly once.
            unsafe {
                core::ptr::copy_nonoverlapping(stack.as_ptr().add(from), args.as_mut_ptr().add(args.len()), arg_count);
                args.set_len(args.len() + arg_count);
                stack.set_len(from);
            }
        }

        // `constrained.` hands the call a managed pointer to the receiver, and
        // ECMA-335 III.2.1 says what to do with it: box a value type so the
        // virtual call reaches the boxed instance, and *dereference* a
        // reference type so `this` is the reference the pointer holds.
        //
        // Only the value-type half used to be implemented, which left every
        // `foreach` broken at the `Dispose` in its finally block: the receiver
        // arrived as a pointer, so dispatch had no object to look at.
        // III.2.1 also says: when the value type implements the method
        // itself, the call goes to it *with the pointer* -- no box. Boxing it
        // anyway handed the method a copy (and, before `ByRef::Boxed`, a
        // by-value `this` that `ldflda` could not take the address of:
        // `A + "x"` in a struct's `ToString` threw NullReferenceException).
        let mut direct: Option<MethodId> = None;
        let mut construction = construction;
        // A static interface member through `constrained. T`: the constrained
        // type supplies the implementation (ECMA-335 III.2.1 as amended for
        // static virtual methods) — explicitly, by name and shape, or not at
        // all, in which case a `static virtual` member's own body runs.
        if let (Some(ct), false) = (constrained, has_this) {
            let declaring = self.loader.registry.method(declared).declaring_type;
            if self.loader.registry.ty(declaring).kind == TypeKind::Interface {
                let type_id = self.resolve_type(ct)?;
                match self.static_answer(type_id, declared)? {
                    StaticAnswer::Method(found) => direct = Some(found),
                    StaticAnswer::Inherited(found, of) => {
                        direct = Some(found);
                        construction = Some(of);
                    }
                    StaticAnswer::Number(f) => {
                        let mut type_args = alloc::vec![type_id];
                        type_args.extend_from_slice(&self.loader.registry.method(declared).generic_args);
                        return self.answer_as_number(f, args, type_args);
                    }
                }
                if let Some(t) = direct.filter(|t| *t != declared) {
                    let owner = self.loader.registry.method(t).declaring_type;
                    self.ensure_cctor(owner)?;
                }
            }
        }
        // Memory a pointer stands at is a place like another, typed by who
        // is called: `p->Move(1)` changes it.
        if has_this {
            if let Some(p) = args.first().and_then(|v| self.pointed(v)).filter(|p| !p.is_null()) {
                let of = match constrained {
                    Some(ct) => self.image_type(ct)?,
                    None => self.loader.registry.method(declared).declaring_type,
                };
                let ty = self.loader.registry.ty(of);
                if ty.kind.is_value_like() && ty.primitive.is_none() && ty.kind != TypeKind::Enum && self.image_size(of).is_some() {
                    args[0] = Value::Ref(raw_place(p));
                } else if constrained.is_some() && ty.kind.is_value_like() && self.image_size(of).is_some() {
                    let v = self.load_image(p, of)?;
                    args[0] = Value::Obj(self.box_value(of, v));
                } else if constrained.is_none() && ty.kind.is_value_like() && self.image_size(of).is_some() {
                    // `p[1].ToString()` of a number: what is there.
                    args[0] = self.load_image(p, of)?;
                }
            }
        }
        if let (Some(ct), true) = (constrained, has_this) {
            let mut type_id = self.resolve_type(ct)?;
            let value_like = self.loader.registry.ty(type_id).kind.is_value_like();
            // `Nullable<T>` overrides `ToString`, `Equals` and `GetHashCode`
            // with what its value does, or what an absent one does.
            if self.loader.registry.ty(type_id).is_named("System", "Nullable`1") {
                if let Some(Value::Ref(r)) = args.first().cloned() {
                    let held = if let ByRef::Bytes { .. } = r { let t = self.image_type(ct)?; self.load_as(r, t)? } else { self.load_indirect(r)? };
                    let held = match held {
                        Value::Struct(s) if s.fields.first().is_some_and(|f| f.is_truthy()) => s.fields.get(1).cloned(),
                        _ => None,
                    };
                    match held {
                        Some(inner) => {
                            type_id = self.frame_nullable_argument(ct).unwrap_or(type_id);
                            args[0] = Value::Obj(self.box_value(type_id, inner));
                        }
                        None => {
                            let result = match self.loader.registry.method(declared).name.as_str() {
                                "ToString" => Some(Value::Obj(self.alloc_string(""))),
                                "GetHashCode" => Some(Value::I32(0)),
                                "Equals" => Some(Value::I32(args.get(1).is_some_and(|o| o.is_null()) as i32)),
                                _ => None,
                            };
                            let Some(result) = result else { return Err(ExecutionError::null_reference()) };
                            self.push(result);
                            return Ok(StepOutcome::Continue);
                        }
                    }
                }
            }
            if let Some(first) = args.first() {
                if let Value::Ref(r) = first.clone() {
                    let of = if let ByRef::Bytes { .. } = r { self.image_type(ct)? } else { type_id };
                    let inner = self.load_as(r.clone(), of)?;
                    let zeros = (inner.is_null() && self.loader.registry.ty(type_id).is_struct_held_as_object())
                        .then(|| self.zeros_held_as_object(ct, type_id));
                    let Some(first) = args.first_mut() else { return Err(ExecutionError::null_reference()) };
                    *first = if value_like {
                        Value::Obj(self.box_value(type_id, inner))
                    } else if zeros.is_some() && inner.is_null() {
                        zeros.unwrap_or(Value::Null)
                    } else {
                        inner
                    };
                    if value_like && virtual_call && has_this {
                        if let Some(h) = first.as_handle() {
                            let t = self.resolve_virtual_target(h, declared)?;
                            if self.loader.registry.method(t).declaring_type == type_id && !self.is_native_method(t) {
                                *first = Value::Ref(r);
                                direct = Some(t);
                            }
                        }
                    }
                }
            }
        }

        let target = if let Some(t) = direct {
            t
        } else if virtual_call && has_this {
            match args.first().and_then(|v| v.as_handle()) {
                Some(h) if !h.is_null() => match self
                    .interface_variant(h, declared, token, &call_site_args)
                    .or_else(|| self.interface_overload_by_argument(h, declared, &args))
                {
                    Some(m) => m,
                    None => self.resolve_virtual_target(h, declared)?,
                },
                Some(_) => return Err(ExecutionError::null_reference()),
                None => declared,
            }
        } else {
            declared
        };

        if has_this && args.first().is_some_and(|v| v.is_null()) {
            return Err(ExecutionError::null_reference());
        }

        // A value type's method takes an unboxed `this`. Dispatch may have
        // arrived here through a box — `object.ToString()` on a boxed `int`
        // resolves to `Int32::ToString` — so unwrap it, exactly as the CLR
        // does when it calls a value type's method on a boxed instance.
        if has_this {
            let target_type = self.loader.registry.method(target).declaring_type;
            if self.loader.registry.ty(target_type).kind.is_value_like() {
                match args.first().cloned() {
                    Some(Value::Obj(h)) => {
                        // IL code gets a pointer into the box (it may take
                        // field addresses of `this`, or write through it);
                        // natives keep receiving the value itself.
                        if self.is_native_method(target) {
                            if let Some(inner) = self.heap.with::<ClrBox, _>(h, |b| b.value.clone()) {
                                args[0] = inner;
                            }
                        } else if self.heap.with::<ClrBox, _>(h, |_| ()).is_some() {
                            args[0] = Value::Ref(ByRef::Boxed { object: h });
                        }
                    }
                    // A raw pointer used as a value type's receiver. `p[0] + ","`
                    // compiles to `Int32::ToString()` with the pointer *as*
                    // `this`, so without this the method reads the pointer
                    // itself and every such value renders as zero.
                    //
                    // The width comes from the declaring type, which is the only
                    // place it is written down: the pointer does not carry one.
                    Some(Value::Ptr(ptr)) => {
                        // A struct (`ptr[i].X` over `stackalloc Vector[4]`) is
                        // its byte image; a primitive is read at its width.
                        let ty = self.loader.registry.ty(target_type);
                        let bytes = self
                            .heap
                            .with::<ClrArray, _>(ptr.buffer, |a| matches!(a.storage, crate::ArrayStorage::U8(_)))
                            .unwrap_or(false);
                        if bytes
                            && (ty.primitive.is_some() || ty.kind == TypeKind::ValueType || ty.kind == TypeKind::Enum)
                            && self.image_size(target_type).is_some()
                        {
                            args[0] = self.load_image(ptr, target_type)?;
                        } else {
                            let size = self.size_of(target_type);
                            args[0] = self.load_pointer_sized(ptr, size)?;
                        }
                    }
                    _ => {}
                }
            }
        }

        self.stage_type_arguments(call_site_args);
        self.site_construction = construction;
        match self.enter(target, args)? {
            Entered::Frame => {
                if construction.is_some() {
                    self.frame().construction = construction;
                }
                Ok(StepOutcome::Continue)
            }
            // A constructor makes its object for `newobj`. Called, it has set
            // the variable it was given (`ldloca d; call DateTime::.ctor`),
            // and what it answers would lie on the stack under the next `dup`.
            Entered::Native(Some(v)) if !returns_void => {
                self.push(v);
                Ok(StepOutcome::Continue)
            }
            Entered::Native(_) => Ok(StepOutcome::Continue),
        }
    }

    /// Whether a call token resolves the same way from every frame: a method
    /// definition, or a member reference that is not a multi-dimensional
    /// array accessor and whose owner is not a generic instantiation (which
    /// the calling frame may close differently) and carries no type
    /// arguments. A `MethodSpec` never is.
    fn site_is_fixed(&self, token: Token) -> bool {
        match token.table() {
            Some(TableId::MethodDef) => true,
            Some(TableId::MemberRef) => {
                let assembly = self.frame_ref().assembly;
                let loaded = self.loader.assembly(assembly);
                self.md_array_ref(token).is_none()
                    && !loaded.member_ref_open_class.contains_key(&token.row())
                    && self.loader.member_ref_type_args(assembly, token).is_none_or(|a| a.is_empty())
            }
            _ => false,
        }
    }

    /// The native half a call of `token` reaches from any frame.
    pub(super) fn fixed_native(&mut self, token: Token) -> Option<MethodId> {
        let assembly = self.frame_ref().assembly;
        let loaded = self.loader.assembly(assembly);
        if token.table() != Some(TableId::MemberRef)
            || self.md_array_ref(token).is_some()
            || loaded.member_ref_open_class.contains_key(&token.row())
            || self.constructed_owner(token).is_some()
        {
            return None;
        }
        let method = self.resolve_method(token).ok()?;
        let info = self.loader.registry.method(method);
        (self.is_native_method(method) && info.generic_args.is_empty()).then_some(method)
    }

    /// True when a type token names a generic parameter rather than a type
    /// this runtime can identify.
    fn token_names_a_generic_parameter(&self, token: Token) -> bool {
        if token.table() != Some(TableId::TypeSpec) {
            return false;
        }
        let Some(assembly) = self.current_assembly() else { return false };
        matches!(
            self.loader.assembly(assembly).type_specs.get(&token.row()),
            Some(TypeSig::Var(_) | TypeSig::MVar(_))
        )
    }

    /// A native implementation the *receiver's* type provides for `name`.
    ///
    /// Both binding keys are tried, in the same order `enter` uses: the typed
    /// one first, then the arity fallback. Checking only the typed key was a
    /// real bug — `Type::GetCustomAttributes` is registered by arity, so a
    /// virtual call declared on `MemberInfo` reached the base implementation
    /// and read a type id as a method id.
    fn native_override(
        &mut self,
        actual_type: TypeId,
        name: &str,
        sig: &rustclr_metadata::MethodSig,
        from: AssemblyId,
    ) -> Option<MethodId> {
        let receiver = self.loader.registry.ty(actual_type).full_name();
        for candidate in [
            crate::naming::native_key_typed(&receiver, name, sig),
            crate::naming::native_key(&receiver, name, sig),
        ] {
            if self.natives.contains_key(candidate.as_str()) {
                return Some(self.loader.intern_internal_call(
                    actual_type,
                    name,
                    sig.clone(),
                    candidate,
                    from,
                ));
            }
        }
        None
    }

    /// Picks the most-derived implementation for a virtual call.
    pub fn resolve_virtual_target(
        &mut self,
        receiver: Handle,
        declared: MethodId,
    ) -> ExecResult<MethodId> {
        let info = self.loader.registry.method(declared);
        // `callvirt` on a method that is not virtual is a null check and a
        // direct call (ECMA-335 III.4.2) -- C# emits it for every instance
        // call. Searching the receiver's type by name would find a `new`
        // method that hides this one, and for a generic method it would find
        // the open definition and lose the instantiation `!!0` reads.
        if matches!(info.kind, MethodKind::Il(_)) && !info.is_virtual() {
            return Ok(declared);
        }
        let target = self.resolve_virtual_definition(receiver, declared)?;
        if self.loader.registry.method(declared).generic_args.is_empty() {
            return Ok(target);
        }
        let generic_args = self.loader.registry.method(declared).generic_args.clone();
        // A virtual generic method: the override found by dispatch is the open
        // definition. Give it the call site's type arguments, or `typeof(T)`
        // inside the override has nothing to read.
        Ok(self.instantiate_like(target, &generic_args))
    }

    /// The override of `found` that the receiver's type actually runs.
    ///
    /// Interface dispatch matches by name and shape, and can match a base
    /// class's virtual method before a derived override: the base sits in the
    /// interface's assembly, so their tokens compare equal, where the override
    /// in a program names the same parameter type with its own tokens. The
    /// vtable was built with that comparison done properly, so a virtual match
    /// is taken through its slot. Rustzor's renderer calls
    /// `IComponent.SetParametersAsync(ParameterView)` this way, and a page's
    /// override of it never ran.
    fn most_derived(&self, actual_type: TypeId, found: MethodId) -> MethodId {
        let info = self.loader.registry.method(found);
        if !info.is_virtual() {
            return found;
        }
        let Some(slot) = info.vtable_slot else { return found };
        match self.loader.registry.ty(actual_type).vtable.get(slot as usize) {
            Some(&m) if self.loader.registry.method(m).name == info.name => m,
            _ => found,
        }
    }

    fn resolve_virtual_definition(
        &mut self,
        receiver: Handle,
        declared: MethodId,
    ) -> ExecResult<MethodId> {
        let actual_type = match self.type_of(receiver) {
            Some(t) => t,
            None => return Ok(declared),
        };
        if let Some(&known) = self.dispatch_cache.get(&(declared, actual_type)) {
            return Ok(known);
        }
        let found = self.resolve_virtual_uncached(actual_type, declared)?;
        self.dispatch_cache.insert((declared, actual_type), found);
        Ok(found)
    }

    /// A generic interface implemented more than once in the receiver's
    /// hierarchy, for different type arguments: the call site's arguments
    /// pick the implementation (the dispatch cache is keyed by method and
    /// type only, so it cannot hold this).
    fn interface_variant(&mut self, receiver: Handle, declared: MethodId, token: Token, args: &[TypeId]) -> Option<MethodId> {
        if args.is_empty() {
            return None;
        }
        let declaring = self.loader.registry.method(declared).declaring_type;
        if self.loader.registry.ty(declaring).kind != TypeKind::Interface {
            return None;
        }
        let actual = self.type_of(receiver)?;
        match self.interface_choice(actual, declared, args) {
            Implementation::One(m) => return Some(m),
            Implementation::Unknown => return None,
            Implementation::Several => {}
        }
        // Execution's arguments leave out what a framework generic is of.
        let row = self.member_row(token)?;
        let loaded = self.loader.assembly(self.frame_ref().assembly);
        let class = *loaded.member_ref_open_class.get(&row).or_else(|| loaded.interface_class.get(&row))?;
        let TypeSig::GenericInst { args, .. } = loaded.type_specs.get(&class.row())?.clone() else { return None };
        let exact: Vec<TypeId> = args.iter().map(|a| self.frame_argument_of_sig(a)).collect::<Option<_>>()?;
        match self.interface_choice(actual, declared, &exact) {
            Implementation::One(m) => Some(m),
            _ => None,
        }
    }

    fn interface_choice(&mut self, actual: TypeId, declared: MethodId, args: &[TypeId]) -> Implementation {
        let known = self.interface_choices.get(&(declared, actual));
        if let Some((_, choice)) = known.and_then(|list| list.iter().find(|(of, _)| of == args)) {
            return *choice;
        }
        let choice = match self.loader.implementation_for(actual, declared, args) {
            Implementation::One(m) => Implementation::One(self.most_derived(actual, m)),
            other => other,
        };
        self.interface_choices.entry((declared, actual)).or_default().push((args.to_vec(), choice));
        choice
    }

    /// A class that implements one generic interface for two type arguments
    /// with ordinary overloads -- Avalonia's `BindingEntryBase<TValue,TSource>`
    /// is `IObserver<TSource>` and `IObserver<BindingValue<TSource>>`, with
    /// `OnNext(TSource)` and `OnNext(BindingValue<TSource>)`. Generics are
    /// erased, so name-and-shape dispatch cannot tell them apart; the argument
    /// can. Only when the receiver has more than one candidate (cached).
    fn interface_overload_by_argument(&mut self, receiver: Handle, declared: MethodId, args: &[Value]) -> Option<MethodId> {
        let info = self.loader.registry.method(declared);
        if !info.signature.has_this || info.signature.params.is_empty() {
            return None;
        }
        let declaring = info.declaring_type;
        if self.loader.registry.ty(declaring).kind != TypeKind::Interface
            || self.loader.registry.ty(declaring).generic_param_count == 0
        {
            return None;
        }
        let actual = self.type_of(receiver)?;
        let candidates = match self.overload_candidates.get(&(declared, actual)) {
            Some(c) => c.clone(),
            None => {
                let mut found = self.loader.namesakes(actual, declared);
                if found.len() < 2 {
                    found.clear();
                }
                self.overload_candidates.insert((declared, actual), found.clone());
                found
            }
        };
        if candidates.len() < 2 {
            return None;
        }
        let mut best: Option<(i32, MethodId)> = None;
        let mut tie = false;
        for m in candidates {
            let Some(score) = self.overload_score(m, &args[1..]) else { continue };
            match best {
                Some((b, _)) if score < b => {}
                Some((b, _)) if score == b => tie = true,
                _ => {
                    best = Some((score, m));
                    tie = false;
                }
            }
        }
        if tie {
            return None;
        }
        best.map(|(_, m)| m)
    }

    /// How well `args` fit `method`'s parameters: None = one cannot fit.
    fn overload_score(&mut self, method: MethodId, args: &[Value]) -> Option<i32> {
        for a in args {
            if let Value::Obj(h) = a {
                self.type_of(*h);
            }
        }
        let info = self.loader.registry.method(method);
        let assembly = self.loader.assembly_opt(info.assembly)?;
        let mut score = 0;
        for (p, a) in info.signature.params.iter().zip(args) {
            let p = p.unwrap_modifiers();
            let arg_type = match a {
                Value::Struct(s) => Some(s.type_id),
                Value::Obj(h) if !h.is_null() => self.peek_type_of(*h),
                _ => None,
            };
            let definition_of = |t: TypeId| self.loader.registry.ty(t).generic_definition.unwrap_or(t);
            match p {
                TypeSig::Var(_) | TypeSig::MVar(_) => score += 1,
                TypeSig::GenericInst { definition, .. } => {
                    let d = self.loader.resolve_type_token(assembly, *definition)?;
                    let d = definition_of(d);
                    match arg_type {
                        Some(t) if self.loader.registry.base_chain(t).any(|x| definition_of(x) == d) => score += 3,
                        Some(t) if self.loader.registry.is_assignable_to(t, d) => score += 2,
                        _ => return None,
                    }
                }
                TypeSig::ValueType(tok) | TypeSig::Class(tok) => {
                    let want = self.loader.resolve_type_token(assembly, *tok)?;
                    match arg_type {
                        Some(t) if t == want || self.loader.registry.is_assignable_to(t, want) => score += 2,
                        None if matches!(p, TypeSig::Class(_)) && matches!(a, Value::Null | Value::Obj(_)) => score += 1,
                        _ => return None,
                    }
                }
                _ => score += 1,
            }
        }
        Some(score)
    }

    /// The method an object of `actual` runs when `declared`, of a class or an
    /// interface it is one of, is called.
    pub fn implementation_on(&mut self, actual: TypeId, declared: MethodId) -> ExecResult<MethodId> {
        self.resolve_virtual_uncached(actual, declared)
    }

    fn resolve_virtual_uncached(
        &mut self,
        actual_type: TypeId,
        declared: MethodId,
    ) -> ExecResult<MethodId> {
        let info = self.loader.registry.method(declared);
        let (declaring, from) = (info.declaring_type, info.assembly);

        // Interface dispatch: the declared slot is meaningless on the target,
        // so match by name and shape across the receiver's hierarchy.
        if self.loader.registry.ty(declaring).kind == TypeKind::Interface {
            let name = info.name.clone();
            let sig = info.signature.clone();
            // An explicit implementation is emitted under a mangled name, so it
            // has to be looked up through `MethodImpl` before matching by
            // shape — otherwise it is invisible.
            if let Some(m) = self.loader.explicit_implementation(actual_type, declared) {
                return Ok(self.most_derived(actual_type, m));
            }
            // The interface may be declared in another assembly than the
            // implementation: `IEmbedder.EmbedAsync(IReadOnlyList<string>)`
            // names its parameter with that assembly's tokens.
            if let Some(m) = self.loader.implementation_by_name(actual_type, declared) {
                return Ok(self.most_derived(actual_type, m));
            }
            // A natively implemented receiver has no managed method to find —
            // `List<T>` carries no IL at all. Bind to its native
            // implementation instead, so `IEnumerable<T>::GetEnumerator` on a
            // list reaches the list's own enumerator rather than the
            // interface's unimplemented stub.
            //
            // An explicit implementation comes first, under the name C# gives
            // one — `IDictionary.GetEnumerator` on a dictionary yields
            // `DictionaryEntry`, where its public `GetEnumerator` yields
            // `KeyValuePair`.
            //
            // The receiver's bases are searched too: a program's own `class
            // Props : Dictionary<string, object>` dispatches to the dictionary's
            // native implementation.
            let explicit = format!("{}.{name}", self.loader.registry.ty(declaring).full_name());
            let chain: Vec<TypeId> = self.loader.registry.base_chain(actual_type).collect();
            for owner in chain {
                if self.loader.registry.ty(owner).is_named("System", "Object") {
                    break;
                }
                if let Some(m) = self.native_override(owner, &explicit, &sig, from) {
                    return Ok(m);
                }
                if let Some(m) = self.native_override(owner, &name, &sig, from) {
                    return Ok(m);
                }
            }
            // An interface it implements may have another body for the member. What
            // RustBCL has for a type of its own is found when that is run.
            if sig.has_this && self.loader.stand_in_on(actual_type, declared).is_none() {
                if let Some((body, _)) = self.loader.inherited_implementation(actual_type, declared) {
                    return Ok(body);
                }
            }
            return Ok(declared);
        }

        match info.vtable_slot {
            Some(slot) => Ok(self
                .loader
                .registry
                .resolve_virtual(actual_type, slot)
                .unwrap_or(declared)),
            // No slot means the declared method is a native stub — the
            // framework's own `Object::ToString`, `Equals` or `GetHashCode`,
            // which have no managed body and so were never laid out in a
            // vtable. A `callvirt` at one still has to reach the receiver's
            // override: `item.ToString()` compiles to a virtual call on
            // `System.Object::ToString`, and without this it printed the type
            // name instead of running the user's method.
            //
            // Only managed methods are found here — native stubs are not
            // recorded on their declaring type — so a native implementation is
            // never shadowed by this.
            None => {
                let name = info.name.clone();
                let sig = info.signature.clone();
                if let Some(m) = self.loader.implementation_by_name(actual_type, declared) {
                    return Ok(m);
                }
                // A managed subclass of a native framework type overrides it
                // in IL whose signature names its types with its own tokens
                // (Reflection.Emit's TypeBuilder : System.Type overriding
                // MakeGenericType(Type[])): match by name and arity, the
                // most derived override with a body, below the declaring type.
                if actual_type != declaring {
                    let arity = sig.params.len();
                    let chain: Vec<TypeId> = self.loader.registry.base_chain(actual_type).collect();
                    for owner in chain {
                        if owner == declaring || self.loader.registry.base_chain(declaring).any(|b| b == owner) {
                            break;
                        }
                        let hit = self.loader.registry.ty(owner).methods.iter().copied().find(|m| {
                            let mi = self.loader.registry.method(*m);
                            mi.name == name
                                && mi.is_virtual()
                                && !mi.is_static()
                                && matches!(mi.kind, MethodKind::Il(_))
                                && mi.signature.params.len() == arity
                        });
                        if let Some(m) = hit {
                            return Ok(m);
                        }
                    }
                }
                // The receiver's own native implementation wins over the one
                // declared on its base. `System.Type` derives from
                // `MemberInfo`, so `typeof(T).Name` is a virtual call on
                // `MemberInfo::get_Name` — and answering it with the base's
                // implementation would read a type id as a method id.
                if actual_type != declaring {
                    if let Some(m) = self.native_override(actual_type, &name, &sig, from) {
                        return Ok(m);
                    }
                }
                Ok(declared)
            }
        }
    }

    /// `method` instantiated with `generic_args`, made once and remembered.
    ///
    /// Made by the loader, so it is logged like every other growth and every
    /// thread's copy of the registry agrees on the id.
    fn instantiate_like(&mut self, method: MethodId, generic_args: &[TypeId]) -> MethodId {
        if generic_args.is_empty() || !self.loader.registry.method(method).generic_args.is_empty() {
            return method;
        }
        self.loader.instantiate_method(method, generic_args)
    }

    /// Whether `ctor` can be skipped entirely, remembered after the first ask.
    ///
    /// The answer cannot change: it is a property of the IL, which is fixed
    /// once loaded.
    fn constructor_is_a_formality(&mut self, ctor: MethodId) -> bool {
        if let Some(&known) = self.trivial_ctors.get(ctor.index()) {
            return known;
        }
        let answer = self.loader.constructor_does_nothing(ctor);
        self.trivial_ctors.insert(ctor.index(), answer);
        answer
    }

    fn do_newobj(&mut self, token: Token) -> ExecResult<StepOutcome> {
        if let Some(outcome) = self.md_array_newobj(token)? {
            return Ok(outcome);
        }
        // `new Span<int>(ptr, 4)` is a `newobj`, and the width of an element
        // is only in the `int`. Staged the same way a `call` stages it.
        let call_site_args = self.call_site_type_arguments(token);
        let ctor = self.resolve_method(token)?;
        let info = self.loader.registry.method(ctor);
        let param_count = info.signature.params.len();
        // A constructor on a closed construction resolves to the *definition's*
        // method, because one body serves every construction — so the method's
        // declaring type is the open definition and would give the new instance
        // a type whose `T` is unknowable. The member reference remembers which
        // construction was named; prefer it.
        let type_id = self
            .frame_construction(token)
            .or_else(|| self.constructed_owner(token))
            // Reflection finds a framework constructor on the construction.
            .unwrap_or_else(|| self.loader.execution_type(self.loader.registry.method(ctor).declaring_type));

        // A tuple's type is all that says its `1` is `true`.
        let type_id = match self.loader.registry.framework_generic(type_id)
            && self.loader.registry.ty(type_id).name.starts_with("ValueTuple`")
        {
            true => self.made_construction(token).unwrap_or(type_id),
            false => type_id,
        };

        let kind = self.loader.registry.ty(type_id).kind;

        // For a class, everything that can run managed code or collect happens
        // here, while the constructor's arguments are still on the evaluation
        // stack. Once popped they live in a Rust `Vec` that no root reaches:
        // collecting after the pop reclaimed a string built for the
        // constructor (`new Tag("t" + i)`) before the constructor stored it.
        let is_class = kind != TypeKind::Delegate && !kind.is_value_like();
        if is_class {
            self.ensure_cctor(type_id)?;
            // A generic construction's declaring definition, which the
            // trivial-constructor shortcut below would otherwise run late.
            let declaring = self.loader.registry.method(ctor).declaring_type;
            if declaring != type_id {
                self.ensure_cctor(declaring)?;
            }
            self.maybe_collect();
        }

        let mut args = Vec::with_capacity(param_count + 1);
        for _ in 0..param_count {
            args.push(self.pop()?);
        }
        args.reverse();

        // Delegates are constructed by the runtime from (target, method).
        if kind == TypeKind::Delegate {
            let (method, of) = match args.get(1).and_then(|v| self.function_from(v)) {
                Some(found) => found,
                _ => {
                    return Err(ExecutionError::InvalidProgram(
                        "delegate constructor expects a method pointer".into(),
                    ))
                }
            };
            let receiver = args.first().and_then(|v| v.as_handle()).unwrap_or(Handle::NULL);
            let shown = self.made_construction(token).unwrap_or(TypeId::INVALID);
            let h = self.alloc_counted(type_id, ClrDelegate {
                type_id,
                shown,
                targets: vec![DelegateTarget { receiver, method, construction: of.is_valid().then_some(of) }],
            });
            self.push(Value::Obj(h));
            return Ok(StepOutcome::Continue);
        }

        if kind.is_value_like() {
            // `this` in a value-type constructor is a managed pointer, and
            // `newobj` has no slot to point at yet. Allocate a one-field cell
            // to serve as that slot: the constructor writes through it, and
            // `do_return` hands the caller the field rather than the cell.
            //
            // Without this, a `record struct` or any struct with a real
            // constructor would silently yield its zero value.
            let zero = self.zero_of(type_id);
            let cell = match self.struct_cells.pop() {
                Some(cell) => {
                    self.heap.with_mut::<ClrObject, _>(cell, |o| o.fields[0] = zero);
                    cell
                }
                None => {
                    let object_type = self.loader.core().object;
                    let mut cell = ClrObject::new(object_type, 1);
                    cell.fields[0] = zero;
                    self.alloc_clr_object(cell)
                }
            };

            let mut call_args = Vec::with_capacity(param_count + 1);
            call_args.push(Value::Ref(ByRef::Field { object: cell, slot: 0 }));
            call_args.extend(args);

            self.stage_type_arguments(call_site_args.clone());
            self.stage_type_arguments(call_site_args);
        match self.enter(ctor, call_args)? {
                Entered::Frame => {
                    let frame = self.frames.last_mut().expect("ctor frame");
                    frame.pending_newobj = Some(cell);
                    frame.pending_newobj_is_cell = true;
                    return Ok(StepOutcome::Continue);
                }
                // A native constructor either returned the value directly or
                // wrote it into the cell.
                Entered::Native(Some(v)) => {
                    self.push(v);
                    return Ok(StepOutcome::Continue);
                }
                Entered::Native(None) => {
                    let constructed = self
                        .heap.with::<ClrObject, _>(cell, |o| o.fields.first().cloned()).flatten()
                        .unwrap_or_else(|| self.zero_of(type_id));
                    self.push(constructed);
                    return Ok(StepOutcome::Continue);
                }
            }
        }

        // No collection between here and the constructor's frame: the new
        // object and its arguments are rooted only once that frame exists.
        let handle = self.alloc_object(type_id);

        // The framework's generic classes are one class for every `T`, and the
        // object says which it was made as.
        if let Some(construction) = self.made_construction(token) {
            self.show_as(handle, construction);
        }

        // A constructor that provably does nothing is not called.
        //
        // Roslyn writes one for every class that declares none: load `this`,
        // call `object`'s constructor, return. Running it costs two managed
        // frames and a native call to reach a method whose body is empty, and
        // the fields it would leave untouched are already at the zero
        // `alloc_object` gave them. In the `alloc` benchmark that is 600,000
        // frames and 300,000 native calls that achieve nothing.
        //
        // The class constructor still has to run — `ensure_cctor` above covers
        // the constructed type, and this covers the declaring one, which differ
        // for a generic construction.
        if self.constructor_is_a_formality(ctor) {
            self.push(Value::Obj(handle));
            return Ok(StepOutcome::Continue);
        }

        let mut call_args = Vec::with_capacity(param_count + 1);
        call_args.push(Value::Obj(handle));
        call_args.extend(args);

        self.stage_type_arguments(call_site_args);
        match self.enter(ctor, call_args)? {
            Entered::Frame => {
                // The constructor returns void; the new object must end up on
                // the caller's stack. Record it so `do_return` can push it.
                self.frames.last_mut().expect("ctor frame").pending_newobj = Some(handle);
                Ok(StepOutcome::Continue)
            }
            // A string is immutable and sized by its constructor, so
            // `new string('*', 4)` is the native constructor's *result*, not
            // the empty object `newobj` allocated for it.
            Entered::Native(Some(v)) if kind == TypeKind::String => {
                self.push(v);
                Ok(StepOutcome::Continue)
            }
            Entered::Native(_) => {
                self.push(Value::Obj(handle));
                Ok(StepOutcome::Continue)
            }
        }
    }

    // -- fields ------------------------------------------------------------------

    pub(super) fn load_field(&mut self, obj: &Value, token: Token) -> ExecResult<Value> {
        let field = self.resolve_field(token)?;
        self.load_field_id(obj, field)
    }

    /// `ldfld` of an already resolved field.
    pub(crate) fn load_field_id(&mut self, obj: &Value, field: FieldId) -> ExecResult<Value> {
        if self.loader.registry.field(field).is_static {
            self.ensure_cctor(self.loader.registry.field(field).declaring_type)?;
            return Ok(self.loader.static_value(field).clone());
        }

        match obj {
            Value::Obj(h) if !h.is_null() => {
                // No `type_of` here: the slot is a property of the field, so
                // asking the heap for the receiver's type would be a second
                // trip through its lock to learn something already known. The
                // bounds check inside the closure is what keeps a receiver
                // that somehow lacks the field an error rather than a read of
                // the wrong slot.
                let slot = self
                    .field_slot(TypeId::INVALID, field)
                    .ok_or_else(|| self.missing_field(field))?;
                self.heap.with::<ClrObject, _>(*h, |o| o.fields.get(slot).cloned()).flatten()
                    .ok_or_else(|| self.missing_field(field))
            }
            Value::Ref(r) => {
                // The common case -- `ldloca; ldfld`, or `this.X` in a struct's
                // method -- reads the one field where it lives, instead of
                // copying the whole struct out first.
                if let Some(slot) = self.field_slot(TypeId::INVALID, field) {
                    let mut out = None;
                    self.slot_mut(r, &mut |v| {
                        if let Value::Struct(s) = v {
                            out = Some(s.fields.get(slot).cloned().unwrap_or(Value::Null));
                        }
                    });
                    if let Some(v) = out {
                        return Ok(v);
                    }
                }
                let inner = self.load_indirect(r.clone())?;
                // A struct nested in another starts as a scalar zero (its
                // layout is filled in on first write — see `set_struct_field`),
                // so a read of one of its fields before anything wrote it is
                // a read of a zero struct, not a null dereference.
                let inner = self.promote_collapsed(inner, field);
                self.load_field_id(&inner, field)
            }
            Value::Struct(s) => {
                let slot = self.field_slot(s.type_id, field).unwrap_or(0);
                Ok(s.fields.get(slot).cloned().unwrap_or(Value::Null))
            }
            _ => Err(ExecutionError::null_reference()),
        }
    }

    fn store_field(&mut self, obj: &Value, token: Token, value: Value) -> ExecResult<()> {
        let field = self.resolve_field(token)?;
        self.store_field_id(obj, field, value)
    }

    /// `stfld` of an already resolved field.
    pub(crate) fn store_field_id(&mut self, obj: &Value, field: FieldId, value: Value) -> ExecResult<()> {
        if self.loader.registry.field(field).is_static {
            self.ensure_cctor(self.loader.registry.field(field).declaring_type)?;
            self.loader.set_static(field, value);
            return Ok(());
        }

        // A struct is assigned through a managed pointer: read it, update the
        // slot, write it back. C# reaches every field of a local struct this
        // way (`ldloca`; `stfld`).
        if let Value::Ref(r) = obj {
            // In place when the slot is reachable and already holds the
            // struct with room for the field; otherwise read-modify-write
            // below (which also builds the struct from a collapsed zero).
            let info = self.loader.registry.field(field);
            let declaring = info.declaring_type;
            if info.offset.is_some() {
                if let Some((to, of)) = self.union_member(r, field) {
                    return self.store_as(to, of, value);
                }
                if self.overlaps_of(declaring).is_some() {
                    let mut current = self.load_indirect(r.clone())?;
                    self.set_struct_field(&mut current, field, value)?;
                    return self.store_indirect(r.clone(), current);
                }
            }
            let mut value = Some(value);
            if let Some(slot) = self.field_slot(declaring, field) {
                self.slot_mut(r, &mut |v| {
                    if let Value::Struct(s) = v {
                        if slot < s.fields.len() {
                            crate::value::StructRef::make_mut(s).fields[slot] = value.take().expect("stored once");
                        }
                    }
                });
            }
            let Some(value) = value else { return Ok(()) };
            let mut current = self.load_indirect(r.clone())?;
            self.set_struct_field(&mut current, field, value)?;
            return self.store_indirect(r.clone(), current);
        }

        let h = obj.as_handle().filter(|h| !h.is_null()).ok_or_else(
            ExecutionError::null_reference,
        )?;
        let slot = self
            .field_slot(TypeId::INVALID, field)
            .ok_or_else(|| self.missing_field(field))?;
        let stored = self.heap.with_mut::<ClrObject, _>(h, |o| {
            if slot < o.fields.len() {
                o.fields[slot] = value;
                true
            } else {
                false
            }
        });
        match stored {
            Some(true) => Ok(()),
            _ => Err(self.missing_field(field)),
        }
    }

    /// `value` as the struct that declares `field`, when it is a scalar zero
    /// standing in for one; anything else unchanged.
    ///
    /// A struct-typed field of another struct is created as a scalar zero,
    /// because its own layout is filled in on first write. Reaching through a
    /// pointer to such a field — `this.walk.MoveNext()` on an enumerator held
    /// in a box — must see the zero struct, as `stfld` already does.
    fn promote_collapsed(&self, value: Value, field: FieldId) -> Value {
        match value {
            Value::Obj(h) if !h.is_null() => self.wrapped(value, self.loader.registry.field(field).declaring_type),
            Value::I32(0) | Value::Null => {
                let declaring = self.loader.registry.field(field).declaring_type;
                let ty = self.loader.registry.ty(declaring);
                if ty.kind.is_value_like() && ty.primitive.is_none() {
                    self.zero_of(declaring)
                } else {
                    value
                }
            }
            other => other,
        }
    }

    /// A reference read as a struct whose one field it is (`Unsafe.As` from
    /// `T[]` to `ImmutableArray<T>`): the struct. Anything else unchanged.
    fn wrapped(&self, value: Value, type_id: TypeId) -> Value {
        let ty = self.loader.registry.ty(type_id);
        if !ty.kind.is_value_like() || ty.primitive.is_some() {
            return value;
        }
        match self.zero_of(type_id) {
            Value::Struct(mut s) if s.fields.len() == 1 => {
                crate::value::StructRef::make_mut(&mut s).fields[0] = value;
                Value::Struct(s)
            }
            _ => value,
        }
    }

    /// Writes one field of an unboxed value-type instance in place.
    ///
    /// A struct whose zero value collapsed to a scalar (because its layout was
    /// not known when the local was created) is promoted to a full
    /// [`StructValue`] on first field write, so the remaining fields survive.
    fn set_struct_field(
        &mut self,
        target: &mut Value,
        field: FieldId,
        value: Value,
    ) -> ExecResult<()> {
        let declaring = self.loader.registry.field(field).declaring_type;
        let slot = self
            .field_slot(declaring, field)
            .ok_or_else(|| self.missing_field(field))?;

        if !matches!(target, Value::Struct(_)) {
            *target = self.zero_of(declaring);
        }

        match target {
            Value::Struct(s) => {
                let s = crate::value::StructRef::make_mut(s);
                if s.fields.len() <= slot {
                    s.fields.resize(slot + 1, Value::Null);
                }
                s.fields[slot] = value;
                if self.loader.registry.field(field).offset.is_some() {
                    self.spread(declaring, &mut s.fields, slot);
                }
                Ok(())
            }
            // A struct with no fields has nothing to write.
            _ => Ok(()),
        }
    }


    // -- raw pointers --------------------------------------------------------
    //
    // A raw pointer is a buffer plus a byte offset. Reading or writing through
    // one has to land on the right element of that buffer, which means turning
    // the byte offset back into an index using the storage's element width.
    // Aligned access is all C# emits for `int*` over `int[]` or over
    // `stackalloc int[n]`, and an unaligned one is refused rather than
    // silently reading across two elements.

    /// The byte buffer `stackalloc` gets.
    ///
    /// A `byte[]`, so `element_width` is one and offsets are indices. Living
    /// on the managed heap rather than the native stack is what makes it safe:
    /// the pointer roots it, so it outlives every reference to it.
    pub(super) fn alloc_byte_buffer(&mut self, size: usize) -> Handle {
        let element_type = self.loader.primitive_type(crate::types::Primitive::Byte);
        let array_type = self
            .loader
            .registry
            .find_sz_array(element_type)
            .unwrap_or_else(|| self.loader.core().array);
        self.alloc_counted_array(ClrArray {
            array_type,
            element_type,
            storage: ArrayStorage::U8(vec![0u8; size]),
            dimensions: vec![size as u32],
        })
    }

    /// How many bytes an indirect instruction touches.
    ///
    /// The width is in the opcode, not in the pointer — `int* p` and `byte* q`
    /// are the same value here, and `*p` versus `*q` is the difference between
    /// `ldind.i4` and `ldind.u1`. Reading it from the buffer instead truncated
    /// every `stackalloc int[]` write to one byte, which happened to be
    /// invisible for values below 256.
    fn access_width(op: Op) -> Option<(usize, bool)> {
        Some(match op {
            Op::LdindI1 | Op::StindI1 => (1, true),
            Op::LdindU1 => (1, false),
            Op::LdindI2 | Op::StindI2 => (2, true),
            Op::LdindU2 => (2, false),
            Op::LdindI4 | Op::StindI4 | Op::LdindR4 | Op::StindR4 => (4, true),
            Op::LdindU4 => (4, false),
            Op::LdindI8 | Op::StindI8 | Op::LdindR8 | Op::StindR8 => (8, true),
            Op::LdindI | Op::StindI => (8, true),
            _ => return None,
        })
    }

    /// The buffer behind a pointer, and how wide its elements are.
    fn pointer_buffer(&mut self, p: RawPtr) -> ExecResult<(Handle, usize)> {
        if p.is_null() {
            return Err(ExecutionError::null_reference());
        }
        let width = self
            .heap
            .with::<ClrArray, _>(p.buffer, |a| a.storage.element_width())
            .flatten()
            .ok_or_else(|| {
                ExecutionError::Unsupported(
                    "dereferencing a pointer into storage that is not laid out in bytes".into(),
                )
            })?;
        if p.offset < 0 {
            return Err(ExecutionError::exception(
                ClrExceptionKind::IndexOutOfRange,
                "a pointer read before the start of its buffer",
            ));
        }
        Ok((p.buffer, width))
    }

    /// Reads through a pointer at a width taken from a type rather than an
    /// opcode.
    pub(super) fn load_pointer_sized(&mut self, p: RawPtr, size: usize) -> ExecResult<Value> {
        let op = match size {
            1 => Op::LdindI1,
            2 => Op::LdindI2,
            8 => Op::LdindI8,
            _ => Op::LdindI4,
        };
        self.load_through_pointer(p, op)
    }

    /// The `count` bytes the pointer `v` leads to, for a native member that is
    /// given one: into an array, or to a variable.
    pub fn bytes_through(&mut self, v: &Value, count: usize) -> ExecResult<Vec<u8>> {
        match (self.as_raw_pointer(v), v) {
            _ if count == 0 => Ok(Vec::new()),
            (Some(p), _) => self.read_bytes(p, count),
            (_, Value::Ref(r)) => self.place_bytes(r, count),
            _ => Err(ExecutionError::null_reference()),
        }
    }

    /// Puts `bytes` where the pointer `v` leads to.
    pub fn set_bytes_through(&mut self, v: &Value, bytes: &[u8]) -> ExecResult<()> {
        match (self.as_raw_pointer(v), v) {
            _ if bytes.is_empty() => Ok(()),
            (Some(p), _) => self.store_bytes(p, bytes),
            (_, Value::Ref(r)) => self.set_place_bytes(r, bytes),
            _ => Err(ExecutionError::null_reference()),
        }
    }

    /// The number of the type `kind` that a pointer leads to.
    pub fn read_pointer_as(&mut self, p: RawPtr, kind: Primitive) -> ExecResult<Value> {
        let op = match kind {
            Primitive::Boolean | Primitive::Byte => Op::LdindU1,
            Primitive::SByte => Op::LdindI1,
            Primitive::Char | Primitive::UInt16 => Op::LdindU2,
            Primitive::Int16 => Op::LdindI2,
            Primitive::Int64 | Primitive::UInt64 | Primitive::IntPtr | Primitive::UIntPtr => Op::LdindI8,
            Primitive::Single => Op::LdindR4,
            Primitive::Double => Op::LdindR8,
            _ => Op::LdindI4,
        };
        Ok(match (kind, self.load_through_pointer(p, op)?) {
            (Primitive::IntPtr | Primitive::UIntPtr, Value::I64(n)) => Value::NativeInt(n),
            (_, v) => v,
        })
    }

    /// Puts a number of the type `kind` where a pointer leads to.
    pub fn write_pointer_as(&mut self, p: RawPtr, value: Value, kind: Primitive) -> ExecResult<()> {
        let op = match kind {
            Primitive::Boolean | Primitive::Byte | Primitive::SByte => Op::StindI1,
            Primitive::Char | Primitive::UInt16 | Primitive::Int16 => Op::StindI2,
            Primitive::Int64 | Primitive::UInt64 | Primitive::IntPtr | Primitive::UIntPtr => Op::StindI8,
            Primitive::Single => Op::StindR4,
            Primitive::Double => Op::StindR8,
            _ => Op::StindI4,
        };
        self.store_through_pointer(p, value, op)
    }

    pub(super) fn load_through_pointer(&mut self, p: RawPtr, op: Op) -> ExecResult<Value> {
        let (buffer, element) = self.pointer_buffer(p)?;
        let (width, signed) = Self::access_width(op).unwrap_or((element, true));

        // Reading exactly one element of a typed array — what `fixed` over an
        // `int[]` does — reads the value.
        if element == width && p.offset % element as i64 == 0 {
            let index = (p.offset / element as i64) as usize;
            let v = self
                .heap
                .with::<ClrArray, _>(buffer, |a| a.storage.get(index))
                .flatten()
                .ok_or_else(|| past_the_end("read"))?;
            // The bits of a `double` read as a `long`, and back.
            return Ok(match (v, op) {
                (Value::I32(n), Op::LdindR4) => Value::F(f32::from_bits(n as u32) as f64),
                (Value::I64(n), Op::LdindR8) => Value::F(f64::from_bits(n as u64)),
                (v, _) => v,
            });
        }

        // Otherwise the value is assembled from `width` bytes, little-endian.
        let bytes = self.read_bytes(p, width)?;
        let mut raw = 0u64;
        for (n, b) in bytes.iter().enumerate() {
            raw |= (*b as u64) << (8 * n);
        }
        Ok(match (width, signed, op) {
            (4, _, Op::LdindR4) => Value::F(f32::from_bits(raw as u32) as f64),
            (8, _, Op::LdindR8) => Value::F(f64::from_bits(raw)),
            (1, true, _) => Value::I32(raw as u8 as i8 as i32),
            (1, false, _) => Value::I32(raw as u8 as i32),
            (2, true, _) => Value::I32(raw as u16 as i16 as i32),
            (2, false, _) => Value::I32(raw as u16 as i32),
            (4, true, _) => Value::I32(raw as u32 as i32),
            (4, false, _) => Value::I32(raw as u32 as i32),
            _ => Value::I64(raw as i64),
        })
    }

    pub(super) fn store_through_pointer(
        &mut self,
        p: RawPtr,
        value: Value,
        op: Op,
    ) -> ExecResult<()> {
        let (buffer, element) = self.pointer_buffer(p)?;
        let (width, _) = Self::access_width(op).unwrap_or((element, true));
        let value = self.in_an_integer(value);
        if matches!(value, Value::Ref(_)) {
            return Err(no_number());
        }

        if element == width && p.offset % element as i64 == 0 {
            let index = (p.offset / element as i64) as usize;
            let stored = self
                .heap
                .with_mut::<ClrArray, _>(buffer, |a| {
                    let floats = matches!(a.storage, crate::ArrayStorage::F32(_) | crate::ArrayStorage::F64(_));
                    let value = match (&value, op) {
                        (Value::F(f), Op::StindR4) if !floats => Value::I32((*f as f32).to_bits() as i32),
                        (Value::F(f), Op::StindR8) if !floats => Value::I64(f.to_bits() as i64),
                        (Value::I32(n), Op::StindI4) if floats => Value::F(f32::from_bits(*n as u32) as f64),
                        (Value::I64(n), Op::StindI8) if floats => Value::F(f64::from_bits(*n as u64)),
                        (v, _) => v.clone(),
                    };
                    if index < a.storage.len() {
                        a.storage.set(index, &value);
                        true
                    } else {
                        false
                    }
                })
                .unwrap_or(false);
            return if stored { Ok(()) } else { Err(past_the_end("write")) };
        }

        let raw = match (width, op) {
            (4, Op::StindR4) => (value.as_f64().unwrap_or(0.0) as f32).to_bits() as u64,
            (8, Op::StindR8) => value.as_f64().unwrap_or(0.0).to_bits(),
            _ => value.as_i64().unwrap_or(0) as u64,
        };
        self.store_bytes(p, &raw.to_le_bytes()[..width])
    }

    /// Writes bytes into whatever a pointer points into.
    fn store_bytes(&mut self, p: RawPtr, bytes: &[u8]) -> ExecResult<()> {
        let (buffer, _) = self.pointer_buffer(p)?;
        match self.heap.with_mut::<ClrArray, _>(buffer, |a| a.storage.write_raw(p.offset as usize, bytes)) {
            Some(true) => Ok(()),
            _ => Err(past_the_end("write")),
        }
    }

    /// The pointer the number `n` is: one of ours, or -- once the program has
    /// called into a native library -- an address.
    pub fn pointer_from(&self, n: i64) -> Option<RawPtr> {
        if let Some(p) = RawPtr::from_number(n, |place| self.heap.now_at(place)) {
            return Some(p);
        }
        #[cfg(target_has_atomic = "64")]
        if self.loader.native_memory.is_allowed() && (0x1_0000..1 << 47).contains(&n) {
            if let Some(p) = self.loader.native_memory.pointer_at(n) {
                return Some(p);
            }
            let base = n as usize & !(crate::value::REGION - 1);
            let byte = self.loader.primitive_type(Primitive::Byte);
            let array = self.heap.alloc(ClrArray {
                array_type: byte,
                element_type: byte,
                storage: crate::ArrayStorage::Native(crate::objects::NativeBytes { base, len: 2 * crate::value::REGION }),
                dimensions: vec![2 * crate::value::REGION as u32],
            });
            self.heap.pin(array);
            if self.loader.native_memory.adopt(base, array) {
                return self.loader.native_memory.pointer_at(n);
            }
        }
        None
    }

    /// The characters of the string `h` as an array, for a pointer to them;
    /// `None` when it is not a string.
    pub fn string_storage(&mut self, h: Handle) -> Option<Handle> {
        let text = self.heap.with_mut::<crate::ClrString, _>(h, |s| crate::objects::TextUnits::of(h, s))?;
        let char_type = self.loader.primitive_type(Primitive::Char);
        let array_type = self.loader.registry.find_sz_array(char_type).unwrap_or_else(|| self.loader.core().array);
        self.stats.allocations += 1;
        Some(self.heap.alloc(ClrArray {
            array_type,
            element_type: char_type,
            dimensions: vec![text.extent().1 as u32],
            storage: crate::ArrayStorage::Text(text),
        }))
    }

    /// `v`, with a number that is a pointer as that pointer.
    pub fn as_pointer_value(&self, v: Value) -> Value {
        match v {
            Value::NativeInt(n) | Value::I64(n) => self.pointer_from(n).map_or(v, Value::Ptr),
            v => v,
        }
    }

    /// The bytes a managed pointer into an array stands at; any other pointer
    /// as it is.
    pub fn as_raw_pointer(&self, v: &Value) -> Option<RawPtr> {
        match v {
            Value::Ptr(p) => Some(*p),
            Value::NativeInt(n) | Value::I64(n) => self.pointer_from(*n),
            Value::Ref(ByRef::ArrayElement { array, index }) => {
                let width = self.heap.with::<ClrArray, _>(*array, |a| a.storage.element_width()).flatten()?;
                Some(RawPtr { buffer: *array, offset: (*index as usize * width) as i64 })
            }
            _ => None,
        }
    }

    /// `cpblk`: copy `count` bytes from one pointer to another.
    ///
    /// Arrays of numbers have the bytes little-endian memory would hold; what
    /// holds references has none, and is refused.
    pub(super) fn copy_block(&mut self, to: Value, from: Value, count: usize) -> ExecResult<()> {
        if count == 0 {
            return Ok(());
        }
        if let (Value::Ref(_), _) | (_, Value::Ref(_)) = (&to, &from) {
            let bytes = match (self.as_raw_pointer(&from), &from) {
                (Some(p), _) => self.read_bytes(p, count)?,
                (_, Value::Ref(r)) => self.place_bytes(r, count)?,
                _ => return Err(ExecutionError::null_reference()),
            };
            return match (self.as_raw_pointer(&to), &to) {
                (Some(p), _) => self.store_bytes(p, &bytes),
                (_, Value::Ref(r)) => self.set_place_bytes(r, &bytes),
                _ => Err(ExecutionError::null_reference()),
            };
        }
        let (Some(to), Some(from)) = (self.as_raw_pointer(&to), self.as_raw_pointer(&from)) else {
            return Err(ExecutionError::Unsupported(
                "`cpblk` between anything other than pointers into arrays of numbers".into(),
            ));
        };
        let bytes = self.read_bytes(from, count)?;
        self.store_bytes(to, &bytes)
    }

    /// `initblk`: write one byte over and over.
    pub(super) fn fill_block(&mut self, to: Value, fill: u8, count: usize) -> ExecResult<()> {
        if count == 0 {
            return Ok(());
        }
        if let (None, Value::Ref(r)) = (self.as_raw_pointer(&to), &to) {
            return self.set_place_bytes(r, &vec![fill; count]);
        }
        let Some(to) = self.as_raw_pointer(&to) else {
            return Err(ExecutionError::Unsupported(
                "`initblk` on anything other than a pointer into an array of numbers".into(),
            ));
        };
        self.store_bytes(to, &vec![fill; count])
    }

    fn read_bytes(&mut self, from: RawPtr, count: usize) -> ExecResult<Vec<u8>> {
        let (buffer, _) = self.pointer_buffer(from)?;
        let mut out = vec![0; count];
        match self.heap.with::<ClrArray, _>(buffer, |a| a.storage.read_raw(from.offset as usize, &mut out)) {
            Some(true) => Ok(out),
            _ => Err(past_the_end("read")),
        }
    }

    // -- indirect access -----------------------------------------------------------

    /// Runs `f` on the slot `r` names, in place, when it is directly
    /// reachable: a local or argument of a live frame, a field of an object,
    /// the value in a box, a struct in an array, or a field of a struct in one
    /// of those. Returns whether `f` ran.
    pub(super) fn slot_mut(&mut self, r: &ByRef, f: &mut dyn FnMut(&mut Value)) -> bool {
        match r {
            ByRef::Local { frame, index } => match self.frames.iter_mut().rev().find(|x| x.id == *frame).and_then(|x| x.locals.get_mut(*index as usize)) {
                Some(v) => { f(v); true }
                None => false,
            },
            ByRef::Arg { frame, index } => match self.frames.iter_mut().rev().find(|x| x.id == *frame).and_then(|x| x.args.get_mut(*index as usize)) {
                Some(v) => { f(v); true }
                None => false,
            },
            ByRef::Field { object, slot } => self
                .heap
                .with_mut::<ClrObject, _>(*object, |o| o.fields.get_mut(*slot as usize).map(|v| f(v)).is_some())
                .unwrap_or(false),
            ByRef::Boxed { object } => self.heap.with_mut::<ClrBox, _>(*object, |b| f(&mut b.value)).is_some(),
            ByRef::StructField { base, slot } => {
                let at = *slot as usize;
                let mut ran = false;
                let reached = self.slot_mut(base, &mut |v| {
                    if let Value::Struct(s) = v {
                        if let Some(inner) = crate::value::StructRef::make_mut(s).fields.get_mut(at) {
                            f(inner);
                            ran = true;
                        }
                    }
                });
                reached && ran
            }
            // Structs in an array; numbers are not kept as `Value`s.
            ByRef::ArrayElement { array, index } => {
                let at = *index as usize;
                let here = self.heap.with_mut::<ClrArray, _>(*array, |a| match &mut a.storage {
                    ArrayStorage::Values(v) => v.get_mut(at).map(|v| f(v)),
                    _ => None,
                });
                here.flatten().is_some()
            }
            _ => false,
        }
    }

    pub(super) fn load_indirect(&mut self, r: ByRef) -> ExecResult<Value> {
        Ok(match r {
            ByRef::Local { frame, index } => self
                .frames
                .iter()
                .rev()
                .find(|f| f.id == frame)
                .and_then(|f| f.locals.get(index as usize).cloned())
                .unwrap_or(Value::Null),
            ByRef::Arg { frame, index } => self
                .frames
                .iter()
                .rev()
                .find(|f| f.id == frame)
                .and_then(|f| f.args.get(index as usize).cloned())
                .unwrap_or(Value::Null),
            ByRef::Field { object, slot } => self
                .heap.with::<ClrObject, _>(object, |o| o.fields.get(slot as usize).cloned()).flatten()
                .ok_or_else(ExecutionError::null_reference)?,
            ByRef::Static { slot, .. } => self.loader.static_value(FieldId(slot)).clone(),
            ByRef::ArrayElement { array, index } => self
                .heap.with::<ClrArray, _>(array, |a| a.storage.get(index as usize)).flatten()
                .ok_or_else(|| ExecutionError::index_out_of_range(index as i64, 0))?,
            ByRef::Boxed { object } => self
                .heap.with::<ClrBox, _>(object, |b| b.value.clone())
                .ok_or_else(ExecutionError::null_reference)?,
            ByRef::StructField { base, slot } => {
                let container = self.load_indirect(*base)?;
                match container {
                    Value::Struct(s) => s.fields.get(slot as usize).cloned().unwrap_or(Value::Null),
                    // The container is not a struct any more, which means the
                    // slot the pointer was taken from has been overwritten.
                    other => return Err(self.type_error("load through a struct field pointer", &other)),
                }
            }
            ByRef::Bytes { base, offset: 0 } => self.load_indirect(*base)?,
            ByRef::Bytes { .. } => return Err(untyped()),
        })
    }

    /// `ldind` through a pointer to bytes of a variable.
    fn load_bytes_of(&mut self, r: &ByRef, op: Op) -> ExecResult<Value> {
        let ByRef::Bytes { base, offset } = r else { return self.load_indirect(r.clone()) };
        let width = Self::access_width(op).map(|w| w.0).filter(|_| op != Op::LdindRef);
        // A reference, or a pointer, has no bytes; it is there or not.
        let Some(width) = width.filter(|_| *offset != 0 || self.has_image(base)) else { return self.load_indirect(r.clone()) };
        let mut raw = [0; 8];
        raw[..width].copy_from_slice(&self.place_bytes(r, width)?);
        let n = u64::from_le_bytes(raw);
        Ok(match op {
            Op::LdindR4 => Value::F(f32::from_bits(n as u32) as f64),
            Op::LdindR8 => Value::F(f64::from_bits(n)),
            Op::LdindI => Value::NativeInt(n as i64),
            Op::LdindI8 => Value::I64(n as i64),
            _ => Value::I32(n as i32),
        })
    }

    /// `stind` through one.
    fn store_bytes_of(&mut self, r: ByRef, value: Value, op: Op) -> ExecResult<()> {
        let ByRef::Bytes { base, offset } = &r else { return self.store_indirect(r, value) };
        let width = Self::access_width(op).map(|w| w.0).filter(|_| op != Op::StindRef);
        let Some(width) = width.filter(|_| *offset != 0 || self.has_image(base)) else { return self.store_indirect(r, value) };
        let n = match (&value, op) {
            (Value::F(f), Op::StindR4) => (*f as f32).to_bits() as u64,
            (Value::F(f), _) => f.to_bits(),
            (v, _) => v.as_i64().unwrap_or(0) as u64,
        };
        self.set_place_bytes(&r, &n.to_le_bytes()[..width])
    }

    pub(super) fn store_indirect(&mut self, r: ByRef, value: Value) -> ExecResult<()> {
        match r {
            ByRef::Local { frame, index } => {
                if let Some(f) = self.frames.iter_mut().rev().find(|f| f.id == frame) {
                    if (index as usize) < f.locals.len() {
                        f.locals[index as usize] = value;
                    }
                }
            }
            ByRef::Arg { frame, index } => {
                if let Some(f) = self.frames.iter_mut().rev().find(|f| f.id == frame) {
                    if (index as usize) < f.args.len() {
                        f.args[index as usize] = value;
                    }
                }
            }
            ByRef::Field { object, slot } => {
                let stored = self.heap.with_mut::<ClrObject, _>(object, |o| {
                    let at = slot as usize;
                    if at < o.fields.len() {
                        o.fields[at] = value;
                        true
                    } else {
                        false
                    }
                });
                if stored != Some(true) {
                    return Err(ExecutionError::null_reference());
                }
            }
            ByRef::Static { slot, .. } => {
                self.loader.set_static(FieldId(slot), value);
            }
            ByRef::Boxed { object } => {
                if self.heap.with_mut::<ClrBox, _>(object, |b| b.value = value).is_none() {
                    return Err(ExecutionError::null_reference());
                }
            }
            ByRef::StructField { base, slot } => {
                // In place where the struct can be reached.
                let mut value = Some(value);
                let r = ByRef::StructField { base, slot };
                if !self.overlaps_seen.get() {
                    self.slot_mut(&r, &mut |f| *f = value.take().unwrap_or(Value::Null));
                }
                let (Some(value), ByRef::StructField { base, .. }) = (value, r) else { return Ok(()) };
                // Value types are copied, not aliased: read the container,
                // write the field, write the container back through the same
                // pointer. The base always resolves to the live slot, so the
                // update lands where the struct actually lives.
                let mut container = self.load_indirect((*base).clone())?;
                match &mut container {
                    Value::Struct(s) => {
                        let s = crate::value::StructRef::make_mut(s);
                        if let Some(f) = s.fields.get_mut(slot as usize) {
                            *f = value;
                            if self.overlaps_seen.get() {
                                self.spread(s.type_id, &mut s.fields, slot as usize);
                            }
                        }
                    }
                    other => {
                        return Err(
                            self.type_error("store through a struct field pointer", &other.clone())
                        )
                    }
                }
                return self.store_indirect(*base, container);
            }
            ByRef::Bytes { base, offset: 0 } => return self.store_indirect(*base, value),
            ByRef::Bytes { .. } => return Err(untyped()),
            ByRef::ArrayElement { array, index } => {
                let ok = self
                    .heap.with_mut::<ClrArray, _>(array, |a| a.storage.set(index as usize, &value))
                    .unwrap_or(false);
                if !ok {
                    return Err(ExecutionError::index_out_of_range(index as i64, 0));
                }
            }
        }
        Ok(())
    }

    fn narrow_for_ldind(&self, op: Op, v: Value) -> Value {
        let Some(i) = v.as_i32() else { return v };
        match op {
            Op::LdindI1 => Value::I32(i as i8 as i32),
            Op::LdindU1 => Value::I32(i as u8 as i32),
            Op::LdindI2 => Value::I32(i as i16 as i32),
            Op::LdindU2 => Value::I32(i as u16 as i32),
            _ => v,
        }
    }

    /// `stind.i1` writes a `byte` as well as an `sbyte`, and does not say
    /// which. A value either can hold is kept as it came: a compiler has
    /// converted it to the variable's type already, and `ldloc` of an
    /// `out char` holding U+FFFF must not read -1.
    fn narrow_for_stind(&self, op: Op, v: Value) -> Value {
        let Some(i) = v.as_i32() else { return v };
        match op {
            Op::StindI1 if !(-0x80..=0xFF).contains(&i) => Value::I32(i as i8 as i32),
            Op::StindI2 if !(-0x8000..=0xFFFF).contains(&i) => Value::I32(i as i16 as i32),
            _ => v,
        }
    }

    // -- arrays --------------------------------------------------------------------

    fn load_element(&mut self, array: &Value, index: &Value) -> ExecResult<Value> {
        let h = array.as_handle().filter(|h| !h.is_null()).ok_or_else(
            ExecutionError::null_reference,
        )?;
        let i = index.as_i64().unwrap_or(-1);
        let len = self.heap.with::<ClrArray, _>(h, |a| a.len()).unwrap_or(0);
        if i < 0 || i as usize >= len {
            return Err(ExecutionError::index_out_of_range(i, len));
        }
        self.element(h, i as usize).1.ok_or_else(|| ExecutionError::index_out_of_range(i, len))
    }

    /// How many elements an array has, and the one at `n`.
    ///
    /// A struct array's slots start as a placeholder `I32(0)` and become
    /// struct values when first written (or taken by address); one never
    /// written is the struct's zero value -- `(h, e) = table[i]` on a fresh
    /// `(int, T)[]` (Roslyn's TextKeyedCache) read a field of the placeholder
    /// and threw NullReferenceException.
    pub fn element(&self, array: Handle, n: usize) -> (usize, Option<Value>) {
        let (count, v, element) = self
            .heap
            .with::<ClrArray, _>(array, |a| (a.len(), a.storage.get(n), a.element_type))
            .unwrap_or((0, None, TypeId::INVALID));
        if matches!(v, Some(Value::Null | Value::I32(0))) && element != TypeId::INVALID {
            let ty = self.loader.registry.ty(element);
            if ty.kind.is_value_like() && ty.primitive.is_none() {
                return (count, Some(self.zero_of(element)));
            }
        }
        (count, v)
    }

    fn store_element(&mut self, array: &Value, index: &Value, value: Value) -> ExecResult<()> {
        let h = array.as_handle().filter(|h| !h.is_null()).ok_or_else(
            ExecutionError::null_reference,
        )?;
        let i = index.as_i64().unwrap_or(-1);
        let len = self.heap.with::<ClrArray, _>(h, |a| a.len()).unwrap_or(0);
        if i < 0 || i as usize >= len {
            return Err(ExecutionError::index_out_of_range(i, len));
        }
        let value = self.in_an_integer(value);
        let homeless = matches!(value, Value::Ref(_));
        let stored = self.heap.with_mut::<ClrArray, _>(h, |a| {
            if homeless && a.storage.element_width().is_some() {
                return false;
            }
            a.storage.set(i as usize, &value);
            true
        });
        if stored == Some(false) { Err(no_number()) } else { Ok(()) }
    }

    // -- boxing --------------------------------------------------------------------

    /// `unbox.any` to a value type that is not a `Nullable<T>`.
    pub fn unbox_value(&mut self, boxed: Handle, target: TypeId) -> ExecResult<Value> {
        self.unbox(Value::Obj(boxed), target, true, None)
    }

    fn unbox(&mut self, v: Value, target: TypeId, any: bool, wrapped: Option<TypeId>) -> ExecResult<Value> {
        match v.as_handle() {
            Some(h) if h.is_null() => {
                // `unbox.any` of null is a cast when the target is a
                // reference type (III.4.33), so null passes through; to
                // `Nullable<T>` it is the empty nullable. Only a real value
                // type throws. Generic code meets this constantly: `x as T`
                // with `T : class` compiles to `isinst !!T; unbox.any !!T`,
                // so a failed test reached here as null and threw.
                if any {
                    let ty = self.loader.registry.ty(target);
                    if ty.is_named("System", "Nullable`1") {
                        return Ok(self.zero_of(target));
                    }
                    if !ty.kind.is_value_like() {
                        return Ok(Value::Null);
                    }
                }
                Err(ExecutionError::null_reference())
            }
            Some(h) => {
                // `unbox.any` to a reference type (object, an interface,
                // ValueType, Enum) is `castclass` (III.4.33): the box stays a
                // box. Generic code meets it as `x is TResult r` with
                // `TResult = object` -- unwrapping there handed back the raw
                // value, so a boxed `bool` came out as an `Int32` (Avalonia's
                // `BindingValue<T>.GetValueOrDefault<object>`).
                if any && !self.loader.registry.ty(target).kind.is_value_like() {
                    let actual = self.type_of(h).unwrap_or(TypeId::INVALID);
                    if self.is_instance(h, actual, target) {
                        return Ok(Value::Obj(h));
                    }
                    let from = self.type_name_of(h);
                    let to = self.loader.registry.ty(target).full_name();
                    return Err(ExecutionError::invalid_cast(&from, &to));
                }
                if let Some((inner, boxed_type)) =
                    self.heap.with::<ClrBox, _>(h, |b| (b.value.clone(), b.type_id))
                {
                    self.known(boxed_type);
                    if boxed_type == target
                        || self.loader.registry.is_assignable_to(boxed_type, target)
                    {
                        return Ok(inner);
                    }
                    // a boxed enum unboxes as its underlying type and a boxed
                    // integer as an enum over it (III.4.32: same storage)
                    let (bu, tu) = (self.enum_storage(boxed_type), self.enum_storage(target));
                    let (bp, tp) = (self.loader.registry.ty(boxed_type).primitive, self.loader.registry.ty(target).primitive);
                    if (bu.is_some() && (bu == tp || bu == tu)) || (tu.is_some() && tu == bp) {
                        return Ok(inner);
                    }
                    // `unbox.any Nullable<T>` of a boxed `T` wraps it
                    // (III.4.33): `(int?)obj` where `obj` holds an int.
                    if any {
                        let ty = self.loader.registry.ty(target);
                        // `(long?)(object)5` is an InvalidCastException. Only
                        // a `T` the frame alone knows (`(T?)o`) goes unchecked.
                        let argument_fits = match wrapped.or(ty.generic_args.first().copied()) {
                            Some(arg) => arg == boxed_type,
                            None => true,
                        };
                        if ty.is_named("System", "Nullable`1") && argument_fits {
                            if let Value::Struct(mut s) = self.zero_of(target) {
                                if s.fields.len() >= 2 {
                                    let m = crate::value::StructRef::make_mut(&mut s);
                                    m.fields[0] = Value::I32(1);
                                    m.fields[1] = inner;
                                    return Ok(Value::Struct(s));
                                }
                            }
                        }
                    }
                    let from = self.loader.registry.ty(boxed_type).full_name();
                    let to = self.loader.registry.ty(target).full_name();
                    return Err(ExecutionError::invalid_cast(&from, &to));
                }
                if any {
                    // `unbox.any` on a reference type is a cast.
                    let actual = self.type_of(h).unwrap_or(TypeId::INVALID);
                    if self.is_instance(h, actual, target) {
                        return Ok(Value::Obj(h));
                    }
                    // a boxed enum (an object holding value__) unboxes as
                    // the integer it is stored as (III.4.32)
                    let storage = self.enum_storage(actual);
                    if storage.is_some() && (storage == self.loader.registry.ty(target).primitive || storage == self.enum_storage(target)) {
                        if let Some(v) = self.heap.with::<crate::objects::ClrObject, _>(h, |o| o.fields.first().cloned()).flatten() {
                            return Ok(v);
                        }
                    }
                    let from = self.type_name_of(h);
                    let to = self.loader.registry.ty(target).full_name();
                    return Err(ExecutionError::invalid_cast(&from, &to));
                }
                Err(ExecutionError::invalid_cast("object", &self.loader.registry.ty(target).full_name()))
            }
            None => Ok(v),
        }
    }

    /// See [`Loader::enum_storage`].
    fn enum_storage(&self, t: TypeId) -> Option<Primitive> {
        self.loader.enum_storage(t)
    }

    /// The zero value of a type, for `initobj` and default locals.
    /// The default value of a type: zeroed fields for a struct, null for a
    /// reference. Public because `Activator.CreateInstance` needs it too.
    pub fn zero_of(&self, type_id: TypeId) -> Value {
        let ty = self.loader.registry.ty(type_id);
        match ty.primitive {
            Some(Primitive::Int64) | Some(Primitive::UInt64) => Value::I64(0),
            Some(Primitive::Single) | Some(Primitive::Double) => Value::F(0.0),
            Some(Primitive::IntPtr) | Some(Primitive::UIntPtr) => Value::NativeInt(0),
            Some(_) => Value::I32(0),
            None if ty.kind.is_value_like() => {
                let at = type_id.index();
                if let Some(z) = self.zero_cache.borrow().get(at) {
                    return z.clone();
                }
                let zero = self.compute_zero(type_id);
                self.zero_cache.borrow_mut().insert(at, zero.clone());
                zero
            }
            None => Value::Null,
        }
    }

    /// `zero_of` for a value type that is not a primitive, uncached.
    fn compute_zero(&self, type_id: TypeId) -> Value {
        // An enum is its number everywhere else, not a struct around `value__`.
        let ty = self.loader.registry.ty(type_id);
        if ty.kind == TypeKind::Enum {
            return match ty.underlying {
                Some(Primitive::Int64) | Some(Primitive::UInt64) => Value::I64(0),
                _ => Value::I32(0),
            };
        }
        // A `T?` without a value.
        if let ([of], true) = (&ty.generic_args[..], ty.name == "Nullable`1") {
            let fields = vec![Value::I32(0), self.zero_of(*of)];
            return Value::Struct(crate::value::StructRef::new(StructValue { type_id, fields }));
        }
        if ty.opaque().is_some() {
            return self.loader.zero_opaque(type_id);
        }
        let fields = self.instance_fields(type_id);
        if fields.is_empty() {
            Value::I32(0)
        } else {
            let tuple = ty.name.starts_with("ValueTuple`") && ty.generic_args.len() == fields.len();
            if tuple {
                let fields = ty.generic_args.iter().map(|t| self.zero_of(*t)).collect();
                return Value::Struct(crate::value::StructRef::new(StructValue { type_id, fields }));
            }
            // A struct field of a struct is itself a zeroed struct, not
            // a placeholder: `default(RoundedRect).Rect.X` reads through it.
            let mut fields: Vec<Value> = fields
                    .iter()
                    .map(|f| match self.loader.registry.field(*f).signature.unwrap_modifiers() {
                        TypeSig::ValueType(_) | TypeSig::GenericInst { .. } => self.loader.zero_of_field(*f, 1),
                        TypeSig::Var(n) if ty.generic_args.get(*n as usize).is_some_and(|t| *t != type_id) => {
                            self.zero_of(ty.generic_args[*n as usize])
                        }
                        sig => self.default_value_for(sig),
                    })
                    .collect();
            if let Some(n) = ty.inline_length {
                fields = vec![fields[0].clone(); n as usize];
            }
            Value::Struct(crate::value::StructRef::new(StructValue { type_id, fields }))
        }
    }

    /// Storage size of a type, for `sizeof`.
    pub(super) fn size_of(&self, type_id: TypeId) -> usize {
        let ty = self.loader.registry.ty(type_id);
        if let Some(p) = ty.primitive {
            return p.size();
        }
        if ty.kind.is_value_like() {
            if let Some(size) = self.image_size(type_id) {
                return size;
            }
            if let Some(size) = ty.explicit_size {
                return size as usize;
            }
            return self
                .instance_fields(type_id)
                .iter()
                .map(|f| {
                    let sig = &self.loader.registry.field(*f).signature;
                    match sig.unwrap_modifiers() {
                        TypeSig::I8 | TypeSig::U8 | TypeSig::R8 => 8,
                        TypeSig::I2 | TypeSig::U2 | TypeSig::Char => 2,
                        TypeSig::I1 | TypeSig::U1 | TypeSig::Boolean => 1,
                        _ => 4,
                    }
                })
                .sum::<usize>()
                .max(1);
        }
        core::mem::size_of::<usize>()
    }
}

impl Interpreter {
    /// The pointer `v` is, which may have been a number in memory.
    fn pointed(&self, v: &Value) -> Option<RawPtr> {
        match v {
            Value::Ptr(p) => Some(*p),
            Value::NativeInt(n) | Value::I64(n) => self.pointer_from(*n),
            _ => None,
        }
    }
}

/// The memory at `p`, as a place.
fn raw_place(p: RawPtr) -> ByRef {
    ByRef::Bytes { base: Box::new(ByRef::ArrayElement { array: p.buffer, index: 0 }), offset: p.offset as i32 }
}

/// Bytes in the middle of a variable, asked for without saying as what.
fn untyped() -> ExecutionError {
    ExecutionError::Unsupported("a pointer into the middle of a variable, used as a reference".into())
}

/// `array[n] = &local`: an array of pointers and memory hold numbers, and a
/// variable of a method has no address that a number could say.
fn no_number() -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::NotSupported,
        "The address of a local variable, a parameter or a field cannot be stored in memory or in an array of pointers: only what lies in a pinned array, in a stackalloc block or in native memory has an address there.",
    )
}

fn past_the_end(what: &str) -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::IndexOutOfRange,
        alloc::format!("a pointer {what} past the end of its buffer"),
    )
}

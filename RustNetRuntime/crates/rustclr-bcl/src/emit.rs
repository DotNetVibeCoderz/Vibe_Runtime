//! `System.Reflection.Emit`: the natives under `DynamicMethod`.
//!
//! `ILGenerator` (C#, in RustBCL.Core) writes IL bytes and numbers every
//! member it is handed: a `Type` becomes TypeRef row k, a method MethodDef
//! row k, a field Field row k, a string user-string row k -- where k - 1 is
//! the index into the token list it passes here. `EmitPal.Define` turns that
//! into a [`DynamicMethodSpec`]; the loader gives the method an assembly of
//! its own whose row maps say the same, and the interpreter then runs it like
//! any other method (and the JIT tier may compile it like any other).

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;
use rustclr_core::metadata::{body::HandlerKind, ExceptionClause, TableId, Token};
use rustclr_core::types::{FieldId, MethodId, TypeId};
use rustclr_core::{ClrArray, ClrObject, ClrString, DynamicFieldSpec, DynamicMemberSpec, DynamicMethodSpec, DynamicToken, DynamicTypeSpec, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

const PAL: &str = "System.Reflection.Emit.EmitPal::";

pub(crate) fn register(interp: &mut Interpreter) {
    interp.register_native(
        Box::leak(format!("{PAL}Define/15").into_boxed_str()),
        define,
    );
    interp.register_native(Box::leak(format!("{PAL}DefineType/25").into_boxed_str()), define_type);
    interp.register_native(Box::leak(format!("{PAL}Bind/4").into_boxed_str()), bind);
    // TypeBuilder derives from System.Type; its protected constructor does nothing.
    interp.register_native("System.Type::.ctor()", |_i, _a| Ok(None));
    interp.register_native("System.Reflection.TypeInfo::.ctor()", |_i, _a| Ok(None));
    // A C# subclass of a reflection type (DynamicMethod) chains to these.
    for ty in ["MemberInfo", "MethodBase", "MethodInfo", "ConstructorInfo", "FieldInfo"] {
        interp.register_native(Box::leak(format!("System.Reflection.{ty}::.ctor()").into_boxed_str()), |_, _| Ok(None));
    }
    // Abstract framework bases user code (Roslyn among others) derives from:
    // their constructors set nothing the runtime keeps.
    for ty in ["System.StringComparer"] {
        interp.register_native(Box::leak(format!("{ty}::.ctor()").into_boxed_str()), |_, _| Ok(None));
    }
}

/// Whether `h` is a `DynamicMethod` (or derives from one).
fn is_dynamic(i: &Interpreter, h: Handle) -> Option<TypeId> {
    let ty = i.heap.with::<ClrObject, _>(h, |o| o.type_id)?;
    let r = &i.loader.registry;
    r.base_chain(ty).into_iter().find(|t| {
        let t = r.ty(*t);
        t.name == "DynamicMethod" && t.namespace == "System.Reflection.Emit"
    })
}

pub(crate) fn is_dynamic_handle(i: &Interpreter, h: Handle) -> bool {
    !h.is_null() && is_dynamic(i, h).is_some()
}

/// The method id of a `DynamicMethod`, declaring it on first use: reflection
/// natives that read a `MethodInfo`'s id call this first.
pub(crate) fn dynamic_method_id(i: &mut Interpreter, h: Handle) -> Option<ExecResult<u32>> {
    ask(i, h, "__Id")
}

/// The same, for who is about to run it: it is given its body.
pub(crate) fn finished_method_id(i: &mut Interpreter, h: Handle) -> Option<ExecResult<u32>> {
    ask(i, h, "__Ready")
}

fn ask(i: &mut Interpreter, h: Handle, what: &str) -> Option<ExecResult<u32>> {
    let ty = is_dynamic(i, h)?;
    let finish = i.loader.registry.ty(ty).methods.iter().copied().find(|m| i.loader.registry.method(*m).name == what)?;
    Some(i.invoke(finish, vec![Value::Obj(h)]).map(|v| v.and_then(|v| v.as_i32()).unwrap_or(-1) as u32))
}

fn types(i: &mut Interpreter, h: Handle) -> ExecResult<Vec<TypeId>> {
    if h.is_null() {
        return Ok(Vec::new());
    }
    let values = array_values(i, h);
    let mut out = Vec::with_capacity(values.len());
    for v in values {
        let t = v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h));
        out.push(t.ok_or_else(|| ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, "a parameter or local type is not a System.Type"))?);
    }
    Ok(out)
}

fn type_or(i: &mut Interpreter, v: Value, or: TypeId) -> TypeId {
    v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h)).unwrap_or(or)
}

fn token_of(i: &mut Interpreter, me: Handle, v: &Value) -> ExecResult<DynamicToken> {
    let bad = || ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, "ILGenerator: this token is not a Type, method, field or string");
    let h = v.as_handle().filter(|h| !h.is_null()).ok_or_else(bad)?;
    if h == me {
        return Ok(DynamicToken::Itself);
    }
    if let Some(s) = i.heap.with::<ClrString, _>(h, |s| s.to_rust_string()) {
        return Ok(DynamicToken::String(s));
    }
    if let Some(t) = i.type_from_object(h) {
        return Ok(DynamicToken::Type(t));
    }
    if is_dynamic(i, h).is_some() {
        let id = dynamic_method_id(i, h).ok_or_else(bad)??;
        return Ok(DynamicToken::Method(MethodId(id)));
    }
    // a member of the TypeBuilder being created: EmitOwn { Kind, Index }
    if let Some((cls, f0, f1)) = i.heap.with::<ClrObject, _>(h, |o| (o.type_id, o.fields.first().and_then(|f| f.as_i32()), o.fields.get(1).and_then(|f| f.as_i32()))) {
        let t = i.loader.registry.ty(cls);
        if t.namespace == "System.Reflection.Emit" && t.name == "EmitOwn" {
            let (kind, index) = (f0.unwrap_or(0), f1.unwrap_or(0).max(0) as u32);
            return Ok(match kind {
                0 => DynamicToken::OwnType,
                1 => DynamicToken::OwnField(index),
                _ => DynamicToken::OwnMethod(index),
            });
        }
        // a builder of a type created earlier: its first field is the member id
        if t.namespace == "System.Reflection.Emit" {
            match t.name.as_str() {
                "MethodBuilder" | "ConstructorBuilder" => return Ok(DynamicToken::Method(MethodId(f0.ok_or_else(bad)? as u32))),
                "FieldBuilder" => return Ok(DynamicToken::Field(FieldId(f0.ok_or_else(bad)? as u32))),
                _ => {}
            }
        }
    }
    let (ty, id) = i
        .heap
        .with::<ClrObject, _>(h, |o| (o.type_id, o.fields.first().and_then(|f| f.as_i32())))
        .ok_or_else(bad)?;
    let name = i.loader.registry.ty(ty).name.clone();
    let id = id.ok_or_else(bad)? as u32;
    match name.as_str() {
        "MethodInfo" | "ConstructorInfo" | "MethodBase" => Ok(match crate::reflection::seen_on(i, h, MethodId(id)) {
            Some(of) => DynamicToken::MethodOf(MethodId(id), of),
            None => DynamicToken::Method(MethodId(id)),
        }),
        "FieldInfo" => Ok(DynamicToken::Field(FieldId(id))),
        other => Err(ExecutionError::exception(
            rustclr_core::ClrExceptionKind::Argument,
            format!("ILGenerator: a {other} cannot be a token (Type, MethodInfo, ConstructorInfo, FieldInfo or string)"),
        )),
    }
}

fn define(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let me = arg_handle(i, a, 0)?;
    let name = arg_string_or_empty(i, a, 1)?;
    let void = i.loader.core().void;
    let ret = { let v = arg(i, a, 2)?; type_or(i, v, void) };
    let params = { let h = arg_handle(i, a, 3)?; types(i, h)? };
    let mut il = arg_bytes(i, a, 4)?;
    il.truncate(arg_i32(i, a, 5)?.max(0) as usize);
    let locals = { let h = arg_handle(i, a, 6)?; types(i, h)? };
    let max_stack = arg_i32(i, a, 7)?.clamp(8, 0xFFFF) as u16;
    let init_locals = arg_bool(i, a, 8)?;
    let token_values = { let h = arg_handle(i, a, 9)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let token_count = (arg_i32(i, a, 10)?.max(0) as usize).min(token_values.len());
    let mut tokens = Vec::with_capacity(token_count);
    for v in &token_values[..token_count] {
        tokens.push(token_of(i, me, v)?);
    }
    patch_callvirt(i, &mut il, &mut tokens);
    let clause_ints: Vec<i32> = { let h = arg_handle(i, a, 11)?; int_array(i, h) };
    let clauses = clauses_of(&clause_ints, arg_i32(i, a, 12)?.max(0) as usize);
    let owner = { let v = arg(i, a, 13)?; v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h)) };
    let declared = { let id = arg_i32(i, a, 14)?; (id >= 0).then_some(MethodId(id as u32)) };
    let spec = DynamicMethodSpec { name, return_type: ret, params, il, max_stack, locals, init_locals, clauses, tokens, owner, declared };
    let id = i.loader.define_dynamic_method(spec);
    // The DynamicMethod is a MethodInfo: its first field is the method id
    // every reflection native reads.
    i.heap.with_mut::<ClrObject, _>(me, |o| {
        if let Some(f) = o.fields.get_mut(0) {
            *f = Value::I32(id.0 as i32);
        }
    });
    Ok(Some(Value::I32(id.0 as i32)))
}

/// `callvirt` on a framework stub reflection made static: use the instance
/// form, under a token of its own (a `call` elsewhere may keep the other).
fn patch_callvirt(i: &mut Interpreter, il: &mut [u8], tokens: &mut Vec<DynamicToken>) {
    use rustclr_core::opcode::Op;
    if let Ok(instructions) = rustclr_core::opcode::decode_all(il) {
        for ins in instructions {
            if !matches!(ins.op, Op::Call | Op::Callvirt | Op::Newobj | Op::Ldftn | Op::Ldvirtftn | Op::Ldtoken) {
                continue;
            }
            let at = ins.offset as usize + ins.length as usize - 4;
            let raw = u32::from_le_bytes([il[at], il[at + 1], il[at + 2], il[at + 3]]);
            let row = (raw & 0x00FF_FFFF) as usize;
            let (m, of) = match tokens.get(row.wrapping_sub(1)) {
                Some(DynamicToken::Method(m)) => (*m, None),
                Some(DynamicToken::MethodOf(m, of)) => {
                    // A construction's member is a MemberRef, as it is in an
                    // assembly's tables.
                    il[at + 3] = 0x0A;
                    (*m, Some(*of))
                }
                _ => continue,
            };
            if ins.op != Op::Callvirt {
                continue;
            }
            let info = i.loader.registry.method(m);
            if info.signature.has_this || !matches!(info.kind, rustclr_core::types::MethodKind::InternalCall) {
                continue;
            }
            let (ty, name, mut sig, q) = (info.declaring_type, info.name.clone(), info.signature.clone(), info.qualified_name.clone());
            sig.has_this = true;
            sig.calling_convention |= 0x20;
            let inst = i.loader.intern_internal_call(ty, &name, sig, q, rustclr_core::AssemblyId(0));
            tokens.push(match of {
                Some(of) => DynamicToken::MethodOf(inst, of),
                None => DynamicToken::Method(inst),
            });
            let table = if of.is_some() { 0x0A00_0000 } else { 0x0600_0000 };
            let new = table | tokens.len() as u32;
            il[at..at + 4].copy_from_slice(&new.to_le_bytes());
        }
    }
}

fn int_array(i: &Interpreter, h: Handle) -> Vec<i32> {
    if h.is_null() {
        return Vec::new();
    }
    i.heap.with::<ClrArray, _>(h, |arr| (0..arr.len()).map(|k| arr.storage.get(k).and_then(|v| v.as_i32()).unwrap_or(0)).collect()).unwrap_or_default()
}

fn clauses_of(ints: &[i32], count: usize) -> Vec<ExceptionClause> {
    let mut clauses = Vec::new();
    for c in ints.chunks_exact(6).take(count) {
        let kind = match c[0] {
            0 => HandlerKind::Catch(Token::new(TableId::TypeRef, c[5] as u32)),
            1 => HandlerKind::Filter(c[5] as u32),
            2 => HandlerKind::Finally,
            _ => HandlerKind::Fault,
        };
        clauses.push(ExceptionClause { kind, try_offset: c[1] as u32, try_length: c[2] as u32, handler_offset: c[3] as u32, handler_length: c[4] as u32 });
    }
    clauses
}

/// A `Type` argument, where `EmitSelf` (the marker the builders pass for the
/// type being defined) is `None`.
fn own_type(i: &mut Interpreter, v: &Value) -> ExecResult<Option<TypeId>> {
    let t = v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h));
    let t = t.ok_or_else(|| ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, "TypeBuilder: a type is not a System.Type (a TypeBuilder must be created before another type uses it)"))?;
    let ty = i.loader.registry.ty(t);
    Ok(if ty.namespace == "System.Reflection.Emit" && ty.name == "EmitSelf" { None } else { Some(t) })
}

fn own_types(i: &mut Interpreter, h: Handle) -> ExecResult<Vec<Option<TypeId>>> {
    if h.is_null() {
        return Ok(Vec::new());
    }
    let values = array_values(i, h);
    values.iter().map(|v| own_type(i, v)).collect()
}

fn handle_at(values: &[Value], k: usize) -> Handle {
    values.get(k).and_then(|v| v.as_handle()).unwrap_or(Handle::NULL)
}

/// `EmitPal.DefineType`: a whole TypeBuilder type, defined in one step.
fn define_type(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let me = arg_handle(i, a, 0)?;
    let name = arg_string_or_empty(i, a, 1)?;
    let namespace = arg_string_or_empty(i, a, 2)?;
    let parent = { let v = arg(i, a, 3)?; v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h)) };
    let interfaces = { let h = arg_handle(i, a, 4)?; types(i, h)? };
    let flags = arg_i32(i, a, 5)?;
    // fields
    let field_names = { let h = arg_handle(i, a, 6)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let field_types = { let h = arg_handle(i, a, 7)?; own_types(i, h)? };
    let field_flags = { let h = arg_handle(i, a, 8)?; int_array(i, h) };
    let mut fields = Vec::new();
    for (k, n) in field_names.iter().enumerate() {
        let name = n.as_handle().and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.to_rust_string())).unwrap_or_default();
        fields.push(DynamicFieldSpec { name, ty: field_types.get(k).copied().flatten(), flags: field_flags.get(k).copied().unwrap_or(0) as u16 });
    }
    // tokens (shared by every method)
    let token_values = { let h = arg_handle(i, a, 20)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let token_count = (arg_i32(i, a, 21)?.max(0) as usize).min(token_values.len());
    let mut tokens = Vec::with_capacity(token_count);
    for v in &token_values[..token_count] {
        tokens.push(token_of(i, me, v)?);
    }
    // methods (parallel arrays)
    let m_names = { let h = arg_handle(i, a, 9)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let m_flags = { let h = arg_handle(i, a, 10)?; int_array(i, h) };
    let m_ret = { let h = arg_handle(i, a, 11)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let m_params = { let h = arg_handle(i, a, 12)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let m_il = { let h = arg_handle(i, a, 13)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let m_il_len = { let h = arg_handle(i, a, 14)?; int_array(i, h) };
    let m_locals = { let h = arg_handle(i, a, 15)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let m_stack = { let h = arg_handle(i, a, 16)?; int_array(i, h) };
    let m_init = { let h = arg_handle(i, a, 17)?; int_array(i, h) };
    let m_clauses = { let h = arg_handle(i, a, 18)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let m_clause_count = { let h = arg_handle(i, a, 19)?; int_array(i, h) };
    let void = i.loader.core().void;
    let mut methods = Vec::new();
    for (k, n) in m_names.iter().enumerate() {
        let name = n.as_handle().and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.to_rust_string())).unwrap_or_default();
        let return_type = match m_ret.get(k).and_then(|v| v.as_handle()).filter(|h| !h.is_null()) {
            Some(h) => own_type(i, &Value::Obj(h))?,
            None => Some(void),
        };
        let params = own_types(i, handle_at(&m_params, k))?;
        let mut il = { let h = handle_at(&m_il, k); if h.is_null() { Vec::new() } else { i.heap.with::<ClrArray, _>(h, |arr| (0..arr.len()).map(|x| arr.storage.get(x).and_then(|v| v.as_i32()).unwrap_or(0) as u8).collect::<Vec<u8>>()).unwrap_or_default() } };
        il.truncate(m_il_len.get(k).copied().unwrap_or(0).max(0) as usize);
        patch_callvirt(i, &mut il, &mut tokens);
        let locals = own_types(i, handle_at(&m_locals, k))?;
        let clause_ints = int_array(i, handle_at(&m_clauses, k));
        let clauses = clauses_of(&clause_ints, m_clause_count.get(k).copied().unwrap_or(0).max(0) as usize);
        methods.push(DynamicMemberSpec {
            name,
            flags: m_flags.get(k).copied().unwrap_or(0) as u16,
            return_type,
            params,
            il,
            max_stack: m_stack.get(k).copied().unwrap_or(8).clamp(8, 0xFFFF) as u16,
            locals,
            init_locals: m_init.get(k).copied().unwrap_or(1) != 0,
            clauses,
        });
    }
    // properties
    let p_names = { let h = arg_handle(i, a, 22)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
    let p_get = { let h = arg_handle(i, a, 23)?; int_array(i, h) };
    let p_set = { let h = arg_handle(i, a, 24)?; int_array(i, h) };
    let mut properties = Vec::new();
    for (k, n) in p_names.iter().enumerate() {
        let name = n.as_handle().and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.to_rust_string())).unwrap_or_default();
        let g = p_get.get(k).copied().unwrap_or(-1);
        let st = p_set.get(k).copied().unwrap_or(-1);
        properties.push((name, (g >= 0).then_some(g as u32), (st >= 0).then_some(st as u32)));
    }
    // TypeAttributes: Interface 0x20, Abstract 0x80, Sealed 0x100
    let spec = DynamicTypeSpec {
        name,
        namespace,
        parent,
        interfaces,
        is_interface: flags & 0x20 != 0,
        is_abstract: flags & 0x80 != 0,
        is_sealed: flags & 0x100 != 0,
        fields,
        methods,
        properties,
        tokens,
    };
    let t = i.loader.define_dynamic_type(spec);
    let obj = i.type_object(t);
    Ok(Some(Value::Obj(obj)))
}

/// `EmitPal.Bind(builder, type, kind, index)`: after CreateType, makes a
/// FieldBuilder (kind 1) / MethodBuilder or ConstructorBuilder (kind 2) the
/// reflection handle of what it defined -- field 0 the member id, field 1 the
/// declaring type -- so Invoke, GetValue and CreateDelegate work on it.
fn bind(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let builder = arg_handle(i, a, 0)?;
    let t = { let v = arg(i, a, 1)?; v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h)) };
    let Some(t) = t else { return Ok(Some(Value::I32(-1))) };
    let kind = arg_i32(i, a, 2)?;
    let index = arg_i32(i, a, 3)?.max(0) as u32;
    let r = &i.loader.registry;
    let id = if kind == 1 {
        let ty = r.ty(t);
        ty.instance_fields.iter().chain(&ty.static_fields).copied().find(|f| {
            let f = r.field(*f);
            f.declaring_type == t && f.token.row() == index + 1
        }).map(|f| f.index() as i32)
    } else {
        r.ty(t).methods.get(index as usize).map(|m| m.index() as i32)
    };
    let Some(id) = id else { return Ok(Some(Value::I32(-1))) };
    i.heap.with_mut::<ClrObject, _>(builder, |o| {
        if let Some(f) = o.fields.get_mut(0) {
            *f = Value::I32(id);
        }
        if let Some(f) = o.fields.get_mut(1) {
            *f = Value::I32(t.index() as i32);
        }
    });
    Ok(Some(Value::I32(id)))
}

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
use rustclr_core::{ClrArray, ClrObject, ClrString, DynamicMethodSpec, DynamicToken, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

const PAL: &str = "System.Reflection.Emit.EmitPal::";

pub(crate) fn register(interp: &mut Interpreter) {
    interp.register_native(
        Box::leak(format!("{PAL}Define/14").into_boxed_str()),
        define,
    );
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

/// The method id of a `DynamicMethod`, defining it on first use: reflection
/// natives that read a `MethodInfo`'s id call this first.
pub(crate) fn dynamic_method_id(i: &mut Interpreter, h: Handle) -> Option<ExecResult<u32>> {
    let ty = is_dynamic(i, h)?;
    let finish = i.loader.registry.ty(ty).methods.iter().copied().find(|m| i.loader.registry.method(*m).name == "__Id")?;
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
    let (ty, id) = i
        .heap
        .with::<ClrObject, _>(h, |o| (o.type_id, o.fields.first().and_then(|f| f.as_i32())))
        .ok_or_else(bad)?;
    let name = i.loader.registry.ty(ty).name.clone();
    let id = id.ok_or_else(bad)? as u32;
    match name.as_str() {
        "MethodInfo" | "ConstructorInfo" | "MethodBase" => Ok(DynamicToken::Method(MethodId(id))),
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
    // `callvirt` on a framework stub reflection made static: use the instance
    // form, under a token of its own (a `call` elsewhere may keep the other).
    if let Ok(instructions) = rustclr_core::opcode::decode_all(&il) {
        for ins in instructions {
            if ins.op != rustclr_core::opcode::Op::Callvirt {
                continue;
            }
            let at = ins.offset as usize + ins.length as usize - 4;
            let raw = u32::from_le_bytes([il[at], il[at + 1], il[at + 2], il[at + 3]]);
            let row = (raw & 0x00FF_FFFF) as usize;
            let Some(DynamicToken::Method(m)) = tokens.get(row.wrapping_sub(1)).cloned() else { continue };
            let info = i.loader.registry.method(m);
            if info.signature.has_this || !matches!(info.kind, rustclr_core::types::MethodKind::InternalCall) {
                continue;
            }
            let (ty, name, mut sig, q) = (info.declaring_type, info.name.clone(), info.signature.clone(), info.qualified_name.clone());
            sig.has_this = true;
            sig.calling_convention |= 0x20;
            let inst = i.loader.intern_internal_call(ty, &name, sig, q);
            tokens.push(DynamicToken::Method(inst));
            let new = 0x0600_0000 | tokens.len() as u32;
            il[at..at + 4].copy_from_slice(&new.to_le_bytes());
        }
    }
    let clause_ints: Vec<i32> = {
        let h = arg_handle(i, a, 11)?;
        if h.is_null() { Vec::new() } else { i.heap.with::<ClrArray, _>(h, |arr| (0..arr.len()).map(|k| arr.storage.get(k).and_then(|v| v.as_i32()).unwrap_or(0)).collect()).unwrap_or_default() }
    };
    let clause_count = arg_i32(i, a, 12)?.max(0) as usize;
    let mut clauses = Vec::new();
    for c in clause_ints.chunks_exact(6).take(clause_count) {
        let kind = match c[0] {
            0 => HandlerKind::Catch(Token::new(TableId::TypeRef, c[5] as u32)),
            1 => HandlerKind::Filter(c[5] as u32),
            2 => HandlerKind::Finally,
            _ => HandlerKind::Fault,
        };
        clauses.push(ExceptionClause { kind, try_offset: c[1] as u32, try_length: c[2] as u32, handler_offset: c[3] as u32, handler_length: c[4] as u32 });
    }
    let owner = { let v = arg(i, a, 13)?; v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h)) };
    let spec = DynamicMethodSpec { name, return_type: ret, params, il, max_stack, locals, init_locals, clauses, tokens, owner };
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

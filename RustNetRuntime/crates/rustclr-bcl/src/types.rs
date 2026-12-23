//! The natives of `RustBCL.Types`: types .NET builds on vector instructions
//! and pointers, which are plain C# here over the few loops below.

use rustclr_core::objects::ArrayStorage;
use rustclr_core::{ClrArray, ExecutionError, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;
use crate::collections::field;
use crate::spans::Source;
use crate::support::*;

/// The first (or last) place whose element is in the set `bits`, or is not.
/// What the set is too short for is not in it.
fn find<T: Copy + Into<u32>>(all: &[T], bits: &[u8], outside: bool, last: bool) -> i32 {
    let hit = |v: &T| {
        let n = (*v).into() as usize;
        (bits.get(n >> 3).is_some_and(|b| b >> (n & 7) & 1 == 1)) != outside
    };
    let at = if last { all.iter().rposition(hit) } else { all.iter().position(hit) };
    at.map_or(-1, |n| n as i32)
}

pub(crate) fn register(interp: &mut Interpreter) {
    interp.register_native("RustBCL.Further.Known::Find/4", |i, a| {
        let (source, start, length) = crate::spans::window_of(i, a, 0)?;
        let set = arg_handle(i, a, 1)?;
        let (outside, last) = (arg_i32(i, a, 2)? != 0, arg_i32(i, a, 3)? != 0);
        let bits = i.heap.with::<ClrArray, _>(set, |x| match &x.storage {
            ArrayStorage::U8(b) => b.clone(),
            _ => Vec::new(),
        });
        let bits = bits.ok_or_else(ExecutionError::null_reference)?;
        let (from, to) = (start as usize, (start + length) as usize);
        let found = match source {
            Source::Text(units) => Some(find(&units[from..to], &bits, outside, last)),
            Source::Array(array) => i
                .heap
                .with::<ClrArray, _>(array, |x| match &x.storage {
                    ArrayStorage::U8(v) => Some(find(&v[from..to], &bits, outside, last)),
                    ArrayStorage::Char(v) | ArrayStorage::U16(v) => Some(find(&v[from..to], &bits, outside, last)),
                    _ => None,
                })
                .flatten(),
            Source::Raw { buffer, width, .. } => crate::spans::raw_bytes(i, buffer, start, length * width).map(|bytes| {
                if width == 1 {
                    return find(&bytes, &bits, outside, last);
                }
                let units: Vec<u16> = bytes.chunks_exact(2).map(|b| u16::from_le_bytes([b[0], b[1]])).collect();
                find(&units, &bits, outside, last)
            }),
            place @ Source::Place { .. } => {
                let units: Vec<u16> = crate::spans::contents(i, place, start, length)?.iter().map(|v| v.as_i32().unwrap_or(0) as u16).collect();
                Some(find(&units, &bits, outside, last))
            }
        };
        // An empty span is over nothing at all.
        Ok(Some(Value::I32(found.unwrap_or(-1))))
    });
    interp.register_native("RustBCL.Further.Known::Run/2", |i, a| {
        let body = arg(i, a, 0)?;
        let parts = arg_i32(i, a, 1)?;
        crate::tasks::run_parts(i, &body, parts)?;
        Ok(None)
    });
    interp.register_native("RustBCL.Further.Known::Steps/1", |i, a| {
        let exception = arg_handle(i, a, 0)?;
        let steps = if exception.is_null() {
            i.steps().into_iter().map(|(m, at)| (Some(m), at)).collect()
        } else {
            i.exception_steps(exception)
        };
        let object = i.loader.core().object;
        let all = i.alloc_array(object, steps.len() * 4);
        i.with_roots(&[Value::Obj(all)], |i| {
            for (n, (method, at)) in steps.into_iter().enumerate() {
                let Some(method) = method else { continue };
                let info = i.loader.registry.method(method);
                let (kind, declaring) = (if info.name.starts_with('.') { "ConstructorInfo" } else { "MethodInfo" }, info.declaring_type);
                let line = i.loader.source_line(method, at);
                let int = i.loader.primitive_type(rustclr_core::Primitive::Int32);
                let put = |i: &mut Interpreter, k: usize, v: Value| {
                    i.heap.with_mut::<ClrArray, _>(all, |x| x.storage.set(n * 4 + k, &v));
                };
                let member = crate::reflection::new_member(i, kind, method.0, declaring);
                put(i, 0, member);
                let offset = i.box_value(int, Value::I32(at as i32));
                put(i, 1, Value::Obj(offset));
                let (file, line) = line.map_or((None, 0), |(f, l)| (Some(f), l));
                if let Some(file) = file {
                    let file = string_value(i, &file);
                    put(i, 2, file);
                }
                let line = i.box_value(int, Value::I32(line as i32));
                put(i, 3, Value::Obj(line));
            }
        });
        Ok(Some(Value::Obj(all)))
    });
    interp.register_native("RustBCL.Further.Known::Debugged/1", |i, a| {
        let stop = arg_i32(i, a, 0)? != 0;
        Ok(Some(Value::I32(i.debugged(stop) as i32)))
    });
    // What an exception keeps beside its message: see `System_Exception`.
    interp.register_native("RustBCL.Further.Known::More/2", |i, a| {
        let exception = arg_handle(i, a, 0)?;
        let set = arg_handle(i, a, 1)?;
        if exception.is_null() {
            return Err(ExecutionError::null_reference());
        }
        let kept = i.exception_more(exception, (!set.is_null()).then_some(set));
        Ok(Some(if kept.is_null() { Value::Null } else { Value::Obj(kept) }))
    });
    interp.register_native("RustBCL.Further.Known::Code/1", crate::compat::exception_code);
    interp.register_native("RustBCL.Further.Known::Made/3", crate::extras::exception_with_inner);
    interp.register_native("RustBCL.Further.Known::Cultured/2", |i, a| match i.native("System.Globalization.CultureInfo::.ctor(string)") {
        Some(f) => f(i, a),
        None => Ok(None),
    });
    interp.register_native("System.Reflection.Module::get_Assembly()", |i, a| {
        let id = module_of(i, a)?;
        Ok(Some(crate::reflection::new_assembly(i, "Assembly", id)))
    });
    interp.register_native("System.Reflection.MemberInfo::get_MetadataToken()", |i, a| metadata_token(i, a).map(|t| Some(Value::I32(t))));
    interp.register_native("System.Reflection.MethodInfo::GetGenericMethodDefinition()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let id = rustclr_core::MethodId(field(i, h, 0).as_i32().unwrap_or(0) as u32);
        let info = i.loader.registry.method(id);
        if info.signature.generic_param_count == 0 {
            return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::InvalidOperation, "Operation is not valid due to the current state of the object."));
        }
        let (open, declaring) = (i.loader.definition_of(id), info.declaring_type);
        Ok(Some(crate::reflection::new_member(i, "MethodInfo", open.0, declaring)))
    });
}

fn module_of(i: &mut Interpreter, a: &[Value]) -> rustclr_core::ExecResult<rustclr_core::AssemblyId> {
    let h = arg_handle(i, a, 0)?;
    if h.is_null() {
        return Err(ExecutionError::null_reference());
    }
    Ok(rustclr_core::AssemblyId(field(i, h, 0).as_i32().unwrap_or(0) as u32))
}

/// `MemberInfo.MetadataToken`: the table and row a member stands in.
fn metadata_token(i: &mut Interpreter, a: &[Value]) -> rustclr_core::ExecResult<i32> {
    let h = arg_handle(i, a, 0)?;
    if h.is_null() {
        return Err(ExecutionError::null_reference());
    }
    if let Some(ty) = i.type_from_object(h) {
        return Ok(i.loader.registry.ty(ty).token.0 as i32);
    }
    let id = field(i, h, 0).as_i32().unwrap_or(0) as u32;
    let kind = i.type_of(h).map(|t| i.loader.registry.ty(t).name.to_string()).unwrap_or_default();
    Ok(match kind.as_str() {
        "FieldInfo" => i.loader.registry.field(rustclr_core::FieldId(id)).token.0,
        "PropertyInfo" => {
            // The row is not kept; the getter's says as much about which it is.
            let p = i.loader.registry.property(rustclr_core::PropertyId(id));
            let by = p.getter.or(p.setter).map_or(0, |m| i.loader.registry.method(m).token.0);
            0x1700_0000 | by & 0x00FF_FFFF
        }
        "MethodInfo" | "ConstructorInfo" | "MethodBase" => i.loader.registry.method(rustclr_core::MethodId(id)).token.0,
        _ => 0x0800_0000 | id & 0x00FF_FFFF,
    } as i32)
}

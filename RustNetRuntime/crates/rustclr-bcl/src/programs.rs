//! The natives behind `System.Diagnostics.Process` (`RustBCL.Machine`, in C#).
//!
//! Each forwards one [`ProgramOp`] to the host
//! ([`rustclr_core::Host::program`]) and answers its number. Calls that can
//! wait run inside [`Interpreter::blocking`].

use crate::support::*;
use rustclr_core::programs::{ProgramOp, ProgramStart, FOREVER};
use rustclr_core::{ArrayStorage, ClrArray, ExecResult, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;

const P: &str = "System.Diagnostics.ProcessPal::";

fn ret(v: i64) -> ExecResult<Option<Value>> {
    Ok(Some(Value::I64(v)))
}

fn timeout(ms: i32) -> u32 {
    if ms < 0 { FOREVER } else { ms as u32 }
}

/// A `string[]`; `None` for null.
fn texts(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Option<Vec<String>>> {
    let Some(h) = arg(i, a, at)?.as_handle().filter(|h| !h.is_null()) else { return Ok(None) };
    let items: Vec<Value> = i.heap.with::<ClrArray, _>(h, |a| (0..a.storage.len()).filter_map(|k| a.storage.get(k)).collect()).unwrap_or_default();
    Ok(Some(items.iter().map(|v| v.as_handle().and_then(|h| i.string_value(h)).unwrap_or_default()).collect()))
}

/// `Start(file, line, args, folder, environment, flags)`: `environment` is a
/// name and its value after each other.
fn start(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let line = match arg(i, a, 1)?.as_handle().filter(|h| !h.is_null()) {
        Some(h) => i.string_value(h),
        None => None,
    };
    let flags = arg_i32(i, a, 5)?;
    let on = |bit: i32| flags & bit != 0;
    let start = ProgramStart {
        file: arg_string(i, a, 0)?,
        line,
        args: texts(i, a, 2)?.unwrap_or_default(),
        folder: arg_string(i, a, 3)?,
        environment: texts(i, a, 4)?.map(|all| all.chunks_exact(2).map(|p| (p[0].clone(), p[1].clone())).collect()),
        input: on(1),
        output: on(2),
        error: on(4),
        open: on(8),
        no_window: on(16),
    };
    ret(i.blocking(|i| i.host.program(ProgramOp::Start(&start))))
}

/// `Read(h, error, buffer, offset, count, timeout)`.
fn read(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let h = arg_i64(i, a, 0)? as u64;
    let error = arg_bool(i, a, 1)?;
    let (offset, count) = (arg_i32(i, a, 3)?.max(0) as usize, arg_i32(i, a, 4)?.clamp(0, 1 << 16) as usize);
    let timeout_ms = timeout(arg_i32(i, a, 5)?);
    let mut room = vec![0u8; count];
    let n = i.blocking(|i| i.host.program(ProgramOp::Read { h, error, room: &mut room, timeout_ms }));
    if n > 0 {
        if let Some(to) = arg(i, a, 2)?.as_handle() {
            i.heap.with_mut::<ClrArray, _>(to, |a| {
                if let ArrayStorage::U8(v) = &mut a.storage {
                    v[offset..offset + n as usize].copy_from_slice(&room[..n as usize]);
                }
            });
        }
    }
    ret(n)
}

/// `Write(h, buffer, offset, count)`.
fn write(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let h = arg_i64(i, a, 0)? as u64;
    let bytes = arg_bytes(i, a, 1)?;
    let (offset, count) = (arg_i32(i, a, 2)?.max(0) as usize, arg_i32(i, a, 3)?.max(0) as usize);
    let data = bytes.get(offset..(offset + count).min(bytes.len())).unwrap_or(&[]);
    ret(i.blocking(|i| i.host.program(ProgramOp::Write { h, data })))
}

pub fn register(interp: &mut Interpreter) {
    let key = |m: &str| format!("{P}{m}");
    interp.register_native(key("Start(string,string,string[],string,string[],int)"), start);
    interp.register_native(key("Read(long,bool,byte[],int,int,int)"), read);
    interp.register_native(key("Write(long,byte[],int,int)"), write);
    interp.register_native(key("Id(long)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        ret(i.host.program(ProgramOp::Id { h }))
    });
    interp.register_native(key("CloseInput(long)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        ret(i.blocking(|i| i.host.program(ProgramOp::CloseInput { h })))
    });
    interp.register_native(key("Wait(long,int)"), |i, a| {
        let (h, timeout_ms) = (arg_i64(i, a, 0)? as u64, timeout(arg_i32(i, a, 1)?));
        ret(i.blocking(|i| i.host.program(ProgramOp::Wait { h, timeout_ms })))
    });
    interp.register_native(key("Kill(long,bool)"), |i, a| {
        let (h, tree) = (arg_i64(i, a, 0)? as u64, arg_bool(i, a, 1)?);
        ret(i.blocking(|i| i.host.program(ProgramOp::Kill { h, tree })))
    });
    interp.register_native(key("Release(long)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        ret(i.host.program(ProgramOp::Release { h }))
    });
}

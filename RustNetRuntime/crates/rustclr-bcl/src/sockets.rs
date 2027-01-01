//! The natives behind `System.Net.Sockets` (`RustBCL.Net`, in C#).
//!
//! The C# side (`managed/RustBCL.Net`) holds the framework's shapes —
//! `Socket`, `TcpClient`, `TcpListener`, `NetworkStream`, `UdpClient`,
//! `IPAddress`, `Dns` — and calls `System.Net.Sockets.SocketPal`, whose
//! methods are these. Each forwards one [`SocketOp`] to the host
//! ([`rustclr_core::Host::socket`]), so the same program uses `std::net` under
//! `rustnet run` and the operating system's own stack under an embedder.
//!
//! Every native answers a `long`: a result `>= 0`, `-1` timed out, otherwise
//! `-(SocketError)` (`-2` for `SocketError.SocketError`, whose value is -1).
//! Calls that can wait run inside [`Interpreter::ask_host`], so a collection
//! or the task pool is not held up by a thread waiting on the network.

use crate::support::*;
use rustclr_core::sockets::{SocketOp, SocketReply, FOREVER};
use rustclr_core::{ArrayStorage, ClrArray, ExecResult, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

const P: &str = "System.Net.Sockets.SocketPal::";

fn timeout(ms: i32) -> u32 {
    if ms < 0 { FOREVER } else { ms as u32 }
}

fn err(code: i32) -> i64 {
    if code == -1 || code == 0 { -2 } else { -(code.abs() as i64) }
}

/// `count` bytes of a `byte[]` from `offset`, without copying the rest.
fn slice(i: &Interpreter, h: Handle, offset: i32, count: i32) -> Vec<u8> {
    if h.is_null() || offset < 0 || count <= 0 {
        return Vec::new();
    }
    let (o, c) = (offset as usize, count as usize);
    i.heap
        .with::<ClrArray, _>(h, |a| match &a.storage {
            ArrayStorage::U8(v) => v.get(o..o.saturating_add(c).min(v.len())).map(|s| s.to_vec()).unwrap_or_default(),
            other => (o..(o + c).min(other.len())).map(|k| other.get(k).and_then(|v| v.as_i32()).unwrap_or(0) as u8).collect(),
        })
        .unwrap_or_default()
}

/// Writes `data` into a `byte[]` at `offset`; answers how many landed.
fn put(i: &mut Interpreter, h: Handle, offset: usize, data: &[u8]) -> usize {
    if h.is_null() {
        return 0;
    }
    i.heap
        .with_mut::<ClrArray, _>(h, |a| {
            let len = a.storage.len();
            if offset > len {
                return 0;
            }
            let n = data.len().min(len - offset);
            if let ArrayStorage::U8(v) = &mut a.storage {
                v[offset..offset + n].copy_from_slice(&data[..n]);
            } else {
                for k in 0..n {
                    a.storage.set(offset + k, &Value::I32(data[k] as i32));
                }
            }
            n
        })
        .unwrap_or(0)
}

/// The 19-byte endpoint layout: length, 16 address bytes, port big-endian.
fn put_endpoint(i: &mut Interpreter, h: Handle, addr: &[u8], port: u16) {
    let mut b = [0u8; 19];
    let n = addr.len().min(16);
    b[0] = n as u8;
    b[1..1 + n].copy_from_slice(&addr[..n]);
    b[17] = (port >> 8) as u8;
    b[18] = port as u8;
    put(i, h, 0, &b);
}

fn ret(v: i64) -> ExecResult<Option<Value>> {
    Ok(Some(Value::I64(v)))
}

/// A reply that is a handle, a count, a flag or done.
fn number(r: SocketReply) -> i64 {
    match r {
        SocketReply::Handle(h) => h as i64,
        SocketReply::Count(n) => n as i64,
        SocketReply::Bool(b) => b as i64,
        SocketReply::Done => 0,
        SocketReply::TimedOut => -1,
        SocketReply::Error(c) => err(c),
        _ => -2,
    }
}

pub fn register(interp: &mut Interpreter) {
    let key = |m: &str| format!("{P}{m}");

    interp.register_native(key("Resolve(string)"), |i, a| {
        let name = arg_string(i, a, 0)?;
        let reply = i.ask_host(|host| host.socket(SocketOp::Resolve(&name)));
        let mut packed = Vec::new();
        if let SocketReply::Addresses(list) = reply {
            for addr in list {
                packed.push(addr.len() as u8);
                packed.extend_from_slice(&addr);
            }
        }
        Ok(Some(Value::Obj(byte_array(i, &packed))))
    });
    interp.register_native(key("HostName()"), |i, _a| {
        let name = match i.host.socket(SocketOp::HostName) {
            SocketReply::Name(n) => n,
            _ => "localhost".into(),
        };
        Ok(Some(string_value(i, &name)))
    });
    interp.register_native(key("Connect(byte[],int,int)"), |i, a| {
        let addr = arg_bytes(i, a, 0)?;
        let port = arg_i32(i, a, 1)? as u16;
        let t = timeout(arg_i32(i, a, 2)?);
        ret(number(i.ask_host(|host| host.socket(SocketOp::Connect { addr: &addr, port, timeout_ms: t }))))
    });
    interp.register_native(key("Listen(byte[],int,int)"), |i, a| {
        let addr = arg_bytes(i, a, 0)?;
        let port = arg_i32(i, a, 1)? as u16;
        let backlog = arg_i32(i, a, 2)?.max(1) as u32;
        ret(number(i.host.socket(SocketOp::Listen { addr: &addr, port, backlog })))
    });
    interp.register_native(key("Accept(long,int)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let t = timeout(arg_i32(i, a, 1)?);
        ret(number(i.ask_host(|host| host.socket(SocketOp::Accept { h, timeout_ms: t }))))
    });
    interp.register_native(key("UdpBind(byte[],int)"), |i, a| {
        let addr = arg_bytes(i, a, 0)?;
        let port = arg_i32(i, a, 1)? as u16;
        ret(number(i.host.socket(SocketOp::UdpBind { addr: &addr, port })))
    });
    interp.register_native(key("Send(long,byte[],int,int)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let buf = arg_handle(i, a, 1)?;
        let (o, c) = (arg_i32(i, a, 2)?, arg_i32(i, a, 3)?);
        let data = slice(i, buf, o, c);
        ret(number(i.ask_host(|host| host.socket(SocketOp::Send { h, data: &data }))))
    });
    interp.register_native(key("Recv(long,byte[],int,int,int)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let buf = arg_handle(i, a, 1)?;
        let offset = arg_i32(i, a, 2)?.max(0) as usize;
        let max = arg_i32(i, a, 3)?.max(0) as usize;
        let t = timeout(arg_i32(i, a, 4)?);
        match i.ask_host(|host| host.socket(SocketOp::Recv { h, max, timeout_ms: t })) {
            SocketReply::Data(d) => {
                let n = put(i, buf, offset, &d);
                ret(n as i64)
            }
            other => ret(number(other)),
        }
    });
    interp.register_native(key("SendTo(long,byte[],int,byte[],int,int)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let addr = arg_bytes(i, a, 1)?;
        let port = arg_i32(i, a, 2)? as u16;
        let buf = arg_handle(i, a, 3)?;
        let (o, c) = (arg_i32(i, a, 4)?, arg_i32(i, a, 5)?);
        let data = slice(i, buf, o, c);
        ret(number(i.host.socket(SocketOp::SendTo { h, addr: &addr, port, data: &data })))
    });
    interp.register_native(key("RecvFrom(long,byte[],int,int,int,byte[])"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let buf = arg_handle(i, a, 1)?;
        let offset = arg_i32(i, a, 2)?.max(0) as usize;
        let max = arg_i32(i, a, 3)?.max(0) as usize;
        let t = timeout(arg_i32(i, a, 4)?);
        let from = arg_handle(i, a, 5)?;
        match i.ask_host(|host| host.socket(SocketOp::RecvFrom { h, max, timeout_ms: t })) {
            SocketReply::From(d, addr, port) => {
                let n = put(i, buf, offset, &d);
                put_endpoint(i, from, &addr, port);
                ret(n as i64)
            }
            other => ret(number(other)),
        }
    });
    interp.register_native(key("Available(long)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        ret(number(i.host.socket(SocketOp::Available { h })))
    });
    interp.register_native(key("Poll(long,bool,int)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let write = arg_bool(i, a, 1)?;
        let t = timeout(arg_i32(i, a, 2)?);
        ret(number(i.ask_host(|host| host.socket(SocketOp::Poll { h, write, timeout_ms: t }))))
    });
    interp.register_native(key("Activity(long,int)"), |i, a| {
        let seen = arg_i64(i, a, 0)? as u64;
        let t = timeout(arg_i32(i, a, 1)?);
        ret(number(i.ask_host(|host| host.socket(SocketOp::Activity { seen, timeout_ms: t }))))
    });
    interp.register_native(key("Shutdown(long,int)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let how = arg_i32(i, a, 1)?.clamp(0, 2) as u8;
        ret(number(i.host.socket(SocketOp::Shutdown { h, how })))
    });
    interp.register_native(key("Close(long)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        ret(number(i.host.socket(SocketOp::Close { h })))
    });
    interp.register_native(key("NoDelay(long,bool)"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let on = arg_bool(i, a, 1)?;
        ret(number(i.host.socket(SocketOp::NoDelay { h, on })))
    });
    interp.register_native(key("EndPoint(long,bool,byte[])"), |i, a| {
        let h = arg_i64(i, a, 0)? as u64;
        let remote = arg_bool(i, a, 1)?;
        let into = arg_handle(i, a, 2)?;
        let op = if remote { SocketOp::RemoteEndPoint { h } } else { SocketOp::LocalEndPoint { h } };
        match i.host.socket(op) {
            SocketReply::EndPoint(addr, port) => {
                put_endpoint(i, into, &addr, port);
                ret(0)
            }
            other => ret(number(other).min(-2)),
        }
    });
}

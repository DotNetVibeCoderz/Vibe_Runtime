//! The natives behind `System.Console`'s terminal half and
//! `PosixSignalRegistration`: they carry `RustBCL.Members`' questions to
//! [`Host::terminal`](rustclr_core::Host::terminal).

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;
use rustclr_core::terminal::{Input, TerminalOp, FOREVER, NONE};
use rustclr_core::{Interpreter, Value};

/// Negative is .NET's "wait as long as it takes".
fn timeout(millis: i32) -> u32 {
    if millis < 0 { FOREVER } else { millis as u32 }
}

pub(crate) fn register(interp: &mut Interpreter) {
    interp.register_native("RustBCL.Members.Terminal::Ask/2", |i, a| {
        let (what, value) = (arg_i32(i, a, 0)?, arg_i32(i, a, 1)?);
        let answer = i.host.terminal(match what {
            0 => TerminalOp::Streams,
            1 => TerminalOp::Size,
            2 => TerminalOp::Cursor,
            _ => TerminalOp::Input(match value {
                0 => Input::Lines,
                1 => Input::Keys,
                _ => Input::AllKeys,
            }),
        });
        Ok(Some(Value::I64(answer)))
    });
    interp.register_native("RustBCL.Members.Terminal::Take/2", |i, a| {
        let into = arg_handle(i, a, 0)?;
        let millis = timeout(arg_i32(i, a, 1)?);
        let mut bytes = [0u8; 256];
        let n = i.blocking(|i| i.host.terminal(TerminalOp::Read { into: &mut bytes, timeout_ms: millis }));
        if n > 0 {
            fill_byte_array(i, into, &bytes[..(n as usize).min(256)]);
        }
        Ok(Some(Value::I32(n as i32)))
    });
    interp.register_native("RustBCL.Members.Terminal::Line()", |i, _a| {
        let line = i.blocking(|i| i.host.read_line());
        Ok(Some(match line {
            Some(line) => string_value(i, &line),
            None => Value::Null,
        }))
    });
    interp.register_native("RustBCL.Members.Terminal::Put(string)", |i, a| {
        let text = arg_string_or_empty(i, a, 0)?;
        i.host.write_out(&text);
        Ok(None)
    });
    const SIGNALS: &str = "System.Runtime.InteropServices.PosixSignalRegistration";
    interp.register_native(format!("{SIGNALS}::Catch(bool)"), |i, a| {
        let on = arg_bool(i, a, 0)?;
        Ok(Some(Value::I32((i.host.terminal(TerminalOp::CatchSignals(on)) > 0) as i32)))
    });
    interp.register_native(format!("{SIGNALS}::Wait(int)"), |i, a| {
        let millis = timeout(arg_i32(i, a, 0)?);
        let came = i.blocking(|i| i.host.terminal(TerminalOp::Signal { timeout_ms: millis }));
        Ok(Some(Value::I32(if came == NONE { 0 } else { came as i32 })))
    });
}

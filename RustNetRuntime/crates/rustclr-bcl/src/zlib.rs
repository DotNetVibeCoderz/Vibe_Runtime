//! zlib by the names .NET's own library calls it: `System.Net.WebSockets`
//! compresses what a browser reads (`permessage-deflate`, RFC 7692) through
//! `ZLibNative`, whose stream lives as long as the socket and whose calls go
//! to `libSystem.IO.Compression.Native`.
//!
//! The streams of `System.IO.Compression` do not come here: they are C# of
//! ours, over whole buffers (`compression.rs`).

use crate::prelude::*;
use crate::support::*;
use alloc::collections::BTreeMap;
use miniz_oxide::deflate::core::{compress, create_comp_flags_from_zip_params, CompressorOxide, TDEFLFlush, TDEFLStatus};
use miniz_oxide::inflate::stream::{inflate, InflateState};
use miniz_oxide::{MZError, MZFlush, MZStatus};
use rustclr_core::value::StructRef;
use rustclr_core::{ByRef, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_thread::sync::{Mutex, MutexGuard};

// What zlib answers.
const OK: i32 = 0;
const STREAM_END: i32 = 1;
const STREAM_ERROR: i32 = -2;
const DATA_ERROR: i32 = -3;
const BUF_ERROR: i32 = -5;

// How much it is to write out.
const NO_FLUSH: i32 = 0;
const FINISH: i32 = 4;
const BLOCK: i32 = 5;

// The fields of a `ZStream`.
const NEXT_IN: usize = 0;
const NEXT_OUT: usize = 1;
const STATE: usize = 3;
const AVAIL_IN: usize = 4;
const AVAIL_OUT: usize = 5;

/// The far end of what a reference back may reach, for the library here.
const WIDEST: usize = 1 << 15;

struct Deflater {
    state: Box<CompressorOxide>,
    /// How far back the reader can look, and how much was written since the
    /// last point nothing after looks behind.
    window: usize,
    since: usize,
    /// What was compressed and not yet asked for; `given` bytes of it were.
    ready: Vec<u8>,
    given: usize,
    /// Nothing came in since the last flush.
    flushed: bool,
    /// The end of a block was asked for with nothing new: the empty block
    /// that is asked for next is one more, as zlib has it.
    another: bool,
    ended: bool,
}

impl Deflater {
    fn new(level: i32, window_bits: i32, strategy: i32) -> Option<Self> {
        let bits = window_bits.unsigned_abs();
        if !(8..=15).contains(&bits) || !(-1..=9).contains(&level) || !(0..=4).contains(&strategy) {
            return None;
        }
        let state = Box::new(CompressorOxide::new(create_comp_flags_from_zip_params(level, window_bits, strategy)));
        Some(Deflater { state, window: 1 << bits, since: 0, ready: Vec::new(), given: 0, flushed: false, another: false, ended: false })
    }

    fn feed(&mut self, mut input: &[u8], flush: TDEFLFlush) {
        loop {
            let at = self.ready.len();
            self.ready.resize(at + input.len() / 2 + 256, 0);
            let (status, took, gave) = compress(&mut self.state, input, &mut self.ready[at..], flush);
            let full = at + gave == self.ready.len();
            self.ready.truncate(at + gave);
            input = &input[took..];
            if status != TDEFLStatus::Okay || (input.is_empty() && !full) {
                return;
            }
        }
    }

    /// The compressor looks back 32 KiB whatever was agreed: a reader with a
    /// smaller window gets a new start each time its window is full.
    fn write(&mut self, mut input: &[u8]) {
        while self.window < WIDEST && self.since + input.len() > self.window {
            let (now, rest) = input.split_at(self.window - self.since);
            self.feed(now, TDEFLFlush::Full);
            self.since = 0;
            input = rest;
        }
        self.feed(input, TDEFLFlush::None);
        self.since += input.len();
    }

    /// Takes all of `input`; answers at most `room` bytes.
    fn run(&mut self, input: &[u8], room: usize, flush: i32) -> (Vec<u8>, i32) {
        if self.ended && !input.is_empty() {
            return (Vec::new(), STREAM_ERROR);
        }
        if !input.is_empty() {
            self.write(input);
            self.flushed = false;
        }
        match flush {
            NO_FLUSH => {}
            FINISH if self.ended => {}
            FINISH => {
                self.feed(&[], TDEFLFlush::Finish);
                self.ended = true;
            }
            _ if self.ended => {}
            BLOCK if self.flushed => self.another = self.ready.is_empty(),
            _ if self.flushed && !self.another => {}
            _ => {
                self.another = false;
                self.feed(&[], if self.window < WIDEST { TDEFLFlush::Full } else { TDEFLFlush::Sync });
                self.since = 0;
                self.flushed = true;
            }
        }
        // The end of a block is no more than its bits; the empty block that
        // ends on a whole byte follows when that is asked for.
        let held = if flush == BLOCK { 5 } else { 0 };
        let count = (self.ready.len() - self.given).saturating_sub(held).min(room);
        let out = self.ready[self.given..self.given + count].to_vec();
        self.given += count;
        if self.given == self.ready.len() {
            self.ready.clear();
            self.given = 0;
        }
        let status = match () {
            _ if flush == FINISH && self.ready.is_empty() => STREAM_END,
            _ if input.is_empty() && out.is_empty() => BUF_ERROR,
            _ => OK,
        };
        (out, status)
    }
}

/// Inflates what there is into `room` bytes: what came out, how much of
/// `input` that took, and zlib's answer.
fn expand(state: &mut InflateState, input: &[u8], room: usize) -> (Vec<u8>, usize, i32) {
    let mut out = vec![0; room];
    let (mut took, mut gave) = (0, 0);
    let status = loop {
        let step = inflate(state, &input[took..], &mut out[gave..], MZFlush::None);
        took += step.bytes_consumed;
        gave += step.bytes_written;
        match step.status {
            Ok(MZStatus::StreamEnd) => break STREAM_END,
            Err(MZError::Data) => break DATA_ERROR,
            Err(MZError::Buf) | Ok(_) if step.bytes_consumed + step.bytes_written == 0 || gave == room => {
                break if took + gave == 0 { BUF_ERROR } else { OK };
            }
            Err(MZError::Buf) | Ok(_) => {}
            Err(_) => break STREAM_ERROR,
        }
    };
    out.truncate(gave);
    (out, took, status)
}

enum Stream {
    Deflate(Deflater),
    Inflate(Box<InflateState>),
}

/// The streams there are, by the number that `internalState` holds.
struct Streams {
    next: i64,
    open: BTreeMap<i64, Stream>,
}

static STREAMS: Mutex<Streams> = Mutex::new(Streams { next: 1, open: BTreeMap::new() });

fn streams() -> MutexGuard<'static, Streams> {
    STREAMS.lock().unwrap_or_else(|broken| broken.into_inner())
}

/// The `ZStream*` a call is given: `fixed` over a field of the handle.
fn stream(i: &mut Interpreter, a: &[Value]) -> ExecResult<(ByRef, StructRef)> {
    let Some(Value::Ref(place)) = a.first() else { return Err(ExecutionError::null_reference()) };
    match i.load_indirect_public(place.clone())? {
        Value::Struct(fields) if fields.fields.len() > AVAIL_OUT => Ok((place.clone(), fields)),
        _ => Err(ExecutionError::Unsupported("a ZStream of another shape".into())),
    }
}

fn open(i: &mut Interpreter, a: &[Value], made: Option<Stream>) -> ExecResult<Option<Value>> {
    let Some(made) = made else { return Ok(Some(Value::I32(STREAM_ERROR))) };
    let (place, mut fields) = stream(i, a)?;
    let mut all = streams();
    let id = all.next;
    all.next += 1;
    all.open.insert(id, made);
    drop(all);
    StructRef::make_mut(&mut fields).fields[STATE] = Value::NativeInt(id);
    i.store_indirect_public(place, Value::Struct(fields))?;
    Ok(Some(Value::I32(OK)))
}

fn close(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (_, fields) = stream(i, a)?;
    let id = fields.fields[STATE].as_i64().unwrap_or(0);
    let gone = streams().open.remove(&id).is_some();
    Ok(Some(Value::I32(if gone { OK } else { STREAM_ERROR })))
}

/// `pointer`, `by` bytes further.
fn further(i: &Interpreter, pointer: &Value, by: usize) -> Value {
    match (i.as_raw_pointer(pointer), pointer) {
        _ if by == 0 => pointer.clone(),
        (Some(p), _) => Value::Ptr(p.offset_by(by as i64)),
        (_, Value::Ref(ByRef::Bytes { base, offset })) => Value::Ref(ByRef::Bytes { base: base.clone(), offset: offset + by as i32 }),
        (_, Value::Ref(r)) => Value::Ref(ByRef::Bytes { base: Box::new(r.clone()), offset: by as i32 }),
        _ => pointer.clone(),
    }
}

/// `Deflate` and `Inflate`: from `nextIn` to `nextOut`, as far as both go.
fn step(i: &mut Interpreter, a: &[Value], deflates: bool) -> ExecResult<Option<Value>> {
    let (place, mut fields) = stream(i, a)?;
    let flush = arg_i32(i, a, 1)?;
    let size = |n: usize| fields.fields[n].as_i32().unwrap_or(0) as u32 as usize;
    let (available, room) = (size(AVAIL_IN), size(AVAIL_OUT));
    let input = i.bytes_through(&fields.fields[NEXT_IN], available)?;
    let id = fields.fields[STATE].as_i64().unwrap_or(0);
    let (out, took, status) = match streams().open.get_mut(&id) {
        Some(Stream::Deflate(d)) if deflates => {
            let (out, status) = d.run(&input, room, flush);
            (out, available, status)
        }
        Some(Stream::Inflate(state)) if !deflates => expand(state, &input, room),
        _ => return Ok(Some(Value::I32(STREAM_ERROR))),
    };
    i.set_bytes_through(&fields.fields[NEXT_OUT], &out)?;
    let (next_in, next_out) = (further(i, &fields.fields[NEXT_IN], took), further(i, &fields.fields[NEXT_OUT], out.len()));
    let now = &mut StructRef::make_mut(&mut fields).fields;
    now[NEXT_IN] = next_in;
    now[NEXT_OUT] = next_out;
    now[AVAIL_IN] = Value::I32((available - took) as u32 as i32);
    now[AVAIL_OUT] = Value::I32((room - out.len()) as u32 as i32);
    i.store_indirect_public(place, Value::Struct(fields))?;
    Ok(Some(Value::I32(status)))
}

pub(crate) fn register(interp: &mut Interpreter) {
    // As Windows and as the others name it.
    for library in ["System.IO.Compression.Native", "libSystem.IO.Compression.Native"] {
        let k = |name: &str| format!("pinvoke:{library}!CompressionNative_{name}");
        // (ZStream*, level, method, windowBits, memLevel, strategy)
        interp.register_native(k("DeflateInit2_"), |i, a| {
            let (level, bits, strategy) = (arg_i32(i, a, 1)?, arg_i32(i, a, 3)?, arg_i32(i, a, 5)?);
            open(i, a, Deflater::new(level, bits, strategy).map(Stream::Deflate))
        });
        interp.register_native(k("InflateInit2_"), |i, a| {
            let bits = arg_i32(i, a, 1)?;
            let known = (8..=15).contains(&bits.unsigned_abs());
            open(i, a, known.then(|| Stream::Inflate(InflateState::new_boxed_with_window_bits(bits))))
        });
        interp.register_native(k("Deflate"), |i, a| step(i, a, true));
        interp.register_native(k("Inflate"), |i, a| step(i, a, false));
        interp.register_native(k("DeflateEnd"), close);
        interp.register_native(k("InflateEnd"), close);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// As a socket does it: a message, the end of its block, the empty block,
    /// of which the last four bytes stay behind.
    fn message(d: &mut Deflater, text: &[u8], room: usize) -> Vec<u8> {
        let mut out = d.run(text, room, NO_FLUSH).0;
        loop {
            let part = d.run(&[], room, BLOCK).0;
            let left = room - part.len();
            out.extend(part);
            if left >= 6 {
                out.extend(d.run(&[], left, 2).0);
                assert!(out.ends_with(&[0, 0, 255, 255]));
                out.truncate(out.len() - 4);
                return out;
            }
        }
    }

    fn read(state: &mut InflateState, mut data: Vec<u8>, room: usize) -> Vec<u8> {
        data.extend([0, 0, 255, 255]);
        let (mut at, mut out) = (0, Vec::new());
        loop {
            let (part, took, status) = expand(state, &data[at..], room);
            assert!(status == OK || status == BUF_ERROR, "{status}");
            at += took;
            let more = part.len() == room;
            out.extend(part);
            if at == data.len() && !more {
                return out;
            }
        }
    }

    #[test]
    fn messages_of_one_socket_follow_each_other() {
        let long: Vec<u8> = (0..70_000u32).flat_map(|n| (n.wrapping_mul(n) % 977).to_le_bytes()).collect();
        for bits in [9, 12, 15] {
            for room in [7, 64, 4096] {
                let mut d = Deflater::new(-1, -bits, 0).unwrap();
                let mut state = InflateState::new_boxed_with_window_bits(-bits);
                let first = message(&mut d, b"halo dunia, halo dunia, halo dunia", room);
                let again = message(&mut d, b"halo dunia, halo dunia, halo dunia", room);
                assert!(bits < 15 || again.len() < first.len(), "the second looks back to the first");
                assert_eq!(read(&mut state, first, room), b"halo dunia, halo dunia, halo dunia");
                assert_eq!(read(&mut state, again, room), b"halo dunia, halo dunia, halo dunia");
                let nothing = message(&mut d, b"", room);
                assert!(!nothing.is_empty() && read(&mut state, nothing, room).is_empty());
                let sent = message(&mut d, &long, room);
                assert!(sent.len() < long.len());
                assert!(read(&mut state, sent, room) == long, "{bits} {room}");
            }
        }
    }

    #[test]
    fn a_flush_without_anything_new_gives_nothing() {
        let mut d = Deflater::new(-1, -15, 0).unwrap();
        assert!(!message(&mut d, b"a", 100).is_empty());
        assert_eq!(d.run(&[], 100, 2), (Vec::new(), BUF_ERROR));
        assert_eq!(d.run(&[], 100, BLOCK), (Vec::new(), BUF_ERROR));
        assert_eq!(d.run(&[], 100, FINISH).1, STREAM_END);
        assert_eq!(expand(&mut InflateState::new_boxed_with_window_bits(-15), &[7, 7, 7], 10).2, DATA_ERROR);
    }
}

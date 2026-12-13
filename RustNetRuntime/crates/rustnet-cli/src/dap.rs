//! `rustnet debug --dap`: the Debug Adapter Protocol over stdin/stdout.
//!
//! The protocol itself (source map, breakpoints, the stopped loop, pause)
//! lives in `rustclr-dap`, shared with embedders that speak it over other
//! transports; this is the console transport: a reader thread that takes
//! framed requests off stdin (counted, so the interpreter sees a waiting one
//! before the next instruction -- that is what makes pause work), a stdout
//! sink, and a host whose console output becomes `output` events.

use rustclr_core::host::Host;
pub use rustclr_dap::{SharedWire, SourceMap};
use rustclr_dap::json::{parse, Json};
use rustclr_dap::{Sink, Source, Wire as DapWire};
use std::io::{BufRead, BufReader, Read, Write};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::mpsc::{channel, Receiver};
use std::sync::Arc;

/// The shared writer over a stream.
pub struct Wire;

impl Wire {
    pub fn new<W: Write + Send + 'static>(out: W) -> SharedWire {
        DapWire::new(Box::new(StreamSink(out)))
    }
}

struct StreamSink<W: Write + Send>(W);

impl<W: Write + Send> Sink for StreamSink<W> {
    fn write(&mut self, framed: &[u8]) {
        let _ = self.0.write_all(framed);
        let _ = self.0.flush();
    }
}

/// Requests from a stream, read on their own thread.
struct StreamSource {
    input: Receiver<Json>,
    waiting: Arc<AtomicUsize>,
}

impl StreamSource {
    fn new<R: Read + Send + 'static>(input: R) -> Self {
        let (tx, rx) = channel();
        let waiting = Arc::new(AtomicUsize::new(0));
        let counter = waiting.clone();
        std::thread::spawn(move || {
            let mut input = BufReader::new(input);
            while let Some(message) = read_framed(&mut input) {
                // counted before it is handed over, so the interpreter sees
                // it before the channel does
                counter.fetch_add(1, Ordering::SeqCst);
                if tx.send(message).is_err() {
                    break;
                }
            }
        });
        Self { input: rx, waiting }
    }
}

impl Source for StreamSource {
    fn recv(&mut self) -> Option<Json> {
        let message = self.input.recv().ok()?;
        self.waiting.fetch_sub(1, Ordering::SeqCst);
        Some(message)
    }
    fn waiting(&mut self) -> bool {
        self.waiting.load(Ordering::Relaxed) > 0
    }
}

/// One `Content-Length:`-framed message off a stream.
fn read_framed<R: Read>(input: &mut BufReader<R>) -> Option<Json> {
    let mut length = None;
    loop {
        let mut line = String::new();
        if input.read_line(&mut line).ok()? == 0 {
            return None;
        }
        let trimmed = line.trim_end();
        if trimmed.is_empty() {
            break;
        }
        if let Some(value) = trimmed.strip_prefix("Content-Length:") {
            length = value.trim().parse::<usize>().ok();
        }
    }
    let mut body = vec![0u8; length?];
    input.read_exact(&mut body).ok()?;
    parse(&String::from_utf8(body).ok()?)
}

/// The adapter over a request stream.
pub struct DapAdapter;

impl DapAdapter {
    #[allow(clippy::new_ret_no_self)]
    pub fn new<R: Read + Send + 'static>(input: R, wire: SharedWire, map: SourceMap) -> rustclr_dap::Adapter {
        rustclr_dap::Adapter::new(Box::new(StreamSource::new(input)), wire, map)
    }
}

/// The debuggee's console, once stdout belongs to the protocol: output
/// becomes `output` events; reading answers end-of-input (stdin carries the
/// editor's requests).
pub struct DapHost {
    wire: SharedWire,
    args: Vec<String>,
    start: std::time::Instant,
    exit_code: Option<i32>,
}

impl DapHost {
    pub fn new(wire: SharedWire, args: Vec<String>) -> Self {
        Self { wire, args, start: std::time::Instant::now(), exit_code: None }
    }

    fn output(&mut self, category: &str, text: &str) {
        if let Ok(mut wire) = self.wire.lock() {
            wire.output(category, text);
        }
    }
}

impl Host for DapHost {
    fn write_out(&mut self, text: &str) {
        self.output("stdout", text);
    }

    fn write_err(&mut self, text: &str) {
        self.output("stderr", text);
    }

    fn read_line(&mut self) -> Option<String> {
        None
    }

    fn monotonic_millis(&mut self) -> u64 {
        self.start.elapsed().as_millis() as u64
    }

    fn wall_clock_millis(&mut self) -> i64 {
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map(|d| d.as_millis() as i64)
            .unwrap_or(0)
    }

    fn args(&self) -> &[String] {
        &self.args
    }

    fn exit(&mut self, code: i32) {
        self.exit_code = Some(code);
    }
}

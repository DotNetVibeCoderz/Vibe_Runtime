//! The adapter: a source map built from the loader's PDBs, the editor's
//! breakpoints by file, and the request loop that runs while the program is
//! stopped (moved here from rustnet-cli's `dap.rs`, transport made pluggable).

use alloc::boxed::Box;
use alloc::collections::BTreeMap;
use alloc::format;
use alloc::string::{String, ToString};
use alloc::sync::Arc;
use alloc::vec;
use alloc::vec::Vec;

use core::sync::atomic::{AtomicI64, AtomicU64, Ordering};

use rustclr_core::debug::{Breakpoints, BoxedDebugger, DebugCall, DebugCommand, DebugControl, DebugFrame, Debugger, Inspector, StopReason};
use rustclr_core::metadata::TypeSig;
use rustclr_core::{Interpreter, MethodId, MethodKind, Value};
use rustclr_thread::sync::Mutex;

use crate::json::{parse, Json};

mod display;
mod eval;
use display::{Listing, Row};
use eval::Pending;

/// Everything the adapter needs that only the loader could have told it.
///
/// Built before the program starts, because the hook hands over frames but
/// not the loader. That also makes `setBreakpoints` answerable at any time.
#[derive(Default)]
pub struct SourceMap {
    /// Per method, the sequence points as (IL offset, source path, line).
    lines: BTreeMap<MethodId, Vec<(u32, String, u32)>>,
    /// Per method, local slot to name.
    names: BTreeMap<MethodId, Vec<(u16, String)>>,
    /// Lower-cased file name to (line, method, IL offset).
    by_line: BTreeMap<String, Vec<(u32, MethodId, u32)>>,
    /// Per method, argument slot to name (`this` first for instance methods).
    params: BTreeMap<MethodId, Vec<String>>,
}

impl SourceMap {
    /// Reads every method's debug information out of the loader.
    pub fn build(interp: &Interpreter) -> Self {
        let mut map = SourceMap::default();
        let methods: Vec<(MethodId, rustclr_core::AssemblyId, u32, Vec<String>)> = interp
            .loader
            .registry
            .iter_methods()
            .filter(|m| matches!(m.kind, MethodKind::Il(_)))
            .map(|m| {
                // Argument slots as the frame holds them: `this` first.
                let mut names = Vec::new();
                if !m.is_static() {
                    names.push(String::from("this"));
                }
                names.extend(m.param_names.iter().cloned());
                (m.id, m.assembly, m.token.row(), names)
            })
            .collect();

        for (id, assembly, row, params) in methods {
            let Some(pdb) = interp.loader.debug_info(assembly) else { continue };
            let Some(debug) = pdb.method(row) else { continue };

            let mut points = Vec::new();
            for point in &debug.sequence_points {
                let Some(line) = point.start_line else { continue };
                let Some(document) = pdb.document(point.document) else { continue };
                points.push((point.il_offset, document.name.clone(), line));
                // Keyed by file name, so an editor's own path for the file
                // matches whatever directory the assembly was built in.
                map.by_line
                    .entry(file_name(&document.name).to_lowercase())
                    .or_default()
                    .push((line, id, point.il_offset));
            }
            if !points.is_empty() {
                map.lines.insert(id, points);
                map.params.insert(id, params);
            }
            let names: Vec<(u16, String)> =
                debug.locals.iter().map(|l| (l.index, l.name.clone())).collect();
            if !names.is_empty() {
                map.names.insert(id, names);
            }
        }
        map
    }

    /// How many methods have source lines (0 = no PDB was found).
    pub fn method_count(&self) -> usize {
        self.lines.len()
    }

    /// The source position covering an IL offset: the last point at or before
    /// it, as (path, line).
    fn position(&self, method: MethodId, offset: u32) -> Option<(&str, u32)> {
        let points = self.lines.get(&method)?;
        let (_, path, line) = points.iter().take_while(|(at, _, _)| *at <= offset).last()?;
        Some((path.as_str(), *line))
    }

    /// Every place a breakpoint on this file and line belongs. All of them,
    /// not the first: a lambda and its enclosing method share lines.
    fn places(&self, file: &str, line: u32) -> Vec<(MethodId, u32)> {
        let key = file_name(file).to_lowercase();
        let mut found: Vec<(MethodId, u32)> = self
            .by_line
            .get(&key)
            .into_iter()
            .flatten()
            .filter(|(l, _, _)| *l == line)
            .map(|(_, method, offset)| (*method, *offset))
            .collect();
        // One place per method: the line's first statement (`float x = 1, y = 2;`
        // has two sequence points on one line, and arming both made a step
        // from the first stop at the second -- an editor binds the first).
        found.sort();
        found.dedup_by_key(|(method, _)| *method);
        found
    }

    /// Whether a method has source lines at all (one without is stepped out
    /// of: there is nothing to show inside it).
    fn has_source(&self, method: MethodId) -> bool {
        self.lines.contains_key(&method)
    }

    /// Whether an IL offset starts a sequence point (a statement).
    fn starts_statement(&self, method: MethodId, offset: u32) -> bool {
        self.lines.get(&method).is_some_and(|p| p.iter().any(|(at, _, _)| *at == offset))
    }

    fn param_name(&self, method: MethodId, slot: usize) -> Option<&str> {
        self.params.get(&method)?.get(slot).map(String::as_str).filter(|n| !n.is_empty())
    }

    fn local_name(&self, method: MethodId, slot: usize) -> Option<&str> {
        self.names
            .get(&method)?
            .iter()
            .find(|(index, _)| *index as usize == slot)
            .map(|(_, name)| name.as_str())
    }
}

fn file_name(path: &str) -> String {
    path.rsplit(['/', '\\']).next().unwrap_or(path).to_string()
}

/// Where framed messages go (stdout, a TCP connection).
pub trait Sink: Send {
    /// One whole `Content-Length:`-framed message.
    fn write(&mut self, framed: &[u8]);
}

/// Where requests come from.
pub trait Source: Send {
    /// The next request, waiting for it. `None` = the editor went away.
    fn recv(&mut self) -> Option<Json>;
    /// Whether a request is waiting now. Asked before every instruction while
    /// a program runs: keep it cheap (rate-limit anything costlier inside).
    fn waiting(&mut self) -> bool;
}

/// Splits a byte stream into framed messages, for a transport that reads
/// whatever arrived (a polled socket).
#[derive(Default)]
pub struct Framer {
    buf: Vec<u8>,
}

impl Framer {
    pub fn push(&mut self, bytes: &[u8]) {
        self.buf.extend_from_slice(bytes);
    }

    /// The next whole message, if one has arrived. A message that will not
    /// parse is dropped (its bytes consumed) rather than wedging the stream.
    pub fn next(&mut self) -> Option<Json> {
        loop {
            let end = self.buf.windows(4).position(|w| w == b"\r\n\r\n")?;
            let head = core::str::from_utf8(&self.buf[..end]).unwrap_or("");
            let length = head
                .lines()
                .find_map(|l| l.strip_prefix("Content-Length:"))
                .and_then(|v| v.trim().parse::<usize>().ok());
            let Some(length) = length else {
                self.buf.drain(..end + 4);
                continue;
            };
            if self.buf.len() < end + 4 + length {
                return None;
            }
            let body: Vec<u8> = self.buf.drain(..end + 4 + length).skip(end + 4).collect();
            if let Some(message) = core::str::from_utf8(&body).ok().and_then(parse) {
                return Some(message);
            }
        }
    }
}

/// The one place anything is written to the editor. The adapter and the
/// debuggee's console share it (and its sequence counter), so output never
/// lands inside another message.
pub struct Wire {
    sink: Box<dyn Sink>,
    seq: i64,
}

pub type SharedWire = Arc<Mutex<Wire>>;

impl Wire {
    pub fn new(sink: Box<dyn Sink>) -> SharedWire {
        Arc::new(Mutex::new(Self { sink, seq: 1 }))
    }

    fn send(&mut self, message: Json) {
        let body = message.write();
        let mut framed = format!("Content-Length: {}\r\n\r\n", body.len()).into_bytes();
        framed.extend_from_slice(body.as_bytes());
        self.sink.write(&framed);
    }

    fn next_seq(&mut self) -> i64 {
        let seq = self.seq;
        self.seq += 1;
        seq
    }

    fn respond(&mut self, request: &Json, body: Json) {
        let seq = self.next_seq();
        self.send(
            Json::obj()
                .set("seq", Json::num(seq as f64))
                .set("type", Json::str("response"))
                .set(
                    "request_seq",
                    Json::num(request.get("seq").and_then(Json::as_i64).unwrap_or(0) as f64),
                )
                .set("success", Json::Bool(true))
                .set("command", Json::str(request.get("command").and_then(Json::as_str).unwrap_or("")))
                .set("body", body),
        );
    }

    /// A request that could not be done (`evaluate` of a name that is not
    /// there): `success: false` and the reason, which an editor shows.
    fn fail(&mut self, request: &Json, message: &str) {
        let seq = self.next_seq();
        self.send(
            Json::obj()
                .set("seq", Json::num(seq as f64))
                .set("type", Json::str("response"))
                .set(
                    "request_seq",
                    Json::num(request.get("seq").and_then(Json::as_i64).unwrap_or(0) as f64),
                )
                .set("success", Json::Bool(false))
                .set("command", Json::str(request.get("command").and_then(Json::as_str).unwrap_or("")))
                .set("message", Json::str(message)),
        );
    }

    pub fn event(&mut self, name: &str, body: Json) {
        let seq = self.next_seq();
        self.send(
            Json::obj()
                .set("seq", Json::num(seq as f64))
                .set("type", Json::str("event"))
                .set("event", Json::str(name))
                .set("body", body),
        );
    }

    /// The debuggee's console as an `output` event (category stdout/stderr).
    pub fn output(&mut self, category: &str, text: &str) {
        self.event("output", Json::obj().set("category", Json::str(category)).set("output", Json::str(text)));
    }
}

/// One frame, copied out so it can be answered about after `stopped`
/// returns its borrow.
struct FrameSnapshot {
    method: MethodId,
    name: String,
    il_offset: u32,
    /// The values themselves (cheap: handles and shared structs), so an
    /// editor can open an object while the program stays stopped.
    arguments: Vec<(String, Value)>,
    locals: Vec<(String, Value)>,
}

/// The declared type of argument `index` of `method` (`this` has none).
fn argument_type(inspect: &Inspector<'_>, method: MethodId, index: usize) -> Option<TypeSig> {
    let index = if inspect.has_this(method) { index.checked_sub(1)? } else { index };
    inspect.parameters(method).get(index).cloned()
}


/// `variablesReference`s at and above this name a value to open (an object,
/// an array, a struct); below it, a frame's scope (`frame * 2 + 1 | 2`).
const VALUE_BASE: i64 = 1 << 20;

/// What every thread's hook shares: the breakpoints as the editor last set
/// them (with a generation, so a running thread notices cheaply) and the
/// threads an editor is told about.
pub struct Shared {
    generation: AtomicU64,
    breakpoints: Mutex<Breakpoints>,
    threads: Mutex<BTreeMap<i64, String>>,
    next_thread: AtomicI64,
}

impl Shared {
    fn new() -> Self {
        let mut threads = BTreeMap::new();
        threads.insert(1, String::from("main"));
        Self {
            generation: AtomicU64::new(0),
            breakpoints: Mutex::new(Breakpoints::new()),
            threads: Mutex::new(threads),
            next_thread: AtomicI64::new(2),
        }
    }
}

/// A source-level step in progress (see `Adapter::begin_step`).
type Step = (DebugCommand, MethodId, Option<u32>, usize);

/// The adapter.
pub struct Adapter {
    source: Box<dyn Source>,
    wire: SharedWire,
    map: SourceMap,
    /// Breakpoints the editor asked for, by file: a later `setBreakpoints`
    /// for the same file replaces them wholesale (the protocol sends the
    /// complete set every time).
    by_file: BTreeMap<String, Vec<(MethodId, u32)>>,
    frames: Vec<FrameSnapshot>,
    stopped_once: bool,
    /// Source-level steps in progress, per thread: the command repeated at
    /// instruction level, and where it started (method, line, depth). The
    /// runtime steps by instruction; an editor's step is to the next *line*.
    steps: BTreeMap<i64, Step>,
    /// Values handed out as `variablesReference`s during this stop.
    values: Vec<Value>,
    /// The thread stopped now (1 = the program's first).
    thread: i64,
    shared: Arc<Shared>,
    /// An `evaluate` waiting for a call, the call, and what it returned.
    pending: Option<Pending>,
    /// An answer waiting for a call one of its `DebuggerDisplay`s needs.
    listing: Option<Box<Listing>>,
    call: Option<DebugCall>,
    call_result: Option<Result<Option<Value>, String>>,
    /// The frame the current `evaluate` reads names in.
    eval_frame: usize,
    /// The thread whose `evaluate` is waiting for a call (shared adapters).
    pending_thread: Option<i64>,
}

impl Adapter {
    pub fn new(source: Box<dyn Source>, wire: SharedWire, map: SourceMap) -> Self {
        Self {
            source,
            wire,
            map,
            by_file: BTreeMap::new(),
            frames: Vec::new(),
            stopped_once: false,
            steps: BTreeMap::new(),
            values: Vec::new(),
            thread: 1,
            shared: Arc::new(Shared::new()),
            pending: None,
            listing: None,
            call: None,
            call_result: None,
            eval_frame: 0,
            pending_thread: None,
        }
    }

    /// Debugs every thread, not only the first: the hook for the program's
    /// first thread, and the factory an interpreter calls for each worker it
    /// starts (`Interpreter::debugger_factory`). A thread that stops takes
    /// the adapter; the others keep running (`allThreadsStopped: false`).
    pub fn into_shared(self) -> (BoxedDebugger, Arc<dyn Fn() -> BoxedDebugger + Send + Sync>) {
        let shared = self.shared.clone();
        let wire = self.wire.clone();
        let adapter = Arc::new(Mutex::new(self));
        let main: BoxedDebugger = Box::new(ThreadHook { adapter: adapter.clone(), shared: shared.clone(), wire: wire.clone(), id: 1, seen: 0 });
        let factory = move || -> BoxedDebugger {
            let id = shared.next_thread.fetch_add(1, Ordering::Relaxed);
            if let Ok(mut threads) = shared.threads.lock() {
                threads.insert(id, format!("Thread {id}"));
            }
            if let Ok(mut w) = wire.lock() {
                w.event("thread", Json::obj().set("reason", Json::str("started")).set("threadId", Json::num(id as f64)));
            }
            // starts at generation 0: the first check copies the current set
            Box::new(ThreadHook { adapter: adapter.clone(), shared: shared.clone(), wire: wire.clone(), id, seen: u64::MAX })
        };
        (main, Arc::new(factory))
    }

    fn read_message(&mut self) -> Option<Json> {
        self.source.recv()
    }

    fn respond(&mut self, request: &Json, body: Json) {
        if let Ok(mut wire) = self.wire.lock() {
            wire.respond(request, body);
        }
    }

    fn event(&mut self, name: &str, body: Json) {
        if let Ok(mut wire) = self.wire.lock() {
            wire.event(name, body);
        }
    }

    /// Handles the requests an editor sends before the program starts.
    /// Returns false if the editor disconnected instead of launching.
    pub fn handshake(&mut self) -> bool {
        loop {
            let Some(request) = self.read_message() else { return false };
            let command = request.get("command").and_then(Json::as_str).unwrap_or("").to_string();
            match command.as_str() {
                "initialize" => {
                    // Only what is actually implemented is advertised.
                    let body = Json::obj()
                        .set("supportsConfigurationDoneRequest", Json::Bool(true))
                        .set("supportsEvaluateForHovers", Json::Bool(true))
                        .set("supportsPauseRequest", Json::Bool(true))
                        .set("supportsTerminateRequest", Json::Bool(true));
                    self.respond(&request, body);
                    self.event("initialized", Json::obj());
                }
                "setBreakpoints" => self.set_breakpoints(&request),
                "setExceptionBreakpoints" => self.respond(&request, Json::obj()),
                "launch" | "attach" => self.respond(&request, Json::obj()),
                "configurationDone" => {
                    self.respond(&request, Json::obj());
                    return true;
                }
                "disconnect" | "terminate" => {
                    self.respond(&request, Json::obj());
                    return false;
                }
                _ => self.respond(&request, Json::obj()),
            }
        }
    }

    fn set_breakpoints(&mut self, request: &Json) {
        let path = request.path("arguments.source.path").and_then(Json::as_str).unwrap_or("").to_string();
        let wanted: Vec<i64> = request
            .path("arguments.breakpoints")
            .and_then(Json::as_array)
            .map(|items| items.iter().filter_map(|b| b.get("line").and_then(Json::as_i64)).collect())
            .unwrap_or_default();

        let mut placed = Vec::new();
        let mut verified = Vec::new();
        for line in &wanted {
            let places = self.map.places(&path, *line as u32);
            // `verified: false` for a line with no code: shown hollow rather
            // than armed somewhere the user did not point at.
            verified.push(
                Json::obj().set("verified", Json::Bool(!places.is_empty())).set("line", Json::num(*line as f64)),
            );
            placed.extend(places);
        }
        self.by_file.insert(file_name(&path).to_lowercase(), placed);
        self.respond(request, Json::obj().set("breakpoints", Json::Arr(verified)));
    }

    fn all_breakpoints(&self) -> Vec<(MethodId, u32)> {
        self.by_file.values().flatten().copied().collect()
    }

    /// Records where a source-level step starts; a step out continues as a
    /// step over once it is in the caller, to finish the caller's statement.
    fn begin_step(&mut self, command: DebugCommand, frames: &[DebugFrame<'_>]) -> DebugCommand {
        let step = frames.first().map(|top| {
            let line = self.map.position(top.method, top.il_offset).map(|(_, l)| l);
            match command {
                DebugCommand::StepOut => {
                    let caller = frames.get(1);
                    (DebugCommand::StepOver, caller.map_or(top.method, |c| c.method), caller.and_then(|c| self.map.position(c.method, c.il_offset).map(|(_, l)| l)), frames.len().saturating_sub(1))
                }
                _ => (command, top.method, line, frames.len()),
            }
        });
        match step {
            Some(step) => self.steps.insert(self.thread, step),
            None => self.steps.remove(&self.thread),
        };
        command
    }

    fn arm(&self, control: &mut DebugControl<'_>) {
        control.breakpoints.clear();
        for (method, offset) in self.all_breakpoints() {
            control.breakpoints.add(method, offset);
        }
        // the other threads pick the set up before their next instruction
        if let Ok(mut set) = self.shared.breakpoints.lock() {
            *set = control.breakpoints.clone();
        }
        self.shared.generation.fetch_add(1, Ordering::Release);
    }

    fn threads(&mut self, request: &Json) {
        let list: Vec<Json> = match self.shared.threads.lock() {
            Ok(threads) => threads
                .iter()
                .map(|(id, name)| Json::obj().set("id", Json::num(*id as f64)).set("name", Json::str(name.clone())))
                .collect(),
            Err(_) => vec![Json::obj().set("id", Json::num(1)).set("name", Json::str("main"))],
        };
        self.respond(request, Json::obj().set("threads", Json::Arr(list)));
    }

    fn thread_count(&self) -> usize {
        self.shared.threads.lock().map(|t| t.len()).unwrap_or(1)
    }

    fn stack_trace(&mut self, request: &Json) {
        // Only the stopped thread's frames are known: another one is running.
        let thread = request.path("arguments.threadId").and_then(Json::as_i64).unwrap_or(self.thread);
        let mine: &[FrameSnapshot] = if thread == self.thread { &self.frames } else { &[] };
        let frames: Vec<Json> = mine
            .iter()
            .enumerate()
            .map(|(index, frame)| {
                let mut json = Json::obj()
                    .set("id", Json::num(index as f64))
                    .set("name", Json::str(frame.name.clone()))
                    .set("line", Json::num(0))
                    .set("column", Json::num(0));
                if let Some((path, line)) = self.map.position(frame.method, frame.il_offset) {
                    json = json.set("line", Json::num(line as f64)).set("column", Json::num(1)).set(
                        "source",
                        Json::obj().set("name", Json::str(file_name(path))).set("path", Json::str(path)),
                    );
                }
                json
            })
            .collect();
        let total = frames.len();
        self.respond(
            request,
            Json::obj().set("stackFrames", Json::Arr(frames)).set("totalFrames", Json::num(total as f64)),
        );
    }

    fn scopes(&mut self, request: &Json) {
        let frame = request.path("arguments.frameId").and_then(Json::as_i64).unwrap_or(0);
        // Two scopes per frame, encoded in the reference so `variables` can
        // tell them apart without holding state.
        let arguments = frame * 2 + 1;
        let locals = frame * 2 + 2;
        self.respond(
            request,
            Json::obj().set(
                "scopes",
                Json::Arr(vec![
                    Json::obj()
                        .set("name", Json::str("Locals"))
                        .set("variablesReference", Json::num(locals as f64))
                        .set("expensive", Json::Bool(false)),
                    Json::obj()
                        .set("name", Json::str("Arguments"))
                        .set("variablesReference", Json::num(arguments as f64))
                        .set("expensive", Json::Bool(false)),
                ]),
            ),
        );
    }

    /// A value as a `variables` entry or an `evaluate` answer: its text, its
    /// type, and a reference to open it when there is something inside.
    fn shown(&mut self, inspect: &Inspector<'_>, value: &Value, parent: Option<(&Value, &str)>) -> (String, String, i64) {
        let described = match parent {
            Some((parent, name)) => inspect.describe_child(parent, name, value),
            None => inspect.describe(value),
        };
        let reference = if described.children.is_empty() {
            0
        } else {
            self.values.push(value.clone());
            VALUE_BASE + self.values.len() as i64 - 1
        };
        (described.text, described.type_name, reference)
    }

    /// [`Self::shown`] for a slot of a declared type: a `bool` local reads
    /// `true`, a `char` `'A'`.
    fn shown_sig(&mut self, inspect: &Inspector<'_>, value: &Value, sig: &TypeSig) -> (String, String, i64) {
        let described = inspect.describe_sig(value, sig);
        let reference = if described.children.is_empty() {
            0
        } else {
            self.values.push(value.clone());
            VALUE_BASE + self.values.len() as i64 - 1
        };
        (described.text, described.type_name, reference)
    }

    fn variables(&mut self, request: &Json, inspect: &Inspector<'_>) -> Option<DebugCommand> {
        let reference = request.path("arguments.variablesReference").and_then(Json::as_i64).unwrap_or(0);
        // (name, value), and what they are the children of
        let parent = if reference >= VALUE_BASE { self.values.get((reference - VALUE_BASE) as usize).cloned() } else { None };
        // (name, value, declared type): a frame's slots have one, children
        // are typed by what holds them
        let items: Vec<(String, Value, Option<TypeSig>)> = if reference >= VALUE_BASE {
            parent.as_ref().map(|p| inspect.describe(p).children).unwrap_or_default().into_iter().map(|(n, v)| (n, v, None)).collect()
        } else {
            let frame_index = ((reference - 1) / 2) as usize;
            let wants_locals = reference % 2 == 0;
            match self.frames.get(frame_index) {
                Some(frame) if wants_locals => {
                    let types = inspect.local_types(frame.method);
                    frame.locals.iter().enumerate().map(|(i, (n, v))| (n.clone(), v.clone(), types.get(i).cloned())).collect()
                }
                Some(frame) => frame
                    .arguments
                    .iter()
                    .enumerate()
                    .map(|(i, (n, v))| (n.clone(), v.clone(), argument_type(inspect, frame.method, i)))
                    .collect(),
                None => Vec::new(),
            }
        };
        let mut rows = Vec::new();
        for (name, value, sig) in items {
            let (text, type_name, reference) = match &sig {
                Some(sig) => self.shown_sig(inspect, &value, sig),
                None => self.shown(inspect, &value, parent.as_ref().map(|p| (p, name.as_str()))),
            };
            rows.push(Row { name: Some(name), text, type_name, reference, value });
        }
        self.answer_rows(request.clone(), rows, inspect)
    }


    /// Answers what arrived while the program ran. `None` keeps running;
    /// `Some(None)` = a `pause` (stop and show it); `Some(Some(c))` = do `c`.
    fn service_while_running(&mut self, control: &mut DebugControl<'_>) -> Option<Option<DebugCommand>> {
        while self.source.waiting() {
            let Some(request) = self.read_message() else {
                return Some(Some(DebugCommand::Detach));
            };
            let command = request.get("command").and_then(Json::as_str).unwrap_or("").to_string();
            match command.as_str() {
                "pause" => {
                    self.respond(&request, Json::obj());
                    return Some(None);
                }
                "setBreakpoints" => {
                    self.set_breakpoints(&request);
                    self.arm(control);
                }
                "threads" => self.threads(&request),
                "evaluate" => {
                    if let Ok(mut wire) = self.wire.lock() {
                        wire.fail(&request, "the program is running: pause it first");
                    }
                }
                "disconnect" | "terminate" => {
                    self.respond(&request, Json::obj());
                    return Some(Some(DebugCommand::Detach));
                }
                _ => self.respond(&request, Json::obj()),
            }
        }
        None
    }
}

impl Debugger for Adapter {
    fn pause_requested(&mut self) -> bool {
        self.source.waiting()
    }

    fn stopped(
        &mut self,
        reason: StopReason,
        frames: &[DebugFrame<'_>],
        control: &mut DebugControl<'_>,
    ) -> DebugCommand {
        // Back from a call an `evaluate` needed: answer it (or ask for the
        // next call) and go on answering, without announcing the stop again.
        let resuming = self.pending.is_some() || self.listing.is_some();
        if resuming {
            let inspect = control.inspect;
            let next = if self.listing.is_some() { self.resume_listing(&inspect) } else { self.resume_evaluate(&inspect) };
            if let Some(command) = next {
                return command;
            }
        }
        if !resuming {
        // The entry stop lets the adapter arm itself; the editor did not ask
        // for it and does not see it.
        let mut reason = reason;
        if reason == StopReason::Entry && !self.stopped_once {
            self.stopped_once = true;
            self.arm(control);
            // A breakpoint on the very first instruction (the first statement
            // of Main) is due now: the runtime checks breakpoints only before
            // the *next* instruction.
            match frames.first() {
                Some(top) if control.breakpoints.contains(top.method, top.il_offset) => reason = StopReason::Breakpoint,
                _ => return DebugCommand::Run,
            }
        }
        // A step continues, instruction by instruction, until it reaches the
        // start of a statement on another line (or the step's frame is left).
        if reason == StopReason::Step {
            if let (Some((command, method, line, depth)), Some(top)) = (self.steps.get(&self.thread).copied(), frames.first()) {
                let here = self.map.position(top.method, top.il_offset).map(|(_, l)| l);
                let now = frames.len();
                if !self.map.has_source(top.method) {
                    // inside something without a PDB (the BCL): come back out
                    return if command == DebugCommand::StepOut || now <= depth { DebugCommand::StepOver } else { DebugCommand::StepOut };
                }
                let same_line = top.method == method && now == depth && here == line;
                let mid_statement = !self.map.starts_statement(top.method, top.il_offset) && now >= depth;
                if same_line || mid_statement || here.is_none() {
                    return command;
                }
            }
        }
        if reason != StopReason::Step {
            self.steps.remove(&self.thread);
        }
        if reason == StopReason::Pause {
            match self.service_while_running(control) {
                None => return DebugCommand::Run,
                Some(Some(command)) => return command,
                Some(None) => {}
            }
        }

        self.frames = frames
            .iter()
            .map(|frame| FrameSnapshot {
                method: frame.method,
                name: frame.method_name.to_string(),
                il_offset: frame.il_offset,
                arguments: frame
                    .arguments
                    .iter()
                    .enumerate()
                    .map(|(i, v)| {
                        let name = self.map.param_name(frame.method, i).map(String::from).unwrap_or_else(|| format!("arg{i}"));
                        (name, v.clone())
                    })
                    .collect(),
                locals: frame
                    .locals
                    .iter()
                    .enumerate()
                    .map(|(i, v)| {
                        let name = self
                            .map
                            .local_name(frame.method, i)
                            .map(String::from)
                            .unwrap_or_else(|| format!("local{i}"));
                        (name, v.clone())
                    })
                    .collect(),
            })
            .collect();

        self.event(
            "stopped",
            Json::obj()
                .set(
                    "reason",
                    Json::str(match reason {
                        StopReason::Breakpoint => "breakpoint",
                        StopReason::Step => "step",
                        StopReason::Entry => "entry",
                        StopReason::Pause => "pause",
                    }),
                )
                .set("threadId", Json::num(self.thread as f64))
                .set("allThreadsStopped", Json::Bool(self.thread_count() <= 1)),
        );
        self.values.clear();
        }

        // Answer questions until told to move: the frames are valid exactly
        // as long as this call.
        loop {
            let Some(request) = self.read_message() else {
                return DebugCommand::Detach;
            };
            let command = request.get("command").and_then(Json::as_str).unwrap_or("").to_string();
            match command.as_str() {
                "threads" => self.threads(&request),
                "stackTrace" => self.stack_trace(&request),
                "scopes" => self.scopes(&request),
                "variables" => {
                    let inspect = control.inspect;
                    if let Some(command) = self.variables(&request, &inspect) {
                        return command;
                    }
                }
                "evaluate" => {
                    let inspect = control.inspect;
                    if let Some(command) = self.evaluate(&request, &inspect) {
                        return command;
                    }
                }
                "setBreakpoints" => {
                    self.set_breakpoints(&request);
                    self.arm(control);
                }
                "continue" => {
                    self.respond(&request, Json::obj().set("allThreadsContinued", Json::Bool(true)));
                    return DebugCommand::Run;
                }
                "next" => {
                    self.respond(&request, Json::obj());
                    return self.begin_step(DebugCommand::StepOver, frames);
                }
                "stepIn" => {
                    self.respond(&request, Json::obj());
                    return self.begin_step(DebugCommand::StepInto, frames);
                }
                "stepOut" => {
                    self.respond(&request, Json::obj());
                    return self.begin_step(DebugCommand::StepOut, frames);
                }
                "disconnect" | "terminate" => {
                    self.respond(&request, Json::obj());
                    return DebugCommand::Detach;
                }
                // Answered emptily rather than ignored: an editor waiting on a
                // response it never gets simply hangs.
                _ => self.respond(&request, Json::obj()),
            }
        }
    }

    fn take_call(&mut self) -> Option<DebugCall> {
        self.call.take()
    }

    fn call_finished(&mut self, result: Result<Option<Value>, String>) {
        self.call_result = Some(result);
    }

    fn finished(&mut self, outcome: Result<i32, String>) {
        match outcome {
            Ok(code) => self.event("exited", Json::obj().set("exitCode", Json::num(code as f64))),
            Err(message) => self.event(
                "output",
                Json::obj().set("category", Json::str("stderr")).set("output", Json::str(format!("{message}\n"))),
            ),
        }
        self.event("terminated", Json::obj());
    }
}

/// One thread's hook into a shared adapter (see [`Adapter::into_shared`]).
struct ThreadHook {
    adapter: Arc<Mutex<Adapter>>,
    shared: Arc<Shared>,
    wire: SharedWire,
    id: i64,
    /// The breakpoint generation this thread's set was copied at.
    seen: u64,
}

impl Debugger for ThreadHook {
    fn stopped(&mut self, reason: StopReason, frames: &[DebugFrame<'_>], control: &mut DebugControl<'_>) -> DebugCommand {
        // Waits while another thread is stopped and being looked at.
        // An `evaluate` of another thread waiting for its call keeps the
        // adapter: its answer must come back to that thread's frames.
        let mut adapter = loop {
            let Ok(adapter) = self.adapter.lock() else { return DebugCommand::Detach };
            match adapter.pending_thread {
                Some(owner) if owner != self.id => {
                    drop(adapter);
                    rustclr_thread::thread::yield_now();
                }
                _ => break adapter,
            }
        };
        adapter.thread = self.id;
        let command = adapter.stopped(reason, frames, control);
        adapter.pending_thread = (adapter.pending.is_some() || adapter.listing.is_some()).then_some(self.id);
        self.seen = self.shared.generation.load(Ordering::Acquire);
        command
    }

    fn pause_requested(&mut self) -> bool {
        // Never waits: with another thread stopped, this one keeps running.
        match self.adapter.try_lock() {
            Ok(mut adapter) => adapter.source.waiting(),
            Err(_) => false,
        }
    }

    fn take_call(&mut self) -> Option<DebugCall> {
        self.adapter.lock().ok()?.call.take()
    }

    fn call_finished(&mut self, result: Result<Option<Value>, String>) {
        if let Ok(mut adapter) = self.adapter.lock() {
            adapter.call_result = Some(result);
        }
    }

    fn refresh_breakpoints(&mut self, breakpoints: &mut Breakpoints) {
        let now = self.shared.generation.load(Ordering::Acquire);
        if now != self.seen {
            if let Ok(set) = self.shared.breakpoints.lock() {
                *breakpoints = set.clone();
            }
            self.seen = now;
        }
    }

    fn finished(&mut self, outcome: Result<i32, String>) {
        if self.id == 1 {
            if let Ok(mut adapter) = self.adapter.lock() {
                adapter.finished(outcome);
            }
        }
    }
}

impl Drop for ThreadHook {
    fn drop(&mut self) {
        if self.id == 1 {
            return;
        }
        if let Ok(mut threads) = self.shared.threads.lock() {
            threads.remove(&self.id);
        }
        if let Ok(mut w) = self.wire.lock() {
            w.event("thread", Json::obj().set("reason", Json::str("exited")).set("threadId", Json::num(self.id as f64)));
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn framer_splits_and_joins() {
        let mut f = Framer::default();
        let one = b"Content-Length: 15\r\n\r\n{\"seq\":1,\"a\":";
        f.push(one);
        assert!(f.next().is_none());
        f.push(b"2}Content-Length: 8\r\n\r\n{\"b\":3}");
        let first = f.next().unwrap();
        assert_eq!(first.get("a").and_then(Json::as_i64), Some(2));
        assert!(f.next().is_none());
        f.push(b" ");
        assert_eq!(f.next().unwrap().get("b").and_then(Json::as_i64), Some(3));
    }
}

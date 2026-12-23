//! The debug adapter, driven the way an editor drives it.
//!
//! Spawns `rustnet debug --dap` and speaks the protocol to it over a pipe:
//! `initialize`, `setBreakpoints`, `configurationDone`, then answers to the
//! `stopped` event. Nothing here mocks the adapter — the point is that a real
//! process, framed messages and all, does what VSCode would expect.

use std::io::{BufRead, BufReader, Read, Write};
use std::process::{Child, ChildStdin, ChildStdout, Command, Stdio};

const FIXTURE: &str = concat!(
    env!("CARGO_MANIFEST_DIR"),
    "/../../tests/fixtures/Conformance/bin/Release/net10.0/Conformance.dll"
);
const SOURCE: &str =
    concat!(env!("CARGO_MANIFEST_DIR"), "/../../tests/fixtures/Conformance/Program.cs");

const HELLO: &str = concat!(
    env!("CARGO_MANIFEST_DIR"),
    "/../../tests/fixtures/HelloWorld/bin/Release/net10.0/HelloWorld.dll"
);

fn binary() -> std::path::PathBuf {
    // The test binary lives beside the CLI it was built with.
    let mut path = std::env::current_exe().expect("test binary path");
    path.pop();
    if path.ends_with("deps") {
        path.pop();
    }
    path.join(if cfg!(windows) { "rustnet.exe" } else { "rustnet" })
}

struct Session {
    child: Child,
    input: ChildStdin,
    output: BufReader<ChildStdout>,
    seq: i64,
}

impl Session {
    fn start() -> Option<Self> {
        Session::start_on(FIXTURE)
    }

    fn start_on(fixture: &str) -> Option<Self> {
        let binary = binary();
        if !std::path::Path::new(fixture).exists() || !binary.exists() {
            eprintln!("skipping: fixture or rustnet binary not built");
            return None;
        }
        let mut child = Command::new(binary)
            .args(["debug", "--dap", fixture])
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::null())
            .spawn()
            .expect("rustnet starts");
        let input = child.stdin.take().unwrap();
        let output = BufReader::new(child.stdout.take().unwrap());
        Some(Session { child, input, output, seq: 1 })
    }

    fn request(&mut self, command: &str, arguments: &str) {
        let seq = self.seq;
        self.seq += 1;
        let body = format!(
            r#"{{"seq":{seq},"type":"request","command":"{command}","arguments":{arguments}}}"#
        );
        write!(self.input, "Content-Length: {}\r\n\r\n{}", body.len(), body).unwrap();
        self.input.flush().unwrap();
    }

    /// Reads one framed message, returning its raw text.
    fn read(&mut self) -> Option<String> {
        let mut length = None;
        loop {
            let mut line = String::new();
            if self.output.read_line(&mut line).ok()? == 0 {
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
        self.output.read_exact(&mut body).ok()?;
        Some(String::from_utf8(body).ok()?)
    }

    /// Reads until a message contains `needle`, returning it.
    fn read_until(&mut self, needle: &str) -> Option<String> {
        for _ in 0..200 {
            let message = self.read()?;
            if message.contains(needle) {
                return Some(message);
            }
        }
        None
    }
}

impl Drop for Session {
    fn drop(&mut self) {
        let _ = self.child.kill();
        let _ = self.child.wait();
    }
}

fn line_of(needle: &str) -> u32 {
    std::fs::read_to_string(SOURCE)
        .unwrap()
        .lines()
        .position(|l| l.contains(needle))
        .unwrap_or_else(|| panic!("the fixture contains `{needle}`")) as u32
        + 1
}

#[test]
fn an_editor_can_initialize_set_a_breakpoint_and_read_the_stack() {
    let Some(mut session) = Session::start() else { return };

    session.request("initialize", r#"{"adapterID":"rustnet"}"#);
    let response = session.read_until(r#""command":"initialize""#).expect("initialize answered");
    assert!(
        response.contains("supportsConfigurationDoneRequest"),
        "the adapter must say which capabilities it has: {response}"
    );
    session.read_until(r#""event":"initialized""#).expect("initialized event");

    // A breakpoint on `Triple`, by source line, exactly as an editor sends it.
    let line = line_of("static int Triple(int v)");
    session.request(
        "setBreakpoints",
        &format!(
            r#"{{"source":{{"path":"{}"}},"breakpoints":[{{"line":{line}}}]}}"#,
            SOURCE.replace('\\', "\\\\")
        ),
    );
    let response = session.read_until(r#""command":"setBreakpoints""#).expect("answered");
    assert!(
        response.contains(r#""verified":true"#),
        "a line with code must verify: {response}"
    );

    session.request("configurationDone", "{}");
    session.read_until(r#""command":"configurationDone""#).expect("answered");
    session.request("launch", "{}");

    // The program runs and stops at the breakpoint.
    let stopped = session.read_until(r#""event":"stopped""#).expect("stopped event");
    assert!(
        stopped.contains(r#""reason":"breakpoint""#),
        "stopped for the wrong reason: {stopped}"
    );

    // The stack must name the method and the line the breakpoint was set on.
    session.request("stackTrace", r#"{"threadId":1}"#);
    let stack = session.read_until(r#""command":"stackTrace""#).expect("stack answered");
    assert!(stack.contains("Triple"), "the stack does not name Triple: {stack}");
    assert!(
        stack.contains(&format!(r#""line":{line}"#)),
        "the stack does not report line {line}: {stack}"
    );
    assert!(
        stack.contains("Program.cs"),
        "the stack has no source file: {stack}"
    );

    // Arguments are readable, and `Triple(int v)` was called with something.
    session.request("scopes", r#"{"frameId":0}"#);
    let scopes = session.read_until(r#""command":"scopes""#).expect("scopes answered");
    assert!(scopes.contains("Arguments") && scopes.contains("Locals"), "{scopes}");

    session.request("variables", r#"{"variablesReference":1}"#);
    let variables = session.read_until(r#""command":"variables""#).expect("variables answered");
    // Named as the source names it (the Param table), not `arg0`.
    assert!(
        variables.contains(r#""name":"v""#),
        "the argument was not reported by name: {variables}"
    );

    session.request("continue", r#"{"threadId":1}"#);
    session.read_until(r#""command":"continue""#).expect("continue answered");
}

#[test]
fn a_line_with_no_code_is_reported_unverified() {
    let Some(mut session) = Session::start() else { return };
    session.request("initialize", r#"{"adapterID":"rustnet"}"#);
    session.read_until(r#""event":"initialized""#).expect("initialized");

    // Line 1 is a using directive or a comment. An editor should see the
    // breakpoint refused rather than silently moved to a line with code.
    session.request(
        "setBreakpoints",
        &format!(
            r#"{{"source":{{"path":"{}"}},"breakpoints":[{{"line":1}}]}}"#,
            SOURCE.replace('\\', "\\\\")
        ),
    );
    let response = session.read_until(r#""command":"setBreakpoints""#).expect("answered");
    assert!(
        response.contains(r#""verified":false"#),
        "a line with no code must not verify: {response}"
    );
}

#[test]
fn stepping_moves_one_line_at_a_time() {
    let Some(mut session) = Session::start() else { return };
    session.request("initialize", r#"{"adapterID":"rustnet"}"#);
    session.read_until(r#""event":"initialized""#).expect("initialized");

    let line = line_of("static int TwoLevels(int v)");
    session.request(
        "setBreakpoints",
        &format!(
            r#"{{"source":{{"path":"{}"}},"breakpoints":[{{"line":{line}}}]}}"#,
            SOURCE.replace('\\', "\\\\")
        ),
    );
    session.read_until(r#""command":"setBreakpoints""#).expect("answered");
    session.request("configurationDone", "{}");
    session.read_until(r#""command":"configurationDone""#).expect("answered");

    session.read_until(r#""event":"stopped""#).expect("stopped at the breakpoint");

    // Step in: the next stop must be reported as a step, and the stack must
    // still be answerable — the frames are rebuilt at every stop, and one that
    // was not would answer about the previous one.
    session.request("stepIn", r#"{"threadId":1}"#);
    session.read_until(r#""command":"stepIn""#).expect("stepIn answered");
    let stopped = session.read_until(r#""event":"stopped""#).expect("stopped after the step");
    assert!(stopped.contains(r#""reason":"step""#), "{stopped}");

    session.request("stackTrace", r#"{"threadId":1}"#);
    let stack = session.read_until(r#""command":"stackTrace""#).expect("stack answered");
    assert!(stack.contains("stackFrames"), "{stack}");
    assert!(
        stack.contains("Program.cs"),
        "the frames lost their source after a step: {stack}"
    );
}

const HELLO_SOURCE: &str =
    concat!(env!("CARGO_MANIFEST_DIR"), "/../../tests/fixtures/HelloWorld/Program.cs");

/// The line a stop is reported at, read from a stackTrace answer.
fn top_line(stack: &str) -> u32 {
    let at = stack.find(r#""line":"#).expect("a line in the stack");
    stack[at + 7..].chars().take_while(|c| c.is_ascii_digit()).collect::<String>().parse().unwrap()
}

#[test]
fn a_breakpoint_on_mains_first_statement_stops_and_next_goes_to_the_next_line() {
    // The first instruction of the program is where the runtime stops for
    // the adapter to arm itself; a breakpoint on it used to be passed by.
    // And `next` is a step to the next *line*, not to the next IL instruction
    // (`Console.WriteLine(Add(2, 40))` is several).
    let Some(mut session) = Session::start_on(HELLO) else { return };
    session.request("initialize", r#"{"adapterID":"rustnet"}"#);
    session.read_until(r#""event":"initialized""#).expect("initialized");
    let first = std::fs::read_to_string(HELLO_SOURCE)
        .unwrap()
        .lines()
        .position(|l| l.contains("Hello from RustCLR"))
        .unwrap() as u32
        + 1;
    session.request(
        "setBreakpoints",
        &format!(
            r#"{{"source":{{"path":"{}"}},"breakpoints":[{{"line":{first}}}]}}"#,
            HELLO_SOURCE.replace('\\', "\\\\")
        ),
    );
    session.read_until(r#""command":"setBreakpoints""#).expect("answered");
    session.request("configurationDone", "{}");
    let stopped = session.read_until(r#""event":"stopped""#).expect("stopped on the first statement");
    assert!(stopped.contains(r#""reason":"breakpoint""#), "{stopped}");
    session.request("stackTrace", r#"{"threadId":1}"#);
    let stack = session.read_until(r#""command":"stackTrace""#).unwrap();
    assert_eq!(top_line(&stack), first, "{stack}");

    for expected in [first + 1, first + 2] {
        session.request("next", r#"{"threadId":1}"#);
        session.read_until(r#""event":"stopped""#).expect("stopped after next");
        session.request("stackTrace", r#"{"threadId":1}"#);
        let stack = session.read_until(r#""command":"stackTrace""#).unwrap();
        assert_eq!(top_line(&stack), expected, "next must go to the next line: {stack}");
        assert!(stack.contains("Main"), "next stepped into a call: {stack}");
    }

    // stepIn from `Console.WriteLine(Factorial(5))` lands on Factorial's first line,
    // stepOut returns to Main.
    session.request("stepIn", r#"{"threadId":1}"#);
    session.read_until(r#""event":"stopped""#).expect("stopped after stepIn");
    session.request("stackTrace", r#"{"threadId":1}"#);
    let stack = session.read_until(r#""command":"stackTrace""#).unwrap();
    assert!(stack.contains("Factorial"), "stepIn did not enter Factorial: {stack}");
    session.request("stepOut", r#"{"threadId":1}"#);
    session.read_until(r#""event":"stopped""#).expect("stopped after stepOut");
    session.request("stackTrace", r#"{"threadId":1}"#);
    let stack = session.read_until(r#""command":"stackTrace""#).unwrap();
    let name = stack.find(r#""name":"#).map(|i| &stack[i..i + 60]).unwrap_or("");
    assert!(name.contains("Main"), "stepOut did not return to Main: {stack}");
}

#[test]
fn the_programs_console_becomes_output_events() {
    // Under `--dap` stdout carries the protocol. A `Console.WriteLine` that
    // went there directly would land inside a framed message and the reader
    // below would fail to parse the stream at all — so this test failing to
    // *read* is itself the symptom it is looking for.
    let Some(mut session) = Session::start_on(HELLO) else { return };
    session.request("initialize", r#"{"adapterID":"rustnet"}"#);
    session.read_until(r#""event":"initialized""#).expect("initialized");
    session.request("configurationDone", "{}");
    session.read_until(r#""command":"configurationDone""#).expect("answered");

    let output = session
        .read_until(r#""event":"output""#)
        .expect("the program's console reaches the editor");
    assert!(
        output.contains(r#""category":"stdout""#),
        "console output must be categorised: {output}"
    );
    assert!(
        output.contains("Hello"),
        "the program printed something else entirely: {output}"
    );

    // And the session ends by saying so, or the editor keeps spinning.
    session.read_until(r#""event":"terminated""#).expect("terminated event");
}

#[test]
fn the_whole_conformance_fixture_runs_under_the_adapter() {
    // The check that matters, over the protocol: a real Roslyn assembly runs
    // to completion with an editor attached, and prints what it prints on
    // `dotnet`. A stream corrupted anywhere along the way fails to frame, so
    // this also fails if anything writes to stdout that should not.
    let Some(mut session) = Session::start() else { return };
    session.request("initialize", r#"{"adapterID":"rustnet"}"#);
    session.read_until(r#""event":"initialized""#).expect("initialized");
    session.request("configurationDone", "{}");
    session.read_until(r#""command":"configurationDone""#).expect("answered");

    let mut printed = String::new();
    for _ in 0..2000 {
        let Some(message) = session.read() else {
            panic!("the stream ended before the program did:\n{printed}")
        };
        printed.push_str(&message);
        if message.contains(r#""event":"terminated""#) {
            // `failures=0`, not an exact check count. What this test is for is
            // that the fixture ran *over the protocol* and its output survived
            // framing; how many checks the fixture holds is the conformance
            // test's business, and pinning the number here meant every new
            // check broke a test about the debug adapter.
            assert!(
                printed.contains("failures=0"),
                "the fixture did not report a clean run:\n{printed}"
            );
            return;
        }
    }
    panic!("the program never terminated:\n{printed}");
}

const DEBUGGING: &str = concat!(
    env!("CARGO_MANIFEST_DIR"),
    "/../../tests/fixtures/Debugging/bin/Release/net10.0/Debugging.dll"
);
const DEBUGGING_SOURCE: &str =
    concat!(env!("CARGO_MANIFEST_DIR"), "/../../tests/fixtures/Debugging/Program.cs");

fn debugging_line(marker: &str) -> u32 {
    std::fs::read_to_string(DEBUGGING_SOURCE)
        .unwrap()
        .lines()
        .position(|l| l.contains(marker))
        .unwrap_or_else(|| panic!("the fixture has `{marker}`")) as u32
        + 1
}

/// The first `"variablesReference":N` after `"name":"<name>"` in an answer.
fn reference_of(answer: &str, name: &str) -> i64 {
    let at = answer.find(&format!(r#""name":"{name}""#)).unwrap_or_else(|| panic!("no `{name}` in {answer}"));
    // the entry's own fields come before the next entry's name
    let entry_end = answer[at + 1..].find(r#""name":"#).map_or(answer.len(), |e| at + 1 + e);
    let entry = &answer[at..entry_end];
    let r = entry.find(r#""variablesReference":"#).unwrap_or_else(|| panic!("no reference in {entry}"));
    entry[r + 21..].chars().take_while(|c| c.is_ascii_digit()).collect::<String>().parse().unwrap()
}

fn debugging_session(lines: &[u32]) -> Option<Session> {
    let mut session = Session::start_on(DEBUGGING)?;
    session.request("initialize", r#"{"adapterID":"rustnet"}"#);
    let init = session.read_until(r#""command":"initialize""#).expect("initialize");
    assert!(init.contains("supportsEvaluateForHovers"), "{init}");
    session.read_until(r#""event":"initialized""#).expect("initialized");
    let points: Vec<String> = lines.iter().map(|l| format!(r#"{{"line":{l}}}"#)).collect();
    session.request(
        "setBreakpoints",
        &format!(
            r#"{{"source":{{"path":"{}"}},"breakpoints":[{}]}}"#,
            DEBUGGING_SOURCE.replace('\\', "\\\\"),
            points.join(",")
        ),
    );
    let set = session.read_until(r#""command":"setBreakpoints""#).expect("answered");
    assert!(!set.contains(r#""verified":false"#), "{set}");
    session.request("configurationDone", "{}");
    Some(session)
}

#[test]
fn objects_open_and_expressions_evaluate() {
    let Some(mut session) = debugging_session(&[debugging_line("BREAK-GROW")]) else { return };
    session.read_until(r#""event":"stopped""#).expect("stopped in Grow");

    // Grow(Plant plant, int by): `plant` opens into its fields, the
    // auto-property under its own name, bool and char as such.
    session.request("variables", r#"{"variablesReference":1}"#);
    let args = session.read_until(r#""command":"variables""#).unwrap();
    assert!(args.contains(r#""value":"{Plant}""#), "{args}");
    let plant = reference_of(&args, "plant");
    assert!(plant > 0, "an object must be openable: {args}");

    session.request("variables", &format!(r#"{{"variablesReference":{plant}}}"#));
    let fields = session.read_until(r#""command":"variables""#).unwrap();
    for expected in [
        r#""name":"Name","type":"String","value":"\"Anggrek\"""#,
        r#""name":"Height","value":"25""#,
        r#""name":"Flowering","value":"true""#,
        r#""name":"Grade","value":"'A'""#,
        r#""name":"Place","type":"Spot","value":"{Spot}""#,
    ] {
        assert!(fields.contains(expected), "missing {expected} in {fields}");
    }

    // a struct opens too, and a reference chain: Neighbour.Leaves[2]
    let place = reference_of(&fields, "Place");
    session.request("variables", &format!(r#"{{"variablesReference":{place}}}"#));
    let spot = session.read_until(r#""command":"variables""#).unwrap();
    assert!(spot.contains(r#""name":"Y","value":"7""#), "{spot}");

    for (expression, result) in [
        ("plant.Neighbour.Name", r#"\"Pakis\""#),
        ("plant.Neighbour.Leaves[2]", "8"),
        ("plant.Neighbour.Leaves.Length", "3"),
        ("plant.Place.X", "2"),
        ("by", "5"),
    ] {
        session.request("evaluate", &format!(r#"{{"expression":"{expression}","frameId":0,"context":"watch"}}"#));
        let answer = session.read_until(r#""command":"evaluate""#).unwrap();
        assert!(answer.contains(&format!(r#""result":"{result}""#)), "{expression}: {answer}");
    }
    // code runs for what the heap does not hold: a getter, an override of
    // ToString, a method with arguments; a getter that throws says so
    for (expression, result) in [
        ("plant.Doubled", "50"),
        ("plant.ToString()", r#"\"Anggrek/25\""#),
        ("plant.TallerThan(20)", "true"),
        ("plant.TallerThan(by)", "true"),
        (r#"plant.Named(\"Ang\")"#, "true"),
        ("plant.Neighbour.Doubled", "80"),
        ("plant.Name.Length", "7"),
        ("big", "true"),
        ("mark", "'G'"),
    ] {
        session.request("evaluate", &format!(r#"{{"expression":"{expression}","frameId":0,"context":"watch"}}"#));
        let answer = session.read_until(r#""command":"evaluate""#).unwrap();
        assert!(answer.contains(&format!(r#""result":"{result}""#)), "{expression}: {answer}");
    }
    // operators, static calls, a struct's methods and operators
    for (expression, result) in [
        ("by * 2 + 1", "11"),
        ("plant.Height - by * 2 >= 15 && big", "true"),
        ("!big || by % 2 == 0", "false"),
        ("(double)by / 2", "2.5"),
        ("big ? plant.Height : -1", "25"),
        ("1 << by", "32"),
        ("plant.Place.Sum()", "9"),
        ("(plant.Place + plant.Place).X", "4"),
        ("(plant.Place + plant.Place).Sum()", "18"),
        ("plant.Place.ToString()", r#"\"(2,7)\""#),
        ("Twice(by)", "10"),
        ("Program.Twice(plant.Height)", "50"),
        ("Math.Max(by, 9)", "9"),
        ("Rows * 10", "40"),
        ("s_total", "0"),
        (r#"plant.Name + \"!\""#, r#"\"Anggrek!\""#),
        (r#"\"n=\" + by + \" \" + plant"#, r#"\"n=5 Anggrek/25\""#),
        (r#"plant.Name == \"Anggrek\""#, "true"),
        ("plant.Neighbour != null", "true"),
        ("plant.Neighbour.Doubled + plant.Doubled", "130"),
    ] {
        session.request("evaluate", &format!(r#"{{"expression":"{expression}","frameId":0,"context":"watch"}}"#));
        let answer = session.read_until(r#""command":"evaluate""#).unwrap();
        assert!(answer.contains(&format!(r#""result":"{result}""#)), "{expression}: {answer}");
    }
    // an evaluation never changes the program, and errors say why
    for (expression, needle) in [("by = 3", "assignments"), ("by / 0", "DivideByZero"), ("Twice()", "Twice")] {
        session.request("evaluate", &format!(r#"{{"expression":"{expression}","frameId":0}}"#));
        let answer = session.read_until(r#""command":"evaluate""#).unwrap();
        assert!(answer.contains(r#""success":false"#) && answer.contains(needle), "{expression}: {answer}");
    }
    session.request("evaluate", r#"{"expression":"plant.Wilted","frameId":0}"#);
    let answer = session.read_until(r#""command":"evaluate""#).unwrap();
    assert!(answer.contains(r#""success":false"#) && answer.contains("layu"), "{answer}");
    // the locals scope shows bool and char as such too
    session.request("variables", r#"{"variablesReference":2}"#);
    let locals = session.read_until(r#""command":"variables""#).unwrap();
    assert!(locals.contains(r#""name":"big","value":"true""#) && locals.contains(r#""name":"mark","value":"'G'""#), "{locals}");

    // a wrong name says so instead of answering
    session.request("evaluate", r#"{"expression":"plant.Nope","frameId":0}"#);
    let answer = session.read_until(r#""command":"evaluate""#).unwrap();
    assert!(answer.contains(r#""success":false"#) && answer.contains("Nope"), "{answer}");

    // the caller's frame: Main's locals, the array opens into elements
    session.request("evaluate", r#"{"expression":"fern.Leaves","frameId":1}"#);
    let answer = session.read_until(r#""command":"evaluate""#).unwrap();
    assert!(answer.contains(r#""result":"Int32[3]""#), "{answer}");
    let leaves = reference_of(&answer.replace(r#""result""#, r#""name":"x","result""#), "x");
    session.request("variables", &format!(r#"{{"variablesReference":{leaves}}}"#));
    let items = session.read_until(r#""command":"variables""#).unwrap();
    assert!(items.contains(r#""name":"[1]","value":"5""#), "{items}");

    session.request("continue", r#"{"threadId":1}"#);
    session.read_until(r#""event":"terminated""#).expect("ran to the end");
}

#[test]
fn a_breakpoint_on_another_thread_stops_that_thread() {
    let Some(mut session) = debugging_session(&[debugging_line("BREAK-WORKER")]) else { return };
    let stopped = session.read_until(r#""event":"stopped""#).expect("stopped in the worker");
    assert!(stopped.contains(r#""reason":"breakpoint""#), "{stopped}");
    let at = stopped.find(r#""threadId":"#).unwrap();
    let thread: i64 = stopped[at + 11..].chars().take_while(|c| c.is_ascii_digit()).collect::<String>().parse().unwrap();
    assert!(thread > 1, "the worker must be reported as its own thread: {stopped}");

    session.request("threads", "{}");
    let threads = session.read_until(r#""command":"threads""#).unwrap();
    assert!(threads.contains(r#""name":"main""#) && threads.contains(&format!(r#""id":{thread}"#)), "{threads}");

    session.request("stackTrace", &format!(r#"{{"threadId":{thread}}}"#));
    let stack = session.read_until(r#""command":"stackTrace""#).unwrap();
    assert!(stack.contains("Worker"), "{stack}");
    session.request("evaluate", r#"{"expression":"rounds","frameId":0}"#);
    let answer = session.read_until(r#""command":"evaluate""#).unwrap();
    assert!(answer.contains(r#""result":"3""#), "{answer}");

    // the breakpoint is in a loop: three stops, i = 0, 1, 2, then the end
    for i in 0..3 {
        session.request("evaluate", r#"{"expression":"i","frameId":0}"#);
        let answer = session.read_until(r#""command":"evaluate""#).unwrap();
        assert!(answer.contains(&format!(r#""result":"{i}""#)), "round {i}: {answer}");
        session.request("continue", &format!(r#"{{"threadId":{thread}}}"#));
        if i < 2 {
            session.read_until(r#""event":"stopped""#).expect("stopped again");
        }
    }
    let rest = session.read_until(r#""event":"terminated""#).expect("ran to the end");
    let _ = rest;
}

#[test]
fn a_debugger_display_says_how_a_type_is_shown() {
    let Some(mut session) = debugging_session(&[debugging_line("BREAK-SHOW")]) else { return };
    session.read_until(r#""event":"stopped""#).expect("stopped in Show");
    let bed = r#"Utara #7 (12 petak, \"Utara!\") 'S'"#;
    session.request("variables", r#"{"variablesReference":1}"#);
    let args = session.read_until(r#""command":"variables""#).unwrap();
    assert!(args.contains(&format!(r#""name":"bed","type":"Bed","value":"{bed}""#)), "{args}");
    // text and escapes, a static, hex, a member that is not there, a getter
    // that throws, an object with a ToString, null, an operator
    let raised = r#"{ 2 bedengan, 0x0000001f, <'Nope' is not a member of RaisedBed or a type>, <the call threw: InvalidOperationException: layu>, {Jati/9}, null, ya }"#;
    assert!(args.contains(&format!(r#""name":"raised","type":"RaisedBed","value":"{raised}""#)), "{args}");
    // an evaluate answers the same way, and the object still opens
    session.request("evaluate", r#"{"expression":"all[1]","frameId":0}"#);
    let answer = session.read_until(r#""command":"evaluate""#).unwrap();
    assert!(answer.contains(r#""result":"Selatan #8 (0 petak, \"Selatan!\") 'S'""#) && answer.contains("PlainBed"), "{answer}");
    let opened = reference_of(&args, "bed");
    session.request("variables", &format!(r#"{{"variablesReference":{opened}}}"#));
    let fields = session.read_until(r#""command":"variables""#).unwrap();
    assert!(fields.contains(r#""name":"Number","value":"7""#), "{fields}");
    // [DebuggerBrowsable(Never)] is not listed, and still answers by name
    assert!(!fields.contains("Hidden") && !fields.contains("Unlisted"), "{fields}");
    session.request("evaluate", r#"{"expression":"bed.Hidden + bed.Unlisted","frameId":0}"#);
    assert!(session.read_until(r#""command":"evaluate""#).unwrap().contains(r#""result":"99""#));
    // elements of an array, and the anonymous type the compiler annotates
    let all = reference_of(&args, "all");
    session.request("variables", &format!(r#"{{"variablesReference":{all}}}"#));
    let items = session.read_until(r#""command":"variables""#).unwrap();
    assert!(items.contains(bed) && items.contains("Selatan #8"), "{items}");
    session.request("variables", r#"{"variablesReference":2}"#);
    let locals = session.read_until(r#""command":"variables""#).unwrap();
    // a derived class's own fields come after its base's
    let teras = reference_of(&args, "raised");
    session.request("variables", &format!(r#"{{"variablesReference":{teras}}}"#));
    let own = session.read_until(r#""command":"variables""#).unwrap();
    assert!(own.contains(r#""name":"Flags","value":"31""#) && own.contains(r#""value":"\"Teras\"""#), "{own}");
    assert!(locals.contains(r#""value":"{ Name = \"Melati\", Age = 3 }""#), "{locals}");
    session.request("continue", r#"{"threadId":1}"#);
    session.read_until(r#""event":"terminated""#).expect("ran to the end");
}

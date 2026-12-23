//! `[DebuggerDisplay("{Name}, {Leaves.Length} daun")]`: the line a type asks
//! to be shown as, in the variables pane and as an `evaluate` answer.
//!
//! The text between braces is an expression ([`crate::expr`]) read with the
//! object as `this`, so it may name fields, run getters and call methods.
//! Those run on the stopped thread like any other call of the debugger, one
//! at a time, so an answer that needs them is parked here in between
//! ([`Listing`]). An expression that cannot be read shows why in its place
//! rather than failing the whole list.

use super::eval::{is_char, is_null, Pending, Stop};
use super::*;
use crate::expr::{parse, Parsed};

/// A piece of a display string.
#[derive(Debug, Clone)]
enum Part {
    Text(String),
    /// `{expression,nq}`: what to evaluate (or why it cannot be), and the
    /// format after the comma.
    Expr(Result<Parsed, String>, String),
}

/// One line of an answer: a variable, or what `evaluate` found.
pub(super) struct Row {
    /// `None` for `evaluate`, whose answer has no name.
    pub name: Option<String>,
    pub text: String,
    pub type_name: String,
    pub reference: i64,
    pub value: Value,
}

/// An answer being written, one display string at a time.
pub(super) struct Listing {
    request: Json,
    rows: Vec<Row>,
    /// Rows with a display string of their own, and its pieces.
    todo: Vec<(usize, Vec<Part>)>,
    at: usize,
    part: usize,
    text: String,
    /// The expression a call was made for.
    eval: Option<Pending>,
}

/// Splits a display string. `\{`, `\}` and `\\` stand for themselves.
fn parts(format: &str) -> Vec<Part> {
    let mut out = Vec::new();
    let mut text = String::new();
    let mut chars = format.chars().peekable();
    while let Some(c) = chars.next() {
        match c {
            '\\' if matches!(chars.peek(), Some('{' | '}' | '\\')) => text.extend(chars.next()),
            '{' => {
                if !text.is_empty() {
                    out.push(Part::Text(core::mem::take(&mut text)));
                }
                // up to the brace that closes this one, a quoted one aside
                let (mut inside, mut depth, mut quote, mut last_comma) = (String::new(), 0usize, None, None);
                for c in chars.by_ref() {
                    match (c, quote) {
                        (c, Some(q)) if c == q => quote = None,
                        (_, Some(_)) => {}
                        ('"' | '\'', None) => quote = Some(c),
                        ('(' | '[' | '{', None) => depth += 1,
                        ('}', None) if depth == 0 => break,
                        (')' | ']' | '}', None) => depth = depth.saturating_sub(1),
                        (',', None) if depth == 0 => last_comma = Some(inside.len()),
                        _ => {}
                    }
                    inside.push(c);
                }
                let (expression, spec) = match last_comma {
                    Some(at) => (&inside[..at], inside[at + 1..].trim()),
                    None => (inside.as_str(), ""),
                };
                out.push(Part::Expr(parse(expression.trim()), String::from(spec)));
            }
            c => text.push(c),
        }
    }
    if !text.is_empty() {
        out.push(Part::Text(text));
    }
    out
}

impl Adapter {
    /// Answers `request` with `rows`, each as its type asks to be shown.
    pub(super) fn answer_rows(&mut self, request: Json, rows: Vec<Row>, inspect: &Inspector<'_>) -> Option<DebugCommand> {
        let todo = rows
            .iter()
            .enumerate()
            .filter_map(|(i, row)| Some((i, parts(inspect.debugger_display(&row.value)?))))
            .collect();
        self.run_listing(Box::new(Listing { request, rows, todo, at: 0, part: 0, text: String::new(), eval: None }), inspect)
    }

    /// Goes on writing: answers, or asks for the next call.
    fn run_listing(&mut self, mut l: Box<Listing>, inspect: &Inspector<'_>) -> Option<DebugCommand> {
        while let Some((row, parts)) = l.todo.get(l.at) {
            let row = *row;
            let Some(part) = parts.get(l.part) else {
                l.rows[row].text = core::mem::take(&mut l.text);
                l.part = 0;
                l.at += 1;
                continue;
            };
            let piece = match part {
                Part::Text(t) => t.clone(),
                Part::Expr(Err(message), _) => format!("<{message}>"),
                Part::Expr(Ok(parsed), spec) => {
                    let eval = l.eval.take().unwrap_or_else(|| Pending::on(l.rows[row].value.clone(), parsed.clone()));
                    match self.piece(&eval, spec, inspect) {
                        Ok(text) => text,
                        Err(Stop::Error(message)) => format!("<{message}>"),
                        Err(Stop::Call { key, call, returns }) => {
                            self.call = Some(call);
                            l.eval = Some(eval.waiting_for(key, returns));
                            self.listing = Some(l);
                            return Some(DebugCommand::Call);
                        }
                    }
                }
            };
            l.text.push_str(&piece);
            l.part += 1;
        }
        let row_of = |row: Row, value_key: &str| {
            let mut entry = Json::obj();
            if let Some(name) = row.name {
                entry = entry.set("name", Json::str(name));
            }
            entry = entry.set(value_key, Json::str(row.text)).set("variablesReference", Json::num(row.reference as f64));
            if !row.type_name.is_empty() {
                entry = entry.set("type", Json::str(row.type_name));
            }
            entry
        };
        let single = l.rows.len() == 1 && l.rows[0].name.is_none();
        let mut rows = l.rows.into_iter();
        let body = if single {
            rows.next().map(|r| row_of(r, "result")).unwrap_or_else(Json::obj)
        } else {
            Json::obj().set("variables", Json::Arr(rows.map(|r| row_of(r, "value")).collect()))
        };
        self.respond(&l.request, body);
        None
    }

    /// Picks up a listing whose call finished.
    pub(super) fn resume_listing(&mut self, inspect: &Inspector<'_>) -> Option<DebugCommand> {
        let mut l = self.listing.take()?;
        let result = self.call_result.take().unwrap_or_else(|| Err(String::from("the call did not run")));
        // one getter that never ends must not be waited for once per element
        if matches!(&result, Err(message) if message.contains("abandoned")) {
            l.text.clear();
            l.eval = None;
            l.at = l.todo.len();
            return self.run_listing(l, inspect);
        }
        if let Some(eval) = &mut l.eval {
            eval.answered(result);
        }
        self.run_listing(l, inspect)
    }

    /// The text of one `{expression,spec}`.
    fn piece(&self, p: &Pending, spec: &str, inspect: &Inspector<'_>) -> Result<String, Stop> {
        let (value, sig, parent) = self.root_value(p, inspect)?;
        if is_null(&value) {
            return Ok(String::from("null"));
        }
        if let Some(text) = inspect.string_text(&value) {
            // `nq`: no quotes
            return Ok(if matches!(spec, "nq" | "s" | "sb") { text } else { inspect.describe(&value).text });
        }
        let hex = matches!(spec, "x" | "h" | "X" | "H" | "xb" | "hb" | "Xb" | "Hb");
        match &value {
            Value::I32(v) if hex && !is_char(&sig) => return Ok(hexadecimal(*v as u32 as u64, 8, spec)),
            Value::I64(v) | Value::NativeInt(v) if hex => return Ok(hexadecimal(*v as u64, 16, spec)),
            _ => {}
        }
        // an object or a struct with a ToString of its own says it that way
        if let Some(own) = inspect.own_to_string(&value) {
            return Ok(match self.call_text(p, own, &value, inspect)? {
                Some(text) => format!("{{{text}}}"),
                None => String::from("null"),
            });
        }
        let described = match (&sig, &parent) {
            (Some(sig), _) => inspect.describe_sig(&value, sig),
            (None, Some((parent, name))) => inspect.describe_child(parent, name, &value),
            _ => inspect.describe(&value),
        };
        Ok(described.text)
    }
}

/// `0x0000001f`, as Visual Studio writes `,h`; a `b` leaves the prefix out.
fn hexadecimal(value: u64, digits: usize, spec: &str) -> String {
    let prefix = if spec.ends_with('b') { "" } else { "0x" };
    if spec.starts_with(['X', 'H']) {
        format!("{prefix}{value:0digits$X}")
    } else {
        format!("{prefix}{value:0digits$x}")
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn shape(format: &str) -> String {
        parts(format)
            .iter()
            .map(|p| match p {
                Part::Text(t) => format!("[{t}]"),
                Part::Expr(Ok(_), spec) => format!("<{spec}>"),
                Part::Expr(Err(_), _) => String::from("<!>"),
            })
            .collect()
    }

    #[test]
    fn a_display_string_splits_into_text_and_expressions() {
        assert_eq!(shape("{Name,nq} ({Count})"), "<nq>[ (]<>[)]");
        assert_eq!(shape(r"\{ X = {X}, Y = {Y} }"), "[{ X = ]<>[, Y = ]<>[ }]");
        assert_eq!(shape(r#"{At(1, 2), h}{Flag ? "a,}" : "b"}"#), "<h><>");
        assert_eq!(shape("{} {a b}"), "<!>[ ]<!>");
        assert_eq!(shape("plain"), "[plain]");
        assert_eq!(hexadecimal(31, 8, "h"), "0x0000001f");
        assert_eq!(hexadecimal(31, 8, "Xb"), "0000001F");
    }
}

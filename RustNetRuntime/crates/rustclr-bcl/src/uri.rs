//! `System.Uri`: absolute and relative references, RFC 3986 resolution, and
//! the parts of an address.
//!
//! An object holds two strings, the text it was made from and the normalised
//! absolute form (null for a relative reference). The parts are read out of
//! the second when asked for; nothing else is stored.

use rustclr_core::{ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

use crate::collections::{field, set_field};
#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::{arg, arg_handle, arg_i32, arg_string, string_value};

const ORIGINAL: usize = 0;
const ABSOLUTE: usize = 1;

/// The parts of an absolute address, as slices of its normalised text.
#[derive(Debug, Clone, PartialEq)]
struct Parts {
    scheme: String,
    /// Whether `//` follows the scheme.
    hierarchical: bool,
    user: String,
    host: String,
    port: i32,
    path: String,
    query: String,
    fragment: String,
}

fn default_port(scheme: &str) -> i32 {
    match scheme {
        "http" | "ws" => 80,
        "https" | "wss" => 443,
        "ftp" => 21,
        _ => -1,
    }
}

/// Percent-encodes what may not stand in an address as it is.
fn encode(text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    for b in text.bytes() {
        if b <= b' ' || b >= 0x7f || b"\"<>\\^`{|}".contains(&b) {
            out.push_str(&format!("%{b:02X}"));
        } else {
            out.push(b as char);
        }
    }
    out
}

/// Resolves `.` and `..` segments.
fn without_dots(path: &str) -> String {
    let mut kept: Vec<&str> = Vec::new();
    let mut segments = path.split('/').peekable();
    while let Some(segment) = segments.next() {
        let last = segments.peek().is_none();
        match segment {
            "." | ".." => {
                if segment == ".." && kept.len() > 1 {
                    kept.pop();
                }
                if last {
                    kept.push("");
                }
            }
            other => kept.push(other),
        }
    }
    kept.join("/")
}

fn scheme_of(text: &str) -> Option<&str> {
    let colon = text.find(':')?;
    let scheme = &text[..colon];
    let mut bytes = scheme.bytes();
    let first = bytes.next()?;
    // `C:\file` is a drive, which no browser or board has.
    (scheme.len() > 1 && first.is_ascii_alphabetic() && bytes.all(|b| b.is_ascii_alphanumeric() || b"+-.".contains(&b))).then_some(scheme)
}

fn parse(text: &str) -> Option<Parts> {
    let text = text.trim();
    let scheme = scheme_of(text)?;
    let rest = &text[scheme.len() + 1..];
    let scheme = scheme.to_ascii_lowercase();
    let (rest, fragment) = match rest.find('#') {
        Some(n) => (&rest[..n], encode(&rest[n..])),
        None => (rest, String::new()),
    };
    let (rest, query) = match rest.find('?') {
        Some(n) => (&rest[..n], encode(&rest[n..])),
        None => (rest, String::new()),
    };
    let Some(after) = rest.strip_prefix("//") else {
        if default_port(&scheme) > 0 || rest.is_empty() {
            return None;
        }
        let (user, host, port) = (String::new(), String::new(), -1);
        return Some(Parts { scheme, hierarchical: false, user, host, port, path: encode(rest), query, fragment });
    };
    let (authority, path) = match after.find('/') {
        Some(n) => (&after[..n], &after[n..]),
        None => (after, "/"),
    };
    let (user, address) = match authority.rfind('@') {
        Some(n) => (&authority[..n], &authority[n + 1..]),
        None => ("", authority),
    };
    let colon = address.rfind(':').filter(|n| !address[*n..].contains(']'));
    let (host, port) = match colon {
        Some(n) if address[n + 1..].is_empty() => (&address[..n], default_port(&scheme)),
        Some(n) => (&address[..n], address[n + 1..].parse::<u16>().ok()? as i32),
        None => (address, default_port(&scheme)),
    };
    if host.is_empty() && scheme != "file" {
        return None;
    }
    if host.contains([' ', '"', '<', '>', '%', '\\', '^', '|']) {
        return None;
    }
    Some(Parts {
        hierarchical: true,
        user: encode(user),
        host: host.to_lowercase(),
        port,
        path: without_dots(&encode(path)),
        query,
        fragment,
        scheme,
    })
}

impl Parts {
    fn authority(&self) -> String {
        if self.port < 0 || self.port == default_port(&self.scheme) {
            self.host.clone()
        } else {
            format!("{}:{}", self.host, self.port)
        }
    }

    fn text(&self) -> String {
        let mut out = format!("{}:", self.scheme);
        if self.hierarchical {
            out.push_str("//");
            if !self.user.is_empty() {
                out.push_str(&self.user);
                out.push('@');
            }
            out.push_str(&self.authority());
        }
        out.push_str(&self.path);
        out.push_str(&self.query);
        out.push_str(&self.fragment);
        out
    }

    /// RFC 3986, 5.2.
    fn resolve(&self, reference: &str) -> Option<Parts> {
        let reference = reference.trim();
        if scheme_of(reference).is_some() {
            return parse(reference);
        }
        if reference.starts_with("//") {
            return parse(&format!("{}:{reference}", self.scheme));
        }
        let mut out = self.clone();
        let (rest, fragment) = match reference.find('#') {
            Some(n) => (&reference[..n], encode(&reference[n..])),
            None => (reference, String::new()),
        };
        out.fragment = fragment;
        let (path, query) = match rest.find('?') {
            Some(n) => (&rest[..n], Some(encode(&rest[n..]))),
            None => (rest, None),
        };
        if path.is_empty() {
            if let Some(query) = query {
                out.query = query;
            }
            return Some(out);
        }
        out.query = query.unwrap_or_default();
        let path = encode(path);
        out.path = if path.starts_with('/') {
            without_dots(&path)
        } else {
            let folder = self.path.rfind('/').map(|n| &self.path[..=n]).unwrap_or("/");
            without_dots(&format!("{folder}{path}"))
        };
        Some(out)
    }
}

/// `ToString()`: escapes that can be read without changing the meaning are.
fn readable(text: &str) -> String {
    let bytes = text.as_bytes();
    let mut out: Vec<u8> = Vec::with_capacity(bytes.len());
    let mut n = 0;
    while n < bytes.len() {
        let decoded = (bytes[n] == b'%').then(|| text.get(n + 1..n + 3)).flatten().and_then(|h| u8::from_str_radix(h, 16).ok());
        match decoded {
            Some(b) if b >= b' ' && b != 0x7f && !b"%/\\?#@:;=&+,$!*'()[]".contains(&b) => {
                out.push(b);
                n += 3;
            }
            _ => {
                out.push(bytes[n]);
                n += 1;
            }
        }
    }
    String::from_utf8(out).unwrap_or_else(|_| text.into())
}

// -- natives -------------------------------------------------------------------

fn failure(message: &str) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::Managed("System.UriFormatException".into()), message)
}

fn text_in(i: &Interpreter, this: Handle, slot: usize) -> Option<String> {
    field(i, this, slot).as_handle().filter(|h| !h.is_null()).and_then(|h| i.string_value(h))
}

fn fill(i: &mut Interpreter, this: Handle, original: &str, absolute: Option<&Parts>) {
    let text = string_value(i, original);
    set_field(i, this, ORIGINAL, text);
    let text = match absolute {
        Some(p) => string_value(i, &p.text()),
        None => Value::Null,
    };
    set_field(i, this, ABSOLUTE, text);
}

/// What `text` is under a `UriKind`; the error is .NET's message.
fn read(text: &str, kind: i32) -> Result<Option<Parts>, &'static str> {
    let parsed = parse(text);
    match kind {
        1 => match parsed {
            Some(p) => Ok(Some(p)),
            None if text.trim().is_empty() => Err("Invalid URI: The URI is empty."),
            None if scheme_of(text.trim()).is_some() => Err("Invalid URI: The hostname could not be parsed."),
            None => Err("Invalid URI: The format of the URI could not be determined."),
        },
        2 if parsed.is_some() => Err("A relative URI cannot be created because the 'uriString' parameter represents an absolute URI."),
        2 => Ok(None),
        _ if parsed.is_none() && scheme_of(text.trim()).is_some_and(|s| default_port(&s.to_ascii_lowercase()) > 0) => {
            Err("Invalid URI: The hostname could not be parsed.")
        }
        _ => Ok(parsed),
    }
}

fn parts(i: &mut Interpreter, a: &[Value]) -> ExecResult<Parts> {
    let this = arg_handle(i, a, 0)?;
    text_in(i, this, ABSOLUTE).as_deref().and_then(parse).ok_or_else(|| {
        ExecutionError::exception(ClrExceptionKind::InvalidOperation, "This operation is not supported for a relative URI.")
    })
}

fn give(i: &mut Interpreter, text: &str) -> ExecResult<Option<Value>> {
    Ok(Some(string_value(i, text)))
}

fn new_uri(i: &mut Interpreter, original: &str, absolute: Option<&Parts>) -> Value {
    let Some(ty) = i.loader.registry.find_type_by_name("System.Uri") else { return Value::Null };
    let made = i.alloc_object(ty);
    fill(i, made, original, absolute);
    Value::Obj(made)
}

/// The text a second `Uri` or `string` argument gives.
fn reference(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<String> {
    let h = arg_handle(i, a, n)?;
    Ok(match i.string_value(h) {
        Some(s) => s,
        None => text_in(i, h, ABSOLUTE).or_else(|| text_in(i, h, ORIGINAL)).unwrap_or_default(),
    })
}

fn same(i: &mut Interpreter, a: &[Value]) -> ExecResult<bool> {
    let handles = [arg(i, a, 0)?, arg(i, a, 1)?].map(|v| v.as_handle().filter(|h| !h.is_null()));
    let [Some(x), Some(y)] = handles else { return Ok(handles[0].is_none() && handles[1].is_none()) };
    if i.type_of(x) != i.type_of(y) {
        return Ok(false);
    }
    Ok(identity(i, x) == identity(i, y))
}

/// What `ToString()` answers.
pub(crate) fn text(i: &Interpreter, this: Handle) -> String {
    match text_in(i, this, ABSOLUTE) {
        Some(absolute) => readable(&absolute),
        None => text_in(i, this, ORIGINAL).unwrap_or_default(),
    }
}

/// What two equal addresses share: everything but the fragment.
pub(crate) fn identity(i: &Interpreter, this: Handle) -> String {
    let text = text_in(i, this, ABSOLUTE).or_else(|| text_in(i, this, ORIGINAL)).unwrap_or_default();
    text.split('#').next().unwrap_or_default().to_string()
}

pub(crate) fn register(interp: &mut Interpreter) {
    interp.register_native("System.Uri::.ctor(string)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let text = arg_string(i, a, 1)?;
        let parsed = read(&text, 1).map_err(failure)?;
        fill(i, this, &text, parsed.as_ref());
        Ok(None)
    });
    // (string, UriKind), (Uri, string) and (Uri, Uri).
    interp.register_native("System.Uri::.ctor/2", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let first = arg_handle(i, a, 1)?;
        if let Some(text) = i.string_value(first) {
            let kind = arg_i32(i, a, 2)?;
            let parsed = read(&text, kind).map_err(failure)?;
            fill(i, this, &text, parsed.as_ref());
            return Ok(None);
        }
        let base = parts(i, &a[1..])?;
        let second = reference(i, a, 2)?;
        let joined = base.resolve(&second).ok_or_else(|| failure("Invalid URI: The hostname could not be parsed."))?;
        fill(i, this, &joined.text(), Some(&joined));
        Ok(None)
    });
    // (string, UriKind, out Uri), (Uri, string, out Uri) and (Uri, Uri, out Uri).
    interp.register_native("System.Uri::TryCreate/3", |i, a| {
        let first = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null());
        let made = match first {
            None => Value::Null,
            Some(h) => match i.string_value(h) {
                Some(text) => {
                    let kind = arg_i32(i, a, 1)?;
                    match read(&text, kind) {
                        Ok(parsed) => new_uri(i, &text, parsed.as_ref()),
                        Err(_) => Value::Null,
                    }
                }
                None => {
                    let second = reference(i, a, 1)?;
                    match parts(i, a).ok().and_then(|base| base.resolve(&second)) {
                        Some(joined) => new_uri(i, &joined.text(), Some(&joined)),
                        None => Value::Null,
                    }
                }
            },
        };
        let ok = !made.is_null();
        crate::numerics::write_out_param(i, a, 2, made)?;
        Ok(Some(Value::I32(ok as i32)))
    });
    interp.register_native("System.Uri::IsWellFormedUriString/2", |i, a| {
        let text = arg_string(i, a, 0)?;
        let kind = arg_i32(i, a, 1)?;
        let fine = encode(&text) == text && read(&text, kind).is_ok();
        Ok(Some(Value::I32(fine as i32)))
    });
    interp.register_native("System.Uri::CheckSchemeName(string)", |i, a| {
        let text = format!("{}:", arg_string(i, a, 0)?);
        Ok(Some(Value::I32(scheme_of(&text).is_some() as i32)))
    });

    interp.register_native("System.Uri::get_IsAbsoluteUri()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(Value::I32(text_in(i, this, ABSOLUTE).is_some() as i32)))
    });
    interp.register_native("System.Uri::get_OriginalString()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(field(i, this, ORIGINAL)))
    });
    interp.register_native("System.Uri::ToString()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let shown = text(i, this);
        give(i, &shown)
    });
    interp.register_native("System.Uri::get_AbsoluteUri()", |i, a| {
        let p = parts(i, a)?;
        give(i, &p.text())
    });
    interp.register_native("System.Uri::get_Scheme()", |i, a| {
        let p = parts(i, a)?;
        give(i, &p.scheme)
    });
    for name in ["System.Uri::get_Host()", "System.Uri::get_DnsSafeHost()", "System.Uri::get_IdnHost()"] {
        interp.register_native(name, |i, a| {
            let p = parts(i, a)?;
            give(i, &p.host)
        });
    }
    interp.register_native("System.Uri::get_Port()", |i, a| Ok(Some(Value::I32(parts(i, a)?.port))));
    interp.register_native("System.Uri::get_IsDefaultPort()", |i, a| {
        let p = parts(i, a)?;
        Ok(Some(Value::I32((p.port == default_port(&p.scheme)) as i32)))
    });
    interp.register_native("System.Uri::get_IsLoopback()", |i, a| {
        let p = parts(i, a)?;
        Ok(Some(Value::I32(matches!(p.host.as_str(), "localhost" | "127.0.0.1" | "[::1]" | "") as i32)))
    });
    interp.register_native("System.Uri::get_IsFile()", |i, a| Ok(Some(Value::I32((parts(i, a)?.scheme == "file") as i32))));
    interp.register_native("System.Uri::get_Authority()", |i, a| {
        let p = parts(i, a)?;
        give(i, &p.authority())
    });
    interp.register_native("System.Uri::get_UserInfo()", |i, a| {
        let p = parts(i, a)?;
        give(i, &p.user)
    });
    interp.register_native("System.Uri::get_AbsolutePath()", |i, a| {
        let p = parts(i, a)?;
        give(i, &p.path)
    });
    interp.register_native("System.Uri::get_LocalPath()", |i, a| {
        let p = parts(i, a)?;
        give(i, &readable(&p.path))
    });
    interp.register_native("System.Uri::get_Query()", |i, a| {
        let p = parts(i, a)?;
        give(i, &p.query)
    });
    interp.register_native("System.Uri::get_Fragment()", |i, a| {
        let p = parts(i, a)?;
        give(i, &p.fragment)
    });
    interp.register_native("System.Uri::get_PathAndQuery()", |i, a| {
        let p = parts(i, a)?;
        give(i, &format!("{}{}", p.path, p.query))
    });
    interp.register_native("System.Uri::get_Segments()", |i, a| {
        let p = parts(i, a)?;
        let segments: Vec<String> = p.path.split_inclusive('/').map(String::from).collect();
        Ok(Some(Value::Obj(crate::support::string_array(i, &segments))))
    });
    // `GetLeftPart(UriPartial)`: scheme, authority, path or query.
    interp.register_native("System.Uri::GetLeftPart/1", |i, a| {
        let p = parts(i, a)?;
        let part = arg_i32(i, a, 1)?;
        let mut text = format!("{}:{}", p.scheme, if p.hierarchical { "//" } else { "" });
        if part >= 1 {
            text.push_str(&p.authority());
        }
        if part >= 2 {
            text.push_str(&p.path);
        }
        if part >= 3 {
            text.push_str(&p.query);
        }
        give(i, &text)
    });
    interp.register_native("System.Uri::MakeRelativeUri/1", |i, a| {
        let (from, to) = (parts(i, a)?, parts(i, &a[1..])?);
        if from.scheme != to.scheme || from.authority() != to.authority() {
            return Ok(Some(new_uri(i, &to.text(), Some(&to))));
        }
        let (mut base, target): (Vec<&str>, Vec<&str>) = (from.path.split('/').collect(), to.path.split('/').collect());
        base.pop();
        let shared = base.iter().zip(&target[..target.len() - 1]).take_while(|(x, y)| x == y).count();
        let mut text = "../".repeat(base.len() - shared);
        text.push_str(&target[shared..].join("/"));
        if text.is_empty() && from.path != to.path {
            text.push_str("./");
        }
        text.push_str(&to.query);
        text.push_str(&to.fragment);
        Ok(Some(new_uri(i, &text, None)))
    });

    for name in ["System.Uri::op_Equality/2", "System.Uri::Equals(object)", "System.Uri::Equals/1"] {
        interp.register_native(name, |i, a| Ok(Some(Value::I32(same(i, a)? as i32))));
    }
    interp.register_native("System.Uri::op_Inequality/2", |i, a| Ok(Some(Value::I32(!same(i, a)? as i32))));
    interp.register_native("System.Uri::GetHashCode()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        Ok(Some(Value::I32(crate::strings::string_hash(&identity(i, this)))))
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    fn normal(text: &str) -> Option<String> {
        parse(text).map(|p| p.text())
    }

    #[test]
    fn addresses_are_normalised() {
        assert_eq!(normal("HTTPS://Example.COM").as_deref(), Some("https://example.com/"));
        assert_eq!(normal("http://a:80/b/../c?x=1 2#é").as_deref(), Some("http://a/c?x=1%202#%C3%A9"));
        assert_eq!(normal("http://u:p@h:8080/a/./b/").as_deref(), Some("http://u:p@h:8080/a/b/"));
        assert_eq!(normal("mailto:a@b.c").as_deref(), Some("mailto:a@b.c"));
        assert_eq!(normal("/relative"), None);
        assert_eq!(normal("http://"), None);
        assert_eq!(normal("http://h:99999/"), None);
        assert_eq!(normal("http://[::1]:5000/x").as_deref(), Some("http://[::1]:5000/x"));
    }

    #[test]
    fn references_resolve_as_in_rfc_3986() {
        let base = parse("http://a/b/c/d;p?q").unwrap();
        for (reference, expected) in [
            ("g", "http://a/b/c/g"),
            ("./g", "http://a/b/c/g"),
            ("g/", "http://a/b/c/g/"),
            ("/g", "http://a/g"),
            ("//g", "http://g/"),
            ("?y", "http://a/b/c/d;p?y"),
            ("g?y", "http://a/b/c/g?y"),
            ("#s", "http://a/b/c/d;p?q#s"),
            ("g;x=1/../y", "http://a/b/c/y"),
            ("", "http://a/b/c/d;p?q"),
            (".", "http://a/b/c/"),
            ("..", "http://a/b/"),
            ("../g", "http://a/b/g"),
            ("../../../g", "http://a/g"),
            ("https://x/y", "https://x/y"),
        ] {
            assert_eq!(base.resolve(reference).map(|p| p.text()).as_deref(), Some(expected), "{reference}");
        }
    }
}

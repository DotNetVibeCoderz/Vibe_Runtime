//! `Parse` and `TryParse` of every built-in number: one reader that follows
//! .NET's `Number.TryParseNumber` step by step, so what a `NumberStyles` lets
//! through is what it lets through there.

use crate::culture::{self, Numbers};
use crate::decimal::Dec;
use crate::support::*;
use rustclr_core::{ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Value};

#[allow(unused_imports)]
use crate::prelude::*;

const LEADING_WHITE: i32 = 1;
const TRAILING_WHITE: i32 = 2;
const LEADING_SIGN: i32 = 4;
const TRAILING_SIGN: i32 = 8;
const PARENTHESES: i32 = 16;
const DECIMAL_POINT: i32 = 32;
const THOUSANDS: i32 = 64;
const EXPONENT: i32 = 128;
const CURRENCY: i32 = 256;
const HEX: i32 = 512;
const BINARY: i32 = 1024;
/// What the overloads without styles use.
const INTEGER: i32 = LEADING_WHITE | TRAILING_WHITE | LEADING_SIGN;
const FLOAT: i32 = INTEGER | DECIMAL_POINT | EXPONENT | THOUSANDS;
const NUMBER: i32 = INTEGER | TRAILING_SIGN | DECIMAL_POINT | THOUSANDS;

/// A number as it was written: `digits` with the point after the first `scale`.
#[derive(Debug, PartialEq)]
pub(crate) struct Written {
    pub negative: bool,
    /// No zeros in front.
    pub digits: String,
    pub scale: i32,
}

/// Why a text is no such number.
#[derive(Debug, Clone, Copy, PartialEq)]
pub(crate) enum Bad {
    Format,
    Overflow,
}

struct Symbols<'a> {
    decimal: &'a str,
    group: &'a str,
    negative: &'a str,
    positive: &'a str,
    currency: &'a str,
    currency_decimal: &'a str,
    currency_group: &'a str,
}

impl<'a> Symbols<'a> {
    fn of(numbers: Option<&'a Numbers>) -> Symbols<'a> {
        match numbers {
            Some(n) => {
                let [group, currency, currency_decimal, currency_group] = n.typed_symbols();
                Symbols { decimal: n.decimal(), group, negative: n.negative(), positive: n.positive(), currency, currency_decimal, currency_group }
            }
            None => Symbols { decimal: ".", group: ",", negative: "-", positive: "+", currency: "\u{a4}", currency_decimal: ".", currency_group: "," },
        }
    }
}

fn white(c: char) -> bool {
    matches!(c, ' ' | '\t'..='\r')
}

/// `text` after `symbol`. Nobody types a no-break space.
fn after<'t>(text: &'t str, symbol: &str) -> Option<&'t str> {
    if symbol.is_empty() {
        return None;
    }
    let mut rest = text.chars();
    for s in symbol.chars() {
        let c = rest.next()?;
        if c != s && !(matches!(s, '\u{a0}' | '\u{202f}') && c == ' ') {
            return None;
        }
    }
    Some(rest.as_str())
}

/// Reads all of `text`. `zeros` keeps the ones at the end, which a `decimal`
/// remembers.
pub(crate) fn read(text: &str, styles: i32, numbers: Option<&Numbers>, zeros: bool) -> Option<Written> {
    let s = Symbols::of(numbers);
    let money = styles & CURRENCY != 0;
    let (decimal, group) = if money { (s.currency_decimal, s.currency_group) } else { (s.decimal, s.group) };
    let minus = |t| after(t, s.negative).or_else(|| after(t, "-"));
    let mut symbol = money.then_some(s.currency);
    let (mut sign, mut open, mut paid, mut negative) = (false, false, false, false);
    let mut p = text;
    loop {
        let c = p.chars().next();
        if c.is_some_and(white) && styles & LEADING_WHITE != 0 && !(sign && !paid) {
            p = &p[1..];
            continue;
        }
        if styles & LEADING_SIGN != 0 && !sign {
            if let Some(rest) = after(p, s.positive) {
                (sign, p) = (true, rest);
                continue;
            }
            if let Some(rest) = minus(p) {
                (sign, negative, p) = (true, true, rest);
                continue;
            }
        }
        if c == Some('(') && styles & PARENTHESES != 0 && !sign {
            (sign, open, negative) = (true, true, true);
            p = &p[1..];
            continue;
        }
        if let Some(rest) = symbol.and_then(|m| after(p, m)) {
            (symbol, paid, p) = (None, true, rest);
            continue;
        }
        break;
    }
    let (mut digits, mut scale) = (String::new(), 0i32);
    let (mut any, mut point) = (false, false);
    loop {
        let c = p.chars().next();
        if let Some(d) = c.filter(char::is_ascii_digit) {
            any = true;
            if d != '0' || !digits.is_empty() {
                digits.push(d);
                scale += !point as i32;
            } else if point {
                scale -= 1;
            }
            p = &p[1..];
            continue;
        }
        let other = |own: &str, plain: &str| after(p, own).or_else(|| if money && !paid { after(p, plain) } else { None });
        if styles & DECIMAL_POINT != 0 && !point {
            if let Some(rest) = other(decimal, s.decimal) {
                (point, p) = (true, rest);
                continue;
            }
        }
        if styles & THOUSANDS != 0 && any && !point {
            if let Some(rest) = other(group, s.group) {
                p = rest;
                continue;
            }
        }
        break;
    }
    if !any {
        return None;
    }
    if styles & EXPONENT != 0 && p.starts_with(['e', 'E']) {
        let rest = &p[1..];
        let (down, rest) = match after(rest, s.positive) {
            Some(r) => (false, r),
            None => minus(rest).map_or((false, rest), |r| (true, r)),
        };
        let written = rest.bytes().take_while(u8::is_ascii_digit).count();
        if written > 0 {
            let e = rest[..written].bytes().fold(0i32, |e, d| (e * 10 + (d - b'0') as i32).min(99_999));
            scale += if down { -e } else { e };
            p = &rest[written..];
        }
    }
    loop {
        let c = p.chars().next();
        if c.is_some_and(white) && styles & TRAILING_WHITE != 0 {
            p = &p[1..];
            continue;
        }
        if styles & TRAILING_SIGN != 0 && !sign {
            if let Some(rest) = after(p, s.positive) {
                (sign, p) = (true, rest);
                continue;
            }
            if let Some(rest) = minus(p) {
                (sign, negative, p) = (true, true, rest);
                continue;
            }
        }
        if c == Some(')') && open {
            open = false;
            p = &p[1..];
            continue;
        }
        if let Some(rest) = symbol.and_then(|m| after(p, m)) {
            (symbol, p) = (None, rest);
            continue;
        }
        break;
    }
    // A buffer filled up with zeros is a number still.
    if open || p.bytes().any(|b| b != 0) {
        return None;
    }
    if !zeros {
        digits.truncate(digits.trim_end_matches('0').len());
        if digits.is_empty() {
            scale = 0;
        }
    }
    Some(Written { negative, digits, scale })
}

/// An integer between `low` and `high`, which takes `bits` bits.
fn integer(text: &str, styles: i32, numbers: Option<&Numbers>, low: i128, high: i128, bits: u32) -> Result<i128, Bad> {
    if styles & (HEX | BINARY) != 0 {
        let base = if styles & HEX != 0 { 4 } else { 1 };
        let mut t = text;
        if styles & LEADING_WHITE != 0 {
            t = t.trim_start_matches(white);
        }
        let count = t.chars().take_while(|c| c.is_digit(1 << base)).count();
        let (digits, rest) = t.split_at(count);
        let rest = if styles & TRAILING_WHITE != 0 { rest.trim_start_matches(white) } else { rest };
        if count == 0 || rest.bytes().any(|b| b != 0) {
            return Err(Bad::Format);
        }
        let digits = digits.trim_start_matches('0');
        if digits.len() as u32 * base > bits {
            return Err(Bad::Overflow);
        }
        let raw = digits.chars().fold(0i128, |v, c| v << base | c.to_digit(1 << base).unwrap_or(0) as i128);
        // A signed type takes the bits: `FF` is an sbyte of -1.
        return Ok(if raw > high { raw - (1i128 << bits) } else { raw });
    }
    // Most are a sign and a few digits.
    let plain = text.strip_prefix('-').filter(|_| numbers.is_none() && styles & LEADING_SIGN != 0);
    let few = plain.unwrap_or(text);
    let value = if (1..=18).contains(&few.len()) && few.bytes().all(|b| b.is_ascii_digit()) {
        let v = few.bytes().fold(0i128, |v, d| v * 10 + (d - b'0') as i128);
        if plain.is_some() { -v } else { v }
    } else {
        let w = read(text, styles, numbers, false).ok_or(Bad::Format)?;
        if w.scale < w.digits.len() as i32 || w.scale > 20 {
            return Err(Bad::Overflow);
        }
        let v = w.digits.bytes().chain(core::iter::repeat_n(b'0', w.scale as usize - w.digits.len())).fold(0i128, |v, d| v * 10 + (d - b'0') as i128);
        if w.negative { -v } else { v }
    };
    if value < low || value > high { Err(Bad::Overflow) } else { Ok(value) }
}

/// A floating-point number, in the text `core` reads, or one of the symbols.
fn real(text: &str, styles: i32, numbers: Option<&Numbers>) -> Option<String> {
    if let Some(w) = read(text, styles, numbers, false) {
        let sign = if w.negative { "-" } else { "" };
        return Some(if w.digits.is_empty() { format!("{sign}0") } else { format!("{sign}{}e{}", w.digits, w.scale - w.digits.len() as i32) });
    }
    let t = text.trim();
    let same = |t: &str, symbol: &str| t.to_lowercase() == symbol.to_lowercase();
    let [nan, infinity, below] = numbers.map_or(["NaN", "Infinity", "-Infinity"], |n| n.no_numbers());
    let s = Symbols::of(numbers);
    let named = |t: &str| -> Option<&'static str> {
        if same(t, infinity) || t == "\u{221e}" {
            Some("inf")
        } else if same(t, nan) {
            Some("NaN")
        } else {
            None
        }
    };
    if same(t, below) || t == "-\u{221e}" {
        return Some("-inf".into());
    }
    let name = named(t).or_else(|| after(t, s.positive).and_then(named)).or_else(|| after(t, "-").or_else(|| after(t, s.negative)).and_then(named).filter(|n| *n == "NaN"));
    name.map(String::from)
}

fn decimal(text: &str, styles: i32, numbers: Option<&Numbers>) -> Result<Dec, Bad> {
    let w = read(text, styles, numbers, true).ok_or(Bad::Format)?;
    let sign = if w.negative { "-" } else { "" };
    let digits = if w.digits.is_empty() { "0" } else { &w.digits };
    let places = w.scale - w.digits.len() as i32;
    Dec::parse(&format!("{sign}{digits}E{places}")).ok_or(Bad::Overflow)
}

/// The integer type `name`: its limits, its size, and what the error calls it.
fn limits(name: &str) -> Option<(i128, i128, u32, &'static str)> {
    let signed = |bits: u32| (-(1i128 << (bits - 1)), (1i128 << (bits - 1)) - 1, bits);
    let unsigned = |bits: u32| (0, (1i128 << bits) - 1, bits);
    let ((low, high, bits), called) = match name {
        "System.SByte" => (signed(8), "a signed byte"),
        "System.Byte" => (unsigned(8), "an unsigned byte"),
        "System.Int16" => (signed(16), "an Int16"),
        "System.UInt16" => (unsigned(16), "a UInt16"),
        "System.Int32" => (signed(32), "an Int32"),
        "System.UInt32" => (unsigned(32), "a UInt32"),
        "System.Int64" => (signed(64), "an Int64"),
        "System.UInt64" => (unsigned(64), "a UInt64"),
        _ => return None,
    };
    Some((low, high, bits, called))
}

/// `text` as a `name`, in the culture in force.
fn parse_as(i: &Interpreter, name: &str, text: &str, styles: i32) -> Result<Value, Bad> {
    let culture = culture::numbers();
    let numbers = culture.as_deref();
    if let Some((low, high, bits, _)) = limits(name) {
        let v = integer(text, styles, numbers, low, high, bits)?;
        return Ok(if bits == 64 { Value::I64(v as i64) } else { Value::I32(v as i64 as i32) });
    }
    if name == "System.Decimal" {
        return decimal(text, styles, numbers).map(|d| crate::decimal::encode(i, d));
    }
    let read = real(text, styles, numbers).ok_or(Bad::Format)?;
    let v = if name == "System.Single" { read.parse::<f32>().map(f64::from) } else { read.parse::<f64>() };
    v.map(Value::F).map_err(|_| Bad::Format)
}

/// What the overloads of `name` without styles let through.
fn usual(name: &str) -> i32 {
    match name {
        "System.Single" | "System.Double" => FLOAT,
        "System.Decimal" => NUMBER,
        _ => INTEGER,
    }
}

fn argument(message: &str) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::Argument, message)
}

/// The styles among the arguments: an enum arrives as an `int`.
fn styles(i: &mut Interpreter, a: &[Value], name: &str) -> ExecResult<i32> {
    let given = match a.get(1).map(|_| arg(i, a, 1)) {
        Some(Ok(Value::I32(s))) => s,
        _ => return Ok(usual(name)),
    };
    if given & !0x7FF != 0 {
        return Err(argument("An undefined NumberStyles value is being used. (Parameter 'style')"));
    }
    if given & (HEX | BINARY) != 0 {
        if limits(name).is_none() {
            return Err(argument("The number styles AllowHexSpecifier and AllowBinarySpecifier are not supported on floating point data types. (Parameter 'style')"));
        }
        if given & !(HEX | LEADING_WHITE | TRAILING_WHITE) != 0 && given & !(BINARY | LEADING_WHITE | TRAILING_WHITE) != 0 {
            return Err(argument("With the AllowHexSpecifier or AllowBinarySpecifier bit set in the enum bit field, the only other valid bits that can be combined into the enum value must be AllowLeadingWhite and AllowTrailingWhite. (Parameter 'style')"));
        }
    }
    Ok(given)
}

pub(crate) fn failed(name: &str, text: &str, why: Bad) -> ExecutionError {
    match why {
        Bad::Format => bad_format(text),
        Bad::Overflow => {
            let called = limits(name).map_or("a Decimal", |l| l.3);
            ExecutionError::exception(ClrExceptionKind::Overflow, &format!("Value was either too large or too small for {called}."))
        }
    }
}

fn is_null(i: &mut Interpreter, a: &[Value]) -> ExecResult<bool> {
    Ok(arg(i, a, 0)?.is_null())
}

/// `Parse` in every shape.
fn parse(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let name = crate::numerics::declaring_name(i);
    let styles = styles(i, a, &name)?;
    if is_null(i, a)? {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 's')"));
    }
    let text = crate::numerics::text_arg(i, a, 0)?;
    let _culture = culture::scope(i, a);
    parse_as(i, &name, &text, styles).map(Some).map_err(|why| failed(&name, &text, why))
}

/// `TryParse` in every shape; the out parameter is always the last argument.
fn try_parse(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let name = crate::numerics::declaring_name(i);
    let styles = if a.len() == 4 { styles(i, a, &name)? } else { usual(&name) };
    let parsed = if is_null(i, a)? {
        None
    } else {
        let text = crate::numerics::text_arg(i, a, 0)?;
        let _culture = culture::scope(i, a);
        parse_as(i, &name, &text, styles).ok()
    };
    let ok = parsed.is_some();
    let v = parsed.unwrap_or_else(|| nothing(i, &name));
    crate::numerics::write_out_param(i, a, a.len() - 1, v)?;
    Ok(Some(Value::I32(ok as i32)))
}

/// `Convert.ToInt32(text)`: what `Parse` says, in the culture in force.
pub(crate) fn converted(i: &mut Interpreter, name: &str, text: &str) -> ExecResult<Option<Value>> {
    parse_as(i, name, text, usual(name)).map(Some).map_err(|why| failed(name, text, why))
}

fn convert(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let member = i.current_native_method().map(|m| i.loader.registry.method(m).name.clone()).unwrap_or_default();
    let name = format!("System.{}", member.trim_start_matches("To"));
    // Nothing converts to nothing.
    if is_null(i, a)? {
        return Ok(Some(nothing(i, &name)));
    }
    let text = crate::numerics::text_arg(i, a, 0)?;
    let _culture = culture::scope(i, a);
    converted(i, &name, &text)
}

fn nothing(i: &Interpreter, name: &str) -> Value {
    match name {
        "System.Single" | "System.Double" => Value::F(0.0),
        "System.Decimal" => crate::decimal::encode(i, Dec::ZERO),
        "System.Int64" | "System.UInt64" => Value::I64(0),
        _ => Value::I32(0),
    }
}

pub fn register(interp: &mut Interpreter) {
    for ty in ["SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Single", "Double", "Decimal"] {
        for member in ["Parse/1", "Parse/2", "Parse/3"] {
            interp.register_native(format!("System.{ty}::{member}"), parse);
        }
        for member in ["TryParse/2", "TryParse/3", "TryParse/4"] {
            interp.register_native(format!("System.{ty}::{member}"), try_parse);
        }
        for given in ["string", "string,System.IFormatProvider"] {
            interp.register_native(format!("System.Convert::To{ty}({given})"), convert);
        }
    }
    // The digits of a longer number: the sign, then where the point is, then
    // the digits. Nothing when it is none.
    interp.register_native("System.Numerics.BigInteger::Written/3", |i, a| {
        let text = crate::numerics::text_arg(i, a, 0)?;
        let styles = arg_i32(i, a, 1)?;
        let _culture = culture::scope(i, &a[1..]);
        let culture = culture::numbers();
        Ok(Some(match read(&text, styles, culture.as_deref(), false) {
            Some(w) => string_value(i, &format!("{}{} {}", if w.negative { '-' } else { '+' }, w.scale, w.digits)),
            None => Value::Null,
        }))
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    fn int(text: &str, styles: i32) -> Result<i128, Bad> {
        integer(text, styles, None, i32::MIN as i128, i32::MAX as i128, 32)
    }

    #[test]
    fn styles_let_through_what_they_name() {
        assert_eq!(int(" -12 ", INTEGER), Ok(-12));
        assert_eq!(int(" 12", 0), Err(Bad::Format));
        assert_eq!(int("1,000", INTEGER), Err(Bad::Format));
        assert_eq!(int("1,000", NUMBER), Ok(1000));
        assert_eq!(int("12-", NUMBER), Ok(-12));
        assert_eq!(int("(12)", 0x1FF), Ok(-12));
        assert_eq!(int("(12", 0x1FF), Err(Bad::Format));
        assert_eq!(int("1.0", NUMBER), Ok(1));
        assert_eq!(int("1.5", NUMBER), Err(Bad::Overflow));
        assert_eq!(int("1.5e1", FLOAT), Ok(15));
        assert_eq!(int("\u{a4}12", 0x1FF), Ok(12));
        assert_eq!(int("4000000000", INTEGER), Err(Bad::Overflow));
        assert_eq!(int("+-1", INTEGER), Err(Bad::Format));
        assert_eq!(int("1e", FLOAT), Err(Bad::Format));
        assert_eq!(int("7\0\0", INTEGER), Ok(7));
    }

    #[test]
    fn hexadecimal_and_binary_are_bits() {
        assert_eq!(int("FFFFFFFF", HEX), Ok(-1));
        assert_eq!(int("0000000FF", HEX), Ok(255));
        assert_eq!(int("1FFFFFFFF", HEX), Err(Bad::Overflow));
        assert_eq!(int("0x1", HEX), Err(Bad::Format));
        assert_eq!(int(" 101 ", BINARY | 3), Ok(5));
        assert_eq!(int("102", BINARY), Err(Bad::Format));
    }

    #[test]
    fn reals_and_their_symbols() {
        let read = |t: &str| real(t, FLOAT, None).map(|s| s.parse::<f64>().unwrap());
        assert_eq!(read("1,234.5e-2"), Some(12.345));
        assert_eq!(read(" -Infinity "), Some(f64::NEG_INFINITY));
        assert!(read("-nan").is_some_and(f64::is_nan));
        assert_eq!(read(".5"), Some(0.5));
        assert_eq!(read("5."), Some(5.0));
        assert_eq!(read("."), None);
        assert_eq!(read("1e400"), Some(f64::INFINITY));
        assert!(read("-0").is_some_and(|z| z.is_sign_negative()));
    }

    #[test]
    fn a_decimal_remembers_its_zeros() {
        let read = |t: &str| decimal(t, NUMBER, None).map(|d| d.plain());
        assert_eq!(read("1.50"), Ok("1.50".into()));
        assert_eq!(read("0.000"), Ok("0.000".into()));
        assert_eq!(read("00012"), Ok("12".into()));
        assert_eq!(read("99999999999999999999999999999999"), Err(Bad::Overflow));
    }
}

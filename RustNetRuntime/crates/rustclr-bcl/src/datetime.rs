//! `System.DateTime`.
//!
//! One 64-bit slot holding the ticks and the `Kind`: `ticks * 3 + kind`, see
//! [`format::encode_date`]. .NET keeps the kind in the top two bits instead;
//! here collections and `OrderBy` compare the slot without knowing its type,
//! and this way a later moment is always a larger number, whatever the kinds.

use crate::extras::{checked_date, construct_with, host_offset_ticks, k, now_ticks, out_range, param_type_name, store_out};
use crate::format::{self, decode_date, encode_date, LOCAL, TICKS_PER_DAY, TICKS_PER_HOUR, TICKS_PER_MINUTE, TICKS_PER_MS, TICKS_PER_SECOND, UNSPECIFIED, UTC};
use crate::support::*;
use rustclr_core::{ClrExceptionKind, ExecResult, ExecutionError, Interpreter, NativeFn, Value};

#[allow(unused_imports)]
use crate::prelude::*;

const MAX_TICKS: i64 = 3_155_378_975_999_999_999;

/// `DateTimeStyles`.
const ADJUST_TO_UNIVERSAL: i32 = 16;
const ASSUME_LOCAL: i32 = 32;
const ASSUME_UNIVERSAL: i32 = 64;
const ROUNDTRIP_KIND: i32 = 128;

/// The ticks and the kind of argument `n`.
pub(crate) fn date(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<(i64, i64)> {
    Ok(decode_date(arg(i, a, n)?.as_i64().unwrap_or(0)))
}

/// A `DateTime` value, refusing ticks outside years 1 to 9999.
pub(crate) fn date_value(ticks: i64, kind: i64) -> ExecResult<Option<Value>> {
    if !(0..=MAX_TICKS).contains(&ticks) {
        return Err(out_range("The added or subtracted value results in an un-representable DateTime."));
    }
    Ok(Some(Value::I64(encode_date(ticks, kind))))
}

/// How a `DateTime` prints: `K` and `z` name the offset its kind has.
pub(crate) fn text(i: &mut Interpreter, raw: i64, spec: &str) -> String {
    let (ticks, kind) = decode_date(raw);
    let offset = if kind == UTC { 0 } else { i.host.utc_offset_minutes() as i64 };
    format::format_date_kind(ticks, kind, offset, spec)
}

/// Argument 0 moved by `delta` ticks; the kind stays.
fn moved(i: &mut Interpreter, a: &[Value], delta: i64) -> ExecResult<Option<Value>> {
    let (ticks, kind) = date(i, a, 0)?;
    date_value(ticks.saturating_add(delta), kind)
}

fn add_scaled(i: &mut Interpreter, a: &[Value], unit: i64) -> ExecResult<Option<Value>> {
    let amount = arg_f64(i, a, 1)?;
    // The whole part exactly and the rest in ticks, as .NET does.
    let whole = crate::fmath::trunc(amount);
    let rest = (amount - whole) * unit as f64;
    moved(i, a, (whole as i64).saturating_mul(unit).saturating_add(rest as i64))
}

fn part(i: &mut Interpreter, a: &[Value], read: fn(&format::Parts) -> i64) -> ExecResult<Option<Value>> {
    Ok(Some(Value::I32(read(&format::parts(date(i, a, 0)?.0)) as i32)))
}

/// The constructors from calendar parts: six to eight integers (the last two
/// are milliseconds and microseconds), then perhaps a `DateTimeKind`.
fn from_parts(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let count = a.len() - 1;
    let has_kind = param_type_name(i, count - 1).as_deref() == Some("System.DateTimeKind");
    let mut v = [0i64; 8];
    for n in 0..(count - has_kind as usize).min(8) {
        v[n] = arg_i32(i, a, n + 1)? as i64;
    }
    let kind = if has_kind { arg_i32(i, a, count)? as i64 } else { UNSPECIFIED };
    let ticks = checked_date(v[0], v[1], v[2], v[3], v[4], v[5], v[6])?;
    date_value(ticks + v[7] * 10, kind)
}

/// (ticks, kind), or (DateOnly, TimeOnly), whose structs hold a day number and
/// the ticks of a day.
fn from_two(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (first, second) = (arg(i, a, 1)?, arg(i, a, 2)?);
    if let (Value::Struct(day), Value::Struct(time)) = (&first, &second) {
        let read = |fields: &[Value]| fields.first().and_then(|v| v.as_i64()).unwrap_or(0);
        return date_value(read(&day.fields) * TICKS_PER_DAY + read(&time.fields), UNSPECIFIED);
    }
    date_value(first.as_i64().unwrap_or(0), second.as_i64().unwrap_or(0))
}

/// A clock read from text with the offset it named, as the styles want it.
/// Without `RoundtripKind` or `AdjustToUniversal` a moment with an offset is
/// shown in local time.
fn settled(i: &mut Interpreter, clock: i64, offset: Option<i64>, zulu: bool, styles: i32) -> i64 {
    let here = host_offset_ticks(i);
    let utc = match offset {
        Some(minutes) => clock - minutes * TICKS_PER_MINUTE,
        None if styles & ASSUME_UNIVERSAL != 0 => clock,
        None if styles & ASSUME_LOCAL != 0 => {
            if styles & ADJUST_TO_UNIVERSAL == 0 {
                return encode_date(clock, LOCAL);
            }
            clock - here
        }
        None => return encode_date(clock, UNSPECIFIED),
    };
    let universal = styles & ADJUST_TO_UNIVERSAL != 0 || (zulu && styles & ROUNDTRIP_KIND != 0);
    if universal {
        encode_date(utc.clamp(0, MAX_TICKS), UTC)
    } else {
        encode_date((utc + here).clamp(0, MAX_TICKS), LOCAL)
    }
}

fn is_zulu(text: &str) -> bool {
    text.trim_end().ends_with(['Z', 'z'])
}

fn parsed(i: &mut Interpreter, text: &str, styles: i32) -> Option<i64> {
    let (clock, offset) = format::split_offset(text);
    let clock = format::parse_date(clock)?;
    Some(settled(i, clock, offset, is_zulu(text), styles))
}

/// `text` read with argument 1 of `ParseExact`: one format, or the first of
/// several that matches. A time-only format falls on today.
fn parsed_exactly(i: &mut Interpreter, a: &[Value], text: &str, styles: i32) -> ExecResult<Option<i64>> {
    let formats: Vec<String> = match arg(i, a, 1)? {
        Value::Obj(h) => match i.string_value(h) {
            Some(single) => vec![single],
            None => crate::support::array_values(i, h)
                .into_iter()
                .filter_map(|v| v.as_handle().and_then(|s| i.string_value(s)))
                .collect(),
        },
        _ => {
            return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'format')"));
        }
    };
    for format in &formats {
        if let Some(found) = format::parse_exact(text, format) {
            let today = if found.has_date {
                0
            } else {
                let now = now_ticks(i, true);
                now - now.rem_euclid(TICKS_PER_DAY)
            };
            return Ok(Some(settled(i, found.ticks + today, found.offset, is_zulu(text), styles)));
        }
    }
    Ok(None)
}

/// The styles in argument `n`, which is a provider in the shorter overloads.
fn styles(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<i32> {
    Ok(if a.len() > n { arg(i, a, n)?.as_i32().unwrap_or(0) } else { 0 })
}

pub(crate) fn register(interp: &mut Interpreter) {
    let key = |m: &str| k(format!("System.DateTime::{m}"));

    interp.register_native(key(".ctor(long)"), |i, a| {
        construct_with(i, a, |i, a| date_value(arg_i64(i, a, 1)?, UNSPECIFIED))
    });
    interp.register_native(key(".ctor/2"), |i, a| construct_with(i, a, from_two));
    interp.register_native(key(".ctor(int,int,int)"), |i, a| {
        construct_with(i, a, |i, a| {
            let (y, m, d) = (arg_i32(i, a, 1)? as i64, arg_i32(i, a, 2)? as i64, arg_i32(i, a, 3)? as i64);
            date_value(checked_date(y, m, d, 0, 0, 0, 0)?, UNSPECIFIED)
        })
    });
    for name in [".ctor/6", ".ctor/7", ".ctor/8", ".ctor/9"] {
        interp.register_native(key(name), |i, a| construct_with(i, a, from_parts));
    }

    interp.register_native(key("get_Now()"), |i, _| {
        let t = now_ticks(i, true);
        date_value(t, LOCAL)
    });
    interp.register_native(key("get_UtcNow()"), |i, _| {
        let t = now_ticks(i, false);
        date_value(t, UTC)
    });
    interp.register_native(key("get_Today()"), |i, _| {
        let t = now_ticks(i, true);
        date_value(t - t.rem_euclid(TICKS_PER_DAY), LOCAL)
    });
    interp.register_native(key("get_Ticks()"), |i, a| Ok(Some(Value::I64(date(i, a, 0)?.0))));
    interp.register_native(key("get_Kind()"), |i, a| Ok(Some(Value::I32(date(i, a, 0)?.1 as i32))));
    interp.register_native(key("get_Year()"), |i, a| part(i, a, |p| p.year));
    interp.register_native(key("get_Month()"), |i, a| part(i, a, |p| p.month));
    interp.register_native(key("get_Day()"), |i, a| part(i, a, |p| p.day));
    interp.register_native(key("get_Hour()"), |i, a| part(i, a, |p| p.hour));
    interp.register_native(key("get_Minute()"), |i, a| part(i, a, |p| p.minute));
    interp.register_native(key("get_Second()"), |i, a| part(i, a, |p| p.second));
    interp.register_native(key("get_Millisecond()"), |i, a| part(i, a, |p| p.millisecond));
    interp.register_native(key("get_Microsecond()"), |i, a| part(i, a, |p| p.ticks_in_second / 10 % 1000));
    interp.register_native(key("get_DayOfWeek()"), |i, a| part(i, a, |p| p.day_of_week));
    interp.register_native(key("get_DayOfYear()"), |i, a| part(i, a, |p| p.day_of_year));
    interp.register_native(key("get_Date()"), |i, a| {
        let (t, kind) = date(i, a, 0)?;
        date_value(t - t.rem_euclid(TICKS_PER_DAY), kind)
    });
    interp.register_native(key("get_TimeOfDay()"), |i, a| Ok(Some(Value::I64(date(i, a, 0)?.0.rem_euclid(TICKS_PER_DAY)))));

    let scaled: [(&str, NativeFn); 6] = [
        ("AddDays(double)", |i, a| add_scaled(i, a, TICKS_PER_DAY)),
        ("AddHours(double)", |i, a| add_scaled(i, a, TICKS_PER_HOUR)),
        ("AddMinutes(double)", |i, a| add_scaled(i, a, TICKS_PER_MINUTE)),
        ("AddSeconds(double)", |i, a| add_scaled(i, a, TICKS_PER_SECOND)),
        ("AddMilliseconds(double)", |i, a| add_scaled(i, a, TICKS_PER_MS)),
        ("AddMicroseconds(double)", |i, a| add_scaled(i, a, 10)),
    ];
    for (name, f) in scaled {
        interp.register_native(key(name), f);
    }
    for name in ["AddTicks(long)", "Add/1", "op_Addition/2"] {
        interp.register_native(key(name), |i, a| {
            let delta = arg_i64(i, a, 1)?;
            moved(i, a, delta)
        });
    }
    interp.register_native(key("AddMonths(int)"), |i, a| {
        let (t, kind) = date(i, a, 0)?;
        date_value(format::add_months(t, arg_i32(i, a, 1)? as i64), kind)
    });
    interp.register_native(key("AddYears(int)"), |i, a| {
        let (t, kind) = date(i, a, 0)?;
        date_value(format::add_months(t, arg_i32(i, a, 1)? as i64 * 12), kind)
    });
    // Subtract a DateTime → TimeSpan; subtract a TimeSpan → DateTime. Both are
    // a 64-bit slot, so the declared parameter type decides.
    for name in ["Subtract/1", "op_Subtraction/2"] {
        interp.register_native(key(name), |i, a| {
            let has_this = i.current_native_method().is_some_and(|m| i.loader.registry.method(m).signature.has_this);
            if param_type_name(i, if has_this { 0 } else { 1 }).as_deref() == Some("System.TimeSpan") {
                let span = arg_i64(i, a, 1)?;
                return moved(i, a, span.saturating_neg());
            }
            Ok(Some(Value::I64(date(i, a, 0)?.0 - date(i, a, 1)?.0)))
        });
    }
    // Comparisons are on the ticks, whatever the kinds.
    let comparisons: [(&str, NativeFn); 6] = [
        ("op_Equality/2", |i, a| Ok(Some(Value::I32((date(i, a, 0)?.0 == date(i, a, 1)?.0) as i32)))),
        ("op_Inequality/2", |i, a| Ok(Some(Value::I32((date(i, a, 0)?.0 != date(i, a, 1)?.0) as i32)))),
        ("op_LessThan/2", |i, a| Ok(Some(Value::I32((date(i, a, 0)?.0 < date(i, a, 1)?.0) as i32)))),
        ("op_GreaterThan/2", |i, a| Ok(Some(Value::I32((date(i, a, 0)?.0 > date(i, a, 1)?.0) as i32)))),
        ("op_LessThanOrEqual/2", |i, a| Ok(Some(Value::I32((date(i, a, 0)?.0 <= date(i, a, 1)?.0) as i32)))),
        ("op_GreaterThanOrEqual/2", |i, a| Ok(Some(Value::I32((date(i, a, 0)?.0 >= date(i, a, 1)?.0) as i32)))),
    ];
    for (name, f) in comparisons {
        interp.register_native(key(name), f);
    }
    for name in ["CompareTo/1", "Compare/2"] {
        interp.register_native(key(name), |i, a| {
            let other = { let v = arg(i, a, 1)?; crate::extras::unbox_value(i, &v) };
            let other = decode_date(other.as_i64().unwrap_or(0)).0;
            Ok(Some(Value::I32(date(i, a, 0)?.0.cmp(&other) as i32)))
        });
    }
    for name in ["Equals/1", "Equals/2"] {
        interp.register_native(key(name), |i, a| {
            let other = { let v = arg(i, a, 1)?; crate::extras::unbox_value(i, &v) };
            let same = other.as_i64().map(|o| decode_date(o).0) == Some(date(i, a, 0)?.0);
            Ok(Some(Value::I32(same as i32)))
        });
    }
    interp.register_native(key("GetHashCode()"), |i, a| {
        let t = date(i, a, 0)?.0;
        Ok(Some(Value::I32(t as i32 ^ (t >> 32) as i32)))
    });

    interp.register_native(key("ToString()"), |i, a| written(i, a, ""));
    for name in ["ToString(string)", "ToString/1", "ToString/2"] {
        interp.register_native(key(name), |i, a| {
            let spec = arg(i, a, 1)?.as_handle().and_then(|h| i.string_value(h)).unwrap_or_default();
            let _culture = crate::culture::scope(i, a);
            written(i, a, &spec)
        });
    }
    let patterns: [(&str, NativeFn); 4] = [
        ("ToShortDateString()", |i, a| written(i, a, "d")),
        ("ToLongDateString()", |i, a| written(i, a, "D")),
        ("ToShortTimeString()", |i, a| written(i, a, "t")),
        ("ToLongTimeString()", |i, a| written(i, a, "T")),
    ];
    for (name, f) in patterns {
        interp.register_native(key(name), f);
    }

    for name in ["Parse(string)", "Parse/2", "Parse/3"] {
        interp.register_native(key(name), |i, a| {
            let s = crate::extras::parse_text(i, a, 0, false)?;
            let styles = styles(i, a, 2)?;
            let _culture = crate::culture::scope(i, a);
            parsed(i, &s, styles).map(|t| Some(Value::I64(t))).ok_or_else(|| {
                ExecutionError::exception(
                    ClrExceptionKind::Format,
                    format!("String '{s}' was not recognized as a valid DateTime."),
                )
            })
        });
    }
    // ParseExact(string, string | string[], IFormatProvider[, DateTimeStyles]).
    for name in ["ParseExact/3", "ParseExact/4"] {
        interp.register_native(key(name), |i, a| {
            let s = crate::extras::parse_text(i, a, 0, false)?;
            let styles = styles(i, a, 3)?;
            let _culture = crate::culture::scope(i, a);
            parsed_exactly(i, a, &s, styles)?.map(|t| Some(Value::I64(t))).ok_or_else(|| {
                ExecutionError::exception(
                    ClrExceptionKind::Format,
                    format!("String '{s}' was not recognized as a valid DateTime."),
                )
            })
        });
    }
    interp.register_native(key("TryParseExact/5"), |i, a| {
        let s = crate::extras::parse_text(i, a, 0, true)?;
        let styles = styles(i, a, 3)?;
        let _culture = crate::culture::scope(i, a);
        let found = parsed_exactly(i, a, &s, styles)?;
        store_out(i, a, 4, Value::I64(found.unwrap_or(0)))?;
        Ok(Some(Value::I32(found.is_some() as i32)))
    });
    for name in ["TryParse/2", "TryParse/3", "TryParse/4"] {
        interp.register_native(key(name), |i, a| {
            let s = crate::extras::parse_text(i, a, 0, true)?;
            let styles = if a.len() == 4 { styles(i, a, 2)? } else { 0 };
            let _culture = crate::culture::scope(i, a);
            let found = parsed(i, &s, styles);
            store_out(i, a, a.len() - 1, Value::I64(found.unwrap_or(0)))?;
            Ok(Some(Value::I32(found.is_some() as i32)))
        });
    }
    interp.register_native(key("DaysInMonth(int,int)"), |i, a| {
        Ok(Some(Value::I32(format::days_in_month(arg_i32(i, a, 0)? as i64, arg_i32(i, a, 1)? as i64) as i32)))
    });
    interp.register_native(key("IsLeapYear(int)"), |i, a| {
        Ok(Some(Value::I32(format::is_leap(arg_i32(i, a, 0)? as i64) as i32)))
    });
    interp.register_native(key("SpecifyKind/2"), |i, a| {
        let t = date(i, a, 0)?.0;
        date_value(t, arg_i32(i, a, 1)? as i64)
    });
    // An unspecified kind is taken as local here and as UTC below, as in .NET.
    interp.register_native(key("ToUniversalTime()"), |i, a| {
        let (t, kind) = date(i, a, 0)?;
        let offset = if kind == UTC { 0 } else { host_offset_ticks(i) };
        date_value((t - offset).clamp(0, MAX_TICKS), UTC)
    });
    interp.register_native(key("ToLocalTime()"), |i, a| {
        let (t, kind) = date(i, a, 0)?;
        let offset = if kind == LOCAL { 0 } else { host_offset_ticks(i) };
        date_value((t + offset).clamp(0, MAX_TICKS), LOCAL)
    });
}

fn written(i: &mut Interpreter, a: &[Value], spec: &str) -> ExecResult<Option<Value>> {
    let raw = arg(i, a, 0)?.as_i64().unwrap_or(0);
    let shown = text(i, raw, spec);
    Ok(Some(string_value(i, &shown)))
}

//! `System.String`, `System.Char` and `System.Text.StringBuilder`.

use crate::support::*;
use rustclr_core::{ClrObject, ClrString, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

pub fn register(interp: &mut Interpreter) {
    register_empty(interp);
    register_encoding(interp);
    // -- String --------------------------------------------------------------
    // Length and indexing read the stored UTF-16 units in place. Converting the
    // whole string per call made `for (i = 0; i < s.Length; i++) s[i]`
    // quadratic: a 90 KB JSON parse took a minute.
    interp.register_native("System.String::get_Length()", |i, a| {
        let len = match arg(i, a, 0)? {
            Value::Obj(h) if !h.is_null() => i.heap.with::<ClrString, _>(h, |s| s.units.len()).unwrap_or(0),
            _ => return Err(rustclr_core::ExecutionError::null_reference()),
        };
        Ok(Some(Value::I32(len as i32)))
    });

    interp.register_native("System.String::get_Chars(int)", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let index = arg_i32(i, a, 1)?;
        let unit = i
            .heap.with::<ClrString, _>(h, |s| usize::try_from(index).ok().and_then(|n| s.char_at(n))).flatten();
        match unit {
            Some(u) => Ok(Some(Value::I32(u as i32))),
            None => Err(rustclr_core::ExecutionError::index_out_of_range(index as i64, 0)),
        }
    });

    interp.register_native("System.String::GetEnumerator()", |i, a| {
        let text = arg_handle(i, a, 0)?;
        let Some(ty) = i.loader.registry.find_type_by_name("System.CharEnumerator") else { return Ok(Some(Value::Null)) };
        let made = i.alloc_object(ty);
        crate::collections::set_field(i, made, 0, Value::Obj(text));
        crate::collections::set_field(i, made, 1, Value::I32(-1));
        Ok(Some(Value::Obj(made)))
    });
    interp.register_native("System.CharEnumerator::MoveNext()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let text = crate::collections::field_handle(i, this, 0);
        let length = i.heap.with::<ClrString, _>(text, |s| s.units.len()).unwrap_or(0) as i32;
        let next = crate::collections::field(i, this, 1).as_i32().unwrap_or(-1).saturating_add(1).min(length);
        crate::collections::set_field(i, this, 1, Value::I32(next));
        Ok(Some(Value::I32((next < length) as i32)))
    });
    fn current(i: &mut Interpreter, a: &[Value]) -> ExecResult<i32> {
        let this = arg_handle(i, a, 0)?;
        let (text, at) = (crate::collections::field_handle(i, this, 0), crate::collections::field(i, this, 1).as_i32().unwrap_or(-1));
        match usize::try_from(at).ok().and_then(|n| i.heap.with::<ClrString, _>(text, |s| s.char_at(n)).flatten()) {
            Some(unit) => Ok(unit as i32),
            None => Err(crate::collections::invalid_operation(if at < 0 { "Enumeration has not started. Call MoveNext." } else { "Enumeration already finished." })),
        }
    }
    interp.register_native("System.CharEnumerator::get_Current()", |i, a| Ok(Some(Value::I32(current(i, a)?))));
    interp.register_native("System.CharEnumerator::System.Collections.IEnumerator.get_Current()", |i, a| {
        let unit = current(i, a)?;
        let char_type = i.loader.primitive_type(rustclr_core::Primitive::Char);
        Ok(Some(crate::collections::box_for_object(i, Value::I32(unit), Some(char_type))))
    });
    interp.register_native("System.CharEnumerator::Reset()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        crate::collections::set_field(i, this, 1, Value::I32(-1));
        Ok(None)
    });
    interp.register_native("System.CharEnumerator::Dispose()", |_, _| Ok(None));
    interp.register_native("System.CharEnumerator::Clone()", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let (text, at) = (crate::collections::field(i, this, 0), crate::collections::field(i, this, 1));
        let Some(ty) = i.loader.registry.find_type_by_name("System.CharEnumerator") else { return Ok(Some(Value::Null)) };
        let made = i.alloc_object(ty);
        crate::collections::set_field(i, made, 0, text);
        crate::collections::set_field(i, made, 1, at);
        Ok(Some(Value::Obj(made)))
    });

    for key in ["System.String::Concat(string,string)", "System.String::Concat(string,string,string)", "System.String::Concat(string,string,string,string)"] {
        interp.register_native(key, |i, a| {
            let mut units = Vec::new();
            for value in a {
                if let Some(h) = value.as_handle().filter(|h| !h.is_null()) {
                    i.heap.with::<rustclr_core::ClrString, _>(h, |s| units.extend_from_slice(&s.units));
                }
            }
            Ok(Some(Value::Obj(i.alloc_clr_string(rustclr_core::ClrString { units }))))
        });
    }
    // The object overloads are what `"a" + 1` compiles to.
    interp.register_native("System.String::Concat(object,object)", |i, a| {
        let x = arg(i, a, 0)?;
        let y = arg(i, a, 1)?;
        let s = format!("{}{}", display(i, &x), display(i, &y));
        Ok(Some(string_value(i, &s)))
    });
    interp.register_native("System.String::Concat(object,object,object)", |i, a| {
        let mut out = String::new();
        for k in 0..3 {
            let v = arg(i, a, k)?;
            out.push_str(&display(i, &v));
        }
        Ok(Some(string_value(i, &out)))
    });
    interp.register_native("System.String::Concat(string[])", |i, a| {
        let array = arg_handle(i, a, 0)?;
        let parts = array_values(i, array);
        let mut out = String::new();
        for p in parts {
            out.push_str(&display(i, &p));
        }
        Ok(Some(string_value(i, &out)))
    });
    // `string.Concat(a, b, c, d, e)` on .NET 9 and later.
    //
    // The `params string[]` overload is gone from the ref assembly: Roslyn now
    // binds to `params ReadOnlySpan<string>`, builds the arguments into an
    // inline-array buffer and passes a span over it. The declaring type of
    // that parameter is a `TypeSpec` this loader renders as a raw token, so
    // the qualified-name key cannot be written down — the arity key can, and
    // it is tried second for exactly this kind of case.
    //
    // Registered *after* the two typed one-argument overloads above, which are
    // matched first by qualified name, so this only sees the span form.
    interp.register_native("System.String::Concat/1", |i, a| {
        let value = arg(i, a, 0)?;
        // Three shapes reach here, and only the first is new: a
        // `ReadOnlySpan<string>` window (.NET 9 and later), a `string[]`, or a
        // single value. A span is a window rather than an array, so it is read
        // through `spans`, which owns that layout.
        // `Concat<T>(IEnumerable<T>)` and `Concat(IEnumerable<string>)` reach
        // here too, with a list or a LINQ result: those are enumerated, and a
        // `char` element is a character, not its code.
        let element = i
            .current_native_method()
            .and_then(|m| i.loader.registry.method(m).generic_args.first().copied());
        let takes_sequence = element.is_some()
            || i.current_native_method().is_some_and(|m| {
                matches!(
                    i.loader.registry.method(m).signature.params.first().map(|p| p.unwrap_modifiers()),
                    Some(rustclr_core::metadata::TypeSig::GenericInst { .. })
                )
            });
        let mut parts = crate::spans::window_values(i, value.clone());
        if let (None, Value::Obj(h)) = (&parts, &value) {
            let values = if h.is_null() { Vec::new() } else { array_values(i, *h) };
            if !values.is_empty() {
                parts = Some(values);
            } else if takes_sequence && !h.is_null() {
                parts = Some(crate::collections::sequence_values(i, &value)?);
            }
        }
        let as_chars = element.is_some_and(|t| i.loader.registry.ty(t).full_name() == "System.Char");
        // Code units throughout, so a surrogate pair split across two chars
        // joins back into one character.
        let units: Vec<u16> = match parts {
            Some(values) => {
                let mut out = Vec::new();
                for part in values {
                    match (&part, as_chars) {
                        (Value::I32(code), true) => out.push(*code as u16),
                        _ => out.extend(crate::support::display_as(i, &part, element).encode_utf16()),
                    }
                }
                out
            }
            None => display(i, &value).encode_utf16().collect(),
        };
        Ok(Some(Value::Obj(i.alloc_clr_string(rustclr_core::ClrString { units }))))
    });

    interp.register_native("System.String::Concat(object[])", |i, a| {
        let array = arg_handle(i, a, 0)?;
        let parts = array_values(i, array);
        let mut out = String::new();
        for p in parts {
            out.push_str(&display(i, &p));
        }
        Ok(Some(string_value(i, &out)))
    });

    // Substrings copy only the slice they return.
    interp.register_native("System.String::Substring(int)", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let start = arg_i32(i, a, 1)?;
        let slice = i.heap.with::<ClrString, _>(h, |s| {
            (start >= 0 && start as usize <= s.units.len()).then(|| s.units[start as usize..].to_vec())
        });
        match slice.flatten() {
            Some(units) => Ok(Some(Value::Obj(i.alloc_clr_string(ClrString { units })))),
            None => Err(out_of_range("startIndex")),
        }
    });
    interp.register_native("System.String::Substring(int,int)", |i, a| {
        let h = arg_handle(i, a, 0)?;
        let start = arg_i32(i, a, 1)?;
        let len = arg_i32(i, a, 2)?;
        let slice = i.heap.with::<ClrString, _>(h, |s| {
            let ok = start >= 0 && len >= 0 && (start as usize).saturating_add(len as usize) <= s.units.len();
            ok.then(|| s.units[start as usize..start as usize + len as usize].to_vec())
        });
        match slice.flatten() {
            Some(units) => Ok(Some(Value::Obj(i.alloc_clr_string(ClrString { units })))),
            None => Err(out_of_range("length")),
        }
    });

    // Searched in the string's own units: converting a long string to a Rust
    // string per call made every search O(length) before it began.
    interp.register_native("System.String::IndexOf(string)", |i, a| {
        let needle = needle_units(i, a, 1)?;
        let found = crate::extras::with_units(i, a, 0, |s| position_of(s, &needle).map(|p| p as i32).unwrap_or(-1))?;
        Ok(Some(Value::I32(found)))
    });
    // Searched in the string's own UTF-16 units: converting it to a Rust
    // string and the char to a one-character string first was three
    // allocations for a lookup.
    interp.register_native("System.String::IndexOf(char)", |i, a| {
        let unit = arg_i32(i, a, 1)? as u16;
        let found = match arg(i, a, 0)? {
            Value::Obj(h) if !h.is_null() => i
                .heap
                .with::<ClrString, _>(h, |s| s.units.iter().position(|u| *u == unit))
                .flatten(),
            _ => return Err(ExecutionError::null_reference()),
        };
        Ok(Some(Value::I32(found.map(|p| p as i32).unwrap_or(-1))))
    });
    interp.register_native("System.String::LastIndexOf(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let needle = arg_string_or_empty(i, a, 1)?;
        let units: Vec<u16> = s.encode_utf16().collect();
        let target: Vec<u16> = needle.encode_utf16().collect();
        Ok(Some(Value::I32(match rfind_units(&units, &target) {
            Some(k) => k as i32,
            None => -1,
        })))
    });

    interp.register_native("System.String::Contains(string)", |i, a| {
        let needle = needle_units(i, a, 1)?;
        let found = crate::extras::with_units(i, a, 0, |s| position_of(s, &needle).is_some())?;
        Ok(Some(Value::I32(found as i32)))
    });
    interp.register_native("System.String::StartsWith(string)", |i, a| {
        let p = needle_units(i, a, 1)?;
        let yes = crate::extras::with_units(i, a, 0, |s| s.starts_with(&p))?;
        Ok(Some(Value::I32(yes as i32)))
    });
    interp.register_native("System.String::EndsWith(string)", |i, a| {
        let p = needle_units(i, a, 1)?;
        let yes = crate::extras::with_units(i, a, 0, |s| s.ends_with(&p))?;
        Ok(Some(Value::I32(yes as i32)))
    });

    interp.register_native("System.String::ToUpper()", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        Ok(Some(string_value(i, &s.to_uppercase())))
    });
    interp.register_native("System.String::ToLower()", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        Ok(Some(string_value(i, &s.to_lowercase())))
    });
    interp.register_native("System.String::Trim()", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        Ok(Some(string_value(i, s.trim())))
    });
    interp.register_native("System.String::TrimStart()", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        Ok(Some(string_value(i, s.trim_start())))
    });
    interp.register_native("System.String::TrimEnd()", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        Ok(Some(string_value(i, s.trim_end())))
    });
    // Every newline Unicode knows but the vertical tab, as .NET has it.
    for member in ["System.String::ReplaceLineEndings()", "System.String::ReplaceLineEndings(string)"] {
        interp.register_native(member, |i, a| {
            let s = arg_string_or_empty(i, a, 0)?;
            let with = if a.len() > 1 { arg_string_or_empty(i, a, 1)? } else { crate::support::NEWLINE.into() };
            let mut out = String::with_capacity(s.len());
            let mut after_return = false;
            for c in s.chars() {
                let ends = matches!(c, '\r' | '\n' | '\u{c}' | '\u{85}' | '\u{2028}' | '\u{2029}');
                if !ends {
                    out.push(c);
                } else if !(c == '\n' && after_return) {
                    out.push_str(&with);
                }
                after_return = c == '\r';
            }
            Ok(Some(string_value(i, &out)))
        });
    }
    interp.register_native("System.String::Replace(string,string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let from = arg_string_or_empty(i, a, 1)?;
        let to = arg_string_or_empty(i, a, 2)?;
        if from.is_empty() {
            return Ok(Some(string_value(i, &s)));
        }
        Ok(Some(string_value(i, &s.replace(&from, &to))))
    });
    interp.register_native("System.String::Replace(char,char)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let from = char_from(arg_i32(i, a, 1)?);
        let to = char_from(arg_i32(i, a, 2)?);
        Ok(Some(string_value(i, &s.replace(&from, &to))))
    });
    interp.register_native("System.String::PadLeft(int)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let width = arg_i32(i, a, 1)?.max(0) as usize;
        let len = s.encode_utf16().count();
        let out = if len >= width { s } else { format!("{}{s}", " ".repeat(width - len)) };
        Ok(Some(string_value(i, &out)))
    });
    interp.register_native("System.String::PadRight(int)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        let width = arg_i32(i, a, 1)?.max(0) as usize;
        let len = s.encode_utf16().count();
        let out = if len >= width { s } else { format!("{s}{}", " ".repeat(width - len)) };
        Ok(Some(string_value(i, &out)))
    });

    interp.register_native("System.String::IsNullOrEmpty(string)", |i, a| {
        let v = arg(i, a, 0)?;
        let empty = match &v {
            Value::Obj(h) => i.string_value(*h).map(|s| s.is_empty()).unwrap_or(true),
            _ => true,
        };
        Ok(Some(Value::I32(empty as i32)))
    });
    interp.register_native("System.String::IsNullOrWhiteSpace(string)", |i, a| {
        let v = arg(i, a, 0)?;
        let blank = match &v {
            Value::Obj(h) => i.string_value(*h).map(|s| s.trim().is_empty()).unwrap_or(true),
            _ => true,
        };
        Ok(Some(Value::I32(blank as i32)))
    });

    interp.register_native("System.String::Equals(string)", |i, a| {
        let x = arg_string_or_empty(i, a, 0)?;
        let y = arg_string_or_empty(i, a, 1)?;
        Ok(Some(Value::I32((x == y) as i32)))
    });
    interp.register_native("System.String::Equals(string,string)", |i, a| {
        let x = arg_string_or_empty(i, a, 0)?;
        let y = arg_string_or_empty(i, a, 1)?;
        Ok(Some(Value::I32((x == y) as i32)))
    });
    interp.register_native("System.String::op_Equality(string,string)", |i, a| {
        let x = arg(i, a, 0)?;
        let y = arg(i, a, 1)?;
        Ok(Some(Value::I32(strings_equal(i, &x, &y) as i32)))
    });
    interp.register_native("System.String::op_Inequality(string,string)", |i, a| {
        let x = arg(i, a, 0)?;
        let y = arg(i, a, 1)?;
        Ok(Some(Value::I32(!strings_equal(i, &x, &y) as i32)))
    });
    // `CompareOrdinal` is what a comparison lambda usually reaches for, and
    // ordinal is what this runtime does anyway: `Compare` here is already a
    // byte-order comparison with no culture behind it, so the two share an
    // implementation and the name records which semantics were asked for.
    interp.register_native("System.String::CompareOrdinal(string,string)", compare_ordinal);
    interp.register_native("System.String::CompareOrdinal/2", compare_ordinal);
    // `CompareOrdinal(a, indexA, b, indexB, length)`: at most `length` UTF-16
    // units of each, from the given positions; the answer is the difference
    // of the first unequal units, else of the lengths compared, as in .NET.
    interp.register_native("System.String::CompareOrdinal(string,int,string,int,int)", |i, a| {
        let x: Vec<u16> = arg_string_or_empty(i, a, 0)?.encode_utf16().collect();
        let xi = arg_i32(i, a, 1)?;
        let y: Vec<u16> = arg_string_or_empty(i, a, 2)?.encode_utf16().collect();
        let yi = arg_i32(i, a, 3)?;
        let len = arg_i32(i, a, 4)?;
        if xi < 0 || yi < 0 || len < 0 || xi as usize > x.len() || yi as usize > y.len() {
            return Err(ExecutionError::exception(
                rustclr_core::ClrExceptionKind::ArgumentOutOfRange,
                "Specified argument was out of the range of valid values.",
            ));
        }
        let xs = &x[xi as usize..(xi as usize + len as usize).min(x.len())];
        let ys = &y[yi as usize..(yi as usize + len as usize).min(y.len())];
        for (p, q) in xs.iter().zip(ys) {
            if p != q {
                return Ok(Some(Value::I32(*p as i32 - *q as i32)));
            }
        }
        Ok(Some(Value::I32(xs.len() as i32 - ys.len() as i32)))
    });
    interp.register_native("System.String::CompareTo(string)", compare_ordinal);
    interp.register_native("System.String::CompareTo(object)", |i, a| {
        let other = arg(i, a, 1)?;
        if other.as_handle().is_some_and(|h| !h.is_null() && i.heap.with::<ClrString, _>(h, |_| ()).is_none()) {
            return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, "Object must be of type String."));
        }
        compare_ordinal(i, a)
    });
    interp.register_native("System.String::Compare(string,string)", compare_ordinal);
    interp.register_native("System.String::Compare/2", compare_ordinal);
    interp.register_native("System.String::GetHashCode()", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        Ok(Some(Value::I32(string_hash(&s))))
    });
    interp.register_native("System.String::ToString()", |i, a| {
        let h = arg_handle(i, a, 0)?;
        Ok(Some(Value::Obj(h)))
    });

    // `Split` binds through arity as well as through the array key.
    //
    // `"a b".Split(' ')` looks like a one-argument call and is not: C# resolves
    // it to `Split(char, StringSplitOptions)` and passes the default, so the
    // typed key carries a token for `StringSplitOptions` that means nothing
    // outside the calling assembly. Binding `Split/2` and `Split/1` as well is
    // what makes the ordinary spelling work — without it a program that splits
    // a string fails with "no implementation" while `Split(char[])` sits
    // registered and unreachable.
    interp.register_native("System.String::Split(char[])", split_string);
    interp.register_native("System.String::Split/1", split_string);
    interp.register_native("System.String::Split/2", split_string);
    interp.register_native("System.String::Split/3", split_string);
    interp.register_native("System.String::ToCharArray()", |i, a| {
        let s = arg(i, a, 0)?;
        let units = s.as_handle().and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.units.clone())).unwrap_or_default();
        Ok(Some(Value::Obj(units_array(i, &units))))
    });
    // `Join` has an array overload and an `IEnumerable<T>` one. The latter's
    // typed key embeds metadata tokens, so both bind through the arity key and
    // the source is read with whatever reader fits it.
    interp.register_native("System.String::Join(string,string[])", |i, a| join_sequence(i, a, "value"));
    interp.register_native("System.String::Join/2", |i, a| join_sequence(i, a, "values"));

    interp.register_native("System.String::Format(string,object)", |i, a| {
        let fmt = arg_string_or_empty(i, a, 0)?;
        let v = arg(i, a, 1)?;
        let rendered = vec![display(i, &v)];
        Ok(Some(string_value(i, &format_composite(&fmt, &rendered))))
    });
    interp.register_native("System.String::Format(string,object,object)", |i, a| {
        let fmt = arg_string_or_empty(i, a, 0)?;
        let mut rendered = Vec::new();
        for k in 1..3 {
            let v = arg(i, a, k)?;
            rendered.push(display(i, &v));
        }
        Ok(Some(string_value(i, &format_composite(&fmt, &rendered))))
    });
    interp.register_native("System.String::Format(string,object,object,object)", |i, a| {
        let fmt = arg_string_or_empty(i, a, 0)?;
        let mut rendered = Vec::new();
        for k in 1..4 {
            let v = arg(i, a, k)?;
            rendered.push(display(i, &v));
        }
        Ok(Some(string_value(i, &format_composite(&fmt, &rendered))))
    });
    interp.register_native("System.String::Format(string,object[])", |i, a| {
        let fmt = arg_string_or_empty(i, a, 0)?;
        let array = arg_handle(i, a, 1)?;
        let rendered: Vec<String> = array_values(i, array)
            .iter()
            .map(|v| {
                let v = v.clone();
                display(i, &v)
            })
            .collect();
        Ok(Some(string_value(i, &format_composite(&fmt, &rendered))))
    });
    interp.register_native("System.String::IsInterned(string)", |i, a| {
        let this = arg_handle(i, a, 0)?;
        let text = i.heap.with::<rustclr_core::ClrString, _>(this, |s| s.clone());
        Ok(Some(text.and_then(|s| i.interned(&s)).map_or(Value::Null, Value::Obj)))
    });
    interp.register_native("System.String::Intern(string)", |i, a| {
        let s = arg_string_or_empty(i, a, 0)?;
        Ok(Some(Value::Obj(i.intern(&s))))
    });

    // -- Char ------------------------------------------------------------------
    // Built from the code unit, not through a Rust `char`: half of a
    // surrogate pair is a valid .NET string of length 1, and dropping it
    // loses emoji whenever text is rebuilt one char at a time.
    interp.register_native("System.Char::ToString()", |i, a| {
        let c = arg_i32(i, a, 0)?;
        let units = vec![c as u16];
        Ok(Some(Value::Obj(i.alloc_clr_string(rustclr_core::ClrString { units }))))
    });
    interp.register_native("System.Char::IsDigit(char)", |i, a| {
        let c = arg_i32(i, a, 0)?;
        let is = char::from_u32(c as u32).is_some_and(|c| c.is_ascii_digit());
        Ok(Some(Value::I32(is as i32)))
    });
    interp.register_native("System.Char::IsLetter(char)", |i, a| {
        let c = arg_i32(i, a, 0)?;
        let is = char::from_u32(c as u32).is_some_and(|c| c.is_alphabetic());
        Ok(Some(Value::I32(is as i32)))
    });
    interp.register_native("System.Char::IsWhiteSpace(char)", |i, a| {
        let c = arg_i32(i, a, 0)?;
        let is = char::from_u32(c as u32).is_some_and(|c| c.is_whitespace());
        Ok(Some(Value::I32(is as i32)))
    });
    interp.register_native("System.Char::ToUpper(char)", |i, a| {
        let c = arg_i32(i, a, 0)?;
        let up = char::from_u32(c as u32)
            .and_then(|c| c.to_uppercase().next())
            .map(|c| c as i32)
            .unwrap_or(c);
        Ok(Some(Value::I32(up)))
    });
    interp.register_native("System.Char::ToLower(char)", |i, a| {
        let c = arg_i32(i, a, 0)?;
        let lo = char::from_u32(c as u32)
            .and_then(|c| c.to_lowercase().next())
            .map(|c| c as i32)
            .unwrap_or(c);
        Ok(Some(Value::I32(lo)))
    });

    register_span_concat(interp);
    register_span_concat_calls(interp);

    // The invariant forms. Rust's `to_uppercase` is already invariant — it
    // does not consult a locale — so these are the same implementation under a
    // different name rather than a second one. Registering them matters
    // because `char.ToUpperInvariant` is what culture-correct C# actually
    // calls, and a program that used it failed with "no implementation"
    // despite `ToUpper` being right there.
    interp.register_native("System.Char::ToUpperInvariant(char)", |i, a| {
        let c = arg_i32(i, a, 0)?;
        let up = char::from_u32(c as u32)
            .and_then(|c| c.to_uppercase().next())
            .map(|c| c as i32)
            .unwrap_or(c);
        Ok(Some(Value::I32(up)))
    });
    interp.register_native("System.Char::ToLowerInvariant(char)", |i, a| {
        let c = arg_i32(i, a, 0)?;
        let lo = char::from_u32(c as u32)
            .and_then(|c| c.to_lowercase().next())
            .map(|c| c as i32)
            .unwrap_or(c);
        Ok(Some(Value::I32(lo)))
    });

    register_string_builder(interp);
}

/// `StringBuilder` is backed by a managed object whose single field holds a
/// managed string; that keeps its contents visible to the collector without a
/// bespoke heap object kind.
/// Ordinal string comparison, returning a sign.
///
/// Ordinal rather than culture-aware, which is the only kind this runtime does:
/// there is no culture data here, and a comparison that claimed to be
/// culture-aware while being ordinal would be wrong in a way nothing would
/// notice until it shipped somewhere with a different collation.
/// A `char[]` of these UTF-16 units, half a surrogate pair included.
pub(crate) fn units_array(i: &mut Interpreter, units: &[u16]) -> Handle {
    let char_type = i.loader.primitive_type(rustclr_core::Primitive::Char);
    let array = i.alloc_array(char_type, units.len());
    i.heap.with_mut::<rustclr_core::ClrArray, _>(array, |a| {
        for (n, u) in units.iter().enumerate() {
            a.storage.set(n, &Value::I32(*u as i32));
        }
    });
    array
}

fn compare_ordinal(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (x, y) = (arg(i, a, 0)?, arg(i, a, 1)?);
    Ok(Some(Value::I32(crate::extras::text_compare(i, &x, &y, false))))
}

/// `string.Split(...)`, however the call was spelled.
///
/// The second argument is a separator — a `char`, or an array of them — or a
/// `StringSplitOptions` the caller never wrote. Splitting on whitespace when it
/// is neither matches `Split(null)`, which is what a bare `Split()` means.
fn split_string(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let s = arg_string_or_empty(i, a, 0)?;

    let mut separators: Vec<char> = Vec::new();
    // `Split(params ReadOnlySpan<char>)` (.NET 9 and later): a span window
    if let Some(values) = a.get(1).cloned().and_then(|v| crate::spans::window_values(i, v)) {
        for value in values {
            if let Some(c) = value.as_i32().and_then(|c| char::from_u32(c as u32)) {
                separators.push(c);
            }
        }
    } else if let Some(second) = a.get(1) {
        match second {
            // `Split('x')` — a char arrives as an integer.
            Value::I32(c) => {
                if let Some(c) = char::from_u32(*c as u32) {
                    separators.push(c);
                }
            }
            // `Split(new[] { 'x', 'y' })`.
            Value::Obj(handle) => {
                for value in array_values(i, *handle) {
                    if let Some(c) = value.as_i32().and_then(|c| char::from_u32(c as u32)) {
                        separators.push(c);
                    }
                }
            }
            _ => {}
        }
    }

    let parts: Vec<String> = if separators.is_empty() {
        s.split_whitespace().map(str::to_string).collect()
    } else {
        s.split(|c| separators.contains(&c)).map(str::to_string).collect()
    };
    let array = string_array(i, &parts);
    Ok(Some(Value::Obj(array)))
}

/// `string.Join(separator, values)` over an array or any enumerable.
fn join_sequence(interp: &mut Interpreter, args: &[Value], named: &str) -> ExecResult<Option<Value>> {
    let separator = arg_string_or_empty(interp, args, 0)?;
    let source = arg(interp, args, 1)?;
    if matches!(source, Value::Null) {
        return Err(ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentNull, format!("Value cannot be null. (Parameter '{named}')")));
    }
    let values = crate::collections::sequence_values(interp, &source)?;
    let element = source.as_handle().and_then(|h| crate::collections::element_type(interp, h));
    let parts: Vec<String> = values
        .into_iter()
        .map(|v| crate::support::display_as(interp, &v, element))
        .collect();
    Ok(Some(string_value(interp, &parts.join(&separator))))
}

fn register_string_builder(interp: &mut Interpreter) {
    interp.register_native("System.Text.StringBuilder::.ctor()", |i, a| {
        set_builder(i, a, String::new())?;
        Ok(None)
    });
    interp.register_native("System.Text.StringBuilder::.ctor(string)", |i, a| {
        let initial = arg_string_or_empty(i, a, 1)?;
        set_builder(i, a, initial)?;
        Ok(None)
    });
    interp.register_native("System.Text.StringBuilder::.ctor(int)", |i, a| {
        set_builder(i, a, String::new())?;
        let capacity = arg_i32(i, a, 1)?;
        set_room(i, a, capacity)?;
        Ok(None)
    });

    // Copied as code units, so half of a surrogate pair is not lost.
    interp.register_native("System.Text.StringBuilder::Append(string)", |i, a| {
        let this = builder_handle(i, a)?;
        let units = match arg(i, a, 1)? {
            Value::Obj(h) if !h.is_null() => i.heap.with::<ClrString, _>(h, |s| s.units.clone()).unwrap_or_default(),
            _ => Vec::new(),
        };
        builder_append_units(i, this, &units);
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native("System.Text.StringBuilder::Append(object)", |i, a| {
        let v = arg(i, a, 1)?;
        let addition = display(i, &v);
        append_builder(i, a, &addition)
    });
    interp.register_native("System.Text.StringBuilder::Append(int)", |i, a| {
        let v = arg_i32(i, a, 1)?;
        append_builder(i, a, &v.to_string())
    });
    // The code unit goes in as is, so a surrogate pair appended one half at a
    // time arrives whole.
    interp.register_native("System.Text.StringBuilder::Append(char)", |i, a| {
        let v = arg_i32(i, a, 1)?;
        let this = builder_handle(i, a)?;
        builder_append_units(i, this, &[v as u16]);
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native("System.Text.StringBuilder::AppendLine(string)", |i, a| {
        let this = builder_handle(i, a)?;
        let mut units = match arg(i, a, 1)? {
            Value::Obj(h) if !h.is_null() => i.heap.with::<ClrString, _>(h, |s| s.units.clone()).unwrap_or_default(),
            _ => Vec::new(),
        };
        units.push(b'\n' as u16);
        builder_append_units(i, this, &units);
        Ok(Some(Value::Obj(this)))
    });
    interp.register_native("System.Text.StringBuilder::AppendLine()", |i, a| {
        append_builder(i, a, "\n")
    });
    interp.register_native("System.Text.StringBuilder::ToString()", |i, a| {
        // As it is held: half a character stays half a character.
        let this = builder_handle(i, a)?;
        let text = i.heap.with::<ClrObject, _>(this, |o| o.fields.first().and_then(|f| f.as_handle())).flatten().filter(|h| !h.is_null());
        let units = text.and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.units.clone())).unwrap_or_default();
        Ok(Some(Value::Obj(i.alloc_clr_string(ClrString { units }))))
    });
    interp.register_native("System.Text.StringBuilder::get_Length()", |i, a| {
        let this = builder_handle(i, a)?;
        Ok(Some(Value::I32(builder_len(i, this) as i32)))
    });
    interp.register_native("System.Text.StringBuilder::Clear()", |i, a| {
        set_builder(i, a, String::new())?;
        let this = arg_handle(i, a, 0)?;
        Ok(Some(Value::Obj(this)))
    });
}

fn builder_handle(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Handle> {
    arg_handle(interp, args, 0)
}

pub(crate) fn get_builder(interp: &mut Interpreter, args: &[Value]) -> ExecResult<String> {
    let this = builder_handle(interp, args)?;
    let inner = interp
        .heap.with::<ClrObject, _>(this, |o| o.fields.first().cloned()).flatten();
    Ok(match inner {
        Some(Value::Obj(h)) => read_string(interp, h),
        _ => String::new(),
    })
}

fn set_builder(interp: &mut Interpreter, args: &[Value], text: String) -> ExecResult<()> {
    let this = builder_handle(interp, args)?;
    let handle = interp.alloc_string(&text);
    interp.heap.with_mut::<ClrObject, _>(this, |o| {
        if o.fields.is_empty() {
            o.fields.push(Value::Obj(handle));
        } else {
            o.fields[0] = Value::Obj(handle);
        }
    });
    Ok(())
}

/// What a program said the builder should have room for: its second field.
/// The text itself grows by its own rules; native code is given as much.
pub(crate) fn set_room(interp: &mut Interpreter, args: &[Value], capacity: i32) -> ExecResult<()> {
    let this = builder_handle(interp, args)?;
    let capacity = if capacity == 0 { 16 } else { capacity };
    interp.heap.with_mut::<ClrObject, _>(this, |o| {
        if o.fields.is_empty() {
            o.fields.push(Value::Null);
        }
        o.fields.truncate(1);
        o.fields.push(Value::I32(capacity));
    });
    Ok(())
}

/// `Capacity`: what was asked for, and once the text is longer, as much as
/// .NET adds at a time.
pub(crate) fn room(interp: &mut Interpreter, args: &[Value]) -> ExecResult<i32> {
    let this = builder_handle(interp, args)?;
    let asked = interp.heap.with::<ClrObject, _>(this, |o| o.fields.get(1).and_then(|v| v.as_i32())).flatten().unwrap_or(16);
    let length = builder_len(interp, this) as i32;
    if length <= asked {
        return Ok(asked);
    }
    let now = asked + (length - asked).max(asked.min(8000));
    set_room(interp, args, now)?;
    Ok(now)
}

fn append_builder(
    interp: &mut Interpreter,
    args: &[Value],
    addition: &str,
) -> ExecResult<Option<Value>> {
    let this = builder_handle(interp, args)?;
    builder_append(interp, this, addition);
    // `Append` returns the builder so calls can chain.
    Ok(Some(Value::Obj(this)))
}

/// Appends to a builder's text in place.
///
/// A builder's backing string is its own — `ToString` hands out a copy and
/// nothing else can reach it — so growing it in place is safe, and makes an
/// append amortised constant time. Reading the whole text, appending and
/// allocating a fresh string on every call made building a string quadratic:
/// a few thousand appends took seconds.
pub(crate) fn builder_append(interp: &mut Interpreter, this: Handle, addition: &str) {
    let units: Vec<u16> = addition.encode_utf16().collect();
    builder_append_units(interp, this, &units);
}

/// [`builder_append`] for raw UTF-16 code units.
pub(crate) fn builder_append_units(interp: &mut Interpreter, this: Handle, addition: &[u16]) {
    let inner = interp.heap.with::<ClrObject, _>(this, |o| o.fields.first().cloned()).flatten();
    if let Some(Value::Obj(h)) = inner {
        if !h.is_null() && interp.heap.with_mut::<ClrString, _>(h, |s| s.units.extend_from_slice(addition)).is_some() {
            return;
        }
    }
    let handle = interp.alloc_clr_string(ClrString { units: addition.to_vec() });
    interp.heap.with_mut::<ClrObject, _>(this, |o| {
        if o.fields.is_empty() {
            o.fields.push(Value::Obj(handle));
        } else {
            o.fields[0] = Value::Obj(handle);
        }
    });
}

/// The builder's length in UTF-16 code units, without copying its text.
pub(crate) fn builder_len(interp: &mut Interpreter, this: Handle) -> usize {
    match interp.heap.with::<ClrObject, _>(this, |o| o.fields.first().cloned()).flatten() {
        Some(Value::Obj(h)) if !h.is_null() => interp.heap.with::<ClrString, _>(h, |s| s.units.len()).unwrap_or(0),
        _ => 0,
    }
}

// -- helpers ----------------------------------------------------------------

fn strings_equal(interp: &mut Interpreter, a: &Value, b: &Value) -> bool {
    match (a.as_handle(), b.as_handle()) {
        (Some(x), Some(y)) if x.is_null() && y.is_null() => true,
        (Some(x), Some(y)) if x.is_null() || y.is_null() => false,
        (Some(x), Some(y)) => read_string(interp, x) == read_string(interp, y),
        _ => false,
    }
}

fn char_from(code: i32) -> String {
    char::from_u32(code as u32).map(String::from).unwrap_or_default()
}

/// UTF-16 aware `IndexOf`, since .NET indices are in code units.
/// A needle argument's units; null throws like .NET (`ArgumentNullException`).
fn needle_units(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Vec<u16>> {
    match arg(i, a, at)? {
        Value::Obj(h) if !h.is_null() => Ok(i.heap.with::<ClrString, _>(h, |s| s.units.clone()).unwrap_or_default()),
        _ => Err(ExecutionError::exception(
            rustclr_core::ClrExceptionKind::ArgumentNull,
            "Value cannot be null. (Parameter 'value')",
        )),
    }
}

/// The first index of `needle` in `hay`, by first-unit scan then compare.
fn position_of(hay: &[u16], needle: &[u16]) -> Option<usize> {
    let Some(&first) = needle.first() else { return Some(0) };
    if needle.len() > hay.len() {
        return None;
    }
    let last = hay.len() - needle.len();
    let mut at = 0;
    while at <= last {
        let p = hay[at..=last].iter().position(|u| *u == first)? + at;
        if hay[p..p + needle.len()] == *needle {
            return Some(p);
        }
        at = p + 1;
    }
    None
}

#[allow(dead_code)]
fn utf16_index_of(haystack: &str, needle: &str) -> i32 {
    let h: Vec<u16> = haystack.encode_utf16().collect();
    let n: Vec<u16> = needle.encode_utf16().collect();
    if n.is_empty() {
        return 0;
    }
    if n.len() > h.len() {
        return -1;
    }
    for start in 0..=(h.len() - n.len()) {
        if h[start..start + n.len()] == n[..] {
            return start as i32;
        }
    }
    -1
}

fn rfind_units(haystack: &[u16], needle: &[u16]) -> Option<usize> {
    if needle.is_empty() || needle.len() > haystack.len() {
        return None;
    }
    (0..=(haystack.len() - needle.len()))
        .rev()
        .find(|&start| haystack[start..start + needle.len()] == needle[..])
}

/// .NET's `String.GetHashCode` is not a documented algorithm, so this uses FNV
/// -1a. It is stable within a run, which is all managed code may rely on.
pub(crate) fn string_hash(s: &str) -> i32 {
    let mut hash: u32 = 2166136261;
    for b in s.as_bytes() {
        hash ^= *b as u32;
        hash = hash.wrapping_mul(16777619);
    }
    hash as i32
}

/// Composite formatting: `{0}`, `{1}` and `{{`/`}}` escapes.
///
/// Alignment and format specifiers (`{0,10:N2}`) are parsed and the index
/// honoured, but the specifier itself is ignored rather than misapplied.
pub fn format_composite(format: &str, args: &[String]) -> String {
    let mut out = String::with_capacity(format.len());
    let mut chars = format.chars().peekable();

    while let Some(c) = chars.next() {
        match c {
            '{' if chars.peek() == Some(&'{') => {
                chars.next();
                out.push('{');
            }
            '}' if chars.peek() == Some(&'}') => {
                chars.next();
                out.push('}');
            }
            '{' => {
                let mut spec = String::new();
                for inner in chars.by_ref() {
                    if inner == '}' {
                        break;
                    }
                    spec.push(inner);
                }
                let index_part = spec.split([',', ':']).next().unwrap_or("");
                match index_part.trim().parse::<usize>() {
                    Ok(index) => out.push_str(args.get(index).map(String::as_str).unwrap_or("")),
                    Err(_) => {
                        out.push('{');
                        out.push_str(&spec);
                        out.push('}');
                    }
                }
            }
            other => out.push(other),
        }
    }
    out
}


/// `string.Empty` is a static field. Its value is made by a native class
/// constructor on first use, because the loader that declares the slot has no
/// heap to allocate the empty string in.
fn register_empty(interp: &mut Interpreter) {
    let string = interp.loader.core().string;
    let signature = rustclr_core::metadata::MethodSig {
        calling_convention: 0,
        has_this: false,
        explicit_this: false,
        generic_param_count: 0,
        return_type: rustclr_core::metadata::TypeSig::Void,
        params: Vec::new(),
        sentinel_at: None,
    };
    let cctor = interp.loader.intern_internal_call(string, ".cctor", signature, "System.String::.cctor()".into(), rustclr_core::AssemblyId(0));
    interp.loader.registry.ty_mut(string).cctor = Some(cctor);
    interp.loader.registry.ty_mut(string).cctor_state = rustclr_core::CctorState::NotRun;
    interp.register_native("System.String::.cctor()", |i, _| {
        let string = i.loader.core().string;
        let field = i
            .loader
            .registry
            .ty(string)
            .static_fields
            .iter()
            .copied()
            .find(|f| i.loader.registry.field(*f).name == "Empty");
        if let Some(field) = field {
            let empty = i.alloc_string("");
            i.loader.set_static(field, Value::Obj(empty));
        }
        Ok(None)
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn composite_format_substitutes_by_index() {
        assert_eq!(
            format_composite("{0} and {1}", &["a".into(), "b".into()]),
            "a and b"
        );
    }

    #[test]
    fn composite_format_honours_braces_escapes() {
        assert_eq!(format_composite("{{0}}", &["x".into()]), "{0}");
    }

    #[test]
    fn composite_format_ignores_the_specifier_but_keeps_the_index() {
        assert_eq!(format_composite("{0,8:N2}!", &["3.5".into()]), "3.5!");
    }

    #[test]
    fn index_of_counts_utf16_units() {
        // The emoji occupies two UTF-16 units, so "b" is at index 2.
        assert_eq!(utf16_index_of("\u{1F600}b", "b"), 2);
        assert_eq!(utf16_index_of("hello", "ll"), 2);
        assert_eq!(utf16_index_of("hello", "z"), -1);
    }
}

// ── string building through ReadOnlySpan<char> ───────────────────────────────

/// The span members that ordinary string concatenation goes through.
///
/// **This is not `Span<T>` support.** It is three BCL members, and the reason
/// they are here is that without them an ordinary line of C# does not run:
///
/// ```csharp
/// text += "0123456789ABCDEF"[nibble];
/// ```
///
/// `string + char` looks like it should reach `String.Concat(string, string)`
/// and does not. Roslyn on .NET 10 lowers it to
///
/// ```text
/// ldarg.0
/// call     ReadOnlySpan<char> String::op_Implicit(string)
/// ldarg.1
/// stloc.0
/// ldloca.s 0
/// newobj   ReadOnlySpan<char>::.ctor(ref char)
/// call     string String::Concat(ReadOnlySpan<char>, ReadOnlySpan<char>)
/// ```
///
/// so a program that never mentions `Span` fails with "no implementation for
/// System.String::op_Implicit". Three templates in CodeGen hit exactly this.
///
/// # A span over characters is represented as a string
///
/// That works because of what these three members do with it: the span is
/// read-only, it is over `char`, and the only thing that consumes it is
/// `Concat`. Nothing here indexes, slices or writes through one.
///
/// It is a representation choice for *this path*, not a `ReadOnlySpan<char>`
/// implementation. `span[0]`, `span.Slice(..)` and `span.Length` are not
/// registered and still refuse — which is the intended outcome: a partial span
/// that half-works would be harder to diagnose than one that says no.
fn register_span_concat(interp: &mut Interpreter) {
    // `string` to `ReadOnlySpan<char>`: the string is the representation, so
    // the conversion is the identity.
    interp.register_native("System.String::op_Implicit(string)", |i, a| {
        Ok(Some(arg(i, a, 0)?))
    });

    // `new ReadOnlySpan<char>(ref c)` — the one-element form the lowering uses
    // for the `char` operand. Argument 0 is the span being constructed,
    // argument 1 the managed pointer to the character.
    // Both the typed key and the arity key: the typed one is what the
    // `MemberRef` produces (`!0&` — a managed pointer to the element type),
    // and the arity key catches the spellings that do not.
    for key in [
        "System.ReadOnlySpan`1::.ctor(!0&)",
        "System.ReadOnlySpan`1::.ctor/2",
        "System.ReadOnlySpan`1::.ctor/1",
        "System.Span`1::.ctor(!0&)",
        "System.Span`1::.ctor/2",
    ] {
        interp.register_native(key, span_ctor);
    }
}

/// `new ReadOnlySpan<char>(ref c)`.
fn span_ctor(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    // `new Span<T>(void*, int)` — what `Span<int> s = stackalloc int[4]`
    // compiles to. The buffer exists and the length is given; the width of one
    // element lives only in `T`, and a framework generic has no runtime type
    // per construction to ask. The *call site* spells it out, though, and the
    // loader now records it — see `Loader::member_ref_type_args`.
    if matches!(a.get(1), Some(Value::Ptr(_))) || (a.len() == 3 && matches!(a.get(1), Some(Value::NativeInt(_)))) {
        return crate::spans::raw_span(i, a);
    }
    // The same constructor over constant bytes in the image: `"text"u8`.
    if a.len() > 2 {
        if let Some(Value::Ref(rustclr_core::ByRef::Static { type_id, slot })) = a.get(1) {
            return crate::spans::literal_span(i, a, *type_id, *slot);
        }
        // `new Span<byte>(&local, 8)`.
        if a.len() == 3 && matches!(a.get(1), Some(Value::Ref(_))) {
            return crate::spans::raw_span(i, a);
        }
    }
    // `new ReadOnlySpan<T>(in x)`, which is how one item is passed for a
    // `params ReadOnlySpan<T>`.
    if a.len() == 2 {
        if let Some(window) = crate::spans::single_span(i, a)? {
            return Ok(window);
        }
    }
    {
        let text = match a.get(1) {
            Some(Value::Ref(target)) => {
                let value = i.load_indirect_public(target.clone())?;
                char_to_string(value)
            }
            // Already a string: a span over one, which `op_Implicit` produced.
            Some(other) => read_span(i, other.clone()),
            None => String::new(),
        };
        let value = string_value(i, &text);
        match a.first() {
            Some(Value::Ref(target)) => {
                let target = target.clone();
                i.store_indirect_public(target, value)?;
                Ok(None)
            }
            _ => Ok(Some(value)),
        }
    }
}

/// The concatenations Roslyn emits for span-based string building.
fn register_span_concat_calls(interp: &mut Interpreter) {
    // The concatenations Roslyn emits. Two spans covers `s + c`, `c + s` and
    // `s + s`; three and four cover the longer chains it folds into one call.
    for arity in 2..=4 {
        let key: &'static str =
            Box::leak(format!("System.String::Concat/{arity}").into_boxed_str());
        interp.register_native(key, |i, a| {
            let mut units = Vec::new();
            for (n, value) in a.iter().enumerate() {
                match value {
                    // A bare integer here is a `char` that never needed a span.
                    Value::I32(c) => units.push(*c as u16),
                    _ => units.extend(crate::spans::char_units(i, a, n)?),
                }
            }
            Ok(Some(Value::Obj(i.alloc_clr_string(rustclr_core::ClrString { units }))))
        });
    }
}

/// A `char` as a one-character string.
///
/// Characters arrive as integers, which is how the interpreter carries them.
fn char_to_string(value: Value) -> String {
    match value.as_i32().and_then(|c| char::from_u32(c as u32)) {
        Some(c) => c.to_string(),
        None => String::new(),
    }
}

/// The text a span-or-string argument stands for.
fn read_span(interp: &mut Interpreter, value: Value) -> String {
    match &value {
        // A bare integer here is a `char` that never needed a span.
        Value::I32(_) => char_to_string(value),
        _ => match value.as_handle() {
            Some(h) if !h.is_null() => interp.string_value(h).unwrap_or_default(),
            _ => String::new(),
        },
    }
}

/// `System.Text.Encoding`, for the two encodings a device actually uses.
///
/// UTF-8 and ASCII, and nothing else. Every wire format an embedded program
/// meets — an MQTT payload, an HTTP body, a JSON document, a sensor's serial
/// protocol — is one of those two, and the rest of .NET's encoding table is
/// several hundred kilobytes of code-page data that would not fit on the
/// boards this targets.
///
/// The instance carries its code page in field 0, so `Encoding.ASCII` and
/// `Encoding.UTF8` are genuinely different objects rather than one object that
/// behaves like whichever was asked for last.
fn register_encoding(interp: &mut Interpreter) {
    /// Code pages, matching .NET's own numbers so a program that prints
    /// `Encoding.UTF8.CodePage` sees what it would elsewhere.
    const UTF8: i32 = 65001;
    const ASCII: i32 = 20127;

    fn encoding_instance(interp: &mut Interpreter, code_page: i32) -> ExecResult<Value> {
        // `Encoding.UTF8 is UTF8Encoding` holds on .NET, and
        // System.Reflection.Metadata refuses a decoder whose encoding is not.
        let utf8 = if code_page == UTF8 { interp.loader.registry.find_type_by_name("System.Text.UTF8Encoding") } else { None };
        let ty = utf8.or_else(|| interp
            .loader
            .registry
            .find_type_by_name("System.Text.Encoding"))
            .ok_or_else(|| {
                ExecutionError::exception(
                    rustclr_core::ClrExceptionKind::TypeLoad,
                    "System.Text.Encoding is not registered",
                )
            })?;
        let handle = interp.alloc_object(ty);
        interp.heap.with_mut::<ClrObject, _>(handle, |o| {
            if o.fields.is_empty() {
                o.fields.push(Value::I32(code_page));
            } else {
                o.fields[0] = Value::I32(code_page);
            }
        });
        Ok(Value::Obj(handle))
    }

    /// The code page of the receiver, defaulting to UTF-8.
    ///
    /// A receiver whose field was never set reads as UTF-8 rather than as
    /// zero-and-therefore-nothing: that is the encoding every other default in
    /// .NET picks, so it is the one that cannot surprise anybody.
    fn code_page_of(interp: &mut Interpreter, args: &[Value]) -> i32 {
        let handle = args.first().and_then(|v| v.as_handle()).unwrap_or_default();
        interp
            .heap
            .with::<ClrObject, _>(handle, |o| {
                o.fields.first().and_then(|v| v.as_i32()).unwrap_or(UTF8)
            })
            .unwrap_or(UTF8)
    }

    interp.register_native("System.Text.Encoding::get_UTF8()", |i, _a| {
        Ok(Some(encoding_instance(i, UTF8)?))
    });
    interp.register_native("System.Text.Encoding::get_ASCII()", |i, _a| {
        Ok(Some(encoding_instance(i, ASCII)?))
    });
    interp.register_native("System.Text.Encoding::get_CodePage()", |i, a| {
        Ok(Some(Value::I32(code_page_of(i, a))))
    });

    interp.register_native("System.Text.Encoding::GetBytes(string)", |i, a| {
        let text = arg_string_or_empty(i, a, 1)?;
        let bytes: Vec<u8> = if code_page_of(i, a) == ASCII {
            // .NET's ASCII encoder substitutes `?` for anything above U+007F
            // rather than failing. Matching that matters: a program that
            // round-trips through ASCII gets the same result here as there.
            text.encode_utf16()
                .map(|c| if c < 0x80 { c as u8 } else { b'?' })
                .collect()
        } else {
            text.into_bytes()
        };
        let array = byte_array(i, &bytes);
        Ok(Some(Value::Obj(array)))
    });

    fn decode(interp: &mut Interpreter, args: &[Value], bytes: &[u8]) -> Value {
        let text = if code_page_of(interp, args) == ASCII {
            bytes
                .iter()
                .map(|b| if *b < 0x80 { *b as char } else { '?' })
                .collect::<String>()
        } else {
            // Lossy, as .NET's UTF8Encoding is by default: an invalid sequence
            // becomes U+FFFD rather than throwing. `Encoding.UTF8` with
            // `throwOnInvalidBytes` is the strict one, and it is not offered
            // here rather than being offered and quietly behaving like this.
            String::from_utf8_lossy(bytes).into_owned()
        };
        string_value(interp, &text)
    }

    interp.register_native("System.Text.Encoding::GetString(byte[])", |i, a| {
        let bytes = arg_bytes(i, a, 1)?;
        Ok(Some(decode(i, a, &bytes)))
    });
    // A slice of a buffer: what a protocol reader decodes a field with.
    interp.register_native("System.Text.Encoding::GetString(byte[],int,int)", |i, a| {
        let (start, count) = (arg_i32(i, a, 2)?, arg_i32(i, a, 3)?);
        if start < 0 || count < 0 || start as usize + count as usize > crate::support::arg_byte_count(i, a, 1)? {
            return Err(ExecutionError::exception(
                rustclr_core::ClrExceptionKind::ArgumentOutOfRange,
                "Index and count must refer to a location within the buffer.",
            ));
        }
        let slice = crate::support::arg_byte_range(i, a, 1, start as usize, count as usize)?;
        Ok(Some(decode(i, a, &slice)))
    });

    interp.register_native("System.Text.Encoding::GetByteCount(string)", |i, a| {
        let text = arg_string_or_empty(i, a, 1)?;
        let count = if code_page_of(i, a) == ASCII {
            text.chars().count()
        } else {
            text.len()
        };
        Ok(Some(Value::I32(count as i32)))
    });
}

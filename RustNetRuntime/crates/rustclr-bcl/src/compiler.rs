//! What the C# compiler (Roslyn's Microsoft.CodeAnalysis.CSharp, unmodified)
//! needs from the base library beyond what ordinary programs use: Unicode
//! categories for its lexer, a few framework base classes it derives from.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;
use rustclr_core::{ArrayStorage, ClrArray, ExecResult, ExecutionError, Interpreter, Value};
use unicode_properties::{GeneralCategory, UnicodeGeneralCategory};

/// .NET's `UnicodeCategory` number of `c`.
pub(crate) fn category(c: char) -> i32 {
    use GeneralCategory::*;
    match c.general_category() {
        UppercaseLetter => 0,
        LowercaseLetter => 1,
        TitlecaseLetter => 2,
        ModifierLetter => 3,
        OtherLetter => 4,
        NonspacingMark => 5,
        SpacingMark => 6,
        EnclosingMark => 7,
        DecimalNumber => 8,
        LetterNumber => 9,
        OtherNumber => 10,
        SpaceSeparator => 11,
        LineSeparator => 12,
        ParagraphSeparator => 13,
        Control => 14,
        Format => 15,
        Surrogate => 16,
        PrivateUse => 17,
        ConnectorPunctuation => 18,
        DashPunctuation => 19,
        OpenPunctuation => 20,
        ClosePunctuation => 21,
        InitialPunctuation => 22,
        FinalPunctuation => 23,
        OtherPunctuation => 24,
        MathSymbol => 25,
        CurrencySymbol => 26,
        ModifierSymbol => 27,
        OtherSymbol => 28,
        Unassigned => 29,
    }
}

/// The category of a UTF-16 unit or code point (a lone surrogate is 16).
fn category_of(unit: i64) -> i32 {
    if (0xD800..0xE000).contains(&unit) {
        return 16;
    }
    char::from_u32(unit as u32).map(category).unwrap_or(29)
}

fn by_char(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let c = arg_i64(i, a, 0)?;
    Ok(Some(Value::I32(category_of(c))))
}

fn by_string(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let s = arg_string(i, a, 0)?;
    let at = arg_i64(i, a, 1)? as usize;
    let units: Vec<u16> = s.encode_utf16().collect();
    let Some(&u) = units.get(at) else {
        return Err(rustclr_core::ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentOutOfRange, "index"));
    };
    // A surrogate pair is one code point.
    if (0xD800..0xDC00).contains(&u) {
        if let Some(&lo) = units.get(at + 1) {
            if (0xDC00..0xE000).contains(&lo) {
                let cp = 0x10000 + (((u as i64) - 0xD800) << 10) + ((lo as i64) - 0xDC00);
                return Ok(Some(Value::I32(category_of(cp))));
            }
        }
    }
    Ok(Some(Value::I32(category_of(u as i64))))
}

/// `StringBuilder.GetChunks()`: one chunk, the whole text, as a
/// `ReadOnlyMemory<char>`. The enumerator is a two-slot value array --
/// [memory, started] -- standing in for the `ChunkEnumerator` struct.
fn get_chunks(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let text = crate::strings::get_builder(i, a)?;
    let chars = char_array(i, &text);
    let n = text.encode_utf16().count() as i32;
    let window = crate::spans::new_window(i, chars, 0, n)?;
    let e = i.alloc_value_array(2);
    i.heap.with_mut::<rustclr_core::ClrArray, _>(e, |arr| {
        arr.storage.set(0, &Value::Obj(window));
        arr.storage.set(1, &Value::I32(if n == 0 { 1 } else { 0 }));
    });
    Ok(Some(Value::Obj(e)))
}

/// The enumerator behind a receiver (a managed pointer to the struct local).
fn chunk_state(i: &mut Interpreter, a: &[Value]) -> ExecResult<rustclr_gc::Handle> {
    let v = match a.first() {
        Some(Value::Ref(r)) => i.load_indirect_public(r.clone())?,
        Some(v) => v.clone(),
        None => Value::Null,
    };
    v.as_handle().filter(|h| !h.is_null()).ok_or_else(rustclr_core::ExecutionError::null_reference)
}

/// `len` bytes at a raw pointer: a `Value::Ptr` into a byte buffer, or a
/// managed pointer to a `byte[]` element (`fixed (byte* p = array)`).
pub(crate) fn ptr_bytes(i: &mut Interpreter, v: &Value, len: usize) -> ExecResult<Vec<u8>> {
    use rustclr_core::{ArrayStorage, ByRef, ClrArray, ExecutionError};
    let (buf, off) = match v {
        Value::Ptr(p) if !p.is_null() && p.offset >= 0 => (p.buffer, p.offset as usize),
        Value::Ref(ByRef::ArrayElement { array, index }) => (*array, *index as usize),
        Value::NativeInt(n) | Value::I64(n) if rustclr_core::RawPtr::from_number(*n).is_some() => {
            let p = rustclr_core::RawPtr::from_number(*n).unwrap_or(rustclr_core::RawPtr::NULL);
            (p.buffer, p.offset as usize)
        }
        _ if len == 0 => return Ok(Vec::new()),
        other => return Err(ExecutionError::Unsupported(alloc::format!("byte pointer {other:?}"))),
    };
    i.heap
        .with::<ClrArray, _>(buf, |a| match &a.storage {
            ArrayStorage::U8(b) => b.get(off..off + len).map(|s| s.to_vec()),
            ArrayStorage::I8(b) => b.get(off..off + len).map(|s| s.iter().map(|x| *x as u8).collect()),
            _ => None,
        })
        .flatten()
        .ok_or_else(|| ExecutionError::Unsupported("a byte pointer into something other than bytes".into()))
}

/// Runs the native bound to `key` (one of `Type`'s, from a `TypeInfo` call).
fn forward(i: &mut Interpreter, key: &str, a: &[Value]) -> ExecResult<Option<Value>> {
    match i.native(key) {
        Some(f) => f(i, a),
        None => Err(rustclr_core::ExecutionError::MissingImplementation(alloc::format!("{key}"))),
    }
}

/// The characters of a `ReadOnlySpan<char>` / `ReadOnlyMemory<char>` argument.
pub(crate) fn span_text(i: &mut Interpreter, a: &[Value], n: usize) -> ExecResult<alloc::string::String> {
    let units = crate::spans::char_units(i, a, n)?;
    Ok(alloc::string::String::from_utf16_lossy(&units))
}

pub(crate) fn register(interp: &mut Interpreter) {
    register_as_bytes(interp);
    // `fixed (char* p = text)`: a copy of the characters plus the
    // terminating NUL .NET strings carry. Writes through the pointer do not
    // reach the string, which is immutable anyway.
    interp.register_native("System.String::GetPinnableReference()", |i, a| {
        let this = a.first().cloned().unwrap_or(Value::Null);
        let units = this
            .as_handle()
            .filter(|h| !h.is_null())
            .and_then(|h| i.heap.with::<rustclr_core::ClrString, _>(h, |s| s.units.clone()))
            .ok_or_else(ExecutionError::null_reference)?;
        let char_type = i.loader.primitive_type(rustclr_core::Primitive::Char);
        let array = i.alloc_array(char_type, units.len() + 1);
        i.heap.with_mut::<ClrArray, _>(array, |arr| {
            if let ArrayStorage::Char(dst) | ArrayStorage::U16(dst) = &mut arr.storage {
                dst[..units.len()].copy_from_slice(&units);
            }
        });
        Ok(Some(Value::Ref(rustclr_core::ByRef::ArrayElement { array, index: 0 })))
    });
    // `string.GetHashCode(ReadOnlySpan<char>)`: the hash `GetHashCode()` of
    // the same text gives, so spans and strings agree as dictionary keys.
    for k in ["System.String::GetHashCode/1", "System.String::GetHashCode(System.ReadOnlySpan`1<char>)"] {
        interp.register_native(k, |i, a| {
            let text = span_text(i, a, 0)?;
            Ok(Some(Value::I32(crate::strings::string_hash(&text))))
        });
    }
    interp.register_native("System.Reflection.IntrospectionExtensions::GetTypeInfo(System.Type)", |i, a| Ok(Some(arg(i, a, 0)?)));
    interp.register_native("System.Reflection.IntrospectionExtensions::GetTypeInfo/1", |i, a| Ok(Some(arg(i, a, 0)?)));
    interp.register_native("System.Reflection.TypeInfo::AsType()", |i, a| Ok(Some(arg(i, a, 0)?)));
    interp.register_native("System.Reflection.TypeInfo::GetDeclaredProperty(string)", |i, a| forward(i, "System.Type::GetProperty(string)", a));
    interp.register_native("System.Reflection.TypeInfo::GetDeclaredMethod(string)", |i, a| forward(i, "System.Type::GetMethod(string)", a));
    interp.register_native("System.Reflection.TypeInfo::GetDeclaredField(string)", |i, a| forward(i, "System.Type::GetField(string)", a));
    // `Encoding.GetString(byte*, int)`: System.Reflection.Metadata decodes
    // every name in a metadata blob this way.
    for k in ["System.Text.Encoding::GetString(byte*,int)", "System.Text.UTF8Encoding::GetString(byte*,int)"] {
        interp.register_native(k, |i, a| {
            let p = arg(i, a, 1)?;
            let n = arg_i64(i, a, 2)?.max(0) as usize;
            let bytes = ptr_bytes(i, &p, n)?;
            let text = alloc::string::String::from_utf8_lossy(&bytes).into_owned();
            Ok(Some(string_value(i, &text)))
        });
    }
    // `System.Runtime.CompilerServices.Unsafe`, the part Roslyn's collections
    // use. A managed pointer here is a path, not an address; the null
    // reference `Unsafe.AsRef<T>(null)` stays the native int 0 it was made
    // from.
    const UNSAFE: &str = "System.Runtime.CompilerServices.Unsafe::";
    for k in ["AsRef(void*)", "AsRef/1"] {
        interp.register_native(Box::leak(format!("{UNSAFE}{k}").into_boxed_str()), |i, a| Ok(Some(arg(i, a, 0)?)));
    }
    for k in ["AsPointer(!!0&)", "AsPointer/1"] {
        interp.register_native(Box::leak(format!("{UNSAFE}{k}").into_boxed_str()), |i, a| {
            Ok(Some(match a.first() {
                None | Some(Value::NativeInt(0) | Value::I32(0) | Value::I64(0) | Value::Null) => Value::NativeInt(0),
                // Into an array of numbers it can be told as an address.
                Some(v) => match (i.as_raw_pointer(v), v) {
                    (Some(p), _) => Value::Ptr(p),
                    (None, Value::Ref(r)) => Value::Ref(i.as_bytes(r.clone())),
                    (None, v) => v.clone(),
                },
            }))
        });
    }
    for k in ["IsNullRef(!!0&)", "IsNullRef/1"] {
        interp.register_native(Box::leak(format!("{UNSAFE}{k}").into_boxed_str()), |i, a| {
            let v = arg(i, a, 0)?;
            Ok(Some(Value::I32(matches!(v, Value::NativeInt(0) | Value::I32(0) | Value::I64(0) | Value::Null) as i32)))
        });
    }
    interp.register_native(Box::leak(format!("{UNSAFE}NullRef()").into_boxed_str()), |_, _| Ok(Some(Value::NativeInt(0))));
    interp.register_native(Box::leak(format!("{UNSAFE}SizeOf()").into_boxed_str()), |i, _| {
        let t = crate::extras::type_arg(i, 0).unwrap_or(i.loader.core().object);
        Ok(Some(Value::I32(i.size_of_public(t) as i32)))
    });
    interp.register_native("System.Text.StringBuilder::GetChunks()", get_chunks);
    interp.register_native("System.Text.StringBuilder+ChunkEnumerator::GetEnumerator()", |i, a| {
        let h = chunk_state(i, a)?;
        Ok(Some(Value::Obj(h)))
    });
    interp.register_native("System.Text.StringBuilder+ChunkEnumerator::MoveNext()", |i, a| {
        let h = chunk_state(i, a)?;
        let started = i.heap.with::<rustclr_core::ClrArray, _>(h, |arr| arr.storage.get(1)).flatten();
        let first = matches!(started, Some(Value::I32(0)));
        i.heap.with_mut::<rustclr_core::ClrArray, _>(h, |arr| arr.storage.set(1, &Value::I32(1)));
        Ok(Some(Value::I32(first as i32)))
    });
    interp.register_native("System.Text.StringBuilder+ChunkEnumerator::get_Current()", |i, a| {
        let h = chunk_state(i, a)?;
        let w = i.heap.with::<rustclr_core::ClrArray, _>(h, |arr| arr.storage.get(0)).flatten().unwrap_or(Value::Null);
        Ok(Some(w))
    });
    for name in [
        "System.Char::GetUnicodeCategory(char)",
        "System.Globalization.CharUnicodeInfo::GetUnicodeCategory(char)",
        "System.Globalization.CharUnicodeInfo::GetUnicodeCategory(int)",
    ] {
        interp.register_native(name, by_char);
    }
    for name in [
        "System.Char::GetUnicodeCategory(string,int)",
        "System.Globalization.CharUnicodeInfo::GetUnicodeCategory(string,int)",
    ] {
        interp.register_native(name, by_string);
    }
}

/// `MemoryMarshal.AsBytes(span)` and `Cast`: the same memory read as
/// something else.
pub(crate) fn register_as_bytes(interp: &mut Interpreter) {
    const MM: &str = "System.Runtime.InteropServices.MemoryMarshal";
    interp.register_native(alloc::format!("{MM}::AsBytes/1"), |i, a| {
        let byte = i.loader.primitive_type(rustclr_core::Primitive::Byte);
        let from = crate::extras::type_arg(i, 0);
        crate::spans::cast_window(i, a, from, byte)
    });
    interp.register_native(alloc::format!("{MM}::Cast/1"), |i, a| {
        let from = crate::extras::type_arg(i, 0);
        let to = crate::extras::type_arg(i, 1).unwrap_or(i.loader.core().object);
        crate::spans::cast_window(i, a, from, to)
    });
}

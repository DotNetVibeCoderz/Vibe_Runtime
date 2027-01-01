//! `System.IO.File` and `System.IO.Directory` over the host's file hooks
//! ([`rustclr_core::Host::file_read`] and friends).
//!
//! The host decides what a path means: `std::fs` on a desktop, the OS's own
//! file system under an embedder such as Buitenzorg's clrhost, nothing at all
//! on a board without one (then every file is missing and every write fails
//! with `IOException`, which is the truth there). Files are read and written
//! whole; text is UTF-8, a leading byte-order mark is dropped on read, and an
//! `Encoding` argument is accepted and ignored.

use rustclr_core::{ClrExceptionKind, ExecResult, ExecutionError, Interpreter, PathKind, Value};

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;

fn not_found(path: &str) -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::Managed("System.IO.FileNotFoundException".into()),
        format!("Could not find file '{path}'."),
    )
}

fn dir_not_found(path: &str) -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::Managed("System.IO.DirectoryNotFoundException".into()),
        format!("Could not find a part of the path '{path}'."),
    )
}

fn io(message: String) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::Io, message)
}

fn path_arg(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<String> {
    if a.get(at).map_or(true, |v| v.is_null()) {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'path')"));
    }
    let path = arg_string(i, a, at)?;
    if path.is_empty() {
        return Err(ExecutionError::exception(ClrExceptionKind::Argument, "The value cannot be an empty string. (Parameter 'path')"));
    }
    Ok(crate::paths::for_host(path))
}

/// `Directory.SetCurrentDirectory`.
pub(crate) fn set_current(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let path = path_arg(i, a, 0)?;
    if i.host.path_kind(&path) != PathKind::Directory || !crate::paths::set_current_dir(&path) {
        return Err(match i.host.path_kind(&path) {
            PathKind::Missing => dir_not_found(&path),
            _ => io(format!("The directory name is invalid. : '{path}'")),
        });
    }
    Ok(None)
}

fn read(i: &mut Interpreter, path: &str) -> ExecResult<Vec<u8>> {
    if i.host.path_kind(path) == PathKind::Directory {
        return Err(ExecutionError::exception(
            ClrExceptionKind::Managed("System.UnauthorizedAccessException".into()),
            format!("Access to the path '{path}' is denied."),
        ));
    }
    i.host.file_read(path).ok_or_else(|| not_found(path))
}

/// The text of a file: UTF-8, or what the mark at its start says.
fn text_of(bytes: Vec<u8>) -> String {
    fn wide(units: impl Iterator<Item = u16>) -> String {
        char::decode_utf16(units).map(|c| c.unwrap_or(char::REPLACEMENT_CHARACTER)).collect()
    }
    fn full(chars: impl Iterator<Item = u32>) -> String {
        chars.map(|c| char::from_u32(c).unwrap_or(char::REPLACEMENT_CHARACTER)).collect()
    }
    let two = |b: &[u8], of: fn([u8; 2]) -> u16| wide(b.chunks_exact(2).map(|p| of([p[0], p[1]])));
    let four = |b: &[u8], of: fn([u8; 4]) -> u32| full(b.chunks_exact(4).map(|p| of([p[0], p[1], p[2], p[3]])));
    let body = match &bytes[..] {
        [0xEF, 0xBB, 0xBF, rest @ ..] => rest.to_vec(),
        [0xFF, 0xFE, 0, 0, rest @ ..] => return four(rest, u32::from_le_bytes),
        [0, 0, 0xFE, 0xFF, rest @ ..] => return four(rest, u32::from_be_bytes),
        [0xFF, 0xFE, rest @ ..] => return two(rest, u16::from_le_bytes),
        [0xFE, 0xFF, rest @ ..] => return two(rest, u16::from_be_bytes),
        _ => bytes,
    };
    match String::from_utf8(body) {
        Ok(s) => s,
        Err(e) => String::from_utf8_lossy(e.as_bytes()).into_owned(),
    }
}

fn write(i: &mut Interpreter, path: &str, data: &[u8], append: bool) -> ExecResult<()> {
    if i.host.file_write(path, data, append) {
        return Ok(());
    }
    let parent = parent_of(path);
    if !parent.is_empty() && i.host.path_kind(&parent) == PathKind::Missing {
        return Err(dir_not_found(path));
    }
    Err(io(format!("Could not write the file '{path}'.")))
}

/// The directory part of `path` ('' when there is none).
fn parent_of(path: &str) -> String {
    match path.rfind(['/', '\\']) {
        Some(0) => path[..1].to_string(),
        Some(at) => path[..at].to_string(),
        None => String::new(),
    }
}

/// `dir` + separator + `name`, with the separator `dir` already uses.
fn join(dir: &str, name: &str) -> String {
    if dir.ends_with('/') || dir.ends_with('\\') {
        format!("{dir}{name}")
    } else {
        let sep = if dir.contains('\\') && !dir.contains('/') { '\\' } else { '/' };
        format!("{dir}{sep}{name}")
    }
}

/// The lines of `text`: each ends at "\n", "\r" or "\r\n", the last one at the end, too.
fn lines_of(text: &str) -> Vec<String> {
    let mut lines = Vec::new();
    let mut rest = text;
    while let Some(at) = rest.find(['\n', '\r']) {
        lines.push(rest[..at].to_string());
        rest = &rest[at + if rest[at..].starts_with("\r\n") { 2 } else { 1 }..];
    }
    if !rest.is_empty() {
        lines.push(rest.to_string());
    }
    lines
}

/// A directory and everything under it, deepest first.
fn delete_tree(i: &mut Interpreter, dir: &str) -> ExecResult<()> {
    let entries = i.host.dir_list(dir).ok_or_else(|| dir_not_found(dir))?;
    for (name, is_dir) in entries {
        let p = join(dir, &name);
        if is_dir {
            delete_tree(i, &p)?;
        } else if !i.host.path_delete(&p) {
            return Err(io(format!("Access to the path '{p}' is denied.")));
        }
    }
    if !i.host.path_delete(dir) {
        return Err(io(format!("The directory is not empty: '{dir}'.")));
    }
    Ok(())
}

fn list(i: &mut Interpreter, a: &[Value], dirs: bool) -> ExecResult<Option<Value>> {
    let dir = path_arg(i, a, 0)?;
    let entries = i.host.dir_list(&dir).ok_or_else(|| dir_not_found(&dir))?;
    let names: Vec<String> = entries.into_iter().filter(|(_, d)| *d == dirs).map(|(n, _)| join(&dir, &n)).collect();
    Ok(Some(Value::Obj(string_array(i, &names))))
}

/// `Exists(string)` for a file or a directory: false for null or "".
fn exists(i: &mut Interpreter, a: &[Value], kind: PathKind) -> ExecResult<Option<Value>> {
    let ok = match a.first() {
        Some(v) if !v.is_null() => {
            let p = arg_string(i, a, 0)?;
            !p.is_empty() && i.host.path_kind(&crate::paths::for_host(p)) == kind
        }
        _ => false,
    };
    Ok(Some(Value::I32(ok as i32)))
}

/// Whether two paths that are both there are one file on a disk that does not
/// tell capitals apart.
fn same_file(a: &str, b: &str) -> bool {
    let ignores_case = cfg!(any(windows, target_os = "macos", not(feature = "std")));
    a == b || ignores_case && a.to_lowercase() == b.to_lowercase()
}

fn write_text(i: &mut Interpreter, a: &[Value], append: bool) -> ExecResult<Option<Value>> {
    let p = path_arg(i, a, 0)?;
    let text = arg_string_or_empty(i, a, 1)?;
    // Half a surrogate pair is an error where a file is written.
    if text.contains('\u{FFFD}') && crate::extras::with_units(i, a, 1, |units| char::decode_utf16(units.iter().copied()).any(|c| c.is_err()))? {
        return crate::gaps::forward_static(i, "RustBCL.Further.System_IO_File", "Strictly", vec![a[0].clone(), a[1].clone(), Value::I32(append as i32)], false);
    }
    write(i, &p, text.as_bytes(), append)?;
    Ok(None)
}

fn copy(i: &mut Interpreter, a: &[Value], overwrite: bool) -> ExecResult<Option<Value>> {
    let from = path_arg(i, a, 0)?;
    let to = path_arg(i, a, 1)?;
    if !overwrite && i.host.path_kind(&to) != PathKind::Missing {
        return Err(io(format!("The file '{to}' already exists.")));
    }
    let data = read(i, &from)?;
    write(i, &to, &data, false)?;
    Ok(None)
}

pub fn register(interp: &mut Interpreter) {
    interp.register_native("System.IO.File::Exists(string)", |i, a| exists(i, a, PathKind::File));
    interp.register_native("System.IO.File::ReadAllBytes(string)", |i, a| {
        let p = path_arg(i, a, 0)?;
        let bytes = read(i, &p)?;
        Ok(Some(Value::Obj(byte_array(i, &bytes))))
    });
    // With an encoding: RustBCL.Types, Files.cs.
    for m in ["System.IO.File::ReadAllText(string)"] {
        interp.register_native(m, |i, a| {
            let p = path_arg(i, a, 0)?;
            let text = text_of(read(i, &p)?);
            Ok(Some(string_value(i, &text)))
        });
    }
    for m in ["System.IO.File::ReadAllLines(string)"] {
        interp.register_native(m, |i, a| {
            let p = path_arg(i, a, 0)?;
            let lines = lines_of(&text_of(read(i, &p)?));
            Ok(Some(Value::Obj(string_array(i, &lines))))
        });
    }
    interp.register_native("System.IO.File::WriteAllBytes(string,byte[])", |i, a| {
        let p = path_arg(i, a, 0)?;
        let data = arg_bytes(i, a, 1)?;
        write(i, &p, &data, false)?;
        Ok(None)
    });
    interp.register_native("System.IO.File::WriteAllText(string,string)", |i, a| write_text(i, a, false));
    interp.register_native("System.IO.File::AppendAllText(string,string)", |i, a| write_text(i, a, true));
    interp.register_native("System.IO.File::Delete(string)", |i, a| {
        // .NET: deleting a missing file is not an error.
        let p = path_arg(i, a, 0)?;
        if i.host.path_kind(&p) == PathKind::File && !i.host.path_delete(&p) {
            return Err(io(format!("Could not delete the file '{p}'.")));
        }
        Ok(None)
    });
    interp.register_native("System.IO.File::Copy(string,string)", |i, a| copy(i, a, false));
    interp.register_native("System.IO.File::Copy(string,string,bool)", |i, a| {
        let overwrite = arg_bool(i, a, 2)?;
        copy(i, a, overwrite)
    });
    interp.register_native("System.IO.File::Move(string,string)", |i, a| {
        let from = path_arg(i, a, 0)?;
        let to = path_arg(i, a, 1)?;
        if i.host.path_kind(&from) != PathKind::File {
            return Err(not_found(&from));
        }
        // Another spelling of its own name is no other file.
        if i.host.path_kind(&to) != PathKind::Missing && !same_file(&from, &to) {
            return Err(io("Cannot create a file when that file already exists.".into()));
        }
        if from == to || i.host.path_rename(&from, &to) {
            return Ok(None);
        }
        let parent = parent_of(&to);
        if !parent.is_empty() && i.host.path_kind(&parent) == PathKind::Missing {
            return Err(ExecutionError::exception(
                ClrExceptionKind::Managed("System.IO.DirectoryNotFoundException".into()),
                "Could not find a part of the path.",
            ));
        }
        // Another disk: its contents move.
        let data = read(i, &from)?;
        write(i, &to, &data, false)?;
        if !i.host.path_delete(&from) {
            return Err(io(format!("Could not delete the file '{from}'.")));
        }
        Ok(None)
    });

    interp.register_native("System.IO.FilePal::Length(string)", |i, a| {
        let path = path_arg(i, a, 0)?;
        let length = i.host.path_length(&path);
        Ok(Some(Value::I64(length.map_or(-1, |n| n as i64))))
    });

    interp.register_native("System.IO.FilePal::ReadAt(string,long,byte[],int,int)", |i, a| {
        let path = path_arg(i, a, 0)?;
        let (at, to, count) = (arg_i64(i, a, 1)?, arg_i32(i, a, 3)? as usize, arg_i32(i, a, 4)? as usize);
        let room = arg_handle(i, a, 2)?;
        let mut bytes = vec![0; count];
        let n = i.host.file_read_at(&path, at as u64, &mut bytes).ok_or_else(|| not_found(&path))?;
        i.heap.with_mut::<rustclr_core::ClrArray, _>(room, |r| r.storage.write_raw(to, &bytes[..n]));
        Ok(Some(Value::I32(n as i32)))
    });
    interp.register_native("System.IO.FilePal::WriteAt(string,long,byte[],int,int)", |i, a| {
        let path = path_arg(i, a, 0)?;
        let (at, from, count) = (arg_i64(i, a, 1)?, arg_i32(i, a, 3)? as usize, arg_i32(i, a, 4)? as usize);
        let bytes = arg_byte_range(i, a, 2, from, count)?;
        Ok(Some(Value::I32(i.host.file_write_at(&path, at as u64, &bytes) as i32)))
    });
    interp.register_native("System.IO.FilePal::SetLength(string,long)", |i, a| {
        let path = path_arg(i, a, 0)?;
        let length = arg_i64(i, a, 1)?;
        Ok(Some(Value::I32(i.host.file_set_length(&path, length as u64) as i32)))
    });

    interp.register_native("System.IO.FilePal::Close(string)", |i, a| {
        let path = path_arg(i, a, 0)?;
        i.host.file_close(&path);
        Ok(None)
    });

    // One time is kept, of the last write; where the host keeps none it is
    // 1601, which .NET says of a file that is not there.
    for kind in ["File", "Directory"] {
        for what in ["LastWrite", "Creation", "LastAccess"] {
            interp.register_native(format!("System.IO.{kind}::Get{what}Time(string)"), |i, a| written(i, a, true));
            interp.register_native(format!("System.IO.{kind}::Get{what}TimeUtc(string)"), |i, a| written(i, a, false));
        }
    }
    interp.register_native("System.IO.Directory::Move(string,string)", |i, a| {
        let from = path_arg(i, a, 0)?;
        let to = path_arg(i, a, 1)?;
        if i.host.path_kind(&from) == PathKind::Missing {
            return Err(dir_not_found(&from));
        }
        if i.host.path_kind(&to) != PathKind::Missing {
            return Err(io(format!("Cannot create '{to}' because a file or directory with the same name already exists.")));
        }
        if !i.host.path_rename(&from, &to) {
            return Err(io(format!("Could not move '{from}' to '{to}'.")));
        }
        Ok(None)
    });
    interp.register_native("System.IO.Path::GetTempFileName()", |i, a| {
        let folder = match i.native("System.IO.Path::GetTempPath()") {
            Some(f) => f(i, a)?.and_then(|v| v.as_handle()).and_then(|h| i.string_value(h)).unwrap_or_default(),
            None => String::new(),
        };
        i.host.dir_create(&folder);
        // By chance, as .NET does it: a name from the clock was the same for
        // two programs that asked at the same moment.
        loop {
            let name: String = crate::extras::random_u64(i).to_le_bytes()[..6].iter().map(|b| b"abcdefghijklmnopqrstuvwxyz012345"[*b as usize & 31] as char).collect();
            let path = format!("{folder}tmp{name}.tmp");
            if i.host.path_kind(&path) == PathKind::Missing {
                write(i, &path, &[], false)?;
                return Ok(Some(string_value(i, &path)));
            }
        }
    });

    interp.register_native("System.IO.Directory::Exists(string)", |i, a| exists(i, a, PathKind::Directory));
    // Returns null where .NET returns a DirectoryInfo: there is no
    // DirectoryInfo here, and the result is almost always discarded.
    interp.register_native("System.IO.Directory::CreateDirectory(string)", |i, a| {
        let p = path_arg(i, a, 0)?;
        if !i.host.dir_create(&p) {
            return Err(io(format!("Could not create the directory '{p}'.")));
        }
        Ok(Some(Value::Null))
    });
    interp.register_native("System.IO.Directory::Delete(string)", |i, a| {
        let p = path_arg(i, a, 0)?;
        if i.host.path_kind(&p) != PathKind::Directory {
            return Err(dir_not_found(&p));
        }
        if !i.host.path_delete(&p) {
            return Err(io(format!("The directory is not empty: '{p}'.")));
        }
        Ok(None)
    });
    interp.register_native("System.IO.Directory::Delete(string,bool)", |i, a| {
        let p = path_arg(i, a, 0)?;
        let recursive = arg_bool(i, a, 1)?;
        if i.host.path_kind(&p) != PathKind::Directory {
            return Err(dir_not_found(&p));
        }
        if recursive {
            delete_tree(i, &p)?;
        } else if !i.host.path_delete(&p) {
            return Err(io(format!("The directory is not empty: '{p}'.")));
        }
        Ok(None)
    });
    // The host's temporary folder with a trailing separator; without `std`
    // the conventional "/tmp/", which a host's file hooks may map anywhere.
    interp.register_native("System.IO.Path::GetTempPath()", |i, _a| {
        #[cfg(feature = "std")]
        {
            let mut text = std::env::temp_dir().to_string_lossy().into_owned();
            if !text.ends_with(['/', '\\']) {
                text.push('/');
            }
            return Ok(Some(string_value(i, &text)));
        }
        #[cfg(not(feature = "std"))]
        Ok(Some(string_value(i, "/tmp/")))
    });
    interp.register_native("System.IO.Directory::GetFiles(string)", |i, a| list(i, a, false));
    interp.register_native("System.IO.Directory::GetDirectories(string)", |i, a| list(i, a, true));
}

/// When a path was last written, as a `DateTime`.
fn written(i: &mut Interpreter, a: &[Value], local: bool) -> ExecResult<Option<Value>> {
    const TICKS_1970: i64 = 621_355_968_000_000_000;
    const TICKS_1601: i64 = 504_911_232_000_000_000;
    let path = path_arg(i, a, 0)?;
    let utc = match i.host.path_written(&path) {
        Some(millis) => TICKS_1970 + millis * 10_000,
        None => TICKS_1601,
    };
    if local {
        let here = i.host.utc_offset_minutes() as i64 * 600_000_000;
        return crate::datetime::date_value(utc + here, 2);
    }
    crate::datetime::date_value(utc, 1)
}

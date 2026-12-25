//! The natives of `RustBCL.Members`, whose C# answers for the members of the
//! framework's own types that have no native. See `Loader::stand_in`.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;
use rustclr_core::gc::Handle;
use rustclr_core::{Interpreter, Value};

/// Variables this process set or, with none, took away. The operating
/// system's own copy stays as it is: changing that while another thread reads
/// it is not safe.
static SET: Locked<Vec<(String, Option<String>)>> = Locked::new(Vec::new());

fn same(a: &str, b: &str) -> bool {
    if cfg!(windows) { a.eq_ignore_ascii_case(b) } else { a == b }
}

/// Sets an environment variable of this process before the program runs: a
/// host without an operating system's environment says so what its terminal
/// is (`TERM`, `COLORTERM`).
pub fn set_variable(name: &str, value: &str) {
    SET.with(|all| {
        all.retain(|(n, _)| !same(n, name));
        all.push((name.into(), Some(value.into())));
    });
}

/// An environment variable, as this process sees it.
pub(crate) fn variable(name: &str) -> Option<String> {
    if let Some(set) = SET.with(|all| all.iter().find(|(n, _)| same(n, name)).map(|(_, v)| v.clone())) {
        return set;
    }
    #[cfg(feature = "std")]
    if !name.is_empty() && !name.contains(['=', '\0']) {
        return std::env::var(name).ok();
    }
    None
}

pub(crate) fn register(interp: &mut Interpreter) {
    interp.register_native("RustBCL.Members.Known::Environment()", |i, _a| {
        #[allow(unused_mut)]
        let mut all: Vec<(String, String)> = Vec::new();
        #[cfg(feature = "std")]
        all.extend(std::env::vars_os().filter_map(|(n, v)| Some((n.into_string().ok()?, v.into_string().ok()?))).filter(|(n, _)| !n.is_empty() && !n.starts_with('=')));
        SET.with(|set| {
            all.retain(|(n, _)| !set.iter().any(|(s, _)| same(s, n)));
            all.extend(set.iter().filter_map(|(n, v)| Some((n.clone(), v.clone()?))));
        });
        let flat: Vec<String> = all.into_iter().flat_map(|(n, v)| [n, v]).collect();
        Ok(Some(Value::Obj(string_array(i, &flat))))
    });
    interp.register_native("RustBCL.Members.Known::SetEnvironment/2", |i, a| {
        let name = arg_string(i, a, 0)?;
        let value = arg_handle(i, a, 1)?;
        let value = if value.is_null() { None } else { Some(arg_string(i, a, 1)?) };
        SET.with(|all| {
            all.retain(|(n, _)| !same(n, &name));
            all.push((name, value));
        });
        Ok(None)
    });
    interp.register_native("RustBCL.Members.Known::Program()", |i, _a| {
        #[cfg(feature = "std")]
        if let Ok(path) = std::env::current_exe() {
            return Ok(Some(string_value(i, &path.to_string_lossy())));
        }
        let _ = &i;
        Ok(Some(Value::Null))
    });
    interp.register_native("RustBCL.Members.Known::SetWritten/2", |i, a| {
        let path = arg_string(i, a, 0)?;
        let time = arg_i64(i, a, 1)?;
        Ok(Some(Value::I32(i.host.path_set_written(&path, time) as i32)))
    });
    interp.register_native("RustBCL.Members.Known::Source/1", |i, a| {
        let task = arg_handle(i, a, 0)?;
        crate::tasks::source_of(i, task).map(|source| Some(Value::Obj(source)))
    });
    interp.register_native("RustBCL.Members.Known::Attach/1", |i, a| {
        let task = arg_handle(i, a, 0)?;
        crate::tasks::attach(i, task);
        Ok(None)
    });
    // What was running before is given back as it was: a task, and in the
    // options' bit whether it had children.
    interp.register_native("RustBCL.Members.Known::Enter/3", |i, a| {
        let (task, options) = (arg(i, a, 0)?.as_handle().unwrap_or(Handle::NULL), arg_i32(i, a, 1)?);
        let (before, denied) = crate::tasks::enter(i, task, options);
        if let Some(Value::Ref(out)) = a.get(2) {
            i.store_indirect_public(out.clone(), Value::I32(if denied { 8 } else { 0 }))?;
        }
        Ok(Some(if before.is_null() { Value::Null } else { Value::Obj(before) }))
    });
    interp.register_native("RustBCL.Members.Known::Running()", |i, _a| {
        let (task, _) = i.running_task;
        Ok(Some(if task.is_null() { Value::Null } else { Value::Obj(task) }))
    });
    interp.register_native("RustBCL.Members.Known::Finish/3", |i, a| {
        let (task, status, payload) = (arg_handle(i, a, 0)?, arg_i32(i, a, 1)?, arg(i, a, 2)?);
        crate::tasks::finish(i, task, status, payload)?;
        Ok(None)
    });
    interp.register_native("RustBCL.Members.Known::SetStatus/2", |i, a| {
        let (task, status) = (arg_handle(i, a, 0)?, arg_i32(i, a, 1)?);
        crate::tasks::say_status(i, task, status);
        Ok(None)
    });
}

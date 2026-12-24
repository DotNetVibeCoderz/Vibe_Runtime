//! Exception constructors only the full library has: the ones without
//! arguments, which carry .NET's own message for the type, and
//! `OperationCanceledException`, which knows the token that cancelled it.

use crate::runtime::store_exception_message;
use crate::support::*;
use rustclr_core::{ClrExceptionKind, ClrObject, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

/// `_cancellationToken`, after `Exception`'s own three fields.
const TOKEN: usize = 3;

const CANCELED: &str = "System.OperationCanceledException";
const TASK_CANCELED: &str = "System.Threading.Tasks.TaskCanceledException";

/// A cancellation exception that answers for the source that caused it.
pub(crate) fn canceled(i: &mut Interpreter, of_task: bool, message: &str, source: Handle) -> ExecutionError {
    let name = if of_task { TASK_CANCELED } else { CANCELED };
    let kind = ClrExceptionKind::Managed(name.into());
    let Some(ty) = i.loader.registry.find_type_by_name(name) else { return ExecutionError::exception(kind, message) };
    let object = i.with_roots(&[Value::Obj(source)], |i| {
        let object = i.alloc_object(ty);
        i.with_roots(&[Value::Obj(object)], |i| store_exception_message(i, object, message.into()));
        object
    });
    set_token(i, object, if source.is_null() { Value::Null } else { Value::Obj(source) });
    ExecutionError::Exception { kind, message: message.into(), object }
}

/// Whether it is a `TaskCanceledException`.
pub(crate) fn is_task_canceled(i: &mut Interpreter, exception: Handle) -> bool {
    let of = i.type_of(exception);
    let registry = &i.loader.registry;
    of.is_some_and(|t| registry.base_chain(t).any(|b| registry.ty(b).full_name() == TASK_CANCELED))
}

/// Whether it is an `OperationCanceledException`, or one derived from it.
pub(crate) fn is_canceled(i: &mut Interpreter, exception: Handle) -> bool {
    let of = i.type_of(exception);
    let registry = &i.loader.registry;
    of.is_some_and(|t| registry.base_chain(t).any(|b| registry.ty(b).full_name() == CANCELED))
}

/// What the `CancellationToken` of an `OperationCanceledException` is of.
pub(crate) fn token_of(i: &Interpreter, exception: Handle) -> Handle {
    let name = i.type_name_of(exception);
    if name != TASK_CANCELED && name != CANCELED {
        return Handle::NULL;
    }
    i.heap.with::<ClrObject, _>(exception, |o| o.fields.get(TOKEN).and_then(Value::as_handle)).flatten().unwrap_or(Handle::NULL)
}

fn set_token(i: &mut Interpreter, exception: Handle, token: Value) {
    i.heap.with_mut::<ClrObject, _>(exception, |o| {
        if o.fields.len() <= TOKEN {
            o.fields.resize(TOKEN + 1, Value::Null);
        }
        o.fields[TOKEN] = token;
    });
}

/// `(message, inner, token)`, each argument where it is of that kind: the
/// shorter overloads are `(token)` and `(message, token)`.
fn construct(i: &mut Interpreter, a: &[Value], default: &str) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    let last = a.len() - 1;
    let takes_token = crate::extras::param_type_name(i, last - 1).is_some_and(|n| n == "System.Threading.CancellationToken");
    let message = if last == 1 && takes_token { default.into() } else { arg_string(i, a, 1).unwrap_or_else(|_| default.into()) };
    if last >= 2 && !(last == 2 && takes_token) {
        crate::extras::exception_with_inner(i, &a[..3])?;
    }
    store_exception_message(i, this, message);
    if takes_token {
        let token = arg(i, a, last)?;
        set_token(i, this, token);
    }
    Ok(None)
}

macro_rules! without_arguments {
    ($interp:expr, $($name:literal => $message:literal,)*) => {
        $($interp.register_native(concat!($name, "::.ctor()"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            store_exception_message(i, this, $message.into());
            Ok(None)
        });)*
    };
}

pub(crate) fn register(interp: &mut Interpreter) {
    without_arguments! { interp,
        "System.InvalidOperationException" => "Operation is not valid due to the current state of the object.",
        "System.NotSupportedException" => "Specified method is not supported.",
        "System.NotImplementedException" => "The method or operation is not implemented.",
        "System.FormatException" => "One of the identified items was in an invalid format.",
        "System.IndexOutOfRangeException" => "Index was outside the bounds of the array.",
        "System.NullReferenceException" => "Object reference not set to an instance of an object.",
        "System.InvalidCastException" => "Specified cast is not valid.",
        "System.DivideByZeroException" => "Attempted to divide by zero.",
        "System.OverflowException" => "Arithmetic operation resulted in an overflow.",
        "System.ArithmeticException" => "Overflow or underflow in the arithmetic operation.",
        "System.TimeoutException" => "The operation has timed out.",
        "System.Threading.SynchronizationLockException" => "Object synchronization method was called from an unsynchronized block of code.",
        "System.UnauthorizedAccessException" => "Attempted to perform an unauthorized operation.",
        "System.IO.IOException" => "I/O error occurred.",
        "System.Collections.Generic.KeyNotFoundException" => "The given key was not present in the dictionary.",
        "System.OperationCanceledException" => "The operation was canceled.",
        "System.Threading.Tasks.TaskCanceledException" => "A task was canceled.",
    }
    // The single string is the message for each of these.
    for name in [
        "IndexOutOfRangeException", "NullReferenceException", "InvalidCastException", "DivideByZeroException",
        "OverflowException", "ArithmeticException", "UnauthorizedAccessException",
    ] {
        interp.register_native(crate::extras::k(format!("System.{name}::.ctor(string)")), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let message = arg_string_or_empty(i, a, 1)?;
            store_exception_message(i, this, message);
            Ok(None)
        });
    }
    for arity in 1..=3 {
        interp.register_native(crate::extras::k(format!("{CANCELED}::.ctor/{arity}")), |i, a| construct(i, a, "The operation was canceled."));
        interp.register_native(crate::extras::k(format!("{TASK_CANCELED}::.ctor/{arity}")), |i, a| construct(i, a, "A task was canceled."));
    }
    for name in [CANCELED, TASK_CANCELED] {
        interp.register_native(crate::extras::k(format!("{name}::get_CancellationToken()")), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let token = i.heap.with::<ClrObject, _>(this, |o| o.fields.get(TOKEN).cloned()).flatten();
            Ok(Some(token.unwrap_or(Value::Null)))
        });
    }
}

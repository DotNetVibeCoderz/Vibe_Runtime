//! `System.Reflection.EventInfo`: an event's accessors under its name.

use alloc::boxed::Box;
use alloc::format;
use alloc::vec::Vec;

use rustclr_core::interp::NativeFn;
use rustclr_core::{ClrExceptionKind, EventInfo, ExecResult, ExecutionError, Interpreter, MethodId, TypeId, Value};

use crate::reflection::{class_arguments, declaring_as_seen, described, id_array, member_id, method_type, new_member, run_method};
use crate::support::{arg, arg_i32, arg_string_or_empty, string_value};

const EVENT: &str = "System.Reflection.EventInfo";

fn key(ty: &str, member: &str) -> &'static str {
    Box::leak(format!("{ty}::{member}").into_boxed_str())
}

fn event(i: &mut Interpreter, a: &[Value]) -> ExecResult<EventInfo> {
    let id = member_id(i, a)?;
    Ok(i.loader.registry.event(id).clone())
}

/// The events of the type in argument 0 that these `BindingFlags` ask for.
fn events(i: &mut Interpreter, a: &[Value], flags: i32) -> ExecResult<Vec<(u32, TypeId)>> {
    const DECLARED_ONLY: i32 = 2;
    const INSTANCE: i32 = 4;
    const STATIC: i32 = 8;
    const PUBLIC: i32 = 16;
    const NON_PUBLIC: i32 = 32;
    const FLATTEN: i32 = 64;
    let ty = described(i, a, 0)?;
    let registry = &i.loader.registry;
    let mut found = registry.events_of(ty);
    found.retain(|&(event, on)| {
        let event = registry.event(event);
        let accessors = || [event.adder, event.remover, event.raiser].into_iter().flatten().map(|m| registry.method(m));
        let public = accessors().any(|m| m.flags & 7 == 6);
        let is_static = accessors().any(|m| m.is_static());
        // A base's private event is not this type's, nor its static ones
        // unless asked.
        let inherited = on != ty;
        flags & (if public { PUBLIC } else { NON_PUBLIC }) != 0
            && flags & (if is_static { STATIC } else { INSTANCE }) != 0
            && !(inherited && (flags & DECLARED_ONLY != 0 || accessors().all(|m| m.flags & 7 == 1) || is_static && flags & FLATTEN == 0))
    });
    Ok(found)
}

const DEFAULT: i32 = 4 | 8 | 16;

/// The accessor numbered `WHICH`: 0 adds, 1 removes, 2 raises.
fn of(event: &EventInfo, which: usize) -> Option<MethodId> {
    [event.adder, event.remover, event.raiser][which]
}

/// `GetAddMethod(bool)` and its like, or the property, which answers for a
/// private one too.
fn accessor<const WHICH: usize, const HIDDEN: bool>(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let hidden = HIDDEN || a.len() > 1 && arg_i32(i, a, 1)? != 0;
    let event = event(i, a)?;
    let method = of(&event, WHICH).filter(|m| hidden || i.loader.registry.method(*m).flags & 7 == 6);
    Ok(Some(match method {
        Some(m) => new_member(i, "MethodInfo", m.0, event.declaring_type),
        None => Value::Null,
    }))
}

fn handler_type(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<TypeId>> {
    let event = event(i, a)?;
    let Some(method) = event.adder.or(event.remover) else { return Ok(None) };
    let closed = class_arguments(i, a, event.declaring_type);
    Ok(method_type(i, method, Some(0), &closed))
}

fn change<const WHICH: usize>(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let event = event(i, a)?;
    let Some(method) = of(&event, WHICH).filter(|m| i.loader.registry.method(*m).flags & 7 == 6) else {
        return Err(ExecutionError::exception(ClrExceptionKind::InvalidOperation, format!("Cannot {0} the event handler since no public {0} method exists for the event.", ["add", "remove"][WHICH])));
    };
    let (target, handler) = (arg(i, a, 1)?, arg(i, a, 2)?);
    run_method(i, method, target, Vec::from([handler]), None, true)?;
    Ok(None)
}

pub(crate) fn register(interp: &mut Interpreter) {
    const TYPE: &str = "System.Type";
    for member in ["GetEvents()", "GetEvents/1"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let flags = if a.len() > 1 { arg_i32(i, a, 1)? } else { DEFAULT };
            let ty = described(i, a, 0)?;
            let ids: Vec<u32> = events(i, a, flags)?.into_iter().map(|e| e.0).collect();
            Ok(Some(id_array(i, "EventInfo", ty, &ids)))
        });
    }
    for member in ["GetEvent/1", "GetEvent/2"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let flags = if a.len() > 2 { arg_i32(i, a, 2)? } else { DEFAULT };
            let (ty, name) = (described(i, a, 0)?, arg_string_or_empty(i, a, 1)?);
            let found = events(i, a, flags)?.into_iter().map(|e| e.0).find(|e| {
                let event = &i.loader.registry.event(*e).name;
                *event == name || flags & 1 != 0 && event.eq_ignore_ascii_case(&name)
            });
            Ok(Some(match found {
                Some(id) => new_member(i, "EventInfo", id, ty),
                None => Value::Null,
            }))
        });
    }

    interp.register_native(key(EVENT, "get_Name()"), |i, a| {
        let name = event(i, a)?.name;
        Ok(Some(string_value(i, &name)))
    });
    interp.register_native(key(EVENT, "get_DeclaringType()"), |i, a| {
        let declaring = event(i, a)?.declaring_type;
        declaring_as_seen(i, a, declaring)
    });
    interp.register_native(key(EVENT, "get_Attributes()"), |i, a| Ok(Some(Value::I32(event(i, a)?.flags as i32))));
    interp.register_native(key(EVENT, "get_IsSpecialName()"), |i, a| Ok(Some(Value::I32((event(i, a)?.flags & 0x200 != 0) as i32))));
    interp.register_native(key(EVENT, "get_IsMulticast()"), |_, _| Ok(Some(Value::I32(1))));
    interp.register_native(key(EVENT, "get_EventHandlerType()"), |i, a| {
        Ok(Some(match handler_type(i, a)? {
            Some(ty) => Value::Obj(i.type_object(ty)),
            None => Value::Null,
        }))
    });
    interp.register_native(key(EVENT, "ToString()"), |i, a| {
        let ty = handler_type(i, a)?.map(|t| i.loader.registry.text_of(t)).unwrap_or_default();
        let name = event(i, a)?.name;
        Ok(Some(string_value(i, &format!("{ty} {name}"))))
    });
    let accessors: [(&str, NativeFn); 9] = [
        ("get_AddMethod()", accessor::<0, true>),
        ("GetAddMethod()", accessor::<0, false>),
        ("GetAddMethod/1", accessor::<0, false>),
        ("get_RemoveMethod()", accessor::<1, true>),
        ("GetRemoveMethod()", accessor::<1, false>),
        ("GetRemoveMethod/1", accessor::<1, false>),
        ("get_RaiseMethod()", accessor::<2, true>),
        ("GetRaiseMethod()", accessor::<2, false>),
        ("GetRaiseMethod/1", accessor::<2, false>),
    ];
    for (name, f) in accessors {
        interp.register_native(key(EVENT, name), f);
    }
    interp.register_native(key(EVENT, "AddEventHandler/2"), change::<0>);
    interp.register_native(key(EVENT, "RemoveEventHandler/2"), change::<1>);
}

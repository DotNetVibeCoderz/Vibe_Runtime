//! What real NuGet packages (Newtonsoft.Json, Humanizer, YamlDotNet, Serilog,
//! Microsoft.Extensions.DependencyInjection) call beyond what programs written
//! for RustCLR do.
//!
//! Most of it is C#: `RustBCL.Extras`, whose static classes the members of
//! native types forward to. The rest reads the registry.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::collections::{field, set_field, values_equal};
use crate::gaps::forward_static;
use crate::reflection::{described, new_member};
use crate::support::*;
use rustclr_core::types::{FieldId, MethodId, TypeId};
use rustclr_core::{ParameterOwner, ClrArray, ClrExceptionKind, ClrObject, ClrString, ExecResult, ExecutionError, Interpreter, Value};

const TYPE_EXTRAS: &str = "System.Reflection.TypeExtras";
const CONVERT: &str = "System.ConvertObjects";
const WRITERS: &str = "System.IO.ConsoleWriters";

/// `Console.SetOut` was called: what is written goes through the writer.
static REDIRECTED: core::sync::atomic::AtomicBool = core::sync::atomic::AtomicBool::new(false);

/// Console output, to the host unless the program put a writer in between.
pub(crate) fn emit(i: &mut Interpreter, text: &str) {
    if REDIRECTED.load(core::sync::atomic::Ordering::Relaxed) {
        let value = string_value(i, text);
        if let Ok(Some(Value::I32(1))) = forward_static(i, WRITERS, "Redirect", vec![value], false) {
            return;
        }
    }
    i.host.write_out(text);
}

/// The value with the type a native's key says it has: C# asks an `object`
/// what it is, and an `int` on the stack could be a `short`.
fn boxed(i: &mut Interpreter, type_name: &str, v: Value) -> Value {
    if v.as_handle().is_some() {
        return v;
    }
    match i.loader.registry.find_type_by_name(type_name) {
        Some(t) => Value::Obj(i.box_value(t, v)),
        None => v,
    }
}

fn unboxed(i: &Interpreter, h: rustclr_gc::Handle) -> Option<Value> {
    i.heap.with::<rustclr_core::ClrBox, _>(h, |b| b.value.clone())
}

fn member(i: &mut Interpreter, a: &[Value]) -> ExecResult<u32> {
    let h = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
    Ok(field(i, h, 0).as_i32().unwrap_or(0) as u32)
}

fn method_flags(i: &mut Interpreter, a: &[Value]) -> ExecResult<i32> {
    let id = MethodId(member(i, a)?);
    Ok(i.loader.registry.method(id).flags as i32)
}

fn not_negative(i: &mut Interpreter, a: &[Value]) -> ExecResult<f64> {
    Ok(match arg(i, a, 0)? {
        Value::I32(n) => n as f64,
        Value::I64(n) | Value::NativeInt(n) => n as f64,
        Value::F(f) => f,
        other => {
            let text = display(i, &other);
            text.parse().unwrap_or(0.0)
        }
    })
}

/// `ArgumentOutOfRangeException.ThrowIfX`: `holds` says when.
fn throw_if(i: &mut Interpreter, a: &[Value], name_at: usize, what: &str, holds: fn(f64, f64) -> bool) -> ExecResult<Option<Value>> {
    let value = not_negative(i, a)?;
    let other = if name_at == 2 { not_negative(i, &a[1..])? } else { 0.0 };
    if !holds(value, other) {
        return Ok(None);
    }
    let name = arg_string_or_empty(i, a, name_at).unwrap_or_default();
    let shown = arg(i, a, 0)?;
    let shown = display(i, &shown);
    let limit = if name_at == 2 {
        let o = arg(i, a, 1)?;
        format!(" '{}'", display(i, &o))
    } else {
        String::new()
    };
    Err(ExecutionError::exception(
        ClrExceptionKind::ArgumentOutOfRange,
        format!("{name} ('{shown}') must be {what}{limit}. (Parameter '{name}')\nActual value was {shown}."),
    ))
}

/// `value.TryFormat(span, out written, format, provider)` through the type's
/// own `ToString(format, provider)`.
fn try_format(i: &mut Interpreter, a: &[Value], type_name: &str) -> ExecResult<Option<Value>> {
    let spec = match a.get(3) {
        Some(_) => {
            let units = crate::spans::char_units(i, a, 3)?;
            String::from_utf16_lossy(&units)
        }
        None => String::new(),
    };
    let provider = if a.len() > 4 { arg(i, a, 4)? } else { Value::Null };
    let format = if spec.is_empty() { Value::Null } else { string_value(i, &spec) };
    let to_string = ["ToString/2", "ToString(string,System.IFormatProvider)"].iter().find_map(|m| i.native(&format!("{type_name}::{m}")));
    let text = match to_string {
        Some(f) => f(i, &[a[0].clone(), format, provider])?,
        None => {
            let v = arg(i, a, 0)?;
            let t = i.loader.registry.find_type_by_name(type_name);
            let s = crate::extras::format_value(i, &v, t, &spec);
            Some(string_value(i, &s))
        }
    };
    let units = text
        .and_then(|v| v.as_handle())
        .and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.units.clone()))
        .unwrap_or_default();
    let fits = crate::spans::write_units(i, a, 1, &units).is_ok();
    if let Some(Value::Ref(out)) = a.get(2) {
        i.store_indirect_public(out.clone(), Value::I32(if fits { units.len() as i32 } else { 0 }))?;
    }
    Ok(Some(Value::I32(fits as i32)))
}

/// The constructors of the exceptions nothing else gave any: every one of
/// them takes nothing, a message, or a message and what caused it.
fn register_remaining_exceptions(interp: &mut Interpreter) {
    let registry = &interp.loader.registry;
    let exception = interp.loader.core().exception;
    let names: Vec<String> = registry
        .iter_types()
        .filter(|t| t.id != exception && registry.base_chain(t.id).any(|b| b == exception))
        .map(|t| t.full_name())
        .collect();
    for name in names {
        for (shape, native) in [
            ("()", (|_i, _a| Ok(None)) as rustclr_core::NativeFn),
            ("(string)", crate::runtime::set_exception_message),
            ("/2", |i, a| match a.get(2).and_then(|v| v.as_handle()) {
                // `FileNotFoundException(message, fileName)`
                Some(h) if i.heap.with::<ClrString, _>(h, |_| ()).is_some() => {
                    let this = arg_handle(i, a, 0)?;
                    crate::runtime::set_exception_message(i, a)?;
                    // After `Exception`'s own two, where a class made of this
                    // one in C# has its fields.
                    if i.type_of(this).is_some_and(|t| i.loader.is_framework_type(t)) {
                        i.heap.with_mut::<ClrObject, _>(this, |o| {
                            o.fields.resize(3, Value::Null);
                            o.fields[2] = Value::Obj(h);
                        });
                    }
                    Ok(None)
                }
                _ => crate::extras::exception_with_inner(i, a),
            }),
        ] {
            let key = format!("{name}::.ctor{shape}");
            let by_count = format!("{name}::.ctor/1");
            if interp.native(&key).is_none() && (shape != "(string)" || interp.native(&by_count).is_none()) {
                interp.register_native(key, native);
            }
        }
    }
    // The name is in the message, as this library and .NET write it.
    for name in ["FileNotFoundException", "FileLoadException", "BadImageFormatException"] {
        let space = if name.starts_with('B') { "System" } else { "System.IO" };
        // (message, fileName, innerException)
        interp.register_native(format!("{space}.{name}::.ctor/3"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            crate::extras::exception_with_inner(i, &[a[0].clone(), a[1].clone(), a[3].clone()])?;
            if let (Some(file), true) = (a[2].as_handle(), i.type_of(this).is_some_and(|t| i.loader.is_framework_type(t))) {
                i.heap.with_mut::<ClrObject, _>(this, |o| {
                    o.fields.resize(3, Value::Null);
                    o.fields[2] = Value::Obj(file);
                });
            }
            Ok(None)
        });
        interp.register_native(format!("{space}.{name}::get_FileName()"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            if i.type_of(this).is_some_and(|t| i.loader.is_framework_type(t)) {
                if let Some(file) = i.heap.with::<ClrObject, _>(this, |o| o.fields.get(2).cloned()).flatten() {
                    return Ok(Some(file));
                }
            }
            let message = crate::runtime::exception_message(i, this);
            Ok(Some(match message.split('\'').nth(1) {
                Some(file) => string_value(i, file),
                None => Value::Null,
            }))
        });
    }
}

pub(crate) fn register(interp: &mut Interpreter) {
    register_remaining_exceptions(interp);
    // Forwarded with the arguments as they are.
    macro_rules! forward {
        ($($key:expr => $class:ident . $name:literal;)*) => {
            $(interp.register_native($key, |i, a| forward_static(i, $class, $name, a.to_vec(), false));)*
        };
    }
    forward! {
        "System.Type::GetInterface(string)" => TYPE_EXTRAS."GetInterface";
        "System.Type::GetInterface(string,bool)" => TYPE_EXTRAS."GetInterface";
        "System.Type::FindInterfaces/2" => TYPE_EXTRAS."FindInterfaces";
        "System.Type::GetMembers()" => TYPE_EXTRAS."GetMembers";
        "System.Type::GetMembers/1" => TYPE_EXTRAS."GetMembers";
        "System.Type::GetMember/1" => TYPE_EXTRAS."GetMember";
        "System.Type::GetMember/2" => TYPE_EXTRAS."GetMember";
        "System.Type::GetMember/3" => TYPE_EXTRAS."GetMember";
        "System.Type::GetProperty/3" => TYPE_EXTRAS."GetProperty";
        "System.Type::GetProperty/4" => TYPE_EXTRAS."GetProperty";
        "System.Type::GetProperty/6" => TYPE_EXTRAS."GetProperty";
        "System.Type::IsSubclassOf/1" => TYPE_EXTRAS."IsSubclassOf";
        "System.Type::GetTypeCode/1" => TYPE_EXTRAS."GetTypeCode";
        "System.Type::get_GenericTypeArguments()" => TYPE_EXTRAS."GenericTypeArguments";
        "System.Type::get_IsConstructedGenericType()" => TYPE_EXTRAS."IsConstructed";
        "System.Type::get_AssemblyQualifiedName()" => TYPE_EXTRAS."QualifiedName";
        "System.Type::GetArrayRank()" => TYPE_EXTRAS."Rank";
        "System.Type::get_Attributes()" => TYPE_EXTRAS."Attributes";
        "System.Reflection.Assembly::get_ExportedTypes()" => TYPE_EXTRAS."ExportedTypes";
        "System.Reflection.Assembly::GetExportedTypes()" => TYPE_EXTRAS."ExportedTypes";
        "System.Reflection.MethodInfo::GetBaseDefinition()" => TYPE_EXTRAS."BaseDefinition";
        "System.Reflection.TypeInfo::get_DeclaredConstructors()" => TYPE_EXTRAS."DeclaredConstructors";
        "System.Reflection.TypeInfo::get_DeclaredMethods()" => TYPE_EXTRAS."DeclaredMethods";
        "System.Reflection.TypeInfo::GetDeclaredMethods(string)" => TYPE_EXTRAS."DeclaredMethods";
        "System.Reflection.TypeInfo::get_DeclaredProperties()" => TYPE_EXTRAS."DeclaredProperties";
        "System.Reflection.TypeInfo::get_DeclaredFields()" => TYPE_EXTRAS."DeclaredFields";
        "System.Reflection.TypeInfo::get_ImplementedInterfaces()" => TYPE_EXTRAS."ImplementedInterfaces";
        "System.Convert::IsDBNull(object)" => CONVERT."IsDBNull";
        "System.Console::get_Out()" => WRITERS."Out";
        "System.Console::get_Error()" => WRITERS."Error";
    }
    interp.register_native("System.Console::SetOut/1", |i, a| {
        forward_static(i, WRITERS, "SetOut", a.to_vec(), false)?;
        REDIRECTED.store(true, core::sync::atomic::Ordering::Relaxed);
        Ok(None)
    });
    interp.register_native("System.Console::SetError/1", |i, a| forward_static(i, WRITERS, "SetError", a.to_vec(), false));
    interp.register_native("System.IO.ConsoleWriters::Raw(string,bool)", |i, a| {
        let text = arg_string_or_empty(i, a, 0)?;
        if arg_bool(i, a, 1)? {
            i.host.write_err(&text);
        } else {
            i.host.write_out(&text);
        }
        Ok(None)
    });
    if !cfg!(managed_members) {
        without_a_terminal(interp);
    }

    register_types(interp);
    register_members(interp);
    register_conversions(interp);
    register_values(interp);
    register_tasks(interp);
}

/// A runtime that carries no `RustBCL.Members` has no terminal to ask: a
/// program that colours its text only on one gets plain text.
fn without_a_terminal(interp: &mut Interpreter) {
    for name in ["get_IsOutputRedirected()", "get_IsErrorRedirected()", "get_IsInputRedirected()"] {
        interp.register_native(format!("System.Console::{name}"), |_i, _a| Ok(Some(Value::I32(1))));
    }
    for name in ["set_ForegroundColor/1", "set_BackgroundColor/1", "set_CursorVisible/1"] {
        interp.register_native(format!("System.Console::{name}"), |_i, _a| Ok(None));
    }
    interp.register_native("System.Console::get_ForegroundColor()", |_i, _a| Ok(Some(Value::I32(7))));
    interp.register_native("System.Console::get_BackgroundColor()", |_i, _a| Ok(Some(Value::I32(0))));
}

/// `Task.Factory.StartNew(delegate[, state][, token][, options][, scheduler])`.
/// Unlike `Task.Run` it does not unwrap an async delegate's task.
fn register_tasks(interp: &mut Interpreter) {
    const FACTORY: &str = "System.Threading.Tasks.TaskFactory";
    interp.register_native("System.Threading.Tasks.Task::get_Factory()", |i, _a| match i.loader.registry.find_type_by_name(FACTORY) {
        Some(t) => Ok(Some(Value::Obj(i.alloc_object(t)))),
        None => Ok(Some(Value::Null)),
    });
    interp.register_native(format!("{FACTORY}::.ctor()"), |_i, _a| Ok(None));
    // `[scheduler, token, creation options, continuation options]`, for tasks
    // that are started without their own.
    for count in [1, 2, 4] {
        interp.register_native(format!("{FACTORY}::.ctor/{count}"), |i, a| {
            let factory = arg_handle(i, a, 0)?;
            let of = i.current_native_method().map(|m| i.loader.registry.method(m)).map(|m| (m.assembly, m.signature.params.clone()));
            let (assembly, params) = of.ok_or_else(ExecutionError::null_reference)?;
            for (n, param) in params.iter().enumerate() {
                let slot = match i.loader.reflect_type_sig(assembly, param).map(|t| i.loader.registry.ty(t).name.clone()).as_deref() {
                    Some("TaskScheduler") => 0,
                    Some("CancellationToken") => 1,
                    Some("TaskCreationOptions") => 2,
                    Some("TaskContinuationOptions") => 3,
                    _ => continue,
                };
                let value = arg(i, a, n + 1)?;
                set_field(i, factory, slot, value);
            }
            Ok(None)
        });
    }
    for (slot, name) in ["get_Scheduler()", "get_CancellationToken()", "get_CreationOptions()", "get_ContinuationOptions()"].into_iter().enumerate() {
        let read: rustclr_core::NativeFn = match slot {
            0 => |i, a| { let h = arg_handle(i, a, 0)?; Ok(Some(field(i, h, 0))) },
            1 => |i, a| { let h = arg_handle(i, a, 0)?; Ok(Some(field(i, h, 1))) },
            2 => |i, a| { let h = arg_handle(i, a, 0)?; Ok(Some(Value::I32(field(i, h, 2).as_i32().unwrap_or(0)))) },
            _ => |i, a| { let h = arg_handle(i, a, 0)?; Ok(Some(Value::I32(field(i, h, 3).as_i32().unwrap_or(0)))) },
        };
        interp.register_native(format!("{FACTORY}::{name}"), read);
    }
    for count in 1..=5 {
        interp.register_native(format!("{FACTORY}::StartNew/{count}"), |i, a| {
            let body = arg(i, a, 1)?;
            let extras = crate::tasks::extras(i, a, 2)?;
            crate::tasks::start(i, body, extras, false)
        });
    }
}

fn register_types(interp: &mut Interpreter) {
    // Type.GetType(name, throwOnError[, ignoreCase]) and the assembly's.
    for name in ["System.Type::GetType(string,bool)", "System.Type::GetType(string,bool,bool)", "System.Reflection.Assembly::GetType(string,bool)", "System.Reflection.Assembly::GetType(string,bool,bool)"] {
        interp.register_native(name, |i, a| {
            // the assembly's own members have a receiver first
            let on_assembly = arg(i, a, 0)?.as_handle().is_some_and(|h| i.heap.with::<ClrString, _>(h, |_| ()).is_none());
            let mut args = a.to_vec();
            args.truncate(if on_assembly { 3 } else { 2 });
            forward_static(i, TYPE_EXTRAS, if on_assembly { "GetTypeOf" } else { "GetType" }, args, false)
        });
    }
    interp.register_native("System.Type::get_IsByRef()", |i, a| {
        let t = described(i, a, 0)?;
        Ok(Some(Value::I32((i.loader.registry.ty(t).kind == rustclr_core::TypeKind::Pointer) as i32)))
    });
    interp.register_native("System.Type::get_IsGenericParameter()", |i, a| {
        let t = described(i, a, 0)?;
        Ok(Some(Value::I32(i.loader.parameter_owner(t).is_some() as i32)))
    });
    interp.register_native("System.Type::get_IsGenericTypeParameter()", |i, a| {
        let t = described(i, a, 0)?;
        Ok(Some(Value::I32(matches!(i.loader.parameter_owner(t), Some(ParameterOwner::Type(_))) as i32)))
    });
    interp.register_native("System.Type::get_IsGenericMethodParameter()", |i, a| {
        let t = described(i, a, 0)?;
        Ok(Some(Value::I32(matches!(i.loader.parameter_owner(t), Some(ParameterOwner::Method(_))) as i32)))
    });
    interp.register_native("System.Type::get_GenericParameterPosition()", |i, a| {
        let t = parameter(i, a)?;
        Ok(Some(Value::I32(i.loader.registry.ty(t).token.row() as i32 - 1)))
    });
    interp.register_native("System.Type::get_GenericParameterAttributes()", |i, a| {
        let t = parameter(i, a)?;
        Ok(Some(Value::I32(i.loader.parameter_flags(t) as i32)))
    });
    interp.register_native("System.Type::get_DeclaringMethod()", |i, a| {
        let t = parameter(i, a)?;
        Ok(Some(match i.loader.parameter_owner(t) {
            Some(ParameterOwner::Method(m)) => {
                let declaring = i.loader.registry.method(m).declaring_type;
                new_member(i, "MethodInfo", m.0, declaring)
            }
            _ => Value::Null,
        }))
    });
    interp.register_native("System.Type::GetGenericParameterConstraints()", |i, a| {
        let t = parameter(i, a)?;
        let types = i.loader.parameter_constraints(t);
        let type_type = i.loader.registry.find_type_by_name("System.Type").unwrap_or(i.loader.core().object);
        let array = i.alloc_array(type_type, types.len());
        i.with_roots(&[Value::Obj(array)], |i| {
            for (n, t) in types.into_iter().enumerate() {
                let h = i.type_object(t);
                i.heap.with_mut::<ClrArray, _>(array, |x| x.storage.set(n, &Value::Obj(h)));
            }
        });
        Ok(Some(Value::Obj(array)))
    });
    /// The type parameter argument 0 is.
    fn parameter(i: &mut Interpreter, a: &[Value]) -> ExecResult<TypeId> {
        let t = described(i, a, 0)?;
        match i.loader.parameter_owner(t) {
            Some(_) => Ok(t),
            None => Err(ExecutionError::exception(ClrExceptionKind::InvalidOperation, "Method may only be called on a Type for which Type.IsGenericParameter is true.")),
        }
    }
    interp.register_native("System.Type::MakeByRefType()", |i, a| {
        let t = described(i, a, 0)?;
        let by_ref = i.loader.by_ref_type_of(t);
        Ok(Some(Value::Obj(i.type_object(by_ref))))
    });
    for name in ["get_IsPointer()", "get_IsByRefLike()", "get_IsCOMObject()", "get_IsMarshalByRef()", "get_IsContextful()", "get_IsPointer()"] {
        interp.register_native(format!("System.Type::{name}"), |_i, _a| Ok(Some(Value::I32(0))));
    }
    interp.register_native("System.Type::get_HasElementType()", |i, a| {
        let t = described(i, a, 0)?;
        let ty = i.loader.registry.ty(t);
        Ok(Some(Value::I32((ty.is_array() || ty.kind == rustclr_core::TypeKind::Pointer) as i32)))
    });
    interp.register_native("System.Type::MakeArrayType()", |i, a| {
        let t = described(i, a, 0)?;
        let array = i.loader.array_type_of(t);
        let h = i.type_object(array);
        Ok(Some(Value::Obj(h)))
    });

    interp.register_native("System.Reflection.TypeInfo::get_GenericTypeParameters()", |i, a| match i.native("System.Type::GetGenericArguments()") {
        Some(f) => f(i, a),
        None => Ok(Some(Value::Null)),
    });
    interp.register_native("System.Reflection.TypeInfo::IsAssignableFrom/1", |i, a| match i.native("System.Type::IsAssignableFrom/1") {
        Some(f) => f(i, a),
        None => Ok(Some(Value::I32(0))),
    });
    for name in ["get_IsDynamic()", "get_IsCollectible()"] {
        interp.register_native(format!("System.Reflection.Assembly::{name}"), |_i, _a| Ok(Some(Value::I32(0))));
    }
    for name in ["get_Location()", "get_CodeBase()"] {
        interp.register_native(format!("System.Reflection.Assembly::{name}"), |i, a| {
            let id = member(i, a)?;
            let file = i.loader.assembly(rustclr_core::AssemblyId(id)).location.clone().unwrap_or_default();
            Ok(Some(string_value(i, &file)))
        });
    }
    interp.register_native("System.Reflection.Assembly::get_ManifestModule()", |i, a| {
        let id = member(i, a)?;
        Ok(Some(crate::reflection::new_assembly(i, "Module", rustclr_core::AssemblyId(id))))
    });
    interp.register_native("System.Reflection.Assembly::GetReferencedAssemblies()", |i, a| {
        let id = member(i, a)?;
        let names = i.loader.assembly(rustclr_core::AssemblyId(id)).references.clone();
        let mut all = Vec::with_capacity(names.len());
        let mark = i.kept();
        for name in &names {
            let one = crate::reflection::named_assembly(i, name)?;
            i.keep(one.clone());
            all.push(one);
        }
        let name_type = i.loader.type_or_offer("System.Reflection.AssemblyName")?.unwrap_or(i.loader.core().object);
        let array = i.alloc_array(name_type, all.len());
        i.heap.with_mut::<ClrArray, _>(array, |x| {
            for (n, one) in all.iter().enumerate() {
                x.storage.set(n, one);
            }
        });
        i.release(mark);
        Ok(Some(Value::Obj(array)))
    });
    #[cfg(not(managed_core))]
    register_assembly_name(interp);
}

/// What the plain `AssemblyName` says of its culture and key: nothing.
#[cfg(not(managed_core))]
fn register_assembly_name(interp: &mut Interpreter) {
    for name in ["get_CultureName()", "get_CultureInfo()"] {
        interp.register_native(format!("System.Reflection.AssemblyName::{name}"), |i, _a| Ok(Some(string_value(i, ""))));
    }
    for name in ["GetPublicKey()", "GetPublicKeyToken()"] {
        interp.register_native(format!("System.Reflection.AssemblyName::{name}"), |i, _a| {
            let byte = i.loader.primitive_type(rustclr_core::Primitive::Byte);
            Ok(Some(Value::Obj(i.alloc_array(byte, 0))))
        });
    }
}

fn register_members(interp: &mut Interpreter) {
    for full in ["System.Reflection.MethodInfo", "System.Reflection.ConstructorInfo", "System.Reflection.MethodBase"] {
        interp.register_native(format!("{full}::get_Attributes()"), |i, a| Ok(Some(Value::I32(method_flags(i, a)?))));
        interp.register_native(format!("{full}::get_IsFinal()"), |i, a| Ok(Some(Value::I32((method_flags(i, a)? & 0x20 != 0) as i32))));
        interp.register_native(format!("{full}::get_IsPrivate()"), |i, a| Ok(Some(Value::I32((method_flags(i, a)? & 7 == 1) as i32))));
        interp.register_native(format!("{full}::get_IsAssembly()"), |i, a| Ok(Some(Value::I32((method_flags(i, a)? & 7 == 3) as i32))));
        interp.register_native(format!("{full}::get_IsFamily()"), |i, a| Ok(Some(Value::I32((method_flags(i, a)? & 7 == 4) as i32))));
        interp.register_native(format!("{full}::get_IsFamilyOrAssembly()"), |i, a| Ok(Some(Value::I32((method_flags(i, a)? & 7 == 5) as i32))));
        interp.register_native(format!("{full}::get_IsFamilyAndAssembly()"), |i, a| Ok(Some(Value::I32((method_flags(i, a)? & 7 == 2) as i32))));
        interp.register_native(format!("{full}::get_IsSpecialName()"), |i, a| Ok(Some(Value::I32((method_flags(i, a)? & 0x800 != 0) as i32))));
        interp.register_native(format!("{full}::get_IsHideBySig()"), |i, a| Ok(Some(Value::I32((method_flags(i, a)? & 0x80 != 0) as i32))));
        interp.register_native(format!("{full}::get_IsConstructor()"), |i, a| {
            let id = MethodId(member(i, a)?);
            Ok(Some(Value::I32((i.loader.registry.method(id).name == ".ctor") as i32)))
        });
        for name in ["get_IsGenericMethodDefinition()", "get_ContainsGenericParameters()"] {
            interp.register_native(format!("{full}::{name}"), |i, a| {
                let id = MethodId(member(i, a)?);
                let m = i.loader.registry.method(id);
                Ok(Some(Value::I32((m.signature.generic_param_count > 0 && m.generic_args.is_empty()) as i32)))
            });
        }
        interp.register_native(format!("{full}::get_IsGenericMethod()"), |i, a| {
            let id = MethodId(member(i, a)?);
                let m = i.loader.registry.method(id);
            Ok(Some(Value::I32((m.signature.generic_param_count > 0) as i32)))
        });
    }
    interp.register_native("System.Reflection.MethodInfo::MakeGenericMethod/1", |i, a| {
        let id = MethodId(member(i, a)?);
        let given = arg_handle(i, a, 1)?;
        let types: Vec<TypeId> = array_values(i, given)
            .iter()
            .map(|v| v.as_handle().and_then(|h| i.type_from_object(h)).ok_or_else(ExecutionError::null_reference))
            .collect::<ExecResult<_>>()?;
        let info = i.loader.registry.method(id);
        let (wanted, declaring) = (info.signature.generic_param_count as usize, info.declaring_type);
        if wanted == 0 || !info.generic_args.is_empty() {
            return Err(ExecutionError::exception(
                ClrExceptionKind::InvalidOperation,
                format!("{} is not a GenericMethodDefinition. MakeGenericMethod may only be called on a method for which MethodBase.IsGenericMethodDefinition is true.", info.name),
            ));
        }
        if wanted != types.len() {
            return Err(ExecutionError::exception(
                ClrExceptionKind::Argument,
                format!("The type or method has {wanted} generic parameter(s), but {} generic argument(s) were provided. A generic argument must be provided for each generic parameter.", types.len()),
            ));
        }
        let made = i.loader.instantiate_method(id, &types);
        let h = arg_handle(i, a, 0)?;
        let reached = field(i, h, 1);
        let out = new_member(i, "MethodInfo", made.index() as u32, declaring);
        if let Some(h) = out.as_handle() {
            set_field(i, h, 1, reached);
        }
        Ok(Some(out))
    });
    interp.register_native("System.Reflection.MethodInfo::GetGenericArguments()", |i, a| {
        let id = MethodId(member(i, a)?);
        let info = i.loader.registry.method(id);
        let (count, given) = (info.signature.generic_param_count as usize, info.generic_args.clone());
        let object = i.loader.core().object;
        let type_type = i.loader.registry.find_type_by_name("System.Type").unwrap_or(object);
        let array = i.alloc_array(type_type, count);
        i.with_roots(&[Value::Obj(array)], |i| {
            for n in 0..count {
                let of = given.get(n).copied().unwrap_or_else(|| i.loader.method_parameter_of(id, n as u32));
                let h = i.type_object(of);
                i.heap.with_mut::<ClrArray, _>(array, |x| x.storage.set(n, &Value::Obj(h)));
            }
        });
        Ok(Some(Value::Obj(array)))
    });
    // The return value as a parameter: position 255 of the packed id.
    interp.register_native("System.Reflection.MethodInfo::get_ReturnParameter()", |i, a| {
        let id = member(i, a)?;
        let declaring = i.loader.registry.method(MethodId(id)).declaring_type;
        Ok(Some(new_member(i, "ParameterInfo", id << 8 | 0xFF, declaring)))
    });
    interp.register_native("System.Reflection.ParameterInfo::get_Member()", |i, a| {
        if let Some(own) = crate::reflection::own_parameter(i, a, 5) {
            return Ok(Some(own));
        }
        let id = member(i, a)? >> 8;
        let info = i.loader.registry.method(MethodId(id));
        let (kind, declaring) = (if info.name.starts_with('.') { "ConstructorInfo" } else { "MethodInfo" }, info.declaring_type);
        Ok(Some(new_member(i, kind, id, declaring)))
    });
    interp.register_native("System.Reflection.ParameterInfo::get_IsOut()", |i, a| Ok(Some(Value::I32((parameter_flags(i, a)? & 2 != 0) as i32))));
    interp.register_native("System.Reflection.ParameterInfo::get_IsIn()", |i, a| Ok(Some(Value::I32((parameter_flags(i, a)? & 1 != 0) as i32))));
    interp.register_native("System.Reflection.ParameterInfo::get_Attributes()", |i, a| Ok(Some(Value::I32(parameter_flags(i, a)?))));
    for (name, access) in [("get_IsPrivate()", 1u16), ("get_IsFamilyAndAssembly()", 2), ("get_IsAssembly()", 3), ("get_IsFamily()", 4), ("get_IsFamilyOrAssembly()", 5)] {
        let f: rustclr_core::interp::NativeFn = match access {
            1 => |i, a| field_access(i, a, 1),
            2 => |i, a| field_access(i, a, 2),
            3 => |i, a| field_access(i, a, 3),
            5 => |i, a| field_access(i, a, 5),
            _ => |i, a| field_access(i, a, 4),
        };
        interp.register_native(format!("System.Reflection.FieldInfo::{name}"), f);
    }
    interp.register_native("System.Reflection.FieldInfo::get_Attributes()", |i, a| {
        let id = FieldId(member(i, a)?);
        Ok(Some(Value::I32(i.loader.registry.field(id).flags as i32)))
    });
    for full in ["MemberInfo", "MethodInfo", "FieldInfo", "PropertyInfo", "EventInfo", "ParameterInfo", "ConstructorInfo", "Assembly", "Module"] {
        for name in ["GetCustomAttributesData()", "get_CustomAttributes()"] {
            interp.register_native(format!("System.Reflection.{full}::{name}"), |i, a| forward_static(i, "System.Reflection.CustomAttributeData", "Of", a.to_vec(), false));
        }
    }
    interp.register_native("System.Runtime.CompilerServices.RuntimeHelpers::GetUninitializedObject/1", |i, a| {
        if arg(i, a, 0)?.as_handle().is_none_or(|h| h.is_null()) {
            return Err(crate::linq::argument_null("type"));
        }
        let t = described(i, a, 0)?;
        crate::reflection::uninitialized(i, t).map(Some)
    });
    interp.register_native("System.Runtime.CompilerServices.RuntimeHelpers::TryEnsureSufficientExecutionStack()", |_i, _a| Ok(Some(Value::I32(1))));
    // Attribute.GetCustomAttribute(element, type[, inherit]) and its like.
    /// `inherit`, the last argument where there is one.
    fn inherit(i: &mut Interpreter, a: &[Value]) -> ExecResult<Value> {
        let last = arg(i, a, a.len() - 1)?;
        Ok(Value::I32(last.as_i32().unwrap_or(1)))
    }
    for name in ["GetCustomAttribute/2", "GetCustomAttribute/3"] {
        interp.register_native(format!("System.Attribute::{name}"), |i, a| {
            let inherit = inherit(i, a)?;
            forward_static(i, TYPE_EXTRAS, "AttributeOf", vec![a[0].clone(), a[1].clone(), inherit], false)
        });
    }
    interp.register_native("System.Attribute::GetCustomAttributes/1", |i, a| forward_static(i, TYPE_EXTRAS, "AttributesOf", vec![a[0].clone(), Value::Null, Value::I32(1)], false));
    for name in ["GetCustomAttributes/2", "GetCustomAttributes/3"] {
        interp.register_native(format!("System.Attribute::{name}"), |i, a| {
            // (element, Type) or (element, bool)
            let kind = if arg(i, a, 1)?.as_handle().is_some() { a[1].clone() } else { Value::Null };
            let inherit = inherit(i, a)?;
            forward_static(i, TYPE_EXTRAS, "AttributesOf", vec![a[0].clone(), kind, inherit], false)
        });
    }
    for name in ["IsDefined/2", "IsDefined/3"] {
        interp.register_native(format!("System.Attribute::{name}"), |i, a| {
            let inherit = inherit(i, a)?;
            let found = forward_static(i, TYPE_EXTRAS, "AttributesOf", vec![a[0].clone(), a[1].clone(), inherit], false)?;
            let n = found.and_then(|v| v.as_handle()).and_then(|h| i.heap.with::<ClrArray, _>(h, |x| x.len())).unwrap_or(0);
            Ok(Some(Value::I32((n > 0) as i32)))
        });
    }
}

fn lower_unit(unit: u16) -> u16 {
    char::from_u32(unit as u32).and_then(|c| c.to_lowercase().next()).map_or(unit, |c| c as u32 as u16)
}

fn upper_unit(unit: u16) -> u16 {
    let mut upper = match char::from_u32(unit as u32) {
        Some(c) => c.to_uppercase(),
        None => return unit,
    };
    // One that becomes two letters stays as it is, as .NET has it.
    match (upper.next(), upper.next()) {
        (Some(c), None) => c as u32 as u16,
        _ => unit,
    }
}

fn field_access(i: &mut Interpreter, a: &[Value], access: u16) -> ExecResult<Option<Value>> {
    let id = FieldId(member(i, a)?);
    Ok(Some(Value::I32((i.loader.registry.field(id).flags & 7 == access) as i32)))
}

/// `ParameterAttributes`: [In], [Out], [Optional] and whether there is a default.
pub(crate) fn parameter_flags(i: &mut Interpreter, a: &[Value]) -> ExecResult<i32> {
    if let Some(own) = crate::reflection::own_parameter(i, a, 2) {
        return Ok(own.as_i32().unwrap_or(0));
    }
    let packed = member(i, a)?;
    let info = i.loader.registry.method(MethodId(packed >> 8));
    let (assembly, row) = (info.assembly, info.token.row());
    Ok(i.loader.assembly(assembly).param_flags.get(&(row, (packed & 0xFF) as u16)).copied().unwrap_or(0) as i32)
}

fn register_conversions(interp: &mut Interpreter) {
    // Convert.ToX(object[, provider]).
    macro_rules! convert {
        ($($name:literal)*) => {
            $(
                interp.register_native(concat!("System.Convert::", $name, "(object)"), |i, a| forward_static(i, CONVERT, $name, vec![a[0].clone(), Value::Null], false));
                interp.register_native(concat!("System.Convert::", $name, "/2"), |i, a| {
                    if arg(i, a, 1)?.as_handle().is_none() {
                        // (string, int): a radix, which has its own key
                        return Err(ExecutionError::MissingImplementation(concat!("System.Convert::", $name, " with a number base").into()));
                    }
                    forward_static(i, CONVERT, $name, a.to_vec(), false)
                });
                interp.register_native(concat!("System.IConvertible::", $name, "/1"), |i, a| {
                    // A program's own class has its own.
                    forward_static(i, CONVERT, $name, a.to_vec(), false)
                });
            )*
        };
    }
    convert!("ToBoolean" "ToChar" "ToSByte" "ToByte" "ToInt16" "ToUInt16" "ToInt32" "ToUInt32" "ToInt64" "ToUInt64" "ToSingle" "ToDouble" "ToDecimal" "ToDateTime");
    interp.register_native("System.Convert::ChangeType/3", |i, a| {
        let second = arg(i, a, 1)?;
        let name = if second.as_handle().is_some() || matches!(second, Value::Null) { "ToType" } else { "ChangeType" };
        forward_static(i, CONVERT, name, a.to_vec(), false)
    });
    interp.register_native("System.Convert::ChangeType/2", |i, a| {
        let second = arg(i, a, 1)?;
        let name = if second.as_handle().is_some() || matches!(second, Value::Null) { "ToType" } else { "ChangeType" };
        forward_static(i, CONVERT, name, vec![a[0].clone(), a[1].clone(), Value::Null], false)
    });
    interp.register_native("System.IConvertible::ToType/2", |i, a| forward_static(i, CONVERT, "ToType", a.to_vec(), false));
    for from in ["int", "byte", "sbyte", "short", "ushort", "uint", "long", "ulong"] {
        interp.register_native(format!("System.Convert::ToBoolean({from})"), |i, a| {
            let v = arg(i, a, 0)?;
            Ok(Some(Value::I32(matches!(v, Value::I32(n) if n != 0) as i32 | matches!(v, Value::I64(n) if n != 0) as i32)))
        });
    }
    for from in ["int", "byte", "short", "ushort"] {
        interp.register_native(format!("System.Convert::ToChar({from})"), |i, a| Ok(Some(Value::I32(arg_i32(i, a, 0)? & 0xFFFF))));
    }
    interp.register_native("System.Convert::ToChar(string)", |i, a| forward_static(i, CONVERT, "ToChar", vec![a[0].clone(), Value::Null], false));
    for to in ["ToByte", "ToInt16", "ToInt32", "ToUInt32", "ToUInt16", "ToSByte"] {
        interp.register_native(format!("System.Convert::{to}(bool)"), |i, a| Ok(Some(Value::I32((arg_i32(i, a, 0)? != 0) as i32))));
    }
    interp.register_native("System.Convert::ToUInt16(string,int)", |i, a| Ok(Some(Value::I32(crate::extras::parse_radix(i, a)? as u16 as i32))));
    interp.register_native("System.Convert::ToSByte(string,int)", |i, a| Ok(Some(Value::I32(crate::extras::parse_radix(i, a)? as i8 as i32))));
    interp.register_native("System.Convert::ToUInt64(string,int)", |i, a| Ok(Some(Value::I64(crate::extras::parse_radix(i, a)?))));
}

fn register_values(interp: &mut Interpreter) {
    // ArgumentOutOfRangeException.ThrowIfX.
    const OUT: &str = "System.ArgumentOutOfRangeException::";
    macro_rules! throw_if {
        ($($name:literal, $at:literal, $what:literal, $test:expr;)*) => {
            $(for arity in [concat!($name, "/", $at)] {
                let _ = arity;
                let n: usize = $at;
                interp.register_native(format!("{OUT}{}/{}", $name, n), |i, a| throw_if(i, a, $at - 1, $what, $test));
            })*
        };
    }
    throw_if! {
        "ThrowIfNegative", 2, "a non-negative value", |v, _| v < 0.0;
        "ThrowIfNegativeOrZero", 2, "a non-negative and non-zero value", |v, _| v <= 0.0;
        "ThrowIfZero", 2, "a non-zero value", |v, _| v == 0.0;
        "ThrowIfGreaterThan", 3, "less than or equal to", |v, o| v > o;
        "ThrowIfGreaterThanOrEqual", 3, "less than", |v, o| v >= o;
        "ThrowIfLessThan", 3, "greater than or equal to", |v, o| v < o;
        "ThrowIfLessThanOrEqual", 3, "greater than", |v, o| v <= o;
        "ThrowIfEqual", 3, "not equal to", |v, o| v == o;
        "ThrowIfNotEqual", 3, "equal to", |v, o| v != o;
    }
    interp.register_native("System.ObjectDisposedException::ThrowIf(bool,object)", |i, a| {
        if !arg_bool(i, a, 0)? {
            return Ok(None);
        }
        let name = match arg(i, a, 1)?.as_handle().and_then(|h| i.seen_type_of(h)) {
            Some(t) => crate::reflection::reflection_name(i, t),
            None => String::new(),
        };
        Err(ExecutionError::exception(
            ClrExceptionKind::Managed("System.ObjectDisposedException".into()),
            format!("Cannot access a disposed object.\nObject name: '{name}'."),
        ))
    });
    // TryFormat of everything ISpanFormattable.
    macro_rules! try_format {
        ($($name:literal)*) => {
            $(interp.register_native(concat!($name, "::TryFormat/4"), |i, a| try_format(i, a, $name));)*
        };
    }
    try_format!("System.SByte" "System.Byte" "System.Int16" "System.UInt16" "System.Int32" "System.UInt32" "System.Int64" "System.UInt64" "System.Single" "System.Double" "System.Decimal" "System.DateTime" "System.TimeSpan" "System.DateTimeOffset");
    interp.register_native("System.Guid::TryFormat/3", |i, a| try_format(i, a, "System.Guid"));

    // MemoryExtensions.IndexOfAny and its family: a set of values, or two or
    // three of them written out.
    macro_rules! any_of {
        ($($name:literal, $last:literal, $except:literal, $contains:literal;)*) => {$(
            for count in 2..=4 {
                interp.register_loose(format!("System.MemoryExtensions::{}/{count}", $name), |i, a| any_of(i, a, $last, $except, $contains));
            }
        )*};
    }
    any_of! {
        "IndexOfAny", false, false, false;
        "IndexOfAnyExcept", false, true, false;
        "LastIndexOfAny", true, false, false;
        "LastIndexOfAnyExcept", true, true, false;
        "ContainsAny", false, false, true;
        "ContainsAnyExcept", false, true, true;
    }

    // string.Create(length, state, (span, state) => ...)
    interp.register_loose("System.String::Create/3", |i, a| {
        let length = arg_i32(i, a, 0)?;
        if length < 0 {
            return Err(ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, "Non-negative number required. (Parameter 'length')"));
        }
        let char_type = i.loader.primitive_type(rustclr_core::Primitive::Char);
        let array = i.alloc_array(char_type, length as usize);
        let state = arg(i, a, 1)?;
        let action = arg_handle(i, a, 2)?;
        let root = Value::Obj(array);
        i.with_roots(&[root.clone()], |i| {
            let window = crate::spans::new_window(i, array, 0, length)?;
            crate::tasks::invoke_delegate(i, &Value::Obj(action), &[Value::Obj(window), state])
        })?;
        let units = chars_of(i, array);
        Ok(Some(Value::Obj(i.alloc_clr_string(ClrString { units }))))
    });

    // ITuple of a value tuple: `Item1`..`Item7` and then `Rest`.
    interp.register_native("System.Runtime.CompilerServices.ITuple::get_Length()", |i, a| {
        let items = tuple_items(i, a)?;
        Ok(Some(Value::I32(items.len() as i32)))
    });
    interp.register_native("System.Runtime.CompilerServices.ITuple::get_Item(int)", |i, a| {
        let items = tuple_items(i, a)?;
        let n = arg_i32(i, a, 1)?;
        items.get(n.max(0) as usize).filter(|_| n >= 0).cloned().map(Some).ok_or_else(|| ExecutionError::index_out_of_range(n as i64, items.len()))
    });

    interp.register_native("System.Char::IsDigit(string,int)", |i, a| char_at(i, a, |c| c.is_ascii_digit()));
    interp.register_native("System.Char::IsLetter(string,int)", |i, a| char_at(i, a, char::is_alphabetic));
    interp.register_native("System.Char::IsLetterOrDigit(string,int)", |i, a| char_at(i, a, char::is_alphanumeric));
    interp.register_native("System.Char::IsWhiteSpace(string,int)", |i, a| char_at(i, a, char::is_whitespace));
    interp.register_native("System.Char::IsUpper(string,int)", |i, a| char_at(i, a, char::is_uppercase));
    interp.register_native("System.Char::IsLower(string,int)", |i, a| char_at(i, a, char::is_lowercase));
    interp.register_native("System.Char::ToLower/2", |i, a| Ok(Some(Value::I32(lower_unit(arg_i32(i, a, 0)? as u16) as i32))));
    interp.register_native("System.Char::ToUpper/2", |i, a| Ok(Some(Value::I32(upper_unit(arg_i32(i, a, 0)? as u16) as i32))));
    interp.register_native("System.Globalization.TextInfo::ToLower(char)", |i, a| Ok(Some(Value::I32(lower_unit(arg_i32(i, a, 1)? as u16) as i32))));
    interp.register_native("System.Globalization.TextInfo::ToUpper(char)", |i, a| Ok(Some(Value::I32(upper_unit(arg_i32(i, a, 1)? as u16) as i32))));
    for name in ["System.Char::ToString(char)", "System.Char::ToString/1"] {
        interp.register_native(name, |i, a| {
            let units = vec![arg_i32(i, a, 0)? as u16];
            Ok(Some(Value::Obj(i.alloc_clr_string(ClrString { units }))))
        });
    }
    interp.register_native("System.Char::TryParse(string,char&)", |i, a| {
        let s = arg(i, a, 0)?;
        let units = s.as_handle().and_then(|h| i.heap.with::<ClrString, _>(h, |s| s.units.clone())).unwrap_or_default();
        if let Some(Value::Ref(out)) = a.get(1) {
            i.store_indirect_public(out.clone(), Value::I32(if units.len() == 1 { units[0] as i32 } else { 0 }))?;
        }
        Ok(Some(Value::I32((units.len() == 1) as i32)))
    });
    interp.register_native("System.Boolean::ToString/1", |i, a| {
        let text = if arg_bool(i, a, 0)? { "True" } else { "False" };
        Ok(Some(string_value(i, text)))
    });

    // Array.GetValue(int[]) / SetValue(object, int[]).
    interp.register_native("System.Array::GetValue(int[])", |i, a| at_indices(i, a, 1, None));
    for name in ["GetValue(int,int)", "GetValue(int,int,int)"] {
        interp.register_native(format!("System.Array::{name}"), |i, a| at_indices(i, a, 1, None));
    }
    for name in ["SetValue(object,int[])", "SetValue(object,int,int)", "SetValue(object,int,int,int)"] {
        interp.register_native(format!("System.Array::{name}"), |i, a| {
            let v = arg(i, a, 1)?;
            at_indices(i, a, 2, Some(v))
        });
    }
    interp.register_native("System.Enum::GetName/2", |i, a| {
        let t = described(i, a, 0)?;
        let v = arg(i, a, 1)?;
        let v = v.as_handle().and_then(|h| unboxed(i, h)).unwrap_or(v).as_i64().unwrap_or(0);
        let name = crate::extras::enum_members(i, t).into_iter().find(|(_, m)| *m == v).map(|(n, _)| n);
        Ok(Some(match name {
            Some(n) => string_value(i, &n),
            None => Value::Null,
        }))
    });
    interp.register_native("System.ArgumentException::.ctor/3", |i, a| match i.native("System.ArgumentException::.ctor/2") {
        Some(f) => {
            f(i, &a[..3])?;
            let (this, inner) = (arg_handle(i, a, 0)?, arg(i, a, 3)?);
            let kept = inner.as_handle().unwrap_or(rustclr_gc::Handle::NULL);
            if i.heap.with_mut::<rustclr_core::ClrException, _>(this, |e| e.inner = kept).is_none() {
                set_field(i, this, 1, inner);
            }
            Ok(None)
        }
        None => Ok(None),
    });
    interp.register_native("System.Decimal::GetBits/1", |i, a| {
        let v = arg(i, a, 0)?;
        let bits = crate::decimal::bits(i, &v);
        let int = i.loader.primitive_type(rustclr_core::Primitive::Int32);
        let array = i.alloc_array(int, 4);
        i.heap.with_mut::<ClrArray, _>(array, |x| {
            for (n, b) in bits.iter().enumerate() {
                x.storage.set(n, &Value::I32(*b));
            }
        });
        Ok(Some(Value::Obj(array)))
    });
    interp.register_native("System.Guid::CompareTo/1", |i, a| {
        // Field by field, which is the order the text has.
        let text = |i: &mut Interpreter, n: usize| -> ExecResult<String> {
            let v = arg(i, a, n)?;
            let v = v.as_handle().and_then(|h| unboxed(i, h)).unwrap_or(v);
            Ok(display(i, &v))
        };
        let (x, y) = (text(i, 0)?, text(i, 1)?);
        Ok(Some(Value::I32(x.cmp(&y) as i32)))
    });
    interp.register_native("System.Guid::TryParseExact/3", |i, a| {
        let (text, format) = (arg_string_or_empty(i, a, 0)?, arg_string_or_empty(i, a, 1)?);
        let shape = match format.as_str() {
            "N" | "n" => text.len() == 32,
            "D" | "d" | "" => text.len() == 36,
            "B" | "b" => text.len() == 38 && text.starts_with('{'),
            "P" | "p" => text.len() == 38 && text.starts_with('('),
            _ => false,
        };
        let parse = i.native("System.Guid::TryParse/2").or_else(|| i.native("System.Guid::TryParse(string,System.Guid&)"));
        match parse {
            Some(f) if shape => f(i, &[a[0].clone(), a[2].clone()]),
            _ => Ok(Some(Value::I32(0))),
        }
    });
    interp.register_native("System.Array::get_LongLength()", |i, a| {
        let array = arg_handle(i, a, 0)?;
        let n = i.heap.with::<ClrArray, _>(array, |x| x.len()).ok_or_else(ExecutionError::null_reference)?;
        Ok(Some(Value::I64(n as i64)))
    });
    interp.register_native("System.Environment::ExpandEnvironmentVariables(string)", |i, a| {
        let text = arg_string(i, a, 0)?;
        let mut out = String::new();
        let mut rest = text.as_str();
        while let Some(at) = rest.find('%') {
            out.push_str(&rest[..at]);
            let after = &rest[at + 1..];
            let value = after.find('%').and_then(|end| {
                let name = string_value(i, &after[..end]);
                let v = i.native("System.Environment::GetEnvironmentVariable(string)").and_then(|f| f(i, &[name]).ok()).flatten()?;
                let h = v.as_handle().filter(|h| !h.is_null())?;
                Some((i.string_value(h)?, end))
            });
            match value {
                Some((v, end)) => {
                    out.push_str(&v);
                    rest = &after[end + 1..];
                }
                None => {
                    out.push('%');
                    rest = after;
                }
            }
        }
        out.push_str(rest);
        Ok(Some(string_value(i, &out)))
    });
    for name in ["System.Environment::FailFast(string)", "System.Environment::FailFast/2"] {
        interp.register_native(name, |i, a| {
            let text = arg_string_or_empty(i, a, 0)?;
            // Where it was asked, less what only passes a failed Debug.Assert on.
            let calls = i.stack_trace();
            let mut said = format!("Process terminated.\n{text}\n");
            for line in calls.iter().filter(|l| !l.contains("System.Diagnostics.DebugProvider.") && !l.contains("RustBCL.Further.")) {
                said.push_str(line);
                said.push('\n');
            }
            i.host.write_err(&said);
            // SIGABRT's code: no handler runs and nothing is caught.
            i.request_exit(134);
            i.host.exit(134);
            Ok(None)
        });
    }
    #[cfg(not(managed_types))]
    {
        interp.register_native("System.Exception::get_HResult()", exception_code);
        interp.register_native("System.Exception::set_HResult(int)", |_i, _a| Ok(None));
    }
    interp.register_native("System.Globalization.CultureInfo::get_CompareInfo()", |i, a| forward_static(i, "System.Globalization.CompareInfo", "Of", a.to_vec(), false));
    interp.register_native("System.Math::BigMul(ulong,ulong,ulong&)", |i, a| {
        let (x, y) = (arg_i64(i, a, 0)? as u64, arg_i64(i, a, 1)? as u64);
        let whole = x as u128 * y as u128;
        if let Some(Value::Ref(low)) = a.get(2) {
            i.store_indirect_public(low.clone(), Value::I64(whole as u64 as i64))?;
        }
        Ok(Some(Value::I64((whole >> 64) as u64 as i64)))
    });
    let _ = boxed;
}

fn any_of(i: &mut Interpreter, a: &[Value], last: bool, except: bool, contains: bool) -> ExecResult<Option<Value>> {
    let subject = arg(i, a, 0)?;
    let first = arg(i, a, 1)?;
    let wanted = match crate::spans::searched(i, &first).filter(|_| a.len() == 2) {
        Some(set) => set,
        None => (1..a.len()).map(|n| arg(i, a, n)).collect::<ExecResult<Vec<_>>>()?,
    };
    let answer = |found: Option<usize>| Ok(Some(Value::I32(if contains { found.is_some() as i32 } else { found.map_or(-1, |n| n as i32) })));
    let numbers: Option<Vec<i32>> = wanted.iter().map(|w| if let Value::I32(n) = w { Some(*n) } else { None }).collect();
    if let Some(numbers) = numbers {
        let mut low = [false; 256];
        for n in numbers.iter().filter(|n| (0..256).contains(*n)) {
            low[*n as usize] = true;
        }
        let is = |x: i32| if (0..256).contains(&x) { low[x as usize] } else { numbers.contains(&x) };
        if let Some(found) = crate::spans::find_number(i, a, last, |x| is(x) != except)? {
            return answer(found);
        }
    }
    let items = match subject.as_handle() {
        // `stackalloc char[]` keeps bytes, and may not say what they are.
        Some(_) if matches!(crate::spans::window_of(i, a, 0)?.0, crate::spans::Source::Raw { width: 2, of, .. } if !of.is_valid()) => {
            crate::spans::char_units(i, a, 0)?.into_iter().map(|u| Value::I32(u as i32)).collect()
        }
        _ => crate::spans::searched(i, &subject).unwrap_or_default(),
    };
    let mut found = None;
    for (n, item) in items.iter().enumerate() {
        let is = wanted.iter().any(|w| values_equal(i, item, w));
        if is != except {
            found = Some(n);
            if !last {
                break;
            }
        }
    }
    answer(found)
}

fn char_at(i: &mut Interpreter, a: &[Value], test: fn(char) -> bool) -> ExecResult<Option<Value>> {
    let h = arg_handle(i, a, 0)?;
    let at = arg_i32(i, a, 1)?;
    let unit = i.heap.with::<ClrString, _>(h, |s| s.units.get(at.max(0) as usize).copied()).flatten().filter(|_| at >= 0);
    let unit = unit.ok_or_else(|| ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'index')"))?;
    Ok(Some(Value::I32(char::from_u32(unit as u32).is_some_and(test) as i32)))
}

fn tuple_items(i: &mut Interpreter, a: &[Value]) -> ExecResult<Vec<Value>> {
    let mut items = Vec::new();
    let mut at = arg(i, a, 0)?;
    loop {
        let (t, fields) = match &at {
            Value::Struct(s) => (Some(s.type_id), s.fields.clone()),
            _ => {
                let h = at.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
                match unboxed(i, h) {
                    // The box knows what the tuple is of; its value may not.
                    Some(Value::Struct(s)) => (i.exact_type_of(h), s.fields.clone()),
                    _ => (i.exact_type_of(h), i.heap.with::<ClrObject, _>(h, |o| o.fields.to_vec()).unwrap_or_default()),
                }
            }
        };
        let name = t.map(|t| i.loader.registry.ty(t).name.clone()).unwrap_or_default();
        if !name.starts_with("ValueTuple") && !name.starts_with("Tuple") {
            return Err(ExecutionError::MissingImplementation(format!("ITuple of {name}")));
        }
        let generic = t.map(|t| i.loader.registry.ty(t).generic_args.clone()).unwrap_or_default();
        let rest = fields.get(7).cloned();
        for (n, v) in fields.into_iter().take(7).enumerate() {
            items.push(crate::collections::box_for_object(i, v, generic.get(n).copied()));
        }
        match rest {
            Some(r) => at = r,
            None => return Ok(items),
        }
    }
}

/// The element of an array at `int[]` indices, read or written.
fn at_indices(i: &mut Interpreter, a: &[Value], indices: usize, value: Option<Value>) -> ExecResult<Option<Value>> {
    let array = arg_handle(i, a, 0)?;
    // An `int[]`, or the indices themselves.
    let given: Vec<i32> = match arg(i, a, indices)?.as_handle() {
        Some(which) => array_values(i, which).iter().map(|v| v.as_i32().unwrap_or(-1)).collect(),
        None => (indices..a.len()).map(|n| arg_i32(i, a, n)).collect::<ExecResult<_>>()?,
    };
    let (dimensions, element) = i.heap.with::<ClrArray, _>(array, |x| (x.dimensions.clone(), x.element_type)).ok_or_else(ExecutionError::null_reference)?;
    if given.len() != dimensions.len().max(1) {
        return Err(ExecutionError::exception(ClrExceptionKind::Argument, "The number of dimensions in the source array must match the number of indices."));
    }
    let mut at = 0usize;
    for (n, index) in given.iter().enumerate() {
        let length = dimensions.get(n).copied().unwrap_or(0);
        if *index < 0 || *index as u32 >= length {
            return Err(ExecutionError::index_out_of_range(*index as i64, length as usize));
        }
        at = at * length as usize + *index as usize;
    }
    match value {
        Some(v) => {
            let v = if i.loader.registry.ty(element).kind.is_value_like() { v.as_handle().and_then(|h| unboxed(i, h)).unwrap_or(v) } else { v };
            i.heap.with_mut::<ClrArray, _>(array, |x| x.storage.set(at, &v));
            Ok(None)
        }
        None => {
            let v = i.heap.with::<ClrArray, _>(array, |x| x.storage.get(at)).flatten().unwrap_or(Value::Null);
            Ok(Some(if v.as_handle().is_some() { v } else { Value::Obj(i.box_value(element, v)) }))
        }
    }
}

/// The `HResult` .NET gives the exceptions programs look at.
pub(crate) fn exception_code(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let h = arg_handle(i, a, 0)?;
    let mut t = i.type_of(h);
    while let Some(ty) = t {
        let info = i.loader.registry.ty(ty);
        let code: Option<u32> = match info.full_name().as_str() {
            "System.ArgumentNullException" => Some(0x8000_4003),
            "System.ArgumentOutOfRangeException" => Some(0x8013_1502),
            "System.ArgumentException" => Some(0x8007_0057),
            "System.InvalidOperationException" => Some(0x8013_1509),
            "System.NullReferenceException" => Some(0x8000_4003),
            "System.IndexOutOfRangeException" => Some(0x8013_1508),
            "System.InvalidCastException" => Some(0x8000_4002),
            "System.FormatException" => Some(0x8013_1537),
            "System.OverflowException" => Some(0x8013_1516),
            "System.DivideByZeroException" => Some(0x8002_0012),
            "System.NotSupportedException" => Some(0x8013_1515),
            "System.NotImplementedException" => Some(0x8000_4001),
            "System.IO.FileNotFoundException" => Some(0x8007_0002),
            "System.IO.DirectoryNotFoundException" => Some(0x8007_0003),
            "System.IO.IOException" => Some(0x8013_1620),
            "System.UnauthorizedAccessException" => Some(0x8007_0005),
            "System.TimeoutException" => Some(0x8013_1505),
            "System.SystemException" => Some(0x8013_1501),
            _ => None,
        };
        if let Some(code) = code {
            return Ok(Some(Value::I32(code as i32)));
        }
        t = info.base;
    }
    Ok(Some(Value::I32(0x8013_1500u32 as i32)))
}

//! `System.Type`, `System.Reflection` and `System.Activator`.
//!
//! Until this landed, `GetType()` returned a *string* and `typeof(T)` an opaque
//! token: enough for the identity comparison a record generates, and nothing
//! else. A program could not ask a type its name, walk its members, or build an
//! instance it only knew at run time.
//!
//! # A Type is an object holding a type id
//!
//! The interpreter interns one `System.Type` instance per runtime type, so
//! `typeof(int) == typeof(int)` is reference equality — which .NET guarantees
//! and real code relies on. `ldtoken` resolves a type token the moment it is
//! executed rather than carrying it as a number, because a metadata token means
//! nothing outside the assembly that emitted it and the handle may be consumed
//! somewhere else entirely.
//!
//! `MethodInfo`, `FieldInfo` and `PropertyInfo` are the same shape: an id plus
//! the type they were reached through.
//!
//! # What is not here
//!
//! Custom attributes. Reading them means decoding the `CustomAttribute` table
//! and its blob-encoded arguments, and `GetCustomAttributes` returns an empty
//! array rather than pretending — see `docs/limitations.md`.

use crate::collections::{field, set_field};
use crate::support::*;
use rustclr_core::types::Primitive;
use rustclr_core::{
    AssemblyId, ClrArray, ClrExceptionKind, ExecResult, ExecutionError, FieldId, Interpreter,
    MethodId, PropertyId, TypeId, TypeKind, Value,
};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

const REFLECT: &str = "System.Reflection";

/// Leaks a stable key string; the native table holds it for the process life.
fn key(type_name: &str, member: &str) -> &'static str {
    Box::leak(format!("{type_name}::{member}").into_boxed_str())
}

/// Whether `h` is an object of a System.Reflection.Emit class (a builder).
fn emit_builder(i: &Interpreter, h: rustclr_gc::Handle) -> bool {
    i.heap
        .with::<rustclr_core::ClrObject, _>(h, |o| o.type_id)
        .is_some_and(|t| i.loader.registry.base_chain(t).any(|b| i.loader.registry.ty(b).namespace == "System.Reflection.Emit"))
}

pub fn register(interp: &mut Interpreter) {
    // Every user attribute derives from `System.Attribute`, whose constructor
    // chain has to terminate somewhere.
    interp.register_native("System.Attribute::.ctor()", |_i, _a| Ok(None));
    interp.register_native("System.Attribute::.ctor/0", |_i, _a| Ok(None));

    register_type(interp);
    register_members(interp);
    register_activator(interp);
}

// -- System.Type --------------------------------------------------------------

/// The runtime type a `System.Type` argument describes.
pub(crate) fn described(interp: &mut Interpreter, args: &[Value], index: usize) -> ExecResult<TypeId> {
    let handle = arg(interp, args, index)?
        .as_handle()
        .filter(|h| !h.is_null())
        .ok_or_else(ExecutionError::null_reference)?;
    let id = interp.type_from_object(handle).ok_or_else(|| {
        ExecutionError::exception(
            ClrExceptionKind::Argument,
            "the value is not a System.Type instance",
        )
    })?;
    interp.loader.complete_type(id)?;
    Ok(id)
}

fn bad_handle(what: &str) -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::NotSupported,
        format!("this {what} handle names a member of a framework type that has no metadata on this runtime"),
    )
}

fn register_type(interp: &mut Interpreter) {
    const TYPE: &str = "System.Type";

    // `typeof(T)` is `ldtoken T; call GetTypeFromHandle`, and `ldtoken` has
    // already produced the Type object — so this is the identity function.
    interp.register_native(key(TYPE, "GetTypeFromHandle/1"), |i, a| Ok(Some(arg(i, a, 0)?)));

    // Member handles, which C# writes only when it builds an expression tree:
    // `() => model.Name` is `ldtoken` of the getter. They are raw tokens of the
    // assembly that is running.
    for member in ["GetFieldFromHandle/1", "GetFieldFromHandle/2"] {
        interp.register_native(format!("{REFLECT}.FieldInfo::{member}"), |i, a| {
            let token = rustclr_core::metadata::Token(arg_i32(i, a, 0)? as u32);
            let field = i.current_assembly().and_then(|at| i.loader.resolve_field_token(i.loader.assembly(at), token));
            let Some(field) = field else { return Err(bad_handle("field")) };
            let declaring = i.loader.registry.field(field).declaring_type;
            let seen = described(i, a, 1).unwrap_or(declaring);
            Ok(Some(new_member(i, "FieldInfo", field.0, seen)))
        });
    }
    for member in ["GetMethodFromHandle/1", "GetMethodFromHandle/2"] {
        interp.register_native(format!("{REFLECT}.MethodBase::{member}"), |i, a| {
            let token = rustclr_core::metadata::Token(arg_i32(i, a, 0)? as u32);
            let Some(method) = i.method_named(token) else { return Err(bad_handle("method")) };
            let info = i.loader.registry.method(method);
            let kind = if info.name == ".ctor" { "ConstructorInfo" } else { "MethodInfo" };
            // The second argument is the construction it is a member of.
            let declaring = info.declaring_type;
            let seen = described(i, a, 1).unwrap_or(declaring);
            Ok(Some(new_member(i, kind, method.0, seen)))
        });
    }

    interp.register_native(key(TYPE, "get_Name()"), |i, a| {
        let id = described(i, a, 0)?;
        let name = i.loader.registry.ty(id).name.clone();
        // A framework one inside another is registered under both names.
        let name = name.rsplit('+').next().unwrap_or(&name);
        Ok(Some(string_value(i, name)))
    });
    interp.register_native(key(TYPE, "get_FullName()"), |i, a| {
        let id = described(i, a, 0)?;
        // A type with a parameter in it has no name to be found by.
        let ty = i.loader.registry.ty(id);
        let definition = ty.generic_param_count > 0 && ty.generic_args.is_empty() && ty.element_type.is_none();
        if !definition && is_open(i, id) {
            return Ok(Some(Value::Null));
        }
        let name = reflection_name(i, id);
        Ok(Some(string_value(i, &name)))
    });
    interp.register_native(key(TYPE, "get_IsNested()"), |i, a| {
        let id = described(i, a, 0)?;
        Ok(Some(Value::I32(outer_name(i, id).contains('+') as i32)))
    });
    interp.register_native(key(TYPE, "get_DeclaringType()"), |i, a| {
        let id = described(i, a, 0)?;
        let owner = match i.loader.parameter_owner(id) {
            Some(rustclr_core::ParameterOwner::Type(t)) => Some(t),
            Some(rustclr_core::ParameterOwner::Method(m)) => Some(i.loader.registry.method(m).declaring_type),
            None => None,
        };
        if let Some(owner) = owner {
            return Ok(Some(Value::Obj(i.type_object(owner))));
        }
        let name = outer_name(i, id);
        let outer = name.rsplit_once('+').and_then(|(outer, _)| i.loader.registry.find_type_by_name(outer));
        Ok(Some(outer.map(|t| Value::Obj(i.type_object(t))).unwrap_or(Value::Null)))
    });
    interp.register_native(key(TYPE, "ToString()"), |i, a| {
        let id = described(i, a, 0)?;
        let mut name = type_text(i, id);
        // `List`1[T]`: a definition names its parameters.
        let ty = i.loader.registry.ty(id);
        if ty.generic_args.is_empty() && ty.generic_param_count > 0 {
            let names: Vec<String> = (0..ty.generic_param_count).map(|n| { let p = i.loader.type_parameter_of(id, n); i.loader.registry.ty(p).name.clone() }).collect();
            name.push_str(&format!("[{}]", names.join(",")));
        }
        Ok(Some(string_value(i, &name)))
    });
    interp.register_native(key(TYPE, "get_Namespace()"), |i, a| {
        let id = described(i, a, 0)?;
        let name = i.loader.registry.ty(id).namespace.clone();
        Ok(Some(string_value(i, &name)))
    });

    interp.register_native(key(TYPE, "get_BaseType()"), |i, a| {
        let id = described(i, a, 0)?;
        let own = i.loader.registry.ty(id);
        let own = i.loader.registry.ty(own.generic_definition.unwrap_or(id));
        // A list to the natives, and to nobody else.
        let hidden = own.is_named("System.Collections.ObjectModel", "ReadOnlyCollection`1");
        let object = i.loader.core().object;
        let base = if hidden { Some(object) } else { i.loader.exact_base(id) };
        let value = base == Some(object) && shape_of(i, id).is_some_and(|s| s.contains('v'));
        match if value { i.loader.registry.find_type_by_name("System.ValueType") } else { base } {
            Some(base) => {
                let handle = i.type_object(base);
                Ok(Some(Value::Obj(handle)))
            }
            None => Ok(Some(Value::Null)),
        }
    });

    for (member, test) in [
        ("get_IsValueType()", TypeTest::ValueType),
        ("get_IsClass()", TypeTest::Class),
        ("get_IsInterface()", TypeTest::Interface),
        ("get_IsEnum()", TypeTest::Enum),
        ("get_IsArray()", TypeTest::Array),
        ("get_IsPrimitive()", TypeTest::Primitive),
        ("get_IsAbstract()", TypeTest::Abstract),
        ("get_IsSealed()", TypeTest::Sealed),
    ] {
        // Native bindings are plain function pointers, so each test gets its
        // own entry point rather than a captured discriminant.
        let f: rustclr_core::NativeFn = match test {
            TypeTest::ValueType => |i, a| type_flag(i, a, TypeTest::ValueType),
            TypeTest::Class => |i, a| type_flag(i, a, TypeTest::Class),
            TypeTest::Interface => |i, a| type_flag(i, a, TypeTest::Interface),
            TypeTest::Enum => |i, a| type_flag(i, a, TypeTest::Enum),
            TypeTest::Array => |i, a| type_flag(i, a, TypeTest::Array),
            TypeTest::Primitive => |i, a| type_flag(i, a, TypeTest::Primitive),
            TypeTest::Abstract => |i, a| type_flag(i, a, TypeTest::Abstract),
            TypeTest::Sealed => |i, a| type_flag(i, a, TypeTest::Sealed),
        };
        interp.register_native(key(TYPE, member), f);
    }

    interp.register_native(key(TYPE, "IsAssignableFrom/1"), |i, a| {
        let target = described(i, a, 0)?;
        let source = described(i, a, 1)?;
        Ok(Some(Value::I32(assignable(i, target, source) as i32)))
    });
    interp.register_native(key(TYPE, "IsInstanceOfType(object)"), |i, a| {
        let target = described(i, a, 0)?;
        let value = arg(i, a, 1)?;
        let Some(h) = value.as_handle().filter(|h| !h.is_null()) else {
            return Ok(Some(Value::I32(0)));
        };
        let Some(actual) = crate::runtime::array_type(i, h).or_else(|| i.type_of(h)) else { return Ok(Some(Value::I32(0))) };
        Ok(Some(Value::I32((assignable(i, target, actual) && i.is_told_as(h, target)) as i32)))
    });

    // Identity: the interned instance means reference equality is type
    // equality, so these need no special case beyond comparing handles.
    interp.register_native(key(TYPE, "op_Equality/2"), |i, a| {
        Ok(Some(Value::I32(same_type(i, a)? as i32)))
    });
    interp.register_native(key(TYPE, "op_Inequality/2"), |i, a| {
        Ok(Some(Value::I32(!same_type(i, a)? as i32)))
    });
    for member in ["Equals(object)", "Equals/1"] {
        // Exactly, where `==` lets a list that does not know its type pass.
        interp.register_native(key(TYPE, member), |i, a| {
            let (a, b) = (arg(i, a, 0)?.as_handle(), arg(i, a, 1)?.as_handle());
            let (a, b) = (a.and_then(|h| i.type_from_object(h)), b.and_then(|h| i.type_from_object(h)));
            Ok(Some(Value::I32((a.is_some() && a == b) as i32)))
        });
    }
    interp.register_native(key(TYPE, "GetHashCode()"), |i, a| {
        let id = described(i, a, 0)?;
        Ok(Some(Value::I32(id.0 as i32)))
    });

    // -- generics --------------------------------------------------------
    //
    // A closed construction is a real runtime type here, with its own identity
    // and its own static storage, so these read metadata the loader already
    // holds rather than reconstructing anything.

    interp.register_native(key(TYPE, "get_IsGenericType()"), |i, a| {
        let id = described(i, a, 0)?;
        let ty = i.loader.registry.ty(id);
        // True for both `List<int>` and the open `List<>`, which is what .NET
        // reports. `IsGenericTypeDefinition` is the narrower question.
        let generic = !ty.generic_args.is_empty() || ty.generic_param_count > 0;
        Ok(Some(Value::I32(generic as i32)))
    });

    interp.register_native(key(TYPE, "get_IsGenericTypeDefinition()"), |i, a| {
        let id = described(i, a, 0)?;
        let ty = i.loader.registry.ty(id);
        let open = ty.generic_param_count > 0 && ty.generic_args.is_empty();
        Ok(Some(Value::I32(open as i32)))
    });

    interp.register_native(key(TYPE, "get_ContainsGenericParameters()"), |i, a| {
        let id = described(i, a, 0)?;
        Ok(Some(Value::I32(is_open(i, id) as i32)))
    });

    // `int[]` as `PropertyType` names it (see `Loader::array_type_of`).
    interp.register_native(key(TYPE, "GetElementType()"), |i, a| {
        let id = described(i, a, 0)?;
        match i.loader.registry.ty(id).element_type {
            Some(element) => {
                let handle = i.type_object(element);
                Ok(Some(Value::Obj(handle)))
            }
            None => Ok(Some(Value::Null)),
        }
    });
    interp.register_native(key(TYPE, "GetGenericArguments()"), |i, a| {
        let id = described(i, a, 0)?;
        let ty = i.loader.registry.ty(id);

        // On an *open* definition .NET returns the type parameters themselves.
        if ty.generic_args.is_empty() && ty.generic_param_count > 0 {
            let count = ty.generic_param_count;
            let values: Vec<Value> = (0..count).map(|n| { let t = i.loader.type_parameter_of(id, n); Value::Obj(i.type_object(t)) }).collect();
            return Ok(Some(value_array(i, values)));
        }

        let args = ty.generic_args.clone();
        let values: Vec<Value> = args.iter().map(|t| Value::Obj(i.type_object(*t))).collect();
        Ok(Some(value_array(i, values)))
    });

    interp.register_native(key(TYPE, "GetGenericTypeDefinition()"), |i, a| {
        let id = described(i, a, 0)?;
        let ty = i.loader.registry.ty(id);
        // An open definition is its own definition; a construction names one.
        // Anything else is not generic at all, and .NET throws there rather
        // than returning null.
        let definition = match ty.generic_definition {
            Some(open) => Some(open),
            None if ty.generic_param_count > 0 => Some(id),
            None => None,
        };
        match definition {
            Some(open) => {
                let handle = i.type_object(open);
                Ok(Some(Value::Obj(handle)))
            }
            None => Err(ExecutionError::exception(
                ClrExceptionKind::InvalidOperation,
                "GetGenericTypeDefinition requires a generic type",
            )),
        }
    });

    interp.register_native(key(TYPE, "MakeGenericType/1"), |i, a| {
        let open = described(i, a, 0)?;
        let ty = i.loader.registry.ty(open);
        let expected = ty.generic_param_count as usize;
        if expected == 0 || !ty.generic_args.is_empty() {
            return Err(ExecutionError::exception(
                ClrExceptionKind::InvalidOperation,
                "MakeGenericType requires a generic type definition",
            ));
        }

        // The argument is a `Type[]`. Each element has to name a runtime type;
        // a null or a non-`Type` is the caller's mistake and is refused rather
        // than silently dropped.
        let handle = arg(i, a, 1)?
            .as_handle()
            .filter(|h| !h.is_null())
            .ok_or_else(ExecutionError::null_reference)?;
        let elements = array_values(i, handle);
        if elements.len() != expected {
            let name = i.loader.registry.ty(open).full_name();
            return Err(ExecutionError::exception(
                ClrExceptionKind::Argument,
                format!(
                    "{name} takes {expected} type argument(s), {} were supplied",
                    elements.len()
                ),
            ));
        }

        let mut args = Vec::with_capacity(elements.len());
        for element in &elements {
            let h = element
                .as_handle()
                .filter(|h| !h.is_null())
                .ok_or_else(ExecutionError::null_reference)?;
            match i.type_from_object(h) {
                Some(t) => args.push(t),
                // a Reflection.Emit builder (a generic parameter, a TypeBuilder):
                // the managed side represents the instantiation
                None if emit_builder(i, h) => {
                    let pal = i.loader.registry.find_type_by_name("System.Reflection.Emit.EmitPalImage");
                    let make = pal.and_then(|t| {
                        let r = &i.loader.registry;
                        r.ty(t).methods.iter().copied().find(|m| r.method(*m).name == "Instantiate")
                    });
                    if let Some(make) = make {
                        let definition = i.type_object(open);
                        return i.invoke(make, vec![Value::Obj(definition), Value::Obj(handle)]);
                    }
                    return Err(ExecutionError::exception(ClrExceptionKind::Argument, "a type argument is a builder, and Reflection.Emit is not loaded"));
                }
                None => {
                    return Err(ExecutionError::exception(
                        ClrExceptionKind::Argument,
                        "a type argument was not a System.Type instance",
                    ))
                }
            }
        }

        // Same call the loader makes for a `TypeSpec`, same cache — so
        // `MakeGenericType` and `typeof` return the identical instance.
        // Made of its own parameters, it is the definition.
        let own = args.iter().enumerate().all(|(n, t)| i.loader.type_parameter_of(open, n as u32) == *t);
        let constructed = if own { open } else { i.loader.construct_generic(open, &args) };
        let object = i.type_object(constructed);
        Ok(Some(Value::Obj(object)))
    });

    interp.register_native(key(TYPE, "GetType(string)"), |i, a| {
        let name = arg_string_or_empty(i, a, 0)?;
        match type_spelled(i, &name, None) {
            Some(id) => {
                let handle = i.type_object(id);
                Ok(Some(Value::Obj(handle)))
            }
            None => Ok(Some(Value::Null)),
        }
    });

    // Member enumeration.
    interp.register_native(key(TYPE, "GetMethods()"), |i, a| {
        let id = described(i, a, 0)?;
        let members = crate::members::methods_of(i, id, PUBLIC_MEMBERS);
        Ok(Some(member_array(i, "MethodInfo", id, &members)))
    });
    interp.register_native(key(TYPE, "GetMethods/1"), |i, a| {
        let id = described(i, a, 0)?;
        let flags = arg_i32(i, a, 1)?;
        let members = crate::members::methods_of(i, id, flags);
        Ok(Some(member_array(i, "MethodInfo", id, &members)))
    });
    interp.register_native(key(TYPE, "GetConstructors()"), |i, a| {
        let id = described(i, a, 0)?;
        crate::members::describe(i, id);
        let mut members = declared_methods(i, id, true);
        members.retain(|m| {
            let info = i.loader.registry.method(*m);
            !info.is_static() && info.flags & 0x7 == 6
        });
        Ok(Some(member_array(i, "ConstructorInfo", id, &members)))
    });
    // `GetConstructor(Type[])`: the public instance constructor those types
    // can be passed to, or null.
    interp.register_native(key(TYPE, "GetConstructor/1"), |i, a| {
        let id = described(i, a, 0)?;
        let handle = arg(i, a, 1)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
        constructor_lookup(i, id, handle, false)
    });
    // `GetConstructor(BindingFlags, Type[])`, `(BindingFlags, Binder, Type[],
    // ParameterModifier[])` and the one with a calling convention.
    fn flagged(i: &mut Interpreter, a: &[Value], types_at: usize) -> ExecResult<Option<Value>> {
        let id = described(i, a, 0)?;
        let flags = arg(i, a, 1)?.as_i32().unwrap_or(0);
        let handle = arg(i, a, types_at)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
        constructor_lookup(i, id, handle, flags & 32 != 0)
    }
    interp.register_native(key(TYPE, "GetConstructor/2"), |i, a| flagged(i, a, 2));
    interp.register_native(key(TYPE, "GetConstructor/4"), |i, a| flagged(i, a, 3));
    interp.register_native(key(TYPE, "GetConstructor/5"), |i, a| flagged(i, a, 4));
    interp.register_native(key(TYPE, "GetMethod(string)"), |i, a| {
        let id = described(i, a, 0)?;
        let name = arg_string_or_empty(i, a, 1)?;
        let found = crate::members::method_for(i, id, &name, None, None, PUBLIC_MEMBERS);
        // A type nothing describes has the stubs some IL has called for.
        let bare = i.loader.registry.ty(id).methods.is_empty();
        match found.or_else(|| method_by_name(i, id, &name).filter(|_| bare)) {
            Some(m) => Ok(Some(new_member(i, "MethodInfo", m.0, id))),
            None => Ok(Some(Value::Null)),
        }
    });

    // Properties. C# compiles `p.X` to a call to `get_X`, so none of this is
    // needed to *run* a property — it is needed to reflect over one, which
    // means knowing that `get_X` and `set_X` are halves of one member. The
    // loader reconstructs that from `PropertyMap` and `MethodSemantics` rather
    // than guessing it from method names.
    // `GetProperties()` is public instance and static; `GetProperties(flags)`
    // filters by BindingFlags. A private property of a base class is never
    // returned, as on .NET -- Razor's `@inject` makes private properties, and
    // a component reads them with NonPublic | Instance.
    for member in ["GetProperties()", "GetProperties/1"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let declaring = described(i, a, 0)?;
            crate::members::describe(i, declaring);
            let flags = if a.len() > 1 { arg_i32(i, a, 1)? } else { PUBLIC_MEMBERS };
            let ids: Vec<u32> = shown_properties(i, declaring, flags).iter().map(|p| p.0).collect();
            Ok(Some(id_array(i, "PropertyInfo", declaring, &ids)))
        });
    }
    for member in ["GetProperty(string)", "GetProperty/1", "GetProperty/2"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let declaring = described(i, a, 0)?;
            let name = arg_string_or_empty(i, a, 1)?;
            crate::members::describe(i, declaring);
            // (name, BindingFlags), (name, returnType) or (name, types).
            if let Some(h) = a.get(2).and_then(|v| v.as_handle()) {
                let mut args = vec![a[0].clone(), a[1].clone()];
                let types = i.heap.with::<ClrArray, _>(h, |_| ()).is_some();
                args.extend(if types { vec![Value::Null, a[2].clone()] } else { vec![a[2].clone()] });
                return crate::gaps::forward_static(i, "System.Reflection.TypeExtras", "GetProperty", args, false);
            }
            let flags = a.get(2).and_then(|v| v.as_i32()).unwrap_or(PUBLIC_MEMBERS);
            let shown = shown_properties(i, declaring, flags);
            let registry = &i.loader.registry;
            let mut named = shown.iter().copied().filter(|p| registry.property(*p).name == name);
            let mut found = named.next();
            // `Item`, where there are two indexers; not one that a derived
            // class declares over its base's.
            if let (Some(one), Some(two)) = (found, named.next()) {
                if registry.property(one).declaring_type == registry.property(two).declaring_type {
                    let text = property_text(i, a, one);
                    let of = type_text(i, declaring);
                    let kind = ClrExceptionKind::Managed("System.Reflection.AmbiguousMatchException".into());
                    return Err(ExecutionError::exception(kind, format!("Ambiguous match found for '{of} {text}'.")));
                }
            }
            if found.is_none() && flags & 1 != 0 {
                found = shown.iter().copied().find(|p| registry.property(*p).name.eq_ignore_ascii_case(&name));
            }
            match found {
                Some(id) => Ok(Some(new_member(i, "PropertyInfo", id.0, declaring))),
                None => Ok(Some(Value::Null)),
            }
        });
    }

    for member in ["GetFields()", "GetFields/1"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let id = described(i, a, 0)?;
            describe_enum(i, id);
            let flags = if a.len() > 1 { arg_i32(i, a, 1)? } else { PUBLIC_MEMBERS };
            let ids: Vec<u32> = fields_of(i, id, flags).iter().map(|f| f.0).collect();
            Ok(Some(id_array(i, "FieldInfo", id, &ids)))
        });
    }
    for member in ["GetField(string)", "GetField/2"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let id = described(i, a, 0)?;
            describe_enum(i, id);
            let name = arg_string_or_empty(i, a, 1)?;
            let flags = if a.len() > 2 { arg_i32(i, a, 2)? } else { PUBLIC_MEMBERS };
            let found = fields_of(i, id, flags).into_iter().find(|f| i.loader.registry.field(*f).name == name);
            Ok(Some(match found {
                Some(f) => new_member(i, "FieldInfo", f.0, id),
                None => Value::Null,
            }))
        });
    }

    for member in ["GetCustomAttributes/1", "GetCustomAttributes/2"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let id = described(i, a, 0)?;
            let instances = type_attributes(i, a, id)?;
            Ok(Some(filtered_attributes(i, a, instances)))
        });
    }
    interp.register_native(key(TYPE, "IsDefined/2"), |i, a| {
        let id = described(i, a, 0)?;
        if asks_compiler_generated(i, a) {
            let made = i.loader.registry.ty(id).name.starts_with('<');
            return Ok(Some(Value::I32(made as i32)));
        }
        let instances = type_attributes(i, a, id)?;
        Ok(Some(Value::I32(!matching(i, a, &instances).is_empty() as i32)))
    })
}

/// Whether argument 1 is `typeof(CompilerGeneratedAttribute)`. The attribute
/// is on every backing field and closure, so it is not kept: what the compiler
/// made is told by the name, which no source can spell.
fn asks_compiler_generated(i: &mut Interpreter, a: &[Value]) -> bool {
    asks_for(i, a, "CompilerGeneratedAttribute")
}

/// Whether argument 1 is the type of that attribute of the compiler's.
fn asks_for(i: &mut Interpreter, a: &[Value], name: &str) -> bool {
    described(i, a, 1).is_ok_and(|t| i.loader.registry.ty(t).is_named("System.Runtime.CompilerServices", name))
}

/// Whether a method is an extension method. The framework's have no attributes
/// here: LINQ's are, but for the ones that start a sequence.
fn is_extension(i: &Interpreter, method: MethodId) -> bool {
    let method = i.loader.registry.method(method);
    if method.token.table() == Some(rustclr_core::metadata::TableId::MethodDef) {
        return i.loader.assembly_opt(method.assembly).is_some_and(|a| a.extension_methods.contains_key(&method.token.row()));
    }
    let ty = i.loader.registry.ty(method.declaring_type);
    ty.is_named("System.Linq", "Enumerable") && !matches!(method.name.as_str(), "Range" | "Repeat" | "Empty" | "Sequence" | "InfiniteSequence")
        || ty.is_named("System", "MemoryExtensions")
}

/// Whether the member in argument 0 is the compiler's: its name says so, or it
/// is an accessor of a property with a backing field.
fn compiler_made(i: &mut Interpreter, a: &[Value]) -> ExecResult<bool> {
    let id = member_id(i, a)?;
    let kind = arg_handle(i, a, 0).ok().and_then(|h| i.type_of(h)).map(|t| i.loader.registry.ty(t).name.clone());
    let registry = &i.loader.registry;
    Ok(match kind.as_deref() {
        Some("PropertyInfo") => registry.property(PropertyId(id)).name.starts_with('<'),
        Some("FieldInfo") => registry.field(FieldId(id)).name.starts_with('<'),
        Some("EventInfo") => false,
        _ => {
            let method = registry.method(MethodId(id));
            let backing = method.name.strip_prefix("get_").or(method.name.strip_prefix("set_")).map(|p| format!("<{p}>k__BackingField"));
            method.name.starts_with('<')
                || backing.is_some_and(|b| {
                    let ty = registry.ty(method.declaring_type);
                    ty.instance_fields.iter().chain(&ty.static_fields).any(|f| registry.field(*f).name == b)
                })
        }
    })
}

/// The type a member was asked of.
fn reflected_type(i: &mut Interpreter, a: &[Value]) -> ExecResult<TypeId> {
    let h = arg_handle(i, a, 0)?;
    Ok(TypeId(field(i, h, 1).as_i32().unwrap_or(0) as u32))
}

/// The type that declares a member, as the type it was asked of has it:
/// `List<Item>` rather than `List<T>`.
pub(crate) fn declaring_as_seen(i: &mut Interpreter, a: &[Value], declaring: TypeId) -> ExecResult<Option<Value>> {
    let from = reflected_type(i, a)?;
    let registry = &i.loader.registry;
    let seen = registry.base_chain(from).find(|t| *t == declaring || registry.ty(*t).generic_definition == Some(declaring));
    Ok(Some(Value::Obj(i.type_object(seen.unwrap_or(declaring)))))
}

/// The full name as reflection spells it: `Ns.Outer+Nested`.
pub(crate) fn outer_name(interp: &Interpreter, id: TypeId) -> String {
    interp.loader.registry.outer_name(id)
}

/// `Type.FullName`: with the type arguments and the assemblies they are of,
/// ``List`1[[System.Int32, System.Private.CoreLib, ...]]``.
pub(crate) fn reflection_name(interp: &Interpreter, id: TypeId) -> String {
    let registry = &interp.loader.registry;
    let ty = registry.ty(id);
    if let Some(element) = ty.element_type {
        let at = ty.name.rfind(['[', '&']).unwrap_or(ty.name.len());
        return format!("{}{}", reflection_name(interp, element), &ty.name[at..]);
    }
    let name = outer_name(interp, id);
    if ty.generic_args.is_empty() || ty.generic_definition.is_none() || name.contains('[') {
        return name;
    }
    let args: Vec<String> = ty
        .generic_args
        .iter()
        .map(|t| {
            let mut root = *t;
            while let Some(element) = registry.ty(root).element_type {
                root = element;
            }
            format!("[{}, {}]", reflection_name(interp, *t), assembly_text(interp, registry.ty(root).assembly))
        })
        .collect();
    format!("{name}[{}]", args.join(","))
}

fn assembly_text(interp: &Interpreter, id: AssemblyId) -> String {
    let assembly = interp.loader.assembly(id);
    // The framework is one assembly here, called what .NET calls the first of
    // its: what a program writes down of a type is then what .NET would read.
    if interp.loader.is_framework_part(id) {
        let name = if assembly.name.starts_with("RustBCL") { "System.Private.CoreLib" } else { &assembly.name };
        return format!("{name}, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e");
    }
    format!("{}, Version={}, Culture=neutral, PublicKeyToken=null", assembly.name, assembly.version)
}

/// The assemblies the framework is divided into on .NET, one a line. All of
/// them are the one here.
#[cfg(feature = "net11")]
const FRAMEWORK_ASSEMBLIES: &str = include_str!("../members/assemblies.txt");
#[cfg(not(feature = "net11"))]
const FRAMEWORK_ASSEMBLIES: &str = "System.Private.CoreLib\nSystem.Runtime\nmscorlib\nnetstandard\nSystem";

/// The type a name means, as `Type.FullName` and `AssemblyQualifiedName` spell
/// them, or with the bare names of the type arguments.
///
/// One without an assembly is of the assembly `home`, if there is a choice.
fn type_spelled(interp: &mut Interpreter, name: &str, home: Option<&str>) -> Option<TypeId> {
    if let Some((found, _)) = parse_type(interp, name.trim(), true, home) {
        return Some(found);
    }
    // `Type, Assembly`: one that is not loaded yet, now that it is asked for.
    let before = interp.loader.assemblies().count();
    let names: Vec<&str> = name.split(',').skip(1).map(|n| n.split(']').next().unwrap_or(n).trim()).filter(|n| !n.is_empty() && !n.contains(['=', '['])).collect();
    for assembly in names {
        let known = FRAMEWORK_ASSEMBLIES.lines().any(|n| n.eq_ignore_ascii_case(assembly));
        if !known && interp.loader.load_by_name(assembly).is_err() {
            if let Some(bytes) = interp.host.assembly_bytes(assembly) {
                let _ = interp.loader.load_image_bytes(bytes, false);
            }
        }
    }
    if interp.loader.assemblies().count() == before {
        return None;
    }
    parse_type(interp, name.trim(), true, home).map(|(found, _)| found)
}

/// The assembly that follows a type, `[...]` and all: `, Name, Version=...`.
fn assembly_after(text: &str) -> Option<&str> {
    let mut depth = 0;
    let end = text.find(|c| {
        depth += (c == '[') as i32 - (c == ']') as i32;
        depth < 0 || depth == 0 && c == ','
    })?;
    let rest = text[end..].strip_prefix(',')?;
    Some(rest[..rest.find([',', ']']).unwrap_or(rest.len())].trim())
}

/// The type called `name`, of the assembly that was asked for when several
/// have one. A nested type is not found by its bare name, which the registry
/// knows it by too: `Kind` is a program's own, not `ArrayList+Kind`.
fn type_called(interp: &mut Interpreter, name: &str, assembly: Option<&str>) -> Option<TypeId> {
    let found = interp.loader.type_or_offer(name).ok().flatten();
    let registry = &interp.loader.registry;
    let asked = |t: TypeId| assembly.is_some_and(|a| interp.loader.assembly(registry.ty(t).assembly).name.eq_ignore_ascii_case(a));
    if name.contains(['.', '+']) {
        return registry.namesakes(name).iter().copied().find(|t| asked(*t)).or(found);
    }
    let outer = |t: &TypeId| registry.nested_name(*t).is_none();
    let found = found.filter(outer);
    if found.is_some_and(asked) {
        return found;
    }
    let mut others: Vec<TypeId> = registry.iter_types().filter(|t| t.name == name && t.namespace.is_empty() && t.generic_definition.is_none()).map(|t| t.id).filter(outer).collect();
    others.sort_by_key(|t| !asked(*t));
    // `Kind, Missing` is no type of the assemblies that there are.
    let known = assembly.is_none_or(|a| interp.loader.assemblies().any(|l| l.name.eq_ignore_ascii_case(a)));
    others.first().copied().or(found).filter(|_| known)
}

/// One type at the start of `text`, and what follows it: the assembly it is
/// `qualified` with, which says whose it is, or the next type argument.
fn parse_type<'t>(interp: &mut Interpreter, text: &'t str, qualified: bool, home: Option<&str>) -> Option<(TypeId, &'t str)> {
    let end = text.find(['[', ',', ']', '&']).unwrap_or(text.len());
    let mut found = type_called(interp, text[..end].trim(), assembly_after(&text[end..]).filter(|_| qualified).or(home))?;
    let mut rest = &text[end..];
    // `[[A, asm],[B, asm]]` or `[A,B]`; `[]` and `[,]` come after.
    if rest.starts_with('[') && !matches!(rest.as_bytes().get(1), Some(b']' | b',')) {
        rest = &rest[1..];
        let mut args = Vec::new();
        loop {
            let qualified = rest.starts_with('[');
            let (argument, after) = parse_type(interp, if qualified { &rest[1..] } else { rest }, qualified, home)?;
            args.push(argument);
            rest = if qualified { &after[after.find(']')? + 1..] } else { after };
            match rest.as_bytes().first()? {
                b',' => rest = rest[1..].trim_start(),
                _ => break,
            }
        }
        rest = rest.strip_prefix(']')?;
        if interp.loader.registry.ty(found).generic_param_count as usize != args.len() {
            return None;
        }
        found = interp.loader.construct_generic(found, &args);
    }
    loop {
        if let Some(after) = rest.strip_prefix('&') {
            found = interp.loader.by_ref_type_of(found);
            rest = after;
        } else if let Some(after) = rest.strip_prefix('[') {
            let commas = after.find(|c| c != ',')?;
            rest = after[commas..].strip_prefix(']')?;
            found = if commas == 0 { interp.loader.array_type_of(found) } else { interp.loader.grid_type_of(found, commas as u32 + 1) };
        } else {
            return Some((found, rest));
        }
    }
}

/// `Type.ToString()`: the full name, with the type arguments in brackets.
pub(crate) fn type_text(interp: &Interpreter, id: TypeId) -> String {
    interp.loader.registry.text_of(id)
}

/// Narrows attribute instances to the requested type, when one was given.
///
/// `GetCustomAttributes(attributeType, inherit)` filters; the one-argument
/// overload takes only `inherit` and returns everything.
fn matching(interp: &mut Interpreter, args: &[Value], instances: &[Value]) -> Vec<Value> {
    let wanted = args.get(1).and_then(|v| v.as_handle()).and_then(|h| {
        if h.is_null() {
            None
        } else {
            interp.type_from_object(h)
        }
    });
    let Some(wanted) = wanted else { return instances.to_vec() };
    instances
        .iter()
        .filter(|v| {
            v.as_handle()
                .and_then(|h| interp.type_of(h))
                .map(|actual| assignable(interp, wanted, actual))
                .unwrap_or(false)
        })
        .cloned()
        .collect()
}

fn filtered_attributes(
    interp: &mut Interpreter,
    args: &[Value],
    instances: Vec<Value>,
) -> Value {
    let kept = matching(interp, args, &instances);
    let array = interp.alloc_value_array(0);
    interp.heap.with_mut::<ClrArray, _>(array, |a| {
        if let Some(v) = a.storage.values_mut() {
            *v = kept;
            a.dimensions = vec![v.len() as u32];
        }
    });
    Value::Obj(array)
}

#[derive(Clone, Copy)]
enum TypeTest {
    ValueType,
    Class,
    Interface,
    Enum,
    Array,
    Primitive,
    Abstract,
    Sealed,
}

/// What a type of the runtime's own is on .NET.
fn shape_of(interp: &Interpreter, id: TypeId) -> Option<&'static str> {
    let ty = interp.loader.registry.ty(id);
    let ty = interp.loader.registry.ty(ty.generic_definition.unwrap_or(id));
    if ty.is_array() || !ty.methods.is_empty() || !interp.loader.is_framework_type(ty.generic_definition.unwrap_or(id)) {
        return None;
    }
    crate::members::shape(&ty.full_name())
}

fn type_flag(
    interp: &mut Interpreter,
    args: &[Value],
    test: TypeTest,
) -> ExecResult<Option<Value>> {
    let id = described(interp, args, 0)?;
    let ty = interp.loader.registry.ty(id);
    let shape = shape_of(interp, id);
    let value = shape.map_or(ty.kind.is_value_like() || ty.is_struct_held_as_object(), |s| s.contains('v'));
    let answer = match test {
        TypeTest::ValueType => value,
        TypeTest::Class => !value && !matches!(ty.kind, TypeKind::Interface | TypeKind::Enum),
        TypeTest::Interface => ty.kind == TypeKind::Interface,
        TypeTest::Enum => ty.kind == TypeKind::Enum,
        TypeTest::Array => ty.is_array(),
        TypeTest::Primitive => ty.primitive.is_some(),
        TypeTest::Abstract => shape.map_or(ty.is_abstract || ty.kind == TypeKind::Interface, |s| s.contains('a')),
        TypeTest::Sealed => shape.map_or(ty.is_sealed || ty.is_array(), |s| s.contains('s')),
    };
    Ok(Some(Value::I32(answer as i32)))
}

/// Whether a value of type `source` can be assigned to `target`.
fn assignable(interp: &mut Interpreter, target: TypeId, source: TypeId) -> bool {
    interp.loader.reflect_assignable(target, source)
}

/// Whether a type parameter stands in it: `List<T>`, `T[]`, `List<>` itself.
fn is_open(i: &Interpreter, id: TypeId) -> bool {
    let ty = i.loader.registry.ty(id);
    match ty.element_type {
        Some(element) => is_open(i, element),
        None if ty.generic_args.is_empty() => ty.generic_param_count > 0 || i.loader.parameter_owner(id).is_some(),
        None => ty.generic_args.iter().any(|t| is_open(i, *t)),
    }
}

fn same_type(interp: &mut Interpreter, args: &[Value]) -> ExecResult<bool> {
    let left = arg(interp, args, 0)?.as_handle();
    let right = arg(interp, args, 1)?.as_handle();
    Ok(match (left, right) {
        (Some(a), Some(b)) if a == b => true,
        (Some(a), Some(b)) => match (interp.type_from_object(a), interp.type_from_object(b)) {
            (Some(a), Some(b)) => interp.loader.registry.same_type(a, b),
            _ => false,
        },
        _ => false,
    })
}

// -- members ------------------------------------------------------------------

/// Methods a type declares itself, optionally only its constructors.
/// `Type.GetMethod(name)`: the type's own method, else a public one it
/// inherits, else a framework stub of that name -- a method without a managed
/// body (a delegate's `Invoke`, `string.StartsWith`) is made by the loader when
/// some IL calls it and is not in its type's list. For a constructed type
/// (`Action<Button>`) the stub may name the generic definition.
pub(crate) fn method_by_name(interp: &Interpreter, type_id: TypeId, name: &str) -> Option<MethodId> {
    let registry = &interp.loader.registry;
    if let Some(m) = declared_methods(interp, type_id, false).into_iter().find(|m| registry.method(*m).name == name) {
        return Some(m);
    }
    let chain: Vec<TypeId> = registry.base_chain(type_id).collect();
    for t in chain.iter().skip(1) {
        if let Some(m) = declared_methods(interp, *t, false)
            .into_iter()
            .find(|m| registry.method(*m).name == name && registry.method(*m).flags & 0x7 == 6)
        {
            return Some(m);
        }
    }
    let mut owners = chain.clone();
    for t in &chain {
        if let Some(def) = registry.ty(*t).generic_definition {
            owners.push(def);
        }
    }
    let mut fallback = None;
    for m in (0..registry.method_count() as u32).map(MethodId) {
        let info = registry.method(m);
        if info.name != name || info.name == ".ctor" || info.name == ".cctor" {
            continue;
        }
        if info.declaring_type == type_id {
            return Some(m);
        }
        if fallback.is_none() && owners.contains(&info.declaring_type) {
            fallback = Some(m);
        }
    }
    fallback
}

pub(crate) fn declared_methods(interp: &Interpreter, type_id: TypeId, constructors: bool) -> Vec<MethodId> {
    let own = &interp.loader.registry.ty(type_id).methods;
    let listed = if own.is_empty() { interp.loader.framework_members(type_id).unwrap_or(own) } else { own };
    listed
        .iter()
        .copied()
        .filter(|m| {
            let info = interp.loader.registry.method(*m);
            let is_ctor = info.name == ".ctor" || info.name == ".cctor";
            is_ctor == constructors
        })
        .collect()
}

/// `BindingFlags.Public | Instance | Static`, what the overloads without flags use.
pub(crate) const PUBLIC_MEMBERS: i32 = 4 | 8 | 16;

/// The properties `GetProperties(flags)` gives: a base's private and static
/// ones are left out, the latter unless the hierarchy is flattened.
fn shown_properties(interp: &Interpreter, of: TypeId, flags: i32) -> Vec<PropertyId> {
    const DECLARED_ONLY: i32 = 2;
    const INSTANCE: i32 = 4;
    const STATIC: i32 = 8;
    const PUBLIC: i32 = 16;
    const NON_PUBLIC: i32 = 32;
    const FLATTEN: i32 = 64;
    let registry = &interp.loader.registry;
    let mut found = registry.properties_of(of);
    found.retain(|p| {
        let info = registry.property(*p);
        // `private protected` and up: what a derived type sees.
        let access = [info.getter, info.setter].iter().flatten().map(|m| registry.method(*m).flags & 0x7).max().unwrap_or(1);
        // A construction (`InputBase<string>`) shares its definition's
        // properties, which record the definition as their declarer.
        let declared_here = info.declaring_type == of || registry.ty(of).generic_definition == Some(info.declaring_type);
        let visibility = if access == 6 { PUBLIC } else { NON_PUBLIC };
        let binding = if info.is_static(registry) { STATIC } else { INSTANCE };
        flags & visibility != 0
            && flags & binding != 0
            && (declared_here || flags & DECLARED_ONLY == 0 && access > 1 && (binding == INSTANCE || flags & FLATTEN != 0))
    });
    found
}

/// Gives an enum of the framework's own the fields its members are.
fn describe_enum(interp: &mut Interpreter, id: TypeId) {
    let ty = interp.loader.registry.ty(id);
    if ty.kind == TypeKind::Enum && ty.static_fields.is_empty() {
        let members = crate::extras::enum_members(interp, id);
        interp.loader.describe_enum(id, members);
    }
}

/// The fields `GetFields(flags)` gives: a type's own, then what it inherits,
/// which leaves out a base's private and static ones.
fn fields_of(interp: &Interpreter, type_id: TypeId, flags: i32) -> Vec<FieldId> {
    const DECLARED_ONLY: i32 = 2;
    const FLATTEN: i32 = 64;
    let registry = &interp.loader.registry;
    let mut found = Vec::new();
    for (level, t) in registry.base_chain(type_id).enumerate() {
        if level > 0 && flags & DECLARED_ONLY != 0 {
            break;
        }
        let ty = registry.ty(t);
        for f in ty.instance_fields.iter().chain(&ty.static_fields) {
            let info = registry.field(*f);
            let access = info.flags & 0x7;
            let visible = if access == 6 { flags & 16 != 0 } else { flags & 32 != 0 && (level == 0 || access > 1) };
            let bound = if info.is_static { flags & 8 != 0 && (level == 0 || flags & FLATTEN != 0) } else { flags & 4 != 0 };
            if visible && bound && !found.contains(f) {
                found.push(*f);
            }
        }
    }
    found
}

/// Allocates a member handle: the id of what it describes, plus its type.
pub(crate) fn new_member(interp: &mut Interpreter, type_name: &str, id: u32, declaring: TypeId) -> Value {
    let Some(type_id) = interp
        .loader
        .registry
        .find_type_by_name(&format!("{REFLECT}.{type_name}"))
    else {
        return Value::Null;
    };
    let id = match type_name {
        "MethodInfo" | "ConstructorInfo" | "MethodBase" => crate::members::the_one(interp, MethodId(id), declaring).0,
        _ => id,
    };
    let handle = interp.alloc_object(type_id);
    set_field(interp, handle, 0, Value::I32(id as i32));
    set_field(interp, handle, 1, Value::I32(declaring.0 as i32));
    Value::Obj(handle)
}

fn member_array(
    interp: &mut Interpreter,
    type_name: &str,
    declaring: TypeId,
    members: &[MethodId],
) -> Value {
    let ids: Vec<u32> = members.iter().map(|m| m.0).collect();
    id_array(interp, type_name, declaring, &ids)
}

pub(crate) fn id_array(
    interp: &mut Interpreter,
    type_name: &str,
    declaring: TypeId,
    ids: &[u32],
) -> Value {
    let values: Vec<Value> =
        ids.iter().map(|id| new_member(interp, type_name, *id, declaring)).collect();
    let array = interp.alloc_value_array(0);
    interp.heap.with_mut::<ClrArray, _>(array, |a| {
        if let Some(v) = a.storage.values_mut() {
            *v = values;
            a.dimensions = vec![v.len() as u32];
        }
    });
    Value::Obj(array)
}

/// The attributes applied to whatever a member handle describes.
///
/// A `FieldInfo` and a `MethodInfo` both arrive here; the id space is separate
/// per kind, so the declaring type decides which registry to consult.
fn member_attributes(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Vec<Value>> {
    let target = arg(interp, args, 0)?;
    let Some(place) = member_place(interp, &target)? else { return Ok(Vec::new()) };
    let mut places = alloc::vec![place];
    let kind = target.as_handle().and_then(|h| interp.type_of(h)).map(|t| interp.loader.registry.ty(t).name.clone());
    if kind.as_deref() == Some("MethodInfo") && asks_inherited(interp, args) {
        let method = MethodId(member_id(interp, args)?);
        places.extend(overridden(interp, method).into_iter().map(|m| {
            let info = interp.loader.registry.method(m);
            (info.assembly, info.token)
        }));
    }
    attributes_along(interp, &places)
}

/// `inherit`, the last argument of `GetCustomAttributes` and `IsDefined`.
fn asks_inherited(interp: &mut Interpreter, args: &[Value]) -> bool {
    args.len() > 1 && arg(interp, args, args.len() - 1).ok().and_then(|v| v.as_i32()) == Some(1)
}

/// The methods of its base classes that a method overrides, nearest first.
fn overridden(interp: &Interpreter, method: MethodId) -> Vec<MethodId> {
    let registry = &interp.loader.registry;
    let info = registry.method(method);
    let Some(slot) = info.vtable_slot.map(|s| s as usize) else { return Vec::new() };
    let mut out: Vec<MethodId> = Vec::new();
    for base in registry.base_chain(info.declaring_type).skip(1) {
        match registry.ty(base).vtable.get(slot) {
            Some(m) if *m != method && !out.contains(m) => out.push(*m),
            Some(_) => {}
            None => break,
        }
    }
    out
}

/// A type's attributes, with what it inherits where that was asked for.
fn type_attributes(interp: &mut Interpreter, args: &[Value], id: TypeId) -> ExecResult<Vec<Value>> {
    let depth = if asks_inherited(interp, args) { usize::MAX } else { 1 };
    let registry = &interp.loader.registry;
    let places: Vec<Place> = registry.base_chain(id).take(depth).map(|t| (registry.ty(t).assembly, registry.ty(t).token)).collect();
    attributes_along(interp, &places)
}

/// The attributes of the first place, and those of the ones it derives from
/// that `[AttributeUsage]` lets through: inherited ones, and of a kind that is
/// there already only what may be there several times.
fn attributes_along(interp: &mut Interpreter, places: &[Place]) -> ExecResult<Vec<Value>> {
    let Some(((assembly, token), above)) = places.split_first() else { return Ok(Vec::new()) };
    let mut out = attribute_instances(interp, *assembly, *token)?;
    for (assembly, token) in above {
        let roots = out.clone();
        let more = interp.with_roots(&roots, |i| attribute_instances(i, *assembly, *token))?;
        for one in more {
            let Some(kind) = one.as_handle().and_then(|h| interp.type_of(h)) else { continue };
            let (inherited, several) = attribute_usage(interp, kind)?;
            let there = |v: &Value| v.as_handle().and_then(|h| interp.peek_type_of(h)) == Some(kind);
            if inherited && (several || !out.iter().any(there)) {
                out.push(one);
            }
        }
    }
    Ok(out)
}

/// `Inherited` and `AllowMultiple` of an attribute class.
fn attribute_usage(interp: &mut Interpreter, kind: TypeId) -> ExecResult<(bool, bool)> {
    let chain: Vec<TypeId> = interp.loader.registry.base_chain(kind).collect();
    for ty in chain {
        let (assembly, token) = (interp.loader.registry.ty(ty).assembly, interp.loader.registry.ty(ty).token);
        interp.loader.load_attributes_on(assembly, token)?;
        for a in interp.loader.attributes_on(assembly, token) {
            let of = interp.loader.registry.method(a.constructor).declaring_type;
            if !interp.loader.registry.ty(of).is_named("System", "AttributeUsageAttribute") {
                continue;
            }
            // A named argument is its name, counted, and here a byte.
            let said = |name: &str| {
                let counted: Vec<u8> = core::iter::once(name.len() as u8).chain(name.bytes()).collect();
                let at = a.value.windows(counted.len()).position(|w| w == counted)?;
                a.value.get(at + counted.len()).map(|b| *b != 0)
            };
            return Ok((said("Inherited").unwrap_or(true), said("AllowMultiple").unwrap_or(false)));
        }
    }
    Ok((true, false))
}

type Place = (AssemblyId, rustclr_core::metadata::Token);

/// Where the attributes of a type, a member, a parameter, an assembly or a
/// module are, if it has any metadata.
pub(crate) fn element_place(interp: &mut Interpreter, target: &Value) -> ExecResult<Option<Place>> {
    use rustclr_core::metadata::{TableId, Token};
    let handle = target.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
    if let Some(ty) = interp.type_from_object(handle) {
        let ty = interp.loader.registry.ty(ty);
        return Ok(Some((ty.assembly, ty.token)));
    }
    let kind = interp.type_of(handle).map(|t| interp.loader.registry.ty(t).name.clone()).unwrap_or_default();
    Ok(match &*kind {
        "ParameterInfo" => {
            let (method, position) = unpack_parameter(member_id(interp, core::slice::from_ref(target))?);
            let info = interp.loader.registry.method(method);
            let (assembly, at) = (info.assembly, (info.token.row(), position as u16));
            interp.loader.assembly(assembly).param_rows.get(&at).map(|row| (assembly, Token::new(TableId::Param, *row)))
        }
        "Assembly" | "Module" => {
            let id = assembly_of(interp, core::slice::from_ref(target))?;
            (id != AssemblyId(0)).then(|| (id, Token::new(if kind == "Module" { TableId::Module } else { TableId::Assembly }, 1)))
        }
        _ => member_place(interp, target)?,
    })
}

fn member_place(interp: &mut Interpreter, target: &Value) -> ExecResult<Option<Place>> {
    let handle = target
        .as_handle()
        .filter(|h| !h.is_null())
        .ok_or_else(ExecutionError::null_reference)?;
    let id = field(interp, handle, 0).as_i32().unwrap_or(0) as u32;
    let Some(kind) = interp.type_of(handle) else { return Ok(None) };
    let kind_name = interp.loader.registry.ty(kind).full_name();
    // A property's attributes hang off its `Property` row, which the registry
    // records per assembly; its id is not a method id.
    if kind_name == "System.Reflection.PropertyInfo" {
        let declaring = interp.loader.registry.property(PropertyId(id)).declaring_type;
        let assembly = interp.loader.registry.ty(declaring).assembly;
        let row = interp
            .loader
            .assembly(assembly)
            .property_by_row
            .iter()
            .find(|(_, p)| p.0 == id)
            .map(|(row, _)| row);
        let Some(row) = row else { return Ok(None) };
        let token = rustclr_core::metadata::Token::new(rustclr_core::metadata::TableId::Property, row);
        return Ok(Some((assembly, token)));
    }
    if kind_name == "System.Reflection.EventInfo" {
        let event = interp.loader.registry.event(id);
        let (row, assembly) = (event.row, interp.loader.registry.ty(event.declaring_type).assembly);
        return Ok(Some((assembly, rustclr_core::metadata::Token::new(rustclr_core::metadata::TableId::Event, row))));
    }
    let is_field = kind_name == "System.Reflection.FieldInfo";

    let (assembly, token) = if is_field {
        let info = interp.loader.registry.field(FieldId(id));
        (info.declaring_type, info.token)
    } else {
        let info = interp.loader.registry.method(MethodId(id));
        (info.declaring_type, info.token)
    };
    // A field records its declaring *type*, so the assembly comes from there.
    let assembly = interp.loader.registry.ty(assembly).assembly;
    Ok(Some((assembly, token)))
}

/// Whether two member handles describe the same member.
fn same_member(interp: &mut Interpreter, args: &[Value]) -> ExecResult<bool> {
    let left = arg(interp, args, 0)?;
    let right = arg(interp, args, 1)?;
    let (Some(a), Some(b)) = (
        left.as_handle().filter(|h| !h.is_null()),
        right.as_handle().filter(|h| !h.is_null()),
    ) else {
        // One or both are null: equal only when both are.
        return Ok(left.is_null() && right.is_null());
    };
    if a == b {
        return Ok(true);
    }
    // A field and a property may have the same number.
    let member = member_identity(interp, a);
    Ok(member.is_some() && member == member_identity(interp, b))
}

/// What a member object describes: its kind, its number and the type it was
/// asked of. `None` for an object that is no native member.
pub(crate) fn member_identity(interp: &Interpreter, h: Handle) -> Option<(TypeId, i32, i32)> {
    let kind = interp.old_type_of(h)?;
    let ty = interp.loader.registry.ty(kind);
    if ty.namespace != REFLECT || !matches!(&*ty.name, "PropertyInfo" | "EventInfo" | "FieldInfo" | "MethodInfo" | "ConstructorInfo" | "MethodBase" | "MemberInfo") {
        return None;
    }
    let part = |n: usize| interp.heap.with::<rustclr_core::ClrObject, _>(h, |o| o.fields.get(n).and_then(|v| v.as_i32())).flatten();
    Some((kind, part(0)?, part(1)?))
}

fn parameter_attributes(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Vec<Value>> {
    let (method, position) = unpack_parameter(member_id(interp, args)?);
    let info = interp.loader.registry.method(method);
    let (assembly, at) = (info.assembly, (info.token.row(), position as u16));
    let tables = interp.loader.assembly(assembly);
    let (row, is_params) = (tables.param_rows.get(&at).copied(), tables.param_arrays.contains(&at));
    let mut found = match row {
        Some(param) => attribute_instances(interp, assembly, rustclr_core::metadata::Token::new(rustclr_core::metadata::TableId::Param, param))?,
        None => Vec::new(),
    };
    // A program's own has the attribute itself.
    if is_params && row.is_none() {
        if let Some(of) = interp.loader.registry.find_type_by_name("System.ParamArrayAttribute") {
            found.push(Value::Obj(interp.alloc_object(of)));
        }
    }
    Ok(found)
}

/// A parameter's declared name, or `argN` when the metadata has none.
///
/// The `Param` table is separate from the signature and a method may omit rows
/// for parameters it did not name — a native binding has none at all. Falling
/// back to a positional name says "not recorded" rather than inventing one.
fn parameter_name(interp: &Interpreter, method: MethodId, position: usize) -> String {
    interp
        .loader
        .registry
        .method(method)
        .param_names
        .get(position)
        .filter(|n| !n.is_empty())
        .cloned()
        .unwrap_or_else(|| format!("arg{position}"))
}

/// The construction of `declaring` that `reached` is or derives from.
fn construction_of(interp: &Interpreter, reached: TypeId, declaring: TypeId) -> Option<TypeId> {
    let registry = &interp.loader.registry;
    registry.base_chain(reached).find(|t| *t == declaring || registry.ty(*t).generic_definition == Some(declaring))
}

/// What the declaring type's parameters are for a member handle: `T` is
/// `Order` for a property reached through `typeof(Page<Order>)`.
pub(crate) fn class_arguments(interp: &mut Interpreter, args: &[Value], declaring: TypeId) -> Vec<TypeId> {
    let Some(handle) = arg(interp, args, 0).ok().and_then(|v| v.as_handle()).filter(|h| !h.is_null()) else { return Vec::new() };
    let reached = TypeId(field(interp, handle, 1).as_i32().unwrap_or(-1) as u32);
    if !reached.is_valid() || reached.index() >= interp.loader.registry.type_count() {
        return Vec::new();
    }
    let Some(seen) = construction_of(interp, reached, declaring) else { return Vec::new() };
    let ty = interp.loader.registry.ty(seen);
    let (args, parameters) = (ty.generic_args.clone(), ty.generic_param_count);
    // `typeof(Page<>)`: the parameters themselves. An object of a framework
    // class does not know its own, so that one stays silent.
    if args.is_empty() && parameters > 0 && !interp.loader.is_framework_type(seen) {
        return (0..parameters).map(|n| interp.loader.type_parameter_of(seen, n)).collect();
    }
    args
}

/// `TypeAttributes` as the metadata has them; public for a native type.
fn type_flags(interp: &Interpreter, t: TypeId) -> u32 {
    let info = interp.loader.registry.ty(t);
    // An array is as visible as what it is of.
    if let Some(element) = info.element_type.filter(|_| info.is_array()) {
        return type_flags(interp, element);
    }
    let info = interp.loader.registry.ty(info.generic_definition.unwrap_or(t));
    interp.loader.assembly_opt(info.assembly).and_then(|a| a.type_flags.get(&info.token.row()).copied()).unwrap_or(1)
}

fn visible(interp: &mut Interpreter, args: &[Value], any: &[u32]) -> ExecResult<Option<Value>> {
    let t = described(interp, args, 0)?;
    let flags = type_flags(interp, t) & 7;
    Ok(Some(Value::I32(any.contains(&flags) as i32)))
}

/// Visibility, accessors, defaults and interfaces: what a serializer asks
/// before it writes or builds an object.
fn register_descriptions(interp: &mut Interpreter) {
    const TYPE: &str = "System.Type";
    const ACCESS: u16 = 0x7;
    const PUBLIC: u16 = 0x6;
    for type_name in ["MethodInfo", "ConstructorInfo", "MethodBase"] {
        let full: &'static str = Box::leak(format!("{REFLECT}.{type_name}").into_boxed_str());
        interp.register_native(key(full, "get_IsPublic()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            Ok(Some(Value::I32((i.loader.registry.method(id).flags & ACCESS == PUBLIC) as i32)))
        });
        interp.register_native(key(full, "get_IsAbstract()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            Ok(Some(Value::I32(i.loader.registry.method(id).is_abstract() as i32)))
        });
    }
    // Type visibility, from the program's own metadata; a type of the runtime
    // itself is public.
    let visibility: [(&str, rustclr_core::interp::NativeFn); 8] = [
        ("get_IsPublic()", |i, a| visible(i, a, &[1])),
        ("get_IsNotPublic()", |i, a| visible(i, a, &[0])),
        ("get_IsNestedPublic()", |i, a| visible(i, a, &[2])),
        ("get_IsNestedPrivate()", |i, a| visible(i, a, &[3])),
        ("get_IsNestedFamily()", |i, a| visible(i, a, &[4])),
        ("get_IsNestedAssembly()", |i, a| visible(i, a, &[5])),
        ("get_IsVisible()", |i, a| visible(i, a, &[1, 2])),
        ("get_IsNestedFamORAssem()", |i, a| visible(i, a, &[7])),
    ];
    for (name, f) in visibility {
        interp.register_native(key(TYPE, name), f);
    }
    interp.register_native(key(TYPE, "get_IsSerializable()"), |i, a| {
        let t = described(i, a, 0)?;
        Ok(Some(Value::I32((type_flags(i, t) & 0x2000 != 0) as i32)))
    });
    const FIELD: &str = "System.Reflection.FieldInfo";
    interp.register_native(key(FIELD, "get_IsPublic()"), |i, a| {
        let id = FieldId(member_id(i, a)?);
        Ok(Some(Value::I32((i.loader.registry.field(id).flags & ACCESS == PUBLIC) as i32)))
    });
    interp.register_native(key(FIELD, "get_IsInitOnly()"), |i, a| {
        let id = FieldId(member_id(i, a)?);
        Ok(Some(Value::I32((i.loader.registry.field(id).flags & 0x20 != 0) as i32)))
    });
    interp.register_native(key(FIELD, "get_IsLiteral()"), |i, a| {
        let id = FieldId(member_id(i, a)?);
        Ok(Some(Value::I32(i.loader.registry.field(id).is_literal as i32)))
    });

    // `SetMethod` answers for a private accessor too; `GetSetMethod()` does not.
    const PROPERTY: &str = "System.Reflection.PropertyInfo";
    fn accessor(i: &mut Interpreter, a: &[Value], setter: bool, hidden: bool) -> ExecResult<Option<Value>> {
        let id = PropertyId(member_id(i, a)?);
        // Of `Box<int>`, if that is where the property was found.
        let reached = reached_type(i, a)?;
        let property = i.loader.registry.property(id);
        let declaring = if reached.is_valid() { reached } else { property.declaring_type };
        let method = if setter { property.setter } else { property.getter };
        let method = method.filter(|m| hidden || i.loader.registry.method(*m).flags & ACCESS == PUBLIC);
        Ok(Some(match method {
            Some(m) => new_member(i, "MethodInfo", m.0, declaring),
            None => Value::Null,
        }))
    }
    interp.register_native(key(PROPERTY, "get_GetMethod()"), |i, a| accessor(i, a, false, true));
    interp.register_native(key(PROPERTY, "get_SetMethod()"), |i, a| accessor(i, a, true, true));
    interp.register_native(key(PROPERTY, "GetGetMethod()"), |i, a| accessor(i, a, false, false));
    interp.register_native(key(PROPERTY, "GetSetMethod()"), |i, a| accessor(i, a, true, false));
    interp.register_native(key(PROPERTY, "GetGetMethod/1"), |i, a| {
        let hidden = arg_i32(i, a, 1)? != 0;
        accessor(i, a, false, hidden)
    });
    interp.register_native(key(PROPERTY, "GetSetMethod/1"), |i, a| {
        let hidden = arg_i32(i, a, 1)? != 0;
        accessor(i, a, true, hidden)
    });

    const PARAMETER: &str = "System.Reflection.ParameterInfo";
    fn default_of(i: &Interpreter, packed: u32) -> Option<(u8, Vec<u8>)> {
        let (method, position) = unpack_parameter(packed);
        let info = i.loader.registry.method(method);
        i.loader.assembly(info.assembly).param_defaults.get(&(info.token.row(), position as u16)).cloned()
    }
    interp.register_native(key(PARAMETER, "get_HasDefaultValue()"), |i, a| {
        let id = member_id(i, a)?;
        Ok(Some(Value::I32(default_of(i, id).is_some() as i32)))
    });
    interp.register_native(key(PARAMETER, "get_IsOptional()"), |i, a| Ok(Some(Value::I32((crate::compat::parameter_flags(i, a)? & 0x10 != 0) as i32))));
    interp.register_native(key(PARAMETER, "get_RawDefaultValue()"), |i, a| {
        let id = member_id(i, a)?;
        let Some((element, bytes)) = default_of(i, id) else { return no_default(i, a) };
        Ok(Some(match rustclr_core::loader::decode_constant(element, &bytes) {
            // An enum's is the number it is.
            Some(value) => {
                use rustclr_core::metadata::signature::element_type as et;
                use rustclr_core::Primitive;
                let of = match element {
                    et::BOOLEAN => Primitive::Boolean,
                    et::CHAR => Primitive::Char,
                    et::I1 => Primitive::SByte,
                    et::U1 => Primitive::Byte,
                    et::I2 => Primitive::Int16,
                    et::U2 => Primitive::UInt16,
                    et::U4 => Primitive::UInt32,
                    et::I8 => Primitive::Int64,
                    et::U8 => Primitive::UInt64,
                    et::R4 => Primitive::Single,
                    et::R8 => Primitive::Double,
                    _ => Primitive::Int32,
                };
                let of = i.loader.primitive_type(of);
                crate::collections::box_for_object(i, value, Some(of))
            }
            None => return i.native("System.Reflection.ParameterInfo::get_DefaultValue()").map_or(Ok(None), |f| f(i, a)),
        }))
    });
    /// `Missing.Value` for an argument that may be left out, `DBNull.Value` for
    /// one that may not.
    fn no_default(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
        let optional = crate::compat::parameter_flags(i, a)? & 0x10 != 0;
        crate::gaps::forward_static(i, "System.Reflection.TypeExtras", "NoDefault", vec![Value::I32(optional as i32)], false)
    }
    interp.register_native(key(PARAMETER, "get_DefaultValue()"), |i, a| {
        use rustclr_core::metadata::signature::element_type as et;
        let id = member_id(i, a)?;
        let Some((element, bytes)) = default_of(i, id) else { return no_default(i, a) };
        if element == rustclr_core::loader::DATETIME_CONSTANT {
            let ticks = bytes.get(..8).and_then(|b| b.try_into().ok()).map_or(0, i64::from_le_bytes);
            let of = i.loader.registry.find_type_by_name("System.DateTime");
            let value = crate::datetime::date_value(ticks, 0)?.unwrap_or(Value::Null);
            return Ok(Some(crate::collections::box_for_object(i, value, of)));
        }
        if element == rustclr_core::loader::DECIMAL_CONSTANT {
            // scale, sign, then the high, middle and low words.
            let word = |n: usize| bytes.get(2 + n * 4..6 + n * 4).and_then(|b| b.try_into().ok()).map_or(0, u32::from_le_bytes) as u128;
            let d = crate::decimal::Dec {
                neg: bytes.get(1).is_some_and(|b| *b != 0),
                scale: bytes.first().copied().unwrap_or(0) as u32,
                mant: word(0) << 64 | word(1) << 32 | word(2),
            };
            let of = i.loader.registry.find_type_by_name("System.Decimal");
            let value = crate::decimal::encode(i, d);
            return Ok(Some(crate::collections::box_for_object(i, value, of)));
        }
        if element == et::STRING {
            let units: Vec<u16> = bytes.chunks_exact(2).map(|c| u16::from_le_bytes([c[0], c[1]])).collect();
            return Ok(Some(string_value(i, &String::from_utf16_lossy(&units))));
        }
        let Some(value) = rustclr_core::loader::decode_constant(element, &bytes) else { return Ok(Some(Value::Null)) };
        // Boxed as what the parameter is: an enum's default is the enum.
        let (method, position) = unpack_parameter(id);
        let info = i.loader.registry.method(method);
        let (assembly, sig) = (info.assembly, info.signature.params.get(position).cloned());
        let ty = sig.and_then(|s| i.loader.reflect_type_sig(assembly, &s));
        let ty = ty.map(|t| i.loader.registry.ty(t).generic_args.first().copied().unwrap_or(t));
        Ok(Some(crate::collections::box_for_object(i, value, ty)))
    });

    interp.register_native(key(TYPE, "GetInterfaces()"), |i, a| {
        let id = described(i, a, 0)?;
        let interfaces = i.loader.reflect_interfaces(id);
        let objects: Vec<Value> = interfaces.into_iter().map(|t| Value::Obj(i.type_object(t))).collect();
        let array = i.alloc_value_array(0);
        i.heap.with_mut::<ClrArray, _>(array, |a| {
            if let Some(v) = a.storage.values_mut() {
                *v = objects;
                a.dimensions = vec![v.len() as u32];
            }
        });
        Ok(Some(Value::Obj(array)))
    });
    // GetInterfaceMap(interface): what runs for each of its methods.
    interp.register_native(key(TYPE, "GetInterfaceMap/1"), |i, a| {
        let (id, interface) = (described(i, a, 0)?, described(i, a, 1)?);
        if i.loader.registry.ty(interface).kind != TypeKind::Interface {
            return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Type passed must be an interface."));
        }
        if !i.loader.reflect_interfaces(id).contains(&interface) {
            return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Interface not found."));
        }
        let definition = i.loader.registry.ty(interface).generic_definition.unwrap_or(interface);
        crate::members::describe(i, definition);
        crate::members::describe(i, id);
        let declared = declared_methods(i, definition, false);
        let mut found = Vec::with_capacity(declared.len());
        for m in &declared {
            found.push(i.implementation_on(id, *m)?);
        }
        let from = member_array(i, "MethodInfo", interface, &declared);
        i.with_roots(&[from.clone()], |i| {
            let to = member_array(i, "MethodInfo", id, &found);
            let args = vec![arg(i, a, 0)?, arg(i, a, 1)?, from.clone(), to];
            crate::gaps::forward_static(i, "System.Reflection.InterfaceMaps", "Of", args, false)
        })
    });
    interp.register_native(key(TYPE, "GetConstructors/1"), |i, a| {
        let id = described(i, a, 0)?;
        crate::members::describe(i, id);
        let flags = arg_i32(i, a, 1)?;
        let mut members = declared_methods(i, id, true);
        members.retain(|m| {
            let info = i.loader.registry.method(*m);
            let visible = if info.flags & ACCESS == PUBLIC { 16 } else { 32 };
            let binding = if info.is_static() { 8 } else { 4 };
            flags & visible != 0 && flags & binding != 0
        });
        Ok(Some(member_array(i, "ConstructorInfo", id, &members)))
    });
}

/// Packs a method id and a parameter position into one member id.
///
/// A parameter has no id of its own in the registry — it is the *n*th entry of
/// a method's signature — so the pair is what identifies it. 8 bits of position
/// is more than the 256-argument limit any real method comes near.
fn pack_parameter(method: MethodId, position: usize) -> u32 {
    (method.0 << 8) | (position as u32 & 0xFF)
}

fn unpack_parameter(packed: u32) -> (MethodId, usize) {
    (MethodId(packed >> 8), (packed & 0xFF) as usize)
}

/// The id a member handle carries.
/// What a program's own kind of ParameterInfo put in one of the protected
/// fields; none for the runtime's.
pub(crate) fn own_parameter(interp: &mut Interpreter, args: &[Value], slot: usize) -> Option<Value> {
    let handle = arg(interp, args, 0).ok()?.as_handle().filter(|h| !h.is_null())?;
    let ty = interp.type_of(handle)?;
    if interp.loader.is_framework_type(ty) {
        return None;
    }
    Some(field(interp, handle, slot))
}

pub(crate) fn member_id(interp: &mut Interpreter, args: &[Value]) -> ExecResult<u32> {
    let handle = arg(interp, args, 0)?
        .as_handle()
        .filter(|h| !h.is_null())
        .ok_or_else(ExecutionError::null_reference)?;
    if let Some(id) = crate::emit::dynamic_method_id(interp, handle) {
        return id;
    }
    Ok(field(interp, handle, 0).as_i32().unwrap_or(0) as u32)
}

/// The same, of a method about to run: a dynamic one gets its body.
fn runnable_id(interp: &mut Interpreter, args: &[Value]) -> ExecResult<u32> {
    if let Some(h) = arg(interp, args, 0)?.as_handle().filter(|h| !h.is_null()) {
        if let Some(id) = crate::emit::finished_method_id(interp, h) {
            return id;
        }
    }
    member_id(interp, args)
}

fn register_members(interp: &mut Interpreter) {
    // `info != null` compiles to `op_Inequality` on the member type, not to a
    // null check, so these have to exist or the comparison fails to resolve.
    // Member handles compare by what they describe: two handles for the same
    // method are equal even though they are separate objects.
    for type_name in [
        "MemberInfo",
        "MethodInfo",
        "ConstructorInfo",
        "MethodBase",
        "FieldInfo",
        "PropertyInfo",
        "EventInfo",
    ] {
        let full: &'static str = Box::leak(format!("{REFLECT}.{type_name}").into_boxed_str());
        interp.register_native(key(full, "op_Equality/2"), |i, a| {
            Ok(Some(Value::I32(same_member(i, a)? as i32)))
        });
        interp.register_native(key(full, "op_Inequality/2"), |i, a| {
            Ok(Some(Value::I32(!same_member(i, a)? as i32)))
        });
        interp.register_native(key(full, "Equals(object)"), |i, a| {
            Ok(Some(Value::I32(same_member(i, a)? as i32)))
        });
        interp.register_native(key(full, "GetHashCode()"), |i, a| {
            Ok(Some(Value::I32(member_id(i, a)? as i32)))
        });
        for member in ["GetCustomAttributes/1", "GetCustomAttributes/2"] {
            interp.register_native(key(full, member), |i, a| {
                let instances = member_attributes(i, a)?;
                Ok(Some(filtered_attributes(i, a, instances)))
            });
        }
        interp.register_native(key(full, "get_ReflectedType()"), |i, a| {
            let id = reflected_type(i, a)?;
            Ok(Some(Value::Obj(i.type_object(id))))
        });
        interp.register_native(key(full, "IsDefined/2"), |i, a| {
            if asks_compiler_generated(i, a) {
                return Ok(Some(Value::I32(compiler_made(i, a)? as i32)));
            }
            let is_method = arg_handle(i, a, 0).ok().and_then(|h| i.type_of(h)).is_some_and(|t| i.loader.registry.ty(t).name == "MethodInfo");
            let method = MethodId(member_id(i, a)?);
            if is_method && asks_for(i, a, "ExtensionAttribute") && is_extension(i, method) {
                return Ok(Some(Value::I32(1)));
            }
            let instances = member_attributes(i, a)?;
            Ok(Some(Value::I32(!matching(i, a, &instances).is_empty() as i32)))
        });
    }

    for type_name in ["MethodInfo", "ConstructorInfo", "MemberInfo", "MethodBase"] {
        let full: &'static str = Box::leak(format!("{REFLECT}.{type_name}").into_boxed_str());
        interp.register_native(key(full, "get_Name()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            let name = i.loader.registry.method(id).name.clone();
            Ok(Some(string_value(i, &name)))
        });
        interp.register_native(key(full, "ToString()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            let text = method_text(i, a, id);
            Ok(Some(string_value(i, &text)))
        });
        interp.register_native(key(full, "get_IsStatic()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            Ok(Some(Value::I32(i.loader.registry.method(id).is_static() as i32)))
        });
        interp.register_native(key(full, "get_IsVirtual()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            Ok(Some(Value::I32(i.loader.registry.method(id).is_virtual() as i32)))
        });
        interp.register_native(key(full, "get_DeclaringType()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            let declaring = i.loader.registry.method(id).declaring_type;
            declaring_as_seen(i, a, declaring)
        });
        interp.register_native(key(full, "get_ReturnType()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            let info = i.loader.registry.method(id);
            let declaring = info.declaring_type;
            let closed = class_arguments(i, a, declaring);
            let resolved = method_type(i, id, None, &closed).unwrap_or_else(|| i.loader.core().object);
            let handle = i.type_object(resolved);
            Ok(Some(Value::Obj(handle)))
        });
        interp.register_native(key(full, "Invoke/2"), invoke_method);
        interp.register_native(key(full, "Invoke/3"), invoke_method);
        // Invoke(object, BindingFlags, Binder, object[], CultureInfo)
        interp.register_native(key(full, "Invoke/5"), |i, a| {
            let id = MethodId(runnable_id(i, a)?);
            let (target, given) = (arg(i, a, 1)?, arg(i, a, 4)?.as_handle().filter(|h| !h.is_null()));
            let supplied = given.map(|h| array_values(i, h)).unwrap_or_default();
            let wrap = arg_i32(i, a, 2)? & DO_NOT_WRAP_EXCEPTIONS == 0;
            let on = static_construction(i, a, id);
            run_method_on(i, id, target, supplied, given, wrap, on)
        });
        interp.register_native(key(full, "Invoke(object[])"), invoke_constructor);
        // Invoke(BindingFlags, Binder, object[], CultureInfo)
        interp.register_native(key(full, "Invoke/4"), |i, a| {
            let given = arg(i, a, 3)?.as_handle().filter(|h| !h.is_null());
            let supplied = given.map(|h| array_values(i, h)).unwrap_or_default();
            let wrap = arg_i32(i, a, 1)? & DO_NOT_WRAP_EXCEPTIONS == 0;
            let (id, reached) = (MethodId(member_id(i, a)?), reached_type(i, a)?);
            run_constructor(i, id, reached, given, supplied, wrap)
        });
    }

    // `MethodBase.GetParameters()`. The names are not here — those live in the
    // `Param` table, which the loader does not read — so a `ParameterInfo`
    // reports its position and its type, and `get_Name` answers `argN`. That is
    // a narrowing rather than a guess: nothing invents a name that was in the
    // metadata and got lost.
    for type_name in ["MethodInfo", "ConstructorInfo", "MethodBase", "Emit.DynamicMethod"] {
        let full: &'static str = Box::leak(format!("{REFLECT}.{type_name}").into_boxed_str());
        interp.register_native(key(full, "GetParameters()"), |i, a| {
            let id = MethodId(member_id(i, a)?);
            let info = i.loader.registry.method(id);
            let mut declaring = info.declaring_type;
            let count = info.signature.params.len();
            // the type the MethodInfo was reached through (`Action<Button>`),
            // so a parameter typed `!0` resolves to `Button`, not `object`
            if let Some(h) = arg(i, a, 0).ok().and_then(|v| v.as_handle()).filter(|h| !h.is_null()) {
                if crate::emit::dynamic_method_id(i, h).is_none() {
                    let reached = TypeId(field(i, h, 1).as_i32().unwrap_or(-1) as u32);
                    if reached.is_valid() && reached.index() < i.loader.registry.type_count() {
                        declaring = reached;
                    }
                }
            }
            // The id a `ParameterInfo` carries packs the method and the
            // position, because a parameter has no id of its own in the
            // registry and the pair is what identifies it.
            let ids: Vec<u32> = (0..count).map(|n| pack_parameter(id, n)).collect();
            Ok(Some(id_array(i, "ParameterInfo", declaring, &ids)))
        });
    }

    // An indexer's parameters are its getter's, or its setter's less the value.
    // Serializers ask every property, to skip `this[int]`.
    let property_info: &'static str = Box::leak(format!("{REFLECT}.PropertyInfo").into_boxed_str());
    interp.register_native(key(property_info, "GetIndexParameters()"), |i, a| {
        let id = PropertyId(member_id(i, a)?);
        let reached = reached_type(i, a)?;
        let property = i.loader.registry.property(id);
        let declaring = if reached.is_valid() { reached } else { property.declaring_type };
        let (method, count) = match (property.getter, property.setter) {
            (Some(getter), _) => (Some(getter), i.loader.registry.method(getter).signature.params.len()),
            (None, Some(setter)) => (Some(setter), i.loader.registry.method(setter).signature.params.len().saturating_sub(1)),
            (None, None) => (None, 0),
        };
        let ids: Vec<u32> = match method {
            Some(m) => (0..count).map(|n| pack_parameter(m, n)).collect(),
            None => Vec::new(),
        };
        Ok(Some(id_array(i, "ParameterInfo", declaring, &ids)))
    });

    let parameter: &'static str = Box::leak(format!("{REFLECT}.ParameterInfo").into_boxed_str());
    interp.register_native(key(parameter, ".ctor()"), |_i, _a| Ok(None));
    interp.register_native(key(parameter, "get_Position()"), |i, a| {
        if let Some(own) = own_parameter(i, a, 7) {
            return Ok(Some(Value::I32(own.as_i32().unwrap_or(0))));
        }
        let (_, position) = unpack_parameter(member_id(i, a)?);
        Ok(Some(Value::I32(position as i32)))
    });
    interp.register_native(key(parameter, "get_Name()"), |i, a| {
        if let Some(own) = own_parameter(i, a, 6) {
            return Ok(Some(own));
        }
        let (method, position) = unpack_parameter(member_id(i, a)?);
        let name = parameter_name(i, method, position);
        Ok(Some(string_value(i, &name)))
    });
    interp.register_native(key(parameter, "get_ParameterType()"), |i, a| {
        if let Some(own) = own_parameter(i, a, 3) {
            return Ok(Some(own));
        }
        let (method, position) = unpack_parameter(member_id(i, a)?);
        let declaring = i.loader.registry.method(method).declaring_type;
        let closed = class_arguments(i, a, declaring);
        // `MethodInfo.ReturnParameter` is the last position there is.
        let at = if position == 0xFF { None } else { Some(position) };
        let resolved = method_type(i, method, at, &closed).unwrap_or_else(|| i.loader.core().object);
        let handle = i.type_object(resolved);
        Ok(Some(Value::Obj(handle)))
    });
    // `Int32 count`
    interp.register_native(key(parameter, "ToString()"), |i, a| {
        let (method, position) = unpack_parameter(member_id(i, a)?);
        let declaring = i.loader.registry.method(method).declaring_type;
        let closed = class_arguments(i, a, declaring);
        let at = if position == 0xFF { None } else { Some(position) };
        let of = method_type(i, method, at, &closed).unwrap_or(i.loader.core().object);
        let text = format!("{} {}", short_type(i, of), if at.is_some() { parameter_name(i, method, position) } else { String::new() });
        Ok(Some(string_value(i, &text)))
    });
    for member in ["GetCustomAttributes/1", "GetCustomAttributes/2"] {
        interp.register_native(key(parameter, member), |i, a| {
            let instances = parameter_attributes(i, a)?;
            Ok(Some(filtered_attributes(i, a, instances)))
        });
    }
    interp.register_native(key(parameter, "IsDefined/2"), |i, a| {
        let instances = parameter_attributes(i, a)?;
        Ok(Some(Value::I32(!matching(i, a, &instances).is_empty() as i32)))
    });

    let property: &'static str = Box::leak(format!("{REFLECT}.PropertyInfo").into_boxed_str());
    interp.register_native(key(property, "get_Name()"), |i, a| {
        let id = PropertyId(member_id(i, a)?);
        let name = i.loader.registry.property(id).name.clone();
        Ok(Some(string_value(i, &name)))
    });
    interp.register_native(key(property, "ToString()"), |i, a| {
        let id = PropertyId(member_id(i, a)?);
        let text = property_text(i, a, id);
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native(key(property, "get_CanRead()"), |i, a| {
        let id = PropertyId(member_id(i, a)?);
        Ok(Some(Value::I32(i.loader.registry.property(id).can_read() as i32)))
    });
    interp.register_native(key(property, "get_CanWrite()"), |i, a| {
        let id = PropertyId(member_id(i, a)?);
        Ok(Some(Value::I32(i.loader.registry.property(id).can_write() as i32)))
    });
    interp.register_native(key(property, "get_DeclaringType()"), |i, a| {
        let id = PropertyId(member_id(i, a)?);
        let declaring = i.loader.registry.property(id).declaring_type;
        declaring_as_seen(i, a, declaring)
    });
    interp.register_native(key(property, "get_PropertyType()"), |i, a| {
        let id = PropertyId(member_id(i, a)?);
        let property = i.loader.registry.property(id);
        let closed = class_arguments(i, a, property.declaring_type);
        let property = i.loader.registry.property(id);
        // The type comes from whichever accessor exists: a getter's return
        // type, or a setter's last parameter.
        // `reflect_type_sig` keeps type arguments and array element types, so
        // a serializer can tell what a `List<Item>` property holds.
        let resolved = match (property.getter, property.setter) {
            (Some(getter), _) => {
                let info = i.loader.registry.method(getter);
                let assembly = info.assembly;
                let sig = info.signature.return_type.clone();
                i.loader.reflect_type_sig_in(assembly, &sig, &closed)
            }
            (None, Some(setter)) => {
                let info = i.loader.registry.method(setter);
                let assembly = info.assembly;
                let sig = info.signature.params.last().cloned();
                sig.and_then(|s| i.loader.reflect_type_sig_in(assembly, &s, &closed))
            }
            (None, None) => None,
        };
        let handle = i.type_object(resolved.unwrap_or_else(|| i.loader.core().object));
        Ok(Some(Value::Obj(handle)))
    });
    for member in ["GetValue(object)", "GetValue/1", "GetValue/2"] {
        interp.register_native(key(property, member), |i, a| {
            let id = PropertyId(member_id(i, a)?);
            let property = i.loader.registry.property(id);
            let Some(getter) = property.getter else {
                return Err(ExecutionError::exception(
                    ClrExceptionKind::InvalidOperation,
                    format!("property {} has no getter", property.name),
                ));
            };
            let target = arg(i, a, 1).unwrap_or(Value::Null);
            // An indexer's arguments come after it.
            let given = if a.len() > 2 { arg(i, a, 2)?.as_handle().filter(|h| !h.is_null()) } else { None };
            let supplied = given.map(|h| array_values(i, h)).unwrap_or_default();
            let on = static_construction(i, a, getter);
            run_method_on(i, getter, target, supplied, given, true, on)
        });
    }
    for member in ["SetValue(object,object)", "SetValue/2", "SetValue/3"] {
        interp.register_native(key(property, member), |i, a| {
            let id = PropertyId(member_id(i, a)?);
            let property = i.loader.registry.property(id);
            let Some(setter) = property.setter else {
                return Err(ExecutionError::exception(
                    ClrExceptionKind::InvalidOperation,
                    format!("property {} has no setter", property.name),
                ));
            };
            let target = arg(i, a, 1).unwrap_or(Value::Null);
            let value = arg(i, a, 2).unwrap_or(Value::Null);
            let given = if a.len() > 3 { arg(i, a, 3)?.as_handle().filter(|h| !h.is_null()) } else { None };
            let mut supplied = given.map(|h| array_values(i, h)).unwrap_or_default();
            supplied.push(value);
            let on = static_construction(i, a, setter);
            run_method_on(i, setter, target, supplied, None, true, on)?;
            Ok(None)
        });
    }

    register_assembly(interp);
    register_descriptions(interp);

    let field_type: &'static str = Box::leak(format!("{REFLECT}.FieldInfo").into_boxed_str());
    interp.register_native(key(field_type, "ToString()"), |i, a| {
        let id = FieldId(member_id(i, a)?);
        let info = i.loader.registry.field(id);
        let (sig, declaring, name) = (info.signature.clone(), info.declaring_type, info.name.clone());
        let assembly = i.loader.registry.ty(declaring).assembly;
        let closed = class_arguments(i, a, declaring);
        let of = i.loader.reflect_type_sig_in(assembly, &sig, &closed).unwrap_or_else(|| i.loader.core().object);
        let text = format!("{} {name}", short_type(i, of));
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native(key(field_type, "get_Name()"), |i, a| {
        let id = FieldId(member_id(i, a)?);
        let name = i.loader.registry.field(id).name.clone();
        Ok(Some(string_value(i, &name)))
    });
    interp.register_native(key(field_type, "get_IsStatic()"), |i, a| {
        let id = FieldId(member_id(i, a)?);
        Ok(Some(Value::I32(i.loader.registry.field(id).is_static as i32)))
    });
    interp.register_native(key(field_type, "get_FieldType()"), |i, a| {
        let id = FieldId(member_id(i, a)?);
        let info = i.loader.registry.field(id);
        let (sig, declaring) = (info.signature.clone(), info.declaring_type);
        // A member of an enum is of that enum.
        if info.is_literal && i.loader.registry.ty(declaring).kind == TypeKind::Enum {
            return Ok(Some(Value::Obj(i.type_object(declaring))));
        }
        let assembly = i.loader.registry.ty(declaring).assembly;
        if let Some(element) = tuple_element(i, a, id) {
            return Ok(Some(Value::Obj(i.type_object(element))));
        }
        let closed = class_arguments(i, a, declaring);
        let resolved = i.loader.reflect_type_sig_in(assembly, &sig, &closed).unwrap_or_else(|| i.loader.core().object);
        let handle = i.type_object(resolved);
        Ok(Some(Value::Obj(handle)))
    });
    interp.register_native(key(field_type, "get_DeclaringType()"), |i, a| {
        let id = FieldId(member_id(i, a)?);
        let declaring = i.loader.registry.field(id).declaring_type;
        declaring_as_seen(i, a, declaring)
    });
    interp.register_native(key(field_type, "GetValue(object)"), |i, a| {
        let id = field_as_seen(i, a)?;
        let receiver_type = arg(i, a, 1).ok().and_then(|v| v.as_handle()).filter(|h| !h.is_null()).and_then(|h| i.type_of(h));
        let info = i.loader.registry.field(id);
        let sig = info.signature.clone();
        let declaring = info.declaring_type;
        let owner = i.loader.registry.ty(declaring).assembly;
        let (row, literal) = (info.token.row(), info.is_literal);
        let value = if info.is_static {
            let text = i.loader.assembly_opt(owner).filter(|_| literal).and_then(|a| a.field_strings.get(&row));
            match text.map(|bytes| bytes.chunks_exact(2).map(|b| u16::from_le_bytes([b[0], b[1]])).collect()) {
                Some(units) => Value::Obj(i.alloc_clr_string(rustclr_core::ClrString { units })),
                None => i.loader.static_value(id).clone(),
            }
        } else {
            let target = arg(i, a, 1)?
                .as_handle()
                .filter(|h| !h.is_null())
                .ok_or_else(ExecutionError::null_reference)?;
            match boxed_field(i, target, id) {
                Some(r) => i.load_indirect_public(r)?,
                None => {
                    let slot = field_slot(i, target, id)?;
                    field(i, target, slot)
                }
            }
        };
        // `GetValue` returns `object`, so a value-typed field comes back boxed.
        let element = tuple_element(i, a, id);
        let hint = match sig.unwrap_modifiers() {
            _ if element.is_some() => element,
            _ if literal && i.loader.registry.ty(declaring).kind == TypeKind::Enum => Some(declaring),
            rustclr_core::metadata::TypeSig::Var(n) => receiver_type
                .and_then(|t| construction_of(i, t, declaring))
                .and_then(|t| i.loader.registry.ty(t).generic_args.get(*n as usize).copied()),
            _ => i.loader.reflect_type_sig(owner, &sig),
        };
        Ok(Some(crate::collections::box_for_object(i, value, hint)))
    });
    interp.register_native(key(field_type, "SetValue(object,object)"), |i, a| {
        let id = field_as_seen(i, a)?;
        let value = arg(i, a, 2)?;
        let field_sig = i.loader.registry.field(id).signature.clone();
        let declaring = i.loader.registry.field(id).declaring_type;
        let owner = i.loader.registry.ty(declaring).assembly;
        let target = arg(i, a, 1).unwrap_or(Value::Null);
        let value = as_member_argument(i, &field_sig, owner, (&target, declaring), value);
        if i.loader.registry.field(id).is_static {
            i.loader.set_static(id, value);
            return Ok(None);
        }
        let target = arg(i, a, 1)?
            .as_handle()
            .filter(|h| !h.is_null())
            .ok_or_else(ExecutionError::null_reference)?;
        if let Some(r) = boxed_field(i, target, id) {
            i.store_indirect_public(r, value)?;
            return Ok(None);
        }
        let slot = field_slot(i, target, id)?;
        set_field(i, target, slot, value);
        Ok(None)
    });
}

/// What element of a tuple a `FieldInfo` is of. The fields of the runtime's
/// `ValueTuple` hold anything; the construction says what.
fn tuple_element(i: &mut Interpreter, a: &[Value], id: FieldId) -> Option<TypeId> {
    let info = i.loader.registry.field(id);
    let (declaring, slot) = (info.declaring_type, info.slot as usize);
    let ty = i.loader.registry.ty(declaring);
    if !ty.name.starts_with("ValueTuple`") || ty.namespace != "System" {
        return None;
    }
    if let Some(element) = class_arguments(i, a, declaring).get(slot) {
        return Some(*element);
    }
    let n = slot as u32;
    (n < i.loader.registry.ty(declaring).generic_param_count).then(|| i.loader.type_parameter_of(declaring, n))
}

/// The field a `FieldInfo` is of. Each construction has its own static ones:
/// `typeof(Cache<int>).GetField("Count")`.
fn field_as_seen(i: &mut Interpreter, a: &[Value]) -> ExecResult<FieldId> {
    let id = FieldId(member_id(i, a)?);
    let info = i.loader.registry.field(id);
    if !info.is_static {
        return Ok(id);
    }
    let (declaring, name) = (info.declaring_type, info.name.clone());
    let reached = arg(i, a, 0)?.as_handle().map(|h| TypeId(field(i, h, 1).as_i32().unwrap_or(-1) as u32));
    let owner = reached.filter(|t| t.is_valid() && t.index() < i.loader.registry.type_count()).and_then(|t| construction_of(i, t, declaring)).unwrap_or(declaring);
    i.ensure_cctor(owner)?;
    let registry = &i.loader.registry;
    Ok(registry.ty(owner).static_fields.iter().copied().find(|f| registry.field(*f).name == name).unwrap_or(id))
}

/// The slot a field occupies on a concrete instance.
fn field_slot(interp: &mut Interpreter, target: Handle, field: FieldId) -> ExecResult<usize> {
    let type_id = interp.type_of(target).ok_or_else(ExecutionError::null_reference)?;
    interp
        .instance_fields(type_id)
        .iter()
        .position(|f| *f == field)
        .ok_or_else(|| {
            ExecutionError::exception(
                ClrExceptionKind::Argument,
                "the field does not belong to this instance",
            )
        })
}

/// `MethodInfo.Invoke(target, args)`.
/// The type of a method's parameter, or of its result: `Where<int>` takes an
/// `IEnumerable<int>`.
pub(crate) fn method_type(i: &mut Interpreter, method: MethodId, position: Option<usize>, closed: &[TypeId]) -> Option<TypeId> {
    let registry = &i.loader.registry;
    let info = registry.method(method);
    let mut arguments = info.generic_args.clone();
    let parameters = info.signature.generic_param_count;
    // An instantiation's parameters are spelled in the caller's tokens; the
    // definition's are in its own.
    let open = if arguments.is_empty() {
        None
    } else {
        let same = |m: &&MethodId| {
            let other = registry.method(**m);
            other.token == info.token && other.generic_args.is_empty()
        };
        registry.ty(info.declaring_type).methods.iter().find(same).copied()
    };
    let info = registry.method(open.unwrap_or(method));
    let (assembly, sig) = (info.assembly, &info.signature);
    let sig = match position {
        Some(n) => sig.params.get(n)?.clone(),
        None => sig.return_type.clone(),
    };
    if arguments.is_empty() {
        // A definition's own parameters.
        arguments = (0..parameters).map(|n| i.loader.method_parameter_of(method, n)).collect();
    }
    i.loader.reflect_type_sig_with(assembly, &sig, closed, &arguments)
}

/// A type as a member's description names it: the primitives and nested types
/// by their name alone.
fn short_type(i: &Interpreter, id: TypeId) -> String {
    let registry = &i.loader.registry;
    let mut root = id;
    while let Some(element) = registry.ty(root).element_type {
        root = element;
    }
    if registry.ty(root).primitive.is_none() && !outer_name(i, root).contains('+') {
        return type_text(i, id);
    }
    let name = &registry.ty(id).name;
    name.rsplit(['+', '/']).next().unwrap_or(name).to_string()
}

/// `Int32 Kali(Int32, System.String ByRef)`.
fn method_text(i: &mut Interpreter, a: &[Value], id: MethodId) -> String {
    let info = i.loader.registry.method(id);
    let (declaring, name, count) = (info.declaring_type, info.name.clone(), info.signature.params.len());
    let (mut generics, parameters) = (info.generic_args.clone(), info.signature.generic_param_count);
    if generics.is_empty() {
        generics = (0..parameters).map(|n| i.loader.method_parameter_of(id, n)).collect();
    }
    let closed = class_arguments(i, a, declaring);
    let object = i.loader.core().object;
    let returns = if name.starts_with('.') { i.loader.core().void } else { method_type(i, id, None, &closed).unwrap_or(object) };
    let mut parameters = Vec::with_capacity(count);
    for n in 0..count {
        let t = method_type(i, id, Some(n), &closed).unwrap_or(object);
        let text = short_type(i, t);
        parameters.push(match text.strip_suffix('&') {
            Some(of) => format!("{of} ByRef"),
            None => text,
        });
    }
    // These without their namespace, unlike the parameters.
    let generics: Vec<String> = generics.iter().map(|t| i.loader.registry.ty(*t).name.rsplit('+').next().unwrap_or_default().to_string()).collect();
    let generics = if generics.is_empty() { String::new() } else { format!("[{}]", generics.join(",")) };
    format!("{} {name}{generics}({})", short_type(i, returns), parameters.join(", "))
}

/// `Int32 Length`, and `Char Chars [Int32]` for an indexer.
fn property_text(i: &mut Interpreter, a: &[Value], id: PropertyId) -> String {
    let info = i.loader.registry.property(id);
    let (name, getter, setter, declaring) = (info.name.clone(), info.getter, info.setter, info.declaring_type);
    let closed = class_arguments(i, a, declaring);
    let object = i.loader.core().object;
    // A setter's last parameter is the value.
    let (method, indexes) = match (getter, setter) {
        (Some(m), _) => (m, i.loader.registry.method(m).signature.params.len()),
        (None, Some(m)) => (m, i.loader.registry.method(m).signature.params.len().saturating_sub(1)),
        (None, None) => return name,
    };
    let value = if getter.is_some() { None } else { Some(indexes) };
    let of = method_type(i, method, value, &closed).unwrap_or(object);
    let mut text = format!("{} {name}", short_type(i, of));
    if indexes > 0 {
        let parameters: Vec<String> = (0..indexes)
            .map(|n| {
                let t = method_type(i, method, Some(n), &closed).unwrap_or(object);
                short_type(i, t)
            })
            .collect();
        text.push_str(&format!(" [{}]", parameters.join(", ")));
    }
    text
}

/// The arguments of a reflective call as the method takes them. What goes to a
/// `ref` or `out` parameter is an array of one, given back with its position.
fn call_arguments(interp: &mut Interpreter, method: MethodId, target: &Value, mut supplied: Vec<Value>, on: &[TypeId]) -> ExecResult<(Vec<Value>, Vec<(usize, Handle, TypeId)>)> {
    use rustclr_core::metadata::TypeSig;
    let info = interp.loader.registry.method(method);
    let (params, owner, declaring) = (info.signature.params.clone(), info.assembly, info.declaring_type);
    if supplied.len() != params.len() {
        return Err(ExecutionError::exception(ClrExceptionKind::Managed("System.Reflection.TargetParameterCountException".into()), "Parameter count mismatch."));
    }
    if info.signature.generic_param_count > 0 && info.generic_args.is_empty() {
        return Err(ExecutionError::exception(ClrExceptionKind::InvalidOperation, "Late bound operations cannot be performed on types or methods for which ContainsGenericParameters is true."));
    }
    let closed = if on.is_empty() { class_arguments_of(interp, target, declaring) } else { on.to_vec() };
    for (n, value) in supplied.iter_mut().enumerate() {
        // `Type.Missing` asks for the default.
        let missing = value.as_handle().filter(|h| !h.is_null()).and_then(|h| interp.type_of(h));
        if missing.is_some_and(|t| interp.loader.registry.ty(t).is_named("System.Reflection", "Missing")) {
            let handle = new_member(interp, "ParameterInfo", pack_parameter(method, n), declaring);
            let default = interp.native("System.Reflection.ParameterInfo::get_DefaultValue()").map_or(Ok(None), |f| f(interp, &[handle.clone()]))?;
            let has = interp.native("System.Reflection.ParameterInfo::get_HasDefaultValue()").map_or(Ok(None), |f| f(interp, &[handle]))?;
            match (has, default) {
                (Some(Value::I32(1)), Some(v)) => *value = v,
                _ => return Err(ExecutionError::exception(ClrExceptionKind::Argument, "Missing parameter does not have a default value. (Parameter 'parameters')")),
            }
        }
        check_argument(interp, method, n, &closed, value)?;
    }
    let mut cells = Vec::new();
    let mut out = Vec::with_capacity(params.len());
    for (n, (value, sig)) in supplied.into_iter().zip(&params).enumerate() {
        let TypeSig::ByRef(inner) = sig.unwrap_modifiers() else {
            out.push(as_member_argument(interp, sig, owner, (target, declaring), value));
            continue;
        };
        let object = interp.loader.core().object;
        let of = interp.loader.assembly_opt(owner).and_then(|a| interp.loader.resolve_type_sig(a, inner)).unwrap_or(object);
        let value = if value.is_null() && interp.loader.registry.ty(of).kind.is_value_like() {
            interp.zero_of(of)
        } else {
            as_argument(interp, inner, owner, value)
        };
        let cell = interp.alloc_array(of, 1);
        let slot = rustclr_core::ByRef::ArrayElement { array: cell, index: 0 };
        interp.store_through(slot.clone(), value)?;
        out.push(Value::Ref(slot));
        let hint = interp.loader.reflect_type_sig(owner, inner).unwrap_or(of);
        cells.push((n, cell, hint));
    }
    Ok((out, cells))
}

/// The type arguments of `declaring` as the object `target` has them.
fn class_arguments_of(interp: &mut Interpreter, target: &Value, declaring: TypeId) -> Vec<TypeId> {
    target
        .as_handle()
        .filter(|h| !h.is_null())
        .and_then(|h| interp.type_of(h))
        .and_then(|t| construction_of(interp, t, declaring))
        .map(|t| interp.loader.registry.ty(t).generic_args.clone())
        .unwrap_or_default()
}

/// Refuses an argument that a parameter certainly cannot hold: compiled code
/// takes its arguments to be what the method says.
fn check_argument(interp: &mut Interpreter, method: MethodId, n: usize, closed: &[TypeId], value: &Value) -> ExecResult<()> {
    let Some(got) = value.as_handle().filter(|h| !h.is_null()).and_then(|h| interp.type_of(h)) else { return Ok(()) };
    let Some(mut want) = method_type(interp, method, Some(n), closed) else { return Ok(()) };
    let registry = &interp.loader.registry;
    if registry.ty(want).kind == TypeKind::Pointer {
        let Some(element) = registry.ty(want).element_type else { return Ok(()) };
        want = element;
    }
    if registry.ty(want).is_named("System", "Nullable`1") {
        let Some(&inner) = registry.ty(want).generic_args.first() else { return Ok(()) };
        want = inner;
    }
    if want == got || fits(interp, want, got) {
        return Ok(());
    }
    let (got, want) = (type_text(interp, got), type_text(interp, want));
    Err(ExecutionError::exception(ClrExceptionKind::Argument, format!("Object of type '{got}' cannot be converted to type '{want}'.")))
}

/// False only when an object of type `got` is certainly none of `want`.
fn fits(interp: &mut Interpreter, want: TypeId, got: TypeId) -> bool {
    let registry = &interp.loader.registry;
    let (w, g) = (registry.ty(want), registry.ty(got));
    let number = |t: TypeId| registry.ty(t).primitive.or_else(|| crate::runtime::enum_underlying(interp, t));
    if let Some(to) = number(want) {
        return number(got).is_some_and(|from| widens(from, to));
    }
    let same = |a: TypeId, b: TypeId| registry.ty(a).generic_definition.unwrap_or(a) == registry.ty(b).generic_definition.unwrap_or(b);
    if w.kind.is_value_like() {
        return same(want, got) || (w.name == g.name && w.namespace == g.namespace);
    }
    // The natively implemented types do not all say what they implement.
    let own = |t: TypeId| !interp.loader.is_framework_type(registry.ty(t).generic_definition.unwrap_or(t)) && registry.ty(t).element_type.is_none();
    let certain = w.kind == TypeKind::Class && (own(want) || want == interp.loader.core().string);
    !certain || registry.base_chain(got).any(|b| same(b, want)) || assignable(interp, want, got)
}

/// Whether a value of one primitive type is one of the other as it stands
/// (ECMA-335 III.1.6 without the narrowing).
fn widens(from: rustclr_core::Primitive, to: rustclr_core::Primitive) -> bool {
    use rustclr_core::Primitive as P;
    if from == to {
        return true;
    }
    let of = |list: &[P]| list.contains(&to);
    match from {
        P::Byte => of(&[P::Char, P::UInt16, P::Int16, P::UInt32, P::Int32, P::UInt64, P::Int64, P::Single, P::Double]),
        P::SByte => of(&[P::Int16, P::Int32, P::Int64, P::Single, P::Double]),
        P::Char | P::UInt16 => of(&[P::Char, P::UInt16, P::UInt32, P::Int32, P::UInt64, P::Int64, P::Single, P::Double]),
        P::Int16 => of(&[P::Int32, P::Int64, P::Single, P::Double]),
        P::UInt32 => of(&[P::UInt64, P::Int64, P::Single, P::Double]),
        P::Int32 => of(&[P::Int64, P::Single, P::Double]),
        P::UInt64 | P::Int64 => of(&[P::Single, P::Double]),
        P::Single => of(&[P::Double]),
        _ => false,
    }
}

/// Puts what a call left in its `ref` and `out` arguments where the caller
/// looks for it: in the array they came in.
fn return_arguments(interp: &mut Interpreter, supplied: Option<Handle>, count: usize, cells: Vec<(usize, Handle, TypeId)>) -> ExecResult<()> {
    let Some(array) = supplied else { return Ok(()) };
    // A delegate's bound first argument is none of the caller's.
    let bound = count.saturating_sub(interp.heap.with::<ClrArray, _>(array, |a| a.len()).unwrap_or(0));
    for (n, cell, hint) in cells {
        let Some(n) = n.checked_sub(bound) else { continue };
        let value = interp.load_indirect_public(rustclr_core::ByRef::ArrayElement { array: cell, index: 0 })?;
        let boxed = crate::collections::box_for_object(interp, value, Some(hint));
        interp.store_through(rustclr_core::ByRef::ArrayElement { array, index: n as u32 }, boxed)?;
    }
    Ok(())
}

/// `BindingFlags.DoNotWrapExceptions`.
const DO_NOT_WRAP_EXCEPTIONS: i32 = 0x0200_0000;

/// What a method threw, as reflection hands it on: inside a
/// `TargetInvocationException`.
pub(crate) fn wrapped(interp: &mut Interpreter, mut error: ExecutionError) -> ExecutionError {
    if !matches!(&error, ExecutionError::Exception { kind, .. } if *kind != ClrExceptionKind::StackOverflow) {
        return error;
    }
    let inner = interp.materialise_exception(&mut error);
    let outer = interp.with_roots(&[Value::Obj(inner)], |i| {
        crate::tasks::new_exception(i, "System.Reflection.TargetInvocationException", "Exception has been thrown by the target of an invocation.", inner)
    });
    interp.exception_from_handle(outer)
}

fn invoke_method(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let id = MethodId(runnable_id(interp, args)?);
    let target = arg(interp, args, 1)?;
    // The argument array is the last parameter in both overloads.
    let given = args.last().and_then(|v| v.as_handle()).filter(|h| !h.is_null());
    let supplied = given.map(|h| array_values(interp, h)).unwrap_or_default();
    let on = static_construction(interp, args, id);
    run_method_on(interp, id, target, supplied, given, true, on)
}

/// Calls a method the way reflection does: the override of what it runs on,
/// values out of their boxes and the result into one. `ref` arguments are
/// written back to the end of `given`.
pub(crate) fn run_method(
    interp: &mut Interpreter,
    id: MethodId,
    target: Value,
    supplied: Vec<Value>,
    given: Option<Handle>,
    wrap: bool,
) -> ExecResult<Option<Value>> {
    run_method_on(interp, id, target, supplied, given, wrap, None)
}

/// The construction a static method was reached through: `Page<int>.Make`,
/// which no receiver says.
pub(crate) fn static_construction(interp: &mut Interpreter, args: &[Value], method: MethodId) -> Option<TypeId> {
    let info = interp.loader.registry.method(method);
    let (is_static, declaring) = (info.is_static(), info.declaring_type);
    if !is_static || interp.loader.registry.ty(declaring).generic_param_count == 0 {
        return None;
    }
    let handle = arg(interp, args, 0).ok()?.as_handle().filter(|h| !h.is_null())?;
    let reached = TypeId(field(interp, handle, 1).as_i32()? as u32);
    let known = reached.is_valid() && reached.index() < interp.loader.registry.type_count();
    if !known {
        return None;
    }
    construction_of(interp, reached, declaring).filter(|c| !interp.loader.registry.ty(*c).generic_args.is_empty())
}

pub(crate) fn run_method_on(
    interp: &mut Interpreter,
    mut id: MethodId,
    target: Value,
    supplied: Vec<Value>,
    given: Option<Handle>,
    wrap: bool,
    on: Option<TypeId>,
) -> ExecResult<Option<Value>> {
    let info = interp.loader.registry.method(id);
    let (is_static, declaring) = (info.is_static(), info.declaring_type);
    // A box of `T?` is a box of `T`, whose members these are not.
    if !target.is_null() && interp.loader.registry.ty(declaring).is_named("System", "Nullable`1") {
        match info.name.as_str() {
            "get_HasValue" => {
                let boolean = interp.loader.primitive_type(rustclr_core::Primitive::Boolean);
                return Ok(Some(Value::Obj(interp.box_value(boolean, Value::I32(1)))));
            }
            "get_Value" | "GetValueOrDefault" => return Ok(Some(target)),
            _ => {}
        }
    }
    let count = supplied.len();
    let mut closed = on.map(|t| interp.loader.registry.ty(t).generic_args.clone()).unwrap_or_default();
    let (rest, cells) = call_arguments(interp, id, &target, supplied, &closed)?;
    let mut call_args = Vec::with_capacity(rest.len() + 1);
    id = crate::members::as_defined(interp, id);
    if !is_static {
        let Some(h) = target.as_handle().filter(|h| !h.is_null()) else {
            return Err(ExecutionError::exception(ClrExceptionKind::Managed("System.Reflection.TargetException".into()), "Non-static method requires a target."));
        };
        id = interp.resolve_virtual_target(h, id)?;
        // `!n` -- an anonymous type's every property -- is the receiver's
        // n-th type argument.
        let declaring = interp.loader.registry.method(id).declaring_type;
        if let Some(seen) = interp.type_of(h).and_then(|t| construction_of(interp, t, declaring)) {
            closed = interp.loader.registry.ty(seen).generic_args.clone();
        }
        // `Enum.ToString`, which only the box knows the enum of.
        let declared = interp.loader.registry.ty(interp.loader.registry.method(id).declaring_type);
        let boxed = declared.is_named("System", "Enum") || declared.is_named("System", "Object") || declared.is_named("System", "ValueType");
        call_args.push(if boxed { target } else { receiver_of(interp, target) });
    }
    call_args.extend(rest);
    let roots: Vec<Value> = cells.iter().map(|c| Value::Obj(c.1)).collect();
    let value = match interp.with_roots(&roots, |i| i.invoke_in_construction(id, call_args, on)) {
        Ok(value) => value,
        Err(e) if wrap => return Err(wrapped(interp, e)),
        Err(e) => return Err(e),
    };
    return_arguments(interp, given, count, cells)?;
    let Some(value) = value else { return Ok(Some(Value::Null)) };
    let hint = method_type(interp, id, None, &closed);
    Ok(Some(crate::collections::box_for_object(interp, value, hint)))
}

/// Whether a method's parameters take these arguments as they are.
pub(crate) fn accepts(interp: &mut Interpreter, method: MethodId, on: TypeId, args: &[Value]) -> bool {
    let closed = interp.loader.registry.ty(on).generic_args.clone();
    args.iter().enumerate().all(|(n, v)| {
        let Some(want) = method_type(interp, method, Some(n), &closed) else { return true };
        match v.as_handle() {
            Some(h) if !h.is_null() => interp.type_of(h).is_none_or(|t| assignable(interp, want, t)),
            _ => !interp.loader.registry.ty(want).kind.is_value_like(),
        }
    })
}

fn invoke_constructor(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let id = MethodId(member_id(interp, args)?);
    let given = args.last().and_then(|v| v.as_handle()).filter(|h| !h.is_null());
    let supplied = given.map(|h| array_values(interp, h)).unwrap_or_default();
    let reached = reached_type(interp, args)?;
    run_constructor(interp, id, reached, given, supplied, true)
}

/// The construction a method handle was reached through, if it was one.
pub(crate) fn seen_on(interp: &Interpreter, member: Handle, method: MethodId) -> Option<TypeId> {
    let registry = &interp.loader.registry;
    let declaring = registry.method(method).declaring_type;
    let reached = TypeId(field(interp, member, 1).as_i32().unwrap_or(-1) as u32);
    let known = reached.is_valid() && reached.index() < registry.type_count();
    let seen = known.then(|| construction_of(interp, reached, declaring)).flatten().unwrap_or(declaring);
    (!registry.ty(seen).generic_args.is_empty()).then_some(seen)
}

/// The type a member was asked of, which may be a construction of the one that
/// declares it.
fn reached_type(interp: &mut Interpreter, args: &[Value]) -> ExecResult<TypeId> {
    let member = arg_handle(interp, args, 0)?;
    Ok(TypeId(field(interp, member, 1).as_i32().unwrap_or(-1) as u32))
}

/// `ConstructorInfo.Invoke(args)`: allocate, then run the constructor, as
/// `newobj` would. Dependency injection builds services this way.
pub(crate) fn run_constructor(interp: &mut Interpreter, id: MethodId, reached: TypeId, given: Option<Handle>, supplied: Vec<Value>, wrap: bool) -> ExecResult<Option<Value>> {
    let declaring = interp.loader.registry.method(id).declaring_type;
    // `Page<Order>`, whose constructor may ask what `T` is; the framework's
    // own generic types are one class for every `T`.
    let definition = interp.loader.registry.ty(declaring).generic_definition.unwrap_or(declaring);
    let made = if interp.loader.is_framework_type(definition) {
        definition
    } else if reached.is_valid() {
        construction_of(interp, reached, declaring).unwrap_or(declaring)
    } else {
        declaring
    };
    interp.ensure_cctor(made)?;
    let (instance, receiver) = if interp.loader.registry.ty(made).kind.is_value_like() {
        let zero = interp.zero_of(made);
        let object = interp.box_value(made, zero);
        (object, Value::Ref(rustclr_core::ByRef::Boxed { object }))
    } else {
        let object = interp.alloc_object(made);
        (object, Value::Obj(object))
    };
    if interp.loader.registry.framework_generic(made) && interp.loader.registry.ty(reached).generic_definition == Some(made) {
        interp.show_as(instance, reached);
    }
    let count = supplied.len();
    let (rest, cells) = interp.with_roots(&[Value::Obj(instance)], |i| call_arguments(i, id, &Value::Obj(instance), supplied, &[]))?;
    let mut call_args = vec![receiver];
    call_args.extend(rest);
    let mut roots: Vec<Value> = cells.iter().map(|c| Value::Obj(c.1)).collect();
    roots.push(Value::Obj(instance));
    let result = match interp.with_roots(&roots, |i| i.invoke(id, call_args)) {
        Ok(result) => result,
        Err(e) if wrap => return Err(wrapped(interp, e)),
        Err(e) => return Err(e),
    };
    return_arguments(interp, given, count, cells)?;
    // `new string('a', 3)` is made by its constructor.
    Ok(Some(match result {
        Some(Value::Obj(h)) if !h.is_null() => Value::Obj(h),
        _ => Value::Obj(instance),
    }))
}

/// What a method found by reflection runs on: a boxed struct is called through
/// a pointer into its box, so a setter's write lands there.
fn receiver_of(interp: &Interpreter, target: Value) -> Value {
    match target {
        Value::Obj(h) if interp.heap.with::<rustclr_core::ClrBox, _>(h, |_| ()).is_some() => {
            Value::Ref(rustclr_core::ByRef::Boxed { object: h })
        }
        other => other,
    }
}

/// A field of a boxed struct.
fn boxed_field(interp: &Interpreter, target: Handle, field: FieldId) -> Option<rustclr_core::ByRef> {
    interp.heap.with::<rustclr_core::ClrBox, _>(target, |_| ())?;
    let slot = interp.loader.registry.field(field).slot;
    Some(rustclr_core::ByRef::StructField { base: Box::new(rustclr_core::ByRef::Boxed { object: target }), slot })
}

/// Reflection passes `object`, so an `int` arrives boxed. A parameter or field
/// of a value type holds the value itself — passing the box through would hand
/// it a reference and quietly compute nonsense — while one declared as
/// `object`, a class or an interface keeps the box, which knows its type.
pub(crate) fn as_argument(interp: &Interpreter, sig: &rustclr_core::metadata::TypeSig, owner: AssemblyId, value: Value) -> Value {
    use rustclr_core::metadata::TypeSig as T;
    match sig.unwrap_modifiers() {
        T::Object | T::Class(_) | T::GenericInst { is_value_type: false, .. } => value,
        _ => {
            let value = unbox(interp, value);
            wrap_nullable(interp, sig, owner, value)
        }
    }
}

/// [`as_argument`] for a member whose type may be the class's own `T`, which
/// only the object it is set on knows: the `T?` of an `Input<decimal?>` holds
/// the two-field struct, and an `object` keeps its box.
fn as_member_argument(
    interp: &mut Interpreter,
    sig: &rustclr_core::metadata::TypeSig,
    owner: AssemblyId,
    (target, declaring): (&Value, TypeId),
    value: Value,
) -> Value {
    if let rustclr_core::metadata::TypeSig::Var(n) = sig.unwrap_modifiers() {
        let argument = target
            .as_handle()
            .filter(|h| !h.is_null())
            .and_then(|h| interp.type_of(h))
            .and_then(|t| construction_of(interp, t, declaring))
            .and_then(|t| interp.loader.registry.ty(t).generic_args.get(*n as usize).copied());
        if let Some(argument) = argument {
            let ty = interp.loader.registry.ty(argument);
            if ty.is_named("System", "Nullable`1") {
                let nullable = ty.generic_definition.unwrap_or(argument);
                return nullable_of(nullable, unbox(interp, value));
            }
            return if ty.kind.is_value_like() { unbox(interp, value) } else { value };
        }
    }
    as_argument(interp, sig, owner, value)
}

/// [`as_argument`] for every argument of a method.
pub(crate) fn as_arguments(interp: &Interpreter, method: MethodId, supplied: Vec<Value>) -> Vec<Value> {
    let info = interp.loader.registry.method(method);
    let (params, owner) = (info.signature.params.clone(), info.assembly);
    supplied
        .into_iter()
        .enumerate()
        .map(|(n, v)| match params.get(n) {
            Some(sig) => as_argument(interp, sig, owner, v),
            None => unbox(interp, v),
        })
        .collect()
}

/// A value written into a `Nullable<T>` slot through reflection arrives as
/// the bare `T` (or null, from a boxed `T?` without a value). The slot holds
/// the two-field struct, so wrap it; without this `HasValue` reads false for a
/// value that was set.
fn wrap_nullable(interp: &Interpreter, sig: &rustclr_core::metadata::TypeSig, owner: AssemblyId, value: Value) -> Value {
    use rustclr_core::metadata::TypeSig;
    let TypeSig::GenericInst { is_value_type: true, .. } = sig.unwrap_modifiers() else { return value };
    let Some(nullable) = interp.loader.registry.find_type_by_name("System.Nullable`1") else { return value };
    // Only a Nullable takes this shape; another generic struct is left alone.
    let is_nullable = match sig.unwrap_modifiers() {
        TypeSig::GenericInst { definition, .. } => interp
            .loader
            .assembly_opt(owner)
            .and_then(|a| interp.loader.resolve_type_token(a, *definition))
            == Some(nullable),
        _ => false,
    };
    if is_nullable { nullable_of(nullable, value) } else { value }
}

fn nullable_of(nullable: TypeId, value: Value) -> Value {
    if matches!(&value, Value::Struct(s) if s.type_id == nullable) {
        return value;
    }
    let has_value = !value.is_null();
    Value::Struct(rustclr_core::StructRef::new(rustclr_core::StructValue {
        type_id: nullable,
        fields: vec![Value::I32(has_value as i32), if has_value { value } else { Value::I32(0) }],
    }))
}

/// Unwraps a boxed primitive, leaving anything else alone.
fn unbox(interp: &Interpreter, value: Value) -> Value {
    match &value {
        Value::Obj(h) => interp
            .heap
            .with::<rustclr_core::ClrBox, _>(*h, |b| b.value.clone())
            .unwrap_or(value),
        _ => value,
    }
}

// -- Activator ----------------------------------------------------------------

fn register_activator(interp: &mut Interpreter) {
    const ACTIVATOR: &str = "System.Activator";

    // `Activator.CreateInstance(type)` and the generic `CreateInstance<T>()`,
    // which after erasure arrives with no argument at all — so the type comes
    // from the binding key the loader chose for the instantiation.
    interp.register_native(key(ACTIVATOR, "CreateInstance/1"), |i, a| {
        // Declared `object`, so a value type comes back boxed as itself.
        let id = described(i, a, 0)?;
        let made = construct(i, id).map_err(|e| wrapped(i, e))?;
        Ok(Some(crate::collections::box_for_object(i, made, Some(id))))
    });
    // `new T()` inside generic code: the instantiation this call went
    // through carries `T` — resolved from the caller's frame when the caller
    // was itself generic.
    interp.register_native(key(ACTIVATOR, "CreateInstance()"), |i, _a| {
        // An `object` too: `new T()` for a `T` that is one.
        let t = i.method_arguments().first().copied().filter(|t| t.is_valid());
        match t {
            Some(t) => Ok(Some(construct(i, t)?)),
            None => Err(ExecutionError::MissingImplementation(
                "Activator.CreateInstance<T>() could not tell what T is here. Pass the type \
                 explicitly — CreateInstance(typeof(T)) — or see docs/limitations.md."
                    .into(),
            )),
        }
    });
}

/// Allocates an instance and runs its parameterless constructor.
pub(crate) fn construct(interp: &mut Interpreter, type_id: TypeId) -> ExecResult<Value> {
    // A framework construction (`List<Item>` from `PropertyType` or
    // `MakeGenericType`) exists for reflection only; instances of framework
    // generics are always the erased definition, which their natives expect,
    // and remember what they were made as.
    let asked = type_id;
    let type_id = match interp.loader.registry.ty(type_id).generic_definition {
        Some(definition) if interp.loader.is_framework_type(definition) => definition,
        _ => type_id,
    };
    let ty = interp.loader.registry.ty(type_id);
    if ty.is_abstract || ty.kind == TypeKind::Interface {
        let why = if ty.kind == TypeKind::Interface { "Cannot create an instance of an interface." } else { "Cannot create an abstract class." };
        let name = ty.full_name();
        return Err(ExecutionError::exception(
            ClrExceptionKind::MissingMethod,
            format!("Cannot dynamically create an instance of type '{name}'. Reason: {why}"),
        ));
    }
    if ty.kind.is_value_like() {
        return Ok(interp.zero_of(type_id));
    }

    interp.ensure_cctor(type_id)?;
    let handle = interp.alloc_object(type_id);
    if asked != type_id {
        interp.show_as(handle, asked);
    }
    let ctor = declared_methods(interp, type_id, true).into_iter().find(|m| {
        let info = interp.loader.registry.method(*m);
        info.signature.params.is_empty() && !info.is_static()
    });
    if let Some(ctor) = ctor {
        interp.invoke(ctor, vec![Value::Obj(handle)])?;
    } else {
        // A framework type has no managed constructor to find: its storage is
        // set up by the native one (`Dictionary<,>` allocates its buckets),
        // which `newobj` would have called.
        let name = interp.loader.registry.ty(type_id).full_name();
        if let Some(native) = interp.native(&format!("{name}::.ctor()")).or_else(|| interp.native(&format!("{name}::.ctor/0"))) {
            native(interp, &[Value::Obj(handle)])?;
        }
    }
    Ok(Value::Obj(handle))
}

/// `RuntimeHelpers.GetUninitializedObject`: an object no constructor has seen,
/// a value type's zeros in a box, of an `int?` those of the `int`.
pub(crate) fn uninitialized(interp: &mut Interpreter, asked: TypeId) -> ExecResult<Value> {
    let ty = interp.loader.registry.ty(asked);
    let refused = |kind: &str, why: &str| Err(ExecutionError::exception(ClrExceptionKind::Managed(kind.into()), why));
    const NO_MEMBER: &str = "System.MemberAccessException";
    match ty.kind {
        _ if ty.is_named("System", "String") => return refused("System.ArgumentException", "Uninitialized Strings cannot be created."),
        _ if ty.element_type.is_some() || ty.is_named("System", "Void") => return refused("System.ArgumentException", "Type is not supported."),
        TypeKind::Interface => return refused(NO_MEMBER, "Cannot create an instance of an interface."),
        _ if ty.is_abstract => return refused(NO_MEMBER, "Cannot create an abstract class."),
        _ if is_open(interp, asked) => {
            return refused(NO_MEMBER, "Cannot create a type for which Type.ContainsGenericParameters is true.");
        }
        _ => {}
    }
    if ty.kind.is_value_like() {
        let of = if ty.full_name() == "System.Nullable`1" { ty.generic_args.first().copied().unwrap_or(asked) } else { asked };
        let zero = interp.zero_of(of);
        return Ok(crate::collections::box_for_object(interp, zero, Some(of)));
    }
    let made = match ty.generic_definition {
        Some(definition) if interp.loader.is_framework_type(definition) => definition,
        _ => asked,
    };
    interp.ensure_cctor(made)?;
    let object = interp.alloc_object(made);
    if made != asked {
        interp.show_as(object, asked);
    }
    Ok(Value::Obj(object))
}

// -- custom attributes --------------------------------------------------------
//
// An attribute is stored as its constructor plus a blob of encoded arguments
// (ECMA-335 II.23.3). Reading one means decoding the blob against the
// constructor's signature and then *running* that constructor — which is why
// nothing is decoded during loading.

/// A cursor over an attribute's argument blob.
pub(crate) struct Blob<'a> {
    bytes: &'a [u8],
    at: usize,
    /// The assembly it is written in, whose types it names without one.
    pub(crate) home: Option<AssemblyId>,
}

impl<'a> Blob<'a> {
    pub(crate) fn new(bytes: &'a [u8]) -> Self {
        Self { bytes, at: 0, home: None }
    }

    pub(crate) fn take(&mut self, n: usize) -> Option<&'a [u8]> {
        let slice = self.bytes.get(self.at..self.at + n)?;
        self.at += n;
        Some(slice)
    }

    pub(crate) fn u8(&mut self) -> Option<u8> {
        Some(self.take(1)?[0])
    }

    pub(crate) fn u16(&mut self) -> Option<u16> {
        let b = self.take(2)?;
        Some(u16::from_le_bytes([b[0], b[1]]))
    }

    /// A length-prefixed UTF-8 string; `0xFF` means null.
    pub(crate) fn string(&mut self) -> Option<Option<String>> {
        if *self.bytes.get(self.at)? == 0xFF {
            self.at += 1;
            return Some(None);
        }
        let length = self.compressed()? as usize;
        let bytes = self.take(length)?;
        Some(Some(String::from_utf8_lossy(bytes).into_owned()))
    }

    /// ECMA-335 II.23.2 compressed unsigned integer.
    pub(crate) fn compressed(&mut self) -> Option<u32> {
        let first = self.u8()?;
        if first & 0x80 == 0 {
            return Some(first as u32);
        }
        if first & 0x40 == 0 {
            let second = self.u8()?;
            return Some((((first & 0x3F) as u32) << 8) | second as u32);
        }
        let rest = self.take(3)?;
        Some(
            (((first & 0x1F) as u32) << 24)
                | ((rest[0] as u32) << 16)
                | ((rest[1] as u32) << 8)
                | rest[2] as u32,
        )
    }
}

/// What an attribute argument is, which decides how many bytes it takes.
/// The constructor's signature says it for a positional argument; the blob
/// itself does for a named or a boxed one.
pub(crate) enum ArgumentKind {
    Primitive(Primitive),
    String,
    Type,
    /// Declared `object`: the blob carries the kind, then the value.
    Object,
    Enum(TypeId, Primitive),
    Array(Box<ArgumentKind>),
}

impl ArgumentKind {
    pub(crate) fn of(interp: &Interpreter, assembly: AssemblyId, signature: &rustclr_core::metadata::TypeSig) -> Option<Self> {
        use rustclr_core::metadata::TypeSig as T;
        let sig = signature.unwrap_modifiers();
        Some(match sig {
            T::String => Self::String,
            T::Object => Self::Object,
            // The only class an attribute argument can be.
            T::Class(_) => Self::Type,
            T::SzArray(element) => Self::Array(Box::new(Self::of(interp, assembly, element)?)),
            T::ValueType(_) => {
                let ty = interp.loader.resolve_type_sig(interp.loader.assembly(assembly), sig)?;
                Self::Enum(ty, crate::runtime::enum_underlying(interp, ty).unwrap_or(Primitive::Int32))
            }
            _ => Self::Primitive(primitive_of(sig)?),
        })
    }

    /// The kind an element-type byte (and what follows it) denotes.
    pub(crate) fn read(interp: &Interpreter, blob: &mut Blob<'_>) -> Option<Self> {
        let element = blob.u8()?;
        Some(match element {
            0x0E => Self::String,
            0x1D => Self::Array(Box::new(Self::read(interp, blob)?)),
            0x50 => Self::Type,
            0x51 => Self::Object,
            0x55 => {
                let ty = type_named(interp, &blob.string()??)?;
                Self::Enum(ty, crate::runtime::enum_underlying(interp, ty).unwrap_or(Primitive::Int32))
            }
            _ => Self::Primitive(primitive_of(&element_signature(element)?)?),
        })
    }

    /// The type a value of this kind boxes to, and an array of it holds.
    pub(crate) fn type_id(&self, interp: &Interpreter) -> TypeId {
        match self {
            Self::Primitive(p) => interp.loader.primitive_type(*p),
            Self::Enum(ty, _) => *ty,
            Self::String => interp.loader.core().string,
            Self::Type => interp
                .loader
                .registry
                .find_type_by_name("System.Type")
                .unwrap_or(interp.loader.core().object),
            Self::Object | Self::Array(_) => interp.loader.core().object,
        }
    }
}

fn primitive_of(sig: &rustclr_core::metadata::TypeSig) -> Option<Primitive> {
    use rustclr_core::metadata::TypeSig as T;
    Some(match sig {
        T::Boolean => Primitive::Boolean,
        T::Char => Primitive::Char,
        T::I1 => Primitive::SByte,
        T::U1 => Primitive::Byte,
        T::I2 => Primitive::Int16,
        T::U2 => Primitive::UInt16,
        T::I4 => Primitive::Int32,
        T::U4 => Primitive::UInt32,
        T::I8 => Primitive::Int64,
        T::U8 => Primitive::UInt64,
        T::R4 => Primitive::Single,
        T::R8 => Primitive::Double,
        _ => return None,
    })
}

/// An enum by the name a blob gives it: `Ns.Outer+Inner, Assembly, Version=...`.
fn type_named(interp: &Interpreter, name: &str) -> Option<TypeId> {
    let name = name.split(['[', ',']).next()?.trim();
    interp.loader.registry.find_type_by_name(name)
}

/// Reads one argument.
///
/// Returns `None` for a shape this runtime does not decode, and for a type it
/// does not have. The caller abandons the whole attribute rather than
/// constructing it with a wrong value in that slot.
pub(crate) fn read_argument(interp: &mut Interpreter, blob: &mut Blob<'_>, kind: &ArgumentKind) -> Option<Value> {
    Some(match kind {
        ArgumentKind::Primitive(p) | ArgumentKind::Enum(_, p) => match p {
            Primitive::Boolean => Value::I32((blob.u8()? != 0) as i32),
            Primitive::SByte => Value::I32(blob.u8()? as i8 as i32),
            Primitive::Byte => Value::I32(blob.u8()? as i32),
            Primitive::Char | Primitive::UInt16 => Value::I32(blob.u16()? as i32),
            Primitive::Int16 => Value::I32(blob.u16()? as i16 as i32),
            Primitive::Int32 | Primitive::UInt32 => Value::I32(i32::from_le_bytes(blob.take(4)?.try_into().ok()?)),
            Primitive::Int64 | Primitive::UInt64 => Value::I64(i64::from_le_bytes(blob.take(8)?.try_into().ok()?)),
            Primitive::Single => Value::F(f32::from_le_bytes(blob.take(4)?.try_into().ok()?) as f64),
            Primitive::Double => Value::F(f64::from_le_bytes(blob.take(8)?.try_into().ok()?)),
            _ => return None,
        },
        ArgumentKind::String => match blob.string()? {
            Some(text) => string_value(interp, &text),
            None => Value::Null,
        },
        ArgumentKind::Type => match blob.string()? {
            Some(name) => {
                let home = blob.home.map(|h| interp.loader.assembly(h).name.clone());
                let ty = type_spelled(interp, &name, home.as_deref())?;
                Value::Obj(interp.type_object(ty))
            }
            None => Value::Null,
        },
        ArgumentKind::Object => {
            let actual = ArgumentKind::read(interp, blob)?;
            let value = read_argument(interp, blob, &actual)?;
            match actual {
                ArgumentKind::Primitive(_) | ArgumentKind::Enum(..) => {
                    let ty = actual.type_id(interp);
                    Value::Obj(interp.box_value(ty, value))
                }
                _ => value,
            }
        }
        ArgumentKind::Array(element) => {
            let count = u32::from_le_bytes(blob.take(4)?.try_into().ok()?);
            if count == u32::MAX {
                return Some(Value::Null);
            }
            let mut values = Vec::new();
            for _ in 0..count {
                values.push(read_argument(interp, blob, element)?);
            }
            let ty = element.type_id(interp);
            let array = interp.alloc_array(ty, values.len());
            interp.heap.with_mut::<ClrArray, _>(array, |a| {
                for (n, v) in values.iter().enumerate() {
                    a.storage.set(n, v);
                }
            });
            Value::Obj(array)
        }
    })
}

/// Builds the attribute instances applied to a token.
fn attribute_instances(
    interp: &mut Interpreter,
    assembly: rustclr_core::AssemblyId,
    token: rustclr_core::metadata::Token,
) -> ExecResult<Vec<Value>> {
    interp.loader.load_attributes_on(assembly, token)?;
    let applied: Vec<rustclr_core::CustomAttribute> =
        interp.loader.attributes_on(assembly, token).to_vec();
    let mut out = Vec::with_capacity(applied.len());

    for attribute in applied {
        let info = interp.loader.registry.method(attribute.constructor);
        let declaring = info.declaring_type;
        let parameters = info.signature.params.clone();
        let is_managed = matches!(info.kind, rustclr_core::MethodKind::Il(_));

        let mut blob = Blob::new(&attribute.value);
        blob.home = Some(assembly);
        // The prolog is always 0x0001; anything else is not an attribute blob.
        if blob.u16() != Some(0x0001) {
            continue;
        }

        let mut arguments = Vec::with_capacity(parameters.len());
        let mut decoded = true;
        // The signature's tokens belong to the assembly that declared the
        // attribute, not the one that applied it.
        let owner = interp.loader.registry.ty(declaring).assembly;
        for parameter in &parameters {
            let kind = ArgumentKind::of(interp, owner, parameter);
            match kind.and_then(|k| read_argument(interp, &mut blob, &k)) {
                Some(v) => arguments.push(v),
                None => {
                    decoded = false;
                    break;
                }
            }
        }
        // An argument shape this runtime cannot read would make the instance
        // wrong. Skipping it reports the same "not found" a caller gets for an
        // attribute that is genuinely absent, which is far better than an
        // instance carrying an invented value.
        if !decoded {
            continue;
        }

        let instance = interp.alloc_object(declaring);
        let mut call_args = Vec::with_capacity(arguments.len() + 1);
        call_args.push(Value::Obj(instance));
        call_args.extend(arguments);
        // A framework attribute has no managed constructor; its arguments are
        // still decoded, there is simply nothing to run.
        //
        // Everything built so far is reachable only from here while the
        // constructor and the setters run.
        out.push(Value::Obj(instance));
        let roots: Vec<Value> = out.iter().chain(call_args.iter()).cloned().collect();
        interp.with_roots(&roots, |interp| {
            if is_managed {
                interp.invoke(attribute.constructor, call_args)?;
            } else {
                // What its properties answer with: see `register_plain_attributes`.
                interp.heap.with_mut::<rustclr_core::ClrObject, _>(instance, |o| {
                    if o.fields.is_empty() {
                        o.fields = call_args.split_off(1).into();
                    }
                });
            }
            apply_named_arguments(interp, &mut blob, instance);
            Ok::<_, ExecutionError>(())
        })?;
    }
    Ok(out)
}

/// Applies the `Name = value` part of an attribute's blob.
fn apply_named_arguments(interp: &mut Interpreter, blob: &mut Blob<'_>, instance: Handle) {
    const FIELD: u8 = 0x53;
    const PROPERTY: u8 = 0x54;

    let Some(count) = blob.u16() else { return };
    let Some(type_id) = interp.type_of(instance) else { return };

    for _ in 0..count {
        let Some(kind) = blob.u8() else { return };
        // An unreadable element type means the rest of the blob cannot be
        // located either, so stop rather than misread what follows.
        let Some(argument) = ArgumentKind::read(interp, blob) else { return };
        let Some(Some(name)) = blob.string() else { return };
        let Some(value) = read_argument(interp, blob, &argument) else { return };

        match kind {
            FIELD => {
                let field = interp
                    .instance_fields(type_id)
                    .into_iter()
                    .find(|f| interp.loader.registry.field(*f).name == name);
                if let Some(field) = field {
                    if let Ok(slot) = field_slot(interp, instance, field) {
                        set_field(interp, instance, slot, value);
                    }
                }
            }
            PROPERTY => {
                // A property is set through its accessor, so the attribute's
                // own logic runs rather than being bypassed.
                let setter = format!("set_{name}");
                // Often inherited: `ErrorMessage` belongs to the base of every
                // validation attribute.
                let registry = &interp.loader.registry;
                let method = registry
                    .base_chain(type_id)
                    .flat_map(|t| registry.ty(t).methods.iter().copied())
                    .find(|m| registry.method(*m).name == setter);
                if let Some(method) = method {
                    let _ = interp.invoke(method, vec![Value::Obj(instance), value]);
                }
            }
            _ => return,
        }
    }
}

/// The signature an element-type byte denotes, for named arguments.
fn element_signature(element: u8) -> Option<rustclr_core::metadata::TypeSig> {
    use rustclr_core::metadata::TypeSig as T;
    Some(match element {
        0x02 => T::Boolean,
        0x03 => T::Char,
        0x04 => T::I1,
        0x05 => T::U1,
        0x06 => T::I2,
        0x07 => T::U2,
        0x08 => T::I4,
        0x09 => T::U4,
        0x0A => T::I8,
        0x0B => T::U8,
        0x0C => T::R4,
        0x0D => T::R8,
        0x0E => T::String,
        _ => return None,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn interpreter() -> Interpreter {
        let mut i = Interpreter::with_host(Box::new(rustclr_core::CaptureHost::new()));
        crate::install(&mut i);
        i
    }

    #[test]
    fn a_type_object_is_interned_so_identity_works() {
        let mut i = interpreter();
        let int_type = i.loader.primitive_type(rustclr_core::Primitive::Int32);
        let a = i.type_object(int_type);
        let b = i.type_object(int_type);
        assert_eq!(a, b, "typeof(int) == typeof(int) must be reference equality");
        assert_eq!(i.type_from_object(a), Some(int_type));
    }

    #[test]
    fn a_type_object_round_trips_to_its_name() {
        let mut i = interpreter();
        let string_type = i.loader.core().string;
        let handle = i.type_object(string_type);
        let described = i.type_from_object(handle).expect("round trip");
        assert_eq!(i.loader.registry.ty(described).full_name(), "System.String");
    }

    #[test]
    fn an_ordinary_object_is_not_mistaken_for_a_type() {
        let mut i = interpreter();
        let object_type = i.loader.core().object;
        let plain = i.alloc_object(object_type);
        assert_eq!(i.type_from_object(plain), None);
    }

    #[test]
    fn assignability_follows_the_base_chain() {
        let mut i = interpreter();
        let object_type = i.loader.core().object;
        let string_type = i.loader.core().string;
        assert!(assignable(&mut i, object_type, string_type), "string is an object");
        assert!(!assignable(&mut i, string_type, object_type), "not the other way");
        assert!(assignable(&mut i, string_type, string_type));
    }
}


/// The framework's attributes that say something about an assembly. Every
/// program names them (the SDK writes them), so they are not C# classes that
/// would bring in a whole library: the object keeps the constructor's
/// arguments, and these read them.
fn register_plain_attributes(interp: &mut Interpreter) {
    for (name, property) in [
        ("AssemblyTitle", "Title"),
        ("AssemblyDescription", "Description"),
        ("AssemblyCompany", "Company"),
        ("AssemblyProduct", "Product"),
        ("AssemblyCopyright", "Copyright"),
        ("AssemblyTrademark", "Trademark"),
        ("AssemblyConfiguration", "Configuration"),
        ("AssemblyFileVersion", "Version"),
        ("AssemblyInformationalVersion", "InformationalVersion"),
        ("AssemblyMetadata", "Key"),
    ] {
        interp.register_native(format!("{REFLECT}.{name}Attribute::get_{property}()"), |i, a| attribute_argument(i, a, 0));
    }
    interp.register_native("System.Reflection.AssemblyMetadataAttribute::get_Value()", |i, a| attribute_argument(i, a, 1));
    interp.register_native("System.Runtime.Versioning.TargetFrameworkAttribute::get_FrameworkName()", |i, a| attribute_argument(i, a, 0));
}

fn attribute_argument(interp: &mut Interpreter, args: &[Value], slot: usize) -> ExecResult<Option<Value>> {
    let me = arg(interp, args, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
    Ok(Some(field(interp, me, slot)))
}

/// What is written on an assembly itself, or on its module.
fn assembly_attributes(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Vec<Value>> {
    let id = assembly_of(interp, args)?;
    if id == AssemblyId(0) {
        // The runtime's own library has no metadata, but says its version:
        // `typeof(object).Assembly` is asked for it.
        let mut out = Vec::new();
        for name in ["AssemblyInformationalVersionAttribute", "AssemblyFileVersionAttribute"] {
            let Some(t) = interp.loader.registry.find_type_by_name(&format!("{REFLECT}.{name}")) else { continue };
            let version = interp.loader.assembly(id).version.clone();
            let text = string_value(interp, &version);
            let instance = interp.with_roots(&[text.clone()], |i| i.alloc_object(t));
            interp.heap.with_mut::<rustclr_core::ClrObject, _>(instance, |o| o.fields = vec![text].into());
            out.push(Value::Obj(instance));
        }
        return Ok(out);
    }
    let this = arg(interp, args, 0)?.as_handle().and_then(|h| interp.type_of(h));
    let is_module = this.is_some_and(|t| interp.loader.registry.ty(t).name == "Module");
    let table = if is_module { rustclr_core::metadata::TableId::Module } else { rustclr_core::metadata::TableId::Assembly };
    attribute_instances(interp, id, rustclr_core::metadata::Token::new(table, 1))
}

// ── System.Reflection.Assembly ───────────────────────────────────────────────

/// `Assembly`, `Module` and `AssemblyName`.
///
/// Each is an object holding an assembly id in field 0 — the same shape a
/// `MethodInfo` uses for a method id. They are three types rather than one
/// because `Type.Assembly` and `Type.Module` are distinct properties in C#, and
/// returning the wrong one would compile and then misbehave.
///
/// What is here is enumeration: the types an assembly declares, its name, and
/// finding a type by name within it. What is *not* here is loading an assembly
/// at run time — `Assembly.Load` needs a search path and a resolver, and on a
/// microcontroller there is no filesystem to search.
fn register_assembly(interp: &mut Interpreter) {
    register_plain_attributes(interp);
    register_assembly_name(interp);
    let assembly_type: &'static str = Box::leak(format!("{REFLECT}.Assembly").into_boxed_str());
    let module_type: &'static str = Box::leak(format!("{REFLECT}.Module").into_boxed_str());

    // The assembly whose code is running. Not the entry assembly: a method in a
    // library reports the library, which is what `GetExecutingAssembly` means.
    interp.register_native(key(assembly_type, "GetExecutingAssembly()"), |i, _a| {
        let current = i.current_assembly();
        Ok(Some(match current {
            Some(id) => new_assembly(i, "Assembly", id),
            None => Value::Null,
        }))
    });
    // `Assembly.GetEntryAssembly` itself is C#, which `SetEntryAssembly` tells
    // another one.
    let entry: &'static str = if cfg!(managed_types) { "RustBCL.Further.Program::Entry()" } else { key(assembly_type, "GetEntryAssembly()") };
    interp.register_native(entry, |i, _a| {
        // The one with an entry point — not assembly 0, which is RustBCL's
        // synthetic assembly and was the first thing this returned.
        let id = i.loader.assemblies().find(|a| a.entry_point.is_some()).map(|a| a.id);
        Ok(Some(match id {
            Some(id) => new_assembly(i, "Assembly", id),
            None => Value::Null,
        }))
    });

    for type_name in [assembly_type, module_type] {
        for member in ["GetCustomAttributes/1", "GetCustomAttributes/2"] {
            interp.register_native(key(type_name, member), |i, a| {
                let found = assembly_attributes(i, a)?;
                Ok(Some(filtered_attributes(i, a, found)))
            });
        }
        interp.register_native(key(type_name, "IsDefined/2"), |i, a| {
            let found = assembly_attributes(i, a)?;
            Ok(Some(Value::I32(!matching(i, a, &found).is_empty() as i32)))
        });
    }
    for (type_name, member) in [
        (assembly_type, "get_FullName()"),
        (assembly_type, "ToString()"),
    ] {
        interp.register_native(key(type_name, member), |i, a| {
            let id = assembly_of(i, a)?;
            let text = assembly_text(i, id);
            Ok(Some(string_value(i, &text)))
        });
    }
    for (type_name, member) in [(assembly_type, "get_Name()")] {
        interp.register_native(key(type_name, member), |i, a| {
            let id = assembly_of(i, a)?;
            let name = i.loader.assembly(id).name.clone();
            Ok(Some(string_value(i, &name)))
        });
    }
    // `Module.Name` is the *file* name, extension included — .NET answers
    // `Conformance.dll` where the assembly is `Conformance`. It comes from the
    // `Module` table rather than from the assembly name plus a guessed suffix.
    for member in ["get_Name()", "ToString()"] {
        interp.register_native(key(module_type, member), |i, a| {
            let id = assembly_of(i, a)?;
            let name = i.loader.assembly(id).module_name.clone();
            Ok(Some(string_value(i, &name)))
        });
    }
    // Embedded resources. Avalonia keeps its compiled XAML and theme
    // resources this way, Akka its reference.conf.
    interp.register_native(key(assembly_type, "GetManifestResourceNames()"), |i, a| {
        let id = assembly_of(i, a)?;
        let names: Vec<String> = i.loader.assembly(id).resources.iter().map(|(n, _)| n.clone()).collect();
        let array = string_array(i, &names);
        Ok(Some(Value::Obj(array)))
    });
    for member in ["GetManifestResourceStream(string)", "GetManifestResourceStream/1"] {
        interp.register_native(key(assembly_type, member), |i, a| {
            let id = assembly_of(i, a)?;
            let name = arg_string_or_empty(i, a, 1)?;
            let bytes = i.loader.assembly(id).resources.iter().find(|(n, _)| *n == name).map(|(_, b)| b.clone());
            let Some(bytes) = bytes else { return Ok(Some(Value::Null)) };
            Ok(Some(memory_stream(i, &bytes)?))
        });
    }
    interp.register_native(key(assembly_type, "GetManifestResourceInfo(string)"), |_i, _a| Ok(Some(Value::Null)));

    // `Assembly.Load("Foo")` / `LoadFrom(path)`. An assembly already loaded
    // is answered as is. Otherwise the loader searches beside the assemblies it
    // has and any registered search path, where there are files; then the host
    // is asked for the bytes ([`Host::assembly_bytes`]).
    // `Assembly.Load(byte[] rawAssembly[, byte[] rawSymbolStore])`: an image
    // in memory, such as one a compiler running here just emitted.
    for member in ["Load(byte[])", "Load(byte[],byte[])", "Load/2"] {
        interp.register_native(key(assembly_type, member), |i, a| load_raw(i, a).map(Some));
    }
    for member in ["Load(string)", "LoadFrom(string)"] {
        interp.register_native(key(assembly_type, member), |i, a| {
            if raw_image(i, a).is_some() {
                return load_raw(i, a).map(Some);
            }
            let name = arg_string_or_empty(i, a, 0)?;
            let simple = {
                let s = name.split(',').next().unwrap_or("").trim();
                let s = s.rsplit(['/', '\\']).next().unwrap_or(s);
                let lower = s.to_ascii_lowercase();
                if lower.ends_with(".dll") || lower.ends_with(".exe") { &s[..s.len() - 4] } else { s }
            };
            // A file's path is not an image from memory that has its name. Nor
            // is a satellite the one of another culture, which has it too.
            let is_path = name.contains(['/', '\\']);
            let satellite = is_path && simple.to_ascii_lowercase().ends_with(".resources");
            let found = if satellite { None } else { i.loader.find_assembly(simple) };
            let found = found.filter(|id| !is_path || !i.loader.assembly(*id).from_memory);
            if let Some(id) = found {
                return Ok(Some(new_assembly(i, "Assembly", id)));
            }
            if !is_path && FRAMEWORK_ASSEMBLIES.lines().any(|n| n.eq_ignore_ascii_case(simple)) {
                return Ok(Some(new_assembly(i, "Assembly", AssemblyId(0))));
            }
            if name.is_empty() {
                return Err(ExecutionError::exception(ClrExceptionKind::Argument, "The value cannot be an empty string. (Parameter 'assemblyName')"));
            }
            if !satellite {
                if let Ok(id) = i.loader.load_by_name(if is_path { &name } else { simple }) {
                    return Ok(Some(new_assembly(i, "Assembly", id)));
                }
            }
            if let Some(bytes) = i.host.assembly_bytes(&name) {
                let id = i.loader.load_image_bytes(bytes, satellite)?;
                if is_path {
                    i.loader.set_location(id, &name);
                }
                return Ok(Some(new_assembly(i, "Assembly", id)));
            }
            if !is_path {
                let answer = app_domain(i, "Ask", |i| Value::Obj(i.alloc_string(&name)))?;
                if let Some(Value::Obj(h)) = answer.filter(|v| !matches!(v, Value::Null)) {
                    if !h.is_null() {
                        return Ok(Some(Value::Obj(h)));
                    }
                }
            }
            Err(ExecutionError::exception(
                ClrExceptionKind::Managed("System.IO.FileNotFoundException".into()),
                match is_path || name.contains(',') {
                    true => format!("Could not load file or assembly '{name}'. The system cannot find the file specified."),
                    false => format!("Could not load file or assembly '{name}, Culture=neutral, PublicKeyToken=null'. The system cannot find the file specified."),
                },
            ))
        });
    }

    interp.register_native(key("System.AppDomain", "Loaded()"), |i, _a| {
        // Not the ones a method or a type made at run time is put into.
        let ids: Vec<AssemblyId> = i
            .loader
            .assemblies()
            .filter(|a| !a.name.is_empty() && !a.name.starts_with("RefEmit_") && !i.loader.is_framework_part(a.id))
            .map(|a| a.id)
            .collect();
        let values: Vec<Value> = ids.into_iter().map(|id| new_assembly(i, "Assembly", id)).collect();
        Ok(Some(value_array(i, values)))
    });

    // The `Main` the assembly's CLI header names; null for a library.
    interp.register_native(key(assembly_type, "get_EntryPoint()"), |i, a| {
        let id = assembly_of(i, a)?;
        let Some(token) = i.loader.assembly(id).entry_point else { return Ok(Some(Value::Null)) };
        let Some(m) = i.loader.registry.find_method_by_token(id, token) else { return Ok(Some(Value::Null)) };
        let declaring = i.loader.registry.method(m).declaring_type;
        Ok(Some(new_member(i, "MethodInfo", m.0, declaring)))
    });
    interp.register_native(key(assembly_type, "GetName()"), |i, a| {
        let id = assembly_of(i, a)?;
        Ok(Some(assembly_name(i, id)?))
    });

    // Every type the assembly declares, in load order.
    interp.register_native(key(assembly_type, "GetTypes()"), |i, a| {
        let id = assembly_of(i, a)?;
        let ids: Vec<TypeId> = i.loader.assembly(id).type_by_row.values().copied().collect();
        // `type_by_row` is a map, so its iteration order is not the metadata's.
        // Sorting by id restores load order, which is what `GetTypes` reports
        // and what makes two runs of the same program agree.
        let mut ids = ids;
        ids.sort_by_key(|t| t.0);
        let values: Vec<Value> =
            ids.iter().map(|t| Value::Obj(i.type_object(*t))).collect();
        Ok(Some(value_array(i, values)))
    });
    for member in ["GetType(string)", "GetType/1", "GetType/2"] {
        interp.register_native(key(assembly_type, member), |i, a| {
            let id = assembly_of(i, a)?;
            let wanted = arg_string_or_empty(i, a, 1)?;
            if i.loader.is_framework_part(id) {
                let found = i.loader.type_or_offer(&wanted)?.filter(|t| i.loader.is_framework_part(i.loader.registry.ty(*t).assembly));
                return Ok(Some(found.map_or(Value::Null, |t| Value::Obj(i.type_object(t)))));
            }
            let found = i
                .loader
                .assembly(id)
                .type_by_row
                .values()
                .copied()
                .find(|t| i.loader.registry.ty(*t).full_name() == wanted);
            // a nested type is asked for as `Outer+Inner`; it is registered
            // under its bare name, with that spelling as an alias
            let found = found.or_else(|| {
                let simple = wanted.rsplit('+').next().filter(|_| wanted.contains('+'))?;
                let r = &i.loader.registry;
                i.loader.assembly(id).type_by_row.values().copied().find(|t| {
                    r.ty(*t).name == simple && r.nested_name(*t).is_some_and(|n| n == wanted.as_str())
                })
            });
            Ok(Some(match found {
                Some(t) => Value::Obj(i.type_object(t)),
                None => Value::Null,
            }))
        });
    }

    // `Type.Assembly` and `Type.Module`, which is how most code reaches one.
    const TYPE: &str = "System.Type";

    // Nested types: those of the same assembly registered as `Outer+Name`.
    fn nested_of(i: &Interpreter, outer: TypeId) -> Vec<TypeId> {
        let r = &i.loader.registry;
        let prefix = format!("{}+", r.nested_name(outer).map(String::from).unwrap_or_else(|| r.ty(outer).full_name()));
        let asm = r.ty(outer).assembly;
        let mut out: Vec<TypeId> = i
            .loader
            .assembly(asm)
            .type_by_row
            .values()
            .copied()
            .filter(|t| {
                r.ty(*t).namespace.is_empty()
                    && r.nested_name(*t).is_some_and(|n| n.len() > prefix.len() && n.starts_with(prefix.as_str()) && !n[prefix.len()..].contains('+'))
            })
            .collect();
        out.sort_by_key(|t| t.index());
        out
    }
    for member in ["GetNestedType(string)", "GetNestedType/2"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let outer = described(i, a, 0)?;
            let wanted = arg_string_or_empty(i, a, 1)?;
            let found = nested_of(i, outer).into_iter().find(|t| i.loader.registry.ty(*t).name == wanted);
            Ok(Some(match found {
                Some(t) => Value::Obj(i.type_object(t)),
                None => Value::Null,
            }))
        });
    }
    for member in ["GetNestedTypes()", "GetNestedTypes/1"] {
        interp.register_native(key(TYPE, member), |i, a| {
            let outer = described(i, a, 0)?;
            let objects: Vec<Value> = nested_of(i, outer).into_iter().map(|t| Value::Obj(i.type_object(t))).collect();
            let array = i.alloc_value_array(0);
            i.heap.with_mut::<ClrArray, _>(array, |a| {
                if let Some(v) = a.storage.values_mut() {
                    *v = objects;
                    a.dimensions = vec![v.len() as u32];
                }
            });
            Ok(Some(Value::Obj(array)))
        });
    }
    interp.register_native(key(TYPE, "get_Assembly()"), |i, a| {
        let described = described(i, a, 0)?;
        let id = i.loader.registry.ty(described).assembly;
        Ok(Some(new_assembly(i, "Assembly", id)))
    });
    interp.register_native(key(TYPE, "get_Module()"), |i, a| {
        let described = described(i, a, 0)?;
        let id = i.loader.registry.ty(described).assembly;
        Ok(Some(new_assembly(i, "Module", id)))
    });
}

/// A `System.IO.MemoryStream` (RustBCL.IO, C#) over a copy of `bytes`.
pub(crate) fn memory_stream(i: &mut Interpreter, bytes: &[u8]) -> ExecResult<Value> {
    let Some(ty) = i.loader.type_or_offer("System.IO.MemoryStream")? else {
        return Err(ExecutionError::InvalidProgram("System.IO.MemoryStream is not available in this build".into()));
    };
    let ctor = i.loader.registry.ty(ty).methods.iter().copied().find(|m| {
        let info = i.loader.registry.method(*m);
        info.name == ".ctor"
            && info.signature.params.len() == 1
            && matches!(&info.signature.params[0], rustclr_core::metadata::TypeSig::SzArray(e) if matches!(**e, rustclr_core::metadata::TypeSig::U1))
    });
    let Some(ctor) = ctor else {
        return Err(ExecutionError::InvalidProgram("MemoryStream(byte[]) not found".into()));
    };
    let array = crate::support::byte_array(i, bytes);
    let obj = i.alloc_object(ty);
    i.invoke(ctor, vec![Value::Obj(obj), Value::Obj(array)])?;
    Ok(Value::Obj(obj))
}

/// The instance constructor of `id` for arguments of the types in `types` (a
/// `Type[]`), or null. Public only unless `non_public`.
///
/// A framework type's constructor has no metadata on the type, only the stub
/// made when some IL called it (`System.Object::.ctor`, called by every
/// constructor): the registry is searched for one when the type has none.
fn constructor_lookup(i: &mut Interpreter, id: TypeId, types: Handle, non_public: bool) -> ExecResult<Option<Value>> {
    let mut wanted = Vec::new();
    for element in array_values(i, types) {
        match element.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h)) {
            Some(t) => wanted.push(t),
            None => return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'types')")),
        }
    }
    crate::members::describe(i, id);
    let mut candidates = declared_methods(i, id, true);
    if !candidates.iter().any(|m| i.loader.registry.method(*m).name == ".ctor") {
        let count = i.loader.registry.method_count();
        for k in 0..count {
            let m = MethodId(k as u32);
            let info = i.loader.registry.method(m);
            if info.declaring_type == id && info.name == ".ctor" {
                candidates.push(m);
            }
        }
    }
    candidates.retain(|m| {
        let info = i.loader.registry.method(*m);
        let public = info.flags & 0x7 == 6 || info.flags & 0x7 == 0;
        !info.is_static() && (public || non_public) && info.name == ".ctor"
    });
    let found = crate::members::best_fit(i, id, &candidates, &wanted);
    Ok(Some(found.map_or(Value::Null, |m| new_member(i, "ConstructorInfo", m.0, id))))
}

/// `new AssemblyName(...)` of a loaded assembly.
#[cfg(managed_core)]
fn assembly_name(interp: &mut Interpreter, id: AssemblyId) -> ExecResult<Value> {
    let text = assembly_text(interp, id);
    named_assembly(interp, &text)
}

/// The `AssemblyName` a long name stands for.
#[cfg(managed_core)]
pub(crate) fn named_assembly(interp: &mut Interpreter, text: &str) -> ExecResult<Value> {
    let text = string_value(interp, text);
    let made = crate::gaps::forward_static(interp, "System.Reflection.AssemblyName", "Of", vec![text], false)?;
    Ok(made.unwrap_or(Value::Null))
}

#[cfg(managed_core)]
fn register_assembly_name(_interp: &mut Interpreter) {}

#[cfg(not(managed_core))]
fn assembly_name(interp: &mut Interpreter, id: AssemblyId) -> ExecResult<Value> {
    Ok(new_assembly(interp, "AssemblyName", id))
}

#[cfg(not(managed_core))]
pub(crate) fn named_assembly(interp: &mut Interpreter, text: &str) -> ExecResult<Value> {
    let Some(ty) = interp.loader.registry.find_type_by_name("System.Reflection.AssemblyName") else { return Ok(Value::Null) };
    let text = string_value(interp, text);
    let made = interp.with_roots(&[text.clone()], |i| i.alloc_object(ty));
    set_field(interp, made, 0, Value::I32(-1));
    set_field(interp, made, 1, text);
    Ok(Value::Obj(made))
}

/// The members of the plain `AssemblyName`, which knows only its text.
#[cfg(not(managed_core))]
fn register_assembly_name(interp: &mut Interpreter) {
    let name_type: &'static str = Box::leak(format!("{REFLECT}.AssemblyName").into_boxed_str());
    // `new AssemblyName("Dyn")` (an AssemblyBuilder's name): only the text.
    interp.register_native(key(name_type, ".ctor(string)"), |i, a| {
        let me = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
        let text = arg(i, a, 1)?;
        set_field(i, me, 0, Value::I32(-1));
        set_field(i, me, 1, text);
        Ok(None)
    });
    interp.register_native(key(name_type, ".ctor()"), |i, a| {
        let me = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
        set_field(i, me, 0, Value::I32(-1));
        Ok(None)
    });
    interp.register_native(key(name_type, "set_Name(string)"), |i, a| {
        let me = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
        let text = arg(i, a, 1)?;
        set_field(i, me, 0, Value::I32(-1));
        set_field(i, me, 1, text);
        Ok(None)
    });
    for member in ["get_FullName()", "ToString()"] {
        interp.register_native(key(name_type, member), |i, a| {
            let me = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
            if field(i, me, 0).as_i32() == Some(-1) {
                return Ok(Some(field(i, me, 1)));
            }
            let id = assembly_of(i, a)?;
            let text = assembly_text(i, id);
            Ok(Some(string_value(i, &text)))
        });
    }
    // `null` for a name made from a bare string, as in .NET.
    interp.register_native(key(name_type, "get_Version()"), |i, a| {
        let me = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
        if field(i, me, 0).as_i32() == Some(-1) {
            return Ok(Some(Value::Null));
        }
        let id = assembly_of(i, a)?;
        let version = i.loader.assembly(id).version.clone();
        let text = string_value(i, &version);
        crate::gaps::forward_static(i, "System.Version", "Parse", vec![text], false)
    });
    interp.register_native(key(name_type, "get_Name()"), |i, a| {
        let me = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()).ok_or_else(ExecutionError::null_reference)?;
        if field(i, me, 0).as_i32() == Some(-1) {
            return Ok(Some(field(i, me, 1)));
        }
        let id = assembly_of(i, a)?;
        let name = i.loader.assembly(id).name.clone();
        Ok(Some(string_value(i, &name)))
    });
}

/// An `Assembly` or `Module` handle over an assembly id.
pub(crate) fn new_assembly(interp: &mut Interpreter, type_name: &str, id: AssemblyId) -> Value {
    let Some(type_id) = interp
        .loader
        .registry
        .find_type_by_name(&format!("{REFLECT}.{type_name}"))
    else {
        return Value::Null;
    };
    let handle = interp.alloc_object(type_id);
    set_field(interp, handle, 0, Value::I32(id.0 as i32));
    Value::Obj(handle)
}

/// The assembly an `Assembly`-shaped handle refers to.
/// Which assembly `NativeLibrary` was given.
pub(crate) fn assembly_index(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    Ok(Some(Value::I32(assembly_of(interp, args)?.index() as i32)))
}

fn assembly_of(interp: &mut Interpreter, args: &[Value]) -> ExecResult<AssemblyId> {
    let handle = arg(interp, args, 0)?
        .as_handle()
        .filter(|h| !h.is_null())
        .ok_or_else(ExecutionError::null_reference)?;
    Ok(AssemblyId(field(interp, handle, 0).as_i32().unwrap_or(0) as u32))
}

/// Wraps values in a managed array.
fn value_array(interp: &mut Interpreter, values: Vec<Value>) -> Value {
    let array = interp.alloc_value_array(0);
    interp.heap.with_mut::<ClrArray, _>(array, |a| {
        if let Some(v) = a.storage.values_mut() {
            *v = values;
            a.dimensions = vec![v.len() as u32];
        }
    });
    Value::Obj(array)
}

/// The bytes of a `byte[]` first argument.
fn raw_image(i: &Interpreter, a: &[Value]) -> Option<Vec<u8>> {
    let h = a.first()?.as_handle().filter(|h| !h.is_null())?;
    i.heap
        .with::<rustclr_core::ClrArray, _>(h, |arr| match &arr.storage {
            rustclr_core::ArrayStorage::U8(b) => Some(b.clone()),
            _ => None,
        })
        .flatten()
}

fn load_raw(i: &mut Interpreter, a: &[Value]) -> ExecResult<Value> {
    let bytes = raw_image(i, a).ok_or_else(|| {
        ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'rawAssembly')")
    })?;
    // What it refers to and nobody has: `AppDomain.AssemblyResolve` is asked
    // now, because a TypeRef binds when the image is loaded.
    if let Ok(image) = rustclr_core::metadata::Image::from_bytes(bytes.clone()) {
        let md = image.metadata();
        let mut missing = Vec::new();
        for row in 1..=md.row_count(rustclr_core::metadata::TableId::AssemblyRef) {
            let Ok(r) = md.assembly_ref(row) else { continue };
            let known = i.loader.find_assembly(r.name).is_some()
                || i.loader.supplies_assembly(r.name)
                || FRAMEWORK_ASSEMBLIES.lines().any(|n| n.eq_ignore_ascii_case(r.name));
            if !known {
                missing.push(String::from(r.name));
            }
        }
        for name in missing {
            app_domain(i, "Ask", |i| Value::Obj(i.alloc_string(&name)))?;
        }
    }
    let id = i.loader.load_image_bytes(bytes, true)?;
    let loaded = new_assembly(i, "Assembly", id);
    app_domain(i, "Told", |_| loaded.clone())?;
    Ok(loaded)
}

/// Calls a static method of `System.AppDomain` (RustBCL.Framework, C#) with
/// one argument -- only when the program has used the class: a handler cannot
/// be there otherwise.
fn app_domain(i: &mut Interpreter, method: &str, argument: impl FnOnce(&mut Interpreter) -> Value) -> ExecResult<Option<Value>> {
    let Some(ty) = i.loader.registry.find_type_by_name("System.AppDomain") else { return Ok(None) };
    let found = i.loader.registry.ty(ty).methods.iter().copied().find(|m| i.loader.registry.method(*m).name == method);
    let Some(m) = found else { return Ok(None) };
    let argument = argument(i);
    i.invoke(m, vec![argument])
}

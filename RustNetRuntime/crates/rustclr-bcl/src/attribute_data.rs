//! `CustomAttributeData`: what an attribute was written with, without making
//! the attribute.
//!
//! [`read`] answers five values an attribute -- its constructor, its type, the
//! types of the constructor's arguments, the arguments, and four values for
//! each `Name = value` (the name, whether it is a field, the type, the value)
//! -- which `RustBCL.Extras` makes the public objects of. An enum is its
//! number, as .NET has it, and an array the type and the value of each element
//! in turn.

use crate::reflection::{element_place, new_member, read_argument, ArgumentKind, Blob};
use crate::support::{arg, string_value};
use rustclr_core::metadata::TypeSig;
use rustclr_core::{ExecResult, Interpreter, Primitive, TypeId, Value};

#[allow(unused_imports)]
use crate::prelude::*;

pub(crate) fn register(interp: &mut Interpreter) {
    interp.register_native("System.Reflection.CustomAttributeData::Read(object)", read);
}

/// An argument boxed, and the type it was written as.
type Written = (Value, TypeId);

fn boxed(interp: &mut Interpreter, ty: TypeId, value: Value) -> Value {
    Value::Obj(interp.box_value(ty, value))
}

fn written(interp: &mut Interpreter, blob: &mut Blob<'_>, kind: &ArgumentKind) -> Option<Written> {
    Some(match kind {
        ArgumentKind::Object => {
            let actual = ArgumentKind::read(interp, blob)?;
            written(interp, blob, &actual)?
        }
        ArgumentKind::Array(element) => {
            let of = element.type_id(interp);
            let ty = interp.loader.array_type_of(of);
            let count = u32::from_le_bytes(blob.take(4)?.try_into().ok()?);
            if count == u32::MAX {
                return Some((Value::Null, ty));
            }
            let mut parts = Vec::new();
            for _ in 0..count {
                let one = interp.with_roots(&parts.clone(), |i| {
                    let (value, of) = written(i, blob, element)?;
                    Some([Value::Obj(i.type_object(of)), value])
                })?;
                parts.extend(one);
            }
            (objects(interp, parts), ty)
        }
        ArgumentKind::Enum(ty, under) => {
            let value = read_argument(interp, blob, kind)?;
            let under = interp.loader.primitive_type(*under);
            (boxed(interp, under, value), *ty)
        }
        ArgumentKind::Primitive(_) => {
            let ty = kind.type_id(interp);
            let value = read_argument(interp, blob, kind)?;
            (boxed(interp, ty, value), ty)
        }
        ArgumentKind::String | ArgumentKind::Type => (read_argument(interp, blob, kind)?, kind.type_id(interp)),
    })
}

fn objects(interp: &mut Interpreter, values: Vec<Value>) -> Value {
    let object = interp.loader.core().object;
    interp.with_roots(&values.clone(), |i| {
        let array = i.alloc_array(object, values.len());
        i.heap.with_mut::<rustclr_core::ClrArray, _>(array, |a| {
            for (n, v) in values.iter().enumerate() {
                a.storage.set(n, v);
            }
        });
        Value::Obj(array)
    })
}

/// What the compiler says of null, which the loader keeps as numbers: see
/// `LoadedAssembly::nullable`.
fn nullable(interp: &mut Interpreter, assembly: rustclr_core::AssemblyId, parent: u32, out: &mut Vec<Value>) {
    let marks: Vec<(u8, Vec<u8>, bool)> = interp.loader.assembly(assembly).nullable_on(parent);
    for (kind, flags, many) in marks {
        let name = match kind {
            0 => "NullableAttribute",
            1 => "NullableContextAttribute",
            _ => "NullablePublicOnlyAttribute",
        };
        let Some(ty) = interp.loader.registry.find_type_by_name(&format!("System.Runtime.CompilerServices.{name}")) else { continue };
        interp.with_roots(&out.clone(), |i| {
            let byte = i.loader.primitive_type(if kind == 2 { Primitive::Boolean } else { Primitive::Byte });
            let one = Value::Obj(i.type_object(byte));
            let (of, value) = if many {
                let mut parts = Vec::with_capacity(flags.len() * 2);
                for f in flags {
                    parts.push(one.clone());
                    parts.push(i.with_roots(&parts.clone(), |i| boxed(i, byte, Value::I32(f as i32))));
                }
                (i.loader.array_type_of(byte), objects(i, parts))
            } else {
                (byte, boxed(i, byte, Value::I32(flags.first().copied().unwrap_or(0) as i32)))
            };
            let value = objects(i, vec![value]);
            let types = i.with_roots(&[value.clone()], |i| {
                let of = Value::Obj(i.type_object(of));
                objects(i, vec![of])
            });
            let named = i.with_roots(&[value.clone(), types.clone()], |i| objects(i, Vec::new()));
            out.extend([Value::Null, Value::Obj(i.type_object(ty)), types, value, named]);
        });
    }
}

fn read(interp: &mut Interpreter, args: &[Value]) -> ExecResult<Option<Value>> {
    let target = arg(interp, args, 0)?;
    let Some((assembly, token)) = element_place(interp, &target)? else { return Ok(Some(objects(interp, Vec::new()))) };
    let mut out: Vec<Value> = Vec::new();
    interp.loader.load_attributes_on(assembly, token)?;
    nullable(interp, assembly, token.raw(), &mut out);
    for attribute in interp.loader.attributes_on(assembly, token).to_vec() {
        let info = interp.loader.registry.method(attribute.constructor);
        let (declaring, parameters): (TypeId, Vec<TypeSig>) = (info.declaring_type, info.signature.params.clone());
        let owner = interp.loader.registry.ty(declaring).assembly;
        let found = interp.with_roots(&out.clone(), |i| one(i, &attribute.value, owner, declaring, &parameters));
        let Some([types, values, named]) = found else { continue };
        interp.with_roots(&[types.clone(), values.clone(), named.clone()], |i| {
            i.with_roots(&out.clone(), |i| {
                let constructor = new_member(i, "ConstructorInfo", attribute.constructor.0, declaring);
                out.extend([constructor, Value::Obj(i.type_object(declaring)), types, values, named]);
            })
        });
    }
    Ok(Some(objects(interp, out)))
}

/// `None` for an argument of a type this runtime does not have.
fn one(interp: &mut Interpreter, value: &[u8], owner: rustclr_core::AssemblyId, declaring: TypeId, parameters: &[TypeSig]) -> Option<[Value; 3]> {
    const FIELD: u8 = 0x53;
    let _ = declaring;
    let mut blob = Blob::new(value);
    blob.home = Some(owner);
    if blob.u16() != Some(0x0001) {
        return None;
    }
    let (mut types, mut values, mut named) = (Vec::new(), Vec::new(), Vec::new());
    for parameter in parameters {
        let kind = ArgumentKind::of(interp, owner, parameter)?;
        let held: Vec<Value> = types.iter().chain(&values).cloned().collect();
        let (value, ty) = interp.with_roots(&held, |i| {
            let (value, ty) = written(i, &mut blob, &kind)?;
            Some((value.clone(), i.with_roots(&[value], |i| Value::Obj(i.type_object(ty)))))
        })?;
        types.push(ty);
        values.push(value);
    }
    let truth = interp.loader.primitive_type(Primitive::Boolean);
    for _ in 0..blob.u16().unwrap_or(0) {
        let is_field = blob.u8()? == FIELD;
        let kind = ArgumentKind::read(interp, &mut blob)?;
        let name = blob.string()??;
        let held: Vec<Value> = types.iter().chain(&values).chain(&named).cloned().collect();
        let four = interp.with_roots(&held, |i| {
            let (value, ty) = written(i, &mut blob, &kind)?;
            i.with_roots(&[value.clone()], |i| {
                let name = string_value(i, &name);
                i.with_roots(&[name.clone()], |i| {
                    let is_field = boxed(i, truth, Value::I32(is_field as i32));
                    Some([name, is_field, Value::Obj(i.type_object(ty)), value])
                })
            })
        })?;
        named.extend(four);
    }
    let held: Vec<Value> = types.iter().chain(&values).chain(&named).cloned().collect();
    Some(interp.with_roots(&held, |i| {
        let types = objects(i, types);
        let values = i.with_roots(&[types.clone()], |i| objects(i, values));
        let named = i.with_roots(&[types.clone(), values.clone()], |i| objects(i, named));
        [types, values, named]
    }))
}


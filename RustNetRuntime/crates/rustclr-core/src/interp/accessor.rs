//! `[UnsafeAccessor]`: a `static extern` method that stands for a member its
//! caller may not name -- a private method, constructor or field.
//!
//! The declaration says the kind and the name; the type is that of the first
//! parameter, or what a constructor returns. Only the type itself is searched,
//! not its bases, as in .NET.

use super::*;
use crate::loader::Accessor;
use rustclr_metadata::TypeSig;

const CONSTRUCTOR: u8 = 0;
const METHOD: u8 = 1;
const STATIC_METHOD: u8 = 2;
const FIELD: u8 = 3;
const STATIC_FIELD: u8 = 4;

impl Interpreter {
    /// What `method` says it stands for, if it is such a method.
    pub(super) fn accessor(&self, method: MethodId) -> Option<Arc<Accessor>> {
        let info = self.loader.registry.method(method);
        if !matches!(info.kind, MethodKind::Abstract) || !info.is_static() {
            return None;
        }
        self.loader.assembly_opt(info.assembly)?.accessors.get(&info.token.row()).cloned()
    }

    /// Calls or finds what `method` stands for.
    #[cold]
    #[inline(never)]
    pub(super) fn run_accessor(&mut self, method: MethodId, accessor: &Accessor, args: &[Value]) -> ExecResult<Option<Value>> {
        let info = self.loader.registry.method(method);
        let (assembly, signature, name, type_args) = (info.assembly, info.signature.clone(), info.name.clone(), info.generic_args.to_vec());
        let name = accessor.name.clone().unwrap_or(name);
        let bad = || ExecutionError::exception(ClrExceptionKind::Managed("System.BadImageFormatException".into()), "Invalid usage of UnsafeAccessorAttribute.");
        let said = |place: usize| accessor.types.iter().find(|(p, _)| *p == place).map(|(_, n)| n.as_str());
        let (place, of) = match accessor.kind {
            CONSTRUCTOR => (0, Some(&signature.return_type)),
            _ => (1, signature.params.first()),
        };
        let mut of = of.ok_or_else(bad)?.unwrap_modifiers();
        if let TypeSig::ByRef(inner) = of {
            of = inner.unwrap_modifiers();
        }
        let seen = match said(place) {
            Some(full) => self.loader.registry.find_type_by_name(full.split(',').next().unwrap_or(full).trim()),
            None => self.loader.assembly_opt(assembly).and_then(|a| self.loader.resolve_type_sig(a, of)),
        };
        let seen = seen.ok_or_else(bad)?;
        let owner = self.loader.registry.ty(seen).generic_definition.unwrap_or(seen);
        // The construction the receiver is of says what the class's own
        // parameters are.
        let on = args.first().filter(|_| accessor.kind != CONSTRUCTOR).and_then(|v| v.as_handle()).and_then(|h| self.type_of(h)).unwrap_or(seen);
        let construction = self.loader.registry.base_chain(on).find(|t| self.loader.registry.ty(*t).generic_definition == Some(owner));

        match accessor.kind {
            CONSTRUCTOR | METHOD | STATIC_METHOD => {
                let skipped = (accessor.kind != CONSTRUCTOR) as usize;
                let wanted = if accessor.kind == CONSTRUCTOR { ".ctor" } else { name.as_str() };
                let own = self.loader.registry.ty(owner).methods.clone();
                let target = own.into_iter().find(|m| {
                    let candidate = self.loader.registry.method(*m);
                    candidate.name == wanted
                        && candidate.is_static() == (accessor.kind == STATIC_METHOD)
                        && candidate.signature.params.len() + skipped == signature.params.len()
                        && candidate.signature.generic_param_count as usize == type_args.len()
                        && candidate.signature.params.iter().zip(&signature.params[skipped..]).enumerate().all(|(n, (theirs, ours))| {
                            said(n + skipped + 1).is_some() || self.same_shape(candidate.assembly, theirs, assembly, ours)
                        })
                });
                let Some(mut target) = target else {
                    let of = self.loader.registry.ty(owner).full_name();
                    return Err(ExecutionError::exception(ClrExceptionKind::MissingMethod, format!("Method not found: '{of}.{wanted}'.")));
                };
                if !type_args.is_empty() {
                    target = self.loader.instantiate_method(target, &type_args);
                }
                match accessor.kind {
                    METHOD => self.invoke_in_construction(target, args.to_vec(), construction),
                    STATIC_METHOD => self.invoke_in_construction(target, args[1..].to_vec(), construction),
                    _ => {
                        self.ensure_cctor(seen)?;
                        let value = self.loader.registry.ty(owner).kind.is_value_like();
                        let object = match value {
                            true => {
                                let zero = self.zero_of(seen);
                                self.box_value(seen, zero)
                            }
                            false => self.alloc_object(seen),
                        };
                        let this = if value { Value::Ref(ByRef::Boxed { object }) } else { Value::Obj(object) };
                        let mut all = Vec::with_capacity(args.len() + 1);
                        all.push(this);
                        all.extend(args.iter().cloned());
                        self.with_roots(&[Value::Obj(object)], |i| i.invoke_in_construction(target, all, construction))?;
                        match value {
                            true => self.load_indirect(ByRef::Boxed { object }).map(Some),
                            false => Ok(Some(Value::Obj(object))),
                        }
                    }
                }
            }
            FIELD | STATIC_FIELD => {
                let ty = self.loader.registry.ty(owner);
                let fields = if accessor.kind == FIELD { &ty.instance_fields } else { &ty.static_fields };
                let field: Option<FieldId> = fields.iter().copied().find(|f| self.loader.registry.field(*f).name == name);
                let Some(field) = field else {
                    return Err(ExecutionError::exception(ClrExceptionKind::MissingField, format!("Field not found: '{}.{name}'.", ty.full_name())));
                };
                if accessor.kind == STATIC_FIELD {
                    let field = construction.and_then(|c| self.own_static(c, &name)).unwrap_or(field);
                    self.ensure_cctor(construction.unwrap_or(owner))?;
                    let type_id = self.loader.registry.field(field).declaring_type;
                    return Ok(Some(Value::Ref(ByRef::Static { type_id, slot: field.0 })));
                }
                let slot = self.field_slot(owner, field).ok_or_else(bad)? as u32;
                let place = match args.first() {
                    Some(Value::Ref(base)) => ByRef::StructField { base: Box::new(base.clone()), slot },
                    Some(Value::Obj(object)) if !object.is_null() => ByRef::Field { object: *object, slot },
                    _ => return Err(ExecutionError::null_reference()),
                };
                Ok(Some(Value::Ref(place)))
            }
            _ => Err(bad()),
        }
    }

    fn own_static(&self, construction: TypeId, name: &str) -> Option<FieldId> {
        self.loader.registry.ty(construction).static_fields.iter().copied().find(|f| self.loader.registry.field(*f).name == name)
    }

    /// Whether two parameters are of one type. What names a type parameter
    /// passes: its declaration has another one's number.
    fn same_shape(&self, their_assembly: AssemblyId, theirs: &TypeSig, our_assembly: AssemblyId, ours: &TypeSig) -> bool {
        let (theirs, ours) = (theirs.unwrap_modifiers(), ours.unwrap_modifiers());
        if crate::loader::mentions_generic_parameter(theirs) || crate::loader::mentions_generic_parameter(ours) {
            return true;
        }
        match (theirs, ours) {
            (TypeSig::ByRef(a), TypeSig::ByRef(b)) => self.same_shape(their_assembly, a, our_assembly, b),
            (TypeSig::ByRef(_), _) | (_, TypeSig::ByRef(_)) => false,
            _ => {
                let of = |assembly, sig| self.loader.assembly_opt(assembly).and_then(|a| self.loader.resolve_type_sig(a, sig));
                of(their_assembly, theirs) == of(our_assembly, ours)
            }
        }
    }
}

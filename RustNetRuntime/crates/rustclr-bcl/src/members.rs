//! What reflection says of the types written in Rust.
//!
//! `typeof(string)` has no metadata here, so `GetMethod("StartsWith", ...)`
//! had nothing to go by: whether it is static, or what it returns. A table made
//! from .NET itself (`members/`) says so, for the types programs reflect over.
//! A type's part of it is read when reflection first asks, and only the members
//! RustBCL has are listed.

use crate::prelude::*;
use rustclr_core::{FrameworkMember, FrameworkParameter, Interpreter, MethodId, TypeId};

/// Left out for a board, with the rest of what a board does not need.
#[cfg(feature = "net11")]
static TABLE: &str = include_str!("../members/members.txt");
#[cfg(not(feature = "net11"))]
static TABLE: &str = "";

/// `Name asv` a line, by name.
#[cfg(feature = "net11")]
static SHAPES: &str = include_str!("../members/shapes.txt");
#[cfg(not(feature = "net11"))]
static SHAPES: &str = "";

/// Whether .NET's type of this name is abstract, sealed or a struct, as the
/// letters `a`, `s` and `v`: natives may hold one as another kind.
pub(crate) fn shape(owner: &str) -> Option<&'static str> {
    let (mut from, mut to) = (0, SHAPES.len());
    while from < to {
        let middle = from + (to - from) / 2;
        let start = SHAPES[..middle].rfind('\n').map_or(0, |n| n + 1).max(from);
        let end = SHAPES[start..].find('\n').map_or(SHAPES.len(), |n| start + n + 1);
        let (name, flags) = SHAPES[start..end].trim_end_matches(['\r', '\n']).split_once(' ')?;
        match name.cmp(owner) {
            core::cmp::Ordering::Equal => return Some(flags),
            core::cmp::Ordering::Less => from = end,
            core::cmp::Ordering::Greater => to = start,
        }
    }
    None
}

/// Describes a type and what it derives from.
pub(crate) fn describe(i: &mut Interpreter, id: TypeId) {
    let chain: Vec<TypeId> = i.loader.registry.base_chain(id).collect();
    for t in chain {
        let ty = i.loader.registry.ty(t);
        if i.loader.framework_members(t).is_none() && ty.methods.is_empty() && i.loader.is_framework_type(t) {
            describe_one(i, t);
        }
    }
}

fn describe_one(i: &mut Interpreter, t: TypeId) {
    let ty = i.loader.registry.ty(t);
    let (mut args, parameters) = (ty.generic_args.clone(), ty.generic_param_count);
    if args.is_empty() {
        // The open definition's members are written in its own parameters.
        args = (0..parameters).map(|n| i.loader.type_parameter_of(t, n)).collect();
    }
    let owner = i.loader.registry.ty(i.loader.registry.ty(t).generic_definition.unwrap_or(t)).full_name();
    let Some(start) = section(&owner) else { return };
    let mut members = Vec::new();
    for line in TABLE[start..].lines().take_while(|l| !l.starts_with('@')) {
        member(i, &owner, line, &args, &mut members);
    }
    i.loader.describe_framework_type(t, members);
}

/// The method reflection lists for `method` of `of`. Code that calls
/// `Enumerable.Any<int>` or `string.StartsWith` names it with an entry of its
/// own, and an entry is what tells two methods apart: a query translator looks
/// for the `StartsWith` that `GetMethod` found.
pub(crate) fn the_one(i: &mut Interpreter, method: MethodId, of: TypeId) -> MethodId {
    let open = i.loader.definition_of(method);
    let listed = if i.loader.is_described(open) { open } else { listed_as(i, open, of).unwrap_or(open) };
    let arguments = i.loader.instantiation_arguments(method);
    if arguments.is_empty() { listed } else { i.loader.instantiate_method(listed, &arguments) }
}

/// `ICollection<Foo>.Add(Foo)` as `ICollection<T>.Add(T)`. A construction's
/// members are described in its own types, and a body is found by what the
/// definition calls them.
pub(crate) fn as_defined(i: &mut Interpreter, method: MethodId) -> MethodId {
    let open = i.loader.definition_of(method);
    let of = i.loader.registry.method(open).declaring_type;
    let Some(definition) = i.loader.registry.ty(of).generic_definition.filter(|_| i.loader.is_described(open)) else { return method };
    let Some(at) = i.loader.framework_members(of).and_then(|all| all.iter().position(|m| *m == open)) else { return method };
    describe(i, definition);
    let Some(defined) = i.loader.framework_members(definition).and_then(|all| all.get(at)).copied() else { return method };
    let arguments = i.loader.instantiation_arguments(method);
    if arguments.is_empty() { defined } else { i.loader.instantiate_method(defined, &arguments) }
}

fn listed_as(i: &mut Interpreter, method: MethodId, of: TypeId) -> Option<MethodId> {
    let owner = i.loader.registry.method(method).declaring_type;
    if !i.loader.is_framework_type(owner) || !i.loader.registry.ty(owner).methods.is_empty() {
        return None;
    }
    describe(i, of);
    let wanted = i.loader.registry.method(method).clone();
    let alike = |i: &Interpreter, m: &MethodId| {
        let m = i.loader.registry.method(*m);
        m.name == wanted.name
            && m.signature.has_this == wanted.signature.has_this
            && m.signature.generic_param_count == wanted.signature.generic_param_count
            && m.signature.params.len() == wanted.signature.params.len()
    };
    let chain: Vec<TypeId> = i.loader.registry.base_chain(of).collect();
    for t in chain {
        let found: Vec<MethodId> = i.loader.framework_members(t).unwrap_or_default().iter().copied().filter(|m| alike(i, m)).collect();
        if found.len() < 2 {
            if found.is_empty() {
                continue;
            }
            return found.first().copied();
        }
        let class = i.loader.registry.ty(t).generic_args.clone();
        let types = parameter_types(i, method, &class);
        return found.into_iter().find(|m| parameter_types(i, *m, &class) == types);
    }
    None
}

fn parameter_types(i: &mut Interpreter, method: MethodId, class: &[TypeId]) -> Option<Vec<TypeId>> {
    let info = i.loader.registry.method(method);
    let (from, sig) = (info.assembly, info.signature.clone());
    let own: Vec<TypeId> = (0..sig.generic_param_count).map(|n| i.loader.method_parameter_of(MethodId::INVALID, n)).collect();
    // `op_Implicit` differs in what it makes alone.
    sig.params.iter().chain([&sig.return_type]).map(|p| i.loader.reflect_type_sig_with(from, p, class, &own)).collect()
}

/// Where the lines of a type begin.
fn section(owner: &str) -> Option<usize> {
    // A checkout on Windows may have put `\r\n` at the ends of the lines.
    let mut at = 0;
    for line in TABLE.split_inclusive('\n') {
        at += line.len();
        if line.strip_prefix('@').is_some_and(|name| name.trim_end() == owner) {
            return Some(at);
        }
    }
    None
}

/// `+Concat(str0:string;str1:string)string`, `.wCapacity()int`,
/// `new(capacity:int)`: `members/Program.cs` has the whole notation.
fn member(i: &mut Interpreter, owner: &str, line: &str, args: &[TypeId], out: &mut Vec<FrameworkMember>) {
    let instance = !line.starts_with('+');
    let line = line.trim_start_matches('+');
    let (Some(open), Some(close)) = (line.find('('), line.rfind(')')) else { return };
    let (name, listed, returned) = (&line[..open], &line[open + 1..close], &line[close + 1..]);
    let (name, generic) = match name.split_once('<') {
        Some((name, names)) => (name, names.trim_end_matches('>').split(',').map(String::from).collect()),
        None => (name, Vec::new()),
    };
    let mut spelled = Vec::new();
    let mut params = Vec::new();
    for p in listed.split(';').filter(|p| !p.is_empty()) {
        let (called, p) = p.split_once(':').unwrap_or(("", p));
        let (of, default) = match p.split_once('=') {
            Some((of, text)) => (of, Some(text)),
            None => (p, None),
        };
        let Some(ty) = find(i, of, args) else { return };
        spelled.push(of);
        params.push(FrameworkParameter { name: called.trim_start_matches('*').into(), ty, is_params: called.starts_with('*'), default: default.and_then(constant) });
    }
    let void = i.loader.core().void;
    let interface = i.loader.registry.find_type_by_name(owner).is_some_and(|t| i.loader.registry.ty(t).kind == rustclr_core::TypeKind::Interface);
    let make = |i: &mut Interpreter, name: String, spelled: &[&str], params: Vec<FrameworkParameter>, returns: TypeId, property: Option<String>| {
        let key = match binding(i, owner, &name, spelled) {
            Some(key) => key,
            // Its implementers answer for an interface's.
            None if interface => format!("{owner}::{name}/{}", spelled.len()),
            None => {
                // Written in C#, then.
                let open = i.loader.registry.find_type_by_name(owner)?;
                let own: Vec<TypeId> = (0..generic.len() as u32).map(|n| i.loader.method_parameter_of(MethodId::INVALID, n)).collect();
                let types: Vec<TypeId> = params.iter().map(|p| p.ty).collect();
                i.loader.stand_in_for(open, &name, instance, &types, Some(returns), args, &own)?;
                format!("{owner}::{name}/{}", spelled.len())
            }
        };
        Some(FrameworkMember { name, params, returns, instance, generic: generic.clone(), key, property })
    };
    if name == "new" {
        out.extend(make(i, ".ctor".into(), &spelled, params, void, None));
        return;
    }
    let Some(returns) = find(i, returned, args) else { return };
    let Some(property) = name.strip_prefix('.') else {
        out.extend(make(i, name.into(), &spelled, params, returns, None));
        return;
    };
    let (property, writable) = match property.strip_prefix('w') {
        Some(p) => (p, true),
        None => (property, false),
    };
    let Some(getter) = make(i, format!("get_{property}"), &spelled, params.clone(), returns, Some(property.into())) else { return };
    out.push(getter);
    if writable {
        spelled.push(returned);
        params.push(FrameworkParameter { name: "value".into(), ty: returns, is_params: false, default: None });
        out.extend(make(i, format!("set_{property}"), &spelled, params, void, Some(property.into())));
    }
}

/// The rows of the table nothing here answers for, each after its type. For
/// `examples/missing_members.rs`.
#[doc(hidden)]
pub fn missing(i: &mut Interpreter) -> (usize, Vec<(&'static str, &'static str)>) {
    let (mut owner, mut args, mut there, mut count, mut out) = ("", Vec::new(), false, 0, Vec::new());
    for line in TABLE.lines() {
        if let Some(name) = line.strip_prefix('@') {
            owner = name.trim_end();
            let open = i.loader.type_or_offer(owner).ok().flatten();
            let parameters = open.map_or(0, |t| i.loader.registry.ty(t).generic_param_count);
            args = open.map(|t| (0..parameters).map(|n| i.loader.type_parameter_of(t, n)).collect()).unwrap_or_default();
            // One written in C# whole has its members, and an interface has
            // its implementers'.
            there = open.is_none_or(|t| !i.loader.registry.ty(t).methods.is_empty() || i.loader.registry.ty(t).kind == rustclr_core::TypeKind::Interface);
            continue;
        }
        count += 1;
        let mut found = Vec::new();
        if !there {
            member(i, owner, line, &args, &mut found);
            if found.len() < if line.trim_start_matches('+').starts_with(".w") { 2 } else { 1 } {
                out.push((owner, line));
            }
        }
    }
    (count, out)
}

/// A default value the way metadata keeps one: its element type and its bytes.
fn constant(text: &str) -> Option<(u8, Vec<u8>)> {
    use rustclr_core::metadata::signature::element_type as et;
    Some(match text.as_bytes() {
        b"n" => (et::CLASS, vec![0; 4]),
        b"b0" => (et::BOOLEAN, vec![0]),
        b"b1" => (et::BOOLEAN, vec![1]),
        [b'c', ..] => (et::CHAR, text[1..].parse::<u16>().ok()?.to_le_bytes().into()),
        [b's', ..] => (et::STRING, text[1..].encode_utf16().flat_map(u16::to_le_bytes).collect()),
        _ => match text.parse::<i32>() {
            Ok(n) => (et::I4, n.to_le_bytes().into()),
            Err(_) => (et::I8, text.parse::<i64>().ok()?.to_le_bytes().into()),
        },
    })
}

/// The key of the native that answers, the way a call finds it: by the types,
/// then by how many there are. A delegate's `Invoke` needs none.
fn binding(i: &Interpreter, owner: &str, name: &str, spelled: &[&str]) -> Option<String> {
    let typed = |other: &dyn Fn(&str) -> String| -> String {
        let all: Vec<String> = spelled.iter().map(|p| if p.starts_with("System.") { other(p) } else { (*p).into() }).collect();
        format!("{owner}::{name}({})", all.join(","))
    };
    let counted = format!("{owner}::{name}/{}", spelled.len());
    if name == "Invoke" && i.loader.registry.find_type_by_name(owner).is_some_and(|t| i.loader.registry.ty(t).kind == rustclr_core::TypeKind::Delegate) {
        return Some(counted);
    }
    [typed(&|_| "object".into()), typed(&|p| p.split('<').next().unwrap_or(p).into()), counted]
        .into_iter()
        .find(|key| i.native(key).is_some())
}

/// The type a spelling names; none if it is not there.
fn find(i: &mut Interpreter, spelled: &str, args: &[TypeId]) -> Option<TypeId> {
    if let Some(of) = spelled.strip_suffix('&') {
        let of = find(i, of, args)?;
        return Some(i.loader.by_ref_type_of(of));
    }
    if let Some(element) = spelled.strip_suffix("[]") {
        let element = find(i, element, args)?;
        return Some(i.loader.array_type_of(element));
    }
    if let Some(n) = spelled.strip_prefix("!!") {
        // Of the method being described, which is not there yet.
        return Some(i.loader.method_parameter_of(MethodId::INVALID, n.parse().ok()?));
    }
    if let Some(n) = spelled.strip_prefix('!') {
        return args.get(n.parse::<usize>().ok()?).copied();
    }
    if let Some((open, inside)) = spelled.split_once('<') {
        let open = i.loader.registry.find_type_by_name(open)?;
        let mut closed = Vec::new();
        for argument in split(inside.strip_suffix('>')?) {
            closed.push(find(i, argument, args)?);
        }
        return Some(i.loader.construct_generic(open, &closed));
    }
    let full = match spelled {
        "object" => "System.Object",
        "string" => "System.String",
        "void" => "System.Void",
        "bool" => "System.Boolean",
        "char" => "System.Char",
        "sbyte" => "System.SByte",
        "byte" => "System.Byte",
        "short" => "System.Int16",
        "ushort" => "System.UInt16",
        "int" => "System.Int32",
        "uint" => "System.UInt32",
        "long" => "System.Int64",
        "ulong" => "System.UInt64",
        "float" => "System.Single",
        "double" => "System.Double",
        other => other,
    };
    i.loader.registry.find_type_by_name(full)
}

/// Splits at the commas that are not inside another type's arguments.
fn split(list: &str) -> Vec<&str> {
    let (mut depth, mut from, mut out) = (0, 0, Vec::new());
    for (at, c) in list.char_indices() {
        match c {
            '<' => depth += 1,
            '>' => depth -= 1,
            ',' if depth == 0 => {
                out.push(&list[from..at]);
                from = at + 1;
            }
            _ => {}
        }
    }
    out.push(&list[from..]);
    out
}

/// The methods `GetMethods(flags)` gives: a type's own, then what it inherits
/// and does not override.
pub(crate) fn methods_of(i: &mut Interpreter, id: TypeId, flags: i32) -> Vec<MethodId> {
    const IGNORE_CASE: i32 = 1;
    const DECLARED_ONLY: i32 = 2;
    const FLATTEN: i32 = 64;
    debug_assert!(flags & !IGNORE_CASE != 0);
    describe(i, id);
    let chain: Vec<TypeId> = i.loader.registry.base_chain(id).collect();
    let mut found: Vec<MethodId> = Vec::new();
    for (level, t) in chain.into_iter().enumerate() {
        if level > 0 && flags & DECLARED_ONLY != 0 {
            break;
        }
        for m in crate::reflection::declared_methods(i, t, false) {
            let info = i.loader.registry.method(m);
            let access = info.flags & 0x7;
            let visible = if access == 6 { 16 } else { 32 };
            let binding = if info.is_static() { 8 } else { 4 };
            if flags & visible == 0 || flags & binding == 0 || level > 0 && (access == 1 || info.is_static() && flags & FLATTEN == 0) {
                continue;
            }
            if level > 0 && !info.is_static() && overridden(i, m, &found) {
                continue;
            }
            found.push(m);
        }
    }
    found
}

/// ECMA-335 II.23.1.10.
const NEW_SLOT: u16 = 0x100;

/// Whether one of the methods found on a derived type takes this one's place.
fn overridden(i: &mut Interpreter, m: MethodId, found: &[MethodId]) -> bool {
    let info = i.loader.registry.method(m);
    let native = matches!(info.kind, rustclr_core::MethodKind::InternalCall);
    let same: Vec<MethodId> = found
        .iter()
        .copied()
        .filter(|f| {
            let other = i.loader.registry.method(*f);
            // One with a slot of its own hides nothing: `new virtual`, and an
            // override whose return type is more derived.
            let overrides = info.is_virtual() && other.is_virtual() && other.flags & NEW_SLOT == 0;
            (native || overrides) && other.name == info.name && other.signature.params.len() == info.signature.params.len()
        })
        .collect();
    if same.is_empty() {
        return false;
    }
    let wanted = param_types(i, m, &[]);
    same.into_iter().any(|f| param_types(i, f, &[]) == wanted)
}

/// The parameters' types; none for one that cannot be named.
fn param_types(i: &mut Interpreter, m: MethodId, closed: &[TypeId]) -> Vec<Option<TypeId>> {
    let info = i.loader.registry.method(m);
    let (assembly, params) = (info.assembly, info.signature.params.clone());
    params.iter().map(|p| i.loader.reflect_type_sig_in(assembly, p, closed)).collect()
}

/// The method of that name for arguments of these types, and with so many type
/// parameters if that is asked.
pub(crate) fn method_for(i: &mut Interpreter, id: TypeId, name: &str, of_parameters: Option<i32>, types: Option<&[TypeId]>, flags: i32) -> Option<MethodId> {
    let ignore_case = flags & 1 != 0;
    let mut named = methods_of(i, id, flags);
    named.retain(|m| {
        let info = i.loader.registry.method(*m);
        (info.name == name || ignore_case && info.name.eq_ignore_ascii_case(name))
            && of_parameters.is_none_or(|n| info.signature.generic_param_count as i64 == n as i64)
    });
    match types {
        Some(types) => best_fit(i, id, &named, types),
        None => named.first().copied(),
    }
}

/// The candidate whose parameters are these types, else the closest one they
/// could be passed to: what .NET's default binder chooses. Between two of which
/// neither is closer it is the first, where .NET finds the call ambiguous.
pub(crate) fn best_fit(i: &mut Interpreter, id: TypeId, candidates: &[MethodId], types: &[TypeId]) -> Option<MethodId> {
    let closed = i.loader.registry.ty(id).generic_args.clone();
    // `T&` of a generic method is asked for by its place, with
    // `Type.MakeGenericMethodParameter(0).MakeByRefType()`.
    for &m in candidates {
        let info = i.loader.registry.method(m);
        if info.signature.generic_param_count > 0 && info.signature.params.len() == types.len() && parameter_types(i, m, &closed).is_some_and(|p| p[..types.len()] == *types) {
            return Some(m);
        }
    }
    let mut best: Option<(MethodId, Vec<Option<TypeId>>)> = None;
    for &m in candidates {
        if i.loader.registry.method(m).signature.params.len() != types.len() {
            continue;
        }
        let params = param_types(i, m, &closed);
        if params.iter().zip(types).all(|(p, t)| p.map_or(true, |p| p == *t)) {
            return Some(m);
        }
        if !params.iter().zip(types).all(|(p, t)| p.map_or(true, |p| takes(i, p, *t))) {
            continue;
        }
        let closer = best.as_ref().is_none_or(|(_, held)| {
            let mut strictly = false;
            params.iter().zip(held).all(|(new, old)| match (new, old) {
                (Some(new), Some(old)) if new != old => {
                    strictly = true;
                    takes(i, *old, *new)
                }
                _ => true,
            }) && strictly
        });
        if closer {
            best = Some((m, params));
        }
    }
    best.map(|(m, _)| m)
}

/// Whether the default binder passes a `from` where a `to` is wanted: what can
/// be assigned to it, and the numbers that widen.
fn takes(i: &mut Interpreter, to: TypeId, from: TypeId) -> bool {
    use rustclr_core::types::Primitive::*;
    if i.loader.reflect_assignable(to, from) {
        return true;
    }
    let kind = |t: TypeId| i.loader.registry.ty(t).primitive;
    let (Some(from), Some(to)) = (kind(from), kind(to)) else { return false };
    match from {
        Char => matches!(to, UInt16 | Int32 | UInt32 | Int64 | UInt64 | Single | Double),
        Byte => matches!(to, Char | Int16 | UInt16 | Int32 | UInt32 | Int64 | UInt64 | Single | Double),
        SByte => matches!(to, Int16 | Int32 | Int64 | Single | Double),
        Int16 => matches!(to, Int32 | Int64 | Single | Double),
        UInt16 => matches!(to, Int32 | UInt32 | Int64 | UInt64 | Single | Double),
        Int32 => matches!(to, Int64 | Single | Double),
        UInt32 => matches!(to, Int64 | UInt64 | Single | Double),
        Int64 | UInt64 => matches!(to, Single | Double),
        Single => to == Double,
        _ => false,
    }
}

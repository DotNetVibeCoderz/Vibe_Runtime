//! What the library assemblies (`managed/library`) call that neither a native
//! nor the C# of `RustBCL.Members` answers, and who calls it.
//!
//! `cargo run --example library_needs [assembly...]`. A member the interpreter
//! answers itself (`Exception.Message`, a delegate's `Invoke`) is listed too:
//! nothing but running it can tell.
use rustclr_core::metadata::TableId;
use rustclr_core::types::{MethodKind, TypeKind};
use rustclr_core::{decode_all, CaptureHost, Interpreter};
use std::collections::{BTreeMap, BTreeSet};

fn main() {
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    let only: Vec<String> = std::env::args().skip(1).collect();
    interp.loader.load_library().expect("the library loads");
    let mut called: BTreeMap<rustclr_core::MethodId, BTreeSet<String>> = BTreeMap::new();
    let mut unbound: BTreeMap<String, BTreeSet<String>> = BTreeMap::new();
    for method in interp.loader.registry.iter_methods() {
        let Some(assembly) = interp.loader.assembly_opt(method.assembly) else { continue };
        if assembly.name.starts_with("RustBCL.") && assembly.name != "RustBCL.CoreLib" || !only.is_empty() && !only.contains(&assembly.name) {
            continue;
        }
        let MethodKind::Il(body) = &method.kind else { continue };
        let Ok(instructions) = decode_all(&body.il) else { continue };
        let owner = interp.loader.registry.ty(method.declaring_type).full_name();
        let by = format!("{owner}::{}", method.name);
        for token in instructions.iter().filter_map(|i| i.operand.as_token()) {
            if let Some(m) = interp.loader.resolve_method_token(assembly, token) {
                called.entry(m).or_default().insert(by.clone());
            } else if token.table() == Some(TableId::MemberRef) {
                if let Some(name) = assembly.unresolved_members.get(&token.row()) {
                    unbound.entry(name.clone()).or_default().insert(by.clone());
                }
            }
        }
    }
    let show = |by: &BTreeSet<String>| {
        let some: Vec<&str> = by.iter().take(4).map(String::as_str).collect();
        format!("{}  <- {}", by.len(), some.join(", "))
    };
    for (name, by) in &unbound {
        println!("REF {name}  {}", show(by));
    }
    let mut missing: BTreeMap<String, BTreeSet<String>> = BTreeMap::new();
    for (m, by) in called {
        let info = interp.loader.registry.method(m);
        let declaring = info.declaring_type;
        if !matches!(info.kind, MethodKind::InternalCall) || interp.loader.registry.ty(declaring).kind == TypeKind::Interface {
            continue;
        }
        let (name, delegate) = (info.qualified_name.clone(), {
            let r = &interp.loader.registry;
            let is = |n: &str| r.base_chain(declaring).any(|t| r.ty(t).full_name() == n);
            matches!(info.name.as_str(), "Invoke" | ".ctor") && is("System.Delegate") || info.name == ".ctor" && is("System.Attribute")
        });
        if delegate || interp.loader.native_keys(m).iter().any(|k| interp.has_native(k)) || interp.loader.stand_in(m).is_some() {
            continue;
        }
        missing.entry(name).or_default().extend(by);
    }
    for (name, by) in &missing {
        println!("BCL {name}  {}", show(by));
    }
}

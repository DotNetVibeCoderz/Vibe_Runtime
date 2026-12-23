//! Lists the types whose members are natives, for `members/`: those have no
//! metadata of their own. `cargo run --example native_types > members/types.txt`
use std::collections::BTreeSet;

use rustclr_core::{CaptureHost, Interpreter};

fn main() {
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    let owners: BTreeSet<String> = interp.native_binding_keys().iter().filter_map(|k| Some(k.split_once("::")?.0.to_string())).collect();
    for owner in owners {
        let known = interp.loader.registry.find_type_by_name(&owner);
        if known.is_some_and(|t| interp.loader.registry.ty(t).methods.is_empty()) {
            println!("{owner}");
        }
    }
}

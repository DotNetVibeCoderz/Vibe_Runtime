//! Lists the members .NET's framework types have that nothing here answers for:
//! `cargo run --example missing_members [Type...]`. A member of a type whose
//! members are natives needs one, or a stand-in in managed/RustBCL.Members.
use std::collections::BTreeMap;

use rustclr_core::{CaptureHost, Interpreter};

fn main() {
    let wanted: Vec<String> = std::env::args().skip(1).collect();
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    let (count, rows) = rustclr_bcl::members::missing(&mut interp);
    let mut missing: BTreeMap<&str, Vec<&str>> = BTreeMap::new();
    for (owner, row) in &rows {
        missing.entry(owner).or_default().push(row);
    }
    let all = wanted.iter().any(|w| w == "all");
    for (owner, rows) in &missing {
        if wanted.is_empty() {
            println!("{:4} {owner}", rows.len());
        } else if all || wanted.iter().any(|w| w == owner) {
            println!("@{owner}");
            for row in rows {
                println!("  {row}");
            }
        }
    }
    eprintln!("{count} members, {} without a native or a stand-in", rows.len());
}

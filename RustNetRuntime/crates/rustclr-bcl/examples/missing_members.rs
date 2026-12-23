//! Lists the members .NET's framework types have that nothing here answers for:
//! `cargo run --example missing_members [Type...]`. A member of a type whose
//! members are natives needs one, by its arity or by its parameters.
use std::collections::BTreeMap;

use rustclr_core::{CaptureHost, Interpreter};

/// Splits at the commas (or semicolons) that are in no bracket.
fn parts(text: &str, at: char) -> Vec<&str> {
    let (mut depth, mut from, mut out) = (0, 0, Vec::new());
    for (i, c) in text.char_indices() {
        match c {
            '<' | '(' | '[' => depth += 1,
            '>' | ')' | ']' => depth -= 1,
            c if c == at && depth == 0 => {
                out.push(&text[from..i]);
                from = i + 1;
            }
            _ => {}
        }
    }
    if from < text.len() {
        out.push(&text[from..]);
    }
    out
}

fn main() {
    let wanted: Vec<String> = std::env::args().skip(1).collect();
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    let table = include_str!("../members/members.txt");
    let mut owner = "";
    let mut missing: BTreeMap<&str, Vec<&str>> = BTreeMap::new();
    let mut count = (0, 0);
    for row in table.lines() {
        if let Some(name) = row.strip_prefix('@') {
            owner = name.split(['<', ':', ' ']).next().unwrap_or(name);
            continue;
        }
        let line = row.trim_start_matches(['+', '-', '~']);
        let (names, rest): (Vec<String>, &str) = match (line.split_once('('), line.strip_prefix('.')) {
            (Some((name, rest)), Some(_)) => (vec![format!("get_{}", &name[1..])], rest),
            (Some((name, rest)), None) if name == "new" => (vec![".ctor".into()], rest),
            (Some((name, rest)), None) => (vec![name.split('<').next().unwrap_or(name).into()], rest),
            _ => continue,
        };
        let params: Vec<&str> = match rest.rfind(')') {
            Some(end) => parts(&rest[..end], ';').iter().map(|p| p.split_once(':').map_or(*p, |x| x.1).split('=').next().unwrap()).collect(),
            None => continue,
        };
        count.0 += 1;
        let found = names.iter().any(|name| {
            let bare = format!("{owner}::{name}");
            interp.native(&format!("{bare}/{}", params.len())).is_some() || interp.native(&format!("{bare}({})", params.join(","))).is_some()
        });
        if !found {
            count.1 += 1;
            missing.entry(owner).or_default().push(row);
        }
    }
    for (owner, rows) in &missing {
        if wanted.is_empty() {
            println!("{:4} {owner}", rows.len());
        } else if wanted.iter().any(|w| w == owner) {
            println!("@{owner}");
            for row in rows {
                println!("  {row}");
            }
        }
    }
    eprintln!("{} members, {} without a native", count.0, count.1);
}

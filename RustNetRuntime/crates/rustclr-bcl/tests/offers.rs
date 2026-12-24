//! Every assembly on offer can be the first a program asks for.
//!
//! An offered assembly loads the others its types are *shaped* by (a base
//! class, an interface, the type of a struct field) before itself. Two that
//! are shaped by each other can not both come first: one of them would be read
//! with holes in its types, and which one depends on what a program happens to
//! name first. `Loader::circular_shapes` says where that happened.

#![cfg(feature = "library")]

use rustclr_core::{CaptureHost, Interpreter};

#[test]
fn no_two_offers_are_shaped_by_each_other() {
    const THREADS: usize = 4;
    let found: Vec<String> = std::thread::scope(|scope| {
        let workers: Vec<_> = (0..THREADS)
            .map(|first| {
                std::thread::Builder::new()
                    .stack_size(16 << 20)
                    .spawn_scoped(scope, move || {
                        let mut circles = Vec::new();
                        for n in (first..).step_by(THREADS) {
                            let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
                            rustclr_bcl::install(&mut interp);
                            match interp.loader.load_offer(n) {
                                Ok(true) => circles.append(&mut interp.loader.circular_shapes),
                                Ok(false) => break,
                                Err(e) => circles.push(format!("offer {n}: {e}")),
                            }
                        }
                        circles
                    })
                    .expect("a thread")
            })
            .collect();
        workers.into_iter().flat_map(|w| w.join().expect("no panic")).collect()
    });
    assert!(found.is_empty(), "{} circles:\n{}", found.len(), found.join("\n"));
}

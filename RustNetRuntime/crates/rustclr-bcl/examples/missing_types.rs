//! Which of the types named on standard input (the first word of a line) this
//! runtime does not have: `cargo run --example missing_types < types`.
use rustclr_core::{CaptureHost, Interpreter};

fn main() {
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    for line in std::io::stdin().lines().map_while(Result::ok) {
        let name = line.split(' ').next().unwrap_or(&line);
        if !matches!(interp.loader.type_or_offer(name), Ok(Some(_))) {
            println!("{line}");
        }
    }
}

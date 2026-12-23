//! Every type this runtime supplies itself, natively or in the C# of
//! `managed/`: what `managed/dotnet/pack.py` leaves out of the library it takes
//! from .NET. `cargo run --example known_types > known.txt`.
use rustclr_core::{CaptureHost, Interpreter};

fn main() {
    let mut interp = Interpreter::with_host(Box::new(CaptureHost::new()));
    rustclr_bcl::install(&mut interp);
    let mut names = interp.loader.known_type_names();
    names.sort();
    names.dedup();
    for name in names {
        println!("{name}");
    }
}

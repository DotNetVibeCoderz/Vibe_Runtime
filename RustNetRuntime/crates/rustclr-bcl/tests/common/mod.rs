//! What more than one of these test programs needs.

use rustclr_core::{AssemblyId, ExecResult, Interpreter};

/// Runs a program on a thread with room, as `rustnet` does. The conformance
/// program recurses a few hundred levels through delegates, and each is a frame
/// of the interpreter's loop: tens of kilobytes without optimisation.
pub fn run_with_room(interp: &mut Interpreter, program: AssemblyId) -> ExecResult<i32> {
    std::thread::scope(|scope| {
        let run = std::thread::Builder::new().stack_size(64 << 20).spawn_scoped(scope, || interp.run_entry_point(program));
        match run.expect("a thread").join() {
            Ok(outcome) => outcome,
            Err(panic) => std::panic::resume_unwind(panic),
        }
    })
}

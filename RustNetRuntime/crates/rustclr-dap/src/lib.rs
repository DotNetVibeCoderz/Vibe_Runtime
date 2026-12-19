//! A Debug Adapter Protocol server over RustCLR's debugger hook
//! ([`rustclr_core::debug::Debugger`]), independent of how the bytes travel.
//!
//! `rustnet debug --dap` speaks it over stdin/stdout; an embedder without a
//! console (Buitenzorg's clrhost) speaks it over a TCP connection. The
//! transport is two small traits: a [`Source`] of framed requests and a
//! [`Sink`] for framed replies. Without `std` it needs `alloc` and
//! `rustclr-thread`'s locks (installed hooks), nothing else.
//!
//! **Pause.** The interpreter asks [`Debugger::pause_requested`] before each
//! instruction; the adapter answers "a request is waiting" from
//! [`Source::waiting`], stops there, answers what came, and stops for real
//! (an editor-visible `stopped` event) only when it was `pause`.
//!
//! [`Debugger::pause_requested`]: rustclr_core::debug::Debugger::pause_requested

#![cfg_attr(not(feature = "std"), no_std)]

extern crate alloc;

mod adapter;
pub mod expr;
pub mod json;

pub use adapter::{Adapter, Framer, SharedWire, Sink, Source, SourceMap, Wire};

//! A buffer of machine code with labels, shared by every backend.
//!
//! Only two things about a branch differ between machines: how far it reaches
//! and where the displacement goes. Both are the backend's, passed to
//! [`Code::resolve`]; everything else about emitting one is here.

#[allow(unused_imports)]
use crate::prelude::*;
use crate::CompileError;

/// Somewhere a branch can go.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub enum Label {
    /// The method's first byte.
    Start,
    /// The code of the instruction at an IL offset.
    Il(u32),
    /// The stub that says what went wrong, in a protected region -- see
    /// [`crate::eh::Regions::pads`] -- and at which position, and goes on to
    /// [`Label::Raise`] there.
    Trap(i64, u32, u32),
    /// Where a region's stubs meet: it makes the exception, and goes on to
    /// [`Label::Leave`].
    Raise(u32),
    /// The way out of a method that found no room to run.
    Deep,
    /// Where an instruction in a region goes when a trap has been recorded: out
    /// of the method, or to the region's landing pad.
    Leave(u32),
    /// A place inside one instruction's expansion.
    Local(u32),
}

/// Machine code under construction.
#[derive(Default)]
pub struct Code {
    pub bytes: Vec<u8>,
    labels: HashMap<Label, usize>,
    /// Where a displacement goes, what it leads to, and the backend's own name
    /// for how it is encoded.
    fixups: Vec<(usize, Label, u8)>,
    locals: u32,
}

impl Code {
    pub fn byte(&mut self, b: u8) {
        self.bytes.push(b);
    }

    pub fn word(&mut self, w: u32) {
        self.bytes.extend_from_slice(&w.to_le_bytes());
    }

    /// A label nothing else has.
    pub fn fresh(&mut self) -> Label {
        self.locals += 1;
        Label::Local(self.locals)
    }

    /// Makes `label` mean the next byte emitted.
    pub fn bind(&mut self, label: Label) {
        self.labels.insert(label, self.bytes.len());
    }

    /// Notes that the displacement at the next byte leads to `label`.
    pub fn refer(&mut self, label: Label, kind: u8) {
        self.fixups.push((self.bytes.len(), label, kind));
    }

    /// Which trap stubs the code branches to.
    pub fn traps(&self) -> BTreeSet<(i64, u32, u32)> {
        self.fixups
            .iter()
            .filter_map(|(_, l, _)| if let Label::Trap(code, pad, at) = l { Some((*code, *pad, *at)) } else { None })
            .collect()
    }

    /// Whether anything branches to `label`.
    pub fn leads_to(&self, label: Label) -> bool {
        self.fixups.iter().any(|(_, l, _)| *l == label)
    }

    /// Fills in every branch: `patch` gets the code, where the displacement
    /// belongs, the distance from there to the target, and the kind.
    pub fn resolve(
        mut self,
        mut patch: impl FnMut(&mut [u8], usize, i64, u8) -> Result<(), CompileError>,
    ) -> Result<Vec<u8>, CompileError> {
        for (at, label, kind) in core::mem::take(&mut self.fixups) {
            let Some(&target) = self.labels.get(&label) else {
                return Err(CompileError::Unsupported(format!("a branch to {label:?}, which is not an instruction")));
            };
            patch(&mut self.bytes, at, target as i64 - at as i64, kind)?;
        }
        Ok(self.bytes)
    }
}

/// Reads one little-endian instruction word back, to patch it.
pub fn word_at(code: &[u8], at: usize) -> u32 {
    u32::from_le_bytes([code[at], code[at + 1], code[at + 2], code[at + 3]])
}

pub fn set_word(code: &mut [u8], at: usize, word: u32) {
    code[at..at + 4].copy_from_slice(&word.to_le_bytes());
}

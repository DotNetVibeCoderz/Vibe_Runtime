//! .NET's own library assemblies: `System.Xml`, `System.Data`,
//! `System.Text.Json` and the rest that is plain IL.
//!
//! `tools/dotnet-library` takes them from the runtime Microsoft publishes under
//! the MIT licence, leaves out every type this runtime has itself and the code
//! nothing public reaches, and writes one pack. A program that names a type of
//! theirs gets the assembly it is in, which then runs like the program's own.
//!
//! The pack is an index -- name, sizes and public types of each assembly --
//! followed by the assemblies, deflated. Only the index is read before one is
//! wanted, so the pack may as well be a file: [`offer_from`].

use alloc::string::String;
use alloc::sync::Arc;
use alloc::vec::Vec;
use rustclr_core::loader::LibraryReader;
use rustclr_core::Interpreter;

/// Reads `length` bytes of a pack from `offset`.
pub type PackReader = Arc<dyn Fn(usize, usize) -> Option<Vec<u8>> + Send + Sync>;

const MAGIC: &[u8] = b"RCLRLIB1";

/// The pack this build carries. See `tools/dotnet-library/README.md`.
#[cfg(managed_library)]
pub static PACK: &[u8] = include_bytes!(env!("RUSTBCL_LIBRARY_PACK"));

/// Offers the assemblies of the pack this build carries.
#[cfg(managed_library)]
pub fn offer(interp: &mut Interpreter) {
    let read: PackReader = Arc::new(|offset, length| PACK.get(offset..offset + length).map(<[u8]>::to_vec));
    assert!(offer_from(interp, read), "the library pack cannot be read");
}

/// Offers the assemblies of the pack `read` reads. False when it is not one.
pub fn offer_from(interp: &mut Interpreter, read: PackReader) -> bool {
    parse(interp, read).is_some()
}

fn parse(interp: &mut Interpreter, read: PackReader) -> Option<()> {
    let head = read(0, 12)?;
    if &head[..8] != MAGIC {
        return None;
    }
    let length = u32::from_le_bytes(head[8..12].try_into().ok()?) as usize;
    let index = read(12, length)?;
    let mut rest = index.as_slice();
    let mut offset = 12 + length;
    while !rest.is_empty() {
        let name = text(&mut rest)?;
        let size = number(&mut rest)?;
        let packed = number(&mut rest)?;
        let types = text(&mut rest)?;
        let from = read.clone();
        let at = offset;
        let open: LibraryReader = Arc::new(move || {
            let bytes = miniz_oxide::inflate::decompress_to_vec_with_limit(&from(at, packed)?, size).ok()?;
            (bytes.len() == size).then_some(bytes)
        });
        interp.loader.offer_library(name, types, open);
        offset += packed;
    }
    Some(())
}

fn number(rest: &mut &[u8]) -> Option<usize> {
    let (n, after) = rest.split_first_chunk::<4>()?;
    *rest = after;
    Some(u32::from_le_bytes(*n) as usize)
}

fn text(rest: &mut &[u8]) -> Option<String> {
    let length = number(rest)?;
    let (text, after) = rest.split_at_checked(length)?;
    *rest = after;
    String::from_utf8(text.to_vec()).ok()
}

//! Where the files of a program are.
//!
//! `Loader::load_from_file` reads a program, its `.deps.json` and the libraries
//! beside it, and `Assembly.Load("Name")` looks for one more. With `std` that
//! is the file system of the process; an operating system that hosts RustCLR
//! without `std` has files too, and says here how to reach them. A
//! microcontroller has none, and hands over bytes.

#[allow(unused_imports)]
use crate::prelude::*;

/// Files by their paths, `/` between the parts.
pub trait ProgramFiles: Send + Sync {
    fn read(&self, path: &str) -> Option<Vec<u8>>;

    /// Whether a file, not a folder, is at `path`.
    fn is_file(&self, path: &str) -> bool;

    /// `path` as `Assembly.Location` says it.
    fn full_path(&self, path: &str) -> String {
        path.into()
    }

    /// The file of the assembly `name` for a program in `folder`.
    fn find(&self, folder: &str, name: &str) -> Option<String> {
        ["dll", "exe"].iter().map(|extension| format!("{folder}/{name}.{extension}")).find(|path| self.is_file(path))
    }

    /// Whether `name`, which reads like a part of the framework, is a library
    /// the host has of its own.
    fn is_library(&self, name: &str) -> bool {
        let _ = name;
        false
    }

    /// `referrer` names an assembly that no file was found for. It may never
    /// be used, so this is no error yet.
    fn missing(&self, referrer: &str, name: &str) {
        let _ = (referrer, name);
    }
}

/// The file system of the process.
#[cfg(feature = "std")]
pub struct StdFiles;

#[cfg(feature = "std")]
impl ProgramFiles for StdFiles {
    fn read(&self, path: &str) -> Option<Vec<u8>> {
        std::fs::read(path).ok()
    }

    fn is_file(&self, path: &str) -> bool {
        std::path::Path::new(path).is_file()
    }

    /// Without what Windows puts before a canonical path.
    fn full_path(&self, path: &str) -> String {
        let whole = std::fs::canonicalize(path).unwrap_or_else(|_| path.into());
        let text = whole.to_string_lossy();
        text.strip_prefix("\\\\?\\").filter(|t| !t.starts_with("UNC")).unwrap_or(&text).to_string()
    }
}

/// The folder a file is in, and its name.
pub(crate) fn split(path: &str) -> (&str, &str) {
    match path.rfind(['/', '\\']) {
        Some(0) => ("/", &path[1..]),
        Some(at) => (&path[..at], &path[at + 1..]),
        None => (".", path),
    }
}

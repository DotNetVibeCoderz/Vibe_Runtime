//! Which file a library's name means, and where its functions are.
//!
//! A declaration says `e_sqlite3`; the file is `e_sqlite3.dll`,
//! `libe_sqlite3.so`, beside the program or in one of a package's folders for
//! this system. The rules are .NET's.

use alloc::collections::BTreeMap;
use alloc::format;
use alloc::string::{String, ToString};
use alloc::vec::Vec;

use crate::platform::Platform;
use rustclr_core::{AssemblyId, Interpreter};
use rustclr_thread::sync::Mutex;

/// The address of a function.
pub type Symbol = usize;

/// The libraries of the process by what they were opened as. They stay open,
/// as in .NET: a pointer or a function of one may be anywhere.
static OPEN: Mutex<BTreeMap<String, usize>> = Mutex::new(BTreeMap::new());

/// Why a file that is there did not open, by the name the program used.
static REFUSED: Mutex<BTreeMap<String, String>> = Mutex::new(BTreeMap::new());

/// What there is to say about a library that was not found.
pub fn why(name: &str) -> Option<String> {
    REFUSED.lock().unwrap_or_else(|e| e.into_inner()).get(name).cloned()
}

/// The names to try for `name`, in this order.
pub fn spellings(name: &str, (prefix, suffix): (&str, &str)) -> Vec<String> {
    let whole = |p: &str, s: &str| match name.rfind(['/', '\\']) {
        Some(at) => format!("{}{p}{}{s}", &name[..=at], &name[at + 1..]),
        None => format!("{p}{name}{s}"),
    };
    let has_suffix = match suffix {
        ".dll" => [".dll", ".exe"].iter().any(|s| name.to_ascii_lowercase().ends_with(s)),
        // `libz.so.1` too.
        suffix => name.ends_with(suffix) || name.contains(&format!("{suffix}.")),
    };
    let mut all = if has_suffix {
        [whole("", ""), whole(prefix, ""), whole("", suffix), whole(prefix, suffix)].to_vec()
    } else {
        [whole("", suffix), whole(prefix, suffix), whole("", ""), whole(prefix, "")].to_vec()
    };
    all.dedup();
    all
}

fn opened(platform: &Platform, name: &str) -> usize {
    if let Some(library) = OPEN.lock().unwrap_or_else(|e| e.into_inner()).get(name) {
        return *library;
    }
    // Not under the lock: a library may do anything while it is loaded.
    let library = (platform.open)(name);
    if library != 0 {
        OPEN.lock().unwrap_or_else(|e| e.into_inner()).insert(name.to_string(), library);
    }
    library
}

/// Number of libraries that are open.
pub fn open_count() -> usize {
    OPEN.lock().unwrap_or_else(|e| e.into_inner()).len()
}

/// The library an assembly means by `name`: beside it, beside the program,
/// in a package's folder for this system, or one of the system's.
pub fn find(interp: &Interpreter, platform: &Platform, from: Option<AssemblyId>, name: &str) -> usize {
    let names = spellings(name, platform.around);
    let absolute = name.starts_with(['/', '\\']) || name.as_bytes().get(1) == Some(&b':');
    if !absolute {
        let mut folders = Vec::new();
        for folder in interp.loader.program_folders(from) {
            folders.push(folder.clone());
            folders.extend(platform.identifiers.iter().map(|i| format!("{folder}/runtimes/{i}/native")));
        }
        for file in names.iter().flat_map(|n| folders.iter().map(move |f| format!("{f}/{n}"))) {
            if interp.loader.is_program_file(&file) {
                match opened(platform, &file) {
                    0 => {
                        let why = (platform.why)();
                        if !why.is_empty() {
                            REFUSED.lock().unwrap_or_else(|e| e.into_inner()).insert(name.to_string(), why);
                        }
                    }
                    library => return library,
                }
            }
        }
    }
    names.iter().map(|n| opened(platform, n)).find(|library| *library != 0).unwrap_or(0)
}

/// A function of a library, 0 if it has none of this name. `exact`: the
/// declaration says `ExactSpelling`; otherwise Windows has two of many,
/// `...A` and `...W`, and `wide` is which of them.
pub fn function(platform: &Platform, library: usize, name: &str, wide: bool, exact: bool) -> Symbol {
    let plain = (platform.symbol)(library, name);
    if plain != 0 || exact || platform.around.1 != ".dll" {
        return plain;
    }
    let (first, second) = if wide { ("W", "A") } else { ("A", "W") };
    match (platform.symbol)(library, &format!("{name}{first}")) {
        0 => (platform.symbol)(library, &format!("{name}{second}")),
        found => found,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn names_are_spelled_as_the_system_does() {
        let linux = ("lib", ".so");
        assert_eq!(spellings("sodium", linux), ["sodium.so", "libsodium.so", "sodium", "libsodium"]);
        assert_eq!(spellings("libz.so.1", linux), ["libz.so.1", "liblibz.so.1", "libz.so.1.so", "liblibz.so.1.so"]);
        assert_eq!(spellings("/a/b/sodium", linux)[..2], ["/a/b/sodium.so", "/a/b/libsodium.so"]);
        assert_eq!(spellings("sodium", ("", ".dll")), ["sodium.dll", "sodium"]);
        assert_eq!(spellings("Kernel32.DLL", ("", ".dll")), ["Kernel32.DLL", "Kernel32.DLL.dll"]);
    }
}

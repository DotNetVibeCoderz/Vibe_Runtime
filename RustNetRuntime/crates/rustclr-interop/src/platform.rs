//! What the system offers for native code: libraries, their functions, the
//! error of the last call, and memory that either side may free.
//!
//! With `std` that is the system the process runs on. An operating system
//! that hosts RustCLR without `std` says with [`set`] how to reach its own.

use alloc::string::String;
use core::sync::atomic::{AtomicPtr, Ordering};

/// The system's functions. Addresses and handles are numbers, 0 for none.
#[derive(Clone, Copy)]
pub struct Platform {
    /// Opens the library that has exactly this name or path.
    pub open: fn(&str) -> usize,
    /// Why the last `open` of this thread did not; empty when there is
    /// nothing to add to "not found".
    pub why: fn() -> String,
    pub symbol: fn(usize, &str) -> usize,
    pub close: fn(usize),
    /// `errno`, or `GetLastError()`.
    pub error: fn() -> i32,
    pub set_error: fn(i32),
    /// What native code frees with `free`, and its `malloc` hands out.
    pub allocate: fn(usize) -> i64,
    pub release: fn(i64),
    pub resize: fn(i64, usize) -> i64,
    /// Which of a package's `runtimes/<identifier>/native` are for here, the
    /// best first.
    pub identifiers: &'static [&'static str],
    /// What the file of a library `name` has around it: `lib` and `.so`.
    pub around: (&'static str, &'static str),
}

static PLATFORM: AtomicPtr<Platform> = AtomicPtr::new(core::ptr::null_mut());

/// Says how native code is reached here. Before [`crate::install`].
pub fn set(platform: &'static Platform) {
    PLATFORM.store(platform as *const Platform as *mut Platform, Ordering::Release);
}

/// The platform, if there is one.
pub fn get() -> Option<&'static Platform> {
    // SAFETY: only `set` writes it, from a `'static` reference.
    let set = unsafe { PLATFORM.load(Ordering::Acquire).as_ref() };
    #[cfg(all(feature = "std", any(windows, unix)))]
    return set.or(Some(&here::HERE));
    #[cfg(not(all(feature = "std", any(windows, unix))))]
    set
}

#[cfg(all(feature = "std", windows))]
mod here {
    use super::Platform;
    use alloc::vec::Vec;
    use core::ffi::{c_char, c_void};

    unsafe extern "system" {
        fn LoadLibraryExW(name: *const u16, file: *mut c_void, flags: u32) -> *mut c_void;
        fn GetProcAddress(module: *mut c_void, name: *const c_char) -> *const c_void;
        fn FreeLibrary(module: *mut c_void) -> i32;
        fn GetLastError() -> u32;
        fn SetLastError(code: u32);
        fn GetProcessHeap() -> *mut c_void;
        fn HeapAlloc(heap: *mut c_void, flags: u32, bytes: usize) -> *mut c_void;
        fn HeapReAlloc(heap: *mut c_void, flags: u32, at: *mut c_void, bytes: usize) -> *mut c_void;
        fn HeapFree(heap: *mut c_void, flags: u32, at: *mut c_void) -> i32;
    }

    /// Of a library given by its path, look for what it needs beside it.
    const WITH_ALTERED_SEARCH_PATH: u32 = 8;

    fn open(name: &str) -> usize {
        let wide: Vec<u16> = name.replace('/', "\\").encode_utf16().chain([0]).collect();
        let flags = if name.contains(':') { WITH_ALTERED_SEARCH_PATH } else { 0 };
        unsafe { LoadLibraryExW(wide.as_ptr(), core::ptr::null_mut(), flags) as usize }
    }

    fn symbol(library: usize, name: &str) -> usize {
        // `#123` is a function that has a number only.
        if let Some(number) = name.strip_prefix('#').and_then(|n| n.parse::<u16>().ok()) {
            return unsafe { GetProcAddress(library as *mut c_void, number as usize as *const c_char) as usize };
        }
        let name: Vec<u8> = name.bytes().chain([0]).collect();
        unsafe { GetProcAddress(library as *mut c_void, name.as_ptr() as *const c_char) as usize }
    }

    // `malloc`, `LocalAlloc` and `CoTaskMemAlloc` all take from this heap.
    fn allocate(bytes: usize) -> i64 {
        unsafe { HeapAlloc(GetProcessHeap(), 0, bytes) as i64 }
    }

    fn resize(at: i64, bytes: usize) -> i64 {
        unsafe { HeapReAlloc(GetProcessHeap(), 0, at as *mut c_void, bytes) as i64 }
    }

    pub static HERE: Platform = Platform {
        open,
        why: alloc::string::String::new,
        symbol,
        close: |library| {
            unsafe { FreeLibrary(library as *mut c_void) };
        },
        error: || unsafe { GetLastError() as i32 },
        set_error: |code| unsafe { SetLastError(code as u32) },
        allocate,
        release: |at| {
            unsafe { HeapFree(GetProcessHeap(), 0, at as *mut c_void) };
        },
        resize,
        identifiers: if cfg!(target_arch = "aarch64") { &["win-arm64", "win", "any"] } else { &["win-x64", "win", "any"] },
        around: ("", ".dll"),
    };
}

#[cfg(all(feature = "std", unix))]
mod here {
    use super::Platform;
    use alloc::vec::Vec;
    use core::ffi::{c_char, c_int, c_void};

    unsafe extern "C" {
        fn dlopen(name: *const c_char, flags: c_int) -> *mut c_void;
        fn dlsym(library: *mut c_void, name: *const c_char) -> *const c_void;
        fn dlclose(library: *mut c_void) -> c_int;
        fn dlerror() -> *const c_char;
        fn malloc(bytes: usize) -> *mut c_void;
        fn realloc(at: *mut c_void, bytes: usize) -> *mut c_void;
        fn free(at: *mut c_void);
        #[cfg_attr(target_vendor = "apple", link_name = "__error")]
        #[cfg_attr(target_os = "android", link_name = "__errno")]
        #[cfg_attr(not(any(target_vendor = "apple", target_os = "android")), link_name = "__errno_location")]
        fn errno() -> *mut c_int;
    }

    /// Every function it needs at once.
    const NOW: c_int = 2;

    fn zero_ended(s: &str) -> Vec<u8> {
        s.bytes().chain([0]).collect()
    }

    pub static HERE: Platform = Platform {
        open: |name| unsafe { dlopen(zero_ended(name).as_ptr() as *const c_char, NOW) as usize },
        why: || {
            let said = unsafe { dlerror() };
            if said.is_null() { Default::default() } else { unsafe { core::ffi::CStr::from_ptr(said) }.to_string_lossy().into_owned() }
        },
        symbol: |library, name| unsafe { dlsym(library as *mut c_void, zero_ended(name).as_ptr() as *const c_char) as usize },
        close: |library| {
            unsafe { dlclose(library as *mut c_void) };
        },
        error: || unsafe { *errno() },
        set_error: |code| unsafe { *errno() = code },
        allocate: |bytes| unsafe { malloc(bytes) as i64 },
        release: |at| unsafe { free(at as *mut c_void) },
        resize: |at, bytes| unsafe { realloc(at as *mut c_void, bytes) as i64 },
        identifiers: IDENTIFIERS,
        around: ("lib", if cfg!(target_vendor = "apple") { ".dylib" } else { ".so" }),
    };

    macro_rules! identifiers {
        ($arch:literal) => {
            if cfg!(target_vendor = "apple") {
                &[concat!("osx-", $arch), "osx", "unix", "any"]
            } else if cfg!(target_env = "musl") {
                &[concat!("linux-musl-", $arch), "linux-musl", concat!("linux-", $arch), "linux", "unix", "any"]
            } else {
                &[concat!("linux-", $arch), "linux", "unix", "any"]
            }
        };
    }

    #[cfg(target_arch = "x86_64")]
    const IDENTIFIERS: &[&str] = identifiers!("x64");
    #[cfg(target_arch = "aarch64")]
    const IDENTIFIERS: &[&str] = identifiers!("arm64");
    #[cfg(target_arch = "riscv64")]
    const IDENTIFIERS: &[&str] = identifiers!("riscv64");
    #[cfg(not(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "riscv64")))]
    const IDENTIFIERS: &[&str] = &["any"];
}

#[cfg(all(test, any(windows, unix)))]
mod tests {
    use super::*;

    #[test]
    fn a_library_of_the_system_opens_and_has_its_functions() {
        let p = get().expect("a platform");
        let name = if cfg!(windows) { "kernel32.dll" } else if cfg!(target_vendor = "apple") { "libSystem.dylib" } else { "libc.so.6" };
        let library = (p.open)(name);
        assert_ne!(library, 0);
        assert_ne!((p.symbol)(library, if cfg!(windows) { "GetTickCount" } else { "getpid" }), 0);
        assert_eq!((p.symbol)(library, "no_such_function"), 0);
        assert_eq!((p.open)("definitely-not-a-real-library-xyz"), 0);
    }

    #[test]
    fn memory_and_the_last_error() {
        let p = get().expect("a platform");
        let at = (p.allocate)(16);
        unsafe { *(at as *mut u64) = 7 };
        let at = (p.resize)(at, 1 << 16);
        assert_eq!(unsafe { *(at as *const u64) }, 7);
        (p.release)(at);
        (p.set_error)(42);
        assert_eq!((p.error)(), 42);
    }
}

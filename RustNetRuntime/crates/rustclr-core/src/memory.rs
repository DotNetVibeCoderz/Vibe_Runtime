//! How much memory the machine has: what `GC.GetGCMemoryInfo` tells.

/// The machine's memory in bytes, and how much of it is free if that is known.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct MachineMemory {
    pub total: u64,
    pub free: Option<u64>,
}

/// What a `std` host answers.
#[cfg(all(feature = "std", windows))]
pub fn std_memory() -> Option<MachineMemory> {
    /// `MEMORYSTATUSEX`.
    #[repr(C)]
    #[derive(Default)]
    struct Status {
        length: u32,
        load: u32,
        total: u64,
        free: u64,
        rest: [u64; 5],
    }
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GlobalMemoryStatusEx(status: *mut Status) -> i32;
    }
    let mut s = Status { length: core::mem::size_of::<Status>() as u32, ..Status::default() };
    // SAFETY: the structure is the one it fills, and says its size.
    (unsafe { GlobalMemoryStatusEx(&mut s) } != 0).then_some(MachineMemory { total: s.total, free: Some(s.free) })
}

/// What a `std` host answers.
#[cfg(all(feature = "std", target_vendor = "apple"))]
pub fn std_memory() -> Option<MachineMemory> {
    unsafe extern "C" {
        fn sysctlbyname(name: *const core::ffi::c_char, old: *mut u64, size: *mut usize, new: *const u8, new_size: usize) -> i32;
    }
    let (mut total, mut size) = (0u64, 8usize);
    // SAFETY: `hw.memsize` is 64 bits wide, and the room says so.
    let failed = unsafe { sysctlbyname(c"hw.memsize".as_ptr(), &mut total, &mut size, core::ptr::null(), 0) } != 0;
    (!failed).then_some(MachineMemory { total, free: None })
}

/// What a `std` host answers.
#[cfg(all(feature = "std", not(any(windows, target_vendor = "apple"))))]
pub fn std_memory() -> Option<MachineMemory> {
    let said = std::fs::read_to_string("/proc/meminfo").ok()?;
    let of = |name: &str| {
        let line = said.lines().find_map(|l| l.strip_prefix(name))?;
        Some(line.trim().trim_end_matches("kB").trim().parse::<u64>().ok()? * 1024)
    };
    Some(MachineMemory { total: of("MemTotal:")?, free: of("MemAvailable:") })
}

#[cfg(all(test, feature = "std"))]
mod tests {
    #[test]
    fn a_machine_has_memory() {
        let m = super::std_memory().unwrap();
        assert!(m.total > 1 << 26 && m.free.is_none_or(|f| f <= m.total));
    }
}

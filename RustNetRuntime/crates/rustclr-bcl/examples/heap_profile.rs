//! Where a program's memory goes, by who allocated it.
//!
//! `cargo run --example heap_profile -- PROGRAM.dll [DEPTH]` runs the program
//! and prints the stacks holding the most live memory when it returned. One
//! allocation in every 32 KiB is sampled with its stack; build it with line
//! tables (`CARGO_PROFILE_RELEASE_DEBUG=1 CARGO_PROFILE_RELEASE_STRIP=false`).

use std::alloc::{GlobalAlloc, Layout, System};
use std::cell::Cell;
use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};
use std::sync::Mutex;

const EVERY: usize = 32 * 1024;

struct Sampler;
static LIVE: AtomicUsize = AtomicUsize::new(0);
static COUNT: AtomicUsize = AtomicUsize::new(0);
static ON: AtomicBool = AtomicBool::new(false);
static SAMPLES: Mutex<Option<HashMap<usize, (usize, std::backtrace::Backtrace)>>> = Mutex::new(None);
thread_local! {
    static BUSY: Cell<bool> = const { Cell::new(false) };
    static SINCE: Cell<usize> = const { Cell::new(0) };
}

impl Sampler {
    fn note(&self, at: *mut u8, size: usize) {
        if !ON.load(Ordering::Relaxed) || BUSY.try_with(|b| b.replace(true)).unwrap_or(true) {
            return;
        }
        let since = SINCE.with(|s| s.get()) + size;
        SINCE.with(|s| s.set(since % EVERY));
        if since >= EVERY {
            let trace = std::backtrace::Backtrace::force_capture();
            if let Some(map) = SAMPLES.lock().unwrap().as_mut() {
                map.insert(at as usize, (since - since % EVERY, trace));
            }
        }
        BUSY.with(|b| b.set(false));
    }
}

unsafe impl GlobalAlloc for Sampler {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        let at = unsafe { System.alloc(layout) };
        LIVE.fetch_add(layout.size(), Ordering::Relaxed);
        COUNT.fetch_add(1, Ordering::Relaxed);
        self.note(at, layout.size());
        at
    }
    unsafe fn dealloc(&self, at: *mut u8, layout: Layout) {
        LIVE.fetch_sub(layout.size(), Ordering::Relaxed);
        if ON.load(Ordering::Relaxed) && !BUSY.try_with(|b| b.replace(true)).unwrap_or(true) {
            if let Some(map) = SAMPLES.lock().unwrap().as_mut() {
                map.remove(&(at as usize));
            }
            BUSY.with(|b| b.set(false));
        }
        unsafe { System.dealloc(at, layout) }
    }
}

#[global_allocator]
static ALLOCATOR: Sampler = Sampler;

fn main() {
    // The stack a program gets from the CLI, which deep recursion needs.
    std::thread::Builder::new().stack_size(256 << 20).spawn(profile).unwrap().join().unwrap();
}

fn profile() {
    let mut args = std::env::args().skip(1);
    let program = args.next().expect("a program (.dll)");
    let depth: usize = args.next().and_then(|d| d.parse().ok()).unwrap_or(6);
    *SAMPLES.lock().unwrap() = Some(HashMap::new());
    ON.store(true, Ordering::Relaxed);
    let mut interp = rustclr_core::Interpreter::with_host(Box::new(rustclr_core::SystemHost::new()));
    rustclr_bcl::install(&mut interp);
    println!("the library's native part: {} KiB", LIVE.load(Ordering::Relaxed) / 1024);
    let entry = interp.loader.load_from_file(&program).expect("the program loads");
    println!("the program loaded: {} KiB", LIVE.load(Ordering::Relaxed) / 1024);
    let _ = interp.run_entry_point(entry);
    ON.store(false, Ordering::Relaxed);
    let registry = &interp.loader.registry;
    println!(
        "live: {} KiB in {} allocations made; {} types, {} methods, {} fields, {} properties",
        LIVE.load(Ordering::Relaxed) / 1024,
        COUNT.load(Ordering::Relaxed),
        registry.type_count(),
        registry.method_count(),
        registry.field_count(),
        registry.property_count()
    );
    let samples = SAMPLES.lock().unwrap().take().unwrap();
    let mut by: HashMap<String, usize> = HashMap::new();
    for (size, trace) in samples.values() {
        let text = trace.to_string();
        let mut names: Vec<String> = Vec::new();
        let mut lines = text.lines().peekable();
        while let Some(l) = lines.next() {
            let Some((_, name)) = l.trim().split_once(": ") else { continue };
            let at = lines.peek().filter(|n| n.trim_start().starts_with("at ")).map(|n| n.rsplit(['\\', '/']).next().unwrap_or("").to_string());
            if ["alloc::", "std::", "core::", "hashbrown", "heap_profile", "<alloc", "<core", "<hashbrown", "__rust", "RawVec"].iter().any(|p| name.starts_with(p)) || name.contains("Sampler") {
                continue;
            }
            let short = name.rsplit_once("::h").map_or(name, |x| x.0);
            names.push(format!("{} ({})", short, at.unwrap_or_default()));
            if names.len() == depth {
                break;
            }
        }
        *by.entry(names.join("\n        < ")).or_default() += size;
    }
    let mut rows: Vec<_> = by.into_iter().collect();
    rows.sort_by_key(|r| std::cmp::Reverse(r.1));
    for (stack, size) in rows.iter().take(60) {
        println!("{:>8} KiB {}", size / 1024, stack);
    }
}

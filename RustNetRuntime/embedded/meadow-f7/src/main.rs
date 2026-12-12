//! RustCLR on a Wilderness Labs **Meadow F7 Micro v1.0** — STM32F777,
//! Cortex-M7 at 216 MHz.
//!
//! The third architecture. The same two crates already run on an ESP32-WROOM-32
//! (Xtensa LX6) and an ESP32-C3 (RISC-V); this adds Arm, and prints the same
//! report on all three.
//!
//! On the chip it does two things:
//!
//! 1. **Parses a real assembly.** `HelloWorld.dll`, built by Roslyn on a
//!    desktop, is embedded in flash and read by `rustclr-metadata` — PE header,
//!    CLI header, metadata tables, string heap. The same reader the desktop
//!    runtime uses, unchanged.
//!
//! 2. **Runs the collector.** `rustclr-gc` allocates into a heap with a hard
//!    slot ceiling, builds a reference cycle, drops the root, and collects.
//!
//! It does **not** execute IL: `rustclr-core` still needs `std`. That gap is
//! stated in `docs/limitations.md` rather than glossed over here.
//!
//! ## What flashing this replaces
//!
//! Whatever is in the part's internal flash, because DFU into internal flash is
//! the only way in without a probe. It is reversible — see this crate's README.
//!
//! ## The clock, and why the crystal is not a guess
//!
//! USB needs exactly 48 MHz, which needs the crystal frequency, which is not
//! published for this board. The RustNet Meadow F7 port established it by
//! sweeping candidates and letting a host adjudicate: **25 MHz**, an Abracon
//! ABM12W-25 at X401 on PH0/PH1. That answer is used directly here rather than
//! rediscovered — a board that has to search for its own crystal on every boot
//! is a board that boots slowly for no reason.
//!
//! 25 MHz does not divide to the 2 MHz the PLL prefers, so it takes a 1 MHz
//! input and twice the multiplier to reach the same 432 MHz VCO: `/M=25`,
//! `xN=432`, `/P=2` for a 216 MHz core and `/Q=9` for exactly 48 MHz.

#![no_std]
#![no_main]

extern crate alloc;

use core::fmt::Write as _;

use cortex_m_rt::entry;
use embedded_alloc::LlffHeap;


mod usb;

/// The assembly to read, compiled by Roslyn for `net10.0` and linked into
/// flash. `HelloWorld.dll` by default — 4,608 bytes, small enough that the
/// whole image sits in the binary — or whatever `RUSTCLR_APP` named at
/// build time. See `build.rs`.
static HELLO_WORLD: &[u8] = include_bytes!(env!("RUSTCLR_APP_PATH"));

/// Assemblies the embedded program references, in dependency order.
///
/// A board has no filesystem, so what a desktop finds beside the program has
/// to be compiled in. `RUSTCLR_LIB1_PATH`..`RUSTCLR_LIB8_PATH` name them, and
/// the build script turns each one that is set into a `cfg`. A program that
/// references nothing — `HelloWorld` — sets none and gets an empty list, which
/// costs nothing.
static APP_LIBRARIES: &[&[u8]] = &[
    #[cfg(rustclr_lib1)]
    include_bytes!(env!("RUSTCLR_LIB1_PATH")),
    #[cfg(rustclr_lib2)]
    include_bytes!(env!("RUSTCLR_LIB2_PATH")),
    #[cfg(rustclr_lib3)]
    include_bytes!(env!("RUSTCLR_LIB3_PATH")),
    #[cfg(rustclr_lib4)]
    include_bytes!(env!("RUSTCLR_LIB4_PATH")),
    #[cfg(rustclr_lib5)]
    include_bytes!(env!("RUSTCLR_LIB5_PATH")),
    #[cfg(rustclr_lib6)]
    include_bytes!(env!("RUSTCLR_LIB6_PATH")),
    #[cfg(rustclr_lib7)]
    include_bytes!(env!("RUSTCLR_LIB7_PATH")),
    #[cfg(rustclr_lib8)]
    include_bytes!(env!("RUSTCLR_LIB8_PATH")),
];


/// The board, for the banner.
const BOARD: &str = "Meadow F7 Micro v1.0 (STM32F777, Cortex-M7)";

/// How much of the part's 384 KB of DMA-reachable RAM the allocator gets.
// 376 KB of SRAM1+SRAM2's 384 KB; the other 8 KB covers `.data` and the rest
// of `.bss`. The stack is not here: `memory.x` puts it in DTCM. At 288 KB,
// with the stack sharing this region, the interpreter ran out of memory on
// the chip (`memory allocation of 91520 bytes failed`) — the minimal BCL tier
// needs 292,000 bytes, so it had under 3 KB of slack.
const HEAP_BYTES: usize = 376 * 1024;


#[global_allocator]
static ALLOCATOR: LlffHeap = LlffHeap::empty();

static mut HEAP_MEMORY: [u8; HEAP_BYTES] = [0; HEAP_BYTES];

// ---------------------------------------------------------------------------
// Registers
// ---------------------------------------------------------------------------

const RCC_BASE: usize = 0x4002_3800;
const RCC_CR: usize = RCC_BASE + 0x00;
const RCC_PLLCFGR: usize = RCC_BASE + 0x04;
const RCC_CFGR: usize = RCC_BASE + 0x08;
const RCC_AHB1ENR: usize = RCC_BASE + 0x30;
const RCC_APB1ENR: usize = RCC_BASE + 0x40;

const PWR_BASE: usize = 0x4000_7000;
const PWR_CR1: usize = PWR_BASE + 0x00;
const PWR_CSR1: usize = PWR_BASE + 0x04;

const FLASH_ACR: usize = 0x4002_3C00;
const GPIOH_BASE: usize = 0x4002_1C00;

/// The crystal on PH0/PH1: X401, an Abracon ABM12W-25. Recorded here because
/// it is the fact the whole clock tree hangs on, even though the divisors
/// below are what the registers actually take.
#[allow(dead_code)]
const HSE_HZ: u32 = 25_000_000;
const SYSCLK_HZ: u32 = 216_000_000;
/// `/M`, `xN`: 25 MHz to a 1 MHz PLL input, then to a 432 MHz VCO.
const PLL_M: u32 = 25;
const PLL_N: u32 = 432;
/// The VCO is always 432 MHz, and 432/9 is exactly 48.
const PLL_Q: u32 = 9;

#[inline(always)]
fn rd(addr: usize) -> u32 {
    // SAFETY: fixed peripheral addresses from the reference manual.
    unsafe { core::ptr::read_volatile(addr as *const u32) }
}

#[inline(always)]
fn wr(addr: usize, value: u32) {
    // SAFETY: as above.
    unsafe { core::ptr::write_volatile(addr as *mut u32, value) }
}

/// Bounded wait, ~2 seconds with the core on HSI. Bounded on purpose: a hang
/// here looks exactly like a dead board.
fn wait_for(ready: impl Fn() -> bool) -> bool {
    for _ in 0..4_000_000u32 {
        if ready() {
            return true;
        }
    }
    false
}

/// Everything that must be true before the core may run at 216 MHz.
///
/// The order is the part's, not a preference: the voltage scale and over-drive
/// have to be raised *before* the core is clocked past 180 MHz, and the flash
/// wait states before the clock is switched — a core running faster than its
/// flash can answer does not fault, it fetches rubbish.
fn prepare_for_216mhz() {
    wr(RCC_CR, rd(RCC_CR) | (1 << 0)); // HSION
    while rd(RCC_CR) & (1 << 1) == 0 {} // HSIRDY

    wr(RCC_APB1ENR, rd(RCC_APB1ENR) | (1 << 28)); // PWREN
    wr(PWR_CR1, (rd(PWR_CR1) & !(0b11 << 14)) | (0b11 << 14)); // VOS = scale 1

    // Over-drive, which 216 MHz requires and 180 MHz does not.
    wr(PWR_CR1, rd(PWR_CR1) | (1 << 16)); // ODEN
    while rd(PWR_CSR1) & (1 << 16) == 0 {} // ODRDY
    wr(PWR_CR1, rd(PWR_CR1) | (1 << 17)); // ODSWEN
    while rd(PWR_CSR1) & (1 << 17) == 0 {} // ODSWRDY

    // 7 wait states with the ART accelerator and prefetch on: 216 MHz at 3.3 V.
    wr(FLASH_ACR, (1 << 9) | (1 << 8) | 7);

    // APB1 /4 = 54 MHz and APB2 /2 = 108 MHz — the family's bus ceilings.
    let cfgr = (rd(RCC_CFGR) & !0x0000_FCFF) | (0b101 << 10) | (0b100 << 13);
    wr(RCC_CFGR, cfgr);
}

/// Switch the core to the crystal at 216 MHz. Returns false if it will not.
fn use_hse() -> bool {
    // Hand PH0 and PH1 back to the oscillator before asking it to run. This
    // firmware is not reached from reset — the ROM bootloader has been using
    // the chip — and a pin left driven is a crystal that cannot swing.
    wr(RCC_AHB1ENR, rd(RCC_AHB1ENR) | (1 << 7)); // GPIOHEN
    wr(GPIOH_BASE, rd(GPIOH_BASE) | 0b11 | (0b11 << 2)); // PH0, PH1 analog
    wr(GPIOH_BASE + 0x0C, rd(GPIOH_BASE + 0x0C) & !(0b11 | (0b11 << 2))); // no pull

    // Back to HSI first: the PLL cannot be reconfigured while the core runs
    // from it, and the registers are simply ignored if it does.
    wr(RCC_CFGR, rd(RCC_CFGR) & !0b11); // SW = HSI
    while (rd(RCC_CFGR) >> 2) & 0b11 != 0 {}
    wr(RCC_CR, rd(RCC_CR) & !(1 << 24)); // PLLON = 0
    while rd(RCC_CR) & (1 << 25) != 0 {}

    // A crystal, not an external clock: HSEBYP off.
    wr(RCC_CR, rd(RCC_CR) & !(1 << 16)); // HSEON = 0
    wr(RCC_CR, rd(RCC_CR) & !(1 << 18)); // HSEBYP = 0
    wr(RCC_CR, rd(RCC_CR) | (1 << 16)); // HSEON
    if !wait_for(|| rd(RCC_CR) & (1 << 17) != 0) {
        return false;
    }

    // Bit 22 (PLLSRC) selects HSE over HSI.
    wr(RCC_PLLCFGR, PLL_M | (PLL_N << 6) | (1 << 22) | (PLL_Q << 24));
    wr(RCC_CR, rd(RCC_CR) | (1 << 24)); // PLLON
    if !wait_for(|| rd(RCC_CR) & (1 << 25) != 0) {
        return false;
    }

    wr(RCC_CFGR, (rd(RCC_CFGR) & !0b11) | 0b10); // SW = PLL
    wait_for(|| (rd(RCC_CFGR) >> 2) & 0b11 == 0b10)
}

/// The three status LEDs on PA0/PA1/PA2.
///
/// The LED is common-anode — its shared pin is at VCC and each colour returns
/// to the MCU through its own resistor — so a pin driven **low** lights it,
/// which is the opposite of the obvious.
mod led {
    use super::{rd, wr, RCC_AHB1ENR};

    const GPIOA: usize = 0x4002_0000;
    const BSRR: usize = GPIOA + 0x18;

    pub const RED: u32 = 0;
    pub const GREEN: u32 = 1;

    pub fn init() {
        wr(RCC_AHB1ENR, rd(RCC_AHB1ENR) | 1); // GPIOAEN
        let moder = rd(GPIOA);
        let cleared = moder & !(0b11 | (0b11 << 2) | (0b11 << 4));
        wr(GPIOA, cleared | 0b01 | (0b01 << 2) | (0b01 << 4));
        for pin in [0, 1, 2] {
            set(pin, false);
        }
    }

    pub fn set(pin: u32, lit: bool) {
        // Common anode: low lights it, so "on" is the reset half of BSRR.
        if lit {
            wr(BSRR, 1 << (pin + 16));
        } else {
            wr(BSRR, 1 << pin);
        }
    }
}

#[entry]
fn main() -> ! {
    let on_crystal = {
        prepare_for_216mhz();
        use_hse()
    };
    led::init();
    // Red until the console is up, so a board that never enumerates still says
    // something about how far it got.
    led::set(led::RED, true);

    // SAFETY: called once, before anything allocates.
    unsafe {
        ALLOCATOR.init(core::ptr::addr_of_mut!(HEAP_MEMORY) as usize, HEAP_BYTES);
    }

    let mut console = usb::UsbConsole::new(SYSCLK_HZ);
    console.force_session_valid();
    // SAFETY: `console` lives in this frame, which never returns, so the
    // pointer stays valid for the life of the program. Only the panic handler
    // reads it — see there.
    unsafe {
        PANIC_CONSOLE = core::ptr::addr_of_mut!(console);
    }

    // Wait for a host to enumerate the device. Bounded: a board left on a
    // charger should carry on rather than spin here for ever.
    for _ in 0..40_000_000u32 {
        console.service();
        if console.is_configured() {
            break;
        }
    }
    led::set(led::RED, false);
    led::set(led::GREEN, true);

    // Then report once per terminal session, rather than once per boot.
    //
    // Enumeration is not the same as somebody reading: a configured device
    // with no terminal attached accepts writes into the endpoint and drops
    // them when it fills, which is how the first run of this firmware lost
    // most of its output. `DTR` is the host saying it has actually opened the
    // port — so the report waits for that, and runs again for the next one.
    let mut was_open = false;
    loop {
        console.service();
        let open = console.is_configured() && console.dtr();
        if open && !was_open {
            // A moment for the terminal to finish attaching before the first
            // byte goes out.
            for _ in 0..2_000_000u32 {
                console.service();
            }
            let mut detail = Detail::new();
            let _ = write!(
                detail,
                "clock            {} MHz from {} ({})",
                SYSCLK_HZ / 1_000_000,
                if on_crystal { "HSE" } else { "HSI" },
                if on_crystal {
                    "25 MHz crystal"
                } else {
                    "no crystal - USB may be out of spec"
                }
            );
            // The F7 is a different family from the F4, but the peripheral
            // blocks this HAL touches — GPIO, USART, the cycle counter — are
            // register-compatible, and the clock figures come from the board.
            let mut hardware = rustclr_hal_stm32::Stm32F4Board::new(rustclr_hal_stm32::Clocks::MEADOW_F7);
            // `new` touches no registers; `init` starts the DWT cycle counter every
            // delay reads. Without it `delay_us` waits on a counter stuck at zero —
            // on the Meadow the report stopped at the HAL section and USB went dead.
            hardware.init();
            rustclr_demo_common::run(
                &mut console,
                BOARD,
                detail.as_str(),
                HELLO_WORLD,
                HEAP_BYTES,
                Some(alloc::boxed::Box::new(hardware)),
                None,
                APP_LIBRARIES,
            );
        }
        was_open = open;
    }
}

/// A tiny fixed string builder, so the detail line needs no allocation.
struct Detail {
    bytes: [u8; 96],
    len: usize,
}

impl Detail {
    fn new() -> Self {
        Self { bytes: [0; 96], len: 0 }
    }

    fn as_str(&self) -> &str {
        core::str::from_utf8(&self.bytes[..self.len]).unwrap_or("")
    }
}

impl core::fmt::Write for Detail {
    fn write_str(&mut self, s: &str) -> core::fmt::Result {
        for b in s.as_bytes() {
            if self.len < self.bytes.len() {
                self.bytes[self.len] = *b;
                self.len += 1;
            }
        }
        Ok(())
    }
}

/// The USB console, for the panic handler. Set once in `main`.
static mut PANIC_CONSOLE: *mut usb::UsbConsole = core::ptr::null_mut();

/// Light the red LED, write the panic to the USB console, and keep servicing
/// USB so the host can read it.
///
/// It used to light the LED and spin, which also stopped USB: the port went
/// dead and could not even be reopened, so a panic — an allocation failure
/// included, which is how a too-small heap shows itself — looked exactly like
/// a hang somewhere else.
#[panic_handler]
fn panic(info: &core::panic::PanicInfo) -> ! {
    led::set(led::GREEN, false);
    led::set(led::RED, true);
    // SAFETY: the pointer is to `main`'s console, which outlives everything.
    // `main` may hold a `&mut` to it further up the stack, which this aliases;
    // nothing up there runs again, so the alias is never observed.
    let console = unsafe { PANIC_CONSOLE.as_mut() };
    match console {
        Some(console) => {
            let _ = write!(console, "\n\nPANIC: {info}\n");
            loop {
                console.service();
            }
        }
        None => loop {
            core::hint::spin_loop();
        },
    }
}

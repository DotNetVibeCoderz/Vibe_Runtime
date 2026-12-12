/* STM32F777 — Wilderness Labs Meadow F7 Micro v1.0.

   RAM starts at SRAM1 rather than at 0x20000000, and the heap lives there.
   The 128 KB below it is DTCM: the fastest memory on the part, but tightly
   coupled to the core and NOT reachable by DMA. Handing it to the allocator
   would work until the first driver DMAs into a buffer that happened to land
   there.

   So RAM is SRAM1 (368K) + SRAM2 (16K) = 384K contiguous at 0x20020000, and
   the STACK goes in DTCM instead: `_stack_start` below puts its top at
   0x20020000, growing down into DTCM. The stack needs no DMA, and moving it
   out let the heap grow from 288 KB to 376 KB — the minimal BCL tier needs
   292,000 bytes, and at 288 KB the interpreter ran out of memory on the
   chip. A stack that overflows DTCM runs into unmapped space below
   0x20000000 and faults rather than corrupting the heap.

   The rule this adds: no driver may put a DMA buffer on the stack. Today
   nothing DMAs at all — USB moves data through the OTG FIFO by CPU.

   FLASH stops at 1.5 MB of the part's 2 MB, at 0x08180000 — the first byte
   of sector 10, so the image never shares a sector with whatever an erase of
   the upper flash would touch. The F777's single-bank sectors are 4 x 32K,
   1 x 128K, then 7 x 256K; sectors 10 and 11 (512 KB) stay free.

   The reference port stopped at 1 MB to keep the upper megabyte for a flash
   filesystem. Nothing ever used it: the reference put storage on the board's
   32 MB QSPI NOR instead, this repository's F7 HAL offers no internal-flash
   storage, and the firmware does no OTA. Meanwhile the full binding table
   outgrew 1 MB (by 131 KB before the .NET 11 bindings, 213 KB with them), so
   the ceiling moved to the next sector boundary that leaves real headroom.
   1.25 MB would have fitted the image with the .NET 11 bindings with about
   49 KB to spare; without them (this board cannot run them — see Cargo.toml)
   the image still overflows 1 MB.

   This layout started from the RustNet Meadow F7 port in
   ../../../RustNet/runtime/firmware-meadow-f7. */
MEMORY
{
  FLASH : ORIGIN = 0x08000000, LENGTH = 1536K
  DTCM  : ORIGIN = 0x20000000, LENGTH = 128K
  RAM   : ORIGIN = 0x20020000, LENGTH = 384K
}

/* The stack, in DTCM: see above. cortex-m-rt 0.7.6 also wants its lower end,
   which otherwise defaults to the end of .bss in RAM. */
_stack_start = ORIGIN(DTCM) + LENGTH(DTCM);
_stack_end = ORIGIN(DTCM);

#!/usr/bin/env bash
# Builds the bare-metal crates for every embedded target, without `std`.
#
# This exists because a "no_std-friendly" claim rots silently: nothing on a
# host build notices when a `std::` path creeps into a crate that is supposed
# to compile for a microcontroller. Running this catches it the same day.
#
# It builds; it does not run. No hardware is involved, and the docs say so.

set -uo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
cd "$ROOT" || exit 1

# The crates that are meant to work without an operating system.
#
# `rustclr-core` and `rustclr-bcl` were deliberately absent here for a long
# time — the note said they needed `HashMap`, file IO and a clock. Two of those
# three turned out to be shallow: the maps are keyed by types that are all
# `Ord`, so `BTreeMap` serves without `std`, and the clock was already behind
# the `Host` trait. Only the filesystem was real, and `load_from_file` is now
# the only thing gated on `std`.
#
# `rustnet-cli` and `rustclr-jit` are not here and are not meant to be: one is
# a command-line program and the other maps executable pages.
# The device layers are here too, and for the same reason the runtime is: a
# crate that only builds on a desktop is a crate a board cannot use, and the
# way that gets noticed is a firmware build failing weeks later.
#
# `rustclr-net` is deliberately absent: its transport is `std::net` sockets and
# `std::thread`, which a board does not have. The codec a board needs — MQTT —
# is `rustclr-mqtt`, a separate crate precisely so it builds here.
CRATES="${CRATES:-rustclr-metadata rustclr-gc rustclr-core rustclr-bcl rustclr-hal rustclr-flashfs rustclr-crypto rustclr-diag rustclr-mqtt rustclr-usb rustclr-db rustclr-secureboot rustclr-ota rustclr-gfx}"

TARGETS="${TARGETS:-thumbv7em-none-eabihf thumbv6m-none-eabi riscv32imc-unknown-none-elf riscv64gc-unknown-none-elf}"

printf '%-34s %-20s %s\n' "TARGET" "CRATE" "RESULT"
printf '%-34s %-20s %s\n' "---------------------------------" "-------------------" "------"

failures=0
missing=0

for target in $TARGETS; do
  if ! rustup target list --installed 2>/dev/null | grep -qx "$target"; then
    printf '%-34s %-20s %s\n' "$target" "-" "not installed — rustup target add $target"
    missing=$((missing + 1))
    continue
  fi
  for crate in $CRATES; do
    # RustBCL takes its float maths from libm when there is no std to take it
    # from; without this `System.Math` would not build. Sockets and
    # cryptography are off by default there but a board turns them on, so they
    # have to build without std too.
    extra=""
    [[ "$crate" == "rustclr-bcl" ]] && extra="--features libm-math,sockets,crypto"
    if cargo build -p "$crate" --no-default-features $extra --target "$target" >/tmp/embedded.$$ 2>&1; then
      printf '%-34s %-20s %s\n' "$target" "$crate" "ok"
    else
      printf '%-34s %-20s %s\n' "$target" "$crate" "FAILED"
      grep -E '^error' /tmp/embedded.$$ | head -5 | sed 's/^/    /'
      failures=$((failures + 1))
    fi
  done
done
rm -f /tmp/embedded.$$

echo
if [[ $failures -gt 0 ]]; then
  echo "$failures build(s) failed."
  exit 1
fi
if [[ $missing -gt 0 ]]; then
  echo "All installed targets built. $missing target(s) were skipped."
  exit 0
fi
echo "All targets built without std."

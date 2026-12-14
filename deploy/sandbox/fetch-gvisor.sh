#!/usr/bin/env bash
# Installs gVisor's runsc for the user who runs a pool, without root: the pool runs its sandboxes under gVisor by default
# (access on demand, decision 9). Downloads a pinned gVisor release from gVisor's own bucket, checks it against the pinned SHA-512,
# unpacks it into ~/.local/share/gvisor/<release>/ (runsc needs the gvisor-bin folder beside it) and links runsc into the folder given.
#
#   deploy/sandbox/fetch-gvisor.sh                  # runsc in ~/.local/bin
#   deploy/sandbox/fetch-gvisor.sh /usr/local/bin   # anywhere the pool looks: PATH, ~/.local/bin, /usr/local/bin, /usr/bin
#
# GVISOR_RELEASE and GVISOR_SHA512 pick another release (both, from https://storage.googleapis.com/gvisor/releases/release/<release>/<arch>/).
set -euo pipefail
BIN="${1:-$HOME/.local/bin}"
RELEASE="${GVISOR_RELEASE:-20261207.4}"
ARCH="$(uname -m)"
case "$ARCH" in
  x86_64)  PINNED=acef18193eb7922ce0b3eb04c8b958779a34eec4f198ad00e16774930c80ce9ddd999fa3e2f34bbe8323c51c9688a98ba063baa835b75e95ec56e7f6302332c9 ;;
  aarch64) PINNED=388797ad67ba4960fec2a233d491232b7296b52eb9d1e8f4c6e79e78cd9382ac6728e97b16af4328187ab64b9637a35687e9f7e2eaa401ad1b98565e0ce21e42 ;;
  *) echo "gVisor has no release for $ARCH." >&2; exit 1 ;;
esac
SHA512="${GVISOR_SHA512:-$PINNED}"
HOME_DIR="${GVISOR_HOME:-$HOME/.local/share/gvisor}/$RELEASE"

if [ ! -x "$HOME_DIR/runsc" ]; then
  command -v bzip2 >/dev/null || { echo "gVisor's release is a .tar.bz2 and bzip2 isn't installed: sudo apt-get install bzip2" >&2; exit 1; }
  tmp="$(mktemp -d "${TMPDIR:-/tmp}/gvisor-XXXXXX")"
  trap 'rm -rf "$tmp"' EXIT
  curl -fsSL --retry 3 -o "$tmp/gvisor.tar.bz2" "https://storage.googleapis.com/gvisor/releases/release/${RELEASE}/${ARCH}/gvisor.tar.bz2"
  [ "$(sha512sum "$tmp/gvisor.tar.bz2" | cut -d' ' -f1)" = "$SHA512" ] \
    || { echo "The downloaded gVisor ${RELEASE} doesn't match the pinned SHA-512 $SHA512." >&2; exit 1; }
  mkdir -p "$tmp/x" && tar -xjf "$tmp/gvisor.tar.bz2" -C "$tmp/x"
  [ -x "$tmp/x/runsc" ] && [ -d "$tmp/x/gvisor-bin" ] || { echo "gVisor ${RELEASE} isn't laid out as expected (runsc and gvisor-bin/)." >&2; exit 1; }
  mkdir -p "$(dirname "$HOME_DIR")"; rm -rf "$HOME_DIR"; mv "$tmp/x" "$HOME_DIR"
fi
mkdir -p "$BIN"
ln -sfn "$HOME_DIR/runsc" "$BIN/runsc"
"$BIN/runsc" --version | head -1
echo "runsc is at $BIN/runsc. The pool finds it there; check it with: podman run --rm --runtime $BIN/runsc --runtime-flag ignore-cgroups docker.io/library/alpine:3 dmesg"

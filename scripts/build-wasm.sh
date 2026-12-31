#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
export RUSTFLAGS="--remap-path-prefix=$PWD=. --remap-path-prefix=${CARGO_HOME:-$HOME/.cargo}=/cargo"
cargo build --locked --release --target wasm32-unknown-unknown -p zkube-core-ffi
artifact="${CARGO_TARGET_DIR:-target}/wasm32-unknown-unknown/release/zkube_core_ffi.wasm"
public=apps/web/public/zkube_core_ffi.wasm
case "${1:-}" in
  --check) cmp "$artifact" "$public" ;;
  "") install -Dm644 "$artifact" "$public" ;;
  *) exit 2 ;;
esac

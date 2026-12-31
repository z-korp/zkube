#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p .proof
exec > >(tee ".proof/$(date -u +%Y%m%dT%H%M%SZ).log") 2>&1
git rev-parse HEAD
export NO_DNA=1
cargo test --locked --workspace
cargo run --locked -p zkube-codegen -- check
scripts/build-wasm.sh --check
for package in vrf-verifier cairo; do
  (cd "chains/athanor/$package" && scarb fmt --check && scarb build && scarb test)
done
pnpm schema
pnpm typecheck
pnpm --filter @zkube/solana build:test
pnpm --filter @zkube/web build
pnpm exec vitest run
if [[ -n "${CHROMIUM:-}" ]]; then
  pnpm --filter @zkube/web proof
fi

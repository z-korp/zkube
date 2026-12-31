# zKube development

- Use the repository root for pnpm and Cargo. Read tool pins from package.json,
  rust-toolchain.toml, chains/athanor/cairo/.tool-versions and apps/unity/toolchain.json.
- Keep Athanor contracts, schema and bridge in chains/athanor. The browser
  account SDK lives in packages/athanor-sdk. Keep the Anchor program, Worker,
  operator and IDL in chains/solana. Read chains/solana/AGENTS.md for Arena
  rules and release procedures. Run Solana checks offline with NO_DNA=1.
- Keep the web build independent of Unity, Rust, Cairo and private registries.
  All art, sound, translations and font sources belong in assets/. Change
  fixtures/campaign-catalog.json and the Rust generator for campaign changes.
  Run `cargo run -p zkube-codegen -- generate` and review the generated diff.
- After an engine change refresh the Worker bindings with
  `pnpm --filter @zkube/solana core:wasm:sync` and run `scripts/build-wasm.sh`.
  Commit both outputs with the source. Never commit target, dist, staged web assets, Unity imports,
  signing credentials or build evidence.
- Keep contract changes in sync with chains/athanor/schema.json, its bridge symlink
  and bridge tests. Keep chains/athanor/bridge/deployments.json tied to an actual
  deployment. Investigate any class hash mismatch before changing the record.
- Exercise changes with `./prove.sh`. Set CHROMIUM for real UI checks. For
  Android changes also run both identity checks described in README.md.
- Use explicit git paths. Keep changes free of new code comments. Put operating
  instructions and feature navigation in README.md.

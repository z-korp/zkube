# zKube development

- Use the repository root for pnpm and Cargo. Read tool pins from package.json,
  rust-toolchain.toml, contracts/cairo/.tool-versions and apps/unity/toolchain.json.
- Keep the web build independent of Unity, Rust, Cairo and private registries.
  All art, sound, translations and font sources belong in assets/. Change
  fixtures/campaign-catalog.json and the Rust generator for campaign changes.
  Run `cargo run -p zkube-codegen -- generate` and review the generated diff.
- After an engine change run `scripts/build-wasm.sh` and commit the binary with
  the source. Never commit target, dist, staged web assets, Unity imports,
  signing credentials or build evidence.
- Keep contract changes in sync with contracts/schema.json, its bridge symlink
  and bridge tests. Keep packages/bridge/deployments.json tied to an actual
  deployment. Investigate any class hash mismatch before changing the record.
- Exercise changes with `./prove.sh`. Set CHROMIUM for real UI checks. For
  Android changes also run the store checks described in README.md.
- Use explicit git paths. Keep changes free of new code comments. Put operating
  instructions and feature navigation in README.md.

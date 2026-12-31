# zKube Realms

Play Campaign and Daily in a Three.js browser client or the Unity Android store app.
Both use the same Rust engine, campaign, artwork, translations and fonts. The web
client also supports a Realms account and signed Daily runs on Athanor.

```text
fixtures/ + assets/ ── zkube-codegen ──► generated tables and Unity bindings
      │                                           │
      ├── Sharp + Vite ──► apps/web ◄── WASM ─────┤
      └── Unity import ──► apps/unity ◄── native ─┴── zkube-core-ffi
                              zkube-core-ffi ◄── zkube-core-host ◄── zkube-core

apps/web ── packages/bridge + packages/athanor-sdk ──► Athanor RPC
                                                        │
                                      contracts/cairo + contracts/vrf-verifier
```

## Run the web client

Use Node 22 and the pnpm version pinned in package.json. From the repository root run

```sh
corepack enable
pnpm install --frozen-lockfile
pnpm --filter @zkube/web dev
```

Open the URL Vite prints. The dev and production commands stage the assets first.
Sharp converts images to WebP. The sync script reads the committed Unity protocol
and words tables, combines them with the shared catalog and copies audio, fonts
and licenses. Keep the whole checkout available during the build.

| At / | How to play |
| --- | --- |
| Daily | Choose today's challenge. Tap to finish a Guardian line, advance or skip. Drag a block sideways, tap a goal for its rules, use a charged ability on its target or reroll the next row. |
| Pause | Resume, retry local play, end the run or go Home. Ending a signed Daily submits the moves. Retry from the results if submission fails. |
| Campaign | Switch Realms with the arrows and choose an unlocked trial. Results show stars and offer Retry, Map or the next unlocked level. |
| Profile | Connect a Realms account, review progress and confirm an earned emblem or frame. |
| Settings | Choose language, text size, motion, music and effects. Open How to play for lessons. |

## Deploy app.zkube.xyz

Connect the repository to Vercel with **apps/web** as the project root and include
files outside that directory. Use the workspace lockfile and the build settings in
[vercel.json](apps/web/vercel.json). Attach app.zkube.xyz in Domains and point
DNS at the target Vercel supplies. The equivalent local release command is
`pnpm --filter @zkube/web build`. Serve its dist directory at the origin root
with byte ranges for MP3s. No native compiler or external checkout is needed.

HTML routes fall back to index.html. Assets and fonts are immutable for a year,
so publish changed static files under fresh URLs. The WASM revalidates.
Set VITE_IDENTITY at build time to override the devnet identity service.
The service must allow the deployed origin and support its passkey relying party.
Verify account access on the final domain before enabling signed play for users.

## Athanor

[The deployment record](packages/bridge/deployments.json) identifies REALMS_DEV_2,
its RPC, Herald, AthanorGameRegistry address, RealmsAccount class hash, game
address, class hashes, gas limit, VRF key and entrypoint policy. The SDK validates
the returned account, target and chain before signing. The bridge packs moves and
Campaign stars and decodes board previews. The browser keeps an unfinished signed
run's moves locally until submission succeeds.

The native Cairo game uses a verified seed for Daily. It replays the submitted
moves and updates the player's best. Campaign merges reported stars and supports
a featured emblem. The Android store build uses local play, without an Athanor
account integration.

Use the Scarb and Starknet Foundry versions in
[.tool-versions](contracts/cairo/.tool-versions). For a focused check run

```sh
(cd contracts/vrf-verifier && scarb fmt --check && scarb build && scarb test)
(cd contracts/cairo && scarb fmt --check && scarb build && scarb test)
pnpm schema
```

The check compares Sierra class hashes, model members and writable entrypoints
with the recorded deployment and [schema](contracts/schema.json). The bridge
schema is a symlink. To release new classes coordinate with the Athanor operator.
Declare the verifier and game, deploy ZkubeAthanor with the verifier class hash
and operator's public key point, register the target and entrypoint policy, and
publish the schema to Herald. Record confirmed deployment values before releasing
the client. The proof never deploys or spends funds.

## Rust and generated data

Install rustup and run `rustup target add wasm32-unknown-unknown` here to use
the pinned compiler. crates/zkube-core implements game rules. The host crate
serializes native requests and the FFI crate exposes them to Unity and WASM.

```sh
cargo test --locked --workspace
cargo run --locked -p zkube-codegen -- generate
scripts/build-wasm.sh
scripts/build-wasm.sh --check
```

Commit regenerated outputs together. The check rebuilds and compares bytes with
apps/web/public/zkube_core_ffi.wasm. Web deploys use the committed binary.

## Android store build

Use Linux with Unity 6000.3.23f1, Android Build Support and the SDK, NDK, JDK
and bundletool in [toolchain.json](apps/unity/toolchain.json). Set UNITY_EDITOR
if the editor is outside Unity Hub's default path. Use Python 3 and Pillow for
the tooling tests. Run from the repository root.

```sh
rustup target add aarch64-linux-android x86_64-linux-android
python3 -m unittest discover -s apps/unity/tools/tests
python3 apps/unity/tools/build.py test
python3 apps/unity/tools/build.py android --identity store
```

The wrapper stages shared art and fonts, builds the native libraries and prepares
the scene. The store target outputs build/unity/zkube-store.aab for arm64 and
x86_64, plus inspection and provenance reports. For release signing add
`--production` and supply ZKUBE_ANDROID_VERSION_CODE, ZKUBE_ANDROID_KEYSTORE,
ZKUBE_ANDROID_KEYSTORE_PASS, ZKUBE_ANDROID_KEY_ALIAS and ZKUBE_ANDROID_KEY_PASS
through the build environment. Keep secrets outside the checkout.

## Prove the repository

After installing the web, Rust and Cairo tools run `./prove.sh`. It checks Rust
tests, generated data, WASM parity, both Cairo suites, deployment and ABI
consistency, TypeScript, the production build and Vitest. CI uses the same script.

Run `CHROMIUM=/path/to/chromium ./prove.sh` to also serve the release locally
and exercise it with Playwright on desktop, ultrawide and two phone sizes. The
browser path uses live devnet reads and needs WebGL. Logs and screenshots go in
.proof/. Passkey sign-in, signed writes and the licensed Unity editor are separate
checks.

# zKube

zKube is a falling-block puzzle game with two onchain backends.

| Backend | Where to play | What runs onchain |
| --- | --- | --- |
| [Athanor](chains/athanor/cairo) · active Cairo L3 | [app.zkube.xyz](https://app.zkube.xyz) in the responsive [Three.js WebGL client](apps/web) | The native Cairo contract `ZkubeAthanor` verifies Daily randomness, executes replays, settles scores and stores profile progress. |
| [Solana](chains/solana) · Anchor Arena | **zKube: Arena** in [Unity](apps/unity) on Android | The [Anchor program](chains/solana/programs/solana) handles paid Daily entries, runs, boards, claims and Campaign saves. The Arena stack is preserved here from z-korp/zkube-solana. |

**Local play.** The browser runs [zkube-core](crates/zkube-core) through a 133 KB
WASM module. Unity calls the same Rust engine through native FFI. This lets
Campaign work offline and the board animate at 60 fps without waiting for a
transaction. **zKube: Realms**, the Unity store build, plays locally without
an Athanor account. Signed web Daily results become final when Cairo replays
the submitted actions.

## Run the web client

Use Node 24 and the pnpm version pinned in package.json. From the repository root run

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
| Daily | Choose today's challenge. Tap to finish a Guardian line, advance or skip. Drag sideways to preview a landing and any full row. Tap a goal for its rules or reroll the next row. Arm a bonus and slide to aim. Release on a block (any occupied row for Wave) to commit. Release outside, tap outside, tap the bonus again, use the cancel pill, right-click or press Escape to cancel. |
| Pause | Press Escape to pause or resume when no bonus is armed. Resume, retry local play, end the run or go Home. Ending a signed Daily submits the moves. Retry from the results if submission fails. |
| Campaign | Switch Realms with the arrows and choose an unlocked trial. Results show stars and offer Retry, Map or the next unlocked level. |
| Profile | Connect a Realms account, review progress and confirm an earned emblem or frame. |
| Settings | Change language in place, adjust text size, motion, music and effects. Open How to play for lessons. |

## Deploy app.zkube.xyz

Connect the repository to Vercel with **apps/web** as the project root and include
files outside that directory. Use the workspace lockfile and the build settings in
[vercel.json](apps/web/vercel.json). Attach app.zkube.xyz in Domains and point
DNS at the target Vercel supplies. The equivalent local release command is
`pnpm --filter @zkube/web build`. Serve its dist directory at the origin root
with byte ranges for MP3s. No native compiler or external checkout is needed.

HTML routes fall back to index.html. Assets and fonts are immutable for a year,
so publish changed static files under fresh URLs. The WASM revalidates.
On staging, enable game sign-in in Play, then open Profile on
[the staging game](https://zkube.dev-realms.party) and choose Sign in to Realms.
Verify the passkey on the game page. The tab holds the private key in memory.
Closing the tab discards it but leaves its slot occupied across approved Realms
games. Revoke unused keys in Play. Other origins keep local play available.

## Athanor execution and settlement

The [bridge](chains/athanor/bridge) encodes game calls and the
[Athanor SDK](packages/athanor-sdk) handles the browser account.

1. A signed `daily_seed` opens a run with randomness checked by the
   [ECVRF verifier](chains/athanor/vrf-verifier).
2. The read-only `preview` returns the board for a seed, day and action list.
   `replay_daily` executes up to 100 actions against the stored seed, settles
   the run and updates the player's best.
3. `replay_campaign` merges reported stars, keeping the higher count per level.
   `set_featured_emblem` saves the profile emblem and frame.
4. The contract emits `RowSet` events for Herald to index.


[The deployment record](chains/athanor/bridge/deployments.json) identifies REALMS_DEV_2,
its RPC, Herald, AthanorGameRegistry address, RealmsAccount class hash, game
address, class hashes, gas limit, VRF key and entrypoint policy. The SDK validates
the returned account, target and chain before signing. The bridge packs moves and
Campaign stars and decodes board previews. The browser keeps an unfinished signed
run's moves until RPC reports successful acceptance, a settled run and a
profile that no longer points to that run. Retry and reload check the pending
transaction hash before signing again.

After Profile login, Home shows Resume for an open Daily. Herald streams the
account's profile, run and daily best into the display. Provisional changes
can roll back. Only RPC confirms saves. Leaving the page closes the streams.

Use the Scarb and Starknet Foundry versions in
[.tool-versions](chains/athanor/cairo/.tool-versions). For a focused check run

```sh
(cd chains/athanor/vrf-verifier && scarb fmt --check && scarb build && scarb test)
(cd chains/athanor/cairo && scarb fmt --check && scarb build && scarb test)
pnpm schema
```

The check compares Sierra class hashes, model members and writable entrypoints
with the recorded deployment and [schema](chains/athanor/schema.json). The bridge
schema is a symlink. To release new classes coordinate with the Athanor operator.
Declare the verifier and game, deploy ZkubeAthanor with the verifier class hash
and operator's public key point, register the target and entrypoint policy, and
publish the schema to Herald. Record confirmed deployment values before releasing
the client. The proof never deploys or spends funds.

## Solana Arena

The [Cloudflare Worker](chains/solana/services) serves standings from indexed run
data and runs a scheduled keeper. The program owns settlement. The
[operator CLI and IDL](chains/solana/tools/chain) share
[chain configuration](chains/solana/shared/chain.ts) with the Worker.
See the [Arena guide](chains/solana/README.md) for gameplay, the
[deck](chains/solana/deck/zkube-arena.pdf) and
[dApp Store metadata](apps/unity/dapp-store) for distribution.

Run from the root with Agave installed. The tests build the Node modules,
Worker bundle and SBF program locally. The loader checks use the compiled
program without deploying it.

```sh
NO_DNA=1 pnpm --filter @zkube/solana test
NO_DNA=1 pnpm --filter @zkube/solana chain --help
```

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

## Android builds

Use Linux with Unity 6000.3.23f1, Android Build Support and the SDK, NDK, JDK
and bundletool in [toolchain.json](apps/unity/toolchain.json). Set UNITY_EDITOR
if the editor is outside Unity Hub's default path. Use Python 3 and Pillow for
the tooling tests. Run from the repository root.

```sh
rustup target add aarch64-linux-android x86_64-linux-android
python3 -m unittest discover -s apps/unity/tools/tests
python3 apps/unity/tools/build.py test
python3 apps/unity/tools/build.py android --identity store
python3 apps/unity/tools/build.py android --identity money
```

The wrapper stages shared art and fonts, builds the native libraries and prepares
the scene. The money target verifies the native wallet plugin and builds
`build/unity/zkube.apk` for arm64 devices. The default store target outputs
`build/unity/zkube-store.aab` for arm64 and x86_64. Each build includes
inspection and provenance reports. For release signing add
`--production` and supply ZKUBE_ANDROID_VERSION_CODE, ZKUBE_ANDROID_KEYSTORE,
ZKUBE_ANDROID_KEYSTORE_PASS, ZKUBE_ANDROID_KEY_ALIAS and ZKUBE_ANDROID_KEY_PASS
through the build environment. Keep secrets outside the checkout.

## Prove the repository

Install the web, Rust and Cairo tools plus Agave 4.1.2 for `cargo build-sbf`.
Run `./prove.sh` from the root. It checks Rust
tests, generated data, WASM parity, both Cairo suites, deployment and ABI
consistency, TypeScript, the web and Arena builds and Vitest. CI uses the same script.

Run `CHROMIUM=/path/to/chromium ./prove.sh` to also serve the release locally
and exercise it with Playwright on desktop, ultrawide and two phone sizes. The
browser path uses live devnet reads and needs WebGL. Logs and screenshots go in
.proof/. Chromium also exercises Profile with a virtual passkey, the local
build served under the staging origin and intercepted identity responses.
Live enrollment, signed writes and the licensed Unity editor are separate checks.

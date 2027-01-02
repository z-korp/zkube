import { hash, num } from "starknet";
import { createAthanorClient, jsonRpcCall } from "@zkube/athanor-sdk";
import { zkube, _platform } from "@zkube/bridge/deployments.json";
import {
  dailySeed,
  preview,
  decodeBoard,
  decodeRow,
  unpackStars,
  replayDaily,
  replayCampaign,
  setFeaturedEmblem,
  type Move,
} from "@zkube/bridge";
import type { Board } from "./engine";

async function view(entrypoint: string, ...args: string[]) {
  return jsonRpcCall<string[]>(zkube.rpcUrl, "starknet_call", {
    block_id: "latest",
    request: {
      contract_address: zkube.address,
      entry_point_selector: hash.getSelectorFromName(entrypoint),
      calldata: args.map((a) => num.toHex(a)),
    },
  });
}
async function inspect(seed: bigint, day: number, moves: Move[]) {
  const call = preview(seed, day, moves);
  return decodeBoard(await view(call.entrypoint, ...call.calldata));
}
export async function verify(day: number) {
  const chain = await jsonRpcCall<string>(zkube.rpcUrl, "starknet_chainId", []);
  const board = await inspect(1n, day, []);
  if (
    BigInt(chain) !== BigInt(zkube.chainId) ||
    !board.grid.some(Boolean) ||
    board.finished ||
    board.score !== 0
  )
    throw Error("Invalid opening");
}
export async function connect(today: () => number, changed: () => void) {
  const client = createAthanorClient({
    ...zkube,
    confirm,
    registryAddress: _platform.registry,
    accountClassHash: _platform.accountClassHash,
    identityUrl:
      (import.meta as ImportMeta & { env: Record<string, string> }).env
        .VITE_IDENTITY || "https://play.dev-realms.party/api",
  });

  const address = await client.login();
  const actor = BigInt(address);
  const moveKey = (id: bigint) => [zkube.address, address, id].join("/");
  async function readProfile() {
    const [next, active, stars, emblem, frame, best] = await view(
      "profile",
      address,
    );
    return {
      next: BigInt(next),
      active: BigInt(active),
      stars: BigInt(stars),
      emblem: Number(emblem),
      frame: Number(frame),
      best: Number(best),
    };
  }
  async function readRun(id: bigint) {
    const [day, seed, state] = await view("run", address, String(id));
    return { day: Number(day), seed: BigInt(seed), state: Number(state) };
  }
  let confirmed = await readProfile();
  type Row = ReturnType<typeof decodeRow>;
  let indexed: Row | undefined;
  const runs = new Map<bigint, Row>(),
    bests = new Map<bigint, Row>();
  let closed = false;
  let settledRun = 0n;
  function profile() {
    const p = indexed
      ? {
          active: indexed.active_run_id,
          stars: indexed.campaign_stars,
          emblem: Number(indexed.featured_emblem),
          frame: Number(indexed.featured_frame_tier),
          best: Number(indexed.best_daily_score),
        }
      : confirmed;
    const run = runs.get(p.active);
    const best = bests.get(run?.day_id ?? BigInt(today()));
    return {
      active: run?.state === 1n ? 0n : p.active,
      stars: p.stars,
      emblem: p.emblem,
      frame: p.frame,
      best: Math.max(p.best, Number(best?.best_score ?? 0)),
    };
  }
  function watch(model: string, apply: (rows: Row[]) => void) {
    return client.subscribeRows<Record<string, string>>(
      model,
      (rows) => {
        if (closed) return;
        const selected: Row[] = [];
        for (const row of rows.values()) {
          try {
            if (BigInt(row.actor) === actor)
              selected.push(decodeRow(model, row));
          } catch {
            continue;
          }
        }
        const before = profile();
        apply(selected);
        const after = profile();
        if (
          (Object.keys(before) as (keyof typeof before)[]).some(
            (k) => before[k] !== after[k],
          )
        )
          changed();
      },
      0,
    );
  }
  const stops = [
    watch("PlayerProfile", (rows) => {
      indexed = rows[0];
    }),
    watch("ZkubeRun", (rows) => {
      runs.clear();
      for (const row of rows) runs.set(row.run_id, row);
    }),
    watch("DailyBest", (rows) => {
      bests.clear();
      for (const row of rows) bests.set(row.day_id, row);
    }),
  ];
  function disconnect() {
    if (closed) return;
    closed = true;
    for (const stop of stops) stop();
    client.logout();
  }
  async function confirm(name: string, data: readonly string[]) {
    const id = BigInt(data[0]);
    for (let i = 0; i < 60; i++) {
      const p = await readProfile();
      let matches = false;
      if (name === "daily_seed" && p.active && p.next === p.active + 1n) {
        const run = await readRun(p.active);
        matches = run.state === 0 && run.day === Number(id);
      } else if (name === "replay_daily" && p.active !== id) {
        matches = (await readRun(id)).state === 1;
        if (matches) {
          localStorage.removeItem(moveKey(id));
          settledRun = id;
        }
      } else if (name === "replay_campaign") {
        const stars = unpackStars(p.stars);
        matches = unpackStars(id).every((n, i) => stars[i] >= n);
      } else if (name === "set_featured_emblem") {
        matches = p.emblem === Number(id) && p.frame === Number(data[1]);
      }
      if (matches) {
        confirmed = p;
        indexed = undefined;
        if (!closed) changed();
        return;
      }
      await new Promise((resolve) => setTimeout(resolve, 500));
    }
    throw Error("State not settled");
  }
  function send(call: ReturnType<typeof replayDaily>) {
    return client.callOpen(call.entrypoint, call.calldata);
  }
  async function daily(today: number) {
    if (!(await client.reconcile())) confirmed = await readProfile();
    if (!confirmed.active) {
      const call = dailySeed(today);
      await client.callVrf(call.entrypoint, call.calldata);
    }
    const { active } = confirmed;
    if (!active) throw Error("No open run");
    const { day, seed, state } = await readRun(active);
    if (!day || state !== 0) throw Error("No open run");
    const key = moveKey(active);
    let moves: Move[] = JSON.parse(localStorage.getItem(key) ?? "[]");
    async function board(move?: Move): Promise<Board> {
      const list = move ? [...moves, move] : moves;
      const result = await inspect(seed, day, list);
      localStorage.setItem(key, JSON.stringify(list));
      moves = list;
      return {
        ...result,
        phase: result.finished ? 4 : 1,
        bonus: result.guardian,
        moves: list.filter((m) => m.type === "Slide").length,
        action: list.length,
        counter: 0,
        progress: [],
        stars: 0,
        dailyScore: result.score,
        objective: result.theme,
      };
    }
    let finishing: Promise<void> | undefined;
    async function finish() {
      if (settledRun === active) return;
      finishing ??= send(replayDaily(active, moves))
        .then(() => {})
        .finally(() => {
          finishing = undefined;
        });
      return finishing;
    }
    return { board, finish, day };
  }
  return {
    address,
    daily,
    disconnect,
    get profile() {
      return profile();
    },
    sync: (stars: number[]) => send(replayCampaign(stars)),
    wear: (id: number, tier: number) => send(setFeaturedEmblem(id, tier)),
  };
}

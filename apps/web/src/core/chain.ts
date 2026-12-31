import { hash, num } from "starknet";
import { createAthanorClient } from "@zkube/athanor-sdk";
import { jsonRpcCall } from "@zkube/athanor-sdk";
import { zkube, _platform } from "@zkube/bridge/deployments.json";
import {
  dailySeed,
  preview,
  decodeBoard,
  replayDaily,
  replayCampaign,
  setFeaturedEmblem,
  type Move,
} from "@zkube/bridge";
import type { Board } from "./engine";

const client = createAthanorClient({
  ...zkube,
  registryAddress: _platform.registry,
  accountClassHash: _platform.accountClassHash,
  identityUrl:
    (import.meta as ImportMeta & { env: Record<string, string> }).env
      .VITE_IDENTITY || "https://play.dev-realms.party/api",
});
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
function send(call: ReturnType<typeof replayDaily>) {
  return client.callOpen(call.entrypoint, call.calldata);
}
export async function connect() {
  const address = await client.login();
  async function profile() {
    const [, active, stars, emblem, frame, best] = await view(
      "profile",
      address,
    );
    return {
      active: BigInt(active),
      stars: BigInt(stars),
      emblem: Number(emblem),
      frame: Number(frame),
      best: Number(best),
    };
  }
  async function daily(today: number) {
    let { active } = await profile();
    if (!active) {
      const call = dailySeed(today);
      await client.callVrf(call.entrypoint, call.calldata);
      active = (await profile()).active;
    }
    const [day, seed, state] = await view("run", address, String(active));
    if (!active || Number(state) !== 0) throw Error("No open run");
    const key = [zkube.address, address, active].join("/");
    let moves: Move[] = JSON.parse(localStorage.getItem(key) ?? "[]");
    async function board(move?: Move): Promise<Board> {
      const list = move ? [...moves, move] : moves;
      const result = await inspect(BigInt(seed), Number(day), list);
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
    async function finish() {
      await send(replayDaily(active, moves));
      localStorage.removeItem(key);
    }
    return { board, finish, day: Number(day) };
  }
  return {
    address,
    daily,
    profile: await profile(),
    sync: (stars: number[]) => send(replayCampaign(stars)),
    wear: (id: number, tier: number) => send(setFeaturedEmblem(id, tier)),
  };
}

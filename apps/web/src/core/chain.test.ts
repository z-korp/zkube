import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { hash } from "starknet";
import { zkube, _platform } from "@zkube/bridge/deployments.json";
import { realmsAccountAddress } from "../../../../packages/athanor-sdk/account";
import { subscribe } from "../../../../packages/athanor-sdk/rows";
import schema from "../../../../chains/athanor/schema.json";
import { connect } from "./chain";

vi.mock("../../../../packages/athanor-sdk/wallet", () => ({
  passkeyChallenge: () => new Uint8Array(),
  passkeyOwnerSignature: () => [],
}));

const account = realmsAccountAddress(
  "1",
  _platform.accountClassHash,
  _platform.registry,
);
const sockets: Socket[] = [];
class Socket {
  static OPEN = 1;
  readyState = 1;
  onmessage?: (event: { data: string }) => void;
  onclose?: () => void;
  constructor(readonly url: URL) {
    sockets.push(this);
  }
  close = vi.fn(() => {
    this.readyState = 3;
    this.onclose?.();
  });
  frame(sequence: number, rows: [string, Record<string, string> | null][]) {
    this.onmessage?.({
      data: JSON.stringify({ sequence, snapshot: sequence === 0, rows }),
    });
  }
}
const storage = new Map<string, string>();
const writes: string[] = [];
const hashes: string[] = [];
const accepted = {
  finality_status: "ACCEPTED_ON_L2",
  execution_status: "SUCCEEDED",
};
let status: Partial<typeof accepted> | undefined;
let profile: string[], run: string[];
const read = vi.fn((selector: string, args: string[]) => {
  if (selector === hash.getSelectorFromName("profile")) return profile;
  if (selector === hash.getSelectorFromName("run")) {
    expect(args).toEqual([account, "0x1"]);
    return run;
  }
  if (selector === hash.getSelectorFromName("preview"))
    return Array(10).fill("0");
  throw Error(selector);
});
beforeEach(() => {
  vi.useFakeTimers();
  sockets.length = writes.length = hashes.length = 0;
  storage.clear();
  read.mockClear();
  profile = ["1", "0", "0", "0", "0", "0", "0"];
  run = ["10", "12", "0", "0", "0", "0"];
  status = accepted;
  vi.stubGlobal("WebSocket", Socket);
  vi.stubGlobal("localStorage", {
    getItem: (k: string) => storage.get(k) ?? null,
    setItem: (k: string, v: string) => storage.set(k, v),
    removeItem: (k: string) => storage.delete(k),
  });
  vi.stubGlobal("sessionStorage", { getItem: () => "0x1", setItem: vi.fn() });
  vi.stubGlobal("navigator", {
    credentials: { get: async () => ({ response: {} }) },
  });
  vi.stubGlobal("fetch", async (url: string, init: RequestInit) => {
    const { method, params } = JSON.parse(String(init.body));
    const reply = (value: unknown) => ({ ok: true, json: async () => value });
    if (url.endsWith("/challenge")) return reply({ owner: {} });
    if (url.endsWith("/device"))
      return reply({
        account,
        realmsId: "1",
        target: zkube.address,
        chainId: zkube.chainId,
      });
    expect(url).toBe(zkube.rpcUrl);
    switch (method) {
      case "starknet_chainId":
        return reply({ result: zkube.chainId });
      case "starknet_getNonce":
        return reply({ result: "0x0" });
      case "starknet_addInvokeTransaction":
        writes.push(params.invoke_transaction.calldata[2]);
        return reply({ result: { transaction_hash: "0x" + writes.length } });
      case "starknet_getTransactionStatus":
        hashes.push(params.transaction_hash);
        if (!status) throw Error("offline");
        return reply({ result: status });
      case "starknet_call":
        expect(params.block_id).toBe("latest");
        return reply({
          result: read(
            params.request.entry_point_selector,
            params.request.calldata,
          ),
        });
      default:
        throw Error(method);
    }
  });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});
const login = (changed = vi.fn()) => connect(() => 10, changed);
const active = ["2", "1", "0", "0", "0", "0", "0"];

test("Daily waits through pre-confirmation, missing execution and stale profile and run", async () => {
  const user = await login();
  status = { ...accepted, finality_status: "PRE_CONFIRMED" };
  const result = user.daily(10);
  await vi.advanceTimersByTimeAsync(0);
  expect(read).toHaveBeenCalledTimes(2);
  status = { finality_status: "ACCEPTED_ON_L2" };
  await vi.advanceTimersByTimeAsync(500);
  expect(read).toHaveBeenCalledTimes(2);
  status = accepted;
  await vi.advanceTimersByTimeAsync(500);
  expect(read).toHaveBeenCalledTimes(3);
  profile = active;
  run = ["0", "0", "0"];
  await vi.advanceTimersByTimeAsync(500);
  run = ["10", "12", "0"];
  await vi.advanceTimersByTimeAsync(500);
  expect((await result).day).toBe(10);
  expect(writes).toEqual([hash.getSelectorFromName("daily_seed")]);
  expect(hashes).toEqual(["0x1", "0x1", "0x1"]);
  expect(storage.size).toBe(0);
  user.disconnect();
});

test("reloading a pending seed reconciles its hash before opening a run", async () => {
  const user = await login();
  status = undefined;
  await expect(user.daily(10)).rejects.toThrow("offline");
  user.disconnect();
  status = accepted;
  profile = active;
  const next = await login();
  expect((await next.daily(10)).day).toBe(10);
  expect(writes).toEqual([hash.getSelectorFromName("daily_seed")]);
  expect(hashes).toEqual(["0x1", "0x1"]);
  next.disconnect();
});

test("finish retry keeps moves through stale settlement and never replays twice", async () => {
  profile = active;
  const user = await login();
  const daily = await user.daily(10);
  await daily.board({ type: "Reroll" });
  const key = [zkube.address, account, 1].join("/");
  status = undefined;
  await expect(daily.finish()).rejects.toThrow("offline");
  status = accepted;
  const result = daily.finish();
  await vi.advanceTimersByTimeAsync(0);
  expect(storage.get(key)).toBe('[{"type":"Reroll"}]');
  profile = ["2", "0", "0", "0", "0", "0", "0"];
  await vi.advanceTimersByTimeAsync(500);
  expect(storage.get(key)).toBe('[{"type":"Reroll"}]');
  run = ["10", "12", "1"];
  await vi.advanceTimersByTimeAsync(500);
  await result;
  await daily.finish();
  expect(storage.size).toBe(0);
  expect(writes).toEqual([hash.getSelectorFromName("replay_daily")]);
  expect(hashes).toEqual(["0x1", "0x1"]);
  user.disconnect();
});

test.each([
  "https://example.org",
  "wss://example.org/",
  "wss://example.org/stream",
])("canonical stream from %s", (url) => {
  const stop = subscribe(url, "zkube", "PlayerProfile", 0, vi.fn());
  expect(sockets[0].url.href).toBe(
    "wss://example.org/stream?slug=zkube&model=PlayerProfile&gameId=0",
  );
  stop();
});

test("actor, run and day select live rows, handle rollback and stop reconnecting", async () => {
  const changed = vi.fn();
  const user = await login(changed);
  expect(sockets.map((s) => s.url.href)).toEqual(
    schema.models.map(
      (m) =>
        "wss://herald-core.dev-realms.party/stream?slug=zkube&model=" +
        m.name +
        "&gameId=0",
    ),
  );
  function row(index: number, fields: Record<string, string>) {
    const m = schema.models[index];
    return {
      ...Object.fromEntries(
        [...m.keys, ...m.members].map((f) => [f.name, "0x0"]),
      ),
      actor: account,
      ...fields,
    };
  }
  sockets[0].frame(0, [
    ["other", row(0, { actor: "0x2", active_run_id: "0x3" })],
  ]);
  sockets[1].frame(0, [["other", row(1, { run_id: "0x2", state: "0x1" })]]);
  sockets[2].frame(0, [
    ["other", row(2, { day_id: "0x9", best_score: "0x64" })],
  ]);
  expect(changed).toHaveBeenCalledTimes(0);
  sockets[0].frame(1, [
    ["me", row(0, { active_run_id: "0x1", featured_emblem: "0x5" })],
  ]);
  expect(user.profile).toEqual({
    active: 1n,
    emblem: 5,
    frame: 0,
    stars: 0n,
    best: 0,
  });
  sockets[1].frame(1, [["run", row(1, { run_id: "0x1", day_id: "0x9" })]]);
  expect(user.profile.best).toBe(100);
  sockets[1].frame(2, [
    ["run", row(1, { run_id: "0x1", day_id: "0x9", state: "0x1" })],
  ]);
  expect(user.profile.active).toBe(0n);
  sockets[2].frame(1, [["other", null]]);
  expect(user.profile.best).toBe(0);
  sockets[0].frame(2, [["me", null]]);
  expect(user.profile.emblem).toBe(0);
  expect(changed).toHaveBeenCalledTimes(5);
  sockets[1].frame(4, []);
  user.disconnect();
  user.disconnect();
  await vi.advanceTimersByTimeAsync(2000);
  expect(sockets.map((s) => s.readyState)).toEqual([3, 3, 3]);
  await expect(user.wear(1, 1)).rejects.toThrow("Login required");
});

test("accepted revert keeps moves and allows a new submission", async () => {
  profile = active;
  const user = await login();
  const daily = await user.daily(10);
  await daily.board({ type: "Reroll" });
  status = { ...accepted, execution_status: "REVERTED" };
  await expect(daily.finish()).rejects.toThrow("Reverted 0x1");
  expect([...storage.values()]).toEqual(['[{"type":"Reroll"}]']);
  status = accepted;
  profile = ["2", "0", "0", "0", "0", "0", "0"];
  run = ["10", "12", "1"];
  await Promise.all([daily.finish(), daily.finish()]);
  expect(hashes).toEqual(["0x1", "0x2"]);
  expect(storage.size).toBe(0);
  user.disconnect();
});

test("profile writes wait for the requested frame and merged stars", async () => {
  const user = await login();
  const worn = user.wear(3, 2);
  await vi.advanceTimersByTimeAsync(0);
  expect(storage.size).toBe(1);
  profile = ["1", "0", "0", "3", "2", "0", "0"];
  await vi.advanceTimersByTimeAsync(500);
  await worn;
  expect(user.profile.frame).toBe(2);
  const synced = user.sync([2, ...Array(99).fill(0)]);
  await vi.advanceTimersByTimeAsync(0);
  expect(storage.size).toBe(1);
  profile = ["1", "0", "3", "3", "2", "0", "0"];
  await vi.advanceTimersByTimeAsync(500);
  await synced;
  expect(user.profile.stars).toBe(3n);
  expect(storage.size).toBe(0);
  expect(writes).toEqual(
    ["set_featured_emblem", "replay_campaign"].map((name) =>
      hash.getSelectorFromName(name),
    ),
  );
  user.disconnect();
});

import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { hash } from "starknet";
import { zkube, _platform } from "@zkube/bridge/deployments.json";
import { realmsAccountAddress } from "../../../../packages/athanor-sdk/account";
import { subscribe } from "../../../../packages/athanor-sdk/rows";
import schema from "../../../../chains/athanor/schema.json";
import { connect, prepareLogin } from "./chain";

const origin = "https://zkube.dev-realms.party";
const challenge = {
  id: Buffer.alloc(32, 1).toString("base64url"),
  challenge: Buffer.alloc(32, 255).toString("base64url"),
  rpId: "dev-realms.party",
};
const assertion = {
  rawId: Uint8Array.of(251, 255).buffer,
  response: {
    authenticatorData: Uint8Array.of(255, 254).buffer,
    clientDataJSON: Uint8Array.of(123, 125).buffer,
    signature: Uint8Array.of(48, 6, 2, 1, 1, 2, 1, 2).buffer,
    userHandle: Uint8Array.of(0, 255).buffer,
  },
};
const prompt = vi.fn(async (): Promise<typeof assertion | null> => assertion);
const reply = (value: unknown, status = 200) =>
  ({ ok: status === 200, status, json: async () => value }) as Response;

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
  const browser = { isSecureContext: true, location: { origin } };
  vi.stubGlobal("window", Object.assign(browser, { top: browser }));
  prompt.mockClear();
  vi.stubGlobal("navigator", { credentials: { get: prompt } });
  vi.stubGlobal(
    "fetch",
    vi.fn(async (url: string, init: RequestInit) => {
      const { method, params } = JSON.parse(String(init.body));
      if (url.endsWith("/challenge")) return reply(challenge);
      if (url.endsWith("/device"))
        return reply({
          account,
          realmsId: "0x1",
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
    }),
  );
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});
const login = async (changed = vi.fn()) =>
  connect(await prepareLogin(), () => 10, changed);

test("staging login pins the reviewed registry and game release", () => {
  expect(_platform).toMatchObject({
    registry:
      "0x327aafc20f3e2a55d47eb2091d4032d6960b15db8623f9ad9d4d74cdf08fa77",
    accountClassHash:
      "0xebf6d52c727213931782c0c7c1501fd4bed74a0256911aa5e40866439e1054",
  });
  expect(zkube).toMatchObject({
    commit: "c26432f01a68b307387d1053615eda4d0c89a386",
    address: "0x192a35f9e27cfd69ea9439f4addff1f53e0f8751fd8a467b148f285b7ea113",
    chainId: "0x5245414c4d535f4445565f32",
  });
});

test("native login prompts synchronously and posts the unmodified assertion before RPC", async () => {
  const ready = await prepareLogin();
  expect(prompt).not.toHaveBeenCalled();
  const result = connect(ready, () => 10, vi.fn());
  expect(prompt.mock.calls).toEqual([
    [
      {
        publicKey: {
          challenge: new Uint8Array(32).fill(255),
          rpId: challenge.rpId,
          userVerification: "required",
        },
      },
    ],
  ]);
  const user = await result;
  const calls = vi.mocked(fetch).mock.calls;
  const request = {
    gameSlug: "zkube",
    deviceKey: expect.stringMatching(/^0x[1-9a-f][0-9a-f]*$/),
    registryAddress: _platform.registry,
  };
  for (const [i, path] of ["challenge", "device"].entries()) {
    const [url, init] = calls[i];
    expect(url).toBe("https://play.dev-realms.party/api/" + path);
    expect(init).toEqual({
      method: "POST",
      credentials: "omit",
      redirect: "error",
      headers: { "Content-Type": "application/json" },
      signal: expect.any(AbortSignal),
      body: expect.any(String),
    });
    expect(JSON.parse(String(init?.body))).toEqual(
      i === 0
        ? request
        : {
            ...request,
            deviceKey: JSON.parse(String(calls[0][1]?.body)).deviceKey,
            id: challenge.id,
            credentialId: "-_8",
            authenticatorData: "__4",
            clientDataJSON: "e30",
            signature: "MAYCAQECAQI",
            userHandle: "AP8",
          },
    );
  }
  expect(calls[2][0]).toBe("https://rpc.dev-realms.party/rpc/v0_10_2");
  expect(JSON.parse(String(calls[2][1]?.body)).method).toBe("starknet_chainId");
  expect(user.address).toBe(account);
  expect(storage.size).toBe(0);
  await expect(connect(ready, () => 10, vi.fn())).rejects.toThrow("expired");
  expect(prompt).toHaveBeenCalledTimes(1);
  await user.wear(0, 0);
  const invoke = calls
    .map(([, init]) => JSON.parse(String(init?.body)))
    .find((call) => call.method === "starknet_addInvokeTransaction")
    .params.invoke_transaction;
  expect(invoke.signature[0]).toBe(
    JSON.parse(String(calls[0][1]?.body)).deviceKey,
  );
  expect(invoke.sender_address).toBe(account);
  expect(invoke.calldata[1]).toBe(zkube.address);
  user.disconnect();
});

test.each([
  { location: { origin: "https://other.dev-realms.party" } },
  { top: {} },
  { isSecureContext: false },
])("rejects unsupported context %j", async (patch) => {
  Object.assign(window, patch);
  await expect(login()).rejects.toThrow("unsupported");
  expect(fetch).not.toHaveBeenCalled();
});

test.each([
  { rpId: "play.dev-realms.party" },
  { id: "bad" },
  { challenge: challenge.challenge + "=" },
  { owner: {} },
])("rejects invalid options %j", async (patch) => {
  vi.mocked(fetch).mockResolvedValueOnce(reply({ ...challenge, ...patch }));
  await expect(login()).rejects.toThrow("Invalid challenge");
  expect(prompt).not.toHaveBeenCalled();
});

test("cancelled or incomplete assertions never enroll", async () => {
  prompt
    .mockResolvedValueOnce(null)
    .mockRejectedValueOnce(new DOMException("cancel", "NotAllowedError"))
    .mockResolvedValueOnce({
      ...assertion,
      response: { ...assertion.response, userHandle: new ArrayBuffer(0) },
    });
  await expect(login()).rejects.toThrow("Cancelled");
  await expect(login()).rejects.toThrow("cancel");
  await expect(login()).rejects.toThrow("Missing assertion bytes");
  expect(vi.mocked(fetch).mock.calls.map(([url]) => url)).toEqual(
    Array(3).fill("https://play.dev-realms.party/api/challenge"),
  );
});

test("expired options cannot open the prompt", async () => {
  const ready = await prepareLogin();
  vi.advanceTimersByTime(120000);
  await expect(connect(ready, () => 10, vi.fn())).rejects.toThrow("expired");
  expect(prompt).not.toHaveBeenCalled();
});

test.each([
  [400, "malformed"],
  [403, "denied"],
  [409, "consumed"],
  [409, "device_limit"],
  [410, "expired"],
  [429, "throttled"],
  [503, "unavailable"],
] as const)("enrollment %i %s", async (status, error) => {
  vi.mocked(fetch)
    .mockResolvedValueOnce(reply(challenge))
    .mockResolvedValueOnce(reply({ error }, status));
  await expect(login()).rejects.toThrow(error);
  expect(fetch).toHaveBeenCalledTimes(2);
  expect(sockets).toHaveLength(0);
});

test("lost enrollment retries with a fresh assertion on the same key", async () => {
  vi.mocked(fetch)
    .mockResolvedValueOnce(
      reply({ ...challenge, id: Buffer.alloc(32, 2).toString("base64url") }),
    )
    .mockRejectedValueOnce(Error("offline"));
  await expect(login()).rejects.toThrow("offline");
  const user = await login();
  const bodies = vi
    .mocked(fetch)
    .mock.calls.map(([, init]) => JSON.parse(String(init?.body)));
  expect(bodies[1].deviceKey).toBe(bodies[3].deviceKey);
  expect(bodies[1].id).not.toBe(bodies[3].id);
  expect(prompt).toHaveBeenCalledTimes(2);
  user.disconnect();
});

test.each([
  [{ account: "0x2" }, "Wrong registry account"],
  [{ realmsId: undefined }, "Invalid enrollment"],
  [{ realmsId: "1" }, "Invalid enrollment"],
  [{ owner: "0x1" }, "Invalid enrollment"],
  [{ chainId: "0x1" }, "Wrong game deployment"],
  [{ target: "0x1" }, "Wrong game deployment"],
  [{}, "Wrong chain"],
] as const)("rejects mismatched deployment %j %s", async (patch, message) => {
  vi.mocked(fetch)
    .mockResolvedValueOnce(reply(challenge))
    .mockResolvedValueOnce(
      reply({
        account,
        realmsId: "0x1",
        chainId: zkube.chainId,
        target: zkube.address,
        ...patch,
      }),
    )
    .mockResolvedValueOnce(reply({ result: "0x1" }));
  await expect(login()).rejects.toThrow(message);
  expect(sockets).toHaveLength(0);
  expect(read).not.toHaveBeenCalled();
});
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

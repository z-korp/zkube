import { realmsAccountAddress } from "./account";
import { zkube, _platform } from "../../chains/athanor/bridge/deployments.json";
import { ec, hash, num, constants } from "starknet";
import { jsonRpcCall } from "./json-rpc";
export { jsonRpcCall };
import { subscribe } from "./rows";

const origin = "https://zkube.dev-realms.party";
const identityUrl = "https://play.dev-realms.party/api";
const rpId = "dev-realms.party";
const { registry: registryAddress, accountClassHash } = _platform;
type Confirm = (name: string, data: readonly string[]) => Promise<void>;
type Device = {
  account: string;
  target: string;
  chainId: constants.StarknetChainId;
  key: string;
  deviceKey: string;
};

let tabKey: string | undefined;

function checkContext() {
  if (
    !window.isSecureContext ||
    window.top !== window ||
    window.location.origin !== origin ||
    !navigator.credentials?.get
  )
    throw Error("unsupported");
}

async function post(path: string, body: unknown) {
  const response = await fetch(identityUrl + path, {
    method: "POST",
    credentials: "omit",
    redirect: "error",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
    signal: AbortSignal.timeout(15000),
  });
  if (!response.ok) {
    if (response.status === 409) {
      const problem = await response.json().catch(() => null);
      throw Error(
        problem?.error === "device_limit" || problem?.code === "device_limit"
          ? "device_limit"
          : "consumed",
      );
    }
    const errors: Record<number, string> = {
      400: "malformed",
      403: "denied",
      410: "expired",
      429: "throttled",
      503: "unavailable",
    };
    throw Error(errors[response.status] ?? "unavailable");
  }
  return response.json();
}

function encode(buffer: ArrayBuffer | null) {
  if (!buffer?.byteLength) throw Error("Missing assertion bytes");
  return btoa(String.fromCharCode(...new Uint8Array(buffer)))
    .replaceAll("+", "-")
    .replaceAll("/", "_")
    .replace(/=+$/, "");
}

function decode(value: string) {
  if (typeof value !== "string" || !/^[A-Za-z0-9_-]{43}$/.test(value))
    throw Error("Invalid challenge");
  const bytes = Uint8Array.from(
    atob(value.replaceAll("-", "+").replaceAll("_", "/") + "="),
    (c) => c.charCodeAt(0),
  );
  if (encode(bytes.buffer) !== value) throw Error("Invalid challenge");
  return bytes;
}

function felt(value: unknown): value is string {
  return (
    typeof value === "string" &&
    /^0x[0-9a-f]{1,64}$/i.test(value) &&
    BigInt(value) < constants.PRIME
  );
}

export async function prepareLogin() {
  checkContext();
  const key = (tabKey ??= num.toHex(
    ec.starkCurve.utils
      .randomPrivateKey()
      .reduce((n, b) => n * 256n + BigInt(b), 0n),
  ));
  const deviceKey = num.toHex(BigInt(ec.starkCurve.getStarkKey(key)));
  const request = { gameSlug: zkube.slug, deviceKey, registryAddress };
  const expiresAt = Date.now() + 120000;
  const options = await post("/challenge", request);
  if (options?.rpId !== rpId || Object.keys(options).length !== 3)
    throw Error("Invalid challenge");
  const { id, challenge } = options;
  decode(id);
  const bytes = decode(challenge);
  let used = false;
  return {
    expiresAt,
    async login(confirm: Confirm) {
      checkContext();
      if (used || Date.now() >= expiresAt) throw Error("expired");
      used = true;
      const credential = (await navigator.credentials.get({
        publicKey: { challenge: bytes, rpId, userVerification: "required" },
      })) as PublicKeyCredential | null;
      if (!credential) throw new DOMException("Cancelled", "NotAllowedError");
      const assertion = credential.response as AuthenticatorAssertionResponse;
      const result = await post("/device", {
        ...request,
        id,
        credentialId: encode(credential.rawId),
        authenticatorData: encode(assertion.authenticatorData),
        clientDataJSON: encode(assertion.clientDataJSON),
        signature: encode(assertion.signature),
        userHandle: encode(assertion.userHandle),
      });
      const { realmsId, account, target, chainId } = result ?? {};
      if (
        ![realmsId, account, target, chainId].every(felt) ||
        Object.keys(result).length !== 4
      )
        throw Error("Invalid enrollment");
      if (
        BigInt(target) !== BigInt(zkube.address) ||
        BigInt(chainId) !== BigInt(zkube.chainId)
      )
        throw Error("Wrong game deployment");
      if (
        BigInt(
          realmsAccountAddress(realmsId, accountClassHash, registryAddress),
        ) !== BigInt(account)
      )
        throw Error("Wrong registry account");
      const chain = await rpc<string>("chainId", []);
      if (!felt(chain) || BigInt(chain) !== BigInt(chainId))
        throw Error("Wrong chain");
      return createAthanorClient(
        { account, target, chainId, key, deviceKey },
        confirm,
      );
    },
  };
}

function signedCall(
  device: Device,
  gas: number,
  nonce: string,
  name: string,
  data: readonly string[],
) {
  const calldata = [
    "0x1",
    device.target,
    hash.getSelectorFromName(name),
    num.toHex(data.length),
    ...data.map((value) => num.toHex(value)),
  ];
  const empty = { max_amount: 0n, max_price_per_unit: 0n };
  const bounds = {
    l1_gas: empty,
    l1_data_gas: empty,
    l2_gas: { ...empty, max_amount: BigInt(gas) },
  };
  const digest = hash.calculateInvokeTransactionHash({
    senderAddress: device.account,
    version: "0x3",
    compiledCalldata: calldata,
    chainId: device.chainId,
    nonce,
    resourceBounds: bounds,
    tip: 0,
    paymasterData: [],
    accountDeploymentData: [],
    nonceDataAvailabilityMode: 0,
    feeDataAvailabilityMode: 0,
  });
  const { r, s } = ec.starkCurve.sign(digest, device.key);
  return {
    transaction_hash: digest,
    invoke_transaction: {
      type: "INVOKE",
      version: "0x3",
      sender_address: device.account,
      calldata,
      nonce,
      tip: "0x0",
      resource_bounds: Object.fromEntries(
        Object.entries(bounds).map(([kind, bound]) => [
          kind,
          {
            max_amount: num.toHex(bound.max_amount),
            max_price_per_unit: "0x0",
          },
        ]),
      ),
      signature: [device.deviceKey, num.toHex(r), num.toHex(s)],
      paymaster_data: [],
      account_deployment_data: [],
      nonce_data_availability_mode: "L1",
      fee_data_availability_mode: "L1",
    },
  };
}

async function rpc<T>(method: string, params: unknown): Promise<T> {
  return jsonRpcCall<T>(
    zkube.rpcUrl,
    "starknet_" + method,
    params,
    (url, init) => fetch(url, { ...init, signal: AbortSignal.timeout(15000) }),
  );
}
function createAthanorClient(initial: Device, confirm: Confirm) {
  const gas = zkube.gasBound;
  let device: Device | undefined = initial;
  let queue = Promise.resolve();
  type Pending = {
    name: string;
    data: readonly string[];
    transaction_hash: string;
    invoke_transaction?: ReturnType<typeof signedCall>["invoke_transaction"];
  };
  async function settle(key: string, pending: Pending) {
    const { name, data } = pending;
    for (let attempt = 0; attempt < 60; attempt++) {
      const { transaction_hash } = pending;
      const status = await rpc<{
        finality_status: string;
        execution_status?: string;
      }>("getTransactionStatus", { transaction_hash }).catch((error) => {
        if (error.code !== 29) throw error;
      });
      if (!status && pending.invoke_transaction) await submit(key, pending);
      if (
        status &&
        ["ACCEPTED_ON_L2", "ACCEPTED_ON_L1"].includes(status.finality_status)
      ) {
        if (status.execution_status === "SUCCEEDED") {
          await confirm(name, data);
          localStorage.removeItem(key);
          return { transaction_hash, ...status };
        }
        if (status.execution_status === "REVERTED") {
          localStorage.removeItem(key);
          throw Error("Reverted " + transaction_hash);
        }
      }
      if (status?.finality_status === "REJECTED") {
        localStorage.removeItem(key);
        throw Error("Rejected " + transaction_hash);
      }
      await new Promise((resolve) => setTimeout(resolve, 500));
    }
    throw Error("Unconfirmed " + pending.transaction_hash);
  }
  async function submit(key: string, pending: Pending) {
    const result = await rpc<{ transaction_hash: string }>(
      "addInvokeTransaction",
      { invoke_transaction: pending.invoke_transaction },
    ).catch((error) => {
      if (error.code === 59) return pending;
      if (typeof error.code === "number") localStorage.removeItem(key);
      throw error;
    });
    pending.transaction_hash = result.transaction_hash;
    delete pending.invoke_transaction;
    localStorage.setItem(key, JSON.stringify(pending));
  }
  function dispatch(call?: {
    allowed: string[];
    name: string;
    data: readonly string[];
  }) {
    const run = queue.then(async () => {
      if (!device) throw Error("Login required");
      const key = [
        "athanor",
        zkube.chainId,
        zkube.address,
        num.toHex(device.account),
        "pending",
      ].join("/");
      const saved = localStorage.getItem(key);
      if (saved) {
        const pending: Pending = JSON.parse(saved);
        const receipt = await settle(key, pending);
        if (
          !call ||
          (pending.name === call.name &&
            JSON.stringify(pending.data) === JSON.stringify(call.data))
        )
          return receipt;
      }
      if (!call) return;
      const { allowed, name, data } = call;
      if (!allowed.includes(name)) throw Error("Entrypoint denied " + name);
      const nonce = await rpc<string>("getNonce", {
        contract_address: device.account,
        block_id: "pre_confirmed",
      });
      const pending: Pending = {
        name,
        data,
        ...signedCall(device, gas, nonce, name, data),
      };
      localStorage.setItem(key, JSON.stringify(pending));
      await submit(key, pending);
      return settle(key, pending);
    });
    queue = run.then(
      () => {},
      () => {},
    );
    return run;
  }
  return {
    address: initial.account,
    reconcile: () => dispatch(),
    logout: () => {
      device = undefined;
    },
    callVrf: (name: string, data: readonly string[]) =>
      dispatch({ allowed: zkube.entrypoints.vrf, name, data }),
    callOpen: (name: string, data: readonly string[]) =>
      dispatch({ allowed: zkube.entrypoints.open, name, data }),
    subscribeRows: <T>(
      model: string,
      onUpdate: (rows: ReadonlyMap<string, T>) => void,
      gameId = 0,
    ) => subscribe(zkube.heraldUrl, zkube.slug, model, gameId, onUpdate),
  };
}

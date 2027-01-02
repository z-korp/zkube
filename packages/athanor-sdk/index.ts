import { realmsAccountAddress } from "./account";
import {
  passkeyChallenge,
  passkeyOwnerSignature,
  type PasskeyOwner,
} from "./wallet";
import { ec, hash, num, type constants } from "starknet";
import { jsonRpcCall } from "./json-rpc";
export { jsonRpcCall };
import { subscribe } from "./rows";

type Options = {
  confirm: (name: string, data: readonly string[]) => Promise<void>;
  slug: string;
  address: string;
  chainId: string;
  gasBound: number;
  entrypoints: { vrf: string[]; open: string[] };
  rpcUrl: string;
  heraldUrl: string;
  identityUrl: string;
  registryAddress: string;
  accountClassHash: string;
};
interface Session {
  account: string;
  realmsId?: string;
  target: string;
  chainId: constants.StarknetChainId;
}
async function post<T>(url: string, body: unknown): Promise<T> {
  const response = await fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
    signal: AbortSignal.timeout(15000),
  });
  if (!response.ok) throw Error("Request failed " + response.status);
  return response.json();
}

async function login(options: Options) {
  const { slug: gameSlug, identityUrl, registryAddress } = options;
  const storageKey = "athanor:" + identityUrl + ":" + registryAddress;
  const key =
    sessionStorage.getItem(storageKey) ??
    num.toHex(
      ec.starkCurve.utils
        .randomPrivateKey()
        .reduce((n, b) => n * 256n + BigInt(b), 0n),
    );
  const deviceKey = ec.starkCurve.getStarkKey(key);
  const request = { gameSlug, deviceKey, registryAddress };
  const { owner, challenge, id } = await post<{
    owner: PasskeyOwner;
    challenge: string;
    id: string;
  }>(identityUrl + "/challenge", request);
  const credential = await navigator.credentials.get({
    publicKey: {
      challenge: new Uint8Array(passkeyChallenge(challenge)),
      rpId: owner.rpId,
      userVerification: "required",
    },
  });
  if (!credential) throw Error("Passkey cancelled");
  const response = (credential as PublicKeyCredential)
    .response as AuthenticatorAssertionResponse;
  const signature = passkeyOwnerSignature(owner, challenge, {
    authenticatorData: new Uint8Array(response.authenticatorData),
    clientDataJSON: new Uint8Array(response.clientDataJSON),
    signature: new Uint8Array(response.signature),
  });
  const session = await post<Session>(identityUrl + "/device", {
    ...request,
    id,
    signature,
    credentialId: credential.id,
  });
  if (
    BigInt(session.target) !== BigInt(options.address) ||
    BigInt(session.chainId) !== BigInt(options.chainId)
  )
    throw Error("Wrong game deployment");
  if (
    !session.realmsId ||
    BigInt(
      realmsAccountAddress(
        session.realmsId,
        options.accountClassHash,
        registryAddress,
      ),
    ) !== BigInt(session.account)
  )
    throw Error("Wrong registry account");
  sessionStorage.setItem(storageKey, key);
  return { ...session, key, deviceKey };
}

type Device = Awaited<ReturnType<typeof login>>;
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

export function createAthanorClient(options: Options) {
  const gas = options.gasBound;
  let device: Device | undefined;
  let queue = Promise.resolve();
  async function rpc<T>(method: string, params: unknown): Promise<T> {
    return jsonRpcCall<T>(
      options.rpcUrl,
      "starknet_" + method,
      params,
      (url, init) =>
        fetch(url, { ...init, signal: AbortSignal.timeout(15000) }),
    );
  }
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
          await options.confirm(name, data);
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
        options.chainId,
        options.address,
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
    async login() {
      const session = await login(options);
      if (BigInt(session.chainId) !== BigInt(await rpc<string>("chainId", [])))
        throw Error("Wrong chain");
      device = session;
      return session.account;
    },
    reconcile: () => dispatch(),
    logout: () => {
      device = undefined;
    },
    callVrf: (name: string, data: readonly string[]) =>
      dispatch({ allowed: options.entrypoints.vrf, name, data }),
    callOpen: (name: string, data: readonly string[]) =>
      dispatch({ allowed: options.entrypoints.open, name, data }),
    subscribeRows: <T>(
      model: string,
      onUpdate: (rows: ReadonlyMap<string, T>) => void,
      gameId = 0,
    ) => subscribe(options.heraldUrl, options.slug, model, gameId, onUpdate),
  };
}

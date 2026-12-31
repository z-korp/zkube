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
export function signedCall(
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
    type: "INVOKE",
    version: "0x3",
    sender_address: device.account,
    calldata,
    nonce,
    tip: "0x0",
    resource_bounds: Object.fromEntries(
      Object.entries(bounds).map(([kind, bound]) => [
        kind,
        { max_amount: num.toHex(bound.max_amount), max_price_per_unit: "0x0" },
      ]),
    ),
    signature: [device.deviceKey, num.toHex(r), num.toHex(s)],
    paymaster_data: [],
    account_deployment_data: [],
    nonce_data_availability_mode: "L1",
    fee_data_availability_mode: "L1",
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
  async function wait(transaction_hash: string) {
    for (let attempt = 0; attempt < 60; attempt++) {
      const status = await rpc<{
        finality_status: string;
        execution_status?: string;
      }>("getTransactionStatus", { transaction_hash }).catch((error) => {
        if (error.code !== 29) throw error;
      });
      if (status?.execution_status === "REVERTED")
        throw Error("Reverted " + transaction_hash);
      if (
        status &&
        ["PRE_CONFIRMED", "ACCEPTED_ON_L2", "ACCEPTED_ON_L1"].includes(
          status.finality_status,
        )
      )
        return { transaction_hash, ...status };
      await new Promise((resolve) => setTimeout(resolve, 500));
    }
    throw Error("Unconfirmed " + transaction_hash);
  }
  function dispatch(allowed: string[], name: string, data: readonly string[]) {
    const run = queue.then(async () => {
      if (!allowed.includes(name)) throw Error("Entrypoint denied " + name);
      if (!device) throw Error("Login required");
      const nonce = await rpc<string>("getNonce", {
        contract_address: device.account,
        block_id: "pre_confirmed",
      });
      const invoke_transaction = signedCall(device, gas, nonce, name, data);
      const result = await rpc<{ transaction_hash: string }>(
        "addInvokeTransaction",
        { invoke_transaction },
      );
      return wait(result.transaction_hash);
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
    callVrf: (name: string, data: readonly string[]) =>
      dispatch(options.entrypoints.vrf, name, data),
    callOpen: (name: string, data: readonly string[]) =>
      dispatch(options.entrypoints.open, name, data),
    subscribeRows: <T>(
      model: string,
      onUpdate: (rows: ReadonlyMap<string, T>) => void,
      gameId = 0,
    ) => subscribe(options.heraldUrl, options.slug, model, gameId, onUpdate),
  };
}

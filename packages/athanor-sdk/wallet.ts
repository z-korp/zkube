import { p256 } from "@noble/curves/nist";
import { sha256 } from "@noble/hashes/sha2";
export interface PasskeyOwner {
  origin: string;
  rpId: string;
  publicKeyX: string;
}

interface PasskeyAssertion {
  authenticatorData: Uint8Array;
  clientDataJSON: Uint8Array;
  signature: Uint8Array;
}

class PasskeyAssertionError extends Error {}

const SIGNER_WEBAUTHN = 4n;
const USER_PRESENT_AND_VERIFIED = 0b101;
const AUTHENTICATOR_DATA_LENGTH = 37;

const toHex = (value: bigint): string => `0x${value.toString(16)}`;
const bytesToBigInt = (bytes: Uint8Array): bigint =>
  bytes.length === 0
    ? 0n
    : BigInt(
        `0x${[...bytes].map((byte) => byte.toString(16).padStart(2, "0")).join("")}`,
      );
const u256 = (value: bigint): bigint[] => [
  value & ((1n << 128n) - 1n),
  value >> 128n,
];
const utf8 = (text: string): Uint8Array => new TextEncoder().encode(text);
const byteSpan = (bytes: Uint8Array): bigint[] => [
  BigInt(bytes.length),
  ...[...bytes].map(BigInt),
];

const webauthnSignerFelts = (owner: PasskeyOwner): bigint[] => [
  ...byteSpan(utf8(owner.origin)),
  ...u256(bytesToBigInt(sha256(utf8(owner.rpId)))),
  ...u256(BigInt(owner.publicKeyX)),
];

export const passkeyChallenge = (hash: string): Uint8Array => {
  const value = BigInt(hash);
  return Uint8Array.from({ length: 32 }, (_, index) =>
    Number((value >> BigInt(8 * (31 - index))) & 0xffn),
  );
};

const base64Url = (bytes: Uint8Array): string =>
  btoa(String.fromCharCode(...bytes))
    .replaceAll("+", "-")
    .replaceAll("/", "_")
    .replace(/=+$/, "");

export const passkeyOwnerSignature = (
  owner: PasskeyOwner,
  hash: string,
  assertion: PasskeyAssertion,
): string[] => {
  const { authenticatorData, clientDataJSON } = assertion;
  if (authenticatorData.length !== AUTHENTICATOR_DATA_LENGTH)
    throw new PasskeyAssertionError("passkey_extension_data");
  if (
    bytesToBigInt(authenticatorData.subarray(0, 32)) !==
    bytesToBigInt(sha256(utf8(owner.rpId)))
  )
    throw new PasskeyAssertionError("passkey_wrong_relying_party");
  const flags = authenticatorData[32]!;
  if (!isUserVerified(flags))
    throw new PasskeyAssertionError("passkey_unverified_user");
  const signCount = bytesToBigInt(authenticatorData.subarray(33, 37));
  const opening = clientDataOpening(owner, hash);
  const json = new TextDecoder().decode(clientDataJSON);
  const outro = clientDataOutro(json, opening);
  const signed = signedDigest(authenticatorData, clientDataJSON);
  const { r, s, yParity } = lowSWithParity(
    assertion.signature,
    signed,
    BigInt(owner.publicKeyX),
  );
  return [
    SIGNER_WEBAUTHN,
    ...webauthnSignerFelts(owner),
    ...byteSpan(outro),
    BigInt(flags),
    signCount,
    ...u256(r),
    ...u256(s),
    yParity,
  ].map(toHex);
};

const isUserVerified = (flags: number) =>
  (flags & USER_PRESENT_AND_VERIFIED) === USER_PRESENT_AND_VERIFIED;

const clientDataOpening = (owner: PasskeyOwner, hash: string) =>
  `{"type":"webauthn.get","challenge":"${base64Url(passkeyChallenge(hash))}","origin":"${owner.origin}"`;

const signedDigest = (
  authenticatorData: Uint8Array,
  clientDataJSON: Uint8Array,
) => sha256(new Uint8Array([...authenticatorData, ...sha256(clientDataJSON)]));

const clientDataOutro = (json: string, opening: string): Uint8Array => {
  if (!json.startsWith(opening))
    throw new PasskeyAssertionError("passkey_wrong_client_data");
  const rest = json.slice(opening.length);
  if (rest === "}") return new Uint8Array();
  if (!rest.startsWith(","))
    throw new PasskeyAssertionError("passkey_wrong_client_data");
  return utf8(rest);
};

const lowSWithParity = (
  der: Uint8Array,
  digest: Uint8Array,
  publicKeyX: bigint,
) => {
  let signature: ReturnType<typeof p256.Signature.fromDER>;
  try {
    signature = p256.Signature.fromDER(der).normalizeS();
  } catch {
    throw new PasskeyAssertionError("passkey_signature_malformed");
  }
  for (const yParity of [0n, 1n]) {
    const recovered = signature
      .addRecoveryBit(Number(yParity))
      .recoverPublicKey(digest);
    if (recovered.toAffine().x === publicKeyX)
      return { r: signature.r, s: signature.s, yParity };
  }
  throw new PasskeyAssertionError("passkey_wrong_key");
};

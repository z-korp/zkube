import { computeHashOnElements } from "@scure/starknet";
const shortString = (text: string): bigint =>
  BigInt(
    `0x${[...text].map((character) => character.charCodeAt(0).toString(16).padStart(2, "0")).join("")}`,
  );

const toHex = (value: bigint | string): string =>
  `0x${BigInt(value).toString(16)}`;

const CONTRACT_ADDRESS_PREFIX = shortString("STARKNET_CONTRACT_ADDRESS");
const ADDRESS_BOUND = 2n ** 251n - 256n;
export const realmsAccountAddress = (
  realmsId: string,
  classHash: string,
  approver: string,
): string => counterfactualAddress(realmsId, classHash, [realmsId, approver]);

const counterfactualAddress = (
  salt: string,
  classHash: string,
  calldata: readonly string[],
): string => {
  const constructorHash = computeHashOnElements([...calldata]);
  const address = computeHashOnElements([
    CONTRACT_ADDRESS_PREFIX,
    0n,
    salt,
    classHash,
    constructorHash,
  ]);
  return toHex(BigInt(address as string) % ADDRESS_BOUND);
};

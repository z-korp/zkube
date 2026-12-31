import generatedIdl from "./solana.json" with { type: "json" };
import type { Solana } from "./solana.js";

export const IDL = generatedIdl as Solana;
export type ZkubeProgram = Solana;

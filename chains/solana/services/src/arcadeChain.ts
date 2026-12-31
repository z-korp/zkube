import { ZKUBE_PROGRAM_ID } from "../../shared/chain.js";
export { ZKUBE_PROGRAM_ID };
import { PublicKey, type TransactionInstruction } from "@solana/web3.js";

import {
  DAILY_RUN_CLOSE_OFFSET,
  RUN_RECOVERY_SECONDS,
  DAILY_REWARD_CLAIM_WINDOW_SECONDS,
  PLAYER_STATE_ACCOUNT_VERSION,
  PROTOCOL_ACCOUNT_VERSION,
} from "./protocolVersions.generated.js";
import { dayIdAt } from "./zkubeCore.js";

export {
  DAILY_RUN_CLOSE_OFFSET,
  DAILY_REWARD_CLAIM_WINDOW_SECONDS,
  PLAYER_STATE_ACCOUNT_VERSION,
  PROTOCOL_ACCOUNT_VERSION,
};

export const DAILY_RECOVERY_DEADLINE_OFFSET =
  DAILY_RUN_CLOSE_OFFSET + RUN_RECOVERY_SECONDS;
export const KEEPER_RECENT_DAILY_CADENCES = 84;
export const KEEPER_PLAN_INSTRUCTION = Object.freeze({
  prepare_arena_daily: {
    instruction: "prepare_arena_daily",
    connection: "base",
    priority: 0,
  },
  finish_run: {
    instruction: "finish_run",
    connection: "ephemeral-rollup",
    priority: 1,
  },
  commit_run: {
    instruction: "commit_run",
    connection: "ephemeral-rollup",
    priority: 2,
  },
  consume_arena_run: {
    instruction: "consume_arena_run",
    connection: "base",
    priority: 3,
  },
  finalize_arena_daily: {
    instruction: "finalize_arena_daily",
    connection: "base",
    priority: 4,
  },
  close_arena_daily: {
    instruction: "close_arena_daily",
    connection: "base",
    priority: 5,
  },
  close_arena_player: {
    instruction: "close_arena_player",
    connection: "base",
    priority: 6,
  },
} as const);

export type KeeperOperation = keyof typeof KEEPER_PLAN_INSTRUCTION;

export const KEEPER_INSTRUCTION_ALLOWLIST = Object.freeze(
  Object.values(KEEPER_PLAN_INSTRUCTION).map(({ instruction }) => instruction),
);

type DailyBoardKind = "score" | "theme";

export interface KeeperPlanContext {
  dayId?: number;
  followingDayId?: number;
  owner?: PublicKey;
  runId?: bigint;
  includeArenaPlayer?: boolean;
  rentRecipient?: PublicKey;
}

export interface KeeperInstructionPlan {
  operation: KeeperOperation;
  context: KeeperPlanContext;
}

export function keeperPlan(
  operation: KeeperOperation,
  context: KeeperPlanContext,
): KeeperInstructionPlan {
  return { operation, context };
}

export function currentDayId(nowUnix: number): number {
  assertSafeTimestamp(nowUnix);
  return dayIdAt(BigInt(nowUnix));
}

export function assertCadenceId(value: number, label: string): void {
  if (!Number.isSafeInteger(value) || value < 0 || value > 0xffff_ffff) {
    throw new Error(`${label} is outside u32`);
  }
}

export function assertSafeTimestamp(value: number): void {
  if (!Number.isSafeInteger(value) || value < 0) {
    throw new Error("timestamp must be a non-negative safe integer");
  }
}

function assertLamports(value: bigint, label: string): void {
  if (value < 0n || value > 0xffff_ffff_ffff_ffffn) {
    throw new Error(`${label} is outside u64`);
  }
}

function derivePda(seed: string, ...parts: Uint8Array[]): PublicKey {
  return PublicKey.findProgramAddressSync(
    [Buffer.from(seed), ...parts.map((part) => Buffer.from(part))],
    ZKUBE_PROGRAM_ID,
  )[0];
}

export const protocolPda = () => derivePda("protocol");
export const cadenceFundingPda = () => derivePda("cadence_funding");
export const arenaDailyPda = (dayId: number) =>
  derivePda("arena_daily", u32(dayId));
export const arenaBoardPda = (daily: PublicKey, board: DailyBoardKind) =>
  derivePda("arena_board", daily.toBytes(), Buffer.from(board, "utf8"));
export const playerStatePda = (owner: PublicKey) =>
  derivePda("player", owner.toBytes());
export const arenaPlayerPda = (daily: PublicKey, owner: PublicKey) =>
  derivePda("arena_player", daily.toBytes(), owner.toBytes());
export const activeRunPda = (owner: PublicKey, runId: bigint) =>
  derivePda("run", Buffer.from("active"), owner.toBytes(), u64(runId));

function u32(value: number): Buffer {
  assertCadenceId(value, "cadence id");
  const bytes = Buffer.alloc(4);
  bytes.writeUInt32LE(value);
  return bytes;
}

function u64(value: bigint): Buffer {
  assertLamports(value, "u64 value");
  const bytes = Buffer.alloc(8);
  bytes.writeBigUInt64LE(value);
  return bytes;
}

export interface ProtocolInstructionMaterializer {
  materialize(input: {
    operation: KeeperOperation;
    context: KeeperPlanContext;
    keeper: PublicKey;
  }): Promise<readonly TransactionInstruction[]>;
}

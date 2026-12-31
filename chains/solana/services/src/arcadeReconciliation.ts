import { PublicKey } from "@solana/web3.js";

import {
  DAILY_REWARD_CLAIM_WINDOW_SECONDS,
  KEEPER_RECENT_DAILY_CADENCES,
  assertSafeTimestamp,
  currentDayId,
  keeperPlan,
  type KeeperInstructionPlan,
} from "./arcadeChain.js";

export type RunLifecycle =
  | "prepared"
  | "delegated"
  | "awaiting_vrf"
  | "playing"
  | "terminal"
  | "unavailable";
export type RunLocation = "base" | "ephemeral_rollup" | "unavailable";

export interface DailySnapshot {
  dayId: number;
  finalizedAt: number;
  runsCloseAt: number;
  recoveryDeadlineAt: number;
  entriesPaid: bigint;
  entriesScored: bigint;
  entriesExpired: bigint;
  predecessorDayId: number;
  predecessorRolloverApplied: boolean;
  payoutLamports: bigint;
}

export interface RunSnapshot {
  owner: PublicKey;
  rentPayer?: PublicKey;
  runId: bigint;
  dayId?: number;
  arenaPlayerExists: boolean;
  lifecycle: RunLifecycle;
  location: RunLocation;
  runsCloseAt?: number;
  recoveryDeadlineAt?: number;
  reservationActive: boolean;
}

export interface ClosedArenaPlayerSnapshot {
  dayId: number;
  owner: PublicKey;
  rentPayer: PublicKey;
}

export interface ProtocolSnapshot {
  paused: boolean;
  launchDayId: number;
  suspendedUntilDay: number;
  lastPreparedDay: number;
  dailies: readonly DailySnapshot[];
  runs: readonly RunSnapshot[];
  closedArenaPlayers?: readonly ClosedArenaPlayerSnapshot[];
}

export function discoverReconciliation(args: {
  snapshot: ProtocolSnapshot;
  nowUnix: number;
}): KeeperInstructionPlan[] {
  assertSafeTimestamp(args.nowUnix);
  const { snapshot, nowUnix } = args;
  const plans: KeeperInstructionPlan[] = [];
  const today = currentDayId(nowUnix);
  const oldestKeeperDay = Math.max(0, today - KEEPER_RECENT_DAILY_CADENCES);
  const newest = snapshot.dailies.find(
    ({ dayId }) => dayId === snapshot.lastPreparedDay,
  );

  const windowDone = (daily: DailySnapshot) =>
    nowUnix >= daily.runsCloseAt &&
    (daily.entriesScored + daily.entriesExpired === daily.entriesPaid ||
      nowUnix >= daily.recoveryDeadlineAt);
  if (
    snapshot.launchDayId > 0 &&
    newest &&
    newest.dayId < today &&
    newest.finalizedAt === 0 &&
    newest.entriesPaid > 0 &&
    windowDone(newest)
  ) {
    plans.push(keeperPlan("prepare_arena_daily", { dayId: today }));
  }

  for (const run of snapshot.runs) {
    if (run.dayId !== undefined && run.dayId >= oldestKeeperDay)
      appendRunPlan(plans, run, nowUnix);
  }

  for (const daily of snapshot.dailies) {
    if (daily.dayId < oldestKeeperDay) continue;
    const successor = snapshot.dailies.find(
      ({ predecessorDayId }) => predecessorDayId === daily.dayId,
    );
    if (daily.finalizedAt === 0) {
      if (
        successor &&
        successor.finalizedAt === 0 &&
        daily.predecessorRolloverApplied &&
        windowDone(daily)
      ) {
        plans.push(
          keeperPlan("finalize_arena_daily", {
            dayId: daily.dayId,
            followingDayId: successor.dayId,
          }),
        );
      }
    } else if (daily.payoutLamports === 0n) {
      plans.push(keeperPlan("close_arena_daily", { dayId: daily.dayId }));
    } else if (
      nowUnix > daily.finalizedAt + DAILY_REWARD_CLAIM_WINDOW_SECONDS &&
      newest &&
      newest.finalizedAt === 0 &&
      newest.dayId !== daily.dayId
    ) {
      plans.push(
        keeperPlan("close_arena_daily", {
          dayId: daily.dayId,
          followingDayId: newest.dayId,
        }),
      );
    }
  }

  for (const player of [...(snapshot.closedArenaPlayers ?? [])].sort(
    (left, right) =>
      left.dayId - right.dayId ||
      Buffer.compare(left.owner.toBuffer(), right.owner.toBuffer()),
  )) {
    if (player.dayId < oldestKeeperDay) continue;
    plans.push(
      keeperPlan("close_arena_player", {
        dayId: player.dayId,
        owner: player.owner,
        rentRecipient: player.rentPayer,
      }),
    );
  }

  return plans.filter(
    ({ context }) =>
      context.dayId !== undefined &&
      context.dayId >= oldestKeeperDay &&
      context.dayId <= today,
  );
}

function appendRunPlan(
  plans: KeeperInstructionPlan[],
  run: RunSnapshot,
  nowUnix: number,
): void {
  const context = {
    dayId: run.dayId,
    owner: run.owner,
    rentRecipient: run.rentPayer,
    runId: run.runId,
    includeArenaPlayer: run.arenaPlayerExists,
  } as const;
  const pastRecovery =
    run.recoveryDeadlineAt !== undefined && nowUnix >= run.recoveryDeadlineAt;

  if (
    ["delegated", "awaiting_vrf", "playing"].includes(run.lifecycle) &&
    run.location === "ephemeral_rollup" &&
    run.runsCloseAt !== undefined &&
    nowUnix >= run.runsCloseAt
  ) {
    plans.push(keeperPlan("finish_run", context));
    return;
  }
  if (run.lifecycle === "terminal" && run.location === "ephemeral_rollup") {
    plans.push(keeperPlan("commit_run", context));
    return;
  }
  if (run.location !== "base") return;
  if ((run.reservationActive && run.lifecycle === "terminal") || pastRecovery) {
    plans.push(
      keeperPlan(
        "consume_arena_run",
        pastRecovery && !run.reservationActive
          ? { ...context, includeArenaPlayer: false }
          : context,
      ),
    );
  }
}

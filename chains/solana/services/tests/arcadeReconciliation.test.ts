import { Keypair, PublicKey } from "@solana/web3.js";
import { describe, expect, it } from "vitest";

import {
  DAILY_RECOVERY_DEADLINE_OFFSET,
  DAILY_REWARD_CLAIM_WINDOW_SECONDS,
  DAILY_RUN_CLOSE_OFFSET,
  KEEPER_PLAN_INSTRUCTION,
} from "../src/arcadeChain.js";
import {
  discoverReconciliation,
  type DailySnapshot,
  type ProtocolSnapshot,
} from "../src/arcadeReconciliation.js";
import { dailyWindow } from "../src/zkubeCore.js";
const opens = (day: number) => dailyWindow(day).opensAt;

const DAY = 20_651;
const closes = (day: number) => opens(day) + DAILY_RUN_CLOSE_OFFSET;
const recoveryEnds = (day: number) =>
  opens(day) + DAILY_RECOVERY_DEADLINE_OFFSET;
const plansOf = (
  snapshotOverrides: Partial<ProtocolSnapshot>,
  nowUnix: number,
) => discoverReconciliation({ snapshot: snapshot(snapshotOverrides), nowUnix });
const of = (
  plans: ReturnType<typeof discoverReconciliation>,
  operation: string,
) =>
  plans
    .filter((plan) => plan.operation === operation)
    .map(({ context }) => context);

describe("backstop keeper reconciliation", () => {
  it("keeper_backstop_prepares_todays_daily_only_for_a_played_day_waiting_for_its_successor", () => {
    const played = { ...daily(DAY - 3), entriesPaid: 2n, entriesScored: 2n };
    const prepared = (
      overrides: Partial<ProtocolSnapshot>,
      nowUnix = opens(DAY) + 1,
    ) => of(plansOf(overrides, nowUnix), "prepare_arena_daily");
    expect(prepared({ dailies: [played] })).toEqual([{ dayId: DAY }]);
    expect(prepared({ dailies: [daily(DAY - 3)] })).toEqual([]);
    expect(prepared({ dailies: [daily(DAY - 9)] })).toEqual([]);
    expect(prepared({ dailies: [daily(DAY)] })).toEqual([]);
    const running = { ...daily(DAY - 1), entriesPaid: 2n, entriesScored: 1n };
    expect(prepared({ dailies: [running] }, recoveryEnds(DAY - 1) - 1)).toEqual(
      [],
    );
    expect(prepared({ dailies: [running] }, recoveryEnds(DAY - 1))).toEqual([
      { dayId: DAY },
    ]);
    expect(prepared({ suspendedUntilDay: DAY + 4, dailies: [played] })).toEqual(
      [{ dayId: DAY }],
    );
    expect(prepared({ launchDayId: 0, dailies: [] })).toEqual([]);
  });

  it("keeper_finalizes_by_the_clock_once_the_day_has_a_successor", () => {
    const played = { ...daily(DAY), entriesPaid: 3n, entriesScored: 2n };
    const resolved = { ...played, entriesExpired: 1n };
    const next = {
      ...daily(DAY + 3),
      predecessorDayId: DAY,
      predecessorRolloverApplied: false,
    };
    const finalization = (dailies: DailySnapshot[], nowUnix: number) =>
      of(plansOf({ dailies }, nowUnix), "finalize_arena_daily");
    const expected = [{ dayId: DAY, followingDayId: DAY + 3 }];
    expect(finalization([resolved, next], closes(DAY) - 1)).toEqual([]);
    expect(finalization([resolved, next], closes(DAY))).toEqual(expected);
    expect(finalization([played, next], recoveryEnds(DAY) - 1)).toEqual([]);
    expect(finalization([played, next], recoveryEnds(DAY))).toEqual(expected);
    expect(finalization([resolved], opens(DAY + 3) + 1)).toEqual([]);
    expect(
      of(
        plansOf({ dailies: [resolved] }, opens(DAY + 3) + 1),
        "prepare_arena_daily",
      ),
    ).toEqual([{ dayId: DAY + 3 }]);
    expect(
      finalization(
        [resolved, { ...next, predecessorDayId: DAY + 1 }],
        closes(DAY),
      ),
    ).toEqual([]);
    expect(
      finalization(
        [{ ...resolved, predecessorRolloverApplied: false }, next],
        closes(DAY),
      ),
    ).toEqual([]);
    expect(
      finalization(
        [{ ...resolved, finalizedAt: closes(DAY) }, next],
        closes(DAY) + 9,
      ),
    ).toEqual([]);
  });

  it("keeper_closes_a_daily_that_paid_nothing_at_once_and_the_others_after_their_claim_window", () => {
    const finalizedAt = closes(DAY) + 60;
    const empty = { ...daily(DAY), finalizedAt };
    const paid = { ...empty, payoutLamports: 5_000_000n };
    const newest = { ...daily(DAY + 40), predecessorDayId: DAY };
    const closure = (dailies: DailySnapshot[], nowUnix: number) =>
      of(plansOf({ dailies }, nowUnix), "close_arena_daily");
    expect(closure([empty, newest], finalizedAt + 1)).toEqual([{ dayId: DAY }]);
    expect(
      closure([paid, newest], finalizedAt + DAILY_REWARD_CLAIM_WINDOW_SECONDS),
    ).toEqual([]);
    expect(
      closure(
        [paid, newest],
        finalizedAt + DAILY_REWARD_CLAIM_WINDOW_SECONDS + 1,
      ),
    ).toEqual([{ dayId: DAY, followingDayId: DAY + 40 }]);
    expect(closure([paid], opens(DAY + 40))).toEqual([]);
    expect(
      closure(
        [paid, { ...newest, finalizedAt: 1, payoutLamports: 1n }],
        opens(DAY + 41) + DAILY_REWARD_CLAIM_WINDOW_SECONDS,
      ),
    ).toEqual([]);
  });

  it("keeper_settles_abandoned_runs_by_state_and_location_and_expires_none", () => {
    const run = (
      lifecycle: "playing" | "terminal" | "unavailable" | "prepared",
      location: "base" | "ephemeral_rollup" | "unavailable",
      reservationActive = true,
    ) => ({
      owner: Keypair.generate().publicKey,
      rentPayer: Keypair.generate().publicKey,
      runId: 2n,
      dayId: DAY,
      arenaPlayerExists: true,
      lifecycle,
      location,
      runsCloseAt: closes(DAY),
      recoveryDeadlineAt: recoveryEnds(DAY),
      reservationActive,
    });
    const operations = (runs: ReturnType<typeof run>[], nowUnix: number) =>
      plansOf({ dailies: [daily(DAY)], runs }, nowUnix)
        .map(({ operation }) => operation)
        .filter((operation) => operation.endsWith("_run"));
    expect(
      operations([run("playing", "ephemeral_rollup")], closes(DAY) - 1),
    ).toEqual([]);
    expect(
      operations(
        [run("terminal", "ephemeral_rollup"), run("terminal", "base")],
        closes(DAY) - 1,
      ),
    ).toEqual(["commit_run", "consume_arena_run"]);
    expect(
      operations([run("playing", "ephemeral_rollup")], closes(DAY)),
    ).toEqual(["finish_run"]);
    expect(
      operations(
        [
          run("prepared", "base"),
          run("playing", "base", false),
          run("unavailable", "unavailable"),
        ],
        recoveryEnds(DAY),
      ),
    ).toEqual(["consume_arena_run", "consume_arena_run"]);
    expect(
      operations([run("prepared", "base")], recoveryEnds(DAY) - 1),
    ).toEqual([]);
    const parked = plansOf(
      { dailies: [daily(DAY)], runs: [run("playing", "base", false)] },
      recoveryEnds(DAY),
    );
    expect(of(parked, "consume_arena_run")[0]).toMatchObject({
      includeArenaPlayer: false,
    });
  });

  it("keeper_works_only_inside_its_recent_window", () => {
    const players = [85, 84, 1].map((age) => ({
      dayId: DAY - age,
      owner: Keypair.generate().publicKey,
      rentPayer: Keypair.generate().publicKey,
    }));
    const plans = plansOf(
      {
        launchDayId: DAY - 200,
        dailies: [daily(DAY), { ...daily(DAY - 90), finalizedAt: 1 }],
        closedArenaPlayers: players,
      },
      opens(DAY) + 1,
    );
    expect(of(plans, "close_arena_player").map(({ dayId }) => dayId)).toEqual([
      DAY - 84,
      DAY - 1,
    ]);
    expect(of(plans, "close_arena_daily")).toEqual([]);
  });

  it("keeps cadence, recovery and cleanup ordering stable", () => {
    const order = [
      "prepare_arena_daily",
      "finish_run",
      "commit_run",
      "consume_arena_run",
      "finalize_arena_daily",
      "close_arena_daily",
      "close_arena_player",
    ] as const;
    expect(Object.keys(KEEPER_PLAN_INSTRUCTION)).toEqual([...order]);
    expect(
      order.map((operation) => KEEPER_PLAN_INSTRUCTION[operation].priority),
    ).toEqual([0, 1, 2, 3, 4, 5, 6]);
    expect(KEEPER_PLAN_INSTRUCTION.consume_arena_run.priority).toBeLessThan(
      KEEPER_PLAN_INSTRUCTION.finalize_arena_daily.priority,
    );
  });
});

function snapshot(overrides: Partial<ProtocolSnapshot> = {}): ProtocolSnapshot {
  return {
    paused: false,
    launchDayId: DAY - 30,
    suspendedUntilDay: 0,
    lastPreparedDay: Math.max(
      0,
      ...(overrides.dailies ?? []).map(({ dayId }) => dayId),
    ),
    dailies: [],
    runs: [],
    ...overrides,
  };
}

function daily(dayId: number): DailySnapshot {
  return {
    dayId,
    finalizedAt: 0,
    runsCloseAt: closes(dayId),
    recoveryDeadlineAt: recoveryEnds(dayId),
    entriesPaid: 0n,
    entriesScored: 0n,
    entriesExpired: 0n,
    predecessorDayId: dayId - 1,
    predecessorRolloverApplied: true,
    payoutLamports: 0n,
  };
}

export type { PublicKey };

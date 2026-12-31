import {
  BorshEventCoder,
  BorshInstructionCoder,
  convertIdlToCamelCase,
  utils,
  type Idl,
} from "@anchor-lang/core";
import { PublicKey } from "@solana/web3.js";

import { IDL } from "../../../tools/chain/idl/index.js";
import { ZKUBE_PROGRAM_ID, arenaDailyPda } from "../arcadeChain.js";
import { ARENA_BOARD_CAPACITY } from "../protocolVersions.generated.js";
import { dayIdAt } from "../zkubeCore.js";
import type { D1Like, D1Statement } from "./d1.js";

export type BoardKind = "score" | "theme";

interface RawTransaction {
  slot: number;
  blockTime: number;
  transaction: {
    signatures: string[];
    message: {
      accountKeys: string[];
      instructions: {
        programIdIndex: number;
        accounts: number[];
        data: string;
      }[];
    };
  };
  meta: {
    err: unknown;
    logMessages: string[];
    innerInstructions: {
      index: number;
      instructions: {
        programIdIndex: number;
        accounts: number[];
        data: string;
      }[];
    }[];
    loadedAddresses?: { writable: string[]; readonly: string[] };
  };
}

export class UnreadableTransaction extends Error {
  constructor(reason: string) {
    super(`unreadable transaction: ${reason}`);
  }
}

export const MAX_WEBHOOK_TRANSACTIONS = 100;
export const MAX_PAGE_ROWS = 100;
const EVENT_PREFIX = "Program data: ";
const camelIdl = convertIdlToCamelCase(IDL as unknown as Idl);
const events = new BorshEventCoder(camelIdl);
const instructions = new BorshInstructionCoder(camelIdl);
const PROGRAM = ZKUBE_PROGRAM_ID.toBase58();

export function parseTransaction(value: unknown): RawTransaction {
  const fail = (): never => {
    throw new UnreadableTransaction("payload is malformed");
  };
  const record = (item: unknown) =>
    item !== null && typeof item === "object" && !Array.isArray(item)
      ? (item as Record<string, unknown>)
      : fail();
  const strings = (item: unknown, limit: number) =>
    Array.isArray(item) &&
    item.length <= limit &&
    item.every((entry) => typeof entry === "string" && entry.length <= 2_048)
      ? (item as string[])
      : fail();
  const root = record(value),
    transaction = record(root.transaction),
    message = record(transaction.message);
  const meta = record(root.meta);
  if (
    !Number.isSafeInteger(root.slot) ||
    Number(root.slot) < 0 ||
    !Number.isSafeInteger(root.blockTime) ||
    Number(root.blockTime) < 0
  )
    fail();
  const signatures = strings(transaction.signatures, 16);
  if (signatures.length === 0) fail();
  const calls = (item: unknown, limit: number) =>
    (Array.isArray(item) && item.length <= limit ? item : fail()).map(
      (entry) => {
        const call = record(entry);
        const accounts =
          Array.isArray(call.accounts) &&
          call.accounts.length <= 64 &&
          call.accounts.every(
            (index) =>
              Number.isInteger(index) &&
              Number(index) >= 0 &&
              Number(index) < 256,
          )
            ? (call.accounts as number[])
            : fail();
        if (
          !Number.isInteger(call.programIdIndex) ||
          typeof call.data !== "string" ||
          call.data.length > 2_048
        )
          fail();
        return {
          programIdIndex: Number(call.programIdIndex),
          accounts,
          data: String(call.data),
        };
      },
    );
  const inner =
    meta.innerInstructions === undefined || meta.innerInstructions === null
      ? []
      : meta.innerInstructions;
  const loaded =
    meta.loadedAddresses === undefined || meta.loadedAddresses === null
      ? undefined
      : record(meta.loadedAddresses);
  return {
    slot: Number(root.slot),
    blockTime: Number(root.blockTime),
    transaction: {
      signatures,
      message: {
        accountKeys: strings(message.accountKeys, 256),
        instructions: calls(message.instructions, 64),
      },
    },
    meta: {
      err: meta.err ?? null,
      logMessages:
        meta.logMessages === null || meta.logMessages === undefined
          ? []
          : strings(meta.logMessages, 512),
      innerInstructions: (Array.isArray(inner) && inner.length <= 64
        ? inner
        : fail()
      ).map((group) => {
        const index = record(group).index;
        if (
          !Number.isInteger(index) ||
          Number(index) < 0 ||
          Number(index) >= 64
        )
          fail();
        return {
          index: Number(index),
          instructions: calls(record(group).instructions, 256),
        };
      }),
      ...(loaded
        ? {
            loadedAddresses: {
              writable: strings(loaded.writable, 256),
              readonly: strings(loaded.readonly, 256),
            },
          }
        : {}),
    },
  };
}

export async function ingestTransaction(
  db: D1Like,
  raw: RawTransaction,
): Promise<boolean> {
  const signature = raw.transaction.signatures[0]!;
  if (
    await db
      .prepare(
        "SELECT 1 FROM transactions WHERE signature = ? AND unreadable = 0",
      )
      .bind(signature)
      .first()
  )
    return false;
  const statements = [
    db
      .prepare(
        `INSERT INTO transactions (signature, slot, unreadable) VALUES (?1, ?2, 0)
      ON CONFLICT (signature) DO UPDATE SET slot = ?2, unreadable = 0`,
      )
      .bind(signature, raw.slot),
    ...interpret(db, raw, signature),
  ];
  await db.batch(statements);
  return true;
}

function interpret(
  db: D1Like,
  raw: RawTransaction,
  signature: string,
): D1Statement[] {
  if (raw.meta.err !== null) return [];
  const statements: D1Statement[] = [];
  const keys = [
    ...raw.transaction.message.accountKeys,
    ...(raw.meta.loadedAddresses?.writable ?? []),
    ...(raw.meta.loadedAddresses?.readonly ?? []),
  ];
  const executed = raw.transaction.message.instructions
    .flatMap((call, index) => [
      call,
      ...raw.meta.innerInstructions
        .filter((group) => group.index === index)
        .flatMap((group) => group.instructions),
    ])
    .filter((call) => keys[call.programIdIndex] === PROGRAM);
  const invocations = programInvocations(raw.meta.logMessages);
  if (invocations.length !== executed.length) {
    throw new UnreadableTransaction(
      "its log does not account for every zKube instruction",
    );
  }
  for (const [index, call] of executed.entries()) {
    if (!invocations[index]!.succeeded) continue;
    let decoded: ReturnType<BorshInstructionCoder["decode"]>;
    try {
      decoded = instructions.decode(
        Buffer.from(utils.bytes.bs58.decode(call.data)),
      );
    } catch {
      continue;
    }
    if (!decoded) continue;
    const account = (name: string) => {
      const definition = IDL.instructions.find(
        (item) => camel(item.name) === decoded!.name,
      )!;
      const position = definition.accounts.findIndex(
        (item) => item.name === name,
      );
      const key = keys[call.accounts[position] ?? -1];
      if (position < 0 || key === undefined)
        throw new UnreadableTransaction(
          "an instruction names too few accounts",
        );
      return key;
    };
    statements.push(...instructionRows(db, decoded.name, account, raw));
  }
  for (const line of invocations
    .filter(({ succeeded }) => succeeded)
    .flatMap(({ data }) => data)) {
    let event: ReturnType<BorshEventCoder["decode"]>;
    try {
      event = events.decode(line);
    } catch {
      continue;
    }
    if (event?.name === "runScored") {
      try {
        statements.push(
          scoredRow(
            db,
            event.data as Record<string, unknown>,
            signature,
            raw.slot,
          ),
        );
      } catch {
        throw new UnreadableTransaction("a result event is malformed");
      }
    }
    if (event?.name === "dailyFinalized") {
      const day = (event.data as { dayId?: unknown }).dayId;
      if (
        typeof day !== "number" ||
        !Number.isInteger(day) ||
        day < 0 ||
        day > 0xffff_ffff
      ) {
        throw new UnreadableTransaction("a finalization event is malformed");
      }
      statements.push(
        db
          .prepare(
            "INSERT OR IGNORE INTO finalized_dailies (daily, slot) VALUES (?, ?)",
          )
          .bind(arenaDailyPda(day).toBase58(), raw.slot),
      );
    }
  }
  return statements;
}

function programInvocations(
  logs: readonly string[],
): { succeeded: boolean; data: string[] }[] {
  interface Frame {
    program: string;
    failed: boolean;
    own: { succeeded: boolean; data: string[] } | null;
  }
  const running: Frame[] = [],
    found: { succeeded: boolean; data: string[] }[] = [];
  const undo: { succeeded: boolean }[][] = [];
  for (const line of logs) {
    const invoked = /^Program (\w+) invoke \[\d+\]$/.exec(line);
    const exited = /^Program (\w+) (success|failed)/.exec(line);
    if (invoked) {
      const own =
        invoked[1] === PROGRAM ? { succeeded: false, data: [] } : null;
      if (own) found.push(own);
      running.push({ program: invoked[1]!, failed: false, own });
      undo.push(own ? [own] : []);
    } else if (exited && running.at(-1)?.program === exited[1]) {
      const frame = running.pop()!,
        inside = undo.pop()!;
      if (exited[2] === "success") {
        if (frame.own) frame.own.succeeded = true;
        undo.at(-1)?.push(...inside);
      } else {
        for (const call of inside) call.succeeded = false;
      }
    } else if (line.startsWith(EVENT_PREFIX) && running.at(-1)?.own) {
      running.at(-1)!.own!.data.push(line.slice(EVENT_PREFIX.length));
    }
  }
  if (running.length > 0)
    throw new UnreadableTransaction("its log is cut short");
  return found;
}

function instructionRows(
  db: D1Like,
  name: string,
  account: (name: string) => string,
  raw: RawTransaction,
): D1Statement[] {
  switch (name) {
    case "enterArena": {
      const daily = account("current_daily");
      const owner = account("owner_authority");
      return [
        db
          .prepare(
            `INSERT INTO daily_players (address, daily, owner, entered_slot) VALUES (?1, ?2, ?3, ?4)
          ON CONFLICT (address) DO UPDATE SET daily = ?2, owner = ?3, entered_slot = MAX(COALESCE(entered_slot, 0), ?4)`,
          )
          .bind(account("arena_player"), daily, owner, raw.slot),
        db
          .prepare(
            `INSERT INTO runs (address, owner, daily, entered_slot) VALUES (?1, ?2, ?3, ?4)
          ON CONFLICT (address) DO UPDATE SET owner = ?2, daily = ?3, entered_slot = MAX(COALESCE(entered_slot, 0), ?4)`,
          )
          .bind(account("active_run"), owner, daily, raw.slot),
      ];
    }
    case "consumeArenaRun":
      return [
        db
          .prepare(
            `INSERT INTO runs (address, owner, daily, consumed_slot) VALUES (?1, '', '', ?2)
        ON CONFLICT (address) DO UPDATE SET consumed_slot = MAX(COALESCE(consumed_slot, 0), ?2)`,
          )
          .bind(account("active_run"), raw.slot),
      ];
    case "closeArenaPlayer":
      return [
        db
          .prepare(
            `INSERT INTO daily_players (address, daily, owner, closed_slot) VALUES (?1, '', '', ?2)
        ON CONFLICT (address) DO UPDATE SET closed_slot = MAX(COALESCE(closed_slot, 0), ?2)`,
          )
          .bind(account("arena_player"), raw.slot),
      ];
    default:
      return [];
  }
}

function scoredRow(
  db: D1Like,
  data: Record<string, unknown>,
  signature: string,
  slot: number,
): D1Statement {
  const row = data.row as Record<string, unknown>;
  const owner = new PublicKey(String(row.player));
  return db
    .prepare(
      `INSERT OR REPLACE INTO results
    (day_id, owner, owner_hex, run_id, score_key, objective_key, finalized_at, replay_hash, signature, slot)
    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`,
    )
    .bind(
      Number(data.dayId),
      owner.toBase58(),
      Buffer.from(owner.toBytes()).toString("hex"),
      String(data.runId),
      key(String(row.score), 10),
      key(String(row.objectiveTotal), 20),
      Number(row.finalizedAt),
      Buffer.from(row.replayHash as number[]).toString("hex"),
      signature,
      slot,
    );
}

const key = (decimal: string, width: number) => {
  if (!/^\d+$/.test(decimal) || decimal.length > width)
    throw new Error("metric is out of range");
  return decimal.padStart(width, "0");
};
const camel = (name: string) =>
  name.replace(/_([a-z])/g, (_, letter: string) => letter.toUpperCase());

const METRIC = {
  score: ["score_key", 10],
  theme: ["objective_key", 20],
} as const;

const ranked = (kind: BoardKind) => {
  const [column, width] = METRIC[kind];
  return `WITH best AS (
    SELECT owner, owner_hex, metric, finalized_at FROM (
      SELECT owner, owner_hex, ${column} AS metric, finalized_at,
        ROW_NUMBER() OVER (PARTITION BY owner ORDER BY ${column} DESC, finalized_at ASC) AS choice
      FROM results WHERE day_id = ?1 AND ${column} > '${"0".repeat(width)}') WHERE choice = 1),
  ranked AS (
    SELECT owner, metric, finalized_at,
      ROW_NUMBER() OVER (ORDER BY metric DESC, finalized_at ASC, owner_hex ASC) AS rank,
      COUNT(*) OVER () AS total
    FROM best)`;
};

interface StandingRow {
  rank: number;
  owner: string;
  metric: string;
  finalizedAt: number;
  paying: boolean | null;
}

export async function standings(
  db: D1Like,
  dayId: number,
  kind: BoardKind,
  offset: number,
  limit: number,
) {
  const rows = (
    await db
      .prepare(
        `${ranked(kind)}
    SELECT owner, metric, finalized_at, rank, total FROM ranked WHERE rank > ?2 ORDER BY rank LIMIT ?3`,
      )
      .bind(dayId, offset, limit)
      .all<{
        owner: string;
        metric: string;
        finalized_at: number;
        rank: number;
        total: number;
      }>()
  ).results;
  const total =
    rows[0]?.total ??
    (
      await db
        .prepare(`${ranked(kind)} SELECT COUNT(*) AS total FROM ranked`)
        .bind(dayId)
        .first<{ total: number }>()
    )?.total ??
    0;
  return { total, rows: rows.map(present) };
}

export async function rankOf(
  db: D1Like,
  dayId: number,
  kind: BoardKind,
  owner: string,
) {
  const row = await db
    .prepare(
      `${ranked(kind)}
    SELECT owner, metric, finalized_at, rank, total FROM ranked WHERE owner = ?2`,
    )
    .bind(dayId, owner)
    .first<{
      owner: string;
      metric: string;
      finalized_at: number;
      rank: number;
      total: number;
    }>();
  return row ? { total: row.total, row: present(row) } : null;
}

const present = (row: {
  owner: string;
  metric: string;
  finalized_at: number;
  rank: number;
}): StandingRow => ({
  rank: row.rank,
  owner: row.owner,
  metric: BigInt(row.metric).toString(),
  finalizedAt: row.finalized_at,
  paying: row.rank > ARENA_BOARD_CAPACITY ? false : null,
});

interface SyncState {
  tip: string | null;
  gapBefore: string | null;
  gapTip: string | null;
  caughtUpAt: number;
  unreadable: number;
}

export async function recordUnreadable(
  db: D1Like,
  signature: string,
  slot: number,
): Promise<void> {
  await db
    .prepare(
      `INSERT INTO transactions (signature, slot, unreadable) VALUES (?1, ?2, 1)
    ON CONFLICT (signature) DO NOTHING`,
    )
    .bind(signature, slot)
    .run();
}

export async function syncState(db: D1Like): Promise<SyncState> {
  const row = await db
    .prepare(
      `SELECT tip, gap_before, gap_tip, caught_up_at,
    (SELECT COUNT(*) FROM transactions WHERE unreadable = 1) AS unreadable FROM sync WHERE id = 1`,
    )
    .first<{
      tip: string | null;
      gap_before: string | null;
      gap_tip: string | null;
      caught_up_at: number;
      unreadable: number;
    }>();
  if (!row) throw new Error("the read model's schema has not been applied");
  return {
    tip: row.tip,
    gapBefore: row.gap_before,
    gapTip: row.gap_tip,
    caughtUpAt: row.caught_up_at,
    unreadable: row.unreadable,
  };
}

export const modelComplete = (state: SyncState) =>
  state.caughtUpAt > 0 && state.gapBefore === null && state.unreadable === 0;

export async function dayIsFinal(db: D1Like, dayId: number): Promise<boolean> {
  return !!(await db
    .prepare("SELECT 1 FROM finalized_dailies WHERE daily = ?")
    .bind(arenaDailyPda(dayId).toBase58())
    .first());
}

export const DISCOVERY_FRESH_SECONDS = 300;

export async function discoveryHints(
  db: D1Like,
  nowUnix: number,
  firstDay: number,
): Promise<{ arenaPlayers: PublicKey[]; runOwners: PublicKey[] } | null> {
  const state = await syncState(db);
  if (
    !modelComplete(state) ||
    nowUnix - state.caughtUpAt > DISCOVERY_FRESH_SECONDS
  )
    return null;
  const dailies: string[] = [];
  for (
    let day = Math.max(0, firstDay);
    day <= dayIdAt(BigInt(nowUnix));
    day += 1
  )
    dailies.push(arenaDailyPda(day).toBase58());
  if (dailies.length === 0 || dailies.length > MAX_HINTED_DAILIES) return null;
  const within = `daily IN (${dailies.map(() => "?").join(", ")})`;
  const players = await db
    .prepare(
      `SELECT address FROM daily_players WHERE closed_slot IS NULL AND entered_slot IS NOT NULL AND ${within}`,
    )
    .bind(...dailies)
    .all<{ address: string }>();
  const runs = await db
    .prepare(
      `SELECT DISTINCT owner FROM runs WHERE consumed_slot IS NULL AND entered_slot IS NOT NULL AND ${within}`,
    )
    .bind(...dailies)
    .all<{ owner: string }>();
  return {
    arenaPlayers: players.results.map(({ address }) => new PublicKey(address)),
    runOwners: runs.results.map(({ owner }) => new PublicKey(owner)),
  };
}

const MAX_HINTED_DAILIES = 100;

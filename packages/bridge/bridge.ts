import schema from "./schema.json";

export type Move =
  | { type: "Slide"; row: number; start: number; dest: number }
  | { type: "Bonus"; kind: 1 | 2 | 3; row: number; col: number }
  | { type: "Reroll" };

function integer(n: number, max: number) {
  if (!Number.isInteger(n) || n < 0 || n > max)
    throw RangeError("Out of range");
  return n;
}

export function encodeMove(move: Move): number {
  switch (move.type) {
    case "Reroll":
      return 2048;
    case "Slide":
      return (
        integer(move.row, 9) * 64 +
        integer(move.start, 7) * 8 +
        integer(move.dest, 7)
      );
    case "Bonus":
      integer(move.kind - 1, 2);
      return (
        1024 + integer(move.row, 9) * 64 + move.kind * 8 + integer(move.col, 7)
      );
    default:
      throw TypeError("Unknown move");
  }
}

export function decodeMove(word: number): Move {
  integer(word, 2048);
  if (word === 2048) return { type: "Reroll" };
  const row = integer((word >> 6) & 15, 9);
  const a = (word >> 3) & 7;
  const b = word & 7;
  if (word < 1024) return { type: "Slide", row, start: a, dest: b };
  if (a !== 1 && a !== 2 && a !== 3) throw RangeError("Unknown guardian");
  return { type: "Bonus", kind: a, row, col: b };
}

export function packStars(stars: readonly number[]) {
  if (stars.length !== 100) throw RangeError("Expected 100 levels");
  let packed = 0n;
  for (const n of stars.toReversed())
    packed = packed * 4n + BigInt(integer(n, 3));
  return packed;
}

export function unpackStars(packed: bigint) {
  if (packed >> 200n) throw RangeError("Invalid stars");
  return Array.from({ length: 100 }, (_, i) =>
    Number((packed >> BigInt(2 * i)) & 3n),
  );
}

function call(entrypoint: string, ...args: (bigint | number)[]) {
  return { entrypoint, calldata: args.map(String) };
}

export const dailySeed = (day: number) =>
  call("daily_seed", integer(day, 0xffffffff));
export const replayCampaign = (stars: readonly number[]) =>
  call("replay_campaign", packStars(stars));
export const setFeaturedEmblem = (id: number, tier: number) =>
  call("set_featured_emblem", integer(id, 255), integer(tier, 255));

export function replayDaily(run: bigint, moves: readonly Move[]) {
  if (run <= 0n || run >> 64n || !moves.length || moves.length > 100)
    throw RangeError("Invalid replay");
  return call(
    "replay_daily",
    run,
    moves.length,
    ...Array.from(moves, encodeMove),
  );
}

export function decodeRow(model: string, row: Record<string, string>) {
  const layout = schema.models.find((m) => m.name === model);
  if (!layout) throw TypeError("Unknown model");
  const result: Record<string, bigint> = {};
  for (const { name, type } of [...layout.keys, ...layout.members]) {
    const raw = row[name];
    if (typeof raw !== "string" || !/^0x[0-9a-f]+$/i.test(raw))
      throw TypeError(name);
    const n = BigInt(raw);
    const bound =
      type === "core::felt252"
        ? (1n << 251n) + (17n << 192n) + 1n
        : 1n << BigInt(type.split("::u")[1]);
    if (n >= bound || (name === "state" && n > 1n)) throw RangeError(name);
    result[name] = n;
  }
  return result;
}

export function preview(seed: bigint, day: number, moves: readonly Move[]) {
  return call(
    "preview",
    seed,
    integer(day, 0xffffffff),
    integer(moves.length, 100),
    ...Array.from(moves, encodeMove),
  );
}

export function decodeBoard(values: readonly string[]) {
  if (values.length !== 10) throw RangeError("Invalid board");
  const [
    grid,
    next,
    score,
    theme,
    pressure,
    guardian,
    charges,
    rerolls,
    streak,
    finished,
  ] = values.map(BigInt);
  function cells(bits: bigint, count: number) {
    if (bits >> BigInt(count * 3)) throw RangeError("Board overflow");
    return Array.from({ length: count }, (_, i) =>
      integer(Number((bits >> BigInt(i * 3)) & 7n), 4),
    );
  }
  return {
    grid: cells(grid, 80),
    preview: cells(next, 8),
    score: Number(score),
    theme: Number(theme),
    pressure: Number(pressure),
    guardian: Number(guardian),
    charges: Number(charges),
    rerolls: Number(rerolls),
    streak: Number(streak),
    finished: finished === 1n,
  };
}

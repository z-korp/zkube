import { expect, test } from "vitest";
import { hash, shortString } from "starknet";
import schema from "./schema.json";
import {
  dailySeed,
  decodeBoard,
  decodeMove,
  decodeRow,
  encodeMove,
  packStars,
  preview,
  replayCampaign,
  replayDaily,
  setFeaturedEmblem,
  unpackStars,
  type Move,
} from "./bridge";

const moves: Move[] = [
  { type: "Slide", row: 0, start: 2, dest: 6 },
  { type: "Bonus", kind: 3, row: 0, col: 0 },
  { type: "Reroll" },
];

test("canonical move words and ABI", () => {
  expect(moves.map(encodeMove)).toEqual([22, 1048, 2048]);
  expect([22, 1048, 2048].map(decodeMove)).toEqual(moves);
  expect(dailySeed(2)).toEqual({ entrypoint: "daily_seed", calldata: ["2"] });
  expect(replayDaily(1n, moves)).toEqual({
    entrypoint: "replay_daily",
    calldata: ["1", "3", "22", "1048", "2048"],
  });
  expect(preview(4n, 2, [])).toEqual({
    entrypoint: "preview",
    calldata: ["4", "2", "0"],
  });
  expect(setFeaturedEmblem(5, 2)).toEqual({
    entrypoint: "set_featured_emblem",
    calldata: ["5", "2"],
  });
  expect(replayDaily(1n, Array(100).fill(moves[0])).calldata.length).toBe(102);
  for (const size of [0, 101])
    expect(() => replayDaily(1n, Array(size).fill(moves[0]))).toThrow();
  for (const word of [-1, 640, 1024, 2049, 2 ** 32])
    expect(() => decodeMove(word)).toThrow();
});

test("campaign level one uses the low pair", () => {
  const stars = Array(100).fill(0);
  stars[0] = 1;
  stars[99] = 3;
  const packed = (3n << 198n) + 1n;
  expect(packStars(stars)).toBe(packed);
  expect(unpackStars(packed)).toEqual(stars);
  expect(replayCampaign(stars)).toEqual({
    entrypoint: "replay_campaign",
    calldata: [String(packed)],
  });
  expect(() => packStars([4, ...stars.slice(1)])).toThrow();
  expect(() => unpackStars(1n << 200n)).toThrow();
});

test("Herald hex rows preserve full precision", () => {
  expect(schema.games.events[0].prefix).toEqual([
    hash.getSelectorFromName("RowSet"),
  ]);
  for (const model of schema.models) {
    expect(model.identity).toBe(shortString.encodeShortString(model.name));
    const fields = [...model.keys, ...model.members];
    const raw = Object.fromEntries(fields.map(({ name }) => [name, "0x1"]));
    raw.actor = "0x20000000000001";
    expect(decodeRow(model.name, raw)).toEqual(
      Object.fromEntries(
        fields.map(({ name }) => [
          name,
          name === "actor" ? 9007199254740993n : 1n,
        ]),
      ),
    );
    delete raw.actor;
    expect(() => decodeRow(model.name, raw)).toThrow();
  }
});

test("opening rows are bottom first", () => {
  const board = decodeBoard([
    "33932168021107076495833151049",
    "7185472",
    "0",
    "0",
    "0",
    "3",
    "0",
    "1",
    "0",
    "0",
  ]);
  expect(board.grid.slice(0, 8)).toEqual([1, 1, 1, 3, 3, 3, 0, 1]);
  expect(board.preview).toEqual([0, 0, 1, 2, 2, 3, 3, 3]);
  expect(board.grid.length).toBe(80);
});

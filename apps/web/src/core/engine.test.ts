import { readFileSync } from "node:fs";
import { expect, it } from "vitest";
import { engine } from "./engine";
import { packStars } from "@zkube/bridge";
const asset = (file: string) =>
  readFileSync(new URL("../../public/" + file, import.meta.url));
const core = engine(
  new WebAssembly.Instance(
    new WebAssembly.Module(new Uint8Array(asset("zkube_core_ffi.wasm"))),
  ),
  JSON.parse(asset("assets/game.json").toString()),
);
it("opens Daily at the core boundary", () => {
  expect(core.version).toBe(2);
  const day = core.dayAt(1800000000);
  const info = core.daily(day);
  expect(info).toEqual({
    day: 20833,
    realm: 7,
    kind: 8,
    value: 0,
    opens: 1799996400,
    freezes: 1800082740,
  });
  expect(core.dayAt(info.opens - 1)).toBe(day - 1);
  expect(core.practice(day).board.phase).toBe(1);
});
it("resolves a campaign slide", () => {
  const { board, token } = core.campaign(0);
  expect(board.grid.slice(0, 8)).toEqual([1, 1, 1, 4, 4, 4, 4, 0]);
  const start = 3;
  const result = core.play(token, { type: "Slide", row: 0, start, dest: 4 });
  expect(result.events[0]).toEqual({ kind: 1, p: [0, 0, 3, 0, 4, 4] });
  expect(result.board.moves).toBe(1);
  expect(result.events.map((e) => e.kind)).toContain(3);
});
it("rerolls the preview", () => {
  const { board, token } = core.campaign(0);
  const next = core.play(token, { type: "Reroll" }).board;
  expect(next.grid).toEqual(board.grid);
  expect(next.preview).not.toEqual(board.preview);
  expect(next.rerolls).toBe(board.rerolls - 1);
});
it("merges packed stars by maximum", () => {
  const stars = Array(100).fill(0);
  stars[0] = 3;
  expect(core.merge(stars, packStars([2, 1, ...stars.slice(2)])).stars).toEqual(
    [3, 1, ...stars.slice(2)],
  );
});
it("ends a run without awarding unearned stars", () => {
  const end = core.play(core.campaign(0).token, { type: "Finish", reason: 3 });
  expect(end.board.phase).toBe(4);
  expect(core.record(Array(100).fill(0), 0, end.token).total).toBe(0);
});
it("opens every authored level and a rotation of daily runs", () => {
  for (let i = 0; i < 100; i++) {
    expect(core.campaign(i).board.phase).toBe(1);
    expect(core.practice(20833 + i).board.phase).toBe(1);
  }
});
it("settles every supported block after Wave without consuming a slide", () => {
  const opening = core.campaign(0);
  const first = core.play(opening.token, {
    type: "Slide",
    row: 0,
    start: 3,
    dest: 4,
  });
  const second = core.play(first.token, {
    type: "Slide",
    row: 1,
    start: 2,
    dest: 4,
  });
  const wave = core.play(second.token, {
    type: "Bonus",
    kind: 3,
    row: 0,
    col: 1,
  });
  expect(wave.events).toEqual([
    { kind: 4, p: [3, 226, 0, 0, 0, 0, 0, 0, 0, 0, 0] },
    { kind: 1, p: [1, 1, 0, 0, 0, 2] },
    { kind: 1, p: [1, 1, 4, 0, 4, 4] },
    { kind: 1, p: [1, 2, 5, 1, 5, 1] },
  ]);
  expect(wave.board.moves).toBe(2);
  expect(wave.board.grid.join("")).toBe("2200444400000100" + "0".repeat(64));
});

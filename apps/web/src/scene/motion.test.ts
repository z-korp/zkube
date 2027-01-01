import { expect, it } from "vitest";
import { slide, backOut, chunks, landing, pitch, sweep, triad } from "./motion";

it("previews the first supported row and excludes the vacated cells", () => {
  const grid = Array<number>(80).fill(0);
  grid.splice(0, 8, 1, 1, 1, 0, 0, 1, 1, 1);
  grid.splice(16, 8, 2, 2, 1, 0, 0, 1, 1, 1);
  const b = { row: 2, col: 0, width: 2 };
  expect(landing(grid, b, 3)).toEqual({ row: 0, complete: true });
  grid[11] = 1;
  expect(landing(grid, b, 3)).toEqual({ row: 2, complete: false });
});
it("retains physical fragments even with an exhausted budget", () => {
  expect([chunks(1, 1, -20), chunks(1, 1, 50), chunks(4, 1.5, 50)]).toEqual([
    4, 8, 14,
  ]);
});
it("charges before the beam and settles exactly on the grid", () => {
  expect([sweep(-1), sweep(0), sweep(0.5), sweep(1)]).toEqual([
    0,
    0,
    31 / 32,
    1,
  ]);
  expect([backOut(0.5, 1.5), backOut(1, 1.5)]).toEqual([1.0625, 1]);
});
it("caps sequential clears and resolves three victory stamps", () => {
  expect(Array.from({ length: 9 }, (_, i) => pitch(i + 1))).toEqual([
    0, 2, 4, 7, 9, 12, 14, 16, 16,
  ]);
  expect(triad).toEqual([0, 4, 7]);
});
it("takes the release column from the last coordinate and compresses at either wall", () => {
  const held = slide(7, 3, 7, 1, 1);
  expect(held.dest).toBe(7);
  expect(slide(5, 3, 7, 1, 1).dest).toBe(5);
  for (const width of [1, 2, 3, 4]) {
    for (const raw of [-1, 9]) {
      const { x, sx } = slide(raw, 0, 8 - width, width, 1);
      expect(x).toBe(raw < 0 ? width / 2 : 8 - width / 2);
      expect(sx).toBeLessThan(width - 0.06);
    }
  }
});

export const clamp = (n: number, min = 0, max = 1) =>
  Math.max(min, Math.min(max, n));
export const backOut = (t: number, s: number) =>
  1 + (s + 1) * (t - 1) ** 3 + s * (t - 1) ** 2;
export const out = (t: number) => 1 - (1 - t) ** 3;
export const sweep = (t: number) => (t >= 1 ? 1 : 1 - 2 ** (-10 * clamp(t)));
export const chunks = (width: number, reach: number, budget: number) =>
  clamp(
    Math.min(budget, Math.round((8 + ((width - 1) * 4) / 3) * reach)),
    4,
    14,
  );
export function landing(
  grid: number[],
  b: { row: number; col: number; width: number },
  col: number,
) {
  let row = b.row;
  while (
    row &&
    !grid
      .slice((row - 1) * 8 + col, (row - 1) * 8 + col + b.width)
      .some(Boolean)
  )
    row--;
  const complete = grid
    .slice(row * 8, row * 8 + 8)
    .every(
      (v, i) =>
        (i >= col && i < col + b.width) ||
        (v && (row !== b.row || i < b.col || i >= b.col + b.width)),
    );
  return { row, complete };
}
const pentatonic = [0, 2, 4, 7, 9, 12, 14, 16];
export const pitch = (chain: number) =>
  pentatonic[clamp(chain - 1, 0, pentatonic.length - 1)];
export const triad = [0, 4, 7];
export function slide(
  raw: number,
  min: number,
  max: number,
  width: number,
  lift: number,
) {
  const left = clamp(raw, min, max);
  const squeeze = 0.12 * Math.tanh(Math.abs(raw - left) / 0.6);
  const span = Math.min(
    width + 2 * Math.min(left - min, max - left) - 0.06,
    (width - 0.06) * (1.06 - 0.015 * lift),
  );
  return {
    x: left + width / 2,
    dest: Math.round(left),
    sx: span * (1 - squeeze),
    sy: 0.94 * (0.95 + 0.095 * lift + 0.5 * squeeze),
  };
}

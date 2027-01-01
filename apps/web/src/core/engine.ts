import type { Move } from "@zkube/bridge";

type Native = WebAssembly.Exports & {
  memory: WebAssembly.Memory;
  zkube_core_abi_version(): number;
  zkube_wasm_alloc(n: number): number;
  zkube_wasm_free(p: number, n: number): void;
  zkube_core_call(...args: number[]): number;
};
export type Catalog = {
  bursts: string[];
  paths: { x: number; y: number }[][];
  captions: {
    kind: number;
    value: number;
    count: number;
    words: number;
    pictograms: string[];
    chip: string;
  }[];
  rules: { words: number; pictogram: string; chip: string }[];
  rails: number[];
  lights: {
    source: number[];
    moteDp: number;
    moteDrift: number;
    shafts: number;
  }[];
  levels: number[][];
  guardians: number[][];
  colors: number[][];
  languages: string[];
  pressure: number;
  maxMoves: number;
  frames: number;
  emblems: number;
};
export type Action = Move | { type: "Finish"; reason: number };
export type Trace = { kind: number; p: number[] };
type Token = { config: number[]; state: number[]; seed: number[] };
const bytes = (value: number, n = 4) =>
  Array.from({ length: n }, (_, i) => Math.floor(value / 256 ** i) & 255);
const read = (a: number[], offset: number, n = 4) =>
  a.slice(offset, offset + n).reduceRight((v, b) => v * 256 + b, 0);
const abi = 2;
function transition(data: number[]) {
  if (
    read(data, 0, 2) !== abi ||
    read(data, 2) !== 231 ||
    read(data, 6) !== data.length - 241 ||
    read(data, 241, 2) !== abi
  )
    throw Error("Invalid transition");
  const events: Trace[] = [];
  let pos = 247;
  for (let i = 0; i < read(data, 243); i++) {
    const kind = data[pos],
      size = read(data, pos + 1, 2);
    if (!kind || size !== [0, 6, 2, 8, 11, 80, 9, 1, 1][kind])
      throw Error("Invalid presentation event");
    pos += 3;
    events.push({ kind, p: data.slice(pos, pos + size) });
    pos += size;
  }
  if (pos !== data.length) throw Error("Invalid trace length");
  return { state: data.slice(10, 241), events };
}
function progress(data: number[]) {
  return {
    stars: data.slice(0, 100),
    total: read(data, 125, 2),
    unlocked: data.slice(127, 227),
    emblems: data.slice(257, 270),
  };
}
export function engine(instance: WebAssembly.Instance, catalog: Catalog) {
  const native = instance.exports as Native;
  const version = native.zkube_core_abi_version();
  if (version !== abi) throw Error("Unsupported ABI " + version);
  function call(op: number, ...body: number[]) {
    const request = [abi, 0, ...body],
      capacity = 16384,
      size = 4 + capacity + request.length;
    const ptr = native.zkube_wasm_alloc(size);
    if (!ptr) throw Error("Allocation failed");
    try {
      const input = ptr + 4 + capacity;
      new Uint8Array(native.memory.buffer, input, request.length).set(request);
      const status = native.zkube_core_call(
        op,
        input,
        request.length,
        ptr + 4,
        capacity,
        ptr,
      );
      if (status) throw Error("Core operation " + op + " rejected: " + status);
      const length = new DataView(native.memory.buffer).getUint32(ptr, true);
      if (length > capacity) throw Error("Invalid output length");
      return Array.from(new Uint8Array(native.memory.buffer, ptr + 4, length));
    } finally {
      native.zkube_wasm_free(ptr, size);
    }
  }
  function daily(day: number) {
    const d = call(12, ...bytes(day));
    return {
      day,
      realm: d[0],
      kind: d[1],
      value: d[2],
      opens: read(d, 3, 8),
      freezes: read(d, 11, 8),
    };
  }
  function summary({ state }: Token) {
    const d = call(9, ...state);
    return {
      phase: d[0],
      bonus: d[3],
      charges: d[4],
      rerolls: d[5],
      progress: [d[7], d[9]],
      stars: d[8],
      dailyScore: read(d, 25),
      objective: read(d, 29, 8),
      moves: read(d, 11, 2),
      action: read(d, 13),
      counter: read(d, 17),
      score: read(d, 21),
      pressure: read(d, 37),
      grid: d.slice(41, 121),
      preview: d.slice(122, 130),
    };
  }
  function resolve(token: Token, events: Trace[] = []) {
    let board = summary(token);
    while (board.phase === 2) {
      const counter = bytes(board.counter + 1);
      const random = call(
        22,
        ...token.seed,
        ...Array(32 - token.seed.length).fill(0),
        token.seed.length,
        ...counter,
      );
      const result = transition(
        call(4, ...token.config, ...token.state, ...counter, ...random),
      );
      token = { ...token, state: result.state };
      events.push(...result.events);
      board = summary(token);
    }
    return { token, board, events };
  }
  function initialize(rules: number[], seed: number[]) {
    const config = call(1, ...rules.slice(2));
    return {
      ...resolve({ config, state: call(3, ...config), seed }),
      target: read(rules, 75),
      limit: read(rules, 66, 2),
    };
  }
  function campaign(index: number) {
    return initialize(
      call(
        25,
        1 + Math.floor(index / 10),
        1 + (index % 10),
        ...catalog.levels[index],
      ),
      [index + 1],
    );
  }
  function practice(day: number) {
    const { realm, kind, value } = daily(day);
    const [bonus, trigger, threshold, height] = catalog.guardians[realm - 1];
    return initialize(
      [
        abi,
        0,
        ...Array(64).fill(0),
        ...bytes(catalog.maxMoves, 2),
        bonus,
        trigger,
        ...bytes(threshold, 2),
        height,
        1,
        ...Array(11).fill(0),
        kind,
        value,
      ],
      bytes(day),
    );
  }
  function play(token: Token, move: Action) {
    const board = summary(token);
    const action = bytes(board.action);
    const input = [...token.config, ...token.state];
    function execute() {
      switch (move.type) {
        case "Slide":
          return call(
            5,
            ...input,
            ...action,
            ...bytes(board.moves, 2),
            move.row,
            move.start,
            move.dest,
          );
        case "Bonus":
          return call(6, ...input, ...action, move.row, move.col);
        case "Reroll":
          return call(7, ...input, ...action);
        case "Finish":
          return call(8, ...input, move.reason);
      }
    }
    const { state, events } = transition(execute());
    return resolve({ ...token, state }, events);
  }
  return {
    version,
    daily,
    dayAt: (time: number) => read(call(29, ...bytes(time, 8)), 0),
    campaign,
    practice,
    play,
    merge: (stars: number[], incoming = 0n) =>
      progress(
        call(
          24,
          ...stars,
          ...Array.from({ length: 25 }, (_, i) =>
            Number((incoming >> BigInt(8 * i)) & 255n),
          ),
        ),
      ),
    record: (stars: number[], index: number, token: Token) =>
      progress(
        call(
          26,
          ...stars,
          1 + Math.floor(index / 10),
          1 + (index % 10),
          ...token.state,
        ),
      ),
  };
}
export type Board = ReturnType<ReturnType<typeof engine>["play"]>["board"];

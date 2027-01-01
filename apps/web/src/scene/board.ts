import {
  PlaneGeometry,
  OrthographicCamera,
  Scene,
  SRGBColorSpace,
  TextureLoader,
  WebGLRenderer,
} from "three";
import { effects } from "./effects";
import { art, effect, reduced } from "../ui/assets";
import type { Board, Trace } from "../core/engine";
import type { Move } from "@zkube/bridge";

import { runes, tile, type Tile as Block } from "./materials";
import { sweep } from "./motion";
type Drag = { block: Block; x: number; min: number; max: number };
export async function createBoard(
  host: HTMLElement,
  realm: number,
  initial: Board,
  submit: (move: Move) => void,
) {
  const loader = new TextureLoader();
  const textures = await Promise.all(
    [1, 2, 3, 4].map((w) => loader.loadAsync(art(realm, "block-" + w))),
  );
  for (const texture of textures) texture.colorSpace = SRGBColorSpace;
  const renderer = new WebGLRenderer({ alpha: true, antialias: true });
  const canvas = renderer.domElement;
  renderer.setPixelRatio(Math.min(2, devicePixelRatio));
  const scene = new Scene(),
    camera = new OrthographicCamera(-0.1, 8.1, 10.12, -1.56, 0.1, 30);
  camera.position.z = 10;
  const plane = new PlaneGeometry();

  const palette: Record<string, string> = await (
    await fetch(art(realm, "tokens", "json"))
  ).json();
  host.parentElement!.style.setProperty("--key", palette["light-key"]);
  host.parentElement!.style.setProperty("--glow", palette["light-glow"]);
  const tiles = runes(scene, plane, textures, palette);
  const previewRow =
    camera.bottom + ((camera.right - camera.left) * 0.13) / 2 - 0.5;
  const ghost = tile(0, 0, 1);
  ghost.mesh.visible = false;
  let blocks: Block[] = [],
    board = initial,
    drag: Drag | undefined,
    busy = false,
    armed = false,
    closed = false;

  const fx = await effects(scene, palette);
  let frame = 0,
    previous = 0,
    seconds = 0,
    hitStopTimer = 0,
    nap = 0;
  const jobs = new Set<(dt: number) => void>();
  function draw() {
    if (!closed && !frame) {
      clearTimeout(nap);
      frame = requestAnimationFrame(tick);
    }
  }
  function tick(now: number) {
    const dt = Math.min(0.05, Math.max(0, (now - previous) / 1000));
    previous = now;
    const still = reduced();
    const frozen = hitStopTimer > 0 && !still;
    hitStopTimer = Math.max(0, hitStopTimer - dt);
    if (!frozen) {
      seconds += dt;
      for (const job of jobs) job(dt);
    }
    const active = fx.tick(frozen ? 0 : still ? 10 : dt);
    tiles.render(blocks, ghost, still ? -1 : seconds);
    renderer.render(scene, camera);
    canvas.dataset.calls = String(
      Math.max(Number(canvas.dataset.calls ?? 0), renderer.info.render.calls),
    );
    frame = 0;
    if (jobs.size || active || frozen || (!still && (drag || armed))) draw();
    else if (!still && !busy) {
      const phase = seconds % 5;
      if (phase < 3.6) draw();
      else
        nap = window.setTimeout(
          () => {
            seconds += 5 - phase;
            previous = performance.now();
            draw();
          },
          (5 - phase) * 1000,
        );
    }
  }
  function tween(ms: number, step: (t: number) => void) {
    if (closed) return Promise.resolve();
    if (!ms || reduced()) {
      step(1);
      draw();
      return Promise.resolve();
    }
    return new Promise<void>((resolve) => {
      let elapsed = 0;
      function run(dt: number) {
        elapsed += dt * 1000;
        const t = closed || reduced() ? 1 : Math.min(1, elapsed / ms);
        if (!closed) step(t);
        if (t === 1) {
          jobs.delete(run);
          resolve();
        }
      }
      jobs.add(run);
      draw();
    });
  }
  const resize = new ResizeObserver(() => {
    renderer.setSize(host.clientWidth, host.clientHeight, false);
    draw();
  });
  function add(cells: number[], base: number, previous: Block[] = []) {
    for (let i = 0; i < cells.length;) {
      const width = cells[i];
      if (!width) {
        i++;
        continue;
      }

      const row = base + Math.floor(i / 8),
        col = i % 8;
      const b =
        previous.find(
          (b) => b.row === row && b.col === col && b.width === width,
        ) ?? tile(row, col, width);
      const { mesh } = b;
      b.lift = b.highlight = b.flash = b.dissolve = b.threat = 0;
      mesh.rotation.set(0, 0, 0);
      mesh.position.set(col + width / 2, row + 0.5, 1);
      mesh.scale.set(width - 0.06, 0.94, 1);
      blocks.push(b);
      i += width;
    }
  }
  function reset() {
    const previous = blocks;
    blocks = [];
    add(board.grid, 0, previous);
    add(board.preview, previewRow, previous);
    canvas.dataset.grid = board.grid.join("");
    draw();
  }
  function pointer(e: PointerEvent) {
    const box = canvas.getBoundingClientRect();
    const x =
        camera.left +
        ((e.clientX - box.x) * (camera.right - camera.left)) / box.width,
      row = Math.floor(
        camera.top -
          ((e.clientY - box.y) * (camera.top - camera.bottom)) / box.height,
      );
    if (row < 0 || row >= 10 || x < 0 || x >= 8) return { x };
    const wave = armed && board.bonus === 3;
    return {
      x,
      block: blocks.find(
        (b) => b.row === row && (wave || (x >= b.col && x < b.col + b.width)),
      ),
    };
  }
  function highlight(target?: Block) {
    for (const b of blocks) {
      if (b.row < 0) continue;
      const selected =
        target &&
        (board.bonus === 3
          ? b.row === target.row
          : board.bonus === 2
            ? b.width === target.width
            : b === target);
      b.highlight = selected ? 1 : 0;
    }
    draw();
  }
  canvas.onpointerdown = (e) => {
    if (busy || drag || !e.isPrimary) return;
    const { x, block } = pointer(e);
    if (!block) return;
    const { row, col, width } = block;
    if (armed) {
      canvas.setPointerCapture(e.pointerId);
      highlight(block);
      return;
    }
    canvas.setPointerCapture(e.pointerId);
    let min = col,
      max = col;
    while (min > 0 && !board.grid[row * 8 + min - 1]) min--;
    while (max + width < 8 && !board.grid[row * 8 + max + width]) max++;
    drag = { x, block, min, max };
    block.lift = 1;
    block.mesh.position.y += 0.08;
    ghost.width = width;
    ghost.mesh.scale.copy(block.mesh.scale);
    draw();
  };
  canvas.onpointermove = (e) => {
    if (busy || !e.isPrimary) return;
    const { x, block } = pointer(e);
    if (!drag) {
      if (armed) highlight(block);
      return;
    }
    const { block: b, min, max } = drag;
    const left = Math.max(min, Math.min(max, b.col + x - drag.x));
    b.mesh.position.x = left + b.width / 2;
    let row = b.row;
    const col = Math.round(left);
    while (
      row &&
      !board.grid
        .slice((row - 1) * 8 + col, (row - 1) * 8 + col + b.width)
        .some(Boolean)
    )
      row--;
    ghost.mesh.visible = col !== b.col;
    ghost.mesh.position.set(col + b.width / 2, row + 0.5, 0.4);
    draw();
  };
  function release(cancel = false) {
    if (!drag) return;
    const { block: b } = drag;
    b.lift = 0;
    drag = undefined;
    ghost.mesh.visible = false;
    const dest = Math.round(b.mesh.position.x - b.width / 2);
    if (cancel || dest === b.col) b.mesh.position.x = b.col + b.width / 2;
    b.mesh.position.y = b.row + 0.5;
    highlight();
    if (!cancel && dest !== b.col)
      submit({ type: "Slide", row: b.row, start: b.col, dest });
  }
  canvas.onpointerup = (e) => {
    if (!e.isPrimary || busy) return;
    if (armed && canvas.hasPointerCapture(e.pointerId)) {
      const { block } = pointer(e);
      highlight();
      if (block)
        submit({
          type: "Bonus",
          kind: board.bonus as 1 | 2 | 3,
          row: block.row,
          col: block.col,
        });
    } else release();
  };
  canvas.onpointercancel = () => (armed ? highlight() : release(true));
  canvas.onpointerleave = () => {
    if (armed && !busy) highlight();
  };
  async function move(group: Trace[]) {
    const starts = new Map<Block, Block["mesh"]["position"]>();
    for (const { p } of group) {
      const b = blocks.find((b) => b.row === p[1] && b.col === p[2])!;
      if (!starts.has(b)) starts.set(b, b.mesh.position.clone());
      b.row = p[3];
      b.col = p[4];
    }
    const fall = group[0].p[0] === 1;
    if (!fall) {
      effect("swipe");
      await tween(100, (t) => {
        for (const [b, start] of starts)
          b.mesh.position.x =
            start.x + (b.col + b.width / 2 - start.x) * t * t * (3 - 2 * t);
      });
      return;
    }
    const distance = Math.max(
      0.001,
      ...Array.from(starts, ([b, start]) => start.y - b.row - 0.5),
    );
    const drop = Math.min(280, Math.max(80, 110 * Math.sqrt(distance)));
    const duration = drop + 140;
    await tween(duration, (t) => {
      for (const [b, start] of starts) {
        const dy = start.y - b.row - 0.5,
          land = drop * Math.sqrt(Math.max(0, dy) / distance);
        const elapsed = t * duration;
        const progress = land ? Math.min(1, elapsed / land) : 1;
        const bounce = Math.max(0, Math.min(1, (elapsed - land) / 140));
        const squash = 0.14 * Math.sin(2 * Math.PI * bounce) * (1 - bounce);
        b.mesh.position.y = start.y - dy * progress ** 2 - 0.47 * squash;
        b.mesh.scale.set(
          (b.width - 0.06) * (1 + 0.6 * squash),
          0.94 * (1 - squash),
          1,
        );
      }
    });
  }
  async function clear({ kind, p }: Trace, clears: number) {
    const line = kind === 2;
    const removed = blocks.filter(
      (b) =>
        b.row >= 0 &&
        (line
          ? (p[0] + 256 * p[1]) & (1 << b.row)
          : p[1 + b.row] & (1 << b.col)),
    );
    effect(line ? "explode" : "bonus-activate");
    if (!removed.length) return;

    const rows = line ? [...new Set(removed.map((b) => b.row))] : [];
    if (!reduced()) {
      hitStopTimer = clears >= 2 || rows.length > 1 ? 0.065 : 0.04;
      for (const b of removed) b.flash = 0.8;
      fx.clear(removed, Math.max(rows.length, clears), rows);
    }
    const duration = 220 + 35 * Math.max(0, rows.length - 1);
    await tween(duration, (t) => {
      for (const b of removed) {
        const progress = sweep(
          (t * duration - 35 * Math.max(0, rows.indexOf(b.row))) / 220,
        );
        b.flash = 0.8 * (1 - progress);
        b.dissolve = progress;
      }
    });
    blocks = blocks.filter((b) => !removed.includes(b));
  }
  async function insert(row: number[]) {
    blocks = blocks.filter((b) => b.row >= 0);
    add(row, previewRow);
    const rising = blocks.map((b) => {
      const from = b.mesh.position.y;
      b.row = b.row < 0 ? 0 : b.row + 1;

      return { b, from };
    });
    host.classList.add("rising");
    await tween(260, (t) => {
      const f = 1 + 2.2 * (t - 1) ** 3 + 1.2 * (t - 1) ** 2;
      for (const { b, from } of rising)
        b.mesh.position.y = from + (b.row + 0.5 - from) * f;
    });
    host.classList.remove("rising");
  }
  async function present(next: Board, events: Trace[], points: number) {
    let combo = 0,
      clears = 0;
    for (let i = 0; i < events.length && !closed; i++) {
      const event = events[i];
      if (event.kind === 1) {
        const group = [event];
        while (events[i + 1]?.kind === 1 && events[i + 1].p[0] === event.p[0])
          group.push(events[++i]);
        await move(group);
      } else if (event.kind === 2 || event.kind === 4) {
        if (event.kind === 2)
          combo +=
            (event.p[0] + 256 * event.p[1]).toString(2).split("1").length - 1;
        if (event.kind === 2) clears++;
        await clear(event, clears);
      } else if (event.kind === 3) {
        await insert(event.p);
      } else if (event.kind === 8 && !reduced()) {
        fx.burst(4, 5, 10.4);
      } else if (event.kind === 5) {
        board = { ...board, grid: event.p };
        reset();
      }
    }
    if (closed) return 0;
    if (points > 0 && !reduced()) {
      const pop = document.createElement("strong");
      pop.textContent = "+" + points + (combo > 1 ? " ×" + combo : "");
      pop.onanimationend = () => pop.remove();
      host.append(pop);
    }
    board = next;
    reset();
    return combo;
  }
  host.append(canvas);
  resize.observe(host);
  reset();
  return {
    present,
    arm(value: boolean) {
      if (drag) release(true);
      armed = value;
      canvas.style.cursor = value ? "crosshair" : "";
      highlight();
    },
    lock(value: boolean) {
      busy = value;
      if (!value) reset();
    },
    dispose() {
      closed = true;
      resize.disconnect();
      fx.dispose();

      clearTimeout(nap);
      cancelAnimationFrame(frame);
      for (const job of jobs) job(0);
      tiles.dispose();
      for (const resource of [...textures, plane, renderer]) resource.dispose();
      canvas.remove();
    },
  };
}

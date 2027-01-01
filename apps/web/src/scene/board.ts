import {
  PlaneGeometry,
  OrthographicCamera,
  Scene,
  SRGBColorSpace,
  TextureLoader,
  WebGLRenderer,
} from "three";
import { effects } from "./effects";
import { art, effect, reduced, tone } from "../ui/assets";
import type { Board, Trace } from "../core/engine";
import type { Move } from "@zkube/bridge";

import { runes, tile, type Tile as Block } from "./materials";
import { sweep, clamp, landing, out, backOut } from "./motion";
type Drag = { block: Block; x: number; min: number; max: number; dest: number };
export async function createBoard(
  host: HTMLElement,
  realm: number,
  initial: Board,
  submit: (move: Move) => void,
  cancelAim: () => void,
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
    if (aim && board.bonus === 1 && !still)
      aim.mesh.position.x =
        aim.col + aim.width / 2 + 0.025 * Math.sin(seconds * 60);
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

  const guides = document.createElement("div");
  guides.className = "guides";
  function mark(
    name: string,
    x: number,
    row: number,
    width: number,
    height = 1,
  ) {
    const el = document.createElement("i");
    el.className = name;
    el.style.cssText = `left:${x * 12.5}%;bottom:${row * 10}%;width:${width * 12.5}%;height:${height * 10}%`;
    guides.append(el);
    return el;
  }
  let aim: Block | undefined;
  function highlight(target?: Block) {
    aim = target;
    guides.replaceChildren();
    for (const b of blocks) {
      if (b.row < 0) continue;
      b.mesh.position.x = b.col + b.width / 2;
      const selected =
        target &&
        (board.bonus === 3
          ? b.row === target.row
          : board.bonus === 2
            ? b.width === target.width
            : b === target);
      b.highlight = selected ? 1 : 0;
      b.threat = armed && !selected ? 0.7 : 0;
      if (selected && target && board.bonus === 2 && b !== target) {
        const dx = b.col - target.col,
          dy = target.row - b.row;
        const link = mark(
          "link",
          target.col + target.width / 2,
          target.row + 0.5,
          Math.hypot(dx, dy),
          0.04,
        );
        link.style.rotate = Math.atan2(dy, dx) + "rad";
      }
    }
    if (target) {
      if (board.bonus === 3) mark("wave", 0, target.row, 8);
      if (board.bonus === 1)
        mark("reticle", target.col + (target.width - 1) / 2, target.row, 1);
    }
    draw();
  }
  function feedback(ms: number, col: number) {
    tone("tick", col, col + 0.5);
    if (!reduced() && navigator.userActivation?.hasBeenActive)
      navigator.vibrate?.(ms);
  }
  const settling = new WeakSet<Block>();
  function settle(b: Block, cancel: boolean) {
    settling.add(b);
    const m = b.mesh,
      start = m.position.clone(),
      scale = m.scale.clone(),
      lift = b.lift;
    const dx = b.col + b.width / 2 - start.x;
    const duration = cancel ? 110 : clamp(55 + 45 * Math.abs(dx), 65, 115);
    return tween(duration, (t) => {
      if (!settling.has(b)) return;
      const f = backOut(t, cancel ? 1.6 : 1.35);
      m.position.set(
        start.x + dx * f,
        start.y + (b.row + 0.5 - start.y) * f,
        t === 1 ? 1 : 1.5,
      );
      m.scale.set(
        scale.x + (b.width - 0.06 - scale.x) * f,
        scale.y + (0.94 - scale.y) * f,
        1,
      );
      b.lift = lift * (1 - t);
      if (t === 1) settling.delete(b);
    });
  }
  canvas.onpointerdown = (e) => {
    if (busy || drag || !e.isPrimary || e.button !== 0) return;
    const { x, block } = pointer(e);
    if (!armed && !block) return;
    canvas.setPointerCapture(e.pointerId);
    if (armed) {
      highlight(block);
      return;
    }
    if (!block) return;
    const { row, col, width, mesh } = block;
    settling.delete(block);
    let min = col,
      max = col;
    while (min > 0 && !board.grid[row * 8 + min - 1]) min--;
    while (max + width < 8 && !board.grid[row * 8 + max + width]) max++;
    const held = (drag = { x, block, min, max, dest: col });
    mark("rail", min, row, max + width - min);
    feedback(8, col);
    mesh.position.z = 1.5;
    ghost.width = width;
    ghost.mesh.scale.set(width - 0.06, 0.94, 1);
    ghost.mesh.position.copy(mesh.position);
    void tween(85, (t) => {
      if (drag !== held) return;
      const f = out(t);
      block.lift = f;
      mesh.position.y = row + 0.5 + 0.1 * f;
      mesh.scale.set(
        (width - 0.06) * (1.06 - 0.015 * f),
        0.94 * (0.95 + 0.095 * f),
        1,
      );
    });
  };
  canvas.onpointermove = (e) => {
    if (busy || !e.isPrimary) return;
    const { x, block } = pointer(e);
    if (!drag) {
      if (armed && aim !== block) highlight(block);
      return;
    }
    const held = drag,
      { block: b, min, max } = held;
    const raw = b.col + x - held.x,
      left = clamp(raw, min, max);
    b.mesh.position.x =
      left + b.width / 2 + 0.14 * Math.tanh((raw - left) / 0.6);
    draw();
    const dest = Math.round(left);
    if (dest === held.dest) return;
    const direction = Math.sign(dest - held.dest);
    while (held.dest !== dest) {
      held.dest += direction;
      feedback(4, held.dest);
    }
    const { row, complete } = landing(board.grid, b, dest);
    guides.replaceChildren();
    mark("rail", min, b.row, max + b.width - min);
    ghost.mesh.visible = dest !== b.col;
    if (row < b.row) mark("ribbon", dest, row, b.width, b.row - row + 1);
    if (complete) mark("complete", 0, row, 8);
    for (const other of blocks)
      if (other !== b) {
        other.highlight = complete && other.row === row ? 0.85 : 0;
        other.mesh.position.y = other.row + 0.5 + 0.05 * other.highlight;
      }
    const start = ghost.mesh.position.clone();
    void tween(50, (t) => {
      if (drag !== held || held.dest !== dest) return;
      ghost.mesh.position.set(
        start.x + (dest + b.width / 2 - start.x) * out(t),
        start.y + (row + 0.5 - start.y) * out(t),
        0.4,
      );
    });
  };
  function release(cancel = false) {
    if (!drag) return;
    const { block: b, dest } = drag;
    drag = undefined;
    guides.replaceChildren();
    ghost.mesh.visible = false;
    for (const other of blocks)
      if (other.highlight) {
        other.highlight = 0;
        other.mesh.position.y = other.row + 0.5;
      }
    if (cancel || dest === b.col) void settle(b, true);
    else submit({ type: "Slide", row: b.row, start: b.col, dest });
  }
  canvas.onpointerup = (e) => {
    if (!e.isPrimary || busy || e.button !== 0) return;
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
      else cancelAim();
    } else release();
  };
  canvas.onpointercancel = () => (armed ? cancelAim() : release(true));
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
      const b = group[0].p;
      effect("swipe", 0, b[4] + b[5] / 2);
      await Promise.all([...starts.keys()].map((b) => settle(b, false)));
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
  host.append(canvas, guides);
  resize.observe(host);
  reset();
  return {
    present,
    arm(value: boolean) {
      if (drag) release(true);
      armed = value;
      host.classList.toggle("armed", value);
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
      guides.remove();
    },
  };
}

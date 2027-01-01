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
import {
  slide,
  pitch,
  triad,
  sweep,
  clamp,
  landing,
  out,
  backOut,
} from "./motion";
type Drag = {
  raw: number;
  block: Block;
  x: number;
  min: number;
  max: number;
  dest: number;
};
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
  let trauma = 0,
    impact = 0;
  function shake(px: number) {
    if (reduced()) return;
    trauma = 1;
    impact = px;
    draw();
  }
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
    trauma = still ? 0 : Math.max(0, trauma - dt / (0.16 + impact * 0.009));
    const offset = (trauma ** 2 * impact * 8.2) / Math.max(1, host.clientWidth);
    camera.position.x = offset * Math.sin(now * 0.14);
    camera.position.y = offset * Math.cos(now * 0.11);
    const active = fx.tick(frozen ? 0 : still ? 10 : dt);
    if (aim && board.bonus === 1 && !still)
      aim.mesh.position.x =
        aim.col + aim.width / 2 + 0.025 * Math.sin(seconds * 60);
    tiles.render(blocks, ghost, still ? -1 : seconds);
    renderer.render(scene, camera);
    if (renderer.info.render.calls > Number(canvas.dataset.calls ?? 0))
      canvas.dataset.calls = String(renderer.info.render.calls);
    frame = 0;
    if (trauma || jobs.size || active || frozen || (!still && (drag || armed)))
      draw();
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
  let hovered: Block | undefined;
  function hover(block?: Block) {
    if (hovered === block) return;
    if (hovered) hovered.highlight = 0;
    hovered = block;
    if (block) block.highlight = 0.45;
    draw();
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
  const settling = new WeakMap<Block, symbol>();
  function settle(b: Block, cancel: boolean) {
    const snap = Symbol();
    settling.set(b, snap);
    const m = b.mesh,
      start = m.position.clone(),
      scale = m.scale.clone(),
      lift = b.lift;
    const dx = b.col + b.width / 2 - start.x;
    const duration = cancel ? 110 : clamp(55 + 45 * Math.abs(dx), 65, 115);
    return tween(duration, (t) => {
      if (settling.get(b) !== snap) return;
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
  let pointerId: number | undefined;
  function capture(id: number, active: boolean) {
    try {
      if (active) canvas.setPointerCapture(id);
      else if (canvas.hasPointerCapture(id)) canvas.releasePointerCapture(id);
    } catch (error) {
      if (!(error instanceof DOMException && error.name === "NotFoundError"))
        throw error;
      return false;
    }
    return true;
  }
  function position(held: Drag) {
    const { block: b, min, max, raw } = held;
    const { x, dest, sx, sy } = slide(raw, min, max, b.width, b.lift);
    b.mesh.position.x = x;
    b.mesh.scale.set(sx, sy, 1);
    draw();
    return dest;
  }
  canvas.onpointerdown = (e) => {
    if (busy || pointerId !== undefined || !e.isPrimary || e.button !== 0)
      return;
    const { x, block } = pointer(e);
    if (!armed && !block) return;
    if (!capture(e.pointerId, true)) return;
    pointerId = e.pointerId;
    if (armed) {
      highlight(block);
      return;
    }
    if (!block) return;
    hover();
    const { row, col, width, mesh } = block;
    settling.delete(block);
    let min = col,
      max = col;
    while (min > 0 && !board.grid[row * 8 + min - 1]) min--;
    while (max + width < 8 && !board.grid[row * 8 + max + width]) max++;
    const held = (drag = { x, block, min, max, dest: col, raw: col });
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
      position(held);
    });
  };
  canvas.onpointermove = (e) => {
    if (busy || !e.isPrimary) return;
    const { x, block } = pointer(e);
    if (!drag) {
      if (armed) {
        if (aim !== block) highlight(block);
      } else if (e.pointerType === "mouse") hover(block);
      return;
    }
    const held = drag,
      { block: b, min, max } = held;
    if (pointerId !== e.pointerId) return;
    held.raw = b.col + x - held.x;
    const dest = position(held);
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
    if (!e.isPrimary || busy || e.button !== 0 || pointerId !== e.pointerId)
      return;
    if (drag) {
      drag.raw = drag.block.col + pointer(e).x - drag.x;
      drag.dest = position(drag);
    }
    pointerId = undefined;
    capture(e.pointerId, false);
    if (armed) {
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
  function cancelPointer() {
    if (pointerId === undefined) return;
    const id = pointerId;
    pointerId = undefined;
    capture(id, false);
    release(true);
  }
  canvas.onlostpointercapture = canvas.onpointercancel = (e: PointerEvent) => {
    if (pointerId !== e.pointerId) return;
    cancelPointer();
    if (armed) cancelAim();
  };

  canvas.onpointerleave = () => {
    hover();
    if (armed && !busy) highlight();
  };
  async function move(group: Trace[], removed: Block[] = []) {
    const starts = new Map<Block, Block["mesh"]["position"]>();
    for (const { p } of group) {
      const b = blocks.find(
        (b) => !removed.includes(b) && b.row === p[1] && b.col === p[2],
      )!;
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
    const landed = new Set<Block>();
    const duration =
      drop +
      140 +
      Math.min(90, Math.max(...Array.from(starts.keys(), (b) => b.col * 18)));
    await tween(duration, (t) => {
      for (const [b, start] of starts) {
        const dy = start.y - b.row - 0.5,
          land = drop * Math.sqrt(Math.max(0, dy) / distance);
        const elapsed = Math.max(0, t * duration - Math.min(90, b.col * 18));
        if (!reduced() && elapsed >= land && !landed.has(b)) {
          landed.add(b);
          fx.dust(b.mesh.position.x, b.row);
          tone("land", dy, b.mesh.position.x);
        }
        const progress = land ? Math.min(1, elapsed / land) : 1;
        const bounce = Math.max(0, Math.min(1, (elapsed - land) / 140));
        const squash = 0.14 * Math.sin(2 * Math.PI * bounce) * (1 - bounce);
        b.mesh.position.y = start.y - dy * progress ** 2 - 0.47 * squash;
        b.mesh.scale.set(
          (b.width - 0.06) * (1 + 0.6 * squash),
          0.94 * (1 - squash + (progress < 1 ? 0.06 * progress : 0)),
          1,
        );
      }
    });
  }
  async function clear(
    { kind, p }: Trace,
    clears: number,
    fall: Trace[],
    reward: (x: number, y: number) => void,
  ) {
    const line = kind === 2,
      hammer = !line && p[0] === 1,
      totem = !line && p[0] === 2,
      wave = !line && p[0] === 3;
    const removed = blocks.filter(
      (b) =>
        b.row >= 0 &&
        (line
          ? (p[0] + 256 * p[1]) & (1 << b.row)
          : p[1 + b.row] & (1 << b.col)),
    );

    if (!removed.length) return;
    const rows = line || wave ? [...new Set(removed.map((b) => b.row))] : [];
    const strength = Math.max(rows.length, clears);
    const area = removed.reduce((n, b) => n + b.width, 0);
    const x =
      removed.reduce((n, b) => n + b.width * (b.col + b.width / 2), 0) / area;
    const y = removed.reduce((n, b) => n + b.width * (b.row + 0.5), 0) / area;
    if (totem || hammer) {
      if (totem) highlight(removed[0]);
      await tween(hammer ? 160 : 230, (t) => {
        for (const b of removed) {
          b.highlight = t;
          if (hammer) b.mesh.position.y = y + 0.4 * Math.sin(Math.PI * t);
        }
      });
      highlight();
    }
    effect(line ? "explode" : "bonus-activate", pitch(clears), x);
    if (totem) triad.forEach((n) => tone("chime", n));
    if (!reduced()) {
      hitStopTimer = hammer || strength >= 2 ? 0.065 : 0.04;
      shake(hammer || wave || strength >= 3 ? 7 : strength >= 2 ? 4.5 : 2.5);
      if (hammer) fx.burst(x, y, 5);
      if (totem) fx.pulse("#ffda74");
      for (const b of removed) b.flash = 0.8;
      fx.clear(removed, strength, rows);
    }
    reward(x, y);
    const duration = 220 + 35 * Math.max(0, rows.length - 1);
    const wipe = tween(duration, (t) => {
      for (const b of removed) {
        const f = clamp(
          (t * duration - 35 * Math.max(0, rows.indexOf(b.row))) / 220,
        );
        b.flash = 0.8 * (1 - sweep(f));
        b.dissolve = rows.length ? sweep(f) : 0;
        if (!rows.length)
          b.mesh.scale.set(
            (b.width - 0.06) * (1 - f * f),
            0.94 * (1 - f * f),
            1,
          );
      }
    });
    if (fall.length) {
      await tween(duration * 0.65, () => {});
      if (!closed) await move(fall, removed);
    }
    await wipe;
    blocks = blocks.filter((b) => !removed.includes(b));
  }
  async function insert(row: number[]) {
    host.classList.add("rising");
    await tween(70, () => {});
    const previous = blocks;
    blocks = blocks.filter((b) => b.row >= 0);
    add(row, previewRow, previous);
    const rising = blocks.map((b) => {
      const from = b.mesh.position.y;
      b.row = b.row < 0 ? 0 : b.row + 1;

      return { b, from };
    });

    await tween(260, (t) => {
      const f = backOut(t, 1.5);
      for (const { b, from } of rising)
        b.mesh.position.y = from + (b.row + 0.5 - from) * f;
    });
    host.classList.remove("rising");
    if (!reduced())
      for (const { b } of rising) if (!b.row) fx.dust(b.mesh.position.x, 0);
  }

  async function preview(row: number[], inserted: boolean) {
    const old = blocks.filter((b) => b.row < 0);
    async function flip(list: Block[], incoming: boolean) {
      const ms = 120 + 22 * Math.max(0, list.length - 1);
      await tween(ms, (t) =>
        list.forEach((b, i) => {
          const f = clamp((t * ms - i * 22) / 120);
          b.mesh.rotation.y = (Math.PI / 2) * (incoming ? 1 - f : f);
          b.highlight = Math.sin(Math.PI * f);
        }),
      );
    }
    if (!inserted) {
      tone("chime", 7);
      await flip(old, false);
    }
    blocks = blocks.filter((b) => b.row >= 0);
    add(row, previewRow);
    const fresh = blocks.filter((b) => b.row < 0);
    if (inserted)
      await tween(180, (t) => {
        for (const b of fresh)
          b.mesh.position.y = previewRow + 0.5 + out(t) - 1;
      });
    else {
      if (!reduced()) fresh.forEach(fx.release);
      await flip(fresh, true);
    }
  }
  function celebrate() {
    if (reduced()) return;
    fx.celebrate();
    shake(9);
  }
  async function present(
    next: Board,
    events: Trace[],
    reward: (
      x: number,
      y: number,
      combo: number,
      animate: typeof tween,
    ) => Promise<void>,
  ) {
    let combo = 0,
      clears = 0,
      inserted = false;
    let flight = Promise.resolve();
    const last = events.findLastIndex((e) => e.kind === 2 || e.kind === 4);
    function group(i: number, gravity: number) {
      const list: Trace[] = [];
      while (events[i]?.kind === 1 && events[i].p[0] === gravity)
        list.push(events[i++]);
      return list;
    }
    for (let i = 0; i < events.length && !closed; i++) {
      const event = events[i];
      switch (event.kind) {
        case 1: {
          const moves = group(i, event.p[0]);
          i += moves.length - 1;
          await move(moves);
          break;
        }
        case 2:
        case 4: {
          if (event.kind === 2) {
            combo +=
              (event.p[0] + 256 * event.p[1]).toString(2).split("1").length - 1;
            clears++;
          }
          const fall = group(i + 1, 1);
          await clear(event, clears, fall, (x, y) => {
            if (i === last) flight = reward(x, y, combo, tween);
          });
          i += fall.length;
          break;
        }
        case 3:
          inserted = true;
          await insert(event.p);
          break;
        case 5:
          board = { ...board, grid: event.p };
          reset();
          break;
        case 6:
          await preview(event.p.slice(1), inserted);
          break;
        case 7:
          busy = true;
          hover();
          break;
        case 8:
          host.classList.add("earned");
          celebrate();
          [...triad, 12].forEach((n, i) => tone("chime", n, 4, i * 0.09));
          break;
      }
    }
    if (last < 0 && !closed) flight = reward(4, 5, combo, tween);
    await flight;
    if (closed) return 0;
    board = next;
    reset();
    return combo;
  }
  host.append(canvas, guides);
  resize.observe(host);
  reset();
  return {
    present,
    celebrate,
    cancelPointer,
    arm(value: boolean) {
      cancelPointer();
      hover();
      armed = value;
      host.classList.toggle("armed", value);
      canvas.style.cursor = value ? "crosshair" : "";
      highlight();
    },
    lock(value: boolean) {
      hover();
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

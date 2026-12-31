import {
  Mesh,
  MeshBasicMaterial,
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

type Block = {
  row: number;
  col: number;
  width: number;
  mesh: Mesh<PlaneGeometry, MeshBasicMaterial>;
};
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
  const materials = textures.map(
    (map) => new MeshBasicMaterial({ map, transparent: true }),
  );
  const previews = materials.map((m) => {
    const dim = m.clone();
    dim.opacity = 0.68;
    return dim;
  });
  const previewRow =
    camera.bottom + ((camera.right - camera.left) * 0.13) / 2 - 0.5;
  const lit = materials.map((m) => {
    const bright = m.clone();
    bright.color.multiplyScalar(1.7);
    return bright;
  });
  const ghost = new Mesh(plane, materials[0].clone());
  ghost.material.opacity = 0.55;
  ghost.visible = false;
  scene.add(ghost);
  let blocks: Block[] = [],
    board = initial,
    drag: Drag | undefined,
    busy = false,
    armed = false,
    closed = false;
  const draw = () => renderer.render(scene, camera);
  const fx = await effects(scene, plane, draw, realm);
  const resize = new ResizeObserver(() => {
    renderer.setSize(host.clientWidth, host.clientHeight, false);
    draw();
  });
  function add(cells: number[], base: number) {
    for (let i = 0; i < cells.length;) {
      const width = cells[i];
      if (!width) {
        i++;
        continue;
      }
      const mesh = new Mesh(
        plane,
        (base < 0 ? previews : materials)[width - 1],
      );
      const row = base + Math.floor(i / 8),
        col = i % 8;
      mesh.position.set(col + width / 2, row + 0.5, 1);
      mesh.scale.set(width - 0.06, 0.94, 1);
      scene.add(mesh);
      blocks.push({ mesh, row, col, width });
      i += width;
    }
  }
  function reset() {
    for (const b of blocks) scene.remove(b.mesh);
    blocks = [];
    add(board.grid, 0);
    add(board.preview, previewRow);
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
      b.mesh.material = (selected ? lit : materials)[b.width - 1];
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
    block.mesh.material = lit[width - 1];
    block.mesh.position.y += 0.08;
    ghost.material.map = block.mesh.material.map;
    ghost.scale.copy(block.mesh.scale);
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
    ghost.visible = col !== b.col;
    ghost.position.set(col + b.width / 2, row + 0.5, 0.4);
    draw();
  };
  function release(cancel = false) {
    if (!drag) return;
    const { block: b } = drag;
    drag = undefined;
    ghost.visible = false;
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
  function tween(ms: number, step: (t: number) => void) {
    if (!ms || reduced()) {
      step(1);
      return Promise.resolve();
    }

    return new Promise<void>((resolve) => {
      const start = performance.now();
      function tick(now: number) {
        if (closed) return resolve();
        const t = Math.min(1, Math.max(0, (now - start) / ms));
        step(t);
        draw();
        if (t < 1) requestAnimationFrame(tick);
        else resolve();
      }
      requestAnimationFrame(tick);
    });
  }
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
    const still = reduced();
    if (!still) {
      if (line) fx.clear(removed, clears);
      else removed.forEach(fx.release);
    }
    for (const b of removed) {
      b.mesh.material = b.mesh.material.clone();
      if (line && !still) {
        b.mesh.material.alphaMap = b.mesh.material.map;
        b.mesh.material.map = null;
      }
    }
    const duration = line ? 60 : 340;
    await tween(duration, (t) => {
      for (const b of removed) {
        b.mesh.material.opacity = line
          ? 1 - 0.8 * Math.max(0, (t - 0.4) / 0.6)
          : 1 - t * t;
        if (!line && !still)
          b.mesh.scale.set(
            (b.width - 0.06) * (1 - 0.16 * t * t),
            0.94 * (1 - 0.16 * t * t),
            1,
          );
      }
    });
    for (const b of removed) {
      scene.remove(b.mesh);
      b.mesh.material.dispose();
    }
    blocks = blocks.filter((b) => !removed.includes(b));
  }
  async function insert(row: number[]) {
    for (const b of blocks) if (b.row < 0) scene.remove(b.mesh);
    blocks = blocks.filter((b) => b.row >= 0);
    add(row, previewRow);
    const rising = blocks.map((b) => {
      const from = b.mesh.position.y;
      b.row = b.row < 0 ? 0 : b.row + 1;
      b.mesh.material = materials[b.width - 1];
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
      for (const resource of [
        ...textures,
        ...materials,
        ...previews,
        plane,
        ...lit,
        ghost.material,
        renderer,
      ])
        resource.dispose();
      canvas.remove();
    },
  };
}

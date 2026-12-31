import {
  Mesh,
  MeshBasicMaterial,
  PlaneGeometry,
  Scene,
  SRGBColorSpace,
  TextureLoader,
} from "three";
import { art, ui } from "../ui/assets";

type Piece = { row: number; col: number; width: number };
type Particle = {
  x: number;
  y: number;
  size: number;
  end: number;
  life: number;
  delay?: number;
  gravity?: number;
  vx?: number;
  vy?: number;
  spin?: number;
  angle?: number;
  stretch?: number;
  stretchTo?: number;
  alpha?: number;
  fade?: number;
  tint?: string;
};
const jitter = (i: number) => ((i * 37) % 11) / 11;
const mix = (from: number, to: number, t: number) => from + (to - from) * t;
export async function effects(
  scene: Scene,
  plane: PlaneGeometry,
  draw: () => void,
  realm: number,
) {
  const loader = new TextureLoader();
  const names = [
    "burst",
    "ring-soft",
    "sweep",
    "glow",
    "mote",
    "shard-1",
    "shard-2",
    "shard-3",
    "shard-4",
    "spark-1",
    "spark-2",
    "spark-3",
  ];
  const textures = await Promise.all(
    names.map(async (name) => {
      const texture = await loader.loadAsync(ui("fx-" + name));
      texture.colorSpace = SRGBColorSpace;
      return texture;
    }),
  );
  const palette: Record<string, string> = await (
    await fetch(art(realm, "tokens", "json"))
  ).json();
  const glow = palette["light-glow"];
  const pool: Mesh<PlaneGeometry, MeshBasicMaterial>[] = [];
  const live = new Map<
    Mesh<PlaneGeometry, MeshBasicMaterial>,
    Particle & { start: number }
  >();
  let frame = 0;
  function tick(now: number) {
    for (const [mesh, p] of live) {
      const age = (now - p.start) / 1000,
        t = age / p.life;
      if (t < 0) continue;
      if (t >= 1) {
        scene.remove(mesh);
        live.delete(mesh);
        pool.push(mesh);
        continue;
      }
      mesh.visible = true;
      const size = mix(p.size, p.end, t),
        stretch = p.stretch ?? 1,
        fade = p.fade ?? 0.3;
      mesh.scale.set(size * mix(stretch, p.stretchTo ?? stretch, t), size, 1);
      mesh.position.set(
        p.x + (p.vx ?? 0) * age,
        p.y + (p.vy ?? 0) * age - 0.5 * (p.gravity ?? 0) * age * age,
        2,
      );
      mesh.rotation.z =
        (((p.angle ?? 0) + (p.spin ?? 0) * age) * Math.PI) / 180;
      mesh.material.opacity =
        (p.alpha ?? 1) * Math.min(1, (1 - t) / (1 - fade));
    }
    draw();
    frame = live.size ? requestAnimationFrame(tick) : 0;
  }
  function spawn(name: string, p: Particle) {
    if (live.size >= 240) return;
    const mesh =
      pool.pop() ??
      new Mesh(
        plane,
        new MeshBasicMaterial({ transparent: true, depthWrite: false }),
      );
    mesh.material.map = textures[names.indexOf(name)];
    mesh.material.color.set(p.tint ?? "#ffffff");
    mesh.visible = false;
    scene.add(mesh);
    live.set(mesh, { ...p, start: performance.now() + (p.delay ?? 0) * 1000 });
    if (!frame) frame = requestAnimationFrame(tick);
  }
  function burst(x: number, y: number, size: number) {
    spawn("burst", {
      x,
      y,
      size: size * 0.6,
      end: size * 1.1,
      tint: glow,
      life: 0.5,
      alpha: 0.42,
    });
    spawn("ring-soft", {
      x,
      y,
      size: size * 0.4,
      end: size * 1.2,
      tint: glow,
      life: 0.5,
      alpha: 0.55,
      fade: 0.2,
    });
  }
  function sweep(row: number) {
    const y = row + 0.5;
    spawn("sweep", {
      x: 4,
      y,
      life: 0.18,
      size: 0.52,
      end: 0.57,
      alpha: 0.8,
      fade: 0.45,
      stretch: 1.2 / 0.52,
      stretchTo: 8 / 0.52,
    });
    for (let i = 0; i < 6; i++)
      spawn("mote", {
        x: ((i + 0.5) * 8) / 6,
        y,
        delay: 0.04 * i,
        vx: (jitter(i) - 0.5) * 0.3,
        vy: 1.4 + 0.6 * jitter(i + 4),
        life: 0.6,
        size: 0.09,
        end: 0.06,
        alpha: 0.75,
        fade: 0.35,
      });
  }
  function release({ row, col, width }: Piece) {
    const x = col + width / 2,
      y = row + 0.5,
      seed = row * 8 + col;
    spawn("glow", {
      x,
      y,
      life: 0.5,
      size: 0.9,
      end: 1.35,
      alpha: 0.45,
      fade: 0.2,
      stretch: width * 0.9,
      tint: glow,
    });
    for (let i = 0; i < 2; i++)
      spawn("mote", {
        x: x + (jitter(seed + 3 * i) - 0.5) * (width - 0.3),
        y,
        delay: i * 0.05,
        life: 0.7,
        size: 0.12,
        end: 0.08,
        alpha: 0.8,
        tint: glow,
        vx: (jitter(seed + i) - 0.5) * 0.3,
        vy: 0.9 + 0.4 * jitter(seed + 5 + i),
      });
  }
  function shatter({ row, col, width }: Piece, reach: number, budget: number) {
    if (live.size > 186) return;
    const x = col + width / 2,
      y = row + 0.5,
      seed = row * 8 + col,
      tint = palette["block-tint-" + width],
      delay = 0.036;
    spawn("glow", {
      x,
      y,
      delay,
      life: 0.3,
      size: 0.9,
      end: 1.3,
      alpha: 0.55,
      fade: 0,
      stretch: width,
      tint,
    });
    const chunks = Math.min(
      16,
      budget,
      Math.round((8 + ((width - 1) * 4) / 3) * reach),
    );
    for (let i = 0; i < chunks; i++) {
      const along = (i + 0.5 + (jitter(seed + i) - 0.5) * 0.6) / chunks - 0.5;
      const side = along * 2 + (jitter(seed + 3 * i) - 0.5) * 0.8,
        size = [0.45, 0.4, 0.35][i % 3];
      spawn("shard-" + (((i + seed) % 4) + 1), {
        x: x + along * (width - 0.3),
        y: y + (jitter(seed + 7 * i) - 0.5) * 0.45,
        vx: side * (0.55 + 0.55 * jitter(i + seed)) * reach,
        vy: (1.2 + jitter(i + 5 + seed)) * reach,
        gravity: 9,
        delay,
        life: 0.54,
        size,
        end: size * 0.9,
        tint,
        angle: 41 * i + 13 * seed,
        spin: (i % 2 ? -1 : 1) * (320 + 70 * (i % 4)),
      });
    }
    const sparks = width >= 3 ? 4 : 3;
    for (let i = 0; i < sparks; i++) {
      const angle = ((i + 0.5) * 2 * Math.PI) / sparks + jitter(seed + i) * 0.8,
        speed = (1.8 + 0.8 * jitter(seed + 2 * i)) * reach;
      spawn("spark-" + (((i + seed) % 3) + 1), {
        x: x + (jitter(seed + 11 * i) - 0.5) * width * 0.6,
        y,
        delay,
        alpha: 0.85,
        life: 0.4,
        size: 0.2,
        end: 0.1,
        vx: Math.cos(angle) * speed,
        vy: (Math.sin(angle) + 0.6) * speed,
        gravity: 3.15,
      });
    }
  }
  function clear(pieces: Piece[], clears: number) {
    for (const row of new Set(pieces.map((p) => p.row))) sweep(row);
    const strength = Math.min(1 + 0.3 * (clears - 1), 2);
    const budget = Math.floor((192 - live.size) / pieces.length) - 6;
    for (const piece of pieces)
      shatter(piece, 1 + 0.5 * (strength - 1), budget);
    if (clears >= 2)
      burst(
        pieces.reduce((n, p) => n + p.col + p.width / 2, 0) / pieces.length,
        pieces.reduce((n, p) => n + p.row + 0.5, 0) / pieces.length,
        3.4 * strength,
      );
  }
  function dispose() {
    cancelAnimationFrame(frame);
    for (const mesh of [...live.keys(), ...pool]) mesh.material.dispose();
    for (const texture of textures) texture.dispose();
  }
  return { dispose, clear, release, burst };
}

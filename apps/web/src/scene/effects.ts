import {
  AdditiveBlending,
  NormalBlending,
  CanvasTexture,
  Color,
  InstancedMesh,
  InstancedBufferAttribute,
  Object3D,
  PlaneGeometry,
  Scene,
  ShaderMaterial,
  SRGBColorSpace,
} from "three";
import { ui } from "../ui/assets";
import { chunks, clamp, sweep } from "./motion";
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

type Active = Particle & {
  born: number;
  age: number;
  index: number;
  color: Color;
};
const capacity = 512;
export async function effects(scene: Scene, palette: Record<string, string>) {
  const names = [
    "shard-1",
    "shard-2",
    "shard-3",
    "shard-4",
    "burst",
    "ring-soft",
    "sweep",
    "glow",
    "mote",
    "spark-1",
    "spark-2",
    "spark-3",
    "star-flare",
  ];
  const sheet = document.createElement("canvas");
  sheet.width = sheet.height = 1024;
  const ctx = sheet.getContext("2d")!;
  await Promise.all(
    names.map(async (name, i) => {
      const img = new Image();
      img.src = ui("fx-" + name);
      await img.decode();
      ctx.drawImage(
        img,
        (i % 4) * 256 + 2,
        Math.floor(i / 4) * 256 + 2,
        252,
        252,
      );
    }),
  );
  const texture = new CanvasTexture(sheet);
  texture.colorSpace = SRGBColorSpace;
  const glow = palette["light-glow"];
  const live = Array<Active | undefined>(capacity);
  let cursor = 0,
    count = 0,
    serial = 0;
  const firstLight = names.indexOf("burst"),
    firstAmbient = names.indexOf("mote"),
    sweepIndex = names.indexOf("sweep");
  function batch(solid: boolean) {
    const geometry = new PlaneGeometry();
    const sprite = new InstancedBufferAttribute(
      new Float32Array(capacity * 2),
      2,
    );
    geometry.setAttribute("sprite", sprite);
    const mesh = new InstancedMesh(
      geometry,
      new ShaderMaterial({
        transparent: true,
        depthWrite: false,
        blending: solid ? NormalBlending : AdditiveBlending,
        uniforms: { atlas: { value: texture } },
        vertexShader: `attribute vec2 sprite;varying vec2 coord;varying vec4 tint;
void main(){
float id=sprite.x;
coord=(vec2(mod(id,4.),3.-floor(id/4.))+(uv*252.+2.)/256.)*.25;
tint=vec4(instanceColor,sprite.y);
gl_Position=projectionMatrix*modelViewMatrix*instanceMatrix*vec4(position,1.);
}`,
        fragmentShader: `uniform sampler2D atlas;varying vec2 coord;varying vec4 tint;
void main(){gl_FragColor=texture2D(atlas,coord)*tint;
#include <colorspace_fragment>
}`,
      }),
      capacity,
    );
    mesh.frustumCulled = false;
    mesh.renderOrder = solid ? 2 : 1;
    mesh.setColorAt(0, new Color());
    scene.add(mesh);
    return mesh;
  }
  const pools = [batch(true), batch(false)];
  const quad = new Object3D();
  function tick(dt: number) {
    for (const m of pools) m.count = 0;
    for (let i = 0; count && i < capacity; i++) {
      const p = live[i];
      if (!p) continue;
      const solid = p.index < firstLight;
      p.age += dt;
      if (p.age < 0) continue;
      const t = p.age / p.life;
      if (t >= 1) {
        live[i] = undefined;
        count--;
        continue;
      }
      const step = Math.min(p.age, dt);
      p.vx = (p.vx ?? 0) * Math.exp(-step * (solid ? 1.5 : 0));
      p.vy = (p.vy ?? 0) - (p.gravity ?? 0) * step;
      p.x += p.vx * step;
      p.y += p.vy * step;
      if (solid && p.y < 0.08) {
        p.y = 0.08;
        p.vy = -p.vy * 0.34;
      }
      if (p.index === sweepIndex) p.x = 8 * sweep(t);
      const size = mix(p.size, p.end, t),
        stretch = p.stretch ?? 1;
      quad.position.set(p.x, p.y, 2);
      quad.scale.set(size * mix(stretch, p.stretchTo ?? stretch, t), size, 1);
      quad.rotation.z =
        (((p.angle ?? 0) + (p.spin ?? 0) * p.age) * Math.PI) / 180;
      quad.updateMatrix();
      const alpha =
        (p.alpha ?? 1) * clamp((1 - t) / (solid ? 0.35 : 1 - (p.fade ?? 0.3)));
      const mesh = pools[solid ? 0 : 1],
        slot = mesh.count++;
      mesh.geometry.getAttribute("sprite").setXY(slot, p.index, alpha);
      mesh.setMatrixAt(slot, quad.matrix);
      mesh.setColorAt(slot, p.color);
    }
    for (const m of pools) {
      m.visible = m.count > 0;
      m.geometry.getAttribute("sprite").needsUpdate = true;
      m.instanceMatrix.needsUpdate = true;
      m.instanceColor!.needsUpdate = true;
    }
    return count > 0;
  }
  function spawn(name: string, p: Particle) {
    const index = names.indexOf(name);
    if (count === capacity) {
      let oldest = -1;
      for (const [i, q] of live.entries()) {
        if (!q || q.index < firstAmbient) continue;
        if (oldest < 0 || q.born < live[oldest]!.born) oldest = i;
      }
      if (oldest < 0 && index >= firstLight) return;
      if (oldest >= 0) cursor = oldest;
    } else {
      while (live[cursor]) cursor = (cursor + 1) % capacity;
      count++;
    }
    live[cursor] = {
      ...p,
      index,
      born: serial++,
      age: -(p.delay ?? 0),
      color: new Color(p.tint ?? "#ffffff"),
    };
    cursor = (cursor + 1) % capacity;
  }
  function burst(x: number, y: number, size: number, tint = glow) {
    spawn("burst", {
      x,
      y,
      size: size * 0.6,
      end: size * 1.1,
      tint,
      life: 0.5,
      alpha: 0.42,
    });
    spawn("ring-soft", {
      x,
      y,
      size: size * 0.4,
      end: size * 1.2,
      tint,
      life: 0.5,
      alpha: 0.55,
      fade: 0.2,
    });
  }

  function beam(row: number, delay: number) {
    spawn("sweep", {
      x: 0,
      y: row + 0.5,
      delay,
      life: 0.22,
      size: 1.1,
      end: 0.8,
      stretch: 2.6,
      alpha: 0.85,
    });
  }
  function dust(x: number, y: number) {
    for (const side of [-1, 1])
      spawn("mote", {
        x,
        y: y + 0.08,
        vx: side * 0.8,
        vy: 0.6,
        size: 0.15,
        end: 0.32,
        alpha: 0.5,
        life: 0.28,
        tint: glow,
      });
  }
  function pulse(tint = glow) {
    spawn("glow", {
      x: 4,
      y: 5,
      size: 12,
      end: 16,
      life: 0.32,
      alpha: 0.35,
      fade: 0,
      tint,
    });
  }
  function celebrate() {
    burst(4, 5, 11, "#ffcf55");
    pulse(palette["light-key"]);
    for (let i = 0; i < 40; i++)
      spawn(i % 5 ? "spark-" + ((i % 3) + 1) : "star-flare", {
        x: 4,
        y: 5,
        vx: Math.cos(i) * 6,
        vy: Math.sin(i) * 6 + 3,
        gravity: 10,
        spin: 260,
        size: 0.35,
        end: 0.14,
        life: 1.2,
        tint: i % 2 ? "#ffd452" : glow,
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
  function shatter(
    { row, col, width }: Piece,
    reach: number,
    budget: number,
    delay: number,
  ) {
    const x = col + width / 2,
      y = row + 0.5,
      seed = row * 8 + col,
      tint = palette["block-tint-" + width];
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
    const count = chunks(width, reach, budget);
    for (let i = 0; i < count; i++) {
      const along = (i + 0.5 + (jitter(seed + i) - 0.5) * 0.6) / count - 0.5;
      const side = along * 2 + (jitter(seed + 3 * i) - 0.5) * 0.8,
        size = [0.45, 0.4, 0.35][i % 3];
      spawn("shard-" + (((i + seed) % 4) + 1), {
        x: x + along * (width - 0.3),
        y: y + (jitter(seed + 7 * i) - 0.5) * 0.45,
        vx: side * (0.55 + 0.55 * jitter(i + seed)) * reach,
        vy: (1.2 + jitter(i + 5 + seed)) * reach,
        gravity: 11.5,
        delay,
        life: 0.85,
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

  function clear(pieces: Piece[], combo: number, rows: number[]) {
    for (const [i, row] of rows.entries()) beam(row, i * 0.035);
    const budget = Math.floor((capacity - count) / pieces.length);
    for (const piece of pieces) {
      const delay = Math.max(0, rows.indexOf(piece.row)) * 0.035;
      const x = (piece.col + piece.width / 2) / 8;
      shatter(
        piece,
        Math.min(1.5, 1 + 0.15 * (combo - 1)),
        budget,
        delay + (rows.length ? -0.022 * Math.log2(1 - x) : 0),
      );
    }
    if (combo >= 2) pulse();
  }
  function dispose() {
    for (const mesh of pools) {
      mesh.dispose();
      mesh.material.dispose();
      mesh.geometry.dispose();
    }
    texture.dispose();
  }
  return { dispose, tick, clear, release, burst, dust, celebrate, pulse };
}

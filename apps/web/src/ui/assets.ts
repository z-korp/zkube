const skin = "/assets/skins/lumen/";
export const art = (realm: number, name: string, extension = "webp") =>
  skin + "realm-" + realm + "/" + name + "." + extension;
export const starCount = (mask: number) =>
  [1, 2, 4].filter((bit) => mask & bit).length;
export const abilityIcon = (bonus: number) =>
  ["", "hammer", "totem", "wave"][bonus];
export const guardian = (realm: number, name: string) =>
  "/assets/theme-" + realm + "/boss/" + name + ".webp";
export const ui = (name: string) => skin + "ui/" + name + ".webp";
export const icon = (name: string) => ui("icon-" + name);
export const reduced = () => document.body.classList.contains("still");
export function volume(channel: string) {
  const saved = localStorage.getItem(channel);
  if (saved === "false") return 0;
  if (saved === "true" || saved === null) return channel === "music" ? 20 : 40;
  return Number(saved);
}

let context: AudioContext | undefined, master: GainNode, bed: GainNode;
let track = "",
  current = "";
let playing: { music: HTMLAudioElement; gain: GainNode } | undefined;
function stream(song: string, music: HTMLAudioElement) {
  music.ontimeupdate = null;
  if (!window.MediaSource || !MediaSource.isTypeSupported("audio/mpeg")) {
    music.src = song;
    return;
  }
  const source = new MediaSource();
  const url = URL.createObjectURL(source);
  music.src = url;
  source.onsourceopen = () => {
    URL.revokeObjectURL(url);
    if (!music.src) return;
    const buffer = source.addSourceBuffer("audio/mpeg");
    let offset = 0,
      loading = false;
    async function fill() {
      if (loading || buffer.updating || source.readyState !== "open") return;
      if (
        buffer.buffered.length &&
        buffer.buffered.end(0) - music.currentTime > 3
      )
        return;
      loading = true;
      try {
        const response = await fetch(song, {
          headers: { Range: `bytes=${offset}-${offset + 131071}` },
        });
        if (!response.ok) throw Error(song);
        const chunk = await response.arrayBuffer();
        if (source.readyState !== "open") return;
        offset += chunk.byteLength;
        const total = Number(
          response.headers.get("Content-Range")?.split("/")[1],
        );
        if (response.status === 200 || offset >= total) {
          music.ontimeupdate = null;
          buffer.onupdateend = () => {
            if (source.readyState === "open") source.endOfStream();
          };
        }
        buffer.appendBuffer(chunk);
      } catch {
        if (source.readyState === "open") {
          music.ontimeupdate = null;
          music.src = song;
          void music.play().catch(() => {});
        }
      } finally {
        loading = false;
      }
    }
    music.ontimeupdate = fill;
    void fill();
  };
}

function playMusic() {
  if (!context || !track) return;
  const now = context.currentTime;
  const level = volume("music") / 100;
  if (playing && current === track) {
    playing.gain.gain.setTargetAtTime(level, now, 0.04);
    if (!level) playing.music.pause();
    else if (playing.music.paused) void playing.music.play().catch(() => {});
    return;
  }
  if (playing) {
    const old = playing;
    old.gain.gain.cancelScheduledValues(now);
    old.gain.gain.setValueAtTime(old.gain.gain.value, now);
    old.gain.gain.linearRampToValueAtTime(0, now + 0.35);
    setTimeout(() => {
      old.music.pause();
      old.music.ontimeupdate = null;
      old.music.removeAttribute("src");
      old.music.load();
      old.gain.disconnect();
    }, 360);
    playing = undefined;
    current = "";
  }
  if (!level) return;
  const music = new Audio();
  music.loop = true;
  const gain = context.createGain();
  context.createMediaElementSource(music).connect(gain).connect(bed);
  gain.gain.setValueAtTime(0, now);
  gain.gain.linearRampToValueAtTime(level, now + 0.45);
  playing = { music, gain };
  current = track;
  stream(track, music);
  void music.play().catch(() => {});
}
export function soundtrack(realm: number, song = "main") {
  track = realm
    ? "/assets/theme-" + realm + "/sounds/musics/" + song + ".mp3"
    : "/assets/common/sounds/musics/menu.mp3";
  playMusic();
}

const cache = new Map<string, Promise<AudioBuffer>>();
function clip(name: string) {
  let buffer = cache.get(name);
  if (!buffer) {
    buffer = fetch("/assets/common/sounds/effects/" + name + ".mp3")
      .then((r) => r.arrayBuffer())
      .then((data) => context!.decodeAudioData(data));
    cache.set(name, buffer);
    void buffer.catch(() => cache.delete(name));
  }
  return buffer;
}
export function preload() {
  if (context && volume("sound"))
    for (const name of ["swipe", "explode", "star", "bonus-activate"])
      void clip(name);
}
function pan(x: number) {
  const node = context!.createStereoPanner();
  node.pan.value = Math.max(-0.65, Math.min(0.65, ((x - 4) * 0.65) / 4));
  master.gain.value = volume("sound") / 100;
  node.connect(master);
  return node;
}
export function effect(name: string, pitch = 0, x = 4) {
  if (!context || !volume("sound")) return;
  const ctx = context;
  void clip(name)
    .then((buffer) => {
      if (!volume("sound")) return;
      if (["levelup", "victory", "over", "boss-intro"].includes(name)) {
        const now = ctx.currentTime;
        bed.gain.cancelScheduledValues(now);
        bed.gain.setTargetAtTime(0.65, now, 0.04);
        bed.gain.setTargetAtTime(1, now + buffer.duration, 0.14);
      }
      const source = ctx.createBufferSource();
      source.buffer = buffer;
      source.playbackRate.value =
        2 ** (pitch / 12) *
        (name === "swipe" ? 0.96 + 0.08 * Math.random() : 1);
      source.connect(pan(x));
      source.start();
    })
    .catch(() => {});
}
let lastRoll = 0;
export function tone(
  kind: "tick" | "land" | "chime" | "roll",
  amount = 0,
  x = 4,
  delay = 0,
) {
  if (!context || !volume("sound")) return;
  const now = context.currentTime + delay;
  if (kind === "roll") {
    if (now - lastRoll < 0.07) return;
    lastRoll = now;
  }
  const stone = kind === "land",
    chime = kind === "chime";
  const osc = context.createOscillator(),
    gain = context.createGain();
  const length = stone ? 0.13 : chime ? 0.35 : 0.045;
  osc.type = stone ? "triangle" : "sine";
  osc.frequency.value = stone ? 135 : (chime ? 660 : 900) * 2 ** (amount / 12);
  if (stone) osc.frequency.exponentialRampToValueAtTime(42, now + length);
  gain.gain.setValueAtTime(0.0001, now);
  gain.gain.linearRampToValueAtTime(
    stone ? Math.min(0.5, 0.12 + amount * 0.06) : 0.12,
    now + 0.004,
  );
  gain.gain.exponentialRampToValueAtTime(0.0001, now + length);
  osc.connect(gain).connect(pan(x));
  osc.start(now);
  osc.stop(now + length);
}
function unlock() {
  if (!window.AudioContext) return;
  if (!context) {
    context = new AudioContext();
    master = context.createGain();
    bed = context.createGain();
    bed.connect(context.destination);
    master.connect(context.destination);
    playMusic();
  }
  if (context.state === "suspended") void context.resume().catch(() => {});
}
for (const event of ["pointerdown", "click", "keydown"])
  document.addEventListener(event, unlock, { capture: true });

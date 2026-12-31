const skin = "/assets/skins/lumen/";
export const art = (realm: number, name: string, extension = "webp") =>
  skin + "realm-" + realm + "/" + name + "." + extension;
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
const music = new Audio();
music.loop = true;
music.preload = "none";
let track = "",
  started = false;
let current = "";
function stream(song: string) {
  current = song;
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
  music.volume = volume("music") / 100;
  if (!started || !music.volume) return music.pause();
  if (current !== track) stream(track);
  void music.play().catch(() => {});
}
export function soundtrack(realm: number, song = "main") {
  track = realm
    ? "/assets/theme-" + realm + "/sounds/musics/" + song + ".mp3"
    : "/assets/common/sounds/musics/menu.mp3";
  playMusic();
}
export function effect(name: string) {
  const level = volume("sound");
  if (!level) return;
  const clip = new Audio("/assets/common/sounds/effects/" + name + ".mp3");
  clip.volume = level / 100;
  void clip.play().catch(() => {});
}
document.addEventListener(
  "click",
  () => {
    started = true;
    playMusic();
  },
  { once: true },
);

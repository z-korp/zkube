import sharp from "sharp";
import {
  readFileSync,
  writeFileSync,
  mkdirSync,
  copyFileSync,
  readdirSync,
  renameSync,
  rmSync,
} from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
const root = fileURLToPath(new URL("../../../", import.meta.url));
const out = fileURLToPath(new URL("../public/", import.meta.url));
const assets = join(root, "assets");
rmSync(join(out, "assets"), { recursive: true, force: true });
rmSync(join(out, "fonts"), { recursive: true, force: true });
const generated = join(root, "apps/unity/Assets/ZKube/Generated");
const read = (file) => readFileSync(file, "utf8");
const protocol = read(join(generated, "Protocol.g.cs"));
const values = (line) => line.match(/\d+/g).map(Number);
const levels = Array.from(
  protocol.matchAll(/new LevelDefinition\(.*\)/g),
  (m) => values(m[0]),
);
const guardians = Array.from(
  protocol.matchAll(/new RealmDefinition\(\d+, new ushort\[\] {([^}]+)/g),
  (m) => values(m[1]),
);
if (
  levels.length !== 100 ||
  guardians.length !== 10 ||
  levels.some((l) => l.length !== 7)
)
  throw Error("Unexpected campaign layout");
const constant = (name) =>
  Number(protocol.match(new RegExp(name + " = (\\d+)"))[1]);
for (const [family, weights] of Object.entries({
  LilitaOne: ["Regular"],
  Nunito: [700, 800, 900],
})) {
  const target = join(out, "fonts", family);
  mkdirSync(target, { recursive: true });
  for (const file of [
    "OFL.txt",
    ...weights.map((weight) => family + "-" + weight + ".ttf"),
  ])
    copyFileSync(join(assets, "fonts", family, file), join(target, file));
}
const languages = [];
for (const path of readdirSync(assets, { recursive: true }).sort()) {
  if (
    !/^(brand\/realms\/|common\/|skins\/lumen\/|theme-\d+\/|words\/|theme-catalog.generated.json$|catalog.json$)/.test(
      path,
    )
  )
    continue;
  if (!/\.(png|jpe?g|mp3|json)$/i.test(path)) continue;
  const src = join(assets, path),
    dest = join(out, "assets", path.replace(/\.(png|jpe?g)$/i, ".webp"));
  mkdirSync(dirname(dest), { recursive: true });
  if (path.startsWith("words/") && path !== "words/locked.json")
    languages.push(path.slice(6, -5));
  if (dest.endsWith(".webp")) {
    const size = path.includes("/boss/") ? 448 : 1920;
    await sharp(src)
      .resize(size, size, { fit: "inside", withoutEnlargement: true })
      .webp({ quality: 86 })
      .toFile(dest + ".tmp.webp");
    renameSync(dest + ".tmp.webp", dest);
  } else copyFileSync(src, dest);
}
const { themes, skins, guardianRules, constraintCaptions, wordCount } =
  JSON.parse(read(join(assets, "theme-catalog.generated.json")));
const words = read(join(generated, "Words.g.cs"));
const webWords = JSON.parse(read(join(assets, "web-words.json")));
for (const code of languages) {
  const [account, unavailable, next, moves, pause, scope, limit] =
    webWords[code];
  if (!pause || !scope || !limit) throw Error("Missing web words for " + code);
  const id = code.replace("-", "");
  const table = Array.from(
    words.matchAll(
      /private static readonly string\[\] (\w+) =\s*\{([\s\S]*?)\n        };/g,
    ),
  ).find((m) => m[1].toLowerCase() === id.toLowerCase());
  const entries = JSON.parse("[" + table[2].trim().slice(0, -1) + "]");
  if (entries.length !== wordCount) throw Error("Invalid words for " + code);
  const captions = Object.fromEntries(
    [
      ...constraintCaptions.map((c) => c.words),
      ...guardianRules.map((r) => r.words.description),
    ].map((id) => [id, entries[id]]),
  );
  writeFileSync(
    join(out, "assets/words", code + ".json"),
    JSON.stringify({
      ...JSON.parse(read(join(assets, "words", code + ".json"))),
      ...captions,
      "profile.account": account,
      "profile.scope": scope,
      "profile.limit": limit,
      "profile.unavailable": unavailable,
      "result.next": next,
      "result.moves": moves,
      "action.pause": pause,
    }),
  );
}
const colors = themes.map((t) =>
  t.map.activeRgba.slice(0, 3).map((n) => Math.round(n * 255)),
);
writeFileSync(
  join(out, "assets/game.json"),
  JSON.stringify({
    bursts: readdirSync(join(assets, "skins/lumen/ui"))
      .filter((f) => f.startsWith("goal-burst-") && f.endsWith(".png"))
      .map((f) => f.slice(0, -4)),
    languages,
    levels,
    guardians,
    colors,
    lights: skins.find((s) => s.id === "lumen").realms.map((r) => r.light),
    rails: themes.map((t, i) => {
      const contact = JSON.parse(
        read(join(assets, "theme-" + (i + 1), "boss/contact.json")),
      );
      const rail = contact.rail_y_px / contact.canvas_px[1];
      if (rail !== t.guardian.railY)
        throw Error("Guardian rail mismatch for realm " + (i + 1));
      return rail;
    }),
    rules: guardians.map(([bonus, trigger, threshold]) => {
      const rule = guardianRules.find(
        (r) =>
          r.bonus === bonus &&
          r.trigger === trigger &&
          r.threshold === threshold,
      );
      return {
        pictogram: rule.pictogram,
        words: rule.words.description,
        chip: rule.chip,
      };
    }),
    paths: themes.map((t) => t.campaignPath),
    captions: constraintCaptions.map(
      ({ kind, value, count, words, pictograms, chip }) => ({
        kind,
        value,
        count,
        words,
        pictograms,
        chip,
      }),
    ),
    maxMoves: constant("DailyMaxMoves"),
    pressure: constant("PressureStep"),
    frames: constant("MaxFrameTier"),
    emblems: constant("MaxEmblemId"),
  }),
);

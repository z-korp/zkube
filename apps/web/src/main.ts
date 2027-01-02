import "./ui/style.css";
import { engine, type Board, type Catalog } from "./core/engine";
import {
  art,
  abilityIcon,
  starCount,
  volume,
  guardian,
  icon,
  soundtrack,
  ui,
  effect,
  reduced,
} from "./ui/assets";
import { packStars, unpackStars } from "@zkube/bridge";
import { zkube } from "@zkube/bridge/deployments.json";
import type { connect } from "./core/chain";
import { triad, out } from "./scene/motion";
import { gameplay, goalValue, type NoticeAnchor } from "./ui/play";

type Account = Awaited<ReturnType<typeof connect>>;
type Words = Record<string, string | Record<string, string>>;
async function json<T>(path: string): Promise<T> {
  const response = await fetch("/assets/" + path + ".json");
  if (!response.ok) throw Error(path);
  return response.json();
}
const main = document.querySelector("main")!,
  nav = document.querySelector("nav")!,
  toast = document.querySelector("output")!;
const get = (id: string) => document.getElementById(id)!;
let messageTimer = 0;
function notice(text: string, anchor?: NoticeAnchor) {
  toast.classList.toggle("above", !!anchor && "above" in anchor);
  toast.style.top = !anchor
    ? ""
    : "above" in anchor
      ? anchor.above.getBoundingClientRect().top + "px"
      : anchor.below.getBoundingClientRect().bottom + 6 + "px";
  toast.hidden = !text;
  toast.textContent = text;
  clearTimeout(messageTimer);
  if (!text) return;
  messageTimer = window.setTimeout(() => (toast.hidden = true), 4000);
}

async function start() {
  let lang = localStorage.getItem("lang") ?? "en";
  document.documentElement.lang = lang;
  const [{ instance }, catalog, en, translation] = await Promise.all([
    WebAssembly.instantiateStreaming(fetch("/zkube_core_ffi.wasm")),
    json<Catalog>("game"),
    json<Words>("words/en"),
    lang === "en" ? {} : json<Words>("words/" + lang),
  ]);
  let words: Words = { ...en, ...translation };
  const core = engine(instance, catalog);
  document.body.dataset.abi = String(core.version);
  let plural = new Intl.PluralRules(lang);
  function t(key: string, value: number | string = "") {
    const entry = words[key];
    const text =
      typeof entry === "string"
        ? entry
        : (entry[plural.select(Number(value))] ?? entry.other);
    return text.replace(/\{#?(n|level|time|moves)\}/g, String(value));
  }
  window.onunhandledrejection = () => notice(t("arena.next.failed"));
  const today = () => core.dayAt(Math.floor(Date.now() / 1000));
  let day = today(),
    account: Account | undefined,
    verified = false;
  let progress = core.merge(
    unpackStars(BigInt(localStorage.getItem("stars") ?? 0)),
  );
  function save(next: typeof progress) {
    progress = next;
    localStorage.setItem("stars", String(packStars(next.stars)));
  }
  const resume = () => Math.max(0, progress.unlocked.findLastIndex(Boolean));
  const realmOf = (i: number) => Math.floor(i / 10) + 1;
  const name = (realm: number) => t("realm." + realm + ".name");
  const boss = (realm: number) => t("guardian." + realm + ".name");
  const tabs = { home, campaign, profile, settings };
  let view = "",
    clock = 0,
    cleanup = () => {};
  const chainName = new TextDecoder().decode(
    Uint8Array.from(zkube.chainId.slice(2).match(/../g)!, (hex) =>
      parseInt(hex, 16),
    ),
  );
  function status() {
    return (
      '<small data-verified="' +
      verified +
      '">' +
      chainName +
      " · " +
      zkube.target +
      " " +
      (verified ? "✓" : "…") +
      "</small>"
    );
  }
  async function verify() {
    verified = false;
    const pill = main.querySelector("[data-verified]");
    if (pill) pill.outerHTML = status();
    try {
      await (await import("./core/chain")).verify(day);
      verified = true;
      for (const el of document.querySelectorAll("[data-verified]"))
        el.outerHTML = status();
    } catch {
      verified = false;
      for (const el of document.querySelectorAll("[data-verified]"))
        el.textContent = chainName + " · " + t("arena.failure.no_network");
    }
  }
  function preferences() {
    document.body.classList.toggle(
      "still",
      localStorage.getItem("still") === "true",
    );
    document.body.classList.toggle(
      "large",
      localStorage.getItem("large") === "true",
    );
  }
  preferences();
  document.addEventListener("pointermove", (e) => {
    if (e.pointerType !== "mouse" || reduced()) return;
    const sky = get("sky");
    sky.style.setProperty("--px", 6 - (12 * e.clientX) / innerWidth + "px");
    sky.style.setProperty("--py", 6 - (12 * e.clientY) / innerHeight + "px");
  });
  function show(tab: string, realm: number, content: string, song = "level") {
    cleanup();
    notice("");
    cleanup = () => {};
    clearInterval(clock);
    const entering = view !== tab;
    view = tab;
    const sky = get("sky") as HTMLImageElement;
    const path = art(realm, tab === "campaign" ? "map" : "background");
    if (sky.getAttribute("src") !== path) {
      document.querySelector(".previousSky")?.remove();
      sky.onload = null;
      if (sky.naturalWidth && !reduced()) {
        const old = sky.cloneNode() as HTMLImageElement;
        old.removeAttribute("id");
        old.className = "previousSky";
        sky.after(old);
        sky.onload = () => {
          const fade = old.animate([{ opacity: 1 }, { opacity: 0 }], {
            duration: 420,
            fill: "forwards",
          });
          fade.onfinish = () => old.remove();
        };
      }
      sky.src = path;
    }
    const { source, shafts, moteDp, moteDrift } = catalog.lights[realm - 1];
    const skyFx = get("motes");
    skyFx.style.cssText = `--source-x:${source[0] * 100}%;--source-y:${source[1] * 100}%;--drift:${moteDrift};--mote:url('${art(realm, "mote")}')`;
    document.body.style.setProperty(
      "--light",
      catalog.colors[realm - 1].join(" "),
    );
    skyFx.innerHTML =
      Array.from(
        { length: tab === "profile" || tab === "settings" ? 0 : shafts },
        (_, i) =>
          `<span style="rotate:${shafts === 1 ? 0 : i ? 8 : -8}deg;animation-duration:${9 + 2 * i}s"></span>`,
      ).join("") +
      Array.from(
        { length: 18 },
        (_, i) =>
          `<i style="left:${(i * 37) % 100}%;width:${moteDp * (0.75 + (i % 5) / 8)}px;animation-delay:-${i * 7}s;animation-duration:${innerHeight / (8 + (i % 11))}s"></i>`,
      ).join("");
    main.className = tab + (entering ? " enter" : "");
    main.innerHTML = content;
    nav.hidden = tab === "play" || tab === "results";
    nav.replaceChildren();
    if (!nav.hidden)
      for (const [id, open] of Object.entries(tabs)) {
        const button = document.createElement("button");
        button.dataset.tab = id;
        button.setAttribute("aria-current", String(id === tab));
        button.innerHTML =
          '<img alt="" src="' +
          icon(id + (id === tab ? "-selected" : "")) +
          '">' +
          t("tab." + id);
        button.onclick = () => open();
        nav.append(button);
      }
    soundtrack(
      nav.hidden || tab === "campaign" ? realm : 0,
      tab === "campaign" ? "main" : song,
    );
  }
  const img = (src: string) => `<img alt="" src="${src}">`;
  const portrait = (r: number) => guardian(r, "portrait");
  const realmLabel = (r: number) =>
    t("realm.of")
      .replace("{#realm}", String(r))
      .replace("{#total}", String(catalog.guardians.length));
  const levelLabel = (i: number) => t("level.play", (i % 10) + 1);
  function starStrip(count: number, seats = false) {
    return Array.from({ length: 3 }, (_, i) => {
      const star = img(ui(i < count ? "star-lit" : "star-off"));
      return seats ? `<span style="--i:${i}">${star}</span>` : star;
    }).join("");
  }
  function stars(r: number) {
    const levels = progress.stars.slice((r - 1) * 10, r * 10);
    return `<strong>${img(ui("star-lit"))} ${levels.reduce((a, b) => a + b, 0)}<span>/${levels.length * 3}</span></strong>`;
  }
  function intro(
    r: number,
    kind: "daily" | "campaign" | "help",
    done = () => {},
  ) {
    const key = "seen-" + kind + (kind === "campaign" ? r : "");
    if (kind !== "help" && localStorage.getItem(key)) return done();
    const rule = catalog.rules[r - 1],
      ability = catalog.guardians[r - 1][0];
    const pages =
      kind === "daily"
        ? [
            ["daily", t("lesson.realms_daily")],
            ["daily", t("lesson.daily_run", catalog.maxMoves)],
          ]
        : kind === "campaign"
          ? [
              ["", t("guardian." + r + ".greeting")],
              ["", t(String(rule.words))],
            ]
          : [
              ["slide", t("lesson.slide")],
              ["clear", t("lesson.clears")],
              ["next-row", t("lesson.rises")],
              ["reroll", t("lesson.reroll_does")],
              ["top", t("lesson.run_ends")],
            ];
    const dialog = document.createElement("dialog");
    dialog.className = "intro";
    main.append(dialog);
    let step = 0,
      animation = 0;
    function complete() {
      cancelAnimationFrame(animation);
      dialog.querySelector(".line")!.textContent = pages[step][1];
      dialog.querySelector<HTMLImageElement>(".guide img")!.src = guardian(
        r,
        "idle",
      );
      dialog.dataset.ready = "true";
    }
    function speak(line: string) {
      if (reduced()) return complete();
      const label = dialog.querySelector<HTMLElement>(".line")!,
        face = dialog.querySelector<HTMLImageElement>(".guide img")!;
      const flaps = ["talk-open", "talk-mid", "idle", "talk-mid"];
      const letters = Array.from(line);
      const start = performance.now();
      let next = start,
        count = 0;
      function reveal(now: number) {
        if (!dialog.open) return;
        while (count < letters.length && now >= next) {
          const letter = letters[count++];
          next +=
            28 +
            (/[.!?。！？]/.test(letter) ? 280 : /[,，]/.test(letter) ? 120 : 0);
        }
        if (count === letters.length) return complete();
        label.textContent = letters.slice(0, count).join("");
        face.src = guardian(
          r,
          flaps[Math.floor(Math.max(0, now - start) / 90) % flaps.length],
        );
        animation = requestAnimationFrame(reveal);
      }
      animation = requestAnimationFrame(reveal);
    }
    function render() {
      cancelAnimationFrame(animation);
      dialog.dataset.ready = "false";
      const [lesson, line] = pages[step];
      const earn = kind === "campaign" && step === 1;
      dialog.innerHTML = `${lesson ? img(ui("lesson-" + lesson)) : ""}
      <button id="skip">${t("action.skip")}</button>
      <button id="continue"><span class="guide" style="--rail:${catalog.rails[r - 1] * 100}%">${img(guardian(r, "idle"))}${img(guardian(r, "paws"))}</span>
      <span class="plate">${earn ? t("bonus." + ability + ".earn") : boss(r) + " <small>" + t("guardian." + r + ".title") + "</small>"}</span>
      ${earn ? '<span class="earn">' + img(ui(rule.pictogram)) + " → " + img(icon(abilityIcon(ability))) + "</span>" : ""}
      <span class="line"></span>${earn ? "<p>" + t("bonus." + ability + ".effect") + "</p>" : ""}<small>${t("talk.tap")}</small></button>`;
      speak(line);
      get("skip").onclick = dismiss;
      get("continue").onclick = () =>
        dialog.dataset.ready === "false"
          ? complete()
          : ++step === pages.length
            ? dismiss()
            : render();
    }
    function dismiss() {
      dialog.close();
      cancelAnimationFrame(animation);
      dialog.remove();
      if (kind !== "help") localStorage.setItem(key, "1");
      done();
    }
    dialog.oncancel = (event) => {
      event.preventDefault();
      dismiss();
    };
    render();
    dialog.showModal();
  }
  let loginAttempt = 0;
  window.addEventListener("pagehide", () => {
    loginAttempt++;
    account?.disconnect();
    account = undefined;
  });
  window.addEventListener("pageshow", (event) => {
    if (event.persisted) home();
  });
  const dailyLabel = () =>
    t(account?.profile.active ? "action.resume" : "daily.play");
  function home() {
    day = today();
    const daily = core.daily(day),
      index = resume(),
      realm = realmOf(index);
    const goal = objectives(daily.realm, undefined, !!account)[0];
    show(
      "home",
      3,
      `<img class="logo" src="${art(3, "wordmark-realms")}" alt="zKube Realms">
    <article><h2>${t("daily.today")}</h2><section>${img(portrait(daily.realm))}<div><b>${boss(daily.realm)}</b><p>${goal.image}${goal.text}</p><div class="timer">${img(icon("clock"))}<time></time></div></div></section>
    <button id="daily" class="cta">${img(icon("play-selected"))}<span id="dailyLabel">${dailyLabel()}</span></button></article>
    <article><h2>${t("home.campaign")}</h2><section>${img(portrait(realm))}<div><b>${name(realm)}</b><p>${realmLabel(realm)}</p></div>${stars(realm)}</section>
    <button id="resume">${img(icon("play"))}${levelLabel(index)}</button></article>`,
    );
    const dailyButton = get("daily") as HTMLButtonElement;
    dailyButton.onclick = () =>
      intro(daily.realm, "daily", async () => {
        dailyButton.disabled = true;
        try {
          await play();
        } finally {
          dailyButton.disabled = false;
        }
      });
    get("resume").onclick = () =>
      intro(realm, "campaign", () => void play(index));

    const reset = core.daily(day + 1).opens;
    function tick() {
      const seconds = reset - Math.floor(Date.now() / 1000);
      if (seconds <= 0) return home();
      document.querySelector("time")!.textContent = t(
        "daily.time_left",
        [
          Math.floor(seconds / 3600),
          Math.floor(seconds / 60) % 60,
          seconds % 60,
        ]
          .map((n) => String(n).padStart(2, "0"))
          .join(":"),
      );
    }
    tick();
    clock = window.setInterval(tick, 1000);
  }
  function campaign(r = realmOf(resume())) {
    const first = (r - 1) * 10;
    const path = catalog.paths[r - 1];
    const lines = path.slice(1).map(({ x, y }, i) => {
      const a = path[i],
        mid = (a.y + y) / 2;
      return `<path d="M${a.x} ${a.y} C${a.x} ${mid} ${x} ${mid} ${x} ${y}" vector-effect="non-scaling-stroke" class="${progress.stars[first + i] ? "lit" : ""}"/>`;
    });
    const levels = progress.stars.slice(first, first + 10);
    const nodes = levels.map((count, i) => {
      const index = first + i,
        open = progress.unlocked[index],
        final = i === levels.length - 1;
      const node = final
        ? "guardian"
        : count
          ? "done-" + count
          : !open
            ? "locked"
            : index === resume()
              ? "current"
              : "open";
      const { x, y } = path[i];
      const pips = starStrip(count);
      return `<button aria-label="${open ? levelLabel(index) : t("level.title", (index % 10) + 1) + " · " + t("arena.profile.locked")}" class="${node}" style="left:${x * 100}%;top:${y * 100}%;background-image:url('${art(r, "map-node-" + node)}')" ${open ? "" : "disabled"} data-index="${index}">${final ? img(portrait(r)) : open ? i + 1 : ""}${!open ? img(icon("lock")) : ""}${open || final ? `<small>${pips}</small>` : ""}</button>`;
    });
    const next = Math.min(first + 9, resume());
    show(
      "campaign",
      r,
      `<header><div><h1>${name(r)}</h1>${realmLabel(r)}</div>${stars(r)}</header>
    <div id="map"><section><svg viewBox="0 0 1 1" preserveAspectRatio="none">${lines.join("")}</svg>${nodes.join("")}</section></div>
    <footer><button aria-label="${t("campaign.previous")}" id="prev" ${r === 1 ? "disabled" : ""}>‹</button><button id="start" class="cta" ${next < first ? "disabled" : ""}>${next < first ? img(icon("lock")) + name(r) : img(icon("play-selected")) + levelLabel(next)}</button><button aria-label="${t("campaign.next")}" id="next" ${r === catalog.guardians.length ? "disabled" : ""}>›</button></footer>`,
    );
    if (progress.unlocked[first]) intro(r, "campaign");
    get("start").onclick = () => play(next);
    get("prev").onclick = () => campaign(r - 1);
    get("next").onclick = () => campaign(r + 1);
    document
      .querySelectorAll<HTMLButtonElement>("[data-index]")
      .forEach((b) => (b.onclick = () => play(Number(b.dataset.index))));
  }
  function settings() {
    const chevron =
      '<svg aria-hidden="true" width="10" height="16" viewBox="0 0 10 16"><path d="M2 2l6 6-6 6" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round"/></svg>';
    const languages = catalog.languages.map(
      (code) =>
        `<option value="${code}" ${code === lang ? "selected" : ""}>${new Intl.DisplayNames(code, { type: "language" }).of(code)}</option>`,
    );
    const sliders = ["music", "sound"].map(
      (k) =>
        `<label>${img(icon(k))}${t("settings." + (k === "music" ? k : "effects"))}<input type="range" min="0" max="100" id="${k}" value="${volume(k)}" style="--level:${volume(k)}%"><strong>${volume(k)}%</strong></label>`,
    );
    show(
      "settings",
      1,
      `<h1>${t("tab.settings")}</h1>
    <article><h2>${t("settings.sound.heading")}</h2>${sliders.join("")}</article>
    <article><label>${t("settings.reduced_motion")}<input type="checkbox" id="still" ${document.body.classList.contains("still") ? "checked" : ""}></label>
    <label>${t("settings.text_size")}<select id="large">${["standard", "larger"].map((size, i) => `<option value="${Boolean(i)}" ${i && document.body.classList.contains("large") ? "selected" : ""}>${t("settings.text_" + size)}</option>`).join("")}</select>${chevron}</label>
    <label>${t("settings.language")}<select id="lang">${languages.join("")}</select>${chevron}</label>
    <button id="help">${img(ui("hand-pointer"))}${t("settings.how_to_play")}<span>${chevron}</span></button></article>`,
    );
    get("help").onclick = () => intro(1, "help");
    for (const input of main.querySelectorAll<HTMLInputElement>(
      "input[type=range]",
    )) {
      input.oninput = () => {
        localStorage.setItem(input.id, input.value);
        input.style.setProperty("--level", input.value + "%");
        input.nextElementSibling!.textContent = input.value + "%";
        if (input.id === "music") soundtrack(0);
      };
      if (input.id === "sound") input.onchange = () => effect("swipe");
    }
    for (const input of main.querySelectorAll<
      HTMLInputElement | HTMLSelectElement
    >("select,input[type=checkbox]"))
      input.onchange = async () => {
        if (input.id === "lang") {
          const chosen = input.value;
          const next =
            chosen === "en" ? {} : await json<Words>("words/" + chosen);
          if (!input.isConnected || input.value !== chosen) return;
          lang = chosen;
          document.documentElement.lang = lang;
          plural = new Intl.PluralRules(lang);
          words = { ...en, ...next };
          localStorage.setItem("lang", lang);
          settings();
          get("lang").focus();
          return;
        }
        localStorage.setItem(
          input.id,
          input instanceof HTMLInputElement
            ? String(input.checked)
            : input.value,
        );

        preferences();
      };
  }
  const scores = () =>
    JSON.parse(
      localStorage.getItem("dailyScores") ?? '{"best":0,"streak":0,"last":-1}',
    ) as { best: number; streak: number; last: number };
  function recordDaily(date: number, score: number) {
    if (score <= 0) return;
    const previous = scores();
    const streak =
      previous.last === date
        ? previous.streak
        : previous.last === date - 1
          ? previous.streak + 1
          : 1;
    localStorage.setItem(
      "dailyScores",
      JSON.stringify({
        best: Math.max(score, previous.best),
        last: date,
        streak,
      }),
    );
  }
  function profile() {
    const { best, streak, last } = scores();
    const displayed = core.merge(progress.stars, account?.profile.stars);
    const tiles = [
      [
        ui("star-lit"),
        displayed.total + "/" + displayed.stars.length * 3,
        "campaign_stars",
      ],
      [icon("crown"), Math.max(best, account?.profile.best ?? 0), "best_daily"],
      [icon("clock"), t("days", last >= today() - 1 ? streak : 0), "streak"],
    ];
    const emblem = (id: number) =>
      id <= catalog.guardians.length ? portrait(id) : ui("emblem-" + id);
    const grid = Array.from({ length: catalog.emblems }, (_, i) => {
      const id = i + 1,
        locked = !progress.emblems[id];
      const title =
        id <= catalog.guardians.length
          ? boss(id)
          : t(id === catalog.emblems ? "emblem.world" : "emblem.realm");
      return `<button data-emblem="${id}" aria-pressed="${account?.profile.emblem === id}" ${locked || !account ? "disabled" : ""}><span>${img(emblem(id))}${locked ? img(icon("lock")) : ""}</span>${title}</button>`;
    });
    const frames = Array.from(
      { length: catalog.frames + 1 },
      (_, i) =>
        `<option ${account?.profile.frame === i ? "selected" : ""}>${i}</option>`,
    );
    show(
      "profile",
      1,
      `<h1>${t("tab.profile")}</h1>
    <article class="identity">${img(emblem(account?.profile.emblem || 1))}<b>${account ? account.address.slice(0, 12) + "…" : t("profile.player")}</b>
    ${account ? `<button id="sync">${t("tab.campaign")} ↑</button><select id="frame" aria-label="Frame">${frames.join("")}</select><button id="wear">✓ ${t("action.continue")}</button>` : `<small id="scope">${t("profile.scope")}</small><button id="login" aria-describedby="scope" disabled>${t("profile.account")}</button>`}${status()}</article>
    <section class="stats">${tiles.map(([image, value, key]) => `<article>${img(String(image))}<strong>${value}</strong>${t("profile." + key)}</article>`).join("")}</section>
    <article><h2>${t("profile.emblems")}</h2><p>${t("profile.emblem_how")}</p><div class="emblems">${grid.join("")}</div></article>`,
    );
    void verify();
    if (!account) {
      const button = get("login") as HTMLButtonElement;
      const scope = get("scope");
      let refresh = 0;
      cleanup = () => clearTimeout(refresh);
      function retry(error: unknown) {
        if (!button.isConnected) return;
        const reason = error instanceof Error ? error.message : "";
        scope.textContent = t(
          reason === "device_limit" ? "profile.limit" : "profile.unavailable",
        );
        if (reason === "unsupported") {
          button.remove();
          return;
        }
        button.textContent = t("action.retry");
        button.disabled = false;
        button.onclick = prepare;
      }
      async function prepare() {
        if (!button.isConnected) return;
        button.disabled = true;
        try {
          const { prepareLogin, connect } = await import("./core/chain");
          if (!button.isConnected) return;
          const ready = await prepareLogin();
          if (!button.isConnected) return;
          refresh = window.setTimeout(
            prepare,
            ready.expiresAt - Date.now() - 10000,
          );
          scope.textContent = t("profile.scope");
          button.textContent = t("profile.account");
          button.disabled = false;
          button.onclick = async () => {
            clearTimeout(refresh);
            button.disabled = true;
            const attempt = ++loginAttempt;
            try {
              const connected = await connect(ready, today, () => {
                if (view === "profile") profile();
                if (view === "home")
                  get("dailyLabel").textContent = dailyLabel();
              });
              if (attempt !== loginAttempt) return connected.disconnect();
              account = connected;
              save(core.merge(progress.stars, account.profile.stars));
              if (view === "profile") profile();
            } catch (error) {
              if (
                error instanceof Error &&
                (["NotAllowedError", "AbortError"].includes(error.name) ||
                  ["expired", "consumed"].includes(error.message))
              )
                void prepare();
              else retry(error);
            }
          };
        } catch (error) {
          retry(error);
        }
      }
      void prepare();
      return;
    }
    get("sync").onclick = async () => {
      await account!.sync(progress.stars);
      notice(t("arena.result.saved"));
    };
    let emblemId = account.profile.emblem;
    for (const b of main.querySelectorAll<HTMLButtonElement>("[data-emblem]"))
      b.onclick = () => {
        emblemId =
          emblemId === Number(b.dataset.emblem) ? 0 : Number(b.dataset.emblem);
        for (const node of main.querySelectorAll<HTMLButtonElement>(
          "[data-emblem]",
        ))
          node.setAttribute(
            "aria-pressed",
            String(Number(node.dataset.emblem) === emblemId),
          );
      };
    get("wear").onclick = async () => {
      const emblem = emblemId,
        frame = Number((get("frame") as HTMLSelectElement).value);
      await account!.wear(emblem, frame);
      notice(t("arena.result.saved"));
    };
  }
  function objectives(realm: number, index?: number, signed = false) {
    const daily = core.daily(day);
    const goals =
      index === undefined
        ? signed
          ? [[1, 2, 0]]
          : [[daily.kind, daily.value, 0]]
        : [catalog.levels[index].slice(1, 4), catalog.levels[index].slice(4)];
    return goals.map(([kind, value, count]) => {
      const caption = catalog.captions.find(
        (c) =>
          c.kind === kind &&
          c.value === value &&
          (!c.count || c.count === count),
      )!;
      const sprite =
        caption.pictograms[catalog.guardians[realm - 1][0] - 1] ?? "goal-score";
      const burst = sprite.startsWith("goal-burst-")
        ? sprite
        : sprite.replace("goal-", "goal-burst-");
      return {
        image: pictogram(sprite, caption.chip),
        burst: catalog.bursts.includes(burst) ? burst : "goal-burst-spark",
        text: t(String(caption.words)),
        count,
      };
    });
  }
  function pictogram(sprite: string, chip: string) {
    return `<span class="pic">${img(ui(sprite))}<small>${chip}</small></span>`;
  }
  async function play(index?: number) {
    const source = main.firstChild;
    const remote =
      index === undefined && account ? await account.daily(day) : undefined;
    const realm =
      index === undefined
        ? core.daily(remote?.day ?? day).realm
        : realmOf(index);
    const local = remote
      ? undefined
      : index === undefined
        ? core.practice(day)
        : core.campaign(index);
    const board = remote ? await remote.board() : local!.board;
    if (source !== main.firstChild) return;
    const bossLevel = index !== undefined && index % 10 === 9;
    show("play", realm, "", bossLevel ? "boss" : "level");
    const rule = remote
      ? catalog.rules.find((_, i) => {
          const [bonus, trigger, threshold] = catalog.guardians[i];
          const [kind, value] = [
            [9, 3],
            [2, 8],
            [1, 2],
          ][board.bonus - 1];
          return (
            bonus === board.bonus && trigger === kind && threshold === value
          );
        })!
      : catalog.rules[realm - 1];
    const date = remote?.day ?? day;

    const goals = objectives(realm, index, !!remote);
    const best = Math.max(scores().best, account?.profile.best ?? 0);
    const previous = index === undefined ? best : progress.stars[index];
    function results(final: Board, ended: boolean) {
      const daily = index === undefined;
      const stars = starCount(final.stars);
      const next = !daily && stars > 0 && progress.unlocked[index + 1];
      const improved = (daily ? final.dailyScore : stars) > previous;
      const cleared = final.phase === 3;
      function title() {
        if (daily) return "daily_complete";
        if (ended) return "ended";
        if (cleared) return "cleared";
        return final.moves >= local!.limit ? "out_of_moves" : "board_full";
      }
      function guardianLine() {
        if (!daily) {
          if (bossLevel && cleared) return "defeat";
          return ["incomplete", "one_star", "two_star", "three_star"][stars];
        }
        if (improved) return "new_best";
        return final.dailyScore ? "respect" : "incomplete";
      }
      const pose = (daily ? final.dailyScore > 0 : cleared)
        ? "celebrate"
        : "surprised";

      function row(label: string, value: number, count = 0, bit = 0) {
        const met = !!(final.stars & bit);
        return `<div><span>${label}</span><b>${met ? "✓ " : ""}${value}${count ? " / " + count : ""}</b></div>`;
      }
      const rows = daily
        ? row(t("goal.score"), final.dailyScore) +
          row(goals[0].text, final.objective) +
          row(t("profile.best_daily"), Math.max(best, final.dailyScore)) +
          row(t("result.moves"), final.moves)
        : row(t("goal.score"), final.score, local!.target, 1) +
          goals
            .map((goal, i) =>
              row(
                goal.text,
                goalValue(final, i, goal.count),
                goal.count,
                2 << i,
              ),
            )
            .join("");
      const actions = daily
        ? `<button class="cta" id="home">${t("tab.home")}</button>`
        : `${next ? `<button class="cta" id="next">${t("result.next")}</button>` : ""}<footer><button id="retry" class="${next ? "" : "cta"}">${t("action.retry")}</button><button id="mapBack">${t("action.map")}</button></footer>`;
      show(
        "results",
        realm,
        `
        <section><h2>${daily ? t("daily.today") : name(realm) + " · " + t("level.title", (index % 10) + 1)}</h2>
        <h1>${t("result." + title())}</h1>
        ${daily ? "" : `<div class="crown">${starStrip(stars, true)}</div>`}
        <article><header>${img(guardian(realm, pose))}<p>${t("guardian." + realm + "." + guardianLine())}</p></header>
        ${rows}${improved ? `<h2>${t("result.new_best")}</h2>` : ""}</article>
        ${remote ? '<div id="settlement"></div>' : ""}
        ${actions}</section>`,
      );

      const score = main.querySelector<HTMLElement>(".results b")!;
      const text = score.innerText;
      const number = Number(text.match(/\d+/)?.[0]);
      if (!reduced() && number) {
        const start = performance.now();
        score.setAttribute("aria-label", text);
        score.setAttribute("aria-busy", "true");
        clock = window.setInterval(() => {
          const t = Math.min(1, (performance.now() - start) / 700);
          score.textContent = text.replace(
            /\d+/,
            String(Math.round(number * out(t))),
          );
          if (t === 1) {
            clearInterval(clock);
            score.removeAttribute("aria-busy");
          }
        }, 30);
      }
      if (daily) {
        get("home").onclick = home;
        if (remote) void settle(remote.finish);
        else recordDaily(date, final.dailyScore);
        return;
      }
      const sockets = main.querySelector(".crown")!;
      const section = main.querySelector("section")!;
      if (!reduced()) {
        const lit = sockets.querySelectorAll<HTMLImageElement>(
          'img[src$="star-lit.webp"]',
        );
        lit.forEach((star, i) => {
          star.addEventListener(
            "animationstart",
            () => {
              if (!star.isConnected) return;
              effect("star", triad[i]);
              const size = 2 + i * 2;
              section.animate(
                [
                  { transform: "translateY(0)" },
                  { transform: `translateY(${size}px)` },
                  { transform: `translateY(${-size / 2}px)` },
                  { transform: "translateY(0)" },
                ],
                { duration: 170, delay: 180 },
              );
              if (i === 2) {
                const canopy = document.createElement("div");
                canopy.className = "canopy";
                canopy.setAttribute("aria-hidden", "true");
                main.prepend(canopy);
                for (let k = 0; k < 36; k++) {
                  const spark = document.createElement("i");
                  const side = k % 2 ? -1 : 1;
                  const angle = (k * 137) % 360;
                  const size = 4 + ((k * 7) % 5);
                  spark.style.cssText = `left:${(k * 37) % 100}%;top:-${3 + ((k * 11) % 26)}%;width:${size}px;height:${size * 1.6}px;background:${["#ffcb55", "#6effeb", "#ff8966"][k % 3]}`;
                  canopy.append(spark);
                  const fall = spark.animate(
                    Array.from({ length: 6 }, (_, j) => ({
                      transform: `translate(${side * 18 * Math.sin(j * 1.6)}px,${j * 22}dvh) rotate(${angle + j * side * 85}deg)`,
                      opacity: j === 5 ? 0 : 1,
                    })),
                    {
                      delay: (k * 71) % 480,
                      duration: 1600 + ((k * 43) % 650),
                      easing: "ease-in",
                      fill: "backwards",
                    },
                  );
                  fall.onfinish = () => {
                    spark.remove();
                    if (!canopy.childElementCount) canopy.remove();
                  };
                }
              }
            },
            { once: true },
          );
        });
      }
      section.onclick = () =>
        sockets.getAnimations({ subtree: true }).forEach((a) => a.finish());
      if (next) get("next").onclick = () => play(index + 1);
      get("retry").onclick = () => play(index);
      get("mapBack").onclick = () => campaign(realm);
      async function settle(send: () => Promise<void>) {
        const status = get("settlement");
        const back = get("home") as HTMLButtonElement;
        back.disabled = true;
        status.textContent = t("arena.result.saving");
        try {
          await send();
          recordDaily(date, final.dailyScore);
          status.textContent = t("arena.result.saved");
        } catch {
          status.innerHTML = `${t("arena.result.unsaved")} <button>${t("action.try_again")}</button>`;
          status.querySelector("button")!.onclick = () => settle(send);
        } finally {
          back.disabled = false;
        }
      }
    }
    cleanup = gameplay({
      main,
      realm,
      index,
      board,
      goals,
      coach:
        pictogram(rule.pictogram, rule.chip) +
        `<span class="reward">→${img(icon(abilityIcon(board.bonus)))}</span>` +
        t(String(rule.words)),
      rail: catalog.rails[realm - 1],
      resetAt: core.daily(date + 1).opens,
      restart: () => void play(index),
      best,
      results,
      target: local?.target ?? 0,
      limit: local?.limit ?? catalog.maxMoves,
      pressure: catalog.pressure,
      t,
      notice,
      home,
      remote,
      advance(move) {
        const result = core.play(local!.token, move);
        local!.token = result.token;
        if (index !== undefined && result.board.phase >= 3)
          save(core.record(progress.stars, index, result.token));
        return result;
      },
    });
  }
  home();
}
void start();

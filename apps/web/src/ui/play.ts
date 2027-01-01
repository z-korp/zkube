import type { connect } from "../core/chain";
import type { Action, Board, Trace } from "../core/engine";
import {
  art,
  preload,
  abilityIcon,
  guardian,
  icon,
  effect,
  ui,
  reduced,
} from "./assets";
type Play = {
  main: HTMLElement;
  realm: number;
  index?: number;
  board: Board;
  rail: number;
  coach: string;
  resetAt: number;
  restart: () => void;
  best: number;
  results: (board: Board, ended: boolean) => void;
  goals: { image: string; text: string; count: number }[];
  target: number;
  limit: number;
  pressure: number;
  t: (key: string, value?: number | string) => string;
  notice: (text: string) => void;
  home: () => void;
  remote?: Awaited<ReturnType<Awaited<ReturnType<typeof connect>>["daily"]>>;
  advance: (move: Action) => { board: Board; events: Trace[] };
};
export function gameplay({
  main,
  realm,
  index,
  board,
  goals,
  rail,
  coach,
  resetAt,
  restart,
  best,
  results,
  target,
  limit,
  pressure,
  t,

  notice,
  home,
  remote,
  advance,
}: Play) {
  preload();
  const ability = abilityIcon(board.bonus);
  const image = (name: string) => guardian(realm, name);
  const daily = index === undefined;
  const score = (state: Board) => (daily ? state.dailyScore : state.score);
  const tool = (id: string, label: string, sprite = id) =>
    `<button id="${id}" aria-label="${label}"><img src="${icon(sprite)}" alt="">${id === "pause" ? "" : "<b></b>"}</button>`;
  main.innerHTML = `<section class="game" data-level="${daily ? "daily" : index + 1}">
  <header><div class="score">${daily ? "<span>✦</span>" : `<img src="${ui("star-lit")}">`}<b></b></div>
  <div class="moves"><img src="${icon("hourglass")}"><b></b></div>
  <div id="pet" style="--rail:${rail * 100}%"><img id="face" src="${image("idle")}"><img src="${image("paws")}"></div>
  <aside><div id="pressure"></div>${goals.map(({ image, text }, i) => `<button class="goal" aria-label="${text}" data-goal="${i}">${image}<b></b></button>`).join("")}
  ${daily ? `<div><img src="${icon("clock")}"><time></time></div>` : ""}</aside></header>
  <div id="field"><div class="well"><i></i><img class="ledge" src="${art(realm, "ledge")}"></div><span>${t("board.next_row")}</span><div class="tray"></div></div>
  <footer>${tool("pause", t("pause.title"))}<button id="cancel" hidden>${t("action.not_now")}</button><div id="coach">${coach}</div>
  ${tool("bonus", t("bonus." + board.bonus + ".name"), ability)}${tool("reroll", t("board.reroll.confirm"))}</footer></section>
  <dialog><h1>${t("pause.title")}</h1>
  <button id="resume" class="cta">${t("action.resume")}</button>
  ${remote ? "" : `<button id="restart">${t("action.retry")}</button>`}
  <button id="end">${t("action.end_run")}</button>
  <button id="back">${t("tab.home")}</button></dialog>`;
  for (const pose of ["celebrate", "defeated"]) new Image().src = image(pose);
  const sheet = main.querySelector("dialog")!;
  function tick() {
    const left = Math.max(0, resetAt - Math.floor(Date.now() / 1000));
    main.querySelector("time")!.textContent = [
      Math.floor(left / 3600),
      Math.floor(left / 60) % 60,
    ]
      .map((n) => String(n).padStart(2, "0"))
      .join(":");
  }
  if (daily) tick();
  const clock = daily ? window.setInterval(tick, 1000) : 0;
  const button = (id: string) =>
    document.getElementById(id) as HTMLButtonElement;
  const back = button("back"),
    bonus = button("bonus"),
    reroll = button("reroll"),
    end = button("end");
  const face = document.getElementById("face") as HTMLImageElement;
  const field = document.getElementById("field")!;
  let scene:
    | Awaited<ReturnType<typeof import("../scene/board").createBoard>>
    | undefined;
  let closed = false,
    busy = false,
    armed = false,
    timeout = 0;
  function pose(name: string, delay = 900) {
    clearTimeout(timeout);
    const resting = name === "idle" || (reduced() && board.phase < 3);
    face.src = image(
      resting && field.classList.contains("warning")
        ? "surprised"
        : resting
          ? "idle"
          : name,
    );
    if (board.phase >= 3 || reduced()) return;
    const blinkGap =
      3200 +
      (name === "blink" ? 1900 * ((performance.now() * 0.000618) % 1) : 0);
    timeout = window.setTimeout(
      () => (resting ? pose("blink", 120) : pose("idle", blinkGap)),
      delay,
    );
  }
  let beat = 0;
  function heartbeat() {
    if (!sheet.open && !document.hidden) effect("heartbeat");
  }
  function update() {
    main.querySelector(".score b")!.textContent =
      score(board) + (target ? " / " + target : "");
    const remaining = limit - board.moves;
    main
      .querySelector(".moves")!
      .classList.toggle("urgent", remaining > 0 && remaining <= 3);
    main.querySelector(".moves b")!.textContent = String(remaining);
    main
      .querySelector(".moves")!
      .setAttribute("aria-label", t("level.moves", remaining));
    main.querySelectorAll<HTMLButtonElement>(".goal").forEach((el, i) => {
      const goal = goals[i];
      el.querySelector("b")!.textContent =
        String(daily ? board.objective : board.progress[i]) +
        (goal.count ? "/" + goal.count : "");
      el.onclick = () => notice(goal.text);
    });
    button("pressure").textContent =
      "×" + (1 + Math.floor(board.pressure / pressure) * 0.5);
    const critical = board.phase === 1 && board.grid.slice(72).some(Boolean);
    field.classList.toggle(
      "warning",
      board.phase === 1 && board.grid.slice(64).some(Boolean),
    );
    field.classList.toggle("critical", critical);
    if (critical && !beat) {
      heartbeat();
      beat = window.setInterval(heartbeat, 720);
    }
    if (!critical) {
      clearInterval(beat);
      beat = 0;
    }
    bonus.querySelector("b")!.textContent = String(board.charges);
    reroll.querySelector("b")!.textContent = String(board.rerolls);
    const locked = !scene || busy || board.phase !== 1;
    bonus.disabled = locked || !board.charges;
    reroll.disabled = locked || !board.rerolls;
    bonus.querySelector("img")!.src = icon(
      ability + (board.charges ? "" : "-empty"),
    );
    reroll.querySelector("img")!.src = icon(
      "reroll" + (board.rerolls ? "" : "-empty"),
    );
    button("pause").disabled = locked;
    end.disabled = !!remote && !board.action;
  }
  function arm(value: boolean) {
    if (armed === value) return;
    armed = value;
    button("cancel").hidden = !value;
    button("coach").hidden = value;
    scene?.arm(armed);
    bonus.setAttribute("aria-pressed", String(armed));
    notice(armed ? t("board.notice." + ability) : "");
  }
  async function submit(move: Action) {
    if (!scene || busy || board.phase !== 1) return;
    busy = true;
    update();
    scene.lock(true);
    arm(false);
    try {
      if (remote && move.type === "Finish") {
        board = { ...board, phase: 4 };
        finish(true);
        return;
      }
      const next =
        remote && move.type !== "Finish"
          ? { board: await remote.board(move), events: [] }
          : advance(move);
      if (remote) {
        if (move.type === "Slide") effect("swipe");
        if (move.type === "Bonus") effect("bonus-activate");
        if (next.board.pressure > board.pressure) effect("explode");
      }
      const combo = await scene.present(
        next.board,
        next.events,
        score(next.board) - score(board),
      );
      if (closed) return;
      if (!daily && next.board.stars & ~board.stars) {
        effect("star");
        button("field").classList.add("earned");
      }
      board = next.board;
      if (board.phase >= 3) finish(move.type === "Finish");
      else pose(combo > 1 ? "celebrate" : combo ? "satisfied" : "idle");
    } catch {
      notice(t("board.notice.unavailable"));
    } finally {
      busy = false;
      if (!closed && board.phase === 1) {
        scene.lock(false);
        update();
      }
    }
  }
  function finish(ended: boolean) {
    const won = daily ? board.dailyScore > 0 : board.phase === 3;
    update();
    pose(won ? "celebrate" : "defeated");
    effect(
      !won
        ? "over"
        : (daily ? board.dailyScore > best : board.stars === 7)
          ? "victory"
          : "levelup",
    );
    button("pet").classList.add(won ? "win" : "loss");
    timeout = window.setTimeout(
      () => results(board, ended),
      reduced() ? 0 : 900,
    );
  }
  back.onclick = home;
  button("pause").onclick = () => sheet.showModal();
  button("resume").onclick = () => sheet.close();
  if (!remote) button("restart").onclick = restart;

  end.onclick = () => {
    sheet.close();
    void submit({ type: "Finish", reason: 3 });
  };
  field.onanimationend = (e) => {
    if (e.animationName === "reward") field.classList.remove("earned");
  };

  const listeners = new AbortController();
  const options = { signal: listeners.signal };
  button("cancel").onclick = () => arm(false);
  document.addEventListener(
    "keydown",
    (e) => {
      if (e.key === "Escape") arm(false);
    },
    options,
  );
  document.addEventListener(
    "contextmenu",
    (e) => {
      if (armed) {
        e.preventDefault();
        arm(false);
      }
    },
    options,
  );
  document.addEventListener(
    "pointerdown",
    (e) => {
      if (
        armed &&
        e.target instanceof Node &&
        ![field, bonus, button("cancel")].some((n) =>
          e.composedPath().includes(n),
        )
      )
        arm(false);
    },
    options,
  );
  bonus.onclick = () => arm(!armed);
  reroll.onclick = () => submit({ type: "Reroll" });
  if (!daily && index % 10 === 9) {
    effect("boss-intro");
    pose("greeting", 2200);
  } else pose("idle", 2500);
  update();
  void import("../scene/board").then(async ({ createBoard }) => {
    if (closed) return;
    scene = await createBoard(field, realm, board, submit, () => arm(false));
    if (closed) scene.dispose();
    else if (board.phase >= 3) {
      scene.lock(true);
      finish(false);
    } else update();
  });
  return () => {
    closed = true;
    listeners.abort();
    clearInterval(clock);
    clearInterval(beat);
    clearTimeout(timeout);
    scene?.dispose();
  };
}

import type { connect } from "../core/chain";
import type { Action, Board, Trace } from "../core/engine";
import {
  art,
  preload,
  tone,
  abilityIcon,
  starCount,
  guardian,
  icon,
  effect,
  ui,
  reduced,
} from "./assets";
export function goalValue(board: Board, index: number, count: number) {
  const progress = board.progress[index];
  return board.stars & (2 << index) ? Math.max(count, progress) : progress;
}
export type NoticeAnchor = { above: HTMLElement } | { below: HTMLElement };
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
  goals: { image: string; burst: string; text: string; count: number }[];
  target: number;
  limit: number;
  pressure: number;
  t: (key: string, value?: number | string) => string;
  notice: (text: string, anchor?: NoticeAnchor) => void;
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
  new Image().src = ui("button-secondary");
  const ability = abilityIcon(board.bonus);
  const image = (name: string) => guardian(realm, name);
  const daily = index === undefined;
  const score = (state: Board) => (daily ? state.dailyScore : state.score);
  function hop(double: boolean) {
    if (reduced()) return;
    face.animate(
      [
        { translate: "0 calc(-1 * var(--rail))" },
        { translate: `0 calc(-1 * var(--rail) - ${double ? 3 : 1.6}cqw)` },
        { translate: "0 calc(-1 * var(--rail))" },
      ],
      {
        duration: double ? 280 : 350,
        iterations: double ? 2 : 1,
        easing: "ease-in-out",
      },
    );
    if (double) button("field").classList.add("earned");
  }
  const tool = (id: string, label: string, sprite = id) =>
    `<button id="${id}" aria-label="${label}"><img src="${icon(sprite)}" alt="">${id === "pause" ? "" : "<b></b>"}</button>`;
  main.innerHTML = `<section class="game" data-level="${daily ? "daily" : index + 1}">
  <header><div class="score">${daily ? "<span>✦</span>" : `<span class="pips">${[1, 2, 4].map(() => `<img alt="" src="${ui("star-off")}">`).join("")}</span>`}<b></b></div>
  <div class="moves"><img src="${icon("hourglass")}"><b></b></div>
  <div id="pet" style="--rail:${rail * 100}%"><img id="face" src="${image("idle")}"><img src="${image("paws")}"></div>
  <aside><div id="pressure"></div>${goals.map(({ image, text }, i) => `<button class="goal" aria-label="${text}" data-goal="${i}">${image}<b></b></button>`).join("")}
  ${daily ? `<div><img src="${icon("clock")}"><time></time></div>` : ""}</aside></header>
  <div id="field"><div class="well"><i></i><img class="ledge" src="${art(realm, "ledge")}"></div><span>${t("board.next_row")}</span><div class="tray"></div></div>
  <footer>${tool("pause", t("action.pause"))}<button id="cancel" hidden>${t("action.not_now")}</button><div id="coach">${coach}</div>
  ${tool("bonus", t("bonus." + board.bonus + ".name"), ability)}${tool("reroll", t("board.reroll.confirm"))}</footer></section>
  <dialog><h1>${t("pause.title")}</h1>
  <button id="resume" class="cta">${t("action.resume")}</button>
  ${remote ? "" : `<button id="restart">${t("action.retry")}</button>`}
  <button id="end">${t("action.end_run")}</button>
  <button id="back">${t("tab.home")}</button></dialog>`;
  for (const pose of ["celebrate", "surprised"]) new Image().src = image(pose);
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

  const pills = Array.from(main.querySelectorAll<HTMLElement>(".score,.goal"));
  function value(state: Board, i: number) {
    return i === 0
      ? score(state)
      : daily
        ? state.objective
        : goalValue(state, i - 1, goals[i - 1].count);
  }
  function counter(i: number, n: number) {
    const pill = pills[i],
      count = i === 0 ? target : goals[i - 1].count;
    pill.querySelector("b")!.textContent =
      String(n) + (count ? (i ? "/" : " / ") + count : "");
    pill.style.setProperty(
      "--fill",
      count ? Math.min(100, (n * 100) / count) + "%" : "0%",
    );
  }
  async function reward(
    next: Board,
    x: number,
    y: number,
    combo: number,
    animate: (ms: number, step: (t: number) => void) => Promise<void>,
  ) {
    if (reduced()) return;
    const points = score(next) - score(board);
    const box = field.getBoundingClientRect();
    const left = ((x + 0.1) * box.width) / 8.2,
      top = ((10.12 - y) * box.height) / 11.68;
    if (points > 0) {
      const pop = document.createElement("strong");
      pop.textContent = "+" + points;
      pop.style.left = left + "px";
      pop.style.top = top + "px";
      if (combo > 1) {
        const banner = document.createElement("em");
        banner.textContent = t("board.combo", combo);
        banner.style.setProperty("--tier", String(Math.min(combo, 4)));
        pop.prepend(banner);
      }
      pop.onanimationend = () => pop.remove();
      field.append(pop);
    }
    let index = 0;
    await Promise.all(
      pills.map(async (pill, i) => {
        const start = value(board, i),
          end = value(next, i);
        if (start === end) return;
        const dest = pill.getBoundingClientRect();
        const dx = dest.x + dest.width / 2 - box.x - left,
          dy = dest.y + dest.height / 2 - box.y - top;
        const side = i || left > box.width / 2 ? 0.94 : 0.06;
        const edge = box.width * side - left;
        const shoulder = dy - box.width * 0.12;

        const orb = document.createElement("i");
        orb.className = "orb";
        orb.style.left = left + "px";
        orb.style.top = top + "px";
        field.append(orb);
        const order = index++,
          delay = 65 * order,
          ms = 480 + 70 * order;
        await animate(ms + delay, (t) => {
          const f = Math.max(0, (t * (ms + delay) - delay) / ms);
          orb.style.opacity = String(Math.min(1, f * 12, (1 - f) * 9));
          const u = 1 - f;
          const px = 3 * u * f * edge + f ** 3 * dx;
          const py = 3 * u * f * f * (i ? dy : shoulder) + f ** 3 * dy;
          orb.style.translate = `${px}px ${py}px`;
        });
        orb.remove();
        if (closed) return;
        pill.animate([{ scale: 1 }, { scale: 1.26 }, { scale: 1 }], {
          duration: 270,
        });
        if (i && goals[i - 1].count && end >= goals[i - 1].count)
          pill.classList.add("done");
        if (i && next.stars & ~board.stars & (1 << i)) {
          const flare = new Image();
          flare.src = ui(goals[i - 1].burst);
          flare.className = "flare";
          flare.onanimationend = () => flare.remove();
          pill.append(flare);
        }
        await animate(200, (t) => {
          counter(i, Math.round(start + (end - start) * (1 - (1 - t) ** 3)));
          tone("roll");
        });
      }),
    );
  }
  function moves(state: Board) {
    const remaining = limit - state.moves;
    main
      .querySelector(".moves")!
      .classList.toggle("warm", remaining > 3 && remaining <= 6);
    main
      .querySelector(".moves")!
      .classList.toggle("urgent", remaining > 0 && remaining <= 3);
    main.querySelector(".moves b")!.textContent = String(remaining);
    main
      .querySelector(".moves")!
      .setAttribute("aria-label", t("level.moves", remaining));
  }
  function update() {
    pills.forEach((_, i) => counter(i, value(board, i)));

    const earned = starCount(board.stars);
    main
      .querySelectorAll<HTMLImageElement>(".pips img")
      .forEach((el, i) => (el.src = ui(i < earned ? "star-lit" : "star-off")));
    moves(board);
    button("pressure").style.setProperty(
      "--progress",
      ((board.pressure % pressure) / pressure) * 100 + "%",
    );
    main.querySelectorAll<HTMLButtonElement>(".goal").forEach((el, i) => {
      const goal = goals[i];
      el.classList.toggle(
        "done",
        goal.count > 0 && value(board, i + 1) >= goal.count,
      );
      el.onclick = () => notice(goal.text, { below: el.parentElement! });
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
    notice(
      armed ? t("board.notice." + ability) : "",
      armed ? { above: field } : undefined,
    );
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
      if (closed) return;
      moves(next.board);
      if (remote) {
        if (move.type === "Slide") effect("swipe");
        if (move.type === "Bonus") effect("bonus-activate");
        if (next.board.pressure > board.pressure) effect("explode");
      }
      const combo = await scene.present(
        next.board,
        next.events,
        (x, y, combo, animate) => reward(next.board, x, y, combo, animate),
      );
      if (closed) return;
      const earned = !daily && (next.board.stars & ~board.stars) !== 0;
      const perfect = next.events.some((e) => e.kind === 8);
      if (combo || earned || perfect) hop(combo > 1 || earned || perfect);
      if (earned) {
        effect("star");
      }
      board = next.board;
      if (board.phase >= 3) finish(move.type === "Finish");
      else if (combo || earned || perfect) pose("celebrate", 550);
      else pose("idle");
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
    if (won) {
      scene?.celebrate();
      hop(true);
    }
    pose(won ? "celebrate" : "surprised");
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
  button("pause").onclick = () => {
    scene?.cancelPointer();
    sheet.showModal();
  };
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
      if (e.key !== "Escape") return;
      e.preventDefault();
      if (e.repeat) return;
      if (armed) arm(false);
      else if (sheet.open) sheet.close();
      else button("pause").click();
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
      if (!armed && e.composedPath().includes(field)) notice("");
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

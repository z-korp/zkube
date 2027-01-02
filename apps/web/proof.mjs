import assert from "node:assert/strict";
import { mkdirSync, readdirSync, statSync } from "node:fs";
import { join } from "node:path";
import { chromium } from "playwright";
import { preview } from "vite";

const out = process.argv[2] ?? "../../.proof/browser";
mkdirSync(out, { recursive: true });

for (const path of readdirSync("dist", { recursive: true }))
  assert(statSync(join("dist", path)).size < 25 * 1024 ** 2, path);
const server = await preview({ preview: { host: "127.0.0.1", port: 0 } });
let browser;
try {
  browser = await chromium.launch({
    executablePath: process.env.CHROMIUM,
    args: [
      "--use-gl=angle",
      "--use-angle=swiftshader",
      "--enable-webgl",
      "--ignore-gpu-blocklist",
    ],
  });
  const login = await browser.newPage({
    viewport: { width: 390, height: 844 },
  });
  try {
    await passkey(login);
  } finally {
    await login.close();
  }
  for (const [name, width, height] of [
    ["desktop", 1280, 800],
    ["ultrawide", 1920, 1080],
    ["short", 375, 667],
    ["phone", 390, 844],
  ]) {
    const page = await browser.newPage({
      viewport: { width, height },
      hasTouch: name === "phone",
    });
    try {
      await exercise(page, name, width, height);
    } finally {
      await page.close();
    }
  }
} finally {
  await browser?.close();
  await server.close();
}

async function exercise(page, name, width, height) {
  const errors = [];
  const audio = new Set();
  page.on("response", (response) => {
    const url = new URL(response.url());
    if (url.pathname.endsWith(".mp3") && response.ok())
      audio.add(url.pathname.split("/").pop());
  });
  page.on("pageerror", (e) => errors.push(e.message));
  page.on("console", (m) => {
    if (m.type() === "error") errors.push(m.text());
  });
  async function capture(view) {
    if (view.endsWith("-intro"))
      await page.waitForSelector('dialog[data-ready="true"]');
    await page.waitForFunction(() =>
      [...document.images].every((i) => i.complete && i.naturalWidth),
    );
    assert.deepEqual(await page.locator("#sky").boundingBox(), {
      x: 0,
      y: 0,
      width,
      height,
    });
    await page.evaluate(() => document.fonts.ready);
    await page.evaluate(() =>
      Promise.all(
        document
          .getAnimations()
          .filter(
            (a) =>
              a.animationName === "enter" ||
              a.effect.target?.classList?.contains("previousSky"),
          )
          .map((a) => a.finished),
      ),
    );
    if (view === "home") assert(await page.locator("#daily").isVisible());

    assert(
      await page.evaluate(() => {
        const fonts = [...document.fonts]
          .filter((font) => font.status === "loaded")
          .map((font) => font.family.replaceAll('"', ""));
        return (
          ["Lilita One", "Nunito"].every((name) => fonts.includes(name)) &&
          getComputedStyle(document.getElementById("sky")).objectFit ===
            "cover" &&
          document.getElementById("sky").naturalWidth > 0
        );
      }),
    );
    assert.deepEqual(errors, []);
    assert.deepEqual(
      await page
        .locator(".cta:visible")
        .evaluateAll((nodes) =>
          nodes.filter((n) => n.scrollWidth > n.clientWidth).map((n) => n.id),
        ),
      [],
      view,
    );
    await page.screenshot({ path: join(out, view + "-" + name + ".png") });
    const bytes = await page.evaluate(() =>
      performance
        .getEntriesByType("navigation")
        .concat(performance.getEntriesByType("resource"))
        .reduce((n, r) => n + r.transferSize, 0),
    );
    console.log(name, view, Math.round(bytes / 1024), "KiB", errors);
    if (view === "home" || view === "play") {
      console.log(
        await page.evaluate(() =>
          performance
            .getEntriesByType("resource")
            .filter((r) => r.transferSize > 50000)
            .map((r) => [r.name, r.transferSize]),
        ),
      );
      assert(bytes < (view === "home" ? 1.5 : 2.5) * 1024 ** 2);
    }
  }
  await page.goto(server.resolvedUrls.local[0]);
  await page.waitForSelector('body[data-abi="2"] #daily');
  await capture("home");
  for (const selector of ["nav", ".home article"]) {
    for (const box of await page
      .locator(selector)
      .evaluateAll((nodes) =>
        nodes.map((n) => n.getBoundingClientRect().toJSON()),
      )) {
      assert(Math.abs(box.x + box.width / 2 - width / 2) <= 2);
      assert(box.width <= 440);
    }
  }
  assert.equal(await page.locator("#account").count(), 0);

  await page.click("#daily");
  await page.waitForSelector('.intro[data-ready="false"]');
  assert.equal(
    await page
      .locator("#continue > small")
      .evaluate((n) => getComputedStyle(n, "::after").content),
    "none",
  );
  await page.click("#continue");
  assert.equal(await page.locator(".intro").getAttribute("data-ready"), "true");
  await capture("daily-intro");
  await page.click("#continue");
  await page.click("#skip");
  const canvas = page.locator("canvas[data-grid]");
  await canvas.waitFor();
  assert.equal(await page.locator("[data-verified]").count(), 0);
  assert.equal(await page.locator(".score span").innerText(), "✦");
  const fontSize = (selector) =>
    page
      .locator(selector)
      .evaluate((n) => parseFloat(getComputedStyle(n).fontSize));
  const size = await fontSize("#coach");
  assert(size >= 11 && (await fontSize("#field > span")) >= 11);

  await capture("play");
  assert(
    await page.locator(".well .ledge").evaluate((i) => i.naturalWidth > 0),
  );

  assert(audio.has("menu.mp3") && audio.has("level.mp3"));
  const pet = await page.locator("#pet").boundingBox();
  const well = await page.locator(".well").boundingBox();
  assert(
    Math.abs(pet.x + pet.width / 2 - well.x - well.width / 2) < 1 &&
      Math.abs(pet.y - well.y) < 1,
  );
  assert.equal(
    await page.locator("#pause").getAttribute("aria-label"),
    "Pause",
  );
  const frame = await page.locator("main").boundingBox();
  for (const node of [".moves", "#pressure", ".goal"]) {
    const hud = await page.locator(node).first().boundingBox();
    assert(
      hud.x >= frame.x + 8 && hud.x + hud.width <= frame.x + frame.width - 8,
    );
  }
  await page.keyboard.press("Escape");
  await page.waitForSelector("dialog[open]");
  assert.deepEqual(
    await page.locator("#resume").evaluate((n) => {
      const css = getComputedStyle(n);
      return [n.matches(":focus-visible"), css.borderRadius, css.outlineStyle];
    }),
    [true, "999px", "solid"],
  );
  await capture("pause-keyboard");
  await page.keyboard.press("Escape");
  await page.waitForSelector("dialog", { state: "hidden" });
  await page.click("#pause");
  assert.equal(
    await page
      .locator("#resume")
      .evaluate((n) => getComputedStyle(n).outlineStyle),
    "none",
  );
  await capture("pause");
  const resume = await page.locator("#resume").boundingBox();
  for (const id of ["restart", "end", "back"]) {
    const btn = page.locator("#" + id);
    const b = await btn.boundingBox();
    assert(b.height >= 44 && Math.abs(b.width - resume.width) < 1);
    assert.equal(
      await btn.evaluate((n) => getComputedStyle(n).borderTopWidth),
      "0px",
    );
  }

  await page.click("#resume");
  const grid = await canvas.getAttribute("data-grid");
  const box = await canvas.boundingBox();
  assert(
    box.x >= 0 &&
      box.y >= 0 &&
      box.x + box.width <= width + 1 &&
      box.y + box.height <= height + 1,
  );
  const cell = box.width / 8;
  async function slide(col, row, step, preview = false) {
    const x = box.x + (col + 0.5) * cell,
      y = box.y + (9.5 - row) * cell;
    if (name === "phone") {
      const cdp = await page.context().newCDPSession(page);
      const touch = (type, x) =>
        cdp.send("Input.dispatchTouchEvent", {
          type,
          touchPoints: type === "touchEnd" ? [] : [{ x, y }],
        });
      await touch("touchStart", x);
      await touch("touchMove", x + step * cell);
      if (preview) await completedRow();
      await touch("touchEnd");
      await cdp.detach();
    } else {
      await page.mouse.move(x, y);
      await page.mouse.down();
      await page.mouse.move(x + step * cell, y, { steps: 8 });
      if (preview) await completedRow();
      await page.mouse.up();
    }
  }
  async function completedRow() {
    await page.waitForSelector(".guides .complete");
    assert.equal(await page.locator(".guides .ribbon").count(), 1);
    assert.deepEqual(await page.locator(".goal.done b").allInnerTexts(), [
      "3/3",
      "2/2",
    ]);
    await capture("row-preview");
  }
  let moved = false;
  for (let i = 0; i < 80 && !moved;) {
    const size = Number(grid[i]),
      col = i % 8;
    if (!size) {
      i++;
      continue;
    }
    const step =
      col + size < 8 && grid[i + size] === "0"
        ? 1
        : col && grid[i - 1] === "0"
          ? -1
          : 0;
    if (step) {
      await slide(col, Math.floor(i / 8), step);
      await page.waitForFunction(
        (before) => document.querySelector("canvas").dataset.grid !== before,
        grid,
      );
      moved = true;
    }
    i += size;
  }
  assert(moved);
  assert(audio.has("swipe.mp3"));
  console.log(grid, await canvas.getAttribute("data-grid"));
  await page.click("#pause");
  await page.click("#restart");
  await canvas.waitFor();
  await page.click("#pause");
  await page.click("#end");
  await page.waitForSelector(".results #home");
  assert.equal(await page.locator(".results b").first().innerText(), "0");
  await capture("daily-results");
  await page.click("#home");
  await page.click('[data-tab="profile"]');
  assert.equal(
    await page.locator(".stats strong").last().innerText(),
    "0 days",
  );
  if (name === "short" || name === "ultrawide") {
    await page.click('[data-tab="settings"]');
    await page.check("#still");
  }
  await page.click('[data-tab="campaign"]');
  await page.waitForSelector(".intro");
  const skip = await page.locator("#skip").boundingBox(),
    counter = await page.locator(".campaign strong").boundingBox();
  assert(skip.y >= counter.y + counter.height);
  const bubble = await page.locator("#continue").boundingBox();
  assert(
    bubble.y + bubble.height <= (await page.locator("nav").boundingBox()).y,
  );

  await page.waitForSelector("#map");
  await capture("campaign-intro");
  await page.click("#continue");
  await page.waitForSelector('dialog[data-ready="true"]');
  await page.click("#continue");
  assert.equal(await page.locator(".locked small").count(), 0);
  await capture("campaign");
  assert.equal(
    await page.locator('[data-index="9"]').getAttribute("aria-label"),
    "Level 10 · Locked",
  );
  if (name === "desktop") {
    await page.click("#next");
    assert(
      await page.evaluate(
        () =>
          Number(getComputedStyle(document.querySelector("#backdrop")).zIndex) <
            0 &&
          getComputedStyle(document.querySelector(".campaign header"))
            .opacity === "1",
      ),
    );
    await page.screenshot({ path: join(out, "realm-transition.png") });
    await capture("realm-two");
    await page.click("#prev");
  }

  const widths = await page
    .locator(".guardian small img")
    .evaluateAll((images) => images.map((i) => i.width));
  assert.equal(widths.length, 3);
  assert(widths.every((width) => width === widths[0] && width > 0));
  assert(audio.has("main.mp3"));
  await page.click('[data-index="0"]');
  await canvas.waitFor();
  await capture("level");
  assert.equal(await page.locator(".pips img").count(), 3);

  await page.click(".goal:first-of-type");
  const hint = await page.locator("output").boundingBox(),
    pill = await page.locator(".score").boundingBox();
  assert(hint.y >= pill.y + pill.height);
  await capture("objective");
  const score = page.locator(".score b");
  const before = await score.innerText();
  const dragX = box.x + 5.5 * cell,
    dragY = box.y + 6.5 * cell;
  await canvas.dispatchEvent("pointerdown", {
    pointerId: 9999,
    pointerType: "touch",
    isPrimary: true,
    button: 0,
    clientX: dragX,
    clientY: dragY,
  });
  assert.equal(await page.locator(".guides .rail").count(), 0);

  await page.mouse.move(dragX, dragY);
  await page.mouse.down();
  await page.mouse.move(dragX + 2 * cell, dragY);
  await capture("drag");
  assert.equal(await page.locator(".guides .rail").count(), 1);
  assert.equal(await page.locator(".guides .ribbon").count(), 1);

  const block = box.width / 8.2;
  const pixels = await page.screenshot({
    clip: {
      x: box.x + 7.1 * block,
      y: box.y + 6.04 * block,
      width: block,
      height: 2.08 * block,
    },
  });
  const texture = await page.evaluate(
    async (data) => {
      const image = await createImageBitmap(await (await fetch(data)).blob());
      const surface = new OffscreenCanvas(40, 80).getContext("2d");
      surface.drawImage(image, 0, 0, 40, 80);
      const ghost = surface.getImageData(8, 50, 24, 20).data;
      const green = ghost.filter((_, i) => i % 4 === 1);
      const drag = surface.getImageData(0, 0, 40, 38).data;
      let beige = 0;
      for (let i = 0; i < drag.length; i += 4)
        if (drag[i] > 180 && drag[i + 1] > 150 && drag[i + 2] < 150) beige++;
      return {
        beige,
        contrast: Math.max(...green) - Math.min(...green),
        light: Math.max(...green),
      };
    },
    "data:image/png;base64," + pixels.toString("base64"),
  );
  assert.equal(texture.beige, 0);
  assert(texture.contrast > 20 && texture.light < 180, JSON.stringify(texture));

  await page.mouse.move(dragX, dragY);
  await page.mouse.up();

  if (name === "desktop") {
    const cdp = await page.context().newCDPSession(page);
    const mouse = (type, x) =>
      cdp.send("Input.dispatchMouseEvent", {
        type,
        x,
        y: dragY,
        button: "left",
        buttons: type === "mouseReleased" ? 0 : 1,
        clickCount: 1,
      });
    await mouse("mousePressed", dragX);
    await mouse("mouseMoved", box.x + box.width + cell);
    await capture("wall");
    await mouse("mouseReleased", dragX);
    await cdp.detach();
    assert.equal(await page.locator(".moves b").innerText(), "16");
    assert.equal(await page.locator("#pause").isEnabled(), true);
  }
  await slide(3, 0, 1);
  assert.equal(await page.locator(".moves b").innerText(), "15");

  if (!(await page.locator("body.still").count())) {
    await page.waitForSelector("#field .orb", { state: "attached" });
    await page.screenshot({ path: join(out, name + "-impact.png") });
  }

  await page.screenshot({ path: join(out, name + "-clear.png") });
  await page.waitForSelector("#pause:enabled");
  assert.notEqual(await score.innerText(), before);
  assert.equal(await score.innerText(), "3 / 10");
  if (!(await page.locator("body.still").count()))
    await page.waitForSelector('#face[src$="/celebrate.webp"]', {
      timeout: 2000,
    });

  assert(audio.has("explode.mp3"));
  console.log(name, "line clear", before, await score.innerText());

  await slide(2, 1, 2);
  await page.waitForSelector("#pause:enabled");
  const moves = page.locator(".moves b");
  assert.equal(await moves.innerText(), "14");
  assert.deepEqual(
    await page
      .locator(".pips img")
      .evaluateAll((nodes) =>
        nodes.map((i) => i.src.endsWith("/star-lit.webp")),
      ),
    [true, false, false],
  );
  assert.equal(await page.locator(".goal.done b").innerText(), "2/2");
  await page.click("#bonus");
  await page.keyboard.press("Escape");
  assert.equal(
    await page.locator("#bonus").getAttribute("aria-pressed"),
    "false",
  );
  await page.click("#bonus");
  await page.click("#cancel");
  await page.click("#bonus");

  const toast = await page.locator("output").boundingBox();
  assert(toast.y + toast.height < box.y);
  assert(Math.abs(box.y - toast.y - toast.height - 3) < 1);
  const bottom = (await canvas.getAttribute("data-grid")).slice(0, 8);
  assert.equal(bottom, "01000122");
  const x = box.x + 0.5 * cell,
    y = box.y + 9.5 * cell;
  await page.mouse.move(x, y);
  await capture("wave-target");
  assert.equal(await page.locator(".armed .wave").count(), 1);

  if (name === "phone") {
    const cdp = await page.context().newCDPSession(page);
    const touch = async (type, y) =>
      cdp.send("Input.dispatchTouchEvent", {
        type,
        touchPoints: type === "touchEnd" ? [] : [{ x, y }],
      });
    await touch("touchStart", y - cell);
    await touch("touchMove", y);
    await page.waitForSelector(".armed .wave");
    await touch("touchMove", box.y - 10);
    await touch("touchEnd", 0);
    await cdp.detach();
    assert.equal(
      await page.locator("#bonus").getAttribute("aria-pressed"),
      "false",
    );
    assert.equal((await canvas.getAttribute("data-grid")).slice(0, 8), bottom);
    await page.click("#bonus");
  }
  await page.mouse.click(x, y);
  await page.waitForSelector("#pause:enabled");
  assert.equal(
    await canvas.getAttribute("data-grid"),
    "2200444400000100" + "0".repeat(64),
  );
  await capture("wave");
  const calls = Number(await canvas.getAttribute("data-calls"));
  console.log(name, "peak draw calls", calls);
  assert(calls > 0 && calls <= 12);

  await page.click("#reroll");
  await page.waitForSelector("#pause:enabled");
  assert.equal(await moves.innerText(), "14");
  for (const [col, row, step, preview] of [
    [0, 0, 1],
    [1, 0, -1],
    [3, 1, -1],
    [1, 0, -1],
    [2, 1, 2],
    [5, 3, -2, true],
  ]) {
    await slide(col, row, step, preview);
    await page.waitForSelector("#pause:enabled,.results");
  }
  await page.waitForSelector(".results #next");
  await page.waitForSelector(".results b[aria-busy]", { state: "detached" });
  assert.equal(await page.locator(".crown span").count(), 3);

  assert.deepEqual(await page.locator(".results b").allInnerTexts(), [
    "✓ 10 / 10",
    "✓ 3 / 3",
    "✓ 2 / 2",
  ]);
  assert.equal(
    await page.locator(".crown img[src$='star-lit.webp']").count(),
    3,
  );
  await page
    .locator(".crown")
    .evaluate((el) =>
      Promise.all(el.getAnimations({ subtree: true }).map((a) => a.finished)),
    );
  if (!(await page.locator("body.still").count())) {
    assert(
      await page
        .locator(".canopy")
        .evaluate(
          (n) =>
            Number(getComputedStyle(n).zIndex) < 0 &&
            new Set(Array.from(n.children, (i) => i.style.top)).size > 1,
        ),
    );
  } else assert.equal(await page.locator(".canopy").count(), 0);
  await capture("victory");
  await page.click("#next");
  await page.waitForSelector('.game[data-level="2"] canvas');
  await page.click("#pause");
  await page.click("#end");
  await page.waitForSelector(".results #retry");
  await capture("defeat");
  const retry = await page.locator("#retry").boundingBox();
  const mapBack = await page.locator("#mapBack").boundingBox();
  assert.equal(retry.y, mapBack.y);
  assert.equal(retry.height, mapBack.height);
  assert.equal(
    await page.locator('.results header img[src$="/surprised.webp"]').count(),
    1,
  );

  await page.click("#retry");
  await page.waitForSelector('.game[data-level="2"] canvas');
  await page.click("#pause");
  await page.click("#end");
  await page.click("#mapBack");
  assert.equal(
    await page.locator('.done-3 small img[src$="star-lit.webp"]').count(),
    3,
  );
  await page.click('[data-tab="settings"]');
  assert.equal(await page.locator("#lang option").count(), 12);
  await capture("settings");
  for (const [code, label] of [
    ["fr", "Paramètres"],
    ["en", "Settings"],
  ]) {
    await page.selectOption("#lang", code);
    await page.waitForSelector('html[lang="' + code + '"] .settings #lang');
    assert.equal(await page.locator(".settings h1").innerText(), label);
    assert.equal(await page.inputValue("#lang"), code);
  }

  assert(
    await page.locator("#still").evaluate((input) => {
      const style = getComputedStyle(input),
        thumb = getComputedStyle(input, "::before");
      return (
        parseFloat(thumb.width) +
          2 * parseFloat(style.paddingTop) +
          2 * parseFloat(style.borderTopWidth) ===
        input.offsetHeight
      );
    }),
  );
  assert.equal(await page.inputValue("#music"), "20");
  assert.equal(await page.inputValue("#sound"), "40");
  await page.check("#still");
  assert(await page.locator("body.still").count());
  await page.selectOption("#large", "true");
  assert(await page.locator("body.large").count());
  await page.click("#help");
  const h = (await page.locator("#continue").boundingBox()).height;
  await page.click("#continue");
  assert.equal((await page.locator("#continue").boundingBox()).height, h);
  assert.equal(await page.locator(".intro").getAttribute("data-ready"), "true");
  await page.click("#skip");
  await page.click('[data-tab="profile"]');
  await page
    .waitForSelector('[data-verified="true"]', { timeout: 15000 })
    .catch(() => assert.fail(JSON.stringify(errors) + ": " + "preview failed"));
  assert.equal(await page.locator(".emblems button").count(), 12);
  await capture("profile");
  assert(
    await page.locator(".emblems img + img").evaluateAll(
      (locks) =>
        locks.length > 0 &&
        locks.every((lock) => {
          const parent = lock.previousElementSibling.getBoundingClientRect();
          const rect = lock.getBoundingClientRect();
          return (
            Math.abs(rect.bottom - parent.bottom) < 1 &&
            Math.abs(rect.right - parent.right) < 1
          );
        }),
    ),
  );
  assert.equal(await page.locator("#login").count(), 0);
  assert.match(await page.locator("#scope").innerText(), /progress is saved/);
  const message = await page.locator("#scope").boundingBox();
  assert(
    message.x >= frame.x + 16 &&
      message.x + message.width <= frame.x + frame.width - 16,
  );
  await capture("account-notice");

  await page.click('[data-tab="home"]');
  await page.click("#daily");
  await canvas.waitFor();
  assert((await fontSize("#coach")) > size);
  await capture("large");
  assert.deepEqual(errors, []);
}

async function passkey(page) {
  const origin = "https://zkube.dev-realms.party";
  const api = "https://play.dev-realms.party/api";
  const rpId = "dev-realms.party";
  const challenge = Buffer.alloc(32, 255).toString("base64url");
  const id = Buffer.alloc(32, 1).toString("base64url");
  const cdp = await page.context().newCDPSession(page);
  await cdp.send("WebAuthn.enable");
  await cdp.send("WebAuthn.addVirtualAuthenticator", {
    options: {
      protocol: "ctap2",
      transport: "internal",
      hasResidentKey: true,
      hasUserVerification: true,
      isUserVerified: true,
    },
  });
  await page.route(origin + "/**", async (route) => {
    const url = new URL(route.request().url());
    const response = await route.fetch({
      url: new URL(url.pathname, server.resolvedUrls.local[0]).href,
    });
    await route.fulfill({ response });
  });
  let enrollment;
  await page.route(api + "/**", (route) => {
    if (route.request().url() === api + "/challenge")
      return route.fulfill({ json: { id, challenge, rpId } });
    enrollment = route.request();
    return route.fulfill({ status: 409, json: { error: "device_limit" } });
  });
  await page.goto(origin);
  await page.waitForSelector("#daily");
  await page.evaluate(async (rpId) => {
    await navigator.credentials.create({
      publicKey: {
        rp: { id: rpId, name: "Realms" },
        user: { id: Uint8Array.of(255), name: "player", displayName: "Player" },
        challenge: crypto.getRandomValues(new Uint8Array(32)),
        pubKeyCredParams: [{ type: "public-key", alg: -7 }],
        authenticatorSelection: {
          residentKey: "required",
          userVerification: "required",
        },
      },
    });
  }, rpId);
  await page.click('[data-tab="profile"]');
  await page.waitForSelector("#login:enabled");
  assert.match(
    await page.locator("#scope").innerText(),
    /all approved Realms games until you revoke it in Play/,
  );
  assert.equal(enrollment, undefined);
  await page.screenshot({
    path: join(out, "passkey-ready.png"),
    animations: "disabled",
  });
  await page.click("#login");
  await page.getByText("Device limit reached. Revoke a key in Play.").waitFor();
  assert.equal(enrollment.url(), api + "/device");
  const body = enrollment.postDataJSON();
  assert.equal(body.id, id);
  assert.equal(body.userHandle, "_w");
  const client = JSON.parse(Buffer.from(body.clientDataJSON, "base64url"));
  assert.equal(client.origin, origin);
  assert.equal(client.challenge, challenge);
  assert.equal(client.type, "webauthn.get");
  await page.screenshot({ path: join(out, "passkey-limit.png") });
}

// Records demo.gif and demo.mp4 from a throwaway demo hub: node docs/media/record-demo.mjs [checkout with the built hub].
// The strip under the page names who acts: the agent's lines are the `aghub` calls the script makes at that moment.
import { execFileSync } from "node:child_process";
import { mkdtempSync, rmSync, statSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { setTimeout as sleep } from "node:timers/promises";
import { startDemoHub } from "./demo-hub.mjs";

const OUT = import.meta.dirname;
const SIZE = { width: 960, height: 640 };
const SCALE = 2;
const STRIP = 48;
const FPS = 25;
const MAX_BYTES = 2 * 1024 * 1024;
const AGENT = 0;
const REST = { x: 565, y: 480 };

/** The pointer: a recording of a page has none. */
function drawPointer() {
  const pointer = document.createElement("div");
  pointer.innerHTML = `<svg width="22" height="26" viewBox="0 0 22 26"><path d="M2 2 V20 L7 15.500 L10.500 23.500 L14 22 L10.500 14.500 H17.500 Z" fill="#fff" stroke="#000" stroke-width="1.500" stroke-linejoin="round"/></svg>`;
  Object.assign(pointer.style, { position: "fixed", left: "0", top: "0", zIndex: "2147483647", pointerEvents: "none" });
  document.documentElement.append(pointer);
  const ring = (e) => {
    const mark = document.createElement("div");
    Object.assign(mark.style, { position: "fixed", left: `${e.clientX - 16}px`, top: `${e.clientY - 16}px`, width: "32px", height: "32px", borderRadius: "50%", background: "#3574f0", zIndex: "2147483646", pointerEvents: "none" });
    document.documentElement.append(mark);
    mark
      .animate(
        [
          { opacity: 0.7, transform: "scale(0.4)" },
          { opacity: 0, transform: "scale(1.3)" },
        ],
        500,
      )
      .finished.then(() => mark.remove());
  };
  addEventListener("pointermove", (e) => (pointer.style.transform = `translate(${e.clientX - 2}px, ${e.clientY - 2}px)`), true);
  addEventListener("pointerdown", ring, true);
}

/** Every painted frame of the page with its time, in seconds. */
async function record(page) {
  const cdp = await page.context().newCDPSession(page);
  const frames = [];
  cdp.on("Page.screencastFrame", ({ data, metadata, sessionId }) => {
    frames.push({ data, at: metadata.timestamp });
    cdp.send("Page.screencastFrameAck", { sessionId }).catch(() => undefined); // the page closed
  });
  await cdp.send("Page.startScreencast", { format: "png" });
  return {
    frames,
    async stop() {
      await cdp.send("Page.stopScreencast");
      return Date.now() / 1000;
    },
  };
}

/** The walk itself. `say` changes the strip, `closeUp` moves the camera to a part of the page for a while. */
async function walk(page, demo, say, closeUp) {
  let at = { ...REST };
  const moveTo = async (locator) => {
    const box = await locator.boundingBox();
    const to = { x: box.x + box.width / 2, y: box.y + box.height / 2 };
    const steps = 18;
    for (let i = 1; i <= steps; i++) {
      const part = (1 - Math.cos((Math.PI * i) / steps)) / 2;
      await page.mouse.move(at.x + (to.x - at.x) * part, at.y + (to.y - at.y) * part);
      await sleep(16);
    }
    at = to;
    await sleep(120);
  };
  const click = async (locator, options) => {
    await moveTo(locator);
    await page.mouse.click(at.x, at.y, options);
  };
  const agent = async (args) => {
    const words = args.map((a) => (a.includes(" ") ? `"${a}"` : a)).join(" ");
    say("agent", `aghub ${words}`);
    await sleep(500);
    await demo.aghubAsync(args, AGENT);
  };
  const button = (name) => page.getByRole("button", { name, exact: true });
  const refund = "Refund fails for orders paid in two parts";

  await sleep(1000);
  await agent(["claim", "DEMO-12"]);
  await page.getByRole("region", { name: "in progress, 3 tasks" }).waitFor();
  await sleep(1300);
  const note = "RefundService sums every payment now";
  await agent(["note", "DEMO-12", "--text", note]);
  await sleep(900);
  await agent(["close", "DEMO-12", "--outcome", "A refund covers both payments"]);
  await page.getByRole("region", { name: "blocked, 1 task" }).waitFor();
  await sleep(1900);

  say("you", "answer the question an agent left for you");
  await click(button("Answer"));
  await page.getByRole("textbox", { name: "Your answer" }).pressSequentially("The second one: two days faster.", { delay: 25 });
  await click(button("Answer and close"));
  await page.getByRole("dialog").waitFor({ state: "detached" });
  await sleep(800);

  say("you", "see what the closed task is linked to");
  await click(button("Graph"));
  await click(button(`${refund} DEMO-12`));
  await page.getByText("6 nodes").waitFor();
  const inspector = page.getByRole("navigation", { name: "Right tool windows" }).getByRole("button", { name: "Inspector", exact: true });
  await click(inspector);
  await click(button("Fit to screen"));
  await closeUp(page.locator("[data-graph-canvas]").getByRole("group").first(), 2600);

  say("you", "read what the agent left on it");
  await click(inspector);
  await click(button("Open"));
  await page.getByRole("region", { name: "Outcome" }).waitFor();
  await sleep(1200);
  await page.getByText(note).first().scrollIntoViewIfNeeded();
  await moveTo(page.getByText(note).first());
  await sleep(1400);
}
/** The strip pictures, one per line of the walk. */
async function drawStrips(browser, temp, lines) {
  const page = await browser.newPage({ viewport: { width: SIZE.width, height: STRIP }, deviceScaleFactor: SCALE });
  for (const [i, { who, text }] of lines.entries()) {
    await page.setContent(`<style>
      body { margin: 0; height: ${STRIP}px; display: flex; align-items: center; gap: 12px; padding: 0 14px; box-sizing: border-box; background: #000; color: #d1d3d9; font: 15px "Segoe UI", sans-serif; white-space: pre; }
      b { width: 56px; padding: 3px 0; border-radius: 6px; text-align: center; font-size: 14px; }
      .agent { background: #2a4371; } .you { background: #2f4733; } code { font: 15px "Cascadia Mono", Consolas, monospace; }
    </style><b class="${who}">${who}</b>`);
    await page.evaluate(([tag, s]) => document.body.append(Object.assign(document.createElement(tag), { textContent: s })), [who === "agent" ? "code" : "span", text]);
    await page.screenshot({ path: join(temp, `strip-${i}.png`) });
  }
  await page.close();
}

/** An ffmpeg concat list: each picture stays until the next one. */
function concat(temp, name, items, end) {
  const rows = items.map(({ file, at }, i) => `file '${file}'\nduration ${Math.max(0.001, (items[i + 1]?.at ?? end) - at).toFixed(4)}`);
  writeFileSync(join(temp, name), `ffconcat version 1.0\n${rows.join("\n")}\nfile '${items.at(-1).file}'\n`);
}

const ffmpeg = (temp, args) => execFileSync("ffmpeg", ["-v", "error", "-y", ...args], { cwd: temp, windowsHide: true, timeout: 300_000 });

/** The camera: 1.85 times closer to the middle of each close-up. The move is quick: every frame of it redraws the whole GIF picture. */
function camera(shots, start) {
  const w = SIZE.width * SCALE;
  const h = SIZE.height * SCALE;
  const time = `on/${FPS}`;
  const near = (s) => `min(1,max(0,min(${time}-${(s.from - start).toFixed(2)},${(s.to - start).toFixed(2)}-${time})/0.16))`;
  const during = (value) => shots.reduce((rest, s) => `if(lt(${time},${(s.to - start).toFixed(2)}),${value(s)},${rest})`, "0");
  const corner = (middle, size) => `max(0,min(${size}-${size}/zoom,${during(middle)}-${size}/zoom/2))`;
  const x = corner(({ box }) => Math.round((box.x + box.width / 2) * SCALE), w);
  const y = corner(({ box }) => Math.round((box.y + box.height / 2) * SCALE), h);
  return `zoompan=z='1+0.85*(${shots.map(near).join("+")})':x='${x}':y='${y}':d=1:s=${w}x${h}:fps=${FPS}`;
}

function encode(temp, { frames, lines, shots, end }) {
  frames.forEach((f, i) => writeFileSync(join(temp, `frame-${i}.png`), Buffer.from(f.data, "base64")));
  const start = frames[0].at;
  concat(
    temp,
    "frames.txt",
    frames.map((f, i) => ({ file: `frame-${i}.png`, at: f.at })),
    end,
  );
  concat(
    temp,
    "strips.txt",
    lines.map((l, i) => ({ file: `strip-${i}.png`, at: i === 0 ? start : l.at })),
    end,
  );
  const both = ["-f", "concat", "-i", "frames.txt", "-f", "concat", "-i", "strips.txt"];
  const stack = `[0]fps=${FPS},${camera(shots, start)},format=rgb24[page];[1]fps=${FPS},format=rgb24[strip];[page][strip]vstack=shortest=1`;
  ffmpeg(temp, [...both, "-filter_complex", `${stack},format=yuv420p`, "-c:v", "libx264", "-crf", "16", "-movflags", "+faststart", join(OUT, "demo.mp4")]);
  const palette = "split[a][b];[a]palettegen=max_colors=160:stats_mode=full[p];[b][p]paletteuse=dither=none:diff_mode=rectangle";
  ffmpeg(temp, [...both, "-filter_complex", `${stack},fps=12.5,${palette}`, join(OUT, "demo.gif")]);
}

// the frames of a recording take their scale from the browser, not from the page
const demo = await startDemoHub(resolve(process.argv[2] ?? join(OUT, "..", "..")), { args: [`--force-device-scale-factor=${SCALE}`] });
const temp = mkdtempSync(join(tmpdir(), "agents-hub-demo-"));
try {
  const page = await demo.signedIn({ viewport: SIZE, deviceScaleFactor: SCALE, colorScheme: "dark" });
  await page.goto(`${demo.origin}/tasks?project=DEMO&view=board`);
  // a narrower left column leaves room for the board
  const { x, width } = await page.getByRole("separator", { name: "Resize the left column" }).boundingBox();
  await page.mouse.move(x + width / 2, 300);
  await page.mouse.down();
  await page.mouse.move(x - 60, 300, { steps: 5 });
  await page.mouse.up();
  await page.waitForLoadState("networkidle");
  await page.evaluate(drawPointer);
  await page.mouse.move(REST.x, REST.y);
  await sleep(500);

  const lines = [];
  const say = (who, text) => lines.push({ who, text, at: Date.now() / 1000 });
  const shots = [];
  const closeUp = async (part, ms) => {
    const from = Date.now() / 1000;
    shots.push({ from, to: from + ms / 1000, box: await part.boundingBox() });
    await sleep(ms);
  };
  const recording = await record(page);
  say("you", "watch the task board of a web shop");
  await walk(page, demo, say, closeUp);
  const end = await recording.stop();
  await drawStrips(demo.browser, temp, lines);
  encode(temp, { frames: recording.frames, lines, shots, end });
  const size = (name) => statSync(join(OUT, name)).size;
  console.log(`${(end - recording.frames[0].at).toFixed(1)} s, ${recording.frames.length} frames, demo.gif ${Math.round(size("demo.gif") / 1024)} KB, demo.mp4 ${Math.round(size("demo.mp4") / 1024)} KB`);
  if (size("demo.gif") > MAX_BYTES) throw new Error("demo.gif is over 2 MB");
} finally {
  rmSync(temp, { recursive: true, force: true });
  await demo.stop();
}

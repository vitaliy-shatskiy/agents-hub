// Draws the README pictures from a throwaway demo hub: node docs/media/capture.mjs [checkout with the built hub].
import { execFileSync } from "node:child_process";
import { mkdtempSync, rmSync, statSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { startDemoHub } from "./demo-hub.mjs";

const OUT = import.meta.dirname;
const MAX_BYTES = 300 * 1024;

const frames = {
  light: { backdrop: "#d9e2f5", edge: "#b9c4da", shadow: "#33415a40" },
  dark: { backdrop: "#1c2436", edge: "#3a4560", shadow: "#00000080" },
};

/** The two right-hand tool windows of the site: the picture shows only what it needs. */
async function toolWindow(page, name, open) {
  const button = page.getByRole("navigation", { name: "Right tool windows" }).getByRole("button", { name, exact: true });
  if (((await button.getAttribute("aria-pressed")) === "true") !== open) await button.click();
}

const screens = [
  {
    name: "tasks",
    size: { width: 1440, height: 574 },
    async open(page, origin) {
      await page.goto(`${origin}/tasks?project=DEMO`);
      await toolWindow(page, "Activity", false);
      await page.getByText("Refund fails for orders paid in two parts", { exact: true }).first().click();
      await page.getByRole("region", { name: "Inspector", exact: true }).getByText("Provenance", { exact: true }).waitFor();
    },
  },
  {
    name: "graph",
    size: { width: 1440, height: 560 },
    async open(page, origin) {
      await page.goto(`${origin}/graph?focus=task:DEMO-12&project=DEMO`);
      await page.getByText("6 nodes").waitFor();
      await toolWindow(page, "Inspector", false);
    },
  },
  {
    name: "atlas",
    size: { width: 1440, height: 640 },
    async open(page, origin) {
      await page.goto(`${origin}/atlas/project/DEMO/component/DemoShop.Api/DemoShop.Payments?project=DEMO`);
      for (const name of ["Activity", "Inspector"]) await toolWindow(page, name, false);
      await page.getByText("RefundService", { exact: true }).first().click();
    },
  },
];

/** The picture in a window on a backdrop, at 2x, with 256 colours. */
async function frame(browser, temp, theme, name, width, content) {
  const c = frames[theme];
  const page = await browser.newPage({ viewport: { width: width + 64, height: 400 }, deviceScaleFactor: 2 });
  await page.setContent(`<style>
    body { margin: 0; padding: 32px; background: ${c.backdrop}; }
    .window { width: ${width}px; overflow: hidden; border-radius: 12px; outline: 1px solid ${c.edge}; box-shadow: 0 10px 24px ${c.shadow}; }
    img { display: block; width: 100%; }
  </style><div class="window">${content}</div>`);
  await page.evaluate(() => Promise.all([...document.images].map((i) => i.decode())));
  const full = join(temp, `${name}-${theme}.png`);
  await page.screenshot({ path: full, fullPage: true });
  await page.close();
  const out = join(OUT, `${name}-${theme}.png`);
  const palette = "split[a][b];[a]palettegen=max_colors=256:stats_mode=full[p];[b][p]paletteuse=dither=none";
  execFileSync("ffmpeg", ["-v", "error", "-y", "-i", full, "-vf", palette, "-compression_level", "100", "-pred", "none", out], { windowsHide: true, timeout: 120_000 });
  const bytes = statSync(out).size;
  console.log(`${name}-${theme}.png ${Math.round(bytes / 1024)} KB`);
  if (bytes > MAX_BYTES) throw new Error(`${out} is over ${MAX_BYTES / 1024} KB`);
}

const demo = await startDemoHub(resolve(process.argv[2] ?? join(OUT, "..", "..")));
const temp = mkdtempSync(join(tmpdir(), "agents-hub-frames-"));
try {
  const page = await demo.signedIn({ viewport: screens[0].size, deviceScaleFactor: 2 });
  for (const theme of Object.keys(frames)) {
    await page.emulateMedia({ colorScheme: theme });
    for (const s of screens) {
      await page.setViewportSize(s.size);
      await s.open(page, demo.origin);
      await page.mouse.move(1, 1);
      await page.waitForLoadState("networkidle");
      // hover and opening fades end
      await page.waitForTimeout(600);
      const shot = await page.screenshot({ animations: "disabled" });
      await frame(demo.browser, temp, theme, s.name, s.size.width, `<img src="data:image/png;base64,${shot.toString("base64")}">`);
    }
  }
} finally {
  rmSync(temp, { recursive: true, force: true });
  await demo.stop();
}

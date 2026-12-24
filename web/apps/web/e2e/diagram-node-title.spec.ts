import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { mkdirSync } from "node:fs";
import { join } from "node:path";
import { expectNoProblems, signedIn, url } from "./support";

// A middle-cut node title in a narrow Atlas node: the tail is cut at its start, so the file extension stays visible.

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
});
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

test("a long file name in a 168 px node stays inside the title, its extension last", async () => {
  await page.setViewportSize({ width: 1920, height: 830 });
  await page.goto(url("/atlas/deployment"));
  await expect(page.locator("[data-atlas-canvas] [data-node]").first()).toBeVisible();
  const r = await page.evaluate(() => {
    const host = document.querySelector("[data-atlas-canvas] [data-node]")?.parentElement as HTMLElement;
    return ["C:\\Users\\me\\.config\\memory\\deployment-steps-overview.md", "C:\\Users\\me\\.local-tools\\shared\\run-nightly-report-check.ps1", "a\\b.md"].map((title, k) => {
      const node = document.createElement("button");
      node.className = "ah-node ah-node--abs ah-node--code";
      node.style.cssText = `left: 0; top: ${k * 44}px; width: 168px; height: 36px; z-index: 5`;
      node.dataset.probe = "";
      const slash = title.lastIndexOf("\\");
      node.innerHTML = `<span class="ah-swatch ah-viz-1"></span><span class="ah-node__text"><span class="ah-node__title ah-node__title--mid"><span></span><span class="ah-node__tail"><bdi></bdi></span></span></span>`;
      (node.querySelector(".ah-node__title--mid > span") as HTMLElement).textContent = title.slice(0, slash + 1);
      (node.querySelector("bdi") as HTMLElement).textContent = title.slice(slash + 1);
      host.appendChild(node);
      const room = (node.querySelector(".ah-node__title") as HTMLElement).getBoundingClientRect();
      const tail = node.querySelector(".ah-node__tail") as HTMLElement;
      const box = tail.getBoundingClientRect();
      const out = { title, over: Math.round(box.right - room.right), cut: tail.scrollWidth > tail.clientWidth, rtl: getComputedStyle(tail).direction };
      return out;
    });
  });
  for (const x of r) {
    expect(x.over, JSON.stringify(x)).toBeLessThanOrEqual(0);
    expect(x.rtl, JSON.stringify(x)).toBe("rtl");
  }
  expect(r.map((x) => x.cut)).toEqual([true, true, false]);
  const dir = process.env.AGHUB_E2E_SHOTS_DIR;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    const first = await page.locator("[data-probe]").first().boundingBox();
    if (first) await page.screenshot({ path: join(dir, "node-tail-168px.png"), clip: { x: first.x - 8, y: first.y - 8, width: 184, height: 3 * 44 + 8 } });
  }
  await page.evaluate(() => document.querySelectorAll("[data-probe]").forEach((n) => n.remove()));
});

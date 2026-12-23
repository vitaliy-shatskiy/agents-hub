import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { mkdirSync } from "node:fs";
import { join } from "node:path";
import { afterTwoFrames, expectNoProblems, signedIn, url } from "./support";

// The Atlas in a short window (1920x830), and its toolbar in narrow ones.

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
});
test.afterEach(async ({}, info) => {
  await page.setViewportSize(info.project.use.viewport as { width: number; height: number });
  expectNoProblems();
});
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const footer = () => page.locator("[data-atlas-footer]");
const where = () => page.evaluate(() => location.pathname + location.search);
const box = async (selector: string) => {
  const b = await page.locator(selector).first().boundingBox();
  expect(b, selector).not.toBeNull();
  return b as { x: number; y: number; width: number; height: number };
};

async function open(path: string) {
  await page.goto(url(path));
  if (/^\/atlas(\?|$)/.test(path)) await expect(page.locator("article.ah-vcard")).toHaveCount(8);
  else await expect(footer()).toBeVisible();
}

const short = { width: 1920, height: 830 };
const atBottom = () => page.locator("[data-atlas-canvas]").evaluate((el) => Math.ceil(el.scrollTop + el.clientHeight) >= el.scrollHeight);

test("at 830 px the minimap starts off on every canvas; its toggle shows it", async () => {
  await page.setViewportSize(short);
  for (const at of ["/atlas/landscape", "/atlas/data-model", "/atlas/decisions"]) {
    await open(at);
    await expect(page.locator("[data-atlas-canvas]")).toBeVisible();
    expect((await box("[data-atlas-canvas]")).height, at).toBeLessThan(900);
    await expect(page.locator(".ah-minimap"), at).toHaveCount(0);
  }
  await open("/atlas/landscape");
  await page.locator("[data-minimap-toggle]").click();
  await expect(page.locator(".ah-minimap")).toBeVisible();
  // the choice is stored per browser: restore it for the other tests
  await page.locator("[data-minimap-toggle]").click();
  await expect(page.locator(".ah-minimap")).toHaveCount(0);
  await page.evaluate(() => localStorage.removeItem("aghub.layout.v1.atlas.minimap"));
});

test("F fits on the deployment and project canvases", async () => {
  await page.setViewportSize(short);
  await open("/atlas/deployment?zoom=far");
  await page.locator("[data-atlas-canvas]").click({ position: { x: 5, y: 300 } });
  await page.keyboard.press("f");
  await expect.poll(where).toBe("/atlas/deployment");
  await open("/atlas/project/DM/container?zoom=far");
  await page.locator(".ah-atlas__left [role='treeitem']").first().focus();
  await page.keyboard.press("F");
  await expect.poll(where).not.toContain("zoom=far");
});

test("the first open and F show the whole picture, scaled down to 0.8 at most; a wider one opens at its left edge", async ({}, info) => {
  await page.setViewportSize(short);
  for (const at of ["/atlas/deployment", "/atlas/decisions", "/atlas/landscape", "/atlas/data-model"]) {
    for (const how of ["open", "F"] as const) {
      await open(at);
      if (how === "F") {
        await page.locator("[data-atlas-canvas]").click({ position: { x: 5, y: 300 } });
        await page.keyboard.press("f");
      }
      // the fit is drawn after the canvas has measured itself
      await afterTwoFrames(page);
      const m = await page.locator("[data-atlas-canvas]").evaluate((el) => {
        const pic = el.querySelector(".ah-atlas__picture") as HTMLElement;
        const own = el.querySelector<HTMLElement>(".ah-atlas__scaled") ?? pic;
        const r = pic.getBoundingClientRect();
        const c = el.getBoundingClientRect();
        return { left: r.left - c.left, right: r.right - c.left, width: el.clientWidth, natural: parseFloat(own.style.width), scroll: el.scrollLeft };
      });
      const where = `${at} ${how} ${info.project.name}: ${JSON.stringify(m)}`;
      if (m.natural * 0.8 <= m.width) {
        expect(m.left, where).toBeGreaterThanOrEqual(-1);
        expect(m.right, where).toBeLessThanOrEqual(m.width + 2);
      } else expect(m.scroll, where).toBe(0);
    }
  }
});

test("the hook pipeline at 830 px: the legend clears the first group's title, the last row scrolls clear of the zoom control", async () => {
  await page.setViewportSize(short);
  await open("/atlas/hooks");
  const legend = await box(".ah-atlas__legend .ah-legend");
  const title = await box("[data-atlas-canvas] .ah-group__title");
  expect(title.y, "the legend covers the first group's title").toBeGreaterThanOrEqual(legend.y + legend.height);
  await page.locator("[data-atlas-canvas]").evaluate((el) => el.scrollTo({ top: el.scrollHeight }));
  await expect.poll(atBottom).toBe(true);
  const corner = await box(".ah-atlas__corner .ah-zoom");
  const lowest = await page.locator("[data-atlas-canvas] [data-node]").evaluateAll((els) => Math.max(...els.map((e) => e.getBoundingClientRect().bottom)));
  expect(lowest, "the zoom control covers the last row").toBeLessThanOrEqual(corner.y);
});

test("dynamic: the scenario picker looks like a select, the tree selects the scenario that is open", async () => {
  await page.setViewportSize(short);
  await open("/atlas/dynamic");
  await expect(page.locator("[data-scenario-picker] .ah-icon")).toBeVisible();
  const picked = await page.locator("[data-scenario-picker] select").evaluate((s) => (s as HTMLSelectElement).selectedOptions[0]?.textContent ?? "");
  await expect(page.locator('.ah-atlas__left [role="treeitem"][aria-selected="true"]')).toHaveAccessibleName(new RegExp(`^${picked}`));
});

test("a project with containers and no repository or system says why its Context is empty", async () => {
  await page.setViewportSize(short);
  // the view's answer without the system and repository nodes
  await page.route("**/graphql**", async (route) => {
    const res = await route.fetch();
    const json = (await res.json().catch(() => null)) as { data?: { atlasView?: { nodes?: unknown } } } | null;
    const view = json?.data?.atlasView;
    const nodes = view?.nodes;
    if (!view || !Array.isArray(nodes)) return route.fulfill({ response: res });
    view.nodes = nodes.filter((n: { kind?: string }) => n.kind !== "system" && n.kind !== "repo");
    await route.fulfill({ response: res, json });
  });
  try {
    await open("/atlas/project/DM");
    await expect(page.locator("[data-canvas-empty]")).toContainText("has no context to draw");
    await page.locator("[data-canvas-empty] [data-open-container]").click();
    await expect.poll(where).toBe("/atlas/project/DM/container");
    await expect(page.locator("[data-atlas-canvas] [data-node]").first()).toBeVisible();
  } finally {
    await page.unrouteAll({ behavior: "ignoreErrors" });
  }
});

test("on the Atlas: the views island collapsed and Waiting open, the left column keeps its width", async ({}, info) => {
  await page.setViewportSize(short);
  await open("/atlas");
  const before = (await box(".ah-atlas__left")).width;
  const islands = page.locator(".ah-atlas__left .ah-split__pane > .ah-island");
  const views = islands.first();
  const waiting = islands.last();
  await views.locator(".ah-island__toggle").first().click();
  if ((await waiting.locator(".ah-island__toggle").first().getAttribute("aria-expanded")) === "false") await waiting.locator(".ah-island__toggle").first().click();
  await expect(views.locator(".ah-island__toggle").first()).toHaveAttribute("aria-expanded", "false");
  await expect(waiting.locator(".ah-island__toggle").first()).toHaveAttribute("aria-expanded", "true");
  await afterTwoFrames(page);
  const after = (await box(".ah-atlas__left")).width;
  if (process.env.AGHUB_E2E_SHOTS_DIR && info.project.name === "1920x1080") await page.screenshot({ path: join(process.env.AGHUB_E2E_SHOTS_DIR, "left-collapsed-waiting-830.png"), animations: "disabled" });
  await views.locator(".ah-island__toggle").first().click();
  expect(after, `the column grew from ${before} px`).toBeLessThanOrEqual(before + 1);
});

test("shots at 1920x830, dark (AGHUB_E2E_SHOTS_DIR)", async ({}, info) => {
  const dir = process.env.AGHUB_E2E_SHOTS_DIR;
  test.skip(!dir || info.project.name !== "1920x1080", "shots on the 1920x1080 project when AGHUB_E2E_SHOTS_DIR names a folder");
  mkdirSync(dir as string, { recursive: true });
  await page.setViewportSize(short);
  await open("/atlas");
  const theme = async (name: "Light" | "Dark") => {
    await page.locator('[data-stripe="settings"]').click();
    const row = page.getByRole("menuitemradio", { name, exact: true });
    await row.click();
    await row.click();
    await expect(page.locator("html")).toHaveAttribute("data-theme", name.toLowerCase());
  };
  await theme("Dark");
  try {
    for (const [name, at] of [
      ["home", "/atlas"],
      ["landscape", "/atlas/landscape"],
      ["project", "/atlas/project/DM"],
      ["dynamic", "/atlas/dynamic"],
      ["deployment", "/atlas/deployment"],
      ["data-model", "/atlas/data-model"],
      ["decisions", "/atlas/decisions"],
      ["hooks", "/atlas/hooks"],
    ] as const) {
      await open(at);
      await afterTwoFrames(page);
      await page.screenshot({ path: join(dir as string, `${name}-830-dark.png`), animations: "disabled" });
    }
    await page.locator("[data-atlas-canvas]").evaluate((el) => el.scrollTo({ top: el.scrollHeight }));
    await expect.poll(atBottom).toBe(true);
    await page.screenshot({ path: join(dir as string, "hooks-bottom-830-dark.png"), animations: "disabled" });
    await page.route("**/graphql**", async (route) => {
      const res = await route.fetch();
      const json = (await res.json().catch(() => null)) as { data?: { atlasView?: { nodes?: unknown } } } | null;
      const view = json?.data?.atlasView;
      const nodes = view?.nodes;
      if (!view || !Array.isArray(nodes)) return route.fulfill({ response: res });
      view.nodes = nodes.filter((n: { kind?: string }) => n.kind !== "system" && n.kind !== "repo");
      await route.fulfill({ response: res, json });
    });
    await open("/atlas/project/DM");
    await afterTwoFrames(page);
    await page.screenshot({ path: join(dir as string, "project-no-context-830-dark.png"), animations: "disabled" });
    await page.unrouteAll({ behavior: "ignoreErrors" });
  } finally {
    await open("/atlas");
    await theme("Light");
  }
});

/** The texts of the toolbar that another part of it covers, or that it cuts. An Inspector sheet over the toolbar is no part of it. */
const toolbarFaults = () =>
  page.getByRole("toolbar", { name: "Atlas toolbar" }).evaluate((bar) => {
    const right = bar.getBoundingClientRect().right + 0.5;
    const faults = new Set<string>();
    const isCovered = (part: Element, line: DOMRect) =>
      Array.from({ length: Math.ceil((line.width - 1) / 4) }, (_, i) => document.elementFromPoint(line.left + 1 + i * 4, line.top + line.height / 2)).some((top) => top && bar.contains(top) && !part.contains(top));
    const check = (part: Element, text: Node) => {
      const range = document.createRange();
      range.selectNodeContents(text);
      for (const line of range.getClientRects()) {
        if (line.right > right) faults.add(`"${text.textContent}" is cut`);
        if (isCovered(part, line)) faults.add(`"${text.textContent}" is covered`);
      }
    };
    for (const part of bar.children) {
      const texts = document.createTreeWalker(part, NodeFilter.SHOW_TEXT);
      while (texts.nextNode()) check(part, texts.currentNode);
    }
    return [...faults];
  });

for (const size of [
  { width: 1440, height: 900 },
  { width: 1280, height: 800 },
  { width: 1024, height: 768 },
])
  test(`at ${size.width} px no part of the Atlas toolbar covers or cuts another, the Inspector open or closed`, async () => {
    await page.setViewportSize(size);
    for (const at of ["/atlas/project/DM/component/hub", "/atlas/project/DM/component/hub/AgentsHub.Modules.Tasks?node=component:AgentsHub.Modules.Tasks.TaskService", "/atlas/landscape?zoom=near&node=skill:s05", "/atlas/matrix"]) {
      await open(at);
      await expect(page.getByText(/^showing \d+ of \d+ /)).toHaveCount(1);
      await afterTwoFrames(page);
      expect.soft(await toolbarFaults(), at).toEqual([]);
      // up to 1280 px the Inspector is a sheet that comes with a selection and has no buttons
      const stripe = page.getByRole("navigation", { name: "Right tool windows" });
      if ((await stripe.count()) === 0) continue;
      for (const name of ["Inspector", "Activity"]) await stripe.getByRole("button", { name, exact: true }).click();
      await afterTwoFrames(page);
      expect.soft(await toolbarFaults(), `${at}, both tool windows closed`).toEqual([]);
    }
  });

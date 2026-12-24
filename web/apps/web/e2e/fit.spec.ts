import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { expectNoPageScroll, expectNoProblems, seedWaiting, shot, signedIn, url } from "./support";

// At common viewports nothing wraps or overflows: the Tasks toolbar is one row and the side panes keep their minimum
// heights. The spec sets its own sizes, so it runs in one project.
test.describe.configure({ mode: "serial" });

const sizes = [
  { width: 1920, height: 830 },
  { width: 1920, height: 855 },
  { width: 1920, height: 911 },
  { width: 2560, height: 1215 },
  { width: 2560, height: 1271 },
] as const;
let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  test.skip(info.project.name !== "1920x1080", "the spec walks every size itself");
  ({ context, page } = await signedIn(browser, info));
  await seedWaiting(page);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
});

/** The tops of the visible children of the toolbar row: one row = every top within a few pixels of the first. */
async function oneRow(p: Page, selector: string) {
  const tops = await p
    .locator(selector)
    .evaluate((row) => [...row.querySelectorAll<HTMLElement>(":scope > *, :scope .ah-fbar > *")].filter((el) => el.offsetParent !== null).map((el) => Math.round(el.getBoundingClientRect().top + el.getBoundingClientRect().height / 2)));
  expect(tops.length).toBeGreaterThan(0);
  expect(Math.max(...tops) - Math.min(...tops)).toBeLessThanOrEqual(4);
}

async function splitOf(p: Page, handle: string) {
  return p.getByRole("separator", { name: handle }).evaluate((h) => {
    const split = h.parentElement!;
    const [first, second] = [...split.querySelectorAll<HTMLElement>(":scope > .ah-split__pane")];
    return { all: split.clientHeight, first: first!.getBoundingClientRect().height, second: second!.getBoundingClientRect().height };
  });
}

for (const size of sizes) {
  test(`${size.width}x${size.height}: one-row toolbar, the splits in their bounds, nothing overflows`, async ({}, info) => {
    await page.setViewportSize(size);
    await page.goto(url("/tasks"));
    await expect(page.getByRole("grid", { name: /tasks/i }).first()).toBeVisible();
    await oneRow(page, ".ah-fbar-row");
    // the line never scrolls: what does not fit has folded
    expect(
      await page
        .locator(".ah-fbar-row")
        .first()
        .evaluate((el) => el.scrollWidth <= el.clientWidth + 1),
    ).toBe(true);
    const newTask = await page
      .getByRole("button", { name: /New task/ })
      .first()
      .boundingBox();
    const filter = await page.locator(".ah-fbar-row").first().boundingBox();
    expect(newTask!.y).toBeGreaterThanOrEqual(filter!.y);
    expect(newTask!.y + newTask!.height).toBeLessThanOrEqual(filter!.y + filter!.height + 1);
    await expectNoPageScroll(page);
    const waiting = await splitOf(page, "Resize Waiting for you");
    expect(waiting.first).toBeLessThanOrEqual(Math.ceil(waiting.all * 0.62) + 1);
    expect(waiting.second).toBeGreaterThanOrEqual(155);
    const cards = page.locator(".ah-inbox");
    if ((await cards.count()) > 0) expect((await cards.first().boundingBox())!.height).toBeLessThanOrEqual(180);
    const right = await splitOf(page, "Resize Inspector and Activity");
    expect(right.first).toBeGreaterThanOrEqual(119);
    expect(right.second).toBeGreaterThanOrEqual(119);
    await shot(page, info, `fit-${size.width}x${size.height}-tasks`);

    await page.goto(url("/tasks?view=board"));
    await expect(page.locator(".ah-board")).toBeVisible();
    await expectNoPageScroll(page);
    await shot(page, info, `fit-${size.width}x${size.height}-board`);

    // the Graph minimap starts off under 900 px of canvas
    await page.goto(url(`/graph?focus=${encodeURIComponent("doc:/seed/hub.md")}`));
    await expect(page.locator(".ah-diagram")).toBeVisible();
    const toggle = page.locator("[data-minimap-toggle]");
    await expect(toggle).toBeVisible();
    const canvasHeight = await page.locator("[data-graph-canvas]").evaluate((el) => el.clientHeight);
    await expect(toggle).toHaveAttribute("aria-pressed", canvasHeight >= 900 ? "true" : "false");
    await expectNoPageScroll(page);
    await shot(page, info, `fit-${size.width}x${size.height}-graph`);

    for (const [path, name, drawn] of [
      ["/facts", "facts", () => page.getByRole("grid", { name: "Facts", exact: true }).getByRole("row").nth(1)],
      ["/atlas", "atlas", () => page.getByRole("article").nth(7)],
    ] as const) {
      await page.goto(url(path));
      await expect(drawn()).toBeVisible();
      await expectNoPageScroll(page);
      await shot(page, info, `fit-${size.width}x${size.height}-${name}`);
    }
  });
}
test("a column resized and moved by the pointer stays after a reload; Reset columns restores it; a header says its tooltip", async ({}, info) => {
  await page.setViewportSize({ width: 1920, height: 911 });
  await page.goto(url("/tasks"));
  const grid = page.getByRole("grid", { name: /tasks/i }).first();
  await expect(grid).toBeVisible();
  const head = (name: string) =>
    grid
      .locator("thead th")
      .filter({ hasText: new RegExp(`^${name}`) })
      .first();
  const names = () => grid.locator("thead th").evaluateAll((ths) => ths.map((th) => (th.childNodes[0]?.textContent ?? "").trim()).filter((x) => x !== ""));

  const original = await names();
  const before = (await head("Project").boundingBox())!;
  const edge = head("Project").getByRole("separator");
  const e = (await edge.boundingBox())!;
  await page.mouse.move(e.x + e.width / 2, e.y + e.height / 2);
  await page.mouse.down();
  await page.mouse.move(e.x + e.width / 2 + 40, e.y + e.height / 2, { steps: 4 });
  await page.mouse.move(e.x + e.width / 2 + 80, e.y + e.height / 2, { steps: 4 });
  await page.mouse.up();
  expect(Math.round((await head("Project").boundingBox())!.width - before.width)).toBeGreaterThanOrEqual(70);

  const order = await names();
  const from = (await head("Priority").boundingBox())!;
  const to = (await head("Title").boundingBox())!;
  await page.mouse.move(from.x + 20, from.y + from.height / 2);
  await page.mouse.down();
  await page.mouse.move(from.x - 40, from.y + from.height / 2, { steps: 5 });
  await page.mouse.move(to.x + 10, to.y + to.height / 2, { steps: 10 });
  await page.mouse.up();
  const moved = await names();
  expect(moved.indexOf("Priority")).toBe(moved.indexOf("Title") - 1);
  expect(moved).not.toEqual(order);

  await page.reload();
  await expect(grid).toBeVisible();
  expect(await names()).toEqual(moved);
  expect(Math.round((await head("Project").boundingBox())!.width - before.width)).toBeGreaterThanOrEqual(70);

  // hover the button: the middle of the narrow header may be the resize edge or padding
  await head("ID").locator(".ah-th__btn").hover();
  await expect(page.locator(".ah-tip-layer .ah-tooltip-pop")).toContainText("ID");
  await shot(page, info, "fit-moved-columns");

  await grid.getByRole("button", { name: "Columns" }).click();
  await page.getByRole("menuitemcheckbox", { name: /Reset columns/ }).click();
  await page.getByRole("menuitemcheckbox", { name: /Reset columns/ }).click();
  await page.keyboard.press("Escape");
  // the reset also brings back a column that fit had hidden
  expect(await names()).toEqual(original);
  expect(Math.abs((await head("Project").boundingBox())!.width - before.width)).toBeLessThanOrEqual(1);
});

test("screenshots: Facts with the Source block, Graph with the legend open and the minimap off", async ({}, info) => {
  for (const size of [sizes[0], sizes[2], sizes[4]]) {
    await page.setViewportSize(size);
    await page.goto(url("/facts?project=DM"));
    const row = page.getByRole("grid").first().locator("tbody tr[data-row]").first();
    await expect(row).toBeVisible();
    await row.locator("td").nth(1).click();
    await expect(page).toHaveURL(/[?&]fact=F-\d+/);
    const source = page.getByRole("region", { name: "Source" });
    await expect(source).toBeVisible();
    await expect(source.locator(".ah-facts__sourcekind")).not.toBeEmpty();
    await shot(page, info, `fit-${size.width}x${size.height}-facts-source`);

    await page.goto(url(`/graph?focus=${encodeURIComponent("doc:/seed/hub.md")}`));
    await expect(page.locator(".ah-diagram")).toBeVisible();
    const toggle = page.locator("[data-minimap-toggle]");
    // wait for the measured default before switching the minimap off
    const canvasHeight = await page.locator("[data-graph-canvas]").evaluate((el) => el.clientHeight);
    const on = canvasHeight >= 900;
    await expect(toggle).toHaveAttribute("aria-pressed", on ? "true" : "false");
    if (on) await toggle.click();
    await expect(toggle).toHaveAttribute("aria-pressed", "false");
    await expect(page.locator(".ah-minimap")).toHaveCount(0);
    await page.locator("[data-graph-legend]").click();
    await expect(page.locator(".ah-graph__legendpop")).toBeVisible();
    await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))));
    await expect(page.locator(".ah-graph__legendpop")).toBeVisible();
    await expect(page.locator(".ah-graph__legendpop .ah-legend")).toBeInViewport();
    await shot(page, info, `fit-${size.width}x${size.height}-graph-legend`);
    await page.keyboard.press("Escape");
    await expect(page.locator(".ah-graph__legendpop")).toHaveCount(0);
    await page.evaluate(() => localStorage.removeItem("aghub.layout.v1.graph.minimap"));
  }
});

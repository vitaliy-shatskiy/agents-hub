import { expect, test, type BrowserContext, type Locator, type Page } from "./coverage/fixture";
import { expectNoProblems, seedWaiting, shot, signedIn, url } from "./support";

// Real-pointer drags of table columns and pane handles persist in localStorage across reloads and reset from their
// menus.
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
  await seedWaiting(page);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
});

const sizesOf = (project: string) =>
  project === "1920x1080"
    ? [
        { width: 1920, height: 1080 },
        { width: 1920, height: 830 },
      ]
    : [{ width: 2560, height: 1440 }];

/** Every pass starts from the defaults: this browser's layout keys are dropped (the site writes them, never the spec). */
async function freshLayout(p: Page) {
  await p.evaluate(() => {
    for (let i = localStorage.length - 1; i >= 0; i--) {
      const k = localStorage.key(i);
      if (k?.startsWith("aghub.layout.v1.")) localStorage.removeItem(k);
    }
  });
}

/** A press, a move in steps (first past the 5 px slop, then to the target), a release: what a hand on a mouse sends. */
async function drag(p: Page, from: { x: number; y: number }, to: { x: number; y: number }) {
  await p.mouse.move(from.x, from.y);
  await p.mouse.down();
  await p.mouse.move(from.x + Math.sign(to.x - from.x) * 12, from.y + Math.sign(to.y - from.y) * 12, { steps: 4 });
  await p.mouse.move(to.x, to.y, { steps: 12 });
  await p.mouse.up();
}

const order = (grid: Locator) => grid.locator("thead th[data-col]").evaluateAll((ths) => ths.map((th) => th.getAttribute("data-col") ?? ""));

async function moveColumn(p: Page, grid: Locator, key: string, before: string) {
  const from = (await grid.locator(`thead th[data-col="${key}"] .ah-th__label`).boundingBox())!;
  const to = (await grid.locator(`thead th[data-col="${before}"]`).boundingBox())!;
  await drag(p, { x: from.x + from.width / 2, y: from.y + from.height / 2 }, { x: to.x + 8, y: to.y + to.height / 2 });
}

/** The table's "..." menu > Reset columns (a menu row: the first click selects it, a second acts). */
async function resetColumns(p: Page, grid: Locator) {
  await grid.getByRole("button", { name: "Columns" }).click();
  const reset = p.getByRole("menuitemcheckbox", { name: /Reset columns/ });
  await reset.click();
  await reset.click();
  await p.keyboard.press("Escape");
}

const columnCases = [
  { name: "tasks-list", path: "/tasks", grid: (p: Page) => p.getByRole("grid", { name: /tasks/i }).first(), key: "priority", before: "status" },
  { name: "facts-list", path: "/facts?project=DM", grid: (p: Page) => p.locator('table[role="grid"]:has(th[data-col="text"])').first(), key: "project", before: "type" },
] as const;

for (const c of columnCases) {
  test(`${c.name}: a header dragged by the pointer moves its column, kept after a reload, Reset columns restores it`, async ({}, info) => {
    for (const size of sizesOf(info.project.name)) {
      await page.setViewportSize(size);
      await page.goto(url(c.path));
      await freshLayout(page);
      await page.reload();
      const grid = c.grid(page);
      await expect(grid.locator("tbody tr").first()).toBeVisible();
      const original = await order(grid);
      expect(original.indexOf(c.before)).toBeGreaterThanOrEqual(0);
      expect(original.indexOf(c.key)).toBeGreaterThan(original.indexOf(c.before));

      await moveColumn(page, grid, c.key, c.before);
      const moved = original.filter((k) => k !== c.key);
      moved.splice(moved.indexOf(c.before), 0, c.key);
      await expect.poll(() => order(grid), { message: `${size.width}x${size.height} after the drag` }).toEqual(moved);
      await shot(page, info, `drag-${size.width}x${size.height}-${c.name}-moved`);

      await page.reload();
      await expect(grid.locator("tbody tr").first()).toBeVisible();
      expect(await order(grid), `${size.width}x${size.height} after a reload`).toEqual(moved);

      await resetColumns(page, grid);
      await expect.poll(() => order(grid), { message: `${size.width}x${size.height} after Reset columns` }).toEqual(original);
      await page.reload();
      await expect(grid.locator("tbody tr").first()).toBeVisible();
      expect(await order(grid)).toEqual(original);
    }
  });
}

const panes = [
  { handle: "Resize the left column", box: '[data-side="left"]', axis: "x", pointer: 80, change: 80 },
  // the right column grows as the pointer goes left
  { handle: "Resize the right column", box: '[data-side="right"]', axis: "x", pointer: -80, change: 80 },
  // both splits size the pane under the handle: dragging down shrinks it
  { handle: "Resize Waiting for you", box: ".ah-left-split .ah-split__pane--second", axis: "y", pointer: 60, change: -60 },
  { handle: "Resize Inspector and Activity", box: '[data-side="right"] .ah-split__pane--second', axis: "y", pointer: 60, change: -60 },
] as const;

const sizeOf = (p: Page, box: string, axis: "x" | "y") =>
  p
    .locator(box)
    .first()
    .evaluate((el, a) => Math.round(a === "x" ? el.getBoundingClientRect().width : el.getBoundingClientRect().height), axis);

async function dragHandle(p: Page, name: string, axis: "x" | "y", pointer: number) {
  const h = (await p.getByRole("separator", { name, exact: true }).boundingBox())!;
  const at = { x: h.x + h.width / 2, y: h.y + h.height / 2 };
  await drag(p, at, axis === "x" ? { x: at.x + pointer, y: at.y } : { x: at.x, y: at.y + pointer });
}

async function resetLayout(p: Page) {
  await p.locator('[data-stripe="settings"]').click();
  const reset = p.getByRole("menuitem", { name: "Reset layout" });
  await reset.click();
  await reset.click();
  await expect(p.getByRole("menu")).toHaveCount(0);
}

const near = (want: number) => async (p: Page, box: string, axis: "x" | "y") => Math.abs((await sizeOf(p, box, axis)) - want);

test("tasks: every pane handle dragged by the pointer resizes its pane, kept after a reload, Reset layout restores it", async ({}, info) => {
  for (const size of sizesOf(info.project.name)) {
    const at = `${size.width}x${size.height}`;
    await page.setViewportSize(size);
    await page.goto(url("/tasks"));
    await freshLayout(page);
    await page.reload();
    await expect(page.getByRole("grid", { name: /tasks/i }).first().locator("tbody tr").first()).toBeVisible();
    for (const pane of panes) await expect(page.getByRole("separator", { name: pane.handle, exact: true })).toBeVisible();
    const before: number[] = [];
    for (const pane of panes) before.push(await sizeOf(page, pane.box, pane.axis));

    const want = panes.map((pane, i) => before[i]! + pane.change);
    for (const [i, pane] of panes.entries()) {
      await dragHandle(page, pane.handle, pane.axis, pane.pointer);
      await expect.poll(() => near(want[i]!)(page, pane.box, pane.axis), { message: `${at} ${pane.handle}: ${before[i]} -> ${want[i]}` }).toBeLessThanOrEqual(2);
    }
    await shot(page, info, `drag-${at}-tasks-panes`);

    await page.reload();
    await expect(page.getByRole("grid", { name: /tasks/i }).first().locator("tbody tr").first()).toBeVisible();
    for (const [i, pane] of panes.entries()) await expect.poll(() => near(want[i]!)(page, pane.box, pane.axis), { message: `${at} ${pane.handle} after a reload` }).toBeLessThanOrEqual(2);

    await resetLayout(page);
    for (const [i, pane] of panes.entries()) await expect.poll(() => near(before[i]!)(page, pane.box, pane.axis), { message: `${at} ${pane.handle} after Reset layout` }).toBeLessThanOrEqual(1);
  }
});

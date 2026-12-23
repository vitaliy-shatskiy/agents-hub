import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { addTask, cliCount, seedSlice } from "./aghub";
import { expectNoPageScroll, expectNoProblems, seedWaiting, shotThemes, signedIn, url } from "./support";

test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;
let cs = "";

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
  cs = seedSlice();
  await seedWaiting(page);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const grid = () => page.getByRole("grid", { name: "Tasks" });
const rows = () => grid().locator("tbody tr[data-row]");
const footer = () => grid().locator("tfoot");

async function footerCounts(): Promise<{ shown: number; total: number }> {
  const m = /(\d+) of (\d+)/.exec((await footer().textContent()) ?? "");
  if (!m) throw new Error(`footer reads "${await footer().textContent()}"`);
  return { shown: Number(m[1]), total: Number(m[2]) };
}

/**
 * The footer stays at the viewport's bottom and the grid's own wrap scrolls the rows; a failure names the
 * box chain.
 */
async function expectFooterPinned() {
  const wrap = grid().locator("xpath=ancestor::div[contains(concat(' ', normalize-space(@class), ' '), ' ah-table-wrap ')][1]");
  await wrap.evaluate((el) => el.scrollTo({ top: 0 }));
  const walk = await wrap.evaluate((el) => {
    const out: string[] = [];
    for (let e: Element | null = el; e && e !== document.body; e = e.parentElement) {
      const s = getComputedStyle(e);
      const h = e as HTMLElement;
      out.push(
        `${e.tagName.toLowerCase()}.${(h.className || "").toString().split(" ").slice(0, 3).join(".")} h ${Math.round(h.getBoundingClientRect().height)} ov ${s.overflowY} ${s.display} flex ${s.flex} minH ${s.minHeight} scroll ${h.scrollHeight}/${h.clientHeight}`,
      );
    }
    return out.join("\n");
  });
  // the cell is what sticks: the row group keeps its place in the table
  const f = await footer().locator("td").first().boundingBox();
  const vh = page.viewportSize()?.height ?? 0;
  const scrolls = await wrap.evaluate((el) => el.scrollHeight > el.clientHeight);
  expect(f, walk).not.toBeNull();
  expect(f!.y + f!.height, `the footer's bottom edge within the ${vh} px viewport\n${walk}`).toBeLessThanOrEqual(vh);
  expect(scrolls, `the grid's wrap scrolls the rows\n${walk}`).toBe(true);
}

test("paging and footer", async () => {
  await page.goto(url("/tasks?project=DM"));
  await page.getByRole("toolbar", { name: "Filters" }).getByRole("button", { name: "Filter", exact: true }).click();
  const panel = page.getByRole("dialog");
  await panel.getByRole("button", { name: /^Status/ }).click();
  for (const s of ["done", "dropped"]) await panel.getByRole("checkbox", { name: s, exact: true }).check({ force: true });
  await panel.getByRole("button", { name: /^Apply/ }).click();
  await expect(page).toHaveURL(/status=all/);

  await expect(rows()).toHaveCount(100);
  const all = cliCount(cs, "all");
  await expect.poll(footerCounts).toEqual({ shown: 100, total: all });
  await expectFooterPinned();

  await rows().last().scrollIntoViewIfNeeded();
  await expect(rows()).toHaveCount(200);
  await expect.poll(footerCounts).toEqual({ shown: 200, total: all });

  await page.goto(url("/tasks?project=DM&status=waiting"));
  const waiting = cliCount(cs, "waiting");
  expect(waiting).toBe(20);
  await expect(rows()).toHaveCount(20);
  await expect.poll(footerCounts).toEqual({ shown: 20, total: waiting });
});

test("new row pulses", async ({}, info) => {
  await page.goto(url("/tasks?project=DM"));
  await expect(rows().first()).toBeVisible();
  // pointer off the list and the list at its top: a new row is inserted in place (D189)
  await page.mouse.move(2, 2);
  // a unique title: a repeat on the same hub would find the earlier row
  const title = `probe ${info.project.name} [r${info.repeatEachIndex}]`;
  addTask(cs, title, { agent: "claude" });
  // the row arrives live with its pulse; no wall-clock budget
  const row = rows().filter({ hasText: title });
  await expect(row).toHaveClass(/\bah-row--pulse\b/);
  await expect(rows().first()).toContainText(title);
});

test("columns leave in order at 1920", async ({}, info) => {
  test.skip(info.project.name !== "1920x1080", "the column fit is checked at 1920x1080");
  await page.goto(url("/tasks"));
  await expect(rows().first()).toBeVisible();
  // TaskList.tsx fitOrder: the columns that leave first when the title would get under 280 px
  const order = ["Hours", "Org", "Due / defer", "Changed by", "Updated", "Labels", "Size", "Type", "Project", "Priority"];
  const heads = (await grid().locator("thead th").allTextContents()).map((s) => s.trim()).filter(Boolean);
  const gone = order.filter((c) => !heads.includes(c));
  expect(gone.length).toBeGreaterThan(0);
  expect(gone).toEqual(order.slice(0, gone.length));
  const title = grid()
    .locator("thead th")
    .filter({ hasText: /^Title$/ });
  expect((await title.boundingBox())!.width).toBeGreaterThanOrEqual(280);
});

test("no horizontal page scroll", async () => {
  for (const path of ["/tasks?project=DM", "/tasks?project=DM&view=board", "/tasks/DM-1", "/settings/passkeys"]) {
    await page.goto(url(path));
    await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
    await page.waitForLoadState("networkidle");
    await expectNoPageScroll(page);
  }
});

test("the task list opens in the light and the dark theme without a problem", async ({}, info) => {
  await page.goto(url("/tasks?project=DM"));
  await expect(rows().first()).toBeVisible();
  await shotThemes(page, info, "tasks");
  expectNoProblems();
});

test("at 1440x900 with both side panels open the search field still shows its words", async () => {
  const was = page.viewportSize();
  await page.setViewportSize({ width: 1440, height: 900 });
  try {
    await page.goto(url("/tasks"));
    const search = page.getByRole("toolbar", { name: "Filters" }).getByRole("searchbox", { name: "Search tasks" });
    await expect(search).toBeVisible();
    await expect.poll(() => search.evaluate((el: HTMLInputElement) => el.clientWidth)).toBeGreaterThanOrEqual(80);
  } finally {
    if (was) await page.setViewportSize(was);
  }
});

test("the toolbar is one row at 1920x830 with no filter", async () => {
  const was = page.viewportSize();
  await page.setViewportSize({ width: 1920, height: 830 });
  try {
    await page.goto(url("/tasks"));
    const bar = page.getByRole("toolbar", { name: "Filters" });
    const parts = [bar.getByText("Project: All projects"), bar.getByRole("button", { name: "Filter", exact: true }), bar.getByRole("button", { name: /^Group/ }), bar.getByRole("button", { name: /^New task/ })];
    const middles = await Promise.all(parts.map((l) => l.boundingBox()));
    const ys = middles.map((b) => b!.y + b!.height / 2);
    for (const y of ys) expect(Math.abs(y - ys[0]!), `toolbar parts' vertical middles ${ys.join(", ")}`).toBeLessThanOrEqual(2);
    const end = (await bar.boundingBox())!;
    const add = middles[3]!;
    expect(end.x + end.width - (add.x + add.width)).toBeLessThanOrEqual(2);
  } finally {
    if (was) await page.setViewportSize(was);
  }
});

test('in a RU layout the first key after the page opens, the US / key (it types "."), focuses Search tasks', async () => {
  // the Keyboard Map API answers a Cyrillic layout before any site code runs; no letter is pressed first, so only that
  // read tells the site
  const fresh = await context.newPage();
  try {
    await fresh.addInitScript(() => {
      const ru = new Map([
        ["KeyA", "ф"],
        ["KeyE", "у"],
        ["KeyS", "ы"],
        ["KeyF", "а"],
      ]);
      Object.defineProperty(navigator, "keyboard", { configurable: true, value: { getLayoutMap: () => Promise.resolve(ru) } });
    });
    await fresh.goto(url("/tasks"));
    const search = fresh.getByRole("searchbox", { name: "Search tasks" });
    await expect(search).toBeVisible();
    await expect(search).not.toBeFocused();
    const cdp = await context.newCDPSession(fresh);
    await cdp.send("Input.dispatchKeyEvent", { type: "keyDown", key: ".", code: "Slash", text: ".", unmodifiedText: ".", windowsVirtualKeyCode: 191 });
    await cdp.send("Input.dispatchKeyEvent", { type: "keyUp", key: ".", code: "Slash", windowsVirtualKeyCode: 191 });
    await expect(search).toBeFocused();
    await expect(search).toHaveValue("");
  } finally {
    await fresh.close();
  }
});

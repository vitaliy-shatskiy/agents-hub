import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { addTask, seedProject, seedSlice } from "./aghub";
import { expectNoProblems, seedWaiting, shotThemes, signedIn, url } from "./support";

// At common desktop sizes the list's ID and Labels columns, the Activity author and the inspector are never clipped.
test.describe.configure({ mode: "serial" });

const sizes = [
  { width: 1920, height: 830 },
  { width: 1920, height: 1080 },
  { width: 2560, height: 1440 },
] as const;
const agent = "claude-code_2-1-301_agent";
let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  test.skip(info.project.name !== "1920x1080", "the spec walks every size itself");
  ({ context, page } = await signedIn(browser, info));
  seedSlice();
  await seedWaiting(page);
  const billing = seedProject("BILLING", "Billing", true);
  for (let i = 1; i <= 12; i++) addTask(billing, `long key row ${i}`, { agent, labels: ["agentshub", "phase3", "reports"] });
  addTask(billing, "by-agent first", { agent, labels: ["by-agent", "site-ux"] });
  addTask(billing, "needs-owner first", { agent, labels: ["needs-owner", "phase3"] });
  addTask(billing, "many labels", { agent, labels: Array.from({ length: 13 }, (_, i) => `tag-${String(i + 1).padStart(2, "0")}`) });
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
});

const grid = () => page.getByRole("grid", { name: "Tasks" });

for (const size of sizes) {
  test(`${size.width}x${size.height}: ID, Labels, Activity author and provenance fit`, async ({}, info) => {
    await page.setViewportSize(size);
    await page.goto(url("/tasks"));
    await expect(grid().locator('td[data-col="id"]', { hasText: "BILLING-12" })).toBeVisible();

    const id = await grid()
      .locator('td[data-col="id"]')
      .first()
      .evaluate((td) => {
        const cs = getComputedStyle(td);
        const ctx = document.createElement("canvas").getContext("2d")!;
        ctx.font = `${cs.fontWeight} ${cs.fontSize} ${cs.fontFamily}`;
        const pad = parseFloat(cs.paddingLeft) + parseFloat(cs.paddingRight);
        return { need: Math.ceil(ctx.measureText("BILLING-123").width + pad), have: td.clientWidth };
      });
    expect(id.have, "the ID column is narrower than BILLING-123").toBeGreaterThanOrEqual(id.need);
    // one page read for all cells, not a round trip per cell
    const fits = (col: string) =>
      grid()
        .locator(`td[data-col="${col}"]`)
        .evaluateAll((tds) => tds.map((el) => el.scrollWidth <= el.clientWidth));
    for (const col of ["updated", "id"]) {
      const measured = await fits(col);
      expect(measured.length, `no ${col} cell measured`).toBeGreaterThan(0);
      for (const fit of measured) expect(fit).toBe(true);
    }

    const cells = await grid()
      .locator('td[data-col="labels"]')
      .evaluateAll((tds) =>
        tds.map((td) => {
          const line = td.querySelector<HTMLElement>("[data-labels]");
          if (!line) return null;
          const box = line.getBoundingClientRect();
          const chips = [...line.querySelectorAll<HTMLElement>("[data-label]")].filter((c) => c.style.visibility !== "hidden");
          const more = line.querySelector<HTMLElement>("[data-more]");
          const n = more && more.style.visibility !== "hidden" ? Number(/\d+/.exec(more.textContent ?? "")?.[0] ?? "0") : 0;
          // only the first chip may narrow, with an ellipsis
          const whole = chips.every((c, i) => c.getBoundingClientRect().right <= box.right + 0.5 && (i === 0 ? c.getBoundingClientRect().width >= 32 : c.scrollWidth <= c.clientWidth + 1));
          // a chip drawn wider than its slot (a shrunk wrapper) overlaps the next one
          const apart = chips.every((c, i) => i === chips.length - 1 || c.firstElementChild!.getBoundingClientRect().right <= chips[i + 1]!.getBoundingClientRect().left + 0.5);
          return { whole, apart, shown: chips.length, count: chips.length + n, all: Number(line.dataset.labels), moreInside: !more || more.style.visibility === "hidden" || more.getBoundingClientRect().right <= box.right + 0.5 };
        }),
      );
    expect(cells.filter((x) => x !== null).length, "no Labels cell measured").toBeGreaterThan(0);
    for (const c of cells.filter((x) => x !== null)) {
      expect(c.whole, "a label chip is cut").toBe(true);
      expect(c.apart, "a label chip overlaps the next").toBe(true);
      expect(c.moreInside, "+N is cut").toBe(true);
      expect(c.count).toBe(c.all);
      if (c.all > 0) expect(c.shown, "a Labels cell shows only +N").toBeGreaterThan(0);
    }

    const who = page.locator(".ah-act__who", { hasText: "claude-code" }).first();
    await expect(who).toBeVisible();
    expect(await who.evaluate((el) => el.scrollWidth <= el.clientWidth)).toBe(true);

    await grid().locator('td[data-col="id"]', { hasText: "BILLING-12" }).click();
    const inspector = page.locator(".ah-inspector").first();
    await expect(inspector.getByText("Provenance")).toBeVisible();
    const scroller = await inspector.evaluate((el) => {
      for (let n: HTMLElement | null = el as HTMLElement; n; n = n.parentElement) if (n.scrollWidth > n.clientWidth + 1 && getComputedStyle(n).overflowX !== "visible") return n.className || n.tagName;
      return el.scrollWidth > el.clientWidth + 1 ? "ah-inspector" : null;
    });
    expect(scroller, "the inspector scrolls sideways").toBeNull();
    if (size.height === 830) await shotThemes(page, info, "tasks-830");
  });

  test(`${size.width}x${size.height}: the fact inspector's state chip is left-aligned`, async ({}, info) => {
    await page.setViewportSize(size);
    await page.goto(url("/facts?project=DM"));
    const rows = page.getByRole("grid").first().locator("tbody tr[data-row]");
    await rows.first().click();
    const status = page.locator(".ah-inspector .ah-facts__status").first();
    await expect(status).toBeVisible();
    const gap = await status.evaluate((el) => el.firstElementChild!.getBoundingClientRect().left - el.getBoundingClientRect().left);
    expect(Math.abs(gap)).toBeLessThanOrEqual(1);
    if (size.height === 830) await shotThemes(page, info, "fact-830");
  });
}

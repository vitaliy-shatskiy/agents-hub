import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { seedSlice } from "./aghub";
import { expectNoProblems, seedWaiting, shot, signedIn, url } from "./support";

// Every screen fits a 1920x830 window. The spec sets its own size, so it runs in one project.

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  test.skip(info.project.name !== "1920x1080", "the spec sets its own size");
  ({ context, page } = await signedIn(browser, info));
  seedSlice();
  await seedWaiting(page);
  await page.setViewportSize({ width: 1920, height: 830 });
  await page.goto(url("/tasks"));
  await page.locator('[data-stripe="settings"]').click();
  const dark = page.getByRole("menuitemradio", { name: "Dark", exact: true });
  await dark.click();
  await dark.click();
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
});

async function expectFits(p: Page) {
  const box = await p.evaluate(() => ({ w: document.documentElement.scrollWidth, h: document.documentElement.scrollHeight, iw: window.innerWidth, ih: window.innerHeight }));
  expect(box.w).toBeLessThanOrEqual(box.iw);
  expect(box.h).toBeLessThanOrEqual(box.ih);
}

test("collapsing the Tasks tree keeps the left column in its bounds and the table on screen", async ({}, info) => {
  await page.goto(url("/tasks"));
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(page.getByRole("grid", { name: /tasks/i }).first()).toBeVisible();
  const side = page.locator("[data-side=left]");
  const open = await side.evaluate((el) => el.getBoundingClientRect().width);
  await page.getByRole("button", { name: "Collapse Projects and views" }).click();
  await expect(page.getByRole("button", { name: "Expand Projects and views" })).toBeVisible();
  // a long description must not widen the column
  await page
    .locator("article.ah-inbox .ah-inbox__tl")
    .first()
    .evaluate((el) => (el.textContent = "A long question ".repeat(400)));
  const left = await side.evaluate((el) => el.getBoundingClientRect().width);
  expect(left).toBeLessThanOrEqual(open);
  expect(Math.abs(left - open)).toBeLessThanOrEqual(1);
  await expect(page.getByRole("separator", { name: "Resize the left column" })).toBeAttached();
  const grid = await page.getByRole("grid", { name: /tasks/i }).first().boundingBox();
  expect(grid!.width).toBeGreaterThanOrEqual(480);
  await expectFits(page);
  await shot(page, info, "tasks-collapsed-830-dark");
});

test("a visually hidden checkbox stays in its label, so a scrolled list never grows the page", async ({}, info) => {
  await page.goto(url("/atlas/hooks"));
  await expect(page.locator("input.ah-check__el").first()).toBeAttached();
  const strays = await page.locator("input.ah-check__el").evaluateAll((els) => els.filter((el) => (el as HTMLElement).offsetParent !== el.closest("label")).length);
  expect(strays).toBe(0);
  await expectFits(page);
  await shot(page, info, "atlas-hooks-830-dark");
});

test("a Waiting card of a Work project keeps its date whole and the island never scrolls sideways", async ({}, info) => {
  await page.goto(url("/tasks"));
  const island = page.getByRole("region", { name: "Waiting for you", exact: true });
  await expect(island.locator("article.ah-inbox").first()).toBeVisible();
  // the seed has no Work project: give the first card a long key and the Work chip
  await island
    .locator("article.ah-inbox")
    .first()
    .evaluate((card) => {
      card.querySelector(".ah-project__code")!.textContent = "BILLING-35";
      const chip = document.createElement("span");
      chip.className = "ah-chip ah-work";
      chip.innerHTML = '<svg class="ah-icon" width="12" height="12"></svg><span>Work</span>';
      card.querySelector(".ah-project")!.append(chip);
    });
  const fit = await island
    .locator("article.ah-inbox")
    .first()
    .evaluate((card) => {
      const since = card.querySelector(".ah-inbox__since") as HTMLElement;
      const body = card.closest(".ah-island__body") as HTMLElement;
      // measure the glyphs, not the box: a clipped box still ends inside the card
      const text = document.createRange();
      text.selectNodeContents(since);
      const glyphs = text.getBoundingClientRect();
      const box = since.getBoundingClientRect();
      return { sinceRight: box.right, cardRight: card.getBoundingClientRect().right, whole: glyphs.right <= box.right + 0.5 && text.getClientRects().length === 1, scroll: body.scrollWidth - body.clientWidth };
    });
  expect(fit.sinceRight).toBeLessThanOrEqual(fit.cardRight);
  expect(fit.whole).toBe(true);
  expect(fit.scroll).toBeLessThanOrEqual(0);
  await shot(page, info, "waiting-work-830-dark");
});

test("Settings: the gear shows the place, the help text ends on more than one word", async ({}, info) => {
  await page.goto(url("/tasks"));
  const pressed = await page
    .locator('.ah-stripe__btn[aria-pressed="true"]')
    .first()
    .evaluate((el) => getComputedStyle(el).backgroundColor);
  await page.goto(url("/settings"));
  const gear = page.locator('[data-stripe="settings"]');
  await expect(gear).toHaveAttribute("aria-current", "page");
  expect(await gear.evaluate((el) => getComputedStyle(el).backgroundColor)).toBe(pressed);
  const lastLine = await page
    .locator(".ah-settings__text")
    .first()
    .evaluate((p) => {
      const range = document.createRange();
      range.selectNodeContents(p);
      const rects = [...range.getClientRects()];
      const bottom = Math.max(...rects.map((r) => r.top));
      return rects.filter((r) => Math.abs(r.top - bottom) < 2).reduce((w, r) => w + r.width, 0);
    });
  expect(lastLine).toBeGreaterThan(80);
  await shot(page, info, "settings-830-dark");
});

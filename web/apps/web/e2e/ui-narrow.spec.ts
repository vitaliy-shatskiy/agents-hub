import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { seedSlice } from "./aghub";
import { expectNoProblems, shot, signedIn, url } from "./support";

// At 1920x830: the board card's meta row is one line, a filtered-out column counts a dash, and the Columns button counts
// hidden columns.

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  test.skip(info.project.name !== "1920x1080", "the spec sets its own size");
  ({ context, page } = await signedIn(browser, info));
  seedSlice();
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

test("a board card of a Work project keeps key, Work chip and priority on one line; done and dropped count a dash", async ({}, info) => {
  await page.goto(url("/tasks?project=DM&view=board"));
  const card = page.locator("article.ah-bcard:not([data-moved])").first();
  await expect(card).toBeVisible();
  // the seed has no Work project: give the first card a long key and the Work chip
  await card.evaluate((el) => {
    el.querySelector(".ah-project__code")!.textContent = "BILLING-35";
    const chip = document.createElement("span");
    chip.className = "ah-chip ah-work";
    chip.innerHTML = '<svg class="ah-icon" width="12" height="12"></svg><span>Work</span>';
    el.querySelector(".ah-project")!.append(chip);
  });
  const meta = await card.evaluate((el) => {
    (el.closest(".ah-bcol") as HTMLElement).style.cssText += ";flex:none;width:190px;min-width:190px";
    const row = el.querySelector(".ah-bcard__meta") as HTMLElement;
    const top = (s: string) => row.querySelector(s)!.getBoundingClientRect().top;
    return { height: row.getBoundingClientRect().height, project: top(".ah-project"), priority: top(".ah-priority"), right: row.querySelector(".ah-priority")!.getBoundingClientRect().right, cardRight: el.getBoundingClientRect().right };
  });
  expect(meta.height).toBeLessThanOrEqual(20);
  expect(Math.abs(meta.priority - meta.project)).toBeLessThanOrEqual(4);
  expect(meta.right).toBeLessThanOrEqual(meta.cardRight);

  for (const col of ["done", "dropped"]) {
    const count = page.locator(`[data-column="${col}"] .ah-bcol__count`);
    await expect(count).toHaveText("–");
    await expect(count).toHaveAttribute("title", "The filter hides these tasks");
  }
  await shot(page, info, "board-work-830-dark");
});

test("widening a column hides another for lack of room: the Columns button counts it and names it", async ({}, info) => {
  await page.goto(url("/tasks"));
  const grid = page.getByRole("grid", { name: /tasks/i }).first();
  await expect(grid).toBeVisible();
  const menu = grid.getByRole("button", { name: "Columns" });
  const badge = menu.locator(".ah-badge");
  const hiddenBefore = (await badge.count()) === 0 ? 0 : Number(await badge.textContent());
  await grid
    .locator("thead th")
    .filter({ hasText: /^Project/ })
    .first()
    .getByRole("separator")
    .focus();
  for (let i = 0; i < 6; i++) await page.keyboard.press("Shift+ArrowRight");
  await expect(badge).toBeVisible();
  expect(Number(await badge.textContent())).toBeGreaterThan(hiddenBefore);
  await expect(menu).toHaveAttribute("data-tip", /^Hidden for lack of room: /);
  await menu.hover();
  await expect(page.locator(".ah-tip-layer .ah-tooltip-pop")).toContainText("Hidden for lack of room");
  await shot(page, info, "columns-badge-830-dark");
});

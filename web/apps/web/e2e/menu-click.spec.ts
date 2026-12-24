import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { expectNoProblems, signedIn, url } from "./support";

// A menu row picked with the mouse: the first click selects it, a second acts; a value picker picks on one click.

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

test("the Atlas as-of menu: a click selects a preset, a second click on it shows the view as of then", async () => {
  await page.goto(url("/atlas/landscape"));
  await expect(page.locator("[data-atlas-footer]")).toBeVisible();
  await page.getByRole("button", { name: "As of: now" }).click();
  // the trigger names the menu (React Aria's aria-labelledby over MenuBody's label)
  const menu = page.getByRole("menu", { name: "As of: now" });
  const item = menu.getByRole("menuitem", { name: /^1 h ago/ });
  await item.click();
  await expect(item).toHaveClass(/ah-menu__item--active/);
  await expect(menu).toBeVisible();
  await expect(page).not.toHaveURL(/asof=/);
  await item.click();
  await expect(menu).toHaveCount(0);
  await expect(page).toHaveURL(/asof=\d{4}-\d\d-\d\dT/);
  await expect(page.locator("[data-atlas-asof]")).toContainText(/Viewing this view as of \d\d\.\d\d\.\d{4} \d\d:\d\d\. Read-only\./);
});

test("the Tasks Group menu is a value picker: one click on a grouping applies it", async () => {
  await page.goto(url("/tasks"));
  await page.getByRole("button", { name: "Group: none" }).click();
  const menu = page.getByRole("menu", { name: "Group" });
  await menu.getByRole("menuitemradio", { name: "Status" }).click();
  await expect(menu).toHaveCount(0);
  await expect(page).toHaveURL(/group=status/);
  await expect(page.getByRole("button", { name: "Group: Status" })).toBeVisible();
});

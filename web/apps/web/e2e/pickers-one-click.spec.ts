import { expect, test, type BrowserContext, type Page, type TestInfo } from "./coverage/fixture";
import { addTask, seedSlice, showTask } from "./aghub";
import { expectNoProblems, shot, signedIn, url } from "./support";

// The task card's status and priority pickers: one click opens, one more writes the value, checked through the CLI. A
// press released over a row picks nothing.

let context: BrowserContext;
let page: Page;
let cs = "";

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
  cs = seedSlice();
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const card = (id: string) => page.getByRole("region", { name: `Task ${id}` });

async function openNewCard(title: string): Promise<string> {
  const id = addTask(cs, title);
  await page.goto(url(`/tasks/${id}`));
  await expect(card(id)).toBeVisible();
  return id;
}

async function shots(info: TestInfo, name: string) {
  await shot(page, info, `${name}-desktop`);
  const size = page.viewportSize();
  await page.setViewportSize({ width: 1024, height: 768 });
  await shot(page, info, `${name}-narrow`);
  if (size) await page.setViewportSize(size);
}

test("the priority picker: one click opens it, one click on a level saves it", async ({}, info) => {
  const id = await openNewCard("picker priority one click");
  expect(showTask(cs, id).priority).toBe("P2");
  await card(id).getByRole("button", { name: "Priority P2, change" }).click();
  const menu = page.getByRole("menu", { name: "Priority P2, change" });
  await expect(menu).toBeVisible();
  await shots(info, "priority-open");
  await menu.getByRole("menuitemradio", { name: /^P1/ }).click();
  await expect(menu).toHaveCount(0);
  await expect.poll(() => showTask(cs, id).priority).toBe("P1");
  await expect(card(id).getByRole("button", { name: "Priority P1, change" })).toBeVisible();
});

test("the status picker: one click opens it, one click on a status saves it", async ({}, info) => {
  const id = await openNewCard("picker status one click");
  await card(id).getByRole("button", { name: "Status: open, change" }).click();
  const menu = page.getByRole("menu", { name: "Status: open, change" });
  await expect(menu).toBeVisible();
  await shots(info, "status-open");
  await menu.getByRole("menuitemradio", { name: "watch" }).click();
  await expect(menu).toHaveCount(0);
  await expect.poll(() => showTask(cs, id).status).toMatch(/watch/i);
  await expect(card(id).getByRole("button", { name: "Status: watch, change" })).toBeVisible();
});

test("a press begun on the priority chip and released over a level picks nothing", async () => {
  const id = await openNewCard("picker priority drift");
  const chip = card(id).getByRole("button", { name: "Priority P2, change" });
  const box = await chip.boundingBox();
  if (!box) throw new Error("the priority chip has no box");
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  const menu = page.getByRole("menu", { name: "Priority P2, change" });
  const row = menu.getByRole("menuitemradio", { name: /^P0/ });
  await expect(row).toBeVisible();
  const rowBox = await row.boundingBox();
  if (!rowBox) throw new Error("the P0 row has no box");
  await page.mouse.move(rowBox.x + rowBox.width / 2, rowBox.y + rowBox.height / 2, { steps: 4 });
  await page.mouse.up();
  await expect(menu).toBeVisible();
  expect(showTask(cs, id).priority).toBe("P2");
  await page.keyboard.press("Escape");
  await expect(menu).toHaveCount(0);
  expect(showTask(cs, id).priority).toBe("P2");
});

test("the keyboard: Enter opens the priority picker on the checked level, ArrowUp moves, one Enter saves", async () => {
  const id = await openNewCard("picker priority keyboard");
  await card(id).getByRole("button", { name: "Priority P2, change" }).focus();
  await page.keyboard.press("Enter");
  const menu = page.getByRole("menu", { name: "Priority P2, change" });
  await expect(menu.getByRole("menuitemradio", { name: /^P2/ })).toBeFocused();
  await page.keyboard.press("ArrowUp");
  await page.keyboard.press("Enter");
  await expect(menu).toHaveCount(0);
  await expect.poll(() => showTask(cs, id).priority).toBe("P1");
});

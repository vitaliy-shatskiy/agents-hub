import { expect, test, type BrowserContext, type Locator, type Page } from "./coverage/fixture";
import { addTask, aghub, seedSlice, showTask } from "./aghub";
import { expectNoProblems, seedWaiting, shotThemes, signedIn, url } from "./support";

// Board moves, including a started blocked task staying in in_progress.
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

async function openBoard() {
  await page.goto(url("/tasks?project=DM&view=board"));
  await expect(page.locator("[data-column]").first()).toBeVisible();
}

const column = (status: string) => page.locator(`[data-column="${status}"]`);
/** never the dashed "moved" placeholder */
const boardCard = (status: string, id: string) =>
  column(status)
    .locator("[data-card]:not([data-moved])")
    .and(page.getByRole("article", { name: new RegExp(`^${id}, `) }));

/** A pointer drag (the board's own, not HTML5 drag and drop); `whileOver` runs while the card is held over the column. */
async function drag(from: Locator, to: Locator, whileOver?: () => Promise<void>) {
  const a = (await from.boundingBox())!;
  const b = (await to.boundingBox())!;
  await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
  await page.mouse.down();
  await page.mouse.move(a.x + a.width / 2 + 20, a.y + a.height / 2, { steps: 4 });
  await page.mouse.move(b.x + b.width / 2, b.y + 60, { steps: 12 });
  await whileOver?.();
  await page.mouse.up();
}

test("drop rules", async ({}, info) => {
  const id = addTask(cs, `probe ${info.project.name}`);
  await openBoard();
  const title = boardCard("open", id).locator(".ah-bcard__title");
  await expect(title).toBeVisible();

  await drag(title, column("blocked"), async () => {
    await expect(page.getByText("Blocked comes from links: add a blocks link instead")).toBeVisible();
  });
  await expect(boardCard("open", id)).toBeVisible();
  expect(showTask(cs, id).status).toBe("open");

  await drag(boardCard("open", id).locator(".ah-bcard__title"), column("in_progress"));
  await expect.poll(() => showTask(cs, id).status).toBe("in_progress");
  await expect(boardCard("in_progress", id)).toBeVisible();
});

test("started blocked task sits in in progress", async ({}, info) => {
  const blocker = addTask(cs, `probe blocker ${info.project.name}`);
  const id = addTask(cs, `probe blocked ${info.project.name}`);
  const link = aghub(["link", blocker, "blocks", id], { cwd: cs });
  expect(link.code, link.stderr).toBe(0);
  expect(showTask(cs, id).displayStatus).toBe("blocked");

  await openBoard();
  await drag(boardCard("blocked", id).locator(".ah-bcard__title"), column("in_progress"));
  const dialog = page.getByRole("dialog", { name: "Start a blocked task" });
  await dialog.getByRole("button", { name: "Start anyway" }).click();
  await expect.poll(() => showTask(cs, id).status).toBe("in_progress");
  const card = boardCard("in_progress", id);
  await expect(card).toBeVisible();
  await expect(card).toContainText(/blocked by/i);
  await expect(boardCard("blocked", id)).toHaveCount(0);
});

test("the board opens in the light and the dark theme without a problem", async ({}, info) => {
  await page.goto(url("/tasks?project=DM&view=board"));
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
  await shotThemes(page, info, "board");
  expectNoProblems();
});

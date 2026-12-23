import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { seedSlice } from "./aghub";
import { afterTwoFrames, expectNoProblems, shotThemes, signedIn, url } from "./support";

// Back and Forward (browser, Alt+arrows, mouse side buttons) restore the page, view and tree pick, one entry per action.
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
  seedSlice();
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const tree = () => page.getByRole("tree");
const node = (id: string) => tree().locator(`[data-node="${id}"]`);
const radio = (name: "List" | "Board") => page.getByRole("radio", { name, exact: true });
const here = () => page.evaluate(() => location.pathname + location.search);
const depth = () => page.evaluate(() => history.length);

/** Mouse4 (back) or Mouse5 (forward) over the page, as the mouse sends it. */
async function mouseButton(button: "back" | "forward") {
  const cdp = await context.newCDPSession(page);
  for (const type of ["mousePressed", "mouseReleased"] as const) await cdp.send("Input.dispatchMouseEvent", { type, x: 900, y: 500, button, clickCount: 1, buttons: type === "mousePressed" ? (button === "back" ? 8 : 16) : 0 });
  await cdp.detach();
}

test("Back and Forward walk the places, the view and the tree's pick, one entry each", async () => {
  await page.goto(url("/tasks?project=DM"));
  await expect(node("p:DM")).toHaveAttribute("aria-selected", "true");
  const start = await depth();

  await radio("Board").click();
  await expect(page).toHaveURL(/view=board/);
  await node("v:ready").click();
  await expect(page).toHaveURL(/saved=ready/);
  await node("v:ready").click();
  await expect.poll(here).toBe("/tasks?project=DM&view=board");
  await expect(node("p:DM")).toHaveAttribute("aria-selected", "true");
  await node("v:blocked").click();
  await expect(page).toHaveURL(/saved=blocked/);
  await page.locator('[data-stripe="facts"]').click();
  await expect(page).toHaveURL(/\/facts/);
  await page.locator('[data-stripe="graph"]').click();
  await expect(page).toHaveURL(/\/graph/);
  await page.locator('[data-stripe="graph"]').click();
  expect(await depth()).toBe(start + 6);

  await page.goBack();
  await expect(page).toHaveURL(/\/facts/);
  await page.goBack();
  await expect.poll(here).toBe("/tasks?project=DM&view=board&saved=blocked");
  await expect(radio("Board")).toHaveAttribute("aria-checked", "true");
  await expect(node("v:blocked")).toHaveAttribute("aria-selected", "true");
  // the tree's arrows are its own, so it leaves Alt+Left to the browser; headless Chromium has no Back shortcut
  await node("v:blocked").focus();
  await page.keyboard.press("Alt+ArrowLeft");
  await afterTwoFrames(page);
  expect(await here()).toBe("/tasks?project=DM&view=board&saved=blocked");
  await expect(node("v:blocked")).toHaveAttribute("aria-selected", "true");
  await page.goBack();
  await expect.poll(here).toBe("/tasks?project=DM&view=board");
  await expect(node("p:DM")).toHaveAttribute("aria-selected", "true");
  await expect(tree().locator('[aria-selected="true"]')).toHaveCount(1);
  await mouseButton("back");
  await expect.poll(here).toBe("/tasks?project=DM&view=board&saved=ready");
  await expect(node("v:ready")).toHaveAttribute("aria-selected", "true");
  await page.goBack();
  await page.goBack();
  await expect.poll(here).toBe("/tasks?project=DM");
  await expect(radio("List")).toHaveAttribute("aria-checked", "true");

  await page.goForward();
  await expect(radio("Board")).toHaveAttribute("aria-checked", "true");
  await mouseButton("forward");
  await expect.poll(here).toBe("/tasks?project=DM&view=board&saved=ready");
  await page.goForward();
  await expect.poll(here).toBe("/tasks?project=DM&view=board");
  await page.goForward();
  await page.goForward();
  await expect(page).toHaveURL(/\/facts/);
  expect(await depth()).toBe(start + 6);
});

test("the tree is the left column's top pane, Waiting for you under it, both in the window", async ({}, info) => {
  await page.goto(url("/tasks?project=DM"));
  const nav = page.getByRole("region", { name: "Projects and views" });
  const waiting = page.getByRole("region", { name: /^Waiting for you/ });
  await expect(nav).toBeVisible();
  await expect(waiting).toBeVisible();
  // the boxes once Waiting has its answer (it opens or folds then)
  const boxes = async () => {
    const a = (await nav.boundingBox())!;
    const b = (await waiting.boundingBox())!;
    return { underTree: b.y >= a.y + a.height, treeRoom: a.height >= 155, inWindow: b.y + b.height <= page.viewportSize()!.height };
  };
  await expect.poll(boxes).toEqual({ underTree: true, treeRoom: true, inWindow: true });
  await shotThemes(page, info, "left-column");
});

test("Esc in the tree returns to the default list", async () => {
  await page.goto(url("/tasks?project=DM&saved=waiting"));
  await expect(node("v:waiting")).toHaveAttribute("aria-selected", "true");
  await node("v:waiting").focus();
  await page.keyboard.press("Escape");
  await expect.poll(here).toBe("/tasks?project=DM");
  await expect(node("p:DM")).toHaveAttribute("aria-selected", "true");
  await expect(node("p:DM")).toBeFocused();
});

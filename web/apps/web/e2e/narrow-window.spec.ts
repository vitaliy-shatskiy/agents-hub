import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { addTask, aghub, seedSlice } from "./aghub";
import { afterTwoFrames, expectNoProblems, signedIn, url } from "./support";

// A laptop-sized window: the sheet of a selected task closes, and Fit shows every node of a neighbourhood.

let context: BrowserContext;
let page: Page;
let middle = "";
const title = "Narrow window: the middle task";

test.beforeAll(async ({ browser }, info) => {
  test.skip(info.project.name !== "1920x1080", "the spec sets its own size");
  ({ context, page } = await signedIn(browser, info));
  const cwd = seedSlice();
  middle = addTask(cwd, title);
  for (const other of ["Narrow window: before", "Narrow window: before too"]) expect(aghub(["link", addTask(cwd, other), "blocks", middle], { cwd }).code).toBe(0);
  for (const other of ["Narrow window: after", "Narrow window: after too"]) expect(aghub(["link", middle, "blocks", addTask(cwd, other)], { cwd }).code).toBe(0);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
});

const inspector = () => page.getByRole("region", { name: "Inspector", exact: true });

for (const view of ["board", "list"])
  test(`at 1280 px Escape and the close button close the sheet of a task selected on the ${view}, and the focus returns to the task`, async () => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(url(`/tasks?project=DM&view=${view}`));
    const task = view === "board" ? page.getByRole("article", { name: `${middle}, ${title}` }).getByRole("button", { name: title }) : page.getByRole("row").filter({ hasText: middle });
    await expect(task).toBeVisible();
    await expect(inspector()).toBeHidden();

    await task.click();
    await expect(inspector()).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(inspector()).toBeHidden();
    await expect(task).toBeFocused();

    await task.click();
    await inspector().getByRole("button", { name: "Close the Inspector and Activity" }).click();
    await expect(inspector()).toBeHidden();
    await expect(task).toBeFocused();
  });

for (const width of [1280, 960]) {
  test(`at ${width} px Escape and the close button close the sheet of a selected fact, and the focus returns to its row`, async () => {
    await page.setViewportSize({ width, height: 800 });
    await page.goto(url("/facts?project=DM"));
    const row = page.getByRole("grid", { name: "Facts", exact: true }).getByRole("row").nth(1);
    await expect(row).toBeVisible();
    await expect(inspector()).toBeHidden();

    await row.click();
    await expect(inspector()).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(inspector()).toBeHidden();
    await expect(row).toBeFocused();

    await row.click();
    await inspector().getByRole("button", { name: "Close the Inspector" }).click();
    await expect(inspector()).toBeHidden();
    await expect(page).not.toHaveURL(/[?&]fact=/);
    await expect(row).toBeFocused();
  });

  test(`at ${width} px the Inspector lies over an open fact only while its stripe button is pressed`, async () => {
    await page.setViewportSize({ width, height: 800 });
    await page.goto(url("/facts?project=DM"));
    await page.getByRole("grid", { name: "Facts", exact: true }).getByRole("row").nth(1).click();
    await expect(page).toHaveURL(/[?&]fact=F-\d+/);
    const id = new URL(page.url()).searchParams.get("fact")!;
    await page.goto(url(`/facts/${id}?project=DM`));
    await expect(page.getByRole("tab", { name: id })).toHaveAttribute("aria-selected", "true");
    await expect(inspector()).toBeHidden();

    const toggle = page.getByRole("navigation", { name: "Right tool windows" }).getByRole("button", { name: "Inspector", exact: true });
    await toggle.click();
    await expect(inspector()).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(inspector()).toBeHidden();
    await expect(page.getByRole("tab", { name: id })).toHaveAttribute("aria-selected", "true");
  });
}

const diagram = () => page.getByRole("group", { name: new RegExp(title) });
/** The nodes that are not whole inside the canvas. */
const cutNodes = () =>
  diagram().evaluate((el) => {
    const view = el.closest("[data-graph-canvas]")!.getBoundingClientRect();
    return [...el.querySelectorAll<HTMLElement>("[data-node]")]
      .filter((n) => {
        const box = n.getBoundingClientRect();
        return box.left < view.left - 1 || box.right > view.right + 1 || box.top < view.top - 1 || box.bottom > view.bottom + 1;
      })
      .map((n) => n.textContent);
  });

test("at 960 px Fit to screen brings every node into the canvas, the Inspector open or closed; a zoom level draws full size again", async () => {
  await page.setViewportSize({ width: 960, height: 640 });
  const nodes = diagram().locator("[data-node]");
  // the tasks reach the graph shortly after the CLI writes them: reopen until all are drawn
  await expect(async () => {
    await page.goto(url(`/graph?focus=task:${middle}`));
    await expect(nodes).toHaveCount(5, { timeout: 3_000 });
  }).toPass({ timeout: 30_000 });
  await afterTwoFrames(page);
  expect((await cutNodes()).length).toBeGreaterThan(0);

  await page.getByRole("button", { name: "Fit to screen" }).click();
  await expect.poll(cutNodes).toEqual([]);
  await page.getByRole("navigation", { name: "Right tool windows" }).getByRole("button", { name: "Inspector", exact: true }).click();
  await expect(inspector()).toBeHidden();
  await expect.poll(cutNodes).toEqual([]);

  await page.getByRole("button", { name: /^Zoom in/ }).click();
  await expect.poll(async () => (await nodes.first().boundingBox())?.width).toBeGreaterThanOrEqual(168);
  await page.keyboard.press("f");
  await expect.poll(cutNodes).toEqual([]);
});

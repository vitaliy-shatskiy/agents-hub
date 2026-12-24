import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { mkdirSync } from "node:fs";
import { join } from "node:path";
import { addTask, aghub, seedSlice } from "./aghub";
import { expectNoProblems, signedIn, url } from "./support";

// Ctrl+K finds a task by words and by id and a fact by its text, an empty Context view says why, and the title editor names Title once.
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;
let id = "";

test.beforeAll(async ({ browser }, info) => {
  test.skip(info.project.name !== "1920x1080", "one size: the palette and the empty state do not depend on it");
  ({ context, page } = await signedIn(browser, info));
  id = addTask(seedSlice(), "probe palette search target");
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
});

const shot = async (name: string) => {
  const dir = process.env.AGHUB_E2E_SHOTS_DIR;
  if (!dir) return;
  mkdirSync(dir, { recursive: true });
  await page.screenshot({ path: join(dir, `${name}.png`), animations: "disabled" });
};

const palette = () => page.locator(".ah-palette");
async function find(text: string) {
  await page.keyboard.press("Control+KeyK");
  const input = palette().getByRole("combobox");
  await input.fill(text);
  return palette().getByRole("menuitem");
}

test("Ctrl+K finds a task by its words, its id in any case and its bare number; Enter opens it", async () => {
  await page.goto(url("/tasks"));
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"] [data-stripe]')).toHaveCount(6);
  await expect(page.locator('[data-stripe="board"]')).toHaveCount(0);
  await shot("rail-no-board");

  const number = id.slice(id.indexOf("-") + 1);
  for (const text of ["probe palette", id.toLowerCase(), number]) {
    const items = await find(text);
    await expect(items.filter({ hasText: `${id} probe palette search target` }), text).toHaveCount(1);
    if (text === "probe palette") await shot("palette-words");
    if (text === number) await shot("palette-bare-number");
    if (text !== number) await page.keyboard.press("Escape");
  }
  await page.keyboard.press("Enter");
  await expect.poll(() => page.evaluate(() => location.pathname)).toBe(`/tasks/${id}`);
});

test("Ctrl+K finds a fact by a word from the middle of its text, between the tasks and the graph's nodes; Enter opens it", async () => {
  const cwd = seedSlice();
  const task = addTask(cwd, "Check the seed-rule-1 wording");
  const added = aghub(["fact", "add", "--type", "project", "--text", "Every order page follows seed-rule-1 when a customer pays in two parts", "--json"], { cwd });
  expect(added.code, added.stderr).toBe(0);
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto(url("/graph?project=DM"));

  const both = await find("seed-rule-1");
  await expect(both).toHaveText([`${task} Check the seed-rule-1 wording`, /^F-\d+ Every order page follows seed-rule-1/, "Seed rule 1"]);
  await expect(palette().getByRole("group")).toHaveCount(3);
  await shot("palette-task-fact-node");
  await page.keyboard.press("Escape");

  const items = await find("customer pays");
  await expect(items).toHaveText([/^F-\d+ Every order page follows seed-rule-1/]);
  const id = /^F-\d+/.exec((await items.textContent()) ?? "")![0];
  await page.keyboard.press("Enter");
  await expect(page).toHaveURL(url(`/facts/${id}?project=DM`));
  await expect(page.getByRole("region", { name: `Fact ${id}` })).toContainText("when a customer pays in two parts");
});

test("the title editor names Title once", async () => {
  await page.goto(url(`/tasks/${id}`));
  const slot = page.getByRole("region", { name: "Title" });
  await slot.getByRole("button", { name: "Edit" }).click();
  await expect(slot.getByLabel("Title", { exact: true })).toBeVisible();
  await expect(slot.getByText("Title", { exact: true })).toHaveCount(1);
  await shot("title-editor");
  await page.keyboard.press("Escape");
});

test("the Project view's empty Context says why and what fills it", async () => {
  // containers and components, external systems only, no repository
  await page.route("**/graphql**", async (route) => {
    const res = await route.fetch();
    const json = (await res.json().catch(() => null)) as { data?: { atlasView?: { nodes?: unknown } } } | null;
    const view = json?.data?.atlasView;
    const nodes = view?.nodes;
    if (!view || !Array.isArray(nodes)) return route.fulfill({ response: res });
    view.nodes = nodes.filter((n: { kind?: string }) => n.kind !== "repo" && (n.kind !== "system" || JSON.stringify(n).includes('\\"c4\\":\\"external\\"')));
    await route.fulfill({ response: res, json });
  });
  try {
    await page.goto(url("/atlas/project/DM"));
    await expect(page.locator("[data-canvas-empty]")).toContainText("has no context to draw");
    await expect(page.locator("[data-canvas-empty] code[data-fill-command]")).toHaveText("aghub atlas push --config <file> --write");
    await shot("atlas-project-empty-context");
  } finally {
    // a read may still be in the stub: once the route is gone, its answer is refused as already handled
    await page.unrouteAll({ behavior: "ignoreErrors" });
  }
});

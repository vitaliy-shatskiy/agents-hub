import { expect, test, type BrowserContext, type Locator, type Page } from "./coverage/fixture";
import { join } from "node:path";
import { addTask, aghub, seedProject } from "./aghub";
import { readState } from "./hub";
import { expectNoProblems, gql, signedIn, url } from "./support";

// The task card's graph snippet draws inside the inspector, never over the list.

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

/** Neighbours on both sides of the focus, wider than the card; seeded once per run. */
function seedLinked() {
  const cwd = join(readState().root, "repo-GN");
  const projects = aghub(["projects", "--json"]).json as { projects?: { key: string }[] } | undefined;
  if ((projects?.projects ?? []).some((p) => p.key === "GN")) return;
  seedProject("GN", "Snippet path");
  const titles = ["Snippet start", "Snippet end", "Snippet blocker one", "Snippet blocker two", "Snippet blocker three"];
  expect(titles.map((title) => addTask(cwd, title))).toEqual(["GN-1", "GN-2", "GN-3", "GN-4", "GN-5"]);
  for (const [a, b] of [
    ["GN-1", "GN-2"],
    ["GN-3", "GN-1"],
    ["GN-4", "GN-1"],
    ["GN-5", "GN-1"],
  ]) {
    const r = aghub(["link", a!, "blocks", b!], { cwd });
    expect(r.code, r.stdout + r.stderr).toBe(0);
  }
}

/** The edges the site reads around `focus`; 0 while the mirror has not written the node yet. */
async function edgeCount(focus: string): Promise<number> {
  try {
    const d = await gql<{ graphWalk: { edges: unknown[] } }>(page, "useGraphWalkQuery", { focus, mode: "NEIGHBOURHOOD", depth: 1, scope: null, asOf: null });
    return d.graphWalk.edges.length;
  } catch (e) {
    if (e instanceof Error && e.message.includes("does not exist")) return 0;
    throw e;
  }
}

type Box = { x: number; y: number; width: number; height: number };
const show = (b: Box | null) => (b ? `x ${Math.round(b.x)}-${Math.round(b.x + b.width)}, y ${Math.round(b.y)}-${Math.round(b.y + b.height)}` : "none");
const inside = (a: Box, b: Box) => a.x >= b.x - 0.5 && a.y >= b.y - 0.5 && a.x + a.width <= b.x + b.width + 0.5 && a.y + a.height <= b.y + b.height + 0.5;
const overlaps = (a: Box, b: Box) => a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height;

async function boxOf(l: Locator): Promise<Box> {
  const b = await l.boundingBox();
  if (!b) throw new Error(`no box: ${String(l)}`);
  return b;
}

test("the graph snippet stays inside its inspector section", async () => {
  seedLinked();
  await expect.poll(() => edgeCount("task:GN-1"), { timeout: 10_000 }).toBe(4);
  await page.goto(url("/tasks/GN-1"));
  const card = page.getByRole("region", { name: "Task GN-1" });
  await expect(card).toBeVisible();
  const region = page.getByRole("region", { name: "Graph neighbours" });
  await expect(region.locator(".ah-diagram")).toBeVisible();
  const canvas = region.locator(":scope > div", { has: page.locator(".ah-diagram") });

  const placed = await canvas.evaluate((el) => {
    const s = getComputedStyle(el);
    const p = (el as HTMLElement).offsetParent;
    return `position ${s.position}, inset ${s.inset}; offsetParent ${p ? `${p.tagName.toLowerCase()}.${(p as HTMLElement).className}` : "none"}`;
  });
  const [c, r, left, head, cardBox] = [await boxOf(canvas), await boxOf(region), await boxOf(page.getByRole("region", { name: "Projects and views" })), await boxOf(page.getByRole("tablist", { name: "Card sections" })), await boxOf(card)];
  const report = `canvas ${show(c)}; region ${show(r)}; projects and views ${show(left)}; card header ${show(head)}; card ${show(cardBox)}; ${placed}`;

  expect(c.height, report).toBeGreaterThan(0);
  expect(inside(c, r), `the canvas lies inside "Graph neighbours": ${report}`).toBe(true);
  expect(overlaps(c, left), `the canvas overlaps the projects and views: ${report}`).toBe(false);
  expect(overlaps(c, head), `the canvas overlaps the card header: ${report}`).toBe(false);
  expect(overlaps(c, cardBox), `the canvas overlaps the card: ${report}`).toBe(false);
  // the canvas is the snippet's own scroller, at most 240 px high
  expect(c.height, report).toBeLessThanOrEqual(240);
  expect(await canvas.evaluate((el) => getComputedStyle(el).overflowY), report).toBe("auto");
});

test("the graph snippet opens with the task's own node in view", async () => {
  seedLinked();
  await expect.poll(() => edgeCount("task:GN-1"), { timeout: 10_000 }).toBe(4);
  await page.goto(url("/tasks/GN-1"));
  const region = page.getByRole("region", { name: "Graph neighbours" });
  await expect(region.locator(".ah-diagram")).toBeVisible();
  const canvas = region.locator(":scope > div", { has: page.locator(".ah-diagram") });
  const focus = region.locator('.ah-diagram [data-node="task:GN-1"]');
  await expect(focus).toBeVisible();
  const seen = await canvas.evaluate((el) => {
    const r = el.getBoundingClientRect();
    return { x: r.left + el.clientLeft, y: r.top + el.clientTop, width: el.clientWidth, height: el.clientHeight, scroll: el.scrollWidth > el.clientWidth };
  });
  const f = await boxOf(focus);
  const report = `focus ${show(f)}; visible ${show(seen)}; scrolls sideways ${seen.scroll}`;
  expect(seen.scroll, `the picture is wider than the card (the case under test): ${report}`).toBe(true);
  expect(inside(f, seen), `the focus node lies in the snippet's visible part: ${report}`).toBe(true);
});

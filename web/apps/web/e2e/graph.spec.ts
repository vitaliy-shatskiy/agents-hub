import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { addTask, aghub, seedProject } from "./aghub";
import { layoutProblems } from "./layout-assert";
import { readState } from "./hub";
import { afterTwoFrames, expectNoPageScroll, expectNoProblems, gql, shot, shotThemes, signedIn, url } from "./support";
import { join } from "node:path";
import { DatabaseSync } from "node:sqlite";

// Graph explorer on the test hub: the graph seed's scenarios and task links mirrored into the graph (D153).

const small = "doc:/seed/small.md";
const hub = "doc:/seed/hub.md";

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
});
// the tests spread over the workers (fullyParallel): a test that sets its own size leaves the next one at the project's viewport
test.afterEach(async ({}, info) => {
  await page.setViewportSize(info.project.use.viewport as { width: number; height: number });
  expectNoProblems();
});
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const q = (params: Record<string, string>) => new URLSearchParams(params).toString();

async function openGraph(params: Record<string, string>, labels = true) {
  await page.goto(url(`/graph?${q(params)}`));
  await expect(page.locator("[data-graph-footer]")).toBeVisible();
  await expect(page.locator(".ah-diagram")).toBeVisible();
  if (labels) await expect.poll(() => page.locator(".ah-diagram [data-label]").count()).toBeGreaterThan(0);
}

/** each count is read from its own place on the page */
function counts() {
  return page.evaluate(() => {
    const footer = document.querySelector('[data-footer="graph.footer.nodes"], [data-footer="graph.footer.nodesInPiles"]')?.textContent ?? "";
    const total = Number(/^[\d,]+/.exec(footer)?.[0]?.replace(/,/g, "") ?? Number.NaN);
    const badge = Number(document.querySelector('[data-badge="nodes"]')?.textContent ?? Number.NaN);
    let rows = 0;
    for (const i of Array.from(document.querySelectorAll<HTMLInputElement>("input[data-node-type]"))) if (i.checked) rows += Number(i.dataset.count);
    let drawnPiled = 0;
    for (const el of Array.from(document.querySelectorAll(".ah-diagram [data-node]"))) {
      const c = el.getAttribute("data-count");
      drawnPiled += c === null ? 1 : Number(c);
    }
    return { total, badge, rows, drawnPiled };
  });
}

async function expectCounts(total: number) {
  await expect.poll(counts).toEqual({ total, badge: total, rows: total, drawnPiled: total });
}

const typeRow = (type: string) => page.locator(`input[data-node-type="${type}"]`);

/** Sorted: the paint order may change, a box or a line may not. */
function picture() {
  return page.evaluate(() => ({
    nodes: Array.from(document.querySelectorAll<HTMLElement>(".ah-diagram [data-node]"))
      .map((el) => `${el.dataset.node} ${el.style.left} ${el.style.top} ${el.style.width} ${el.style.height}`)
      .sort(),
    lines: Array.from(document.querySelectorAll(".ah-diagram path[data-edge]"))
      .map((el) => `${el.getAttribute("data-edge")} ${el.getAttribute("d")}`)
      .sort(),
    footer: document.querySelector("[data-graph-footer]")?.textContent ?? "",
  }));
}

const xOf = (ref: string) => page.locator(`.ah-diagram [data-node="${ref}"]`).evaluate((el) => (el as HTMLElement).offsetLeft);

/** null while the node is not in the graph yet */
async function walkEdges(focus: string, depth = 1): Promise<{ from: string; to: string; kind: string }[] | null> {
  try {
    const d = await gql<{ graphWalk: { edges: { from: string; to: string; kind: string }[] } }>(page, "useGraphWalkQuery", { focus, mode: "NEIGHBOURHOOD", depth, scope: null, asOf: null });
    return d.graphWalk.edges;
  } catch (e) {
    if (e instanceof Error && e.message.includes("does not exist")) return null;
    throw e;
  }
}

/** Every change instant of two task nodes and their edges, read from the test hub's change log (read-only). */
function graphLog(a: string, b: string): { instants: number[]; firstAt: Record<string, number> } {
  const arg = readState().args.find((x) => x.startsWith("--Hub:DataPath="));
  if (!arg) throw new Error("the test hub's state names no database");
  const db = new DatabaseSync(arg.slice("--Hub:DataPath=".length), { readOnly: true });
  try {
    const nodes = db
      .prepare("SELECT Id FROM graph_Node WHERE Kind = 'task' AND Key IN (?, ?)")
      .all(a, b)
      .map((r) => Number(r.Id));
    if (nodes.length !== 2) throw new Error(`graph nodes of ${a} and ${b}: ${nodes.length}`);
    const ids = JSON.stringify(nodes);
    const edges = db
      .prepare("SELECT Id, Kind FROM graph_Edge WHERE FromId IN (SELECT value FROM json_each(?)) AND ToId IN (SELECT value FROM json_each(?))")
      .all(ids, ids)
      .map((r) => ({ id: Number(r.Id), kind: String(r.Kind) }));
    const instants = db
      .prepare("SELECT DISTINCT At FROM log_Change WHERE (Entity = 'graph-node' AND EntityId IN (SELECT value FROM json_each(?))) OR (Entity = 'graph-edge' AND EntityId IN (SELECT value FROM json_each(?))) ORDER BY At")
      .all(ids, JSON.stringify(edges.map((e) => e.id)))
      .map((r) => Number(r.At));
    const firstAt: Record<string, number> = {};
    for (const e of edges) {
      const row = db.prepare("SELECT min(At) AS At FROM log_Change WHERE Entity = 'graph-edge' AND EntityId = ?").get(e.id);
      firstAt[e.kind] = Number(row?.At);
    }
    return { instants, firstAt };
  } finally {
    db.close();
  }
}

function moment(ms: number, seconds: boolean): Promise<string> {
  return page.evaluate(
    ([ms, seconds]) => {
      const d = new Date(ms);
      const p = (n: number) => String(n).padStart(2, "0");
      return `${p(d.getDate())}.${p(d.getMonth() + 1)}.${d.getFullYear()} ${p(d.getHours())}:${p(d.getMinutes())}${seconds ? `:${p(d.getSeconds())}` : ""}`;
    },
    [ms, seconds] as const,
  );
}

function seedPathProject(): string {
  const cwd = join(readState().root, "repo-GP");
  const projects = aghub(["projects", "--json"]).json as { projects?: { key: string }[] } | undefined;
  if ((projects?.projects ?? []).some((p) => p.key === "GP")) return cwd;
  seedProject("GP", "Graph path");
  // `aghub add`, not seedTasks: the numbers must be GP-1..3
  const ids = ["Path start", "Path middle", "Path end"].map((title) => addTask(cwd, title));
  expect(ids).toEqual(["GP-1", "GP-2", "GP-3"]);
  for (const [a, b] of [
    ["GP-1", "GP-2"],
    ["GP-2", "GP-3"],
  ]) {
    const r = aghub(["link", a!, "blocks", b!], { cwd });
    expect(r.code, r.stdout + r.stderr).toBe(0);
  }
  return cwd;
}

test("counts at depth 1-3", async ({}, info) => {
  const cli = aghub(["graph", "show", small, "--hops", "1", "--limit", "200", "--json"]);
  expect(cli.code, cli.stdout + cli.stderr).toBe(0);
  const neighbours = ((cli.json as { neighbors?: unknown[] } | undefined)?.neighbors ?? []).length;
  expect(neighbours).toBe(5);

  const expected = { 1: 1 + neighbours, 2: 10, 3: 13 } as const;
  for (const depth of [1, 2, 3] as const) {
    await openGraph({ focus: small, depth: String(depth) });
    await expectCounts(expected[depth]);
  }
  const facts = Number(await typeRow("fact").getAttribute("data-count"));
  expect(facts).toBe(3);
  await typeRow("fact").uncheck();
  await expect(typeRow("fact")).not.toBeChecked();
  await expect(page.locator(".ah-graph__row", { has: typeRow("fact") }).locator(".ah-graph__row-count")).toHaveText(String(facts));
  await expectCounts(expected[3] - facts);
  expect(await layoutProblems(page)).toEqual([]);
  expectNoProblems();
  await shotThemes(page, info, "graph-depth-counts");
});

test("path between two tasks", async ({}, info) => {
  seedPathProject();
  await expect.poll(async () => (await walkEdges("task:GP-2"))?.filter((e) => e.kind === "blocks").length ?? 0, { timeout: 5_000 }).toBe(2);
  await openGraph({ focus: "task:GP-1", mode: "p", to: "task:GP-3" });
  await expect(page.locator("[data-path-step]")).toHaveCount(3);
  expect(await page.locator("[data-path-step]").evaluateAll((els) => els.map((el) => el.getAttribute("data-path-step")))).toEqual(["task:GP-1", "task:GP-2", "task:GP-3"]);
  const tops = await page.locator(".ah-diagram [data-node]").evaluateAll((els) => [...new Set(els.map((el) => (el as HTMLElement).offsetTop))]);
  expect(tops).toHaveLength(1);
  expect(await layoutProblems(page)).toEqual([]);
  expectNoProblems();
  await shotThemes(page, info, "graph-path");
});

test("at 1920x830: names, never raw paths; no island scrolls sideways; the picture in the canvas's middle", async ({}, info) => {
  test.skip(info.project.name !== "1920x1080", "the 830 px case, once");
  await page.setViewportSize({ width: 1920, height: 830 });
  const sideways = () => page.evaluate(() => Array.from(document.querySelectorAll(".ah-island__body")).filter((el) => el.scrollWidth > el.clientWidth + 1).length);
  const squeezed = (root: string) => page.locator(`${root} .ah-links__title`).evaluateAll((els) => els.filter((el) => el.getBoundingClientRect().width < 24).length);

  await openGraph({ focus: hub });
  expect(await page.evaluate(() => [innerWidth, innerHeight])).toEqual([1920, 830]);
  await expect(page.locator(".ah-graph__links .ah-links__row").first()).toBeVisible();
  expect(await squeezed(".ah-graph__links")).toBe(0);
  expect(await sideways()).toBe(0);
  const room = await page.evaluate(() => {
    const c = document.querySelector("[data-graph-canvas]")!.getBoundingClientRect();
    const d = document.querySelector(".ah-diagram")!.getBoundingClientRect();
    return { left: d.left - c.left, right: c.right - d.right };
  });
  if (room.left + room.right > 40) expect(Math.abs(room.left - room.right)).toBeLessThanOrEqual(2);
  await expect(page.locator(".ah-node--current .ah-node__open")).toBeHidden();
  await shotThemes(page, info, "graph-focus-830");

  const search = page.locator("[data-graph-search]").getByRole("searchbox");
  await search.fill("small.md");
  await expect(page.locator("[data-graph-search] [data-result]").first()).toBeVisible();
  expect(await page.locator("[data-graph-search] [data-result] .ah-links__title").first().textContent()).not.toContain("/seed/");
  expect(await squeezed("[data-graph-search]")).toBe(0);
  expect(await sideways()).toBe(0);
  await shot(page, info, "graph-search-830-dark");

  await page.goto(url(`/graph?${q({ focus: hub, mode: "p" })}`));
  const toolbar = page.locator(".ah-graph__toolbar");
  await expect(toolbar).toContainText("Seed hub");
  await expect(toolbar).not.toContainText("doc:/seed/");
  await shot(page, info, "graph-path-830-dark");
  seedPathProject();
  await expect.poll(async () => (await walkEdges("task:GP-2"))?.filter((e) => e.kind === "blocks").length ?? 0, { timeout: 5_000 }).toBe(2);
  await page.goto(url(`/graph?${q({ focus: "task:GP-1", mode: "p" })}`));
  await page.locator("[data-path-to]").click();
  const to = page.getByRole("dialog").getByRole("searchbox");
  await to.fill("GP-3");
  const end = page.getByRole("dialog").locator("[data-result]").first();
  await expect(end).toBeVisible();
  expect(await page.getByRole("dialog").evaluate((d) => Array.from(d.querySelectorAll("[data-result]")).every((r) => r.getBoundingClientRect().right <= d.getBoundingClientRect().right + 1))).toBe(true);
  await shot(page, info, "graph-path-to-830-dark");
  await end.click();
  await expect(page.locator("[data-path-step]").first()).toBeVisible();
  const inset = await page
    .locator("[data-path-step]")
    .first()
    .evaluate((el) => {
      const island = el.closest(".ah-island")!.getBoundingClientRect();
      const title = el.querySelector(".ah-links__title")!.getBoundingClientRect();
      return title.left - island.left;
    });
  expect(inset).toBeGreaterThanOrEqual(12);
  await shotThemes(page, info, "graph-path-result-830");

  await openGraph({ focus: "task:GP-1", mode: "i", depth: "2" }, false);
  expect(await sideways()).toBe(0);
  await shot(page, info, "graph-impact-830-dark");
});

test("impact", async ({}, info) => {
  seedPathProject();
  await expect.poll(async () => (await walkEdges("task:GP-2"))?.length ?? 0, { timeout: 5_000 }).toBe(2);
  await openGraph({ focus: "task:GP-1", mode: "i", depth: "2" });
  const [a, m, b] = [await xOf("task:GP-1"), await xOf("task:GP-2"), await xOf("task:GP-3")];
  const columns = [...new Set(await page.locator(".ah-diagram [data-node]").evaluateAll((els) => els.map((el) => (el as HTMLElement).offsetLeft)))].sort((x, y) => x - y);
  expect([columns.indexOf(a), columns.indexOf(m), columns.indexOf(b)]).toEqual([0, 1, 2]);
  expect(await layoutProblems(page)).toEqual([]);
  expectNoProblems();
  await shotThemes(page, info, "graph-impact");
});

test("piles and no overlap", async ({}, info) => {
  await openGraph({ focus: hub });
  await expect(page.locator('[data-footer="graph.footer.nodesInPiles"]')).toHaveText("401 nodes in 8 piles");
  const piles = page.locator('.ah-diagram [data-node^="pile:"]');
  await expect(piles).toHaveCount(8);
  const piled = (await piles.evaluateAll((els) => els.map((el) => Number(el.getAttribute("data-count"))))).reduce((s, n) => s + n, 0);
  const drawn = await page.locator(".ah-diagram [data-node]:not([data-count])").count();
  expect(drawn + piled).toBe(401);
  await expectCounts(401);
  expect(await layoutProblems(page)).toEqual([]);
  expectNoProblems();
  await shotThemes(page, info, "graph-piles");
});

test("opened pile", async ({}, info) => {
  await openGraph({ focus: hub });
  const pile = page.locator('.ah-diagram [data-node="pile:1:rule"]');
  await pile.click();
  await expect(pile).toHaveAttribute("aria-pressed", "true");
  await page.keyboard.press("Enter");
  await expect(page).toHaveURL(/[?&]open=pile%3A1%3Arule%3A12(&|$)/);
  await expect(page.locator('.ah-diagram [data-group="pile:1:rule"]')).toBeVisible();
  await expect(page.locator('.ah-diagram [data-node^="rule:"]')).toHaveCount(12);
  await expect(page.locator('.ah-diagram [data-node="more:1:rule"] .ah-node__title')).toHaveText("+38 more");
  await expectCounts(401);
  expect(await layoutProblems(page)).toEqual([]);
  expectNoProblems();
  await shotThemes(page, info, "graph-pile-opened");
});

test("opened pile at depth 2: the focus clear of the overlays, the pile in the inspector, the column to the edge", async ({}, info) => {
  await openGraph({ focus: hub, depth: "2" });
  const pile = page.locator('.ah-diagram [data-node="pile:1:rule"]');
  await pile.click();
  await expect(pile).toHaveAttribute("aria-pressed", "true");
  const inspector = page.getByRole("region", { name: "Inspector" });
  await expect(inspector).toContainText("rule");
  await page.keyboard.press("Enter");
  await expect(page.locator('.ah-diagram [data-group="pile:1:rule"]')).toBeVisible();
  await expect(inspector).toContainText("rule");
  await expect(inspector).not.toContainText("Reading the node");
  expect(await layoutProblems(page)).toEqual([]);
  const right = await inspector.evaluate((el) => el.getBoundingClientRect().right);
  const width = page.viewportSize()?.width ?? 0;
  const stripe = await page.locator("[data-right-stripe]").evaluate((el) => el.getBoundingClientRect());
  expect(stripe.right, `stripe right edge ${stripe.right} of ${width}`).toBeGreaterThan(width - 1);
  expect(right, `inspector right edge ${right}, stripe from ${stripe.left}`).toBeGreaterThan(stripe.left - 16);
  expectNoProblems();
  await shotThemes(page, info, "graph-pile-opened-depth-2");
});

test("as-of", async ({}, info) => {
  const cwd = seedPathProject();
  const a = addTask(cwd, `As-of start ${info.project.name}`);
  const b = addTask(cwd, `As-of end ${info.project.name}`);
  expect(aghub(["link", a, "blocks", b], { cwd }).code).toBe(0);
  await expect.poll(async () => (await walkEdges(`task:${a}`))?.length ?? 0, { timeout: 5_000 }).toBe(1);
  // change-log instants are whole milliseconds: take the instant after the first link's and make the newer link later
  // still
  const first = graphLog(a, b).firstAt.blocks as number;
  await expect.poll(() => Date.now()).toBeGreaterThan(first);
  const before = new Date().toISOString();
  await expect.poll(() => Date.now()).toBeGreaterThan(Date.parse(before));
  expect(aghub(["link", a, "relates", b], { cwd }).code).toBe(0);
  await expect.poll(async () => (await walkEdges(`task:${a}`))?.length ?? 0, { timeout: 5_000 }).toBe(2);

  const at = Date.parse(before);
  const log = graphLog(a, b);
  const newer = log.firstAt.relates as number;
  const older = log.firstAt.blocks as number;
  expect(older).toBeLessThan(at);
  expect(newer).toBeGreaterThan(at);
  expect(log.instants.filter((x) => x > at)[0]).toBe(newer);
  expect(log.instants.filter((x) => x < newer).at(-1)).toBe(older);

  await openGraph({ focus: `task:${a}`, asof: before });
  const banner = page.locator("[data-graph-asof]");
  const edges = page.locator('[data-footer="graph.footer.edges"]');
  const lineLabel = page.locator(".ah-diagram [data-label]");
  // the moment shows seconds only when a neighbouring change shares its minute (D16)
  const minute = (ms: number) => Math.floor(ms / 60_000);
  const seconds = minute(older) === minute(at) || minute(newer) === minute(at);
  await expect(banner).toContainText(`Viewing the graph as of ${await moment(at, seconds)} (read-only) · 0 nodes and 1 edge added since, 0 nodes and 0 edges removed`);
  // two edges between the same nodes would draw as one line labelled "2 edges"
  await expect(page.locator(".ah-diagram path[data-edge]")).toHaveCount(1);
  await expect(lineLabel).toHaveText("blocks");
  await expect(edges).toHaveText("1 edge");
  expect(await layoutProblems(page)).toEqual([]);
  expectNoProblems();
  await shotThemes(page, info, "graph-asof");

  const atNow = () => Date.parse(new URL(page.url()).searchParams.get("asof") ?? "");
  await page.getByRole("button", { name: "Next change" }).click();
  await expect.poll(atNow).toBe(newer);
  await expect(lineLabel).toHaveText("2 edges");
  await expect(edges).toHaveText("2 edges");
  await page.getByRole("button", { name: "Previous change" }).click();
  await expect.poll(atNow).toBe(older);
  await expect(lineLabel).toHaveText("blocks");
  await expect(edges).toHaveText("1 edge");

  await banner.getByRole("button", { name: "Back to now" }).click();
  await expect(page).not.toHaveURL(/[?&]asof=/);
  await expect(banner).toHaveCount(0);
  await expect(lineLabel).toHaveText("2 edges");
  await expect(edges).toHaveText("2 edges");
  expectNoProblems();
});

test("selection moves nothing", async ({}, info) => {
  await openGraph({ focus: small, depth: "3" });
  const before = await picture();
  const node = page.locator('.ah-diagram [data-node="rule:seed-rule-1"]');
  await node.click();
  await expect(node).toHaveAttribute("aria-pressed", "true");
  await expect(page).toHaveURL(/[?&]sel=rule%3Aseed-rule-1(&|$)/);
  expect(await picture()).toEqual(before);
  expect(await layoutProblems(page)).toEqual([]);
  expectNoProblems();
  await shotThemes(page, info, "graph-selected");
});

// positive control: every check of layoutProblems() fires on a deliberately broken picture
test("layoutProblems sees a broken picture", async () => {
  await openGraph({ focus: small, depth: "3" });
  expect(await layoutProblems(page)).toEqual([]);
  const broken = await page.evaluate(() => {
    const node = (id: string) => document.querySelector<HTMLElement>(`.ah-diagram [data-node="${id}"]`)!;
    const a = node("rule:seed-rule-1");
    const b = node("skill:seed-skill-1");
    b.style.top = `${a.offsetTop + 10}px`;
    const script = node("script:seed-script-1");
    const hook = node("hook:seed-hook-1");
    hook.style.left = `${script.offsetLeft - 100}px`;
    hook.style.top = `${script.offsetTop}px`;
    const label = document.querySelector<HTMLElement>(".ah-diagram [data-label]")!;
    label.style.fontSize = "10px";
    label.style.width = "4px";
    label.style.overflow = "hidden";
    label.style.left = `${a.offsetLeft}px`;
    label.style.top = `${a.offsetTop}px`;
    return true;
  });
  expect(broken).toBe(true);
  const found = (await layoutProblems(page)).join("\n");
  for (const kind of ["nodes overlap", "label over a node", "label text wider than its plate", "runs through", "px (< 11)"]) expect(found).toContain(kind);
  await page.reload();

  await openGraph({ focus: hub, open: "pile:1:rule:12" });
  await expect(page.locator('.ah-diagram [data-group="pile:1:rule"]')).toBeVisible();
  expect(await layoutProblems(page)).toEqual([]);
  const broken2 = await page.evaluate(() => {
    const diagram = document.querySelector<HTMLElement>(".ah-diagram")!.getBoundingClientRect();
    const labels = Array.from(document.querySelectorAll<HTMLElement>(".ah-diagram [data-label]"));
    if (labels.length < 4) return `only ${labels.length} labels`;
    const [l1, l2, l3, l4] = labels as [HTMLElement, HTMLElement, HTMLElement, HTMLElement];
    const title = document.querySelector<HTMLElement>(".ah-diagram .ah-group__title")!.getBoundingClientRect();
    l1.style.left = `${title.left - diagram.left}px`;
    l1.style.top = `${title.top - diagram.top}px`;
    l2.style.left = l3.style.left;
    l2.style.top = l3.style.top;
    l4.style.left = "-1000px";
    document.querySelector(".ah-diagram path.ah-edge")!.setAttribute("d", "M0 0 C 1 1 2 2 3 3");
    return "broken";
  });
  expect(broken2).toBe("broken");
  const found2 = (await layoutProblems(page)).join("\n");
  for (const kind of ["label over a group title", "labels overlap", "label outside the diagram", "a path this check cannot read"]) expect(found2).toContain(kind);
  await page.reload();
  expectNoProblems();
});

test("no horizontal page scroll", async ({}, info) => {
  for (const focus of [small, hub]) {
    await openGraph({ focus, depth: "3" });
    await expectNoPageScroll(page);
  }
  expectNoProblems();
  await shotThemes(page, info, "graph-big");
});

test("with the search island collapsed nothing in the left column paints past it, an open Waiting island included", async () => {
  await page.setViewportSize({ width: 1440, height: 830 });
  try {
    await openGraph({ focus: small }, false);
    const left = page.locator(".ah-graph__left");
    const islands = left.locator(".ah-island");
    for (let i = 0; i < (await islands.count()); i++) {
      const toggle = islands.nth(i).locator(".ah-island__toggle").first();
      if ((await toggle.count()) > 0 && (await toggle.getAttribute("aria-expanded")) === "false" && !(await islands.nth(i).getAttribute("aria-label"))?.startsWith("Search")) {
        await toggle.click();
        await expect(toggle).toHaveAttribute("aria-expanded", "true");
      }
    }
    await afterTwoFrames(page);
    const r = await left.evaluate((el) => {
      const box = el.getBoundingClientRect();
      const max = parseFloat((el as HTMLElement).style.maxWidth || "0");
      // a point just right of the column, beside each descendant that reaches past it, belongs to something outside the column
      const leaks = [...el.querySelectorAll("*")]
        .map((d) => d.getBoundingClientRect())
        .filter((b) => b.width > 0 && b.right > box.right + 1 && b.top < innerHeight && b.bottom > 0)
        .map((b) => document.elementFromPoint(box.right + 3, Math.max(1, Math.min(innerHeight - 1, (Math.max(b.top, 0) + Math.min(b.bottom, innerHeight)) / 2))))
        .filter((hit) => hit !== null && el.contains(hit)).length;
      return { width: box.width, max, leaks };
    });
    if (r.max > 0) expect(r.width, JSON.stringify(r)).toBeLessThanOrEqual(r.max + 0.5);
    expect(r.leaks, JSON.stringify(r)).toBe(0);
  } finally {
    await page.setViewportSize(test.info().project.use.viewport as { width: number; height: number });
  }
});

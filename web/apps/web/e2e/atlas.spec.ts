import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { mkdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { aghub } from "./aghub";
import { readState } from "./hub";
import { afterTwoFrames, expectNoProblems, newContext, signedIn, url } from "./support";

// The Atlas over the seed of tests/AtlasSeed (two generations of an invented Atlas, including the scenario and commit
// overlay rows). A test that resizes the window restores it.

const views = ["landscape", "project", "dynamic", "deployment", "data-model", "matrix", "decisions", "hooks"] as const;
type View = (typeof views)[number];
const drawnAt: Record<View, string> = {
  landscape: "/atlas/landscape",
  project: "/atlas/project/DM",
  dynamic: "/atlas/dynamic",
  deployment: "/atlas/deployment",
  "data-model": "/atlas/data-model",
  matrix: "/atlas/matrix",
  decisions: "/atlas/decisions",
  hooks: "/atlas/hooks",
};

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
});
test.afterEach(async ({}, info) => {
  await page.setViewportSize(info.project.use.viewport as { width: number; height: number });
  expectNoProblems();
});
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const footer = () => page.locator("[data-atlas-footer]");
const right = () => page.locator(".ah-atlas__right");
const node = (ref: string) => page.locator(`[data-atlas-canvas] [data-node="${ref}"]`).first();
const where = () => page.evaluate(() => location.pathname + location.search);

async function open(path: string) {
  await page.goto(url(path));
  if (/^\/atlas(\?|$)/.test(path)) await expect(page.locator("article.ah-vcard")).toHaveCount(8);
  else await expect(footer()).toBeVisible();
}

/**
 * The footer's number of drawn items and the items the picture holds (a "+N more" stack is counted apart; the matrix
 * counts row headers).
 */
function report() {
  return page.evaluate(() => {
    const text = document.querySelector<HTMLElement>("[data-atlas-footer] .ah-atlas__footer-line")?.innerText ?? "";
    const n = (re: RegExp) => {
      const m = re.exec(text.replace(/[\s,\u00a0\u202f]/g, " "));
      return m ? Number(m[1]) : null;
    };
    const canvas = [...document.querySelectorAll<HTMLElement>("[data-atlas-canvas] .ah-diagram [data-node], [data-atlas-canvas] > [data-node]")];
    const all = canvas.length > 0 ? canvas : [...document.querySelectorAll<HTMLElement>("[data-atlas-canvas] [data-node]")];
    const refs = new Set(all.map((e) => e.dataset.node as string));
    const stacks = new Set(all.filter((e) => e.dataset.count !== undefined).map((e) => e.dataset.node as string));
    const matrix = document.querySelector<HTMLElement>("[data-atlas-matrix]");
    return {
      text,
      said: n(/(\d+) nodes drawn/) ?? n(/(\d+) nodes?\b/),
      drawn: refs.size - stacks.size,
      stacks: stacks.size,
      projects: n(/(\d+) projects/),
      cells: matrix ? matrix.querySelectorAll("[data-cell]").length : 0,
    };
  });
}

/** The page never scrolls sideways; a failure names what sticks out. */
async function expectNoSidewaysScroll(at: string) {
  const d = await page.evaluate(() => {
    const el = document.scrollingElement as HTMLElement;
    const wide = [...document.querySelectorAll<HTMLElement>("body *")]
      .filter((e) => e.getBoundingClientRect().right > window.innerWidth + 0.5 && e.getBoundingClientRect().width > 0)
      .filter((e) => {
        // inside a scroller of its own it does not widen the page
        for (let p = e.parentElement; p && p !== document.body; p = p.parentElement) if (/(auto|scroll|hidden|clip)/.test(getComputedStyle(p).overflowX)) return false;
        return true;
      })
      .slice(0, 6)
      .map((e) => `<${e.tagName.toLowerCase()} class="${e.className}"> right ${Math.round(e.getBoundingClientRect().right)}`);
    return { scrollWidth: el.scrollWidth, clientWidth: el.clientWidth, wide };
  });
  expect(d.scrollWidth, `${at}: the page scrolls sideways (${d.scrollWidth} > ${d.clientWidth}); sticking out: ${d.wide.join("; ")}`).toBeLessThanOrEqual(d.clientWidth);
}

test("the home shows the eight views as cards, in the README's order, each with its counts", async () => {
  await open("/atlas");
  const cards = page.locator("article.ah-vcard");
  await expect(cards).toHaveCount(8);
  expect(await cards.evaluateAll((els) => els.map((e) => (e as HTMLElement).dataset.view))).toEqual([...views]);
  // the seed's landscape, counted by the server
  await expect(page.locator('article.ah-vcard[data-view="landscape"]')).toContainText("73");
  await expect(page.locator('article.ah-vcard[data-view="landscape"]')).toContainText("51");
  await expect(page.locator('article.ah-vcard[data-view="matrix"]')).toContainText("6");
});

for (const view of views) {
  const body = async () => {
    await open("/atlas");
    const title = page.locator(`article.ah-vcard[data-view="${view}"] button.ah-vcard__title`);
    await title.click();
    await expect(right()).toHaveAttribute("data-selected", `card:${view}`);
    await title.click();
    await expect(page).toHaveURL(new RegExp(`/atlas/${view}$`));
    await expect(page.locator(`[role="tab"][data-tab="${view}"]`)).toHaveAttribute("aria-selected", "true");
    await open("/atlas");
    await page.locator(`.ah-atlas__left [role="treeitem"][data-node="${view}"]`).click();
    if (view === "project") {
      await expect(page).toHaveURL(/\/atlas$/);
      await page.locator('.ah-atlas__left [role="treeitem"][data-node^="project:"]').first().click();
      await expect(page).toHaveURL(/\/atlas\/project\/[^/?]+$/);
    } else await expect(page).toHaveURL(new RegExp(`/atlas/${view}$`));
    await open(drawnAt[view]);
    if (view === "matrix") {
      await expect.poll(async () => (await report()).cells).toBeGreaterThan(0);
      const r = await report();
      expect(r.projects, r.text).toBe(6);
      expect(r.cells).toBe((r.projects as number) ** 2);
      expect(await page.locator("[data-atlas-matrix] [data-cell]").first().getAttribute("aria-label")).toBeTruthy();
    } else if (view === "dynamic") {
      await expect(page.locator("[data-atlas-scenario] [data-step]")).not.toHaveCount(0);
      const said = /(\d+) of (\d+) steps?/.exec(await footer().innerText());
      expect(said, await footer().innerText()).not.toBeNull();
      await expect(page.locator("[data-atlas-scenario] [data-step]")).toHaveCount(Number(said![1]));
      expect(Number(said![2])).toBe(30);
    } else {
      await expect.poll(async () => (await report()).drawn).toBeGreaterThan(0);
      const r = await report();
      expect(r.said, r.text).not.toBeNull();
      expect(r.drawn, r.text).toBe(r.said);
    }
  };
  test(`${view}: opens from its home card and from the views tree, draws, and its footer counts what is drawn`, body);
}

test("the project view opened from the home asks for a project: with none in the path it draws nothing, with one it draws that project's context", async () => {
  await open("/atlas/project");
  expect((await report()).drawn).toBe(0);
  await open("/atlas/project/DM");
  await expect(node("system:agents-hub")).toBeVisible();
  await expect(footer()).toContainText("3 containers");
});

test("a deep link with a selection reloads to the same selection, scrolled into view", async () => {
  for (const [path, ref] of [
    ["/atlas/landscape?zoom=near&node=skill:s12", "skill:s12"],
    ["/atlas/hooks?hook=hook:Stop:lint", "hook:Stop:lint"],
  ] as const) {
    for (const how of ["open", "reload"]) {
      if (how === "open") await open(path);
      else await page.reload();
      await expect(right(), `${path} ${how}`).toHaveAttribute("data-selected", `node:${ref}`);
      await expect(node(ref)).toHaveAttribute("aria-pressed", "true");
      expect(await where()).toBe(path);
      await expect
        .poll(
          async () => {
            const box = await node(ref).boundingBox();
            const canvas = await page.locator("[data-atlas-canvas]").boundingBox();
            if (!box || !canvas) return "no box";
            return box.x >= canvas.x - 1 && box.y >= canvas.y - 1 && box.x + box.width <= canvas.x + canvas.width + 1 && box.y + box.height <= canvas.y + canvas.height + 1
              ? "inside"
              : `outside ${JSON.stringify(box)} of ${JSON.stringify(canvas)}`;
          },
          { message: `${path} ${how}: the selected node is inside the canvas viewport` },
        )
        .toBe("inside");
    }
  }
});

test("the level of detail: by the control, by + and -, by Ctrl+wheel over the canvas", async () => {
  // the canvas takes at most one zoom level per 250 ms of wheel, so the page's clock is moved past it
  await page.clock.install();
  await open("/atlas/landscape");
  await expect(footer()).toContainText("far");
  await page.getByRole("button", { name: /^Zoom in/ }).click();
  await expect(page).toHaveURL(/zoom=middle/);
  await page.locator("[data-atlas-canvas]").hover();
  await page.keyboard.press("+");
  await expect(page).toHaveURL(/zoom=near/);
  await page.keyboard.press("+");
  expect(await where()).toBe("/atlas/landscape?zoom=near");
  await page.keyboard.press("-");
  await expect(page).toHaveURL(/zoom=middle/);
  await page.getByRole("button", { name: /^Zoom out/ }).click();
  await expect(page).toHaveURL(/\/atlas\/landscape$/);
  await page.locator("[data-atlas-canvas]").hover();
  await page.keyboard.down("Control");
  await page.mouse.wheel(0, -120);
  await page.keyboard.up("Control");
  await expect(page).toHaveURL(/zoom=middle/);
  await page.clock.fastForward(300);
  await page.keyboard.down("Control");
  await page.mouse.wheel(0, 120);
  await page.keyboard.up("Control");
  await expect(page).toHaveURL(/\/atlas\/landscape$/);
  expect(await page.evaluate(() => window.visualViewport?.scale ?? 1)).toBe(1);
});

test('a stack: a click shows the "+N more" panel, a link to it reloads to it, Enter zooms in', async () => {
  await open("/atlas/landscape");
  const stack = node("stack:kind:skill");
  await expect(stack).toHaveAttribute("data-count", "11");
  await stack.click();
  await expect(page).toHaveURL(/node=stack:kind:skill/);
  const panel = page.locator("[data-stack-panel]");
  await expect(panel).toContainText("+11 more");
  await expect(panel.locator("[data-stack-member]")).toHaveCount(11);
  await page.reload();
  await expect(right()).toHaveAttribute("data-selected", "stack:stack:kind:skill");
  await expect(page.locator("[data-stack-panel]")).toContainText("+11 more");
  expect(await where()).toBe("/atlas/landscape?node=stack:kind:skill");
  await node("stack:kind:skill").focus();
  await page.keyboard.press("Enter");
  await expect(page).toHaveURL(/zoom=middle/);
  await expect(page).not.toHaveURL(/node=/);
  await expect(page.locator("[data-stack-panel]")).toHaveCount(0);
});

test("filters toggle, the footer follows, and a reload keeps them", async () => {
  await open("/atlas/landscape?zoom=near");
  const before = (await report()).said as number;
  const skills = page.locator('[data-filter="nodes"] input[data-kind="skill"]');
  await expect(skills).toBeChecked();
  await skills.click();
  await expect(page).toHaveURL(/hide=skill/);
  await expect(skills).not.toBeChecked();
  await expect.poll(async () => (await report()).said).toBe(before - 14);
  await expect(node("skill:s00")).toHaveCount(0);
  await page.reload();
  await expect(footer()).toBeVisible();
  await expect(page.locator('[data-filter="nodes"] input[data-kind="skill"]')).not.toBeChecked();
  expect(await where()).toBe("/atlas/landscape?zoom=near&hide=skill");
  expect((await report()).drawn).toBe(before - 14);
  await open("/atlas/hooks");
  await page.locator('[data-filter="effects"] input[data-kind="deny"]').click();
  await expect(page).toHaveURL(/effects=-deny/);
  await expect(node("hook:PreToolUse:kettle")).toHaveCount(0);
  await page.reload();
  await expect(page.locator('[data-filter="effects"] input[data-kind="deny"]')).not.toBeChecked();
  await expect(node("hook:PreToolUse:steam")).toBeVisible();
});

test("an unknown or stale selection in the address ends at nothing selected and a clean address, without a history step", async () => {
  for (const [stale, clean] of [
    ["/atlas/landscape?node=skill:no-such-skill", "/atlas/landscape"],
    ["/atlas/landscape?zoom=near&node=stack:kind:skill", "/atlas/landscape?zoom=near"],
    ["/atlas/matrix?row=Gone&col=Gone", "/atlas/matrix"],
    ["/atlas/hooks?hook=skill:s00", "/atlas/hooks"],
    ["/atlas/decisions?step=7", "/atlas/decisions"],
  ] as const) {
    await open("/atlas");
    await page.goto(url(stale));
    await expect.poll(where, { message: stale }).toBe(clean);
    await expect(right()).toContainText("Pick a node to see its source and its connections.");
    await expect(page.locator("[data-atlas-canvas] [data-node][aria-pressed='true']")).toHaveCount(0);
    // replaced, not pushed: Back leaves the view, it does not land on the stale address
    await page.goBack();
    await expect.poll(where, { message: `${stale}: back` }).toBe("/atlas");
  }
});

test("the matrix: the mode switch, a cell selected by its refs, the Cycles chip", async () => {
  await open("/atlas/matrix");
  await expect(page.locator("[data-atlas-matrix]")).toHaveAttribute("data-atlas-matrix", "projects");
  await expect(footer()).toContainText("1 cycle, 3 projects");
  const cell = page.locator('[data-cell][aria-label="App references A"]');
  await cell.click();
  await expect(cell).toHaveAttribute("aria-pressed", "true");
  const at = new URL(page.url());
  expect(at.searchParams.get("row")).toMatch(/^solution-project:.*App\.csproj$/);
  expect(at.searchParams.get("col")).toMatch(/^solution-project:.*A\.csproj$/);
  await expect(page.locator("[data-matrix-selection]")).toContainText("App");
  await page.reload();
  await expect(page.locator('[data-cell][aria-label="App references A"]')).toHaveAttribute("aria-pressed", "true");
  await expect(right()).toHaveAttribute("data-selected", /^cell:/);
  const cycles = page.locator(".ah-chip--btn", { hasText: /cycle/i });
  await cycles.click();
  await expect(page).toHaveURL(/only=cycles/);
  await expect(cycles).toHaveAttribute("aria-pressed", "true");
  await expect(page.locator("[data-atlas-matrix] [data-cell]")).toHaveCount(9);
  await cycles.click();
  await expect(page).not.toHaveURL(/only=/);
  await page.locator('[data-seg="packages"]').click();
  await expect(page).toHaveURL(/\/atlas\/matrix\/packages$/);
  await expect(page.locator("[data-atlas-matrix]")).toHaveAttribute("data-atlas-matrix", "packages");
  await expect(page.locator("[data-atlas-matrix] [data-cell]")).toHaveCount(18);
  await expect(footer()).toContainText("1 version conflict");
  await page.goBack();
  await expect(page.locator("[data-atlas-matrix]")).toHaveAttribute("data-atlas-matrix", "projects");
});

test("dynamic: the scenario picker, steps= and step=, Show more", async () => {
  await open("/atlas/dynamic");
  // the picker, not the diagram (both are labelled "Scenario")
  await page.getByRole("combobox", { name: "Scenario" }).selectOption("push");
  await expect(page).toHaveURL(/\/atlas\/dynamic\/push$/);
  await expect(page.locator("[data-step]")).toHaveCount(20);
  await page.getByRole("button", { name: "Show 10 more" }).click();
  await expect(page).toHaveURL(/steps=30/);
  await expect(page.locator("[data-step]")).toHaveCount(30);
  await page.locator('[data-step="25"]').click();
  await expect(page).toHaveURL(/step=25/);
  await page.reload();
  await expect(right()).toHaveAttribute("data-selected", "step:25");
});

test("as-of: a moment picked, the banner, What changed since marks, Back to now", async () => {
  await open("/atlas/landscape?zoom=near");
  await expect(page.locator("[data-atlas-asof]")).toHaveCount(0);
  await page.getByRole("button", { name: "Previous change" }).click();
  await expect(page).toHaveURL(/asof=\d{4}-\d\d-\d\dT/);
  const banner = page.locator("[data-atlas-asof]");
  await expect(banner).toContainText(/Viewing this view as of \d\d\.\d\d\.\d{4} \d\d:\d\d\. Read-only\./);
  await expect(banner).toContainText("Since then: 2 nodes added, 2 nodes removed, 1 node changed, 1 edge added, 1 edge removed.");
  await expect(node("skill:s13")).toBeVisible();
  await expect(node("skill:fresh")).toHaveCount(0);
  await expect(page.locator("[data-atlas-canvas] [data-diff]")).toHaveCount(0);
  await banner.locator('[data-seg="diff"]').click();
  await expect(page).toHaveURL(/diff=1/);
  await expect(node("skill:fresh")).toHaveAttribute("data-diff", "added");
  await expect(node("skill:s13")).toHaveAttribute("data-diff", "removed");
  await expect(node("hook:PreToolUse:kettle")).toHaveAttribute("data-diff", "changed");
  await expect(node("skill:s00")).not.toHaveAttribute("data-diff", /.+/);
  // the banner's numbers = the marks drawn + the marks held back
  const stage = page.locator("[data-node-marks-drawn]");
  const marks = async (name: string) => Number(await stage.getAttribute(name));
  expect((await marks("data-node-marks-drawn")) + (await marks("data-node-marks-held"))).toBe(5);
  expect((await marks("data-edge-marks-drawn")) + (await marks("data-edge-marks-held"))).toBe(2);
  await node("skill:s13").click();
  await expect(right()).toHaveAttribute("data-selected", "node:skill:s13");
  await expect(right().locator("[data-removed]")).toBeVisible();
  await page.reload();
  await expect(page.locator("[data-atlas-asof]")).toBeVisible();
  await expect(right()).toHaveAttribute("data-selected", "node:skill:s13");
  await page.getByRole("button", { name: "Back to now" }).click();
  await expect(page).not.toHaveURL(/asof=|diff=/);
  await expect(page.locator("[data-atlas-asof]")).toHaveCount(0);
  await expect(node("skill:fresh")).toBeVisible();
});

test("the overlay chips: Tasks at Container level, live, with its read moment; in a view of the past a disabled button that says why; Commits at Component level", async () => {
  await open("/atlas/project/DM/container");
  const tasks = page.locator('[data-overlay="tasks"]');
  await expect(tasks).toHaveText("Tasks · live");
  await expect(page.locator('[data-overlay="commits"]')).toHaveCount(0);
  await tasks.click();
  await expect(page).toHaveURL(/overlay=tasks/);
  await expect(tasks).toHaveAttribute("aria-pressed", "true");
  await expect(tasks).toHaveText(/^Tasks · live, read \d\d\.\d\d\.\d{4} \d\d:\d\d:\d\d · \d+ tasks?$/);
  await expect(page.locator("[data-atlas-canvas] [data-node-tasks]")).toHaveCount(3);
  await expect(page.locator("section.ah-atlas .ah-banner--error")).toHaveCount(0);
  // a past view: the chip stays focusable, cannot be pressed and says why
  await page.getByRole("button", { name: "Previous change" }).click();
  await expect(page).toHaveURL(/asof=/);
  const past = page.locator('[data-overlay="tasks"]');
  await expect(past).toHaveText("Tasks · live only");
  await expect(past).toHaveAttribute("aria-disabled", "true");
  await expect(past).toHaveAccessibleDescription("Tasks are read live from the hub: a view of the past shows none");
  await past.focus();
  await expect(past).toBeFocused();
  const before = await where();
  await page.keyboard.press("Enter");
  await expect(page.locator(".ah-toast__title", { hasText: "Tasks · live only" })).toBeVisible();
  expect(await where()).toBe(before);
  await expect(page.locator("[data-atlas-canvas] [data-node-tasks]")).toHaveCount(0);
  await open("/atlas/project/DM/component/hub");
  const commits = page.locator('[data-overlay="commits"]');
  await expect(page.locator('[data-overlay="tasks"]')).toHaveCount(0);
  await commits.click();
  await expect(page).toHaveURL(/overlay=commits/);
  await expect(commits).toHaveAttribute("aria-pressed", "true");
  await expect(node("module:AgentsHub.Modules.Tasks")).toBeVisible();
});

// the seeded overlay rows lie on files, as the hub writes them; the view assigns them to the declaring component
test("the Commits overlay draws heat on the modules (their components' commits) and on an opened module's components", async () => {
  await open("/atlas/project/DM/component/hub?overlay=commits");
  await expect(node("module:AgentsHub.Modules.Tasks")).toHaveClass(/ah-node--heat-5/);
});

// a path segment with a dot is still a page of the site, not a file
test("a link to an opened module (a dotted path segment) loads", async () => {
  const r = await page.request.get(url("/atlas/project/DM/component/hub/AgentsHub.Modules.Tasks"));
  expect(r.status()).toBe(200);
  await open("/atlas/project/DM/component/hub/AgentsHub.Modules.Tasks");
  await expect(node("component:AgentsHub.Modules.Tasks.TaskService")).toBeVisible();
});

test("an opened module is reached by clicks (its address is written), and Backspace goes up one step at a time", async () => {
  await open("/atlas/project/DM/container");
  const hub = node("container:hub");
  await hub.click();
  await expect(right()).toHaveAttribute("data-selected", "node:container:hub");
  await hub.click();
  await expect(page).toHaveURL(/\/atlas\/project\/DM\/component\/hub$/);
  const module = node("module:AgentsHub.Modules.Tasks");
  await module.click();
  await expect(right()).toHaveAttribute("data-selected", "node:module:AgentsHub.Modules.Tasks");
  await module.click();
  await expect(page).toHaveURL(/\/atlas\/project\/DM\/component\/hub\/AgentsHub\.Modules\.Tasks$/);
  await expect(node("component:AgentsHub.Modules.Tasks.TaskService")).toBeVisible();
  await expect(node("component:AgentsHub.Modules.Tasks.TaskStore")).toBeVisible();
  await page.locator("[data-atlas-canvas]").hover();
  for (const up of ["/atlas/project/DM/component/hub", "/atlas/project/DM/component", "/atlas/project/DM", "/atlas/project", "/atlas"]) {
    await page.keyboard.press("Backspace");
    await expect.poll(where, { message: `Backspace to ${up}` }).toBe(up);
  }
});

test("the inspector is an overlay at 1280 px: it opens over the picture for a selection, and is gone with it", async () => {
  await page.setViewportSize({ width: 1280, height: 800 });
  await open("/atlas/landscape?zoom=near");
  await expect(right()).toHaveCount(0);
  await node("skill:s01").click();
  await expect(right()).toBeVisible();
  await expect(right()).toHaveClass(/ah-overlay/);
  await expect(right()).toContainText("s01");
  const [panel, island] = [await right().boundingBox(), await page.locator("section.ah-atlas").boundingBox()];
  expect(panel && island && panel.x < island.x + island.width && panel.x + panel.width <= 1280).toBe(true);
  await expectNoSidewaysScroll("1280 px, the inspector open");
});

const at720 = ["/atlas", ...views.map((v) => drawnAt[v]), "/atlas/landscape?zoom=near&node=skill:s05", "/atlas/matrix/packages", "/atlas/project/DM/container?overlay=tasks"];

// The shell's top bar does not fit at 720 px, so every screen scrolls sideways; the Atlas's own islands fit (next test).
test.fixme("at 720 px no view scrolls the page sideways", async () => {
  await page.setViewportSize({ width: 720, height: 800 });
  for (const at of at720) {
    await open(at);
    await afterTwoFrames(page);
    await expectNoSidewaysScroll(at);
  }
});

test("at 720 px nothing of the Atlas sticks out of the window on any view: what scrolls the page sideways is the shell's top bar, as on Tasks", async () => {
  await page.setViewportSize({ width: 720, height: 800 });
  const width = () => page.evaluate(() => (document.scrollingElement as HTMLElement).scrollWidth);
  await page.goto(url("/tasks"));
  await expect(page.getByRole("grid")).toBeVisible();
  const tasks = await width();
  for (const at of at720) {
    // wait for the view, then for its measured layout to settle
    await open(at);
    await afterTwoFrames(page);
    const out = await page.evaluate(() =>
      [...document.querySelectorAll<HTMLElement>("section.ah-atlas, section.ah-atlas *, .ah-atlas__left, .ah-atlas__left *, .ah-atlas__right, .ah-atlas__right *")]
        .filter((e) => e.getBoundingClientRect().width > 0 && e.getBoundingClientRect().right > window.innerWidth + 0.5)
        .filter((e) => {
          // inside a scroller of its own it does not widen the page
          for (let p = e.parentElement; p && p !== document.body; p = p.parentElement) if (/(auto|scroll|hidden|clip)/.test(getComputedStyle(p).overflowX)) return false;
          return true;
        })
        .slice(0, 6)
        .map((e) => `<${e.tagName.toLowerCase()} class="${e.className}"> right ${Math.round(e.getBoundingClientRect().right)}`),
    );
    expect(out, `${at}: parts of the Atlas past the window's 720 px`).toEqual([]);
    // the Atlas adds nothing to what the shell already scrolls by
    expect(await width(), `${at}: the page is no wider than on Tasks (${tasks})`).toBeLessThanOrEqual(tasks);
  }
});

test("keyboard: G then a view's key opens it, Tab reaches the canvas, the arrows move and select there, Escape clears, the views tree answers the keys", async () => {
  await open("/atlas");
  await page.locator("section.ah-atlas").click({ position: { x: 5, y: 5 } });
  await page.keyboard.press("g");
  await page.keyboard.press("l");
  await expect(page).toHaveURL(/\/atlas\/landscape$/);
  await expect(footer()).toBeVisible();
  await page.evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
  let reached = false;
  for (let i = 0; i < 80 && !reached; i++) {
    await page.keyboard.press("Tab");
    reached = await page.evaluate(() => document.activeElement?.closest("[data-atlas-canvas]") !== null && document.activeElement?.closest("[data-atlas-canvas]") !== undefined);
  }
  expect(reached, "Tab reaches the canvas within 80 stops").toBe(true);
  const focused = await page.evaluate(() => (document.activeElement as HTMLElement).dataset.node ?? "");
  expect(focused).not.toBe("");
  let next = focused;
  for (const key of ["ArrowRight", "ArrowDown", "ArrowLeft", "ArrowUp"]) {
    if (next !== focused) break;
    await page.keyboard.press(key);
    next = await page.evaluate(() => (document.activeElement as HTMLElement).dataset.node ?? "");
  }
  expect(next).not.toBe("");
  expect(next, "an arrow key moves the focus to another node").not.toBe(focused);
  await expect(right()).toHaveAttribute("data-selected", next.startsWith("stack:") ? `stack:${next}` : `node:${next}`);
  await expect(page).toHaveURL(/node=/);
  await page.keyboard.press("Escape");
  await expect(right()).toHaveAttribute("data-selected", "");
  await expect(page).not.toHaveURL(/node=/);
  await page.locator('.ah-atlas__left [role="treeitem"][data-node="landscape"]').focus();
  await page.keyboard.press("ArrowDown");
  await expect(page.locator('.ah-atlas__left [role="treeitem"][data-node="project"]')).toHaveAttribute("aria-selected", "true");
  await expect(page).toHaveURL(/\/atlas\/landscape$/);
  await page.keyboard.press("ArrowDown");
  await expect(page).toHaveURL(/\/atlas\/project\/[^/?]+$/);
  await page.locator("section.ah-atlas").click({ position: { x: 5, y: 5 } });
  await page.keyboard.press("g");
  await page.keyboard.press("a");
  await expect.poll(where).toBe("/atlas");
  await page.keyboard.press("/");
  await expect(page.locator("[data-atlas-search] input")).toBeFocused();
});

test("keyboard: the matrix's cells are operable without a mouse - Tab reaches a cell, the arrows move between cells, Enter selects", async () => {
  await open("/atlas/matrix");
  const cell = page.locator('[data-cell][aria-label="App references A"]');
  await cell.focus();
  await page.keyboard.press("Enter");
  await expect(cell).toHaveAttribute("aria-pressed", "true");
  await expect(page).toHaveURL(/row=.*col=/);
  const at = await cell.getAttribute("data-cell");
  await page.keyboard.press("ArrowRight");
  const moved = await page.evaluate(() => (document.activeElement as HTMLElement).dataset.cell ?? "");
  expect(moved, "ArrowRight moves the focus to the next cell of the row").not.toBe(at);
  expect(moved).not.toBe("");
});

test("the read-only agent session opens an Atlas view and draws it", async ({ browser }, info) => {
  const minted = aghub(["site", "signin-link", "--minutes", "30"]);
  test.skip(minted.code !== 0 && /only the owner/.test(minted.stderr), "minting is the elevated owner's: run the smoke from an elevated terminal");
  expect(minted.code, minted.stderr).toBe(0);
  const link = /^(http:\/\/localhost:\d+\/signin-link\?token=[A-Za-z0-9_-]{43})$/m.exec(minted.stdout)?.[1];
  expect(link, minted.stdout).toBeTruthy();
  const agent = await newContext(browser, info);
  try {
    const p = await agent.newPage();
    await p.goto(`${link}&next=/atlas/landscape`);
    await expect(p).toHaveURL(/\/atlas\/landscape$/);
    await expect(p.locator('[data-toolbar="read-only"]')).toHaveText(/^Read-only until \d\d:\d\d$/);
    await expect(p.locator("[data-atlas-footer]")).toContainText("73 nodes");
    await expect(p.locator('[data-atlas-canvas] [data-node="stack:kind:skill"]')).toBeVisible();
    // reading writes nothing: the selection lives in the address
    await p.locator('[data-atlas-canvas] [data-node="agent:barista"]').click();
    await expect(p.locator(".ah-atlas__right")).toHaveAttribute("data-selected", "node:agent:barista");
    // P and L are write keys only on screens that write with them, so the G chords reach the Atlas
    await p.locator("section.ah-atlas").click({ position: { x: 5, y: 5 } });
    await p.keyboard.press("g");
    await p.keyboard.press("p");
    await expect(p).toHaveURL(/\/atlas\/project(\/[^/?]+)?$/);
    await p.keyboard.press("g");
    await p.keyboard.press("l");
    await expect(p).toHaveURL(/\/atlas\/landscape$/);
    await expect(p.locator(".ah-toast__title", { hasText: "Read-only session." })).toHaveCount(0);
  } finally {
    await agent.close();
  }
});

test("the Atlas keys act off the canvas: + steps the level and Backspace goes up with the focus in the left column", async () => {
  await open("/atlas/landscape");
  await page.locator(".ah-atlas__left button, .ah-atlas__left [tabindex='0']").first().focus();
  expect(await page.evaluate(() => document.activeElement !== document.body && document.activeElement?.closest("[data-atlas-stage]") === null)).toBe(true);
  await page.keyboard.press("+");
  await expect.poll(where).toBe("/atlas/landscape?zoom=middle");
  await page.keyboard.press("-");
  await expect.poll(where).toBe("/atlas/landscape");
  await page.keyboard.press("Backspace");
  await expect.poll(where).toBe("/atlas");
});

test("shots of every view for the design comparison (ATLAS_SHOTS_DIR; 1920x1080 and 720 px)", async ({}, info) => {
  const dir = process.env.ATLAS_SHOTS_DIR;
  test.skip(!dir || info.project.name !== "1920x1080", "the shots are taken on the 1920x1080 project when ATLAS_SHOTS_DIR names a folder");
  mkdirSync(dir as string, { recursive: true });
  // the seed keys a decision by its repository's path
  const demoRepo = join(readState().root, "repo-DM").replaceAll("\\", "/");
  const shots: [string, string][] = [
    ["home", "/atlas"],
    ["landscape-far", "/atlas/landscape"],
    ["landscape-near", "/atlas/landscape?zoom=near"],
    ["landscape-stack", "/atlas/landscape?node=stack:kind:skill"],
    ["landscape-selected", "/atlas/landscape?zoom=near&node=skill:s05"],
    ["project-context", "/atlas/project/DM"],
    ["project-container", "/atlas/project/DM/container"],
    ["project-container-tasks", "/atlas/project/DM/container?overlay=tasks"],
    ["project-component", "/atlas/project/DM/component/hub"],
    ["dynamic", "/atlas/dynamic"],
    ["deployment", "/atlas/deployment"],
    ["data-model", "/atlas/data-model"],
    ["data-model-module", "/atlas/data-model/Tasks"],
    ["matrix", "/atlas/matrix"],
    ["matrix-packages", "/atlas/matrix/packages"],
    ["decisions", "/atlas/decisions"],
    ["hooks", "/atlas/hooks"],
    ["hooks-selected", "/atlas/hooks?hook=hook:PreToolUse:kettle"],
    ["data-model-wide", "/atlas/data-model/Tasks?table=table:cafe@ubt_Event"],
    ["deployment-setting", "/atlas/deployment?node=service:AgentsHubIndexer"],
    ["nothing-to-draw", "/atlas/data-model?hide=table"],
    ["decisions-superseded", `/atlas/decisions?zoom=near&node=${encodeURIComponent(`decision:${demoRepo}@D2`)}`],
  ];
  const chrome = {
    inbox: ".ah-atlas__left > .ah-island",
    views: ".ah-atlas__left > .ah-island ~ .ah-island",
    main: "section.ah-atlas",
    tabs: ".ah-atlas__tabs",
    tab: ".ah-tab--active",
    toolbar: ".ah-atlas__header",
    crumbs: ".ah-atlas__toolbar nav",
    level: ".ah-atlas__toolbar .ah-seg",
    cap: "[data-atlas-cap]",
    asOf: ".ah-atlas__toolbar .ah-btn:not(.ah-btn--icon)",
    canvas: "[data-atlas-canvas]",
    picture: ".ah-atlas__picture",
    legend: ".ah-atlas__legend .ah-legend",
    minimap: ".ah-minimap",
    zoom: ".ah-atlas__corner .ah-zoom",
    footer: "[data-atlas-footer]",
    status: ".ah-atlas__footer-line",
    hints: "[data-footer-hints]",
    inspector: ".ah-atlas__panes .ah-split__pane--first > .ah-island",
    activity: ".ah-atlas__panes .ah-split__pane--second > .ah-island",
    inspectorBody: ".ah-atlas__panes .ah-inspector, .ah-atlas__panes .ah-atlas__part",
    stripe: ".ah-atlas__right > .ah-stripe",
  };
  const boxes: Record<string, unknown> = {};
  for (const [width, height, suffix] of [
    [1920, 1080, ""],
    [720, 800, "-720"],
  ] as const) {
    await page.setViewportSize({ width, height });
    for (const [name, at] of shots) {
      await open(at);
      await afterTwoFrames(page);
      await page.screenshot({ path: join(dir as string, `${name}${suffix}.png`), animations: "disabled" });
      // boxes around the picture (px), for a numeric comparison
      boxes[`${name}${suffix}`] = await page.evaluate(
        (parts) =>
          Object.fromEntries(
            Object.entries(parts).map(([part, selector]) => {
              const r = document.querySelector(selector)?.getBoundingClientRect();
              return [part, r && r.width > 0 ? [r.x, r.y, r.width, r.height].map(Math.round) : null];
            }),
          ),
        chrome,
      );
    }
  }
  writeFileSync(join(dir as string, "boxes.json"), JSON.stringify(boxes, null, 1));
  await page.setViewportSize({ width: 1920, height: 1080 });
  await open("/atlas/landscape?zoom=near");
  await page.getByRole("button", { name: "Previous change" }).click();
  await page.locator('[data-atlas-asof] [data-seg="diff"]').click();
  await expect(node("skill:fresh")).toBeVisible();
  await page.screenshot({ path: join(dir as string, "landscape-asof-diff.png"), animations: "disabled" });
});

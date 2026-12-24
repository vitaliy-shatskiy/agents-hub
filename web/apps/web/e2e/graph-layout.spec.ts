import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { join } from "node:path";
import { mkdirSync } from "node:fs";
import { addTask, aghub, seedProject } from "./aghub";
import { readState } from "./hub";
import { afterTwoFrames, expectNoProblems, signedIn, url } from "./support";

// Graph explorer layout at 1920x830: Path labels both ends' lines, and a long selected focus name keeps its mark.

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

const short = { width: 1920, height: 830 };
const q = (params: Record<string, string>) => new URLSearchParams(params).toString();
const shots = process.env.AGHUB_E2E_SHOTS_DIR;

function seedTwoPaths(): void {
  const cwd = join(readState().root, "repo-GL");
  const projects = aghub(["projects", "--json"]).json as { projects?: { key: string }[] } | undefined;
  if ((projects?.projects ?? []).some((p) => p.key === "GL")) return;
  seedProject("GL", "Graph layout");
  const ids = ["Layout start", "Layout over two", "Layout over three", "Layout end", "A task whose long title names the focus of the whole picture"].map((title) => addTask(cwd, title));
  expect(ids).toEqual(["GL-1", "GL-2", "GL-3", "GL-4", "GL-5"]);
  for (const [a, b] of [
    ["GL-1", "GL-2"],
    ["GL-2", "GL-4"],
    ["GL-1", "GL-3"],
    ["GL-3", "GL-4"],
    ["GL-5", "GL-1"],
  ]) {
    const r = aghub(["link", a as string, "blocks", b as string], { cwd });
    expect(r.code, r.stdout + r.stderr).toBe(0);
  }
}

async function dark(on: boolean) {
  await page.locator('[data-stripe="settings"]').click();
  const row = page.getByRole("menuitemradio", { name: on ? "Dark" : "Light", exact: true });
  await row.click();
  await row.click();
  await expect(page.locator("html")).toHaveAttribute("data-theme", on ? "dark" : "light");
}

async function snap(name: string) {
  if (!shots) return;
  mkdirSync(shots, { recursive: true });
  await afterTwoFrames(page);
  await page.screenshot({ path: join(shots, `${name}.png`), animations: "disabled" });
}

test("a Path labels the lines of both ends, the chosen path's steps between", async ({}, info) => {
  test.skip(info.project.name !== "1920x1080", "the 830 px case, once");
  seedTwoPaths();
  await page.setViewportSize(short);
  await expect
    .poll(
      async () => {
        await page.goto(url(`/graph?${q({ focus: "task:GL-1", mode: "p", to: "task:GL-4" })}`));
        await page
          .locator(".ah-diagram [data-node]")
          .nth(3)
          .waitFor({ timeout: 3_000 })
          .catch(() => undefined);
        return page.locator(".ah-diagram [data-node]").count();
      },
      { timeout: 30_000 },
    )
    .toBe(4);
  await expect.poll(() => page.locator(".ah-diagram [data-label]").count()).toBe(4);
  if (shots) {
    await dark(true);
    await snap("graph-path-result-830-dark");
    await dark(false);
  }
});

test("a long focus name, selected, keeps its neutral ring outside the blue", async ({}, info) => {
  test.skip(info.project.name !== "1920x1080", "the 830 px case, once");
  seedTwoPaths();
  await page.setViewportSize(short);
  const focus = page.locator(".ah-diagram .ah-node--current");
  // the seeded tasks reach the graph shortly after the CLI writes them: reopen until the focus is drawn
  await expect
    .poll(
      async () => {
        await page.goto(url(`/graph?${q({ focus: "task:GL-5" })}`));
        return focus.waitFor({ timeout: 3_000 }).then(
          () => true,
          () => false,
        );
      },
      { timeout: 30_000 },
    )
    .toBe(true);
  await focus.click();
  await expect(focus).toHaveClass(/ah-node--selected/);
  const shadow = await focus.evaluate((el) => getComputedStyle(el).boxShadow);
  expect(shadow.split("px 0px 0px").length - 1, shadow).toBeGreaterThanOrEqual(2);
  if (shots) {
    await dark(true);
    await snap("graph-long-focus-selected-830-dark");
    await dark(false);
  }
});

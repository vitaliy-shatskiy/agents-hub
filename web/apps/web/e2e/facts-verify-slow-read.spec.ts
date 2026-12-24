import { join } from "node:path";
import { aghub } from "./aghub";
import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { memoryDirs } from "./memory";
import { opId, persistedId } from "./operations";
import { expectNoProblems, signedIn, url } from "./support";

// Mark verified while the Inspector's read is still out: the old read reaches the page after the mark's answer.
test.describe.configure({ mode: "serial" });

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

const grid = () => page.getByRole("grid", { name: "Facts", exact: true });
const rows = () => grid().locator("tbody tr[data-row]");
const stateCell = (row: ReturnType<typeof rows>) => row.locator("td").first();

/**
 * A new stale fact per run, so a repeat never meets a verified one. Shadow directories refuse writes, so it lives in the
 * flipped org directory.
 */
async function staleFact(): Promise<string> {
  const card = join(memoryDirs().org, "why-how.md");
  const text = `slow read ${test.info().project.name} ${Date.now()}`;
  const added = aghub(["fact", "add", "--card", card, "--type", "project", "--text", text, "--check", "file-contains", "--check-args", JSON.stringify({ path: card, text: "text the card never holds" }), "--force", "--json"]);
  expect(added.code, `${added.stdout}${added.stderr}`).toBe(0);
  await page.goto(url("/facts?project=WK"));
  const row = rows().filter({ hasText: text });
  await expect(row).toHaveCount(1);
  await row.locator("td").nth(1).click();
  await expect(page).toHaveURL(/[?&]fact=F-\d+/);
  const checked = page.waitForResponse(async (r) => r.url().includes("/graphql") && (await r.text()).includes('"runFactCheck"'));
  await page.keyboard.press("c");
  expect(await (await checked).text()).toContain('"holds":false');
  return text;
}

test("a mark a slow Inspector read overtook stays: fresh chip and the Verified time without a reload", async () => {
  const text = await staleFact();
  const inspectorRead = persistedId("query FactInspectorQuery");
  const verify = persistedId("mutation FactListVerifyMutation");
  let markAnswered!: () => void;
  const marked = new Promise<void>((r) => (markAnswered = r));
  page.on("requestfinished", (req) => {
    if (opId(req) === verify) markAnswered();
  });
  let reads = 0;
  await page.route("**/graphql", async (route) => {
    if (opId(route.request()) !== inspectorRead) return route.fallback();
    const answer = await route.fetch();
    reads++;
    await marked;
    await expect(stateCell(rows().filter({ hasText: text }))).toContainText("fresh");
    await route.fulfill({ response: answer });
  });

  await page.goto(url("/facts?project=WK"));
  const row = rows().filter({ hasText: text });
  await expect(stateCell(row)).toContainText("check");
  const id = await row.getAttribute("data-row");
  await row.locator("td").nth(1).click();
  await expect(page).toHaveURL(/[?&]fact=F-\d+/);
  await expect.poll(() => reads).toBe(1);
  await page.evaluate(() => ((window as unknown as { __noReload: boolean }).__noReload = true));
  await page.keyboard.press("m");

  const same = grid().locator(`tbody tr[data-row="${id}"]`);
  const verified = page
    .getByRole("term")
    .filter({ hasText: /^Verified$/ })
    .locator("xpath=following-sibling::dd[1]");
  await expect(verified).toBeVisible();
  await expect(verified).not.toHaveText("never");
  await expect(stateCell(same)).toContainText("fresh");
  await expect(stateCell(same)).not.toContainText("check");
  expect(await page.evaluate(() => (window as unknown as { __noReload?: boolean }).__noReload)).toBe(true);
  // bounded: the first read plus at most two again
  expect(reads).toBeLessThanOrEqual(3);
  await page.unrouteAll({ behavior: "ignoreErrors" });
});

import { join } from "node:path";
import { aghub } from "./aghub";
import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { memoryDirs } from "./memory";
import { opId, persistedId } from "./operations";
import { expectNoProblems, signedIn, url } from "./support";

// Marking a stale organisation fact verified from a project's scope updates the chip and the Inspector without a reload.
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
const stateCell = (row: ReturnType<Page["locator"]>) => row.locator("td").first();
const verifiedTerm = () =>
  page
    .getByRole("complementary", { name: "Details" })
    .getByRole("term")
    .filter({ hasText: /^Verified$/ })
    .locator("xpath=following-sibling::dd[1]");

/** the check must run and fail to make the fact stale; a missing file would not run */
async function staleOrgFact(label: string): Promise<string> {
  const card = join(memoryDirs().org, "why-how.md");
  const text = `verify organisation ${label} ${test.info().project.name} ${Date.now()}`;
  const added = aghub(["fact", "add", "--card", card, "--type", "project", "--text", text, "--check", "file-contains", "--check-args", JSON.stringify({ path: card, text: "text the card never holds" }), "--force", "--json"]);
  expect(added.code, `${added.stdout}${added.stderr}`).toBe(0);
  await page.goto(url("/facts?project=WK"));
  const row = grid().locator("tbody tr[data-row]").filter({ hasText: text });
  await expect(row).toHaveCount(1);
  await row.locator("td").nth(1).click();
  await expect(page).toHaveURL(/[?&]fact=F-\d+/);
  const checked = page.waitForResponse(async (r) => r.url().includes("/graphql") && (await r.text()).includes('"runFactCheck"'));
  await page.keyboard.press("c");
  expect(await (await checked).text()).toContain('"holds":false');
  return text;
}

const marked = () => page.waitForResponse(async (r) => r.url().includes("/graphql") && (await r.text()).includes('"markFactVerified"'));

test("m on a row selected in the list: fresh chip and the Verified time, no reload", async () => {
  const text = await staleOrgFact("list");
  await page.goto(url("/facts?project=WK&stale=1"));
  const row = grid().locator("tbody tr[data-row]").filter({ hasText: text });
  await expect(stateCell(row)).toContainText("check");
  await row.locator("td").nth(1).click();
  await expect(page).toHaveURL(/[?&]fact=F-\d+/);
  await expect(verifiedTerm()).toHaveText("never");
  const answer = marked();
  await page.keyboard.press("m");
  await answer;

  await expect(stateCell(row)).toContainText("fresh");
  await expect(verifiedTerm()).not.toHaveText("never");
});

test("m on the fact's open tab (a second click on the row): the header, the chip and the Verified time, no reload", async () => {
  const text = await staleOrgFact("tab");
  await page.goto(url("/facts?project=WK&stale=1"));
  const row = grid().locator("tbody tr[data-row]").filter({ hasText: text });
  await expect(stateCell(row)).toContainText("check");
  await row.locator("td").nth(1).click();
  await expect(page).toHaveURL(/[?&]fact=F-\d+/);
  const id = new URL(page.url()).searchParams.get("fact") ?? "";
  await row.locator("td").nth(1).click();
  const tab = page.getByRole("region", { name: `Fact ${id}` });
  await expect(tab).toBeVisible();
  await expect(tab).toContainText("never verified");
  const answer = marked();
  await page.keyboard.press("m");
  await answer;

  await expect(tab).not.toContainText("never verified");
  // "needs check" may stay while the fact's last check failed
  await expect(page.getByRole("complementary", { name: "Details" })).toContainText(/^F-\d+fresh/);
  await expect(verifiedTerm()).not.toHaveText("never");
  await page.getByRole("tablist", { name: "Facts tabs" }).getByRole("tab", { name: "Facts", exact: true }).click();
  await expect(stateCell(row)).toContainText("fresh");
});

test("m while the Inspector's read of the organisation fact is still out: the late 'check' never sticks", async () => {
  const text = await staleOrgFact("slow");
  const inspectorRead = persistedId("query FactInspectorQuery");
  const verify = persistedId("mutation FactListVerifyMutation");
  let markAnswered!: () => void;
  const answered = new Promise<void>((r) => (markAnswered = r));
  page.on("requestfinished", (req) => {
    if (opId(req) === verify) markAnswered();
  });
  let reads = 0;
  let landed = false;
  await page.route("**/graphql", async (route) => {
    if (opId(route.request()) !== inspectorRead || reads > 0) return route.fallback();
    // the first read is answered before the mark and delivered after the mark's answer
    reads++;
    const answer = await route.fetch();
    await answered;
    await expect(stateCell(grid().locator("tbody tr[data-row]").filter({ hasText: text }))).toContainText("fresh");
    await route.fulfill({ response: answer });
    landed = true;
  });
  await page.goto(url("/facts?project=WK&stale=1"));
  const row = grid().locator("tbody tr[data-row]").filter({ hasText: text });
  await expect(stateCell(row)).toContainText("check");
  await row.locator("td").nth(1).click();
  await expect(page).toHaveURL(/[?&]fact=F-\d+/);
  await expect.poll(() => reads).toBe(1);
  await page.keyboard.press("m");
  await answered;
  await expect.poll(() => landed).toBe(true);

  await expect(verifiedTerm()).toBeVisible();
  await expect(verifiedTerm()).not.toHaveText("never");
  await expect(stateCell(row)).toContainText("fresh");
  await page.unrouteAll({ behavior: "ignoreErrors" });
});

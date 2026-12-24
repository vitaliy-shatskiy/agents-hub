import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { factCount, factShow, openCardFile, verifiedMs } from "./memory";
import { expectNoPageScroll, expectNoProblems, shotThemes, signedIn, url } from "./support";

// The Facts list counts what the CLI counts, and mark verified, over the seeded memory.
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

async function footerCount(): Promise<number | null> {
  const text = (await grid().locator("tfoot").textContent()) ?? "";
  const own = /\d+ of (\d+) facts?\b/.exec(text);
  if (!own) return null;
  const everywhere = /(\d+) everywhere/.exec(text);
  return Number(own[1]) + (everywhere ? Number(everywhere[1]) : 0);
}

test("count = aghub fact list", async () => {
  await page.goto(url("/facts?project=DM"));
  const all = factCount("DM");
  const stale = factCount("DM", true);
  expect(all).toBeGreaterThan(0);
  expect(stale).toBeGreaterThan(0);
  await expect.poll(footerCount).toBe(all);
  for (let i = 0; i < stale; i++) await expect(stateCell(rows().nth(i))).toContainText("check");
  await expect(stateCell(rows().nth(stale))).not.toContainText("check");

  await page
    .getByRole("toolbar", { name: "Facts filter" })
    .getByRole("button", { name: /^Stale\b/ })
    .click();
  await expect(page).toHaveURL(/[?&]stale=1(&|$)/);
  await expect.poll(footerCount).toBe(stale);
  await expect(rows()).toHaveCount(stale);
  await expectNoPageScroll(page);
  await shotThemes(page, test.info(), "facts-stale");
});

test("mark verified", async () => {
  await page.goto(url("/facts?project=DM"));
  const before = factCount("DM", true);
  expect(before).toBeGreaterThan(0);
  const row = rows().first();
  await expect(stateCell(row)).toContainText("check");
  const id = await row.getAttribute("data-row");
  await row.locator("td").nth(1).click();
  await expect(page).toHaveURL(/[?&]fact=F-\d+/);
  const displayId = new URL(page.url()).searchParams.get("fact")!;
  // a mark on the document and on the row's element: a reload, or a row built again, would lose it
  await page.evaluate(() => ((window as unknown as { __kept: boolean }).__kept = true));
  await row.evaluate((el) => ((el as HTMLElement).dataset.kept = "1"));
  await page.keyboard.press("m");
  const same = grid().locator(`tbody tr[data-row="${id}"]`);
  await expect(stateCell(same)).not.toContainText("check");
  await expect(stateCell(same)).toContainText("fresh");
  expect(await page.evaluate(() => (window as unknown as { __kept?: boolean }).__kept)).toBe(true);
  await expect(same).toHaveAttribute("data-kept", "1");
  expect(await rows().first().getAttribute("data-row")).toBe(id);
  const shown = factShow(displayId, "Personal");
  expect(shown.isStale ?? false).toBe(false);
  const at = verifiedMs(shown);
  expect(at).not.toBeNull();
  expect(Math.abs(Date.now() - at!)).toBeLessThan(60_000);
  expect(factCount("DM", true)).toBe(before - 1);
  await shotThemes(page, test.info(), "facts-verified");
});

test("file-owned facts are read-only", async () => {
  await page.goto(url("/facts?project=DM"));
  await rows().first().locator("td").nth(1).click();
  await expect(page).toHaveURL(/[?&]fact=F-\d+/);
  const displayId = new URL(page.url()).searchParams.get("fact")!;
  await page.goto(url(`/facts/${displayId}?project=DM`));
  const edit = page.locator("header").getByRole("button", { name: /^Edit\b/ });
  await expect(page.getByRole("button", { name: /^Edit\b/ }).last()).toBeDisabled();
  await expect(edit).toBeVisible();
  await expect(edit).toBeDisabled();
  await expect(page.getByText("This directory is still file-owned.", { exact: true })).toBeVisible();
  await expect(edit.locator("xpath=..")).toHaveAttribute("title", /^This directory is still file-owned\. Edit .+\.md\.$/);
  await expectNoPageScroll(page);
  await shotThemes(page, test.info(), "facts-file-owned");
});

test("no horizontal page scroll", async () => {
  await page.goto(url("/facts?project=DM"));
  await expect.poll(footerCount).not.toBeNull();
  await expectNoPageScroll(page);

  await rows().first().locator("td").nth(1).click();
  const displayId = new URL(page.url()).searchParams.get("fact")!;
  await page.goto(url(`/facts/${displayId}?project=DM`));
  await expect(page.locator("header").getByRole("button", { name: /^Edit\b/ })).toBeVisible();
  await expectNoPageScroll(page);

  await page.goto(url("/facts?project=DM"));
  await openCardFile(page, /printer-queue|plain-crlf/);

  await expectNoPageScroll(page);

  await page.goto(url("/facts/directories?project=DM"));
  await expect(page.getByRole("grid", { name: "Memory directories" })).toBeVisible();
  await expectNoPageScroll(page);
  await shotThemes(page, test.info(), "facts-directories");
});

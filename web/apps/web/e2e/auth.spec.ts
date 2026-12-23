import { expect, test, type BrowserContext, type Page, type WebSocket } from "./coverage/fixture";
import { freshLink } from "./hub";
import { statusEveryMs } from "../src/shell/statusEvery";
import { expectConsole, expectNoProblems, newContext, passkeyPage, problems, url } from "./support";

test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;
let link = "";

// the change feed's connection_ack, or a named failure after 15 s
async function ackWithin(feedUp: Promise<void>, what: string): Promise<void> {
  let acked = false;
  void feedUp.then(() => (acked = true));
  await expect.poll(() => acked, { message: `${what}: no connection_ack within 15 s`, timeout: 15_000 }).toBe(true);
}

test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

test("enrol, sign in, see the shell", async ({ browser }, info) => {
  link = await freshLink();
  ({ context, page } = await passkeyPage(browser, info));
  await page.goto(link);
  // the one-time token leaves the address bar and the history entry as soon as the page reads it
  await expect(page).toHaveURL(url("/enroll"));
  await page.getByRole("button", { name: "Register passkey" }).click();
  await expect(page.getByText("Passkey registered")).toBeVisible();
  // wait for the change feed before dropping the cookie: a handshake after clearCookies meets a 401 (a console line)
  let fed: () => void = () => undefined;
  const feedUp = new Promise<void>((resolve) => (fed = resolve));
  const onSocket = (ws: WebSocket) => ws.on("framereceived", (f) => void (String(f.payload).includes('"connection_ack"') && fed()));
  page.on("websocket", onSocket);
  await page.getByRole("button", { name: "Open Agents Hub" }).click();
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
  await expect(page.getByRole("toolbar", { name: "Main toolbar" })).toBeVisible();
  await expect(page.locator("footer.ah-statusbar")).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  // the enrolment page is replaced, not stacked: Back does not return to the link
  expect(await page.evaluate(() => history.length)).toBe(2);
  await ackWithin(feedUp, "the shell's change feed");
  page.off("websocket", onSocket);

  // signed out, the same passkey signs in again and returns to the asking page (D122)
  await context.clearCookies();
  await page.goto(url("/signin?next=%2Ffacts"));
  await page.getByRole("button", { name: "Sign in with passkey" }).click();
  await expect(page).toHaveURL(url("/facts"));
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
  await expect(page.locator('[data-stripe="facts"]')).toHaveAttribute("aria-pressed", "true");
});

test("used link says so", async () => {
  expectConsole(/^Failed to load resource: the server responded with a status of 403\b/);
  await page.goto(link);
  await expect(page.getByText("already used")).toBeVisible();
  await expect(page.locator(".ah-code")).toContainText("aghub site enroll");
  await expect(page.getByRole("button", { name: "Register passkey" })).toHaveCount(0);
});

test("signed out shows sign-in only", async ({ browser }, info) => {
  const fresh = await newContext(browser, info);
  try {
    const p = await fresh.newPage();
    await p.goto(url("/tasks"));
    await expect(p).toHaveURL(url("/signin?next=%2Ftasks"));
    await expect(p.getByRole("button", { name: "Sign in with passkey" })).toBeVisible();
    await expect(p.locator('nav.ah-stripe[aria-label="Tool windows"]')).toHaveCount(0);
    await expect(p.locator("footer.ah-statusbar")).toHaveCount(0);
  } finally {
    await fresh.close();
  }
});

test("session expired keeps the draft", async () => {
  // the feed is up before the cookie goes, or its first handshake meets the hub's 401 (a console line)
  let fed: () => void = () => undefined;
  const feedUp = new Promise<void>((resolve) => (fed = resolve));
  const onSocket = (ws: WebSocket) => ws.on("framereceived", (f) => void (String(f.payload).includes('"connection_ack"') && fed()));
  page.on("websocket", onSocket);
  // move the page's clock to the next status read instead of waiting for it
  await page.clock.install();
  await page.goto(url("/tasks"));
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
  await ackWithin(feedUp, "the tasks page's change feed");
  page.off("websocket", onSocket);
  await page.keyboard.press("Control+K");
  const input = page.getByRole("dialog", { name: "Command palette" }).locator("input");
  await input.fill("draft that must survive");

  await context.clearCookies();
  await page.clock.fastForward(statusEveryMs);
  const banner = page.locator(".ah-winbar");
  await expect(banner).toContainText("Signed out - sign in to save changes", { timeout: 20_000 });
  await expect(input).toHaveValue("draft that must survive");
  await expect(page).toHaveURL(url("/tasks"));

  await page.keyboard.press("Escape");
  await banner.getByRole("button", { name: "Sign in with passkey" }).click();
  await expect(banner).toHaveCount(0);
  await expect(page).toHaveURL(url("/tasks"));
  await page.keyboard.press("Control+K");
  await expect(page.getByRole("dialog", { name: "Command palette" }).locator("input")).toHaveValue("draft that must survive");
  await page.keyboard.press("Escape");
});

test("the page guard sees a CSP violation (positive control)", async () => {
  await page.evaluate(() => document.body.setAttribute("style", "outline: 1px solid"));
  await expect.poll(() => problems.some((p) => p.startsWith("CSP violation"))).toBe(true);
  problems.splice(0);
});

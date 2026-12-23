import { expect, test, type BrowserContext, type CDPSession, type Page } from "./coverage/fixture";
import { aghub } from "./aghub";
import { freshLink } from "./hub";
import { flippedDirs, flippedExit, memoryDirs } from "./memory";
import { enrol, expectNoPageScroll, expectNoProblems, hubDown, newContext, shot, shotThemes, url } from "./support";

// A cancelled switch back changes nothing, and the switch with a passkey, over the seeded memory.
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;
let cdp: CDPSession;
let authenticatorId: string;

test.beforeAll(async ({ browser }, info) => {
  // keeps the CDP session and the authenticator: later steps turn user verification off
  const link = await freshLink();
  context = await newContext(browser, info);
  page = await context.newPage();
  cdp = await context.newCDPSession(page);
  await cdp.send("WebAuthn.enable");
  ({ authenticatorId } = await cdp.send("WebAuthn.addVirtualAuthenticator", {
    options: { protocol: "ctap2", transport: "internal", hasResidentKey: true, hasUserVerification: true, isUserVerified: true },
  }));
  await enrol(page, link);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const grid = () => page.getByRole("grid", { name: "Memory directories" });
const rowOf = (path: string) => grid().locator("tbody tr[data-row]").filter({ hasText: path });
const height = (path: string) => rowOf(path).evaluate((el) => el.getBoundingClientRect().height);

/** Records what `navigator.credentials.get` answers from now on: the name of its rejection, or "resolved". */
async function watchCredentialsGet() {
  await page.evaluate(() => {
    const w = window as unknown as { __gets: string[]; __origGet?: CredentialsContainer["get"] };
    w.__gets = [];
    w.__origGet ??= navigator.credentials.get.bind(navigator.credentials);
    navigator.credentials.get = (o?: CredentialRequestOptions) =>
      w.__origGet!(o).then(
        (c) => (w.__gets.push("resolved"), c),
        (e: unknown) => {
          w.__gets.push(e instanceof DOMException ? e.name : String(e));
          throw e;
        },
      );
  });
}
const gets = () => page.evaluate(() => (window as unknown as { __gets: string[] }).__gets);

async function openDirectories() {
  await page.goto(url("/facts/directories?project=DM"));
  await expect(grid()).toBeVisible();
}

test("switch back cancelled stays switched", async () => {
  const dir = memoryDirs().org;
  expect(flippedExit(dir)).toBe(3);
  await openDirectories();
  await expect(rowOf(dir)).toContainText("switched");
  const listed = flippedDirs();
  expect(listed.map((d) => d.toLowerCase())).toEqual([dir.toLowerCase()]);
  const all = grid().locator("tbody tr[data-row]");
  await expect(all).toHaveCount(Object.keys(memoryDirs()).length);
  const shown = (await all.allTextContents()).filter((text) => /\bswitched\b/.test(text) || text.includes("Switch back"));
  expect(shown).toHaveLength(listed.length);
  for (const d of listed) expect(shown.filter((text) => text.includes(d))).toHaveLength(1);
  await rowOf(dir).getByRole("button", { name: "Switch back" }).click();
  const dialog = page.getByRole("dialog", { name: "Switch org back?" });
  await expect(dialog).toBeVisible();
  await expect(dialog).toContainText("Nothing on disk changes; the files are the truth again");
  const primary = dialog.getByRole("button", { name: "Switch back with passkey" });
  await expect(primary).toBeEnabled();
  await watchCredentialsGet();

  // failing user verification makes the ceremony reject with NotAllowedError
  await cdp.send("WebAuthn.setUserVerified", { authenticatorId, isUserVerified: false });
  await primary.click();
  let way = "setUserVerified(false)";
  let cleared = false;
  try {
    await expect.poll(gets, { timeout: 10_000 }).toEqual(["NotAllowedError"]);
  } catch {
    way = `credential removed (setUserVerified(false) answered ${JSON.stringify(await gets())})`;
    await dialog.getByRole("button", { name: "Cancel" }).click();
    await cdp.send("WebAuthn.clearCredentials", { authenticatorId });
    cleared = true;
    await page.evaluate(() => ((window as unknown as { __gets: string[] }).__gets = []));
    await primary.click();
    await expect.poll(gets, { timeout: 30_000 }).toEqual(["NotAllowedError"]);
  }
  await cdp.send("WebAuthn.setUserVerified", { authenticatorId, isUserVerified: true });
  test.info().annotations.push({ type: "virtual-authenticator", description: way });
  await expect(dialog.getByText("Cancelled. Nothing changed.", { exact: true })).toBeVisible();
  await expect(dialog).toBeVisible();
  expect(flippedExit(dir)).toBe(3);
  await expect(rowOf(dir)).toContainText("switched");
  await expectNoPageScroll(page);
  await shot(page, test.info(), "directories-switch-cancelled");
  await dialog.getByRole("button", { name: "Cancel" }).click();
  await expect(dialog).toBeHidden();
  expect(flippedExit(dir)).toBe(3);
  await shotThemes(page, test.info(), "directories-switch-cancelled-closed");
  // the passkey was removed above and later tests need it: register it again
  if (cleared) {
    // a fresh link restarts the hub, so leave the site first
    await page.goto("about:blank");
    hubDown(true);
    try {
      await enrol(page, await freshLink());
    } finally {
      hubDown(false);
    }
  }
});

test("a work directory before the personal ones warns", async () => {
  const dir = memoryDirs().work;
  await openDirectories();
  await expect(rowOf(memoryDirs().personal)).toContainText(/shadow|ready to switch/);
  const button = rowOf(dir).getByRole("button", { name: "Switch", exact: true });
  await expect(button).toBeEnabled({ timeout: 30_000 });
  await button.click();
  const dialog = page.getByRole("dialog", { name: /^Switch .+\?$/ });
  await expect(dialog.getByRole("button", { name: "Switch with passkey" })).toBeVisible();
  await expect(dialog).toContainText("A personal directory is still in the shadow phase: the expected order switches the personal directories first.");
  await shot(page, test.info(), "directories-work-first");
  await dialog.getByRole("button", { name: "Cancel" }).click();
  await expect(dialog).toBeHidden();
  expect(flippedExit(dir)).toBe(0);
  await shotThemes(page, test.info(), "directories-work-first-after");
});

test("switch with passkey switches", async () => {
  const dir = memoryDirs().work;
  expect(flippedExit(dir)).toBe(0);
  try {
    await openDirectories();
    const button = rowOf(dir).getByRole("button", { name: "Switch", exact: true });
    await expect(button).toBeEnabled({ timeout: 30_000 });
    await expect(rowOf(dir)).toContainText("identical");
    expect(await height(dir)).toBe(44);
    await button.click();
    const dialog = page.getByRole("dialog", { name: /^Switch .+\?$/ });
    for (const step of ["compare byte for byte", "keep the originals in the hub", "mark the directory hub-owned", "write the generated files"]) await expect(dialog).toContainText(step);
    await expect(dialog).toContainText("The files stay as they are; the hub writes them from now on");
    await rowOf(dir).evaluate((el) => {
      const w = window as unknown as { __seen: { h: number; text: string }[]; __observer?: MutationObserver };
      w.__seen = [];
      const note = () => w.__seen.push({ h: el.getBoundingClientRect().height, text: el.textContent ?? "" });
      w.__observer = new MutationObserver(note);
      w.__observer.observe(el, { subtree: true, childList: true, characterData: true, attributes: true });
    });
    await dialog.getByRole("button", { name: "Switch with passkey" }).click();
    await expect(dialog).toBeHidden();
    await expect(rowOf(dir)).toContainText("switched", { timeout: 30_000 });
    const seen = await page.evaluate(() => {
      const w = window as unknown as { __seen: { h: number; text: string }[]; __observer?: MutationObserver };
      w.__observer?.disconnect();
      return w.__seen;
    });
    const steps = [...new Set(seen.flatMap((s) => /step (\d) of 4/.exec(s.text)?.[1] ?? []))];
    expect(seen.length).toBeGreaterThan(0);
    for (const s of seen) expect(s.h).toBe(44);
    // the switch can start before the subscription is up: the row then starts at the current step, and misses none after it
    expect(steps.length).toBeGreaterThan(0);
    expect(steps).toEqual(["1", "2", "3", "4"].slice(-steps.length));
    expect(await height(dir)).toBe(44);
    expect(flippedExit(dir)).toBe(3);
    await expectNoPageScroll(page);
    await shotThemes(page, test.info(), "directories-switched");
  } finally {
    // back to the shadow phase so the other viewport can switch it again (no file is touched)
    if (flippedExit(dir) === 3) aghub(["memory", "unflip", "--dir", dir, "--write"]);
  }
  expect(flippedExit(dir)).toBe(0);
});

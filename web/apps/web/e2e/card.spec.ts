import { expect, test, type BrowserContext, type Locator, type Page } from "./coverage/fixture";
import { addTask, aghub, seedSlice, showTask } from "./aghub";
import { statusEveryMs } from "../src/shell/statusEvery";
import { afterTwoFrames, expectNoProblems, seedWaiting, shot, shotThemes, signedIn, url } from "./support";

// Task card field editing, including across an expired session (D120). Not serial: a failed test does not skip the next
// ones.

let context: BrowserContext;
let page: Page;
let cs = "";
let probeB3 = "";

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
  cs = seedSlice();
  await seedWaiting(page);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

/** A menu row of the kit: the first click selects it, a second acts. */
async function pick(item: Locator) {
  await item.click();
  if (await item.isVisible()) await item.click();
}

const card = (id: string) => page.getByRole("region", { name: `Task ${id}` });
const titleSlot = (id: string) => card(id).getByRole("region", { name: "Title" });

async function openCard(id: string) {
  await page.goto(url(`/tasks/${id}`));
  await expect(card(id)).toBeVisible();
}

async function startTitleEdit(id: string, text: string): Promise<Locator> {
  await titleSlot(id).getByRole("button", { name: "Edit" }).click();
  const input = titleSlot(id).getByLabel("Title", { exact: true });
  await input.fill(text);
  return input;
}

function agentTitle(id: string, title: string, session?: string) {
  const rev = showTask(cs, id).revision;
  const r = aghub(["update", id, "--rev", String(rev), "--title", title], { cwd: cs, agent: "claude", session });
  expect(r.code, r.stderr).toBe(0);
}

async function probeWithSitePriority(name: string): Promise<string> {
  const id = addTask(cs, `probe ${name}`);
  expect(showTask(cs, id).priority).toBe("P2");
  await openCard(id);
  await card(id).locator('[data-card-key="priority"] button').click();
  await pick(page.getByRole("menu").locator("[data-key='P1']"));
  await expect.poll(() => showTask(cs, id).priority).toBe("P1");
  return id;
}

test("priority edit has site provenance", async ({}, info) => {
  probeB3 = await probeWithSitePriority(info.project.name);

  const r = aghub(["history", probeB3, "--json"], { cwd: cs });
  expect(r.code, r.stderr).toBe(0);
  const entries = (r.json as { entries: { agent?: string; session?: string; changes?: unknown[] }[] }).entries;
  const change = entries.find((e) => JSON.stringify(e.changes ?? []).includes("priority"));
  expect(change, r.stdout).toBeDefined();
  expect(JSON.stringify(change!.changes)).toMatch(/P2/);
  expect(JSON.stringify(change!.changes)).toMatch(/P1/);
  expect(change!.agent).toBe("owner");
  expect(change!.session).toMatch(/^site:[0-9a-f]{16}$/);
});

test("concurrent title edit", async ({}, info) => {
  const id = addTask(cs, `probe ${info.project.name}`);
  await openCard(id);
  const mine = `typed by the owner ${info.project.name}`;
  const input = await startTitleEdit(id, mine);

  const session = "1a2b3c4d-1d2e-4c3b-9a8f-1234567890ab-a-session-id-longer-than-any-modal-is-wide";
  agentTitle(id, "changed by agent", session);
  // timed from the moment the CLI write returns: the CLI starts before it are slow on a loaded machine
  const written = Date.now();
  const notice = titleSlot(id).getByText(/^Changed by .+ while you were editing$/);
  await expect(notice).toBeVisible({ timeout: Math.max(1, 2_000 - (Date.now() - written)) });
  for (const name of ["Review", "Keep mine", "Take theirs"]) await expect(titleSlot(id).getByRole("button", { name })).toBeVisible();
  await expect(input).toHaveValue(mine);
  expect(showTask(cs, id).title).toBe("changed by agent");

  await titleSlot(id).getByRole("button", { name: "Review" }).click();
  const dialog = page.getByRole("dialog");
  await expect(dialog).toBeVisible();
  const box = await dialog.evaluate((d) => {
    const modal = d.closest(".ah-dialog")!;
    const body = modal.querySelector(".ah-dialog__body")!;
    const r = modal.getBoundingClientRect();
    return { width: r.width, right: r.right, bottom: r.bottom, resize: getComputedStyle(modal).resize, overflowX: body.scrollWidth - body.clientWidth };
  });
  const view = page.viewportSize()!;
  expect(box.width).toBeGreaterThanOrEqual(900);
  expect(box.right).toBeLessThanOrEqual(view.width);
  expect(box.bottom).toBeLessThanOrEqual(view.height);
  expect(box.resize).toBe("both");
  expect(box.overflowX).toBeLessThanOrEqual(0);
  await page.evaluate(() => {
    const w = window as unknown as { copiedIds: string[] };
    w.copiedIds = [];
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: (s: string) => (w.copiedIds.push(s), Promise.resolve()) } });
  });
  const chip = dialog.getByRole("button", { name: `Session ${session}, idle. Click to copy the id` });
  await expect(chip).toHaveText(/^1a2b3c4d/);
  await shot(page, info, "conflict-desktop");
  await chip.click();
  await expect(chip).toContainText("Copied");
  expect(await chip.evaluate((c) => c.scrollHeight - c.clientHeight)).toBe(0);
  expect(await page.evaluate(() => (window as unknown as { copiedIds: string[] }).copiedIds)).toEqual([session]);
  const wide = page.viewportSize()!;
  await page.setViewportSize({ width: 600, height: 800 });
  try {
    await afterTwoFrames(page);
    const narrow = await dialog.evaluate((d) => {
      const modal = d.closest(".ah-dialog")!;
      const body = modal.querySelector(".ah-dialog__body")!;
      return { right: modal.getBoundingClientRect().right, scroll: body.scrollWidth, client: body.clientWidth };
    });
    expect(narrow.right).toBeLessThanOrEqual(600);
    expect(narrow.scroll).toBe(narrow.client);
    await shot(page, info, "conflict-narrow");
  } finally {
    await page.setViewportSize(wide);
  }
  await dialog.getByRole("button", { name: "Cancel" }).click();
  await expect(dialog).toHaveCount(0);

  await titleSlot(id).getByRole("button", { name: "Keep mine" }).click();
  await expect.poll(() => showTask(cs, id).title).toBe(mine);
});

test("as-of", async ({}, info) => {
  if (!probeB3) probeB3 = await probeWithSitePriority(info.project.name);
  await openCard(probeB3);
  await page.getByRole("tab", { name: "History", exact: true }).click();
  await page.getByRole("button", { name: "View as of this" }).last().click();
  const banner = page.getByText(new RegExp(`^Viewing ${probeB3} as of .+ \\(read-only\\)$`));
  await expect(banner).toBeVisible();
  await expect.soft(banner).toHaveText(new RegExp(`^Viewing ${probeB3} as of \\d{2}\\.\\d{2}\\.\\d{4} \\d{2}:\\d{2} \\(read-only\\)$`));
  await page.getByRole("tab", { name: "Details", exact: true }).click();
  await expect(banner).toBeVisible();
  const then = page.getByRole("region", { name: new RegExp(`^Task ${probeB3} as of `) });
  await expect(then).toBeVisible();
  await expect(then.locator(".ah-priority")).toHaveText(/P2/);

  await then.click({ position: { x: 5, y: 5 } });
  await page.keyboard.press("e");
  // keys are handled in order: the palette opening proves E was handled first
  await page.keyboard.press("Control+K");
  const palette = page.getByRole("dialog", { name: "Command palette" });
  await expect(palette).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(palette).toHaveCount(0);
  await expect(page.locator(".ah-slot--editing")).toHaveCount(0);
  await expect(then.locator("textarea, input")).toHaveCount(0);
  await expect(banner).toBeVisible();
});

test("E opens the title editor in a Cyrillic layout; typed into a field it stays text", async ({}, info) => {
  const id = addTask(cs, `keyboard probe ${info.project.name}`);
  await openCard(id);
  // the Cyrillic layouts type U+0443 on the E key, sent as a real key event. Do not detach the CDP session: that breaks
  // the later passkey sign-in.
  const cdp = await context.newCDPSession(page);
  const pressCyrillicE = async () => {
    await cdp.send("Input.dispatchKeyEvent", { type: "keyDown", key: "у", code: "KeyE", text: "у", unmodifiedText: "у", windowsVirtualKeyCode: 69 });
    await cdp.send("Input.dispatchKeyEvent", { type: "keyUp", key: "у", code: "KeyE", windowsVirtualKeyCode: 69 });
  };
  const note = card(id).getByLabel("Add a note");
  await note.click();
  await pressCyrillicE();
  await expect(note).toHaveValue("у");
  await expect(page.locator(".ah-slot--editing")).toHaveCount(0);
  await note.fill("");
  await card(id).click({ position: { x: 5, y: 5 } });
  await pressCyrillicE();
  await expect(titleSlot(id).getByLabel("Title", { exact: true })).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.locator(".ah-slot--editing")).toHaveCount(0);
});

test("as-of: another version shows it, the one on show again is now", async ({}, info) => {
  const id = addTask(cs, `as-of probe ${info.project.name}`);
  agentTitle(id, "as-of second");
  agentTitle(id, "as-of third");
  await openCard(id);
  await page.getByRole("tab", { name: "History", exact: true }).click();
  const rows = page.locator("li.ah-hist");
  await expect(rows).toHaveCount(3);
  const asof = () => new URL(page.url()).searchParams.get("asof");
  const banner = page.getByText(new RegExp(`^Viewing ${id} as of .+ \\(read-only\\)$`));
  await rows.nth(2).getByRole("button", { name: "View as of this" }).click();
  await expect(rows.nth(2)).toHaveAttribute("aria-current", "true");
  const oldest = asof();
  await rows.nth(1).getByRole("button", { name: "View as of this" }).click();
  await expect(rows.nth(1)).toHaveAttribute("aria-current", "true");
  await expect(rows.nth(2)).not.toHaveAttribute("aria-current", "true");
  expect(asof()).not.toBe(oldest);
  await page.getByRole("tab", { name: "Details", exact: true }).click();
  await expect(page.getByRole("region", { name: new RegExp(`^Task ${id} as of `) }).getByRole("heading", { name: "as-of second" })).toBeVisible();
  await page.getByRole("tab", { name: "History", exact: true }).click();
  await rows.nth(1).getByRole("button", { name: "Viewing this version" }).click();
  await expect(banner).toHaveCount(0);
  expect(asof()).toBeNull();
});

test("expired session plus agent write keeps the draft", async ({}, info) => {
  const id = addTask(cs, `probe expired ${info.project.name}`);
  await openCard(id);
  const draft = `draft while signed out ${info.project.name}`;
  const input = await startTitleEdit(id, draft);

  await context.clearCookies();
  await titleSlot(id).getByRole("button", { name: "Save" }).click();
  const banner = page.locator(".ah-winbar");
  await expect(banner).toContainText("Signed out - sign in to save changes", { timeout: 20_000 });
  agentTitle(id, "changed by agent while signed out");

  await banner.getByRole("button", { name: "Sign in with passkey" }).click();
  await expect(banner).toHaveCount(0);
  await expect(titleSlot(id).getByText(/^Changed by .+ while you were editing$/)).toBeVisible();
  await expect(input).toHaveValue(draft);
  expect(showTask(cs, id).title).toBe("changed by agent while signed out");
});

test("session expired keeps an open editor unsent", async ({}, info) => {
  const id = addTask(cs, `probe unsent ${info.project.name}`);
  // nothing is sent while the editor is open: the shell's next status read meets the 401, so the page's clock is moved
  // to it
  await page.clock.install();
  await openCard(id);
  const draft = `typed before the session ended ${info.project.name}`;
  const input = await startTitleEdit(id, draft);

  await context.clearCookies();
  await page.clock.fastForward(statusEveryMs);
  const banner = page.locator(".ah-winbar");
  await expect(banner).toContainText("Signed out - sign in to save changes", { timeout: 20_000 });
  await expect(input).toHaveValue(draft);
  expect(showTask(cs, id).title).toBe(`probe unsent ${info.project.name}`);

  await banner.getByRole("button", { name: "Sign in with passkey" }).click();
  await expect(banner).toHaveCount(0);
  await expect(input).toHaveValue(draft);
  expect(showTask(cs, id).title).toBe(`probe unsent ${info.project.name}`);
  await titleSlot(id).getByRole("button", { name: "Cancel" }).click();
});

test("the task card opens in the light and the dark theme without a problem", async ({}, info) => {
  await openCard(probeB3 || "DM-1");
  await shotThemes(page, info, "card");
  expectNoProblems();
});

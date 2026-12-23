import { expect, test } from "./coverage/fixture";
import { aghub, seedSlice } from "./aghub";
import { freshLink } from "./hub";
import { enrol, expectConsole, expectNoProblems, gql, newContext, passkeyPage } from "./support";

// A read-only agent sign-in: `aghub site signin-link` prints a one-time link; a browser with no passkey gets a session
// the hub refuses writes from.
test.afterEach(() => expectNoProblems());

test("an agent's link opens the site read-only: the marker shows, a write is refused", async ({ browser }, info) => {
  // the site needs its user before it prints an agent link
  const owner = await passkeyPage(browser, info);
  await enrol(owner.page, await freshLink());
  await owner.context.close();
  seedSlice();

  const minted = aghub(["site", "signin-link", "--minutes", "30"]);
  test.skip(minted.code !== 0 && /only the owner/.test(minted.stderr), "minting is the elevated owner's: run the smoke from an elevated terminal");
  expect(minted.code, minted.stderr).toBe(0);
  const link = /^(http:\/\/localhost:\d+\/signin-link\?token=[A-Za-z0-9_-]{43})$/m.exec(minted.stdout)?.[1];
  expect(link, minted.stdout).toBeTruthy();

  const context = await newContext(browser, info);
  try {
    const page = await context.newPage();
    await page.goto(`${link}&next=/tasks`);
    await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
    await expect(page).toHaveURL(/\/tasks$/);
    await expect(page.getByRole("grid")).toBeVisible();
    await expect(page.locator('[data-toolbar="read-only"]')).toHaveText(/^Read-only until \d\d:\d\d$/);
    await expect(page.getByTitle(/^Agent .+, read-only$/)).toBeVisible();

    await page.keyboard.press("Alt+Insert");
    await expect(page.locator(".ah-toast__title", { hasText: "Read-only session." })).toBeVisible();
    await expect(page.locator(".ah-toast__text")).toHaveText("Nothing was changed: an agent can look, not change.");
    await expect(page.getByRole("dialog", { name: "New task" })).toHaveCount(0);
    // A write that gets past the site is refused by the hub itself. The variables match CreateTaskInput, so the refusal
    // is the read-only one, not a validation error.
    expectConsole(/the server responded with a status of 40[03]/);
    const input = { project: "DM", title: "written by the agent", type: null, priority: "P2", size: null, description: null, labels: null };
    await expect(gql(page, "NewTaskDialogMutation", { input, key: "e2e-agent-write" })).rejects.toThrow(/NewTaskDialogMutation: 40[03] .*"code":"READ_ONLY"/s);
    // the same search finds a seeded task, so an empty result proves nothing was written
    const search = (title: string) => aghub(["find", title, "--all-projects", "--tasks-only"]);
    const control = search("Seed task 001");
    expect(control.code, control.stderr).toBe(0);
    expect(control.stdout).toContain("Seed task 001");
    const found = search("written by the agent");
    expect(found.code, found.stderr).toBe(0);
    expect(found.stdout).not.toContain("written by the agent");

    const again = await context.request.get(link!, { maxRedirects: 0 });
    expect(again.status()).toBe(410);
  } finally {
    await context.close();
  }
});

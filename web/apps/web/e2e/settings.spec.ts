import { expect, test, type BrowserContext, type CDPSession, type Page } from "./coverage/fixture";
import { aghub, seedSlice } from "./aghub";
import { freshLink } from "./hub";
import { emptyHub, enrol, hubDown, expectNoProblems, newContext, seedWaiting, shotThemes, signedIn, url } from "./support";

// Settings > Passkeys and the project tint.
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
  seedSlice();
  await seedWaiting(page);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

test("tint", async () => {
  const projects = aghub(["projects", "--json"]).json as { projects: { key: string; confirmed?: boolean }[] };
  expect(projects.projects.find((p) => p.key === "DM")?.confirmed).toBe(true);
  expect(projects.projects.find((p) => p.key === "UP")?.confirmed ?? false).toBe(false);
  const scope = page.locator('[data-toolbar="scope"]');

  await page.goto(url("/tasks?project=DM"));
  await expect(scope).toHaveClass(/(^|\s)ah-tint(\s|$)/);
  await expect(scope).toHaveClass(/(^|\s)ah-project-1(\s|$)/);
  const node = page
    .getByRole("tree", { name: "Projects and saved views" })
    .getByRole("treeitem", { name: /Demo Project/ })
    .first();
  await expect(node.locator(".ah-swatch.ah-project-1").first()).toBeVisible();

  await page.goto(url("/tasks"));
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
  await expect(scope).not.toHaveClass(/(^|\s)ah-tint(\s|$)/);

  await page.goto(url("/tasks?project=UP"));
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
  await expect(scope).toContainText("unconfirmed");
  await expect(scope).not.toHaveClass(/(^|\s)ah-tint(\s|$)/);
});

test("Appearance: the theme control is as wide as its options", async () => {
  await page.goto(url("/settings/appearance"));
  const seg = page.getByRole("radiogroup", { name: "Theme" });
  await expect(seg).toBeVisible();
  // the kit's SegmentedControl sizes to its segments (README: `block` only fills the width)
  const { width, items } = await seg.evaluate((el) => ({
    width: el.getBoundingClientRect().width,
    items: Array.from(el.children).reduce((sum, c) => sum + c.getBoundingClientRect().width, 0),
  }));
  expect(width - items, `the control is ${Math.round(width)} px for ${Math.round(items)} px of segments`).toBeLessThan(24);
});

async function authenticatorPage(browser: Parameters<typeof newContext>[0], info: Parameters<typeof newContext>[1]) {
  const ctx = await newContext(browser, info);
  const p = await ctx.newPage();
  const cdp = await ctx.newCDPSession(p);
  await cdp.send("WebAuthn.enable");
  const add = async () =>
    (
      await cdp.send("WebAuthn.addVirtualAuthenticator", {
        options: { protocol: "ctap2", transport: "internal", hasResidentKey: true, hasUserVerification: true, isUserVerified: true },
      })
    ).authenticatorId;
  return { ctx, p, cdp, first: await add(), add };
}

/** Chrome holds one internal authenticator: the first is removed so a new one can act as a second device. */
async function secondDevice(cdp: CDPSession, from: string, add: () => Promise<string>) {
  await cdp.send("WebAuthn.removeVirtualAuthenticator", { authenticatorId: from });
  await add();
}

test("passkeys", async ({ browser }, info) => {
  test.setTimeout(240_000);
  // the run's page goes quiet while its hub is swapped out
  await page.goto("about:blank");
  hubDown(true);
  const restore = await emptyHub();
  const { ctx, p, cdp, first, add } = await authenticatorPage(browser, info);
  try {
    await enrol(p, await freshLink());
    await p.goto(url("/settings/passkeys"));
    const table = p.getByRole("grid", { name: "Passkeys" });
    const rows = table.locator("tbody tr[data-row]");
    await expect(rows).toHaveCount(1);
    await expect(p.getByText("1 passkey for 1 hostname").first()).toBeVisible();

    // the only passkey of a host name cannot be removed (D119)
    await rows.first().click();
    const sentence = "Add another passkey for localhost first. To recover without one: aghub site enroll in an elevated session.";
    await expect(p.getByText(sentence).first()).toBeVisible();
    await expect(p.getByRole("button", { name: /^Remove/ })).toBeDisabled();

    // adding needs a step-up with an existing passkey first
    await p.getByRole("button", { name: /^Add a passkey/ }).click();
    const dialog = p.getByRole("dialog", { name: "Add a passkey" });
    await dialog.getByRole("button", { name: "Confirm with passkey" }).click();
    const create = dialog.getByRole("button", { name: "Create passkey" });
    await expect(create).toBeVisible();
    await secondDevice(cdp, first, add);
    await create.click();
    await expect(dialog).toHaveCount(0);
    await expect(rows).toHaveCount(2);

    const added = rows.filter({ hasNotText: "this session" }).last();
    await added.click();
    await p.getByRole("button", { name: /^Remove/ }).click();
    const remove = p.getByRole("dialog", { name: /^Remove / });
    await remove.getByRole("button", { name: "Remove with passkey" }).click();
    await expect(remove).toHaveCount(0);
    await expect(rows).toHaveCount(1);

    // "this session" surviving the security stamp refresh is covered by PasskeyApiTests.ThisSession_SurvivesStampRefresh
    await p.reload();
    await expect(rows).toHaveCount(1);
    await expect(rows.first()).toContainText("this session");
    await shotThemes(p, info, "settings-passkeys");
  } finally {
    await ctx.close();
    await restore();
    hubDown(false);
  }
});

test("the project tint shows in the light and the dark theme without a problem", async ({}, info) => {
  await page.goto(url("/tasks?project=DM"));
  await expect(page.locator('[data-toolbar="scope"]')).toHaveClass(/ah-tint/);
  await shotThemes(page, info, "tint");
  expectNoProblems();
});

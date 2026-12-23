import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { freshLink, readState, startHub, stopHub } from "./hub";
import { opId, persistedId } from "./operations";
import { afterTwoFrames, enrol, expectNoProblems, hubDown, newContext, passkeyPage, shot, url } from "./support";

test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  const link = await freshLink();
  ({ context, page } = await passkeyPage(browser, info));
  await enrol(page, link);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

test("only MVP navigation", async () => {
  const stripe = page.locator('nav.ah-stripe[aria-label="Tool windows"]');
  await expect(stripe.locator("[data-stripe]")).toHaveCount(6);
  const items: [string, string][] = [
    ["tasks", "Tasks"],
    ["facts", "Facts"],
    ["graph", "Graph"],
    ["atlas", "Atlas"],
    ["agents", "Agents"],
    ["settings", "Settings"],
  ];
  for (const [id, name] of items) await expect(stripe.locator(`[data-stripe="${id}"]`)).toHaveAccessibleName(name);
  for (const name of ["Approvals", "Sessions", "Actions", "Stats", "Sync"]) await expect(stripe.getByRole("button", { name })).toHaveCount(0);
  // no controls for features that do not exist
  const bar = page.getByRole("toolbar", { name: "Main toolbar" });
  for (const name of ["Main menu", "Approvals", "Notifications"]) await expect(bar.getByRole("button", { name })).toHaveCount(0);
  await expect(bar.locator('[data-toolbar="menu"], [data-toolbar="approvals"], [data-toolbar="notifications"]')).toHaveCount(0);
  const scope = await bar.getByRole("button", { name: "Pick the project scope" }).boundingBox();
  const edge = await bar.boundingBox();
  expect(scope!.x - edge!.x).toBeLessThanOrEqual(8);

  await stripe.locator('[data-stripe="settings"]').click();
  const menu = page.getByRole("menu");
  await expect(menu.getByRole("menuitemradio")).toHaveCount(3);
  await expect(menu.getByRole("menuitemradio", { name: "Light", exact: true })).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("menu")).toHaveCount(0);
});

test("hover never selects: not in a menu, not in the palette", async () => {
  const before = await page.locator("html").getAttribute("data-theme");
  await page.locator('[data-stripe="settings"]').click();
  const dark = page.getByRole("menuitemradio", { name: "Dark", exact: true });
  await dark.hover();
  await expect(dark).not.toHaveClass(/ah-menu__item--active/);
  await page.keyboard.press("Enter");
  await afterTwoFrames(page);
  expect(await page.locator("html").getAttribute("data-theme")).toBe(before);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("menu")).toHaveCount(0);

  await page.locator('[data-stripe="settings"]').click();
  const light = page.getByRole("menuitemradio", { name: "Light", exact: true });
  await light.click();
  await expect(light).toHaveClass(/ah-menu__item--active/);
  expect(await page.locator("html").getAttribute("data-theme")).toBe(before);
  await dark.hover();
  const fill = (l: typeof dark) => l.evaluate((e) => getComputedStyle(e).backgroundColor);
  // state fills fade over 80 ms: read them once settled
  await expect.poll(() => fill(dark)).not.toBe("rgba(0, 0, 0, 0)");
  expect(await fill(dark)).not.toBe(await fill(light));
  await light.click();
  await expect(page.locator("html")).toHaveAttribute("data-theme", "light");
  await expect(page.getByRole("menu")).toHaveCount(0);

  await page.keyboard.press("Control+K");
  const dialog = page.getByRole("dialog", { name: "Command palette" });
  const rows = dialog.getByRole("menuitem");
  const facts = rows.filter({ hasText: "Facts" });
  await facts.hover();
  await expect(facts).not.toHaveCSS("background-color", await rows.first().evaluate((e) => getComputedStyle(e).backgroundColor));
  await page.keyboard.press("Enter");
  await afterTwoFrames(page);
  await expect(page).toHaveURL(url("/tasks"));
  await expect(dialog).toBeVisible();
  await page.keyboard.press("ArrowDown");
  await expect(dialog.locator("[data-focus-visible]")).toHaveCount(1);
  await page.keyboard.press("Enter");
  await expect(dialog).toHaveCount(0);
  await page.goto(url("/tasks"));
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
});

test("quiet when healthy", async () => {
  const items = page.locator("footer.ah-statusbar .ah-statusbar__item");
  await expect(items).toHaveCount(1);
  await expect(items.first()).toHaveText(/^Backup \d{2}\.\d{2}\.\d{4} \d{2}:\d{2}, verified$/);
});

test("the theme menu switches light and dark, and the sign-in page follows the system theme", async ({ browser }, info) => {
  const gear = page.locator('[data-stripe="settings"]');
  for (const theme of ["Light", "Dark"]) {
    await gear.click();
    const row = page.getByRole("menuitemradio", { name: theme, exact: true });
    await row.click();
    await row.click();
    await expect(page.locator("html")).toHaveAttribute("data-theme", theme.toLowerCase());
    await shot(page, info, `shell-${theme.toLowerCase()}`);
  }
  const fresh = await newContext(browser, info);
  try {
    const p = await fresh.newPage();
    for (const scheme of ["light", "dark"] as const) {
      await p.emulateMedia({ colorScheme: scheme });
      await p.goto(url("/signin"));
      await expect(p.getByRole("button", { name: "Sign in with passkey" })).toBeVisible();
      await shot(p, info, `signin-${scheme}`);
    }
  } finally {
    await fresh.close();
  }
});

test("hub down banner", async () => {
  const banner = page.locator(".ah-winbar");
  const shell = page.locator(".ah-shell");
  await expect(shell).toHaveAttribute("data-edits", "on");
  // let the list's first read answer before the hub stops, or its failure adds a console error this test does not intend
  await expect(page.getByRole("grid", { name: "Tasks", exact: true })).toBeVisible();
  hubDown(true);
  stopHub(readState());
  await expect(banner).toContainText("Hub unreachable", { timeout: 5_000 });
  await expect(shell).toHaveAttribute("data-edits", "off");
  await startHub(readState(), true);
  await expect(banner).toHaveCount(0, { timeout: 20_000 });
  hubDown(false);
  await expect(shell).toHaveAttribute("data-edits", "on");
});

// a read cut by the hub's stop is retried once the hub is back, with no Retry press and no console error
const lists = [
  { name: "Tasks", path: "/tasks", op: "query TaskListQuery", failed: "The tasks could not be read." },
  { name: "Facts", path: "/facts", op: "query FactListQuery", failed: "The facts could not be read." },
];
for (const list of lists) {
  test(`the ${list.name} list whose read the hub's stop cut reads again once the hub is back`, async () => {
    const listRead = persistedId(list.op);
    let reached!: () => void;
    const held = new Promise<void>((r) => (reached = r));
    let release!: () => void;
    const stopped = new Promise<void>((r) => (release = r));
    // release the list's read only after the hub stopped, as a restart would; later reads are held too, so none is cut
    // mid-answer
    let holding = false;
    let out = 0;
    await page.route("**/graphql", async (route) => {
      const mine = opId(route.request()) === listRead;
      if (mine || holding) {
        if (mine) reached();
        holding = true;
        await stopped;
        // a socket left half-closed would fail with another error at random, so refuse explicitly
        return route.abort("connectionrefused");
      }
      out++;
      try {
        await route.fulfill({ response: await route.fetch() });
      } finally {
        out--;
      }
    });
    await page.goto(url(list.path));
    await held;
    await expect.poll(() => out).toBe(0);
    hubDown(true);
    stopHub(readState());
    release();
    await expect(page.getByText(list.failed)).toBeVisible();
    await page.unrouteAll({ behavior: "ignoreErrors" });
    await startHub(readState(), true);
    await expect(page.getByRole("grid", { name: list.name, exact: true })).toBeVisible({ timeout: 20_000 });
    await expect(page.getByText(/^Hub unreachable/)).toHaveCount(0, { timeout: 20_000 });
    hubDown(false);
  });
}

import { expect, type Browser, type BrowserContext, type Page, type TestInfo } from "@playwright/test";
import { copyFileSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync } from "node:fs";
import { join } from "node:path";
import { allowSwap, freshLink, healthy, issueLinks, origin, poolLinks, portUnbound, readState, startHub, stopHub, writeState, type HubState } from "./hub";
import { startSwapped } from "./hub-swap";

/**
 * CSP violations and console errors no test expects. Not counted: 401 lines and, while a test has the hub stopped,
 * refused connections.
 */
export const problems: string[] = [];

const unauthorized = /^Failed to load resource: the server responded with a status of 401\b/;
const refused = /^Failed to load resource: net::ERR_CONNECTION_REFUSED|^WebSocket connection to .* failed/;
// a probe may draw the stopped hub's port as its source and connect to itself, until a start answers (`portUnbound`)
const selfConnect = /^Failed to load resource: net::ERR_INVALID_HTTP_RESPONSE/;
let down = false;

export function hubDown(on: boolean) {
  down = on;
}

export async function guard(context: BrowserContext) {
  await context.addInitScript(() => document.addEventListener("securitypolicyviolation", (e) => console.error(`CSP violation: ${e.violatedDirective} ${e.blockedURI}`)));
  context.on("page", (page) => watch(page));
  for (const page of context.pages()) watch(page);
}

function watch(page: Page) {
  page.on("console", (m) => {
    const text = m.text();
    if (m.type() === "error" && !unauthorized.test(text) && !(down && (refused.test(text) || (portUnbound() && selfConnect.test(text))))) problems.push(text);
  });
  page.on("pageerror", (e) => problems.push(`uncaught: ${e.message}`));
}

/** Console lines the current test causes on purpose (the hub refusing a used link with 403); cleared at each check. */
const expectedNow: RegExp[] = [];
export function expectConsole(line: RegExp) {
  expectedNow.push(line);
}

export function expectNoProblems() {
  const seen = problems.splice(0).filter((p) => !expectedNow.some((e) => e.test(p)));
  expectedNow.splice(0);
  expect(seen).toEqual([]);
}

export async function newContext(browser: Browser, info: TestInfo): Promise<BrowserContext> {
  const context = await browser.newContext({ viewport: info.project.use.viewport ?? null });
  await guard(context);
  return context;
}

/** A guarded context whose page has a Windows Hello stand-in: a CDP virtual authenticator. */
export async function passkeyPage(browser: Browser, info: TestInfo): Promise<{ context: BrowserContext; page: Page }> {
  const context = await newContext(browser, info);
  const page = await context.newPage();
  const cdp = await context.newCDPSession(page);
  await cdp.send("WebAuthn.enable");
  await cdp.send("WebAuthn.addVirtualAuthenticator", {
    options: { protocol: "ctap2", transport: "internal", hasResidentKey: true, hasUserVerification: true, isUserVerified: true },
  });
  return { context, page };
}

export const url = (path: string) => origin(readState()) + path;

export async function enrol(page: Page, href: string) {
  await page.goto(href);
  await page.getByRole("button", { name: "Register passkey" }).click();
  await expect(page.getByText("Passkey registered")).toBeVisible();
  await page.getByRole("button", { name: "Open Agents Hub" }).click();
  await expect(page.locator('nav.ah-stripe[aria-label="Tool windows"]')).toBeVisible();
}

export async function shot(page: Page, info: TestInfo, name: string) {
  const dir = join(import.meta.dirname, "__screens__");
  mkdirSync(dir, { recursive: true });
  // let the 80 ms background fades end before the shot
  await page.screenshot({ path: join(dir, `${info.project.name}-${name}.png`), animations: "disabled" });
}

export async function shotThemes(page: Page, info: TestInfo, name: string) {
  for (const theme of ["Light", "Dark"]) {
    await page.locator('[data-stripe="settings"]').click();
    const row = page.getByRole("menuitemradio", { name: theme, exact: true });
    await row.click();
    await row.click();
    await expect(page.locator("html")).toHaveAttribute("data-theme", theme.toLowerCase());
    await shot(page, info, `${name}-${theme.toLowerCase()}`);
  }
}

/** Two frames: enough for what an input queued to run. Used instead of a sleep before a negative check or a screenshot. */
export async function afterTwoFrames(page: Page) {
  await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))));
}

export async function expectNoPageScroll(page: Page) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
}

/**
 * Swaps the test hub for one with an empty database (same port and pipe), for a test that needs no enrolled user.
 * Returns the restore function.
 */
export async function emptyHub(): Promise<() => Promise<void>> {
  const old = readState();
  // under the slot's root: readState reads it only while this process holds the swap (allowSwap), teardown removes it with the run
  const root = mkdtempSync(join(old.root, "empty-"));
  mkdirSync(join(root, "data"));
  mkdirSync(join(root, "backups"));
  const data = join(root, "data", "hub.db");
  const swap = (args: string[]) => args.map((a) => (a.startsWith("--Hub:DataPath=") ? `--Hub:DataPath=${data}` : a.startsWith("--Hub:BackupDir=") ? `--Hub:BackupDir=${join(root, "backups")}` : a));
  const state: HubState = { ...old, root, pid: 0, args: swap(old.args), seedArgs: swap(old.seedArgs) };
  // the new database is seeded while the run's hub still serves, so the empty hub starts only once
  const issued = Date.now();
  poolLinks(root, issueLinks(root, state.seedArgs, 1), issued);
  // a recent backup keeps the status bar quiet
  copyFileSync(data, join(root, "backups", `hub-${new Date().toISOString().replace(/[-:]/g, "").replace("T", "-").slice(0, 15)}Z.db`));
  stopHub(old);
  for (let i = 0; i < 100 && (await healthy(old)); i++) await new Promise((r) => setTimeout(r, 100));
  allowSwap(root);
  // a failed start restores the run's hub before throwing
  await startSwapped(state, old, {
    start: (s) => startHub(s, true),
    stop: stopHub,
    current: readState,
    restore: (s) => {
      writeState(s);
      allowSwap(undefined);
      return startHub(s, true);
    },
  });
  return async () => {
    const now = readState();
    stopHub(now);
    for (let i = 0; i < 100 && (await healthy(now)); i++) await new Promise((r) => setTimeout(r, 100));
    writeState(old);
    allowSwap(undefined);
    await startHub(old, true);
    rmSync(root, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
  };
}

export async function signedIn(browser: Browser, info: TestInfo): Promise<{ context: BrowserContext; page: Page }> {
  const link = await freshLink();
  const s = await passkeyPage(browser, info);
  await enrol(s.page, link);
  return s;
}

export function operationId(name: string): string {
  const find = (dir: string): string | null => {
    for (const e of readdirSync(dir, { withFileTypes: true })) {
      const p = join(dir, e.name);
      if (e.isDirectory()) {
        const hit = find(p);
        if (hit) return hit;
      } else if (e.name === `${name}.graphql.ts`) return p;
    }
    return null;
  };
  const file = find(join(import.meta.dirname, "..", "src"));
  if (!file) throw new Error(`no generated artifact for ${name}`);
  const id = /"id": "([0-9a-f]{64})"/.exec(readFileSync(file, "utf8"))?.[1];
  if (!id) throw new Error(`${file} names no persisted id`);
  return id;
}

export async function gql<T>(page: Page, name: string, variables: Record<string, unknown>): Promise<T> {
  const id = operationId(name);
  const r = await page.evaluate(
    async ({ id, variables }) => {
      const res = await fetch("/graphql", { method: "POST", headers: { "Content-Type": "application/json", "X-AgentsHub-Site": "1" }, body: JSON.stringify({ id, variables }) });
      return { status: res.status, body: await res.text() };
    },
    { id, variables },
  );
  const body = JSON.parse(r.body) as { data?: T; errors?: unknown[] };
  if (r.status !== 200 || body.errors?.length || !body.data) throw new Error(`${name}: ${r.status} ${r.body}`);
  return body.data;
}

/**
 * Sets the seeded rows to waiting through the site's bulk mutation (no CLI writes a waiting task without needs-owner); a
 * second call sends nothing.
 */
export async function seedWaiting(page: Page) {
  type Search = { tasks: { edges: { node: { id: string; displayId: string; title: string } }[] } };
  const found = await gql<Search>(page, "CloseDuplicateDialogSearchQuery", { filter: { projects: ["DM"], statuses: ["OPEN"], text: "Seed waiting" } });
  const nodes = found.tasks.edges.map((e) => e.node).filter((n) => n.title.startsWith("Seed waiting"));
  if (nodes.length === 0) return;
  const tasks = [];
  for (const n of nodes) {
    const d = await gql<{ node: { id: string; revision: number } }>(page, "useStatusChangeTaskQuery", { id: n.id });
    tasks.push({ id: n.id, revision: d.node.revision });
  }
  await gql(page, "useStatusChangeSetManyMutation", { tasks, status: "WAITING" });
}

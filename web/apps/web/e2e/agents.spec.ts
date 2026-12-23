import { mkdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { freshLink, readState } from "./hub";
import { enrol, expectNoProblems, passkeyPage, shot, url } from "./support";

// The Agents page reads a usage snapshot under the test hub's own root (worker-hub.ts usageArgs) and re-reads it on
// change, so no restart is needed.
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;
let snapshot: string;

const run = (o: Record<string, unknown>) => ({
  ts: new Date().toISOString(),
  class: "claude",
  model: "opus",
  effort: "high",
  status: "ok",
  costUsd: 0.5,
  costEstimated: true,
  tokens: { in: 100, out: 10, cacheRead: 0, cacheWrite: 0 },
  seconds: 12.5,
  ...o,
});

const write = (runs: unknown[]) => writeFileSync(snapshot, JSON.stringify({ generated: new Date().toISOString(), sources: [], runs, quotas: [], credits: [], down: [] }));

test.beforeAll(async ({ browser }, info) => {
  const hub = readState();
  const dir = join(hub.root, "agent-usage");
  mkdirSync(dir, { recursive: true });
  snapshot = join(dir, "agent-usage.json");
  expect(hub.args).toContain(`--AgentUsage:Snapshot=${snapshot}`);
  expect(hub.args).toContain(`--AgentUsage:Exporter=${join(dir, "no-exporter.js")}`);
  write([]);
  const link = await freshLink();
  ({ context, page } = await passkeyPage(browser, info));
  await page.setViewportSize({ width: 1920, height: 830 });
  await enrol(page, link);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

test("runs without a model or a duration are read: the table shows them as unknown", async ({}, info) => {
  write([run({ model: null, effort: null, status: "no_answer", costUsd: 0, seconds: null }), run({}), run({ seconds: null })]);
  await page.goto(url("/agents"));
  const table = page.getByRole("table", { name: "Runs by class, model and effort" });
  await expect(table).toBeVisible();
  await expect(table.locator('tr[data-row="|"] td').first()).toHaveText("unknown");
  await expect(page.locator('[data-total="runs"] dd')).toHaveText("3");
  await shot(page, info, "agents-830-null-model");
});

test("an unreadable snapshot says who has to fix the file and where it breaks, once", async ({}, info) => {
  write([run({ status: null })]);
  await page.goto(url("/agents"));
  await expect(page.getByRole("heading", { name: "The usage snapshot cannot be read" })).toBeVisible();
  const main = page.locator('[aria-labelledby="agents-title"]');
  await expect(main).toContainText("the program that writes it");
  await expect(main).toContainText(/Reason: the JSON breaks or does not fit the snapshot's shape at line 1, byte \d+\./);
  await expect(main).not.toContainText("$.");
  expect(((await main.textContent()) ?? "").toLowerCase().split("cannot be read").length - 1).toBe(1);
  await shot(page, info, "agents-830-unreadable");
});

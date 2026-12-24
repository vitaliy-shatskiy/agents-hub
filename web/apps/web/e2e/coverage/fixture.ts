import { appendFileSync, mkdirSync } from "node:fs";
import { join, relative, resolve } from "node:path";
import { test as playwright, type Browser, type BrowserContext, type Page } from "@playwright/test";
import type { HubState } from "../hub";
import { workerHub } from "../worker-hub";
import { executedRanges } from "./ranges";

/** Each worker gets its own test hub, started before its first hook. */
const base = playwright.extend<object, { _workerHub: HubState }>({
  _workerHub: [async ({}, use, workerInfo) => use(await workerHub(workerInfo.parallelIndex)), { scope: "worker", auto: true, timeout: 300_000 }],
});

// Specs import `test` from here. AGHUB_E2E_COVERAGE=<dir> turns on Chromium JS coverage per page for the affected-tests
// map.
export * from "@playwright/test";

const dir = process.env.AGHUB_E2E_COVERAGE;
const appDir = resolve(import.meta.dirname, "../..");
const specOfFile = (file: string) => relative(appDir, file).replaceAll("\\", "/");
// A context made in a hook (beforeAll) belongs to the spec on the stack that made it.
const specOfStack = () => {
  const m = /[\\/]e2e[\\/]([\w.-]+\.spec\.ts)/.exec(new Error().stack ?? "");
  return m ? `e2e/${m[1]}` : undefined;
};
let currentSpec = "unknown";

function write(record: object) {
  if (!dir) return;
  mkdirSync(dir, { recursive: true });
  appendFileSync(join(dir, `cov-${process.pid}.jsonl`), JSON.stringify(record) + "\n");
}

const routeOf = (url: string) => (/^https?:/.test(url) ? new URL(url).pathname : null);
type Tracked = { page: Page; spec: string; route: string | null; queue: Promise<void> };
const tracked = new Map<Page, Tracked>();

/** Coverage since the last take, recorded for the routes it ran under; then a fresh start. A page closed under it gives nothing. */
function take(t: Tracked, routes: (string | null)[]): Promise<void> {
  t.queue = t.queue.then(async () => {
    if (t.page.isClosed()) return;
    let entries;
    try {
      entries = await t.page.coverage.stopJSCoverage();
    } catch {
      return;
    }
    try {
      await t.page.coverage.startJSCoverage({ resetOnNavigation: false });
    } catch {
      // closed meanwhile
    }
    const cov = entries
      .filter((e) => /^https?:/.test(e.url))
      .map((e) => ({ url: e.url, len: e.source?.length ?? -1, ranges: executedRanges(e.functions) }))
      .filter((c) => c.ranges.length);
    const rs = [...new Set(routes.filter((r): r is string => !!r))];
    if (cov.length) write({ t: "take", spec: t.spec, routes: rs, cov });
  });
  return t.queue;
}

function trackPage(page: Page, spec: string): Promise<void> {
  const known = tracked.get(page);
  if (known) return known.queue;
  const t: Tracked = { page, spec, route: routeOf(page.url()), queue: Promise.resolve() };
  tracked.set(page, t);
  t.queue = page.coverage.startJSCoverage({ resetOnNavigation: false }).catch(() => {});
  page.on("framenavigated", (frame) => {
    if (frame !== page.mainFrame()) return;
    const next = routeOf(frame.url());
    // a client-side route change: what ran around it may belong to either route, so both get it
    if (next !== t.route) void take(t, [t.route, next]);
    t.route = next;
  });
  page.on("close", () => tracked.delete(page));
  for (const name of ["goto", "reload"] as const) {
    const orig = page[name].bind(page) as (...a: unknown[]) => Promise<unknown>;
    (page as unknown as Record<string, unknown>)[name] = async (...a: unknown[]) => {
      await take(t, [t.route]);
      return orig(...a);
    };
  }
  const close = page.close.bind(page);
  page.close = async (...a) => {
    await take(t, [t.route]);
    return close(...a);
  };
  return t.queue;
}

const flush = (pages: Page[]) => Promise.all(pages.map((p) => tracked.get(p)).flatMap((t) => (t ? [take(t, [t.route])] : [])));

function trackContext(context: BrowserContext, spec: string) {
  const marked = context as BrowserContext & { __cov?: true };
  if (marked.__cov) return;
  marked.__cov = true;
  for (const p of context.pages()) void trackPage(p, spec);
  context.on("page", (p) => void trackPage(p, spec));
  const newPage = context.newPage.bind(context);
  context.newPage = async () => {
    const p = await newPage();
    await trackPage(p, spec);
    return p;
  };
  const close = context.close.bind(context);
  context.close = async (...a) => {
    await flush(context.pages());
    return close(...a);
  };
}

function patchBrowser(browser: Browser) {
  const newContext = browser.newContext.bind(browser);
  browser.newContext = async (...a) => {
    const c = await newContext(...a);
    trackContext(c, specOfStack() ?? currentSpec);
    return c;
  };
  const newPage = browser.newPage.bind(browser);
  browser.newPage = async (...a) => {
    const p = await newPage(...a);
    trackContext(p.context(), specOfStack() ?? currentSpec);
    await trackPage(p, specOfStack() ?? currentSpec);
    return p;
  };
}

const covered = base.extend<{ _coverageTest: void }, { _coverageWorker: void }>({
  _coverageWorker: [
    async ({ browser }, use) => {
      patchBrowser(browser);
      await use();
      await flush([...tracked.keys()]);
    },
    { scope: "worker", auto: true },
  ],
  context: async ({ context }, use, testInfo) => {
    trackContext(context, specOfFile(testInfo.file));
    await use(context);
    await flush(context.pages());
  },
  _coverageTest: [
    async ({}, use, testInfo) => {
      currentSpec = specOfFile(testInfo.file);
      await use();
      write({ t: "test", spec: currentSpec, title: testInfo.title, project: testInfo.project.name, status: testInfo.status, expected: testInfo.expectedStatus });
    },
    { auto: true },
  ],
});

export const test: typeof base = dir ? covered : base;

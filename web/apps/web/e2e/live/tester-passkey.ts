// Enrols a temporary passkey in a virtual authenticator, signs in to the live site, runs a check or script, then removes
// that passkey and stale ones of dead runs. Usage: README.md here.
import { chromium, type BrowserContext, type CDPSession, type Page } from "@playwright/test";
import { execFile } from "node:child_process";
import { mkdirSync, readdirSync, readFileSync, renameSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

export interface Passkey {
  id: string;
  credentialId: string;
  hostname: string;
  /** The hub's own timestamp of the passkey, exactly as the list answers it. */
  createdAt: string;
  thisSession: boolean;
}

/** What one run does on the hub (port): the Playwright adapter below, a fake in the unit test. */
export interface Hub {
  /** Registers a passkey with a fresh `aghub site enroll` link and signs in; its base64url credential id. */
  enrol: () => Promise<string>;
  /** The credential the virtual authenticator holds, if any (after a failed enrolment it may still be on the hub). */
  created: () => Promise<string | undefined>;
  list: () => Promise<Passkey[]>;
  remove: (p: Passkey) => Promise<void>;
  /** Closes the page a stopped script holds and opens a fresh one with this run's credential, so the script cannot act during the cleanup. */
  abort: () => Promise<void>;
}

/**
 * The site stores no passkey name: a run records its credential id and the hub's createdAt, and only a passkey matching
 * both is ever removed.
 */
export interface LedgerEntry {
  credentialId: string;
  createdAt: string;
  pid: number;
  startedAt: string;
}
/** One file per run, so concurrent runs never rewrite each other's entries. */
export interface Ledger {
  read: () => LedgerEntry[];
  record: (e: LedgerEntry) => void;
  drop: (e: LedgerEntry) => void;
  /** Ledger files that do not parse as one entry of this tool: kept and reported, never acted on. */
  problems: () => string[];
}

export interface SessionOptions {
  hub: Hub;
  ledger: Ledger;
  log: (line: string) => void;
  /** The work gets the stop signal; on a stop the session no longer waits for it and replaces its page before the sweep. */
  work?: (signal: AbortSignal) => Promise<void>;
  signal?: AbortSignal;
  pid: number;
  started: Date;
  alive: (pid: number) => boolean;
  now: () => Date;
}

export interface Outcome {
  before: number;
  after: number;
  removed: number;
  othersKept: boolean;
}

/** A ledger entry of another run is stale once its process is gone or it is older than this. */
const staleAfterMs = 6 * 60 * 60 * 1000;
const short = (id: string) => id.slice(0, 8);
const matches = (p: Passkey, e: LedgerEntry) => p.credentialId === e.credentialId && p.createdAt === e.createdAt;

/** Hides an enrol or sign-in link's token and any token-like run (credential ids are printed as 8-character prefixes). */
export function redact(text: string): string {
  return text.replace(/#[A-Za-z0-9_-]{8,}/g, "#<redacted>").replace(/[A-Za-z0-9_-]{32,}/g, "<redacted>");
}

/**
 * Default-deny: only a passkey matching a ledger entry's credential id and createdAt is removed, and never the last one
 * of a host name.
 */
export function pickRemovals(list: Passkey[], entries: LedgerEntry[], mine: (e: LedgerEntry) => boolean, isStale: (e: LedgerEntry) => boolean) {
  const candidates = [...entries.filter((e) => !mine(e) && isStale(e)), ...entries.filter(mine)];
  const picked = new Map<string, Passkey>();
  const kept: { p: Passkey; why: string }[] = [];
  for (const e of candidates) {
    const p = list.find((x) => x.credentialId === e.credentialId);
    if (!p || picked.has(p.credentialId)) continue;
    if (matches(p, e)) picked.set(p.credentialId, p);
    else kept.push({ p, why: "the hub's createdAt of that credential differs from its ledger entry: not a passkey this tool created" });
  }
  const left = new Map<string, number>();
  for (const p of list) left.set(p.hostname, (left.get(p.hostname) ?? 0) + 1);
  const remove: Passkey[] = [];
  for (const p of picked.values()) {
    const n = left.get(p.hostname) ?? 0;
    if (n <= 1) {
      kept.push({ p, why: `the last passkey of ${p.hostname}: add another there first (aghub site enroll), then run cleanup` });
      continue;
    }
    left.set(p.hostname, n - 1);
    remove.push(p);
  }
  return { remove, kept };
}

/** Enrol, sign in, work, then in every case remove this run's passkey and stale tester ones; rethrows the work's failure. */
export async function session(o: SessionOptions): Promise<Outcome> {
  const signal = o.signal ?? new AbortController().signal;
  const mine = (e: LedgerEntry) => e.pid === o.pid && e.startedAt === o.started.toISOString();
  let own: string | undefined;
  let start: Passkey[] | undefined;
  let failed = false;
  let failure: unknown;
  try {
    try {
      own = await o.hub.enrol();
    } finally {
      own ??= await o.hub.created().catch(() => undefined);
    }
    if (!own) throw new Error("the enrolment left no credential");
    start = await o.hub.list();
    recordOwn(o, own, start);
    o.log(`signed in with tester passkey ${short(own)}; live passkeys ${start.length}`);
    await untilStopped(o.work?.(signal), signal);
  } catch (e) {
    failed = true;
    failure = e;
  }
  if (signal.aborted) await o.hub.abort().catch((e: unknown) => o.log(`could not replace the stopped script's page: ${redact(String(e))}`));
  let outcome: Outcome | undefined;
  try {
    if (own) outcome = await sweep(o, own, start, mine);
  } catch (e) {
    if (!failed) {
      failed = true;
      failure = e;
    } else o.log(`cleanup failed too: ${redact(String(e))}`);
  }
  if (failed) throw failure;
  if (!outcome) throw new Error("no passkey was enrolled");
  return outcome;
}

function untilStopped(work: Promise<void> | undefined, signal: AbortSignal): Promise<void> {
  if (!work) return Promise.resolve();
  return new Promise((done, fail) => {
    const stop = () => fail(signal.reason);
    if (signal.aborted) return stop();
    signal.addEventListener("abort", stop, { once: true });
    void work.then(done, fail).finally(() => signal.removeEventListener("abort", stop));
  });
}

function recordOwn(o: SessionOptions, own: string, list: Passkey[]) {
  const p = list.find((x) => x.credentialId === own);
  if (p) o.ledger.record({ credentialId: own, createdAt: p.createdAt, pid: o.pid, startedAt: o.started.toISOString() });
}

async function sweep(o: SessionOptions, own: string, start: Passkey[] | undefined, mine: (e: LedgerEntry) => boolean): Promise<Outcome> {
  // a hub read error throws here, before anything is removed
  const list = await o.hub.list();
  if (!o.ledger.read().some(mine)) recordOwn(o, own, list);
  const entries = o.ledger.read();
  const others = (start ?? list).filter((p) => !entries.some((e) => matches(p, e))).map((p) => p.credentialId);
  const isStale = (e: LedgerEntry) => !o.alive(e.pid) || o.now().getTime() - Date.parse(e.startedAt) > staleAfterMs;
  const { remove, kept } = pickRemovals(list, entries, mine, isStale);
  const problems = o.ledger.problems();
  for (const f of problems) o.log(`kept ledger file ${f}: not one entry of this tool; delete it by hand`);
  for (const k of kept) o.log(`kept ${short(k.p.credentialId)}: ${k.why}`);
  const failed: string[] = [];
  for (const p of remove) {
    try {
      await o.hub.remove(p);
      o.log(`removed tester passkey ${short(p.credentialId)}`);
    } catch (e) {
      failed.push(`${short(p.credentialId)}: ${redact(e instanceof Error ? e.message : String(e))}`);
    }
  }
  const final = await o.hub.list();
  const live = new Set(final.map((p) => p.credentialId));
  // only the files of this run and of stale runs whose credential is gone from the hub are dropped
  for (const e of entries) if ((mine(e) || isStale(e)) && !live.has(e.credentialId)) o.ledger.drop(e);
  const before = (start ?? list).length - ((start ?? list).some((p) => p.credentialId === own) ? 1 : 0);
  const othersKept = others.every((id) => live.has(id));
  o.log(`passkeys before the run ${before}, after ${final.length}; other passkeys kept ${others.filter((id) => live.has(id)).length} of ${others.length}`);
  if (!othersKept) throw new Error("a passkey that is not a tester's is gone: check Settings > Passkeys");
  const keptNames = [...kept.map((k) => short(k.p.credentialId)), ...problems];
  if (failed.length || keptNames.length || live.has(own))
    throw new Error(
      `tester passkeys not removed (${failed.join("; ")}); kept ${keptNames.length} (${keptNames.join(", ")})` + `${live.has(own) ? `; this run's ${short(own)} is still on the hub` : ""}; check Settings > Passkeys, then run cleanup`,
    );
  return { before, after: final.length, removed: remove.length, othersKept };
}

// ---- adapters: the ledger files, aghub, Playwright ----

const fileName = (e: LedgerEntry) => `${e.pid}-${Date.parse(e.startedAt)}.json`;
const isTime = (v: unknown): v is string => typeof v === "string" && !Number.isNaN(Date.parse(v));

/** One parsed entry, or undefined for anything that is not exactly one entry this tool writes. */
function parseEntry(text: string): LedgerEntry | undefined {
  try {
    const v: unknown = JSON.parse(text);
    if (typeof v !== "object" || v === null || Array.isArray(v)) return undefined;
    const { credentialId, createdAt, pid, startedAt } = v as Record<string, unknown>;
    if (typeof credentialId !== "string" || !/^[A-Za-z0-9_-]{16,}$/.test(credentialId)) return undefined;
    if (!isTime(createdAt) || !isTime(startedAt) || typeof pid !== "number" || !Number.isInteger(pid)) return undefined;
    return { credentialId, createdAt, pid, startedAt };
  } catch {
    return undefined;
  }
}

/** The ledger as one `<pid>-<start ms>.json` per run in `dir`; a file whose content does not name it is a problem, never an entry. */
export function fileLedger(dir: string): Ledger {
  const scan = () => {
    let names: string[];
    try {
      names = readdirSync(dir).filter((n) => n.endsWith(".json"));
    } catch (e) {
      if ((e as NodeJS.ErrnoException).code === "ENOENT") return { entries: [], problems: [] };
      throw e;
    }
    const entries: LedgerEntry[] = [];
    const problems: string[] = [];
    for (const name of names.sort()) {
      const e = parseEntry(readFileSync(join(dir, name), "utf8"));
      if (e && fileName(e) === name) entries.push(e);
      else problems.push(name);
    }
    return { entries, problems };
  };
  return {
    read: () => scan().entries,
    problems: () => scan().problems,
    record(e) {
      mkdirSync(dir, { recursive: true });
      const path = join(dir, fileName(e));
      writeFileSync(`${path}.${process.pid}.tmp`, JSON.stringify(e, null, 1));
      renameSync(`${path}.${process.pid}.tmp`, path);
    },
    drop(e) {
      rmSync(join(dir, fileName(e)), { force: true });
    },
  };
}

/** `aghub site enroll --json`: the link's parts, held in memory only. */
function enrollLink(): Promise<{ origin: string; token: string }> {
  return new Promise((done, fail) =>
    execFile("aghub", ["site", "enroll", "--json"], { windowsHide: true, timeout: 30_000 }, (err, stdout, stderr) => {
      if (err) return fail(new Error(`aghub site enroll failed (an elevated terminal and a running hub are needed): ${redact(stderr || err.message)}`));
      const r: unknown = JSON.parse(stdout);
      const { token, sitePort } = (r ?? {}) as { token?: unknown; sitePort?: unknown };
      if (typeof token !== "string" || typeof sitePort !== "number") return fail(new Error("aghub site enroll: no link in its reply"));
      done({ origin: `http://localhost:${sitePort}`, token });
    }),
  );
}

const generated = join(import.meta.dirname, "..", "..", "src", "settings", "__generated__");
const persisted = (name: string) => /"id": "([0-9a-f]{64})"/.exec(readFileSync(join(generated, `${name}.graphql.ts`), "utf8"))?.[1] ?? "";
const toUrl = (b64: string) => b64.replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
const authenticator = { protocol: "ctap2", transport: "internal", hasResidentKey: true, hasUserVerification: true, isUserVerified: true } as const;

type Browserside = { readonly page: Page; context: BrowserContext; origin: () => string; close: () => Promise<void> };

/**
 * Adapter: the hub through a Playwright Chromium. `close` only closes the browser: a sign-out in a write session would
 * end every session of the user.
 */
export async function playwrightHub(headed: boolean, linkOf: () => Promise<{ origin: string; token: string }> = enrollLink): Promise<Hub & Browserside> {
  const browser = await chromium.launch({ headless: !headed });
  const context = await browser.newContext({ viewport: { width: 1920, height: 1080 } });
  const attach = async (p: Page) => {
    const s = await context.newCDPSession(p);
    await s.send("WebAuthn.enable");
    return { s, id: (await s.send("WebAuthn.addVirtualAuthenticator", { options: authenticator })).authenticatorId };
  };
  let page = await context.newPage();
  let { s: cdp, id: authenticatorId }: { s: CDPSession; id: string } = await attach(page);
  let origin = "";
  const onSite = async () => {
    if (!page.url().startsWith(`${origin}/`)) await page.goto(`${origin}/settings/passkeys`);
  };
  const gql = async <T>(name: string, variables: Record<string, unknown>): Promise<T> => {
    await onSite();
    const r = await page.evaluate(
      async (a) => {
        const res = await fetch("/graphql", { method: "POST", headers: { "Content-Type": "application/json", "X-AgentsHub-Site": "1" }, body: JSON.stringify(a) });
        return { status: res.status, body: await res.text() };
      },
      { id: persisted(name), variables },
    );
    const body = JSON.parse(r.body) as { data?: T; errors?: { message?: string; extensions?: { code?: string } }[] };
    if (r.status !== 200 || body.errors?.length || !body.data) throw new Error(`${name}: ${r.status} ${(body.errors ?? []).map((e) => `${e.extensions?.code ?? ""} ${e.message ?? ""}`).join("; ")}`);
    return body.data;
  };
  const hub: Hub & Browserside = {
    get page() {
      return page;
    },
    context,
    origin: () => origin,
    async enrol() {
      const link = await linkOf();
      origin = link.origin;
      await page.goto(`${origin}/enroll#${link.token}`);
      await page.getByRole("button", { name: "Register passkey" }).click();
      await page.getByText("Passkey registered").waitFor({ timeout: 30_000 });
      await page.getByRole("button", { name: "Open Agents Hub" }).click();
      await page.locator('nav.ah-stripe[aria-label="Tool windows"]').waitFor();
      const id = await hub.created();
      if (!id) throw new Error("the virtual authenticator holds no credential after the enrolment");
      return id;
    },
    async created() {
      const { credentials } = await cdp.send("WebAuthn.getCredentials", { authenticatorId });
      return credentials[0] ? toUrl(credentials[0].credentialId) : undefined;
    },
    async list() {
      return (await gql<{ passkeys: { items: Passkey[] } }>("passkeysApiListQuery", {})).passkeys.items;
    },
    async remove(p) {
      await onSite();
      const grant = await page.evaluate(async (subject) => {
        const post = (path: string, body: unknown) => fetch(path, { method: "POST", credentials: "same-origin", headers: { "Content-Type": "application/json", "X-AgentsHub-Site": "1" }, body: JSON.stringify(body) });
        const options = await post("/auth/stepup/options", { action: "remove-passkey", subject });
        if (!options.ok) throw new Error(`step-up options answered ${options.status}`);
        const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON((await options.json()) as PublicKeyCredentialRequestOptionsJSON);
        const credential = (await navigator.credentials.get({ publicKey })) as PublicKeyCredential;
        const done = await post("/auth/stepup/complete", { action: "remove-passkey", subject, credential: credential.toJSON() });
        if (!done.ok) throw new Error(`step-up complete answered ${done.status}`);
        return ((await done.json()) as { grant: string }).grant;
      }, p.credentialId);
      await gql("passkeysApiRemoveMutation", { id: p.id, grant });
    },
    async abort() {
      // the private key moves in memory from the old page's authenticator to the new one's; the context keeps the session cookie
      const { credentials } = await cdp.send("WebAuthn.getCredentials", { authenticatorId });
      await page.close();
      page = await context.newPage();
      ({ s: cdp, id: authenticatorId } = await attach(page));
      for (const credential of credentials) await cdp.send("WebAuthn.addCredential", { authenticatorId, credential });
    },
    async close() {
      await browser.close();
    },
  };
  return hub;
}

// ---- the CLI (composition root) ----

/** What a `run` script exports as default: it gets the signed-in page and a signal that fires on a timeout or Ctrl+C (its page is then
 * closed); the tool cleans up whatever it does or throws. */
export type TesterScript = (s: { page: Page; context: BrowserContext; origin: string; signal: AbortSignal; log: (line: string) => void }) => Promise<void>;

/** The built-in check: a write session sees its passkey row and an enabled "Add a passkey". */
async function check(s: { page: Page; origin: string; log: (line: string) => void }) {
  await s.page.goto(`${s.origin}/settings/passkeys`);
  const add = s.page.getByRole("button", { name: /^Add a passkey/ });
  await add.waitFor();
  if ((await add.getAttribute("data-locked")) !== null || (await add.isDisabled())) throw new Error("no write rights: Add a passkey is locked");
  const rows = s.page.getByRole("grid", { name: "Passkeys" }).locator("tbody tr[data-row]");
  await rows.filter({ hasText: "this session" }).first().waitFor();
  s.log(`write session: "Add a passkey" enabled, not locked; Settings > Passkeys rows ${await rows.count()}, one marked "this session"`);
}

const verbs: Record<string, (args: string[]) => (s: Parameters<TesterScript>[0]) => Promise<void>> = {
  check: () => check,
  cleanup: () => () => Promise.resolve(undefined),
  run: (args) => async (s) => {
    const file = args[0];
    if (!file) throw new Error("run needs a script path");
    const mod = (await import(pathToFileURL(resolve(file)).href)) as { default?: TesterScript };
    if (typeof mod.default !== "function") throw new Error(`${file} exports no default function`);
    await mod.default(s);
  },
};

const usage = "usage: node e2e/live/tester-passkey.ts check | cleanup | run <script.ts> [--headed] [--minutes N]";

/** Exit 0 done and cleaned up, 1 the work or the cleanup failed, 2 did not run (bad arguments, no enrol link). */
async function main(argv: string[]): Promise<number> {
  const out = (l: string) => process.stdout.write(`${redact(l)}\n`);
  const verb = verbs[argv[0] ?? ""];
  const at = argv.indexOf("--minutes");
  const minutes = at < 0 ? 15 : Number(argv[at + 1]);
  if (!verb || !(minutes > 0)) {
    process.stderr.write(`${usage}\n`);
    return 2;
  }
  const work = verb(argv.slice(1).filter((a, i, all) => !a.startsWith("--") && all[i - 1] !== "--minutes"));
  const hub = await playwrightHub(argv.includes("--headed"));
  const stop = new AbortController();
  const timer = setTimeout(() => stop.abort(new Error(`timed out after ${minutes} minutes`)), minutes * 60_000);
  const onSignal = () => stop.abort(new Error("interrupted"));
  process.once("SIGINT", onSignal).once("SIGTERM", onSignal);
  const ledger = fileLedger(process.env.AGHUB_TESTER_LEDGER ?? join(process.env.LOCALAPPDATA ?? tmpdir(), "AgentsHub", "tester-passkeys"));
  const alive = (pid: number) => {
    try {
      return process.kill(pid, 0);
    } catch {
      return false;
    }
  };
  try {
    await session({
      hub,
      ledger,
      log: out,
      pid: process.pid,
      started: new Date(),
      alive,
      now: () => new Date(),
      signal: stop.signal,
      work: (signal) => work({ page: hub.page, context: hub.context, origin: hub.origin(), log: out, signal }),
    });
    return 0;
  } catch (e) {
    process.stderr.write(`${redact(e instanceof Error ? e.message : String(e))}\n`);
    return (await hub.created().catch(() => undefined)) ? 1 : 2;
  } finally {
    clearTimeout(timer);
    process.off("SIGINT", onSignal).off("SIGTERM", onSignal);
    await hub.close();
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) process.exitCode = await main(process.argv.slice(2));

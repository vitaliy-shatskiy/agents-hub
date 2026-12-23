// @vitest-environment node
// The tester passkey session against a fake hub, and the per-run ledger files.
import { mkdtempSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { fileLedger, pickRemovals, redact, session, type Hub, type Ledger, type LedgerEntry, type Passkey } from "./tester-passkey";

const created = (n: number) => `2026-10-0${n}T08:00:00.123+00:00`;
const owner = (n: number, hostname = "localhost"): Passkey => ({ id: `node-owner-${n}`, credentialId: `owner-${n}`, hostname, createdAt: created(n), thisSession: false });

function fakeHub(start: Passkey[], opts: { refuse?: Set<string>; listFailsAfter?: number } = {}) {
  const live = [...start];
  let made = 0;
  let lists = 0;
  const removed: string[] = [];
  const calls: string[] = [];
  const hub: Hub = {
    enrol() {
      made++;
      live.push({ id: `node-tester-${made}`, credentialId: `tester-${made}`, hostname: "localhost", createdAt: `2026-11-15T20:59:0${made}.456+00:00`, thisSession: true });
      return Promise.resolve(`tester-${made}`);
    },
    created() {
      return Promise.resolve(made ? `tester-${made}` : undefined);
    },
    list() {
      lists++;
      if (opts.listFailsAfter !== undefined && lists > opts.listFailsAfter) throw new Error("passkeysApiListQuery: 500");
      return Promise.resolve(live.map((p) => ({ ...p })));
    },
    remove(p) {
      calls.push(`remove ${p.credentialId}`);
      if (opts.refuse?.has(p.credentialId)) throw new Error("REFUSED Add another passkey for localhost first.");
      const i = live.findIndex((x) => x.id === p.id);
      if (i < 0) throw new Error("NOT_FOUND passkey");
      if (live.filter((x) => x.hostname === p.hostname).length === 1) throw new Error("REFUSED the last passkey of localhost");
      live.splice(i, 1);
      removed.push(p.credentialId);
      return Promise.resolve();
    },
    abort() {
      calls.push("abort");
      return Promise.resolve();
    },
  };
  return { hub, live, removed, calls };
}

const same = (a: LedgerEntry, b: LedgerEntry) => a.pid === b.pid && a.startedAt === b.startedAt;
function memLedger(entries: LedgerEntry[] = []) {
  const l = {
    entries,
    read: () => [...l.entries],
    record: (e: LedgerEntry) => {
      l.entries = [...l.entries.filter((x) => !same(x, e)), e];
    },
    drop: (e: LedgerEntry) => {
      l.entries = l.entries.filter((x) => !same(x, e));
    },
    problems: () => [] as string[],
    write: (e: LedgerEntry[]) => {
      l.entries = [...e];
    },
  };
  return l satisfies Ledger;
}

const started = "2026-11-15T20:59:00.000Z";
const run = (hub: Hub, ledger: Ledger, work?: (signal: AbortSignal) => Promise<void>, lines: string[] = [], alive = (_: number) => false, signal?: AbortSignal) =>
  session({
    hub,
    ledger,
    log: (l) => lines.push(l),
    pid: 100,
    alive,
    now: () => new Date("2026-11-15T21:00:00Z"),
    started: new Date(started),
    ...(work ? { work } : {}),
    ...(signal ? { signal } : {}),
  });
const dead = (credentialId: string, createdAt: string, pid = 7): LedgerEntry => ({ credentialId, createdAt, pid, startedAt: "2026-11-15T20:00:00.000Z" });

describe("tester passkey session", () => {
  it("a run whose work throws still removes its own passkey: count back, the owner's ids equal, ledger empty", async () => {
    const { hub, live, removed } = fakeHub([owner(1), owner(2)]);
    const ledger = memLedger();
    await expect(run(hub, ledger, async () => Promise.reject(new Error("the test broke mid-way")))).rejects.toThrow("the test broke mid-way");
    expect(live.map((p) => p.credentialId)).toEqual(["owner-1", "owner-2"]);
    expect(removed).toEqual(["tester-1"]);
    expect(ledger.entries).toEqual([]);
  });

  it("records its own passkey with the hub's createdAt right after the enrolment", async () => {
    const { hub } = fakeHub([owner(1)]);
    const ledger = memLedger();
    let during: LedgerEntry[] = [];
    await run(hub, ledger, () => Promise.resolve(void (during = ledger.read())));
    expect(during).toEqual([{ credentialId: "tester-1", createdAt: "2026-11-15T20:59:01.456+00:00", pid: 100, startedAt: started }]);
  });

  it("a normal run reports the count before and after and the owner's passkeys kept", async () => {
    const { hub, live } = fakeHub([owner(1)]);
    const lines: string[] = [];
    const out = await run(hub, memLedger(), () => Promise.resolve(undefined), lines);
    expect(out).toEqual({ before: 1, after: 1, removed: 1, othersKept: true });
    expect(live).toHaveLength(1);
    expect(lines.join("\n")).toMatch(/before the run 1, after 1/);
  });

  it("removes a dead run's passkey on an exact (id, createdAt) match, leaves a live run's entry alone", async () => {
    const stale: Passkey = { id: "node-old", credentialId: "old-dead", hostname: "localhost", createdAt: "2026-11-15T20:00:01.000+00:00", thisSession: false };
    const busy: Passkey = { id: "node-busy", credentialId: "old-busy", hostname: "localhost", createdAt: "2026-11-15T20:50:01.000+00:00", thisSession: false };
    const { hub, live } = fakeHub([owner(1), stale, busy]);
    const ledger = memLedger([dead("old-dead", stale.createdAt, 7), { ...dead("old-busy", busy.createdAt, 8), startedAt: "2026-11-15T20:50:00.000Z" }]);
    await run(hub, ledger, undefined, [], (pid) => pid === 8);
    expect(live.map((p) => p.credentialId)).toEqual(["owner-1", "old-busy"]);
    expect(ledger.entries.map((e) => e.credentialId)).toEqual(["old-busy"]);
  });

  it("a hub refusal keeps the id in the ledger for a later cleanup and fails the run", async () => {
    const { hub } = fakeHub([owner(1)], { refuse: new Set(["tester-1"]) });
    const ledger = memLedger();
    await expect(run(hub, ledger)).rejects.toThrow(/not removed[\s\S]*cleanup/);
    expect(ledger.entries.map((e) => e.credentialId)).toEqual(["tester-1"]);
  });

  it("output carries no link or token shape, even when the failure quotes the link", async () => {
    const token = `${"Ab1_".repeat(10)}xyz`;
    const hub: Hub = {
      enrol: async () => Promise.reject(new Error(`page.goto: net::ERR_ABORTED at http://localhost:18960/enroll#${token}`)),
      created: () => Promise.resolve(undefined),
      list: () => Promise.resolve([]),
      remove: () => Promise.resolve(undefined),
      abort: () => Promise.resolve(undefined),
    };
    const lines: string[] = [];
    const err = await run(hub, memLedger(), undefined, lines).catch((e: unknown) => e);
    const text = [...lines, redact(String(err))].join("\n");
    expect(text).not.toContain(token);
    expect(text).not.toMatch(/enroll#[A-Za-z0-9_-]{8,}/);
    expect(redact(`{"token":"${token}","sitePort":18960}`)).not.toContain(token);
  });
});

describe("a poisoned ledger never removes the owner's passkey", () => {
  it("an owner credential id planted with no matching createdAt is kept and reported", async () => {
    const { hub, live, removed } = fakeHub([owner(1), owner(2)]);
    const ledger = memLedger([dead("owner-1", "2026-11-01T00:00:00Z", 99999)]);
    await expect(run(hub, ledger)).rejects.toThrow(/kept/);
    expect(removed).toEqual(["tester-1"]);
    expect(live.map((p) => p.credentialId)).toEqual(["owner-1", "owner-2"]);
  });

  it("a createdAt guessed to the second (the UI's precision) is not a match", async () => {
    const { hub, removed } = fakeHub([owner(1), owner(2)]);
    const ledger = memLedger([dead("owner-1", "2026-10-01T08:00:00Z", 99999), dead("owner-2", "2026-10-02T08:00:00.123Z", 99999)]);
    await expect(run(hub, ledger)).rejects.toThrow(/kept/);
    expect(removed).toEqual(["tester-1"]);
  });

  it("a hub read error in the sweep removes nothing and fails", async () => {
    const { hub, removed } = fakeHub([owner(1), owner(2)], { listFailsAfter: 1 });
    const ledger = memLedger([dead("owner-1", created(1), 99999)]);
    await expect(run(hub, ledger)).rejects.toThrow(/500/);
    expect(removed).toEqual([]);
  });
});

describe("failure and stop paths", () => {
  it("a script that throws undefined fails the run", async () => {
    const { hub, removed } = fakeHub([owner(1)]);
    await expect(run(hub, memLedger(), async () => Promise.reject(undefined))).rejects.toBeUndefined();
    expect(removed).toEqual(["tester-1"]);
  });

  it("a timeout aborts the script's signal and replaces its page before the sweep", async () => {
    const { hub, calls } = fakeHub([owner(1)]);
    const stop = new AbortController();
    let seen: AbortSignal | undefined;
    const hung = (signal: AbortSignal) => {
      seen = signal;
      setTimeout(() => stop.abort(new Error("timed out after 1 minutes")), 10);
      return new Promise<void>(() => undefined);
    };
    await expect(run(hub, memLedger(), hung, [], () => false, stop.signal)).rejects.toThrow("timed out");
    expect(seen?.aborted).toBe(true);
    expect(calls).toEqual(["abort", "remove tester-1"]);
  });

  it("cleanup that keeps a stale tester passkey fails", async () => {
    const lone: Passkey = { id: "node-lone", credentialId: "lone", hostname: "127.0.0.1", createdAt: "2026-11-15T20:00:01.000+00:00", thisSession: false };
    const { hub, live } = fakeHub([owner(1), lone]);
    const lines: string[] = [];
    await expect(run(hub, memLedger([dead("lone", lone.createdAt)]), undefined, lines)).rejects.toThrow(/not removed/);
    expect(live.map((p) => p.credentialId)).toEqual(["owner-1", "lone"]);
    expect(lines.join("\n")).toMatch(/kept lone[\s\S]*last passkey of 127\.0\.0\.1/);
  });
});

describe("fileLedger: one file per run", () => {
  it("two runs keep their own files; a drop deletes only its run's file; a planted or broken file is reported, never read", () => {
    const dir = mkdtempSync(join(tmpdir(), "tester-ledger-"));
    try {
      const a = dead("aaaaaaaaaaaaaaaaaaaaaa", "2026-11-15T20:00:01.000+00:00", 7);
      const b = { ...dead("bbbbbbbbbbbbbbbbbbbbbb", "2026-11-15T20:00:02.000+00:00", 8), startedAt: "2026-11-15T20:00:00.500Z" };
      fileLedger(dir).record(a);
      fileLedger(dir).record(b);
      expect(readdirSync(dir).sort()).toEqual([`7-${Date.parse(a.startedAt)}.json`, `8-${Date.parse(b.startedAt)}.json`]);
      writeFileSync(join(dir, "broken.json"), "{");
      writeFileSync(join(dir, "9-1.json"), JSON.stringify({ ...a, credentialId: "owner-cred-planted-xx" }));
      const l = fileLedger(dir);
      expect(l.read()).toEqual([a, b]);
      expect(l.problems().sort()).toEqual(["9-1.json", "broken.json"]);
      l.drop(a);
      expect(readdirSync(dir).sort()).toEqual(["8-" + Date.parse(b.startedAt) + ".json", "9-1.json", "broken.json"]);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });
});

describe("pickRemovals", () => {
  const entries = (ids: string[], list: Passkey[]): LedgerEntry[] => ids.map((id) => dead(id, list.find((p) => p.credentialId === id)?.createdAt ?? "2026-11-15T20:00:00Z", 1));
  const stale = () => true;
  const own = (e: LedgerEntry) => e.credentialId === "own";

  it("never picks an owner passkey, even with a list full of them", () => {
    const list = [owner(1), owner(2), owner(3, "127.0.0.1"), { ...owner(4), credentialId: "tester-9", id: "node-t9" }];
    const { remove } = pickRemovals(list, entries(["tester-9", "not-on-hub"], list), own, stale);
    expect(remove.map((p) => p.credentialId)).toEqual(["tester-9"]);
  });

  it("an empty ledger picks nothing", () => {
    expect(pickRemovals([owner(1), owner(2)], [], own, stale).remove).toEqual([]);
  });

  it("keeps the last passkey of a host name and says why, before the hub is asked", () => {
    const mine: Passkey = { id: "node-own", credentialId: "own", hostname: "localhost", createdAt: "x", thisSession: true };
    const { remove, kept } = pickRemovals([owner(1, "127.0.0.1"), mine], entries(["own"], [mine]), own, stale);
    expect(remove).toEqual([]);
    expect(kept[0]?.why).toMatch(/last passkey of localhost/);
  });

  it("removes stale ones first and its own last", () => {
    const mine: Passkey = { id: "node-own", credentialId: "own", hostname: "localhost", createdAt: "x", thisSession: true };
    const old: Passkey = { id: "node-old", credentialId: "old", hostname: "localhost", createdAt: "y", thisSession: false };
    const list = [owner(1), mine, old];
    const { remove } = pickRemovals(list, entries(["own", "old"], list), own, stale);
    expect(remove.map((p) => p.credentialId)).toEqual(["old", "own"]);
  });
});

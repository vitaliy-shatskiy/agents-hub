// The smoke's test hub: the real core on a temp database with its own pipe and loopback port, never the installed
// service. One per Playwright worker.
import { execFile, execFileSync, spawn, spawnSync } from "node:child_process";
import { closeSync, existsSync, openSync, readFileSync, statSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { promisify } from "node:util";

export const repo = resolve(import.meta.dirname, "../../../..");
export const coreExe = resolve(repo, "src/AgentsHub.Core/bin/Debug/net10.0/AgentsHub.Core.exe");
export const seedExe = resolve(repo, "tests/SiteTokenSeed/bin/Debug/net10.0/SiteTokenSeed.exe");
export const memorySeedExe = resolve(repo, "tests/MemorySeed/bin/Debug/net10.0/MemorySeed.exe");
export const graphSeedExe = resolve(repo, "tests/GraphSeed/bin/Debug/net10.0/GraphSeed.exe");
export const atlasSeedExe = resolve(repo, "tests/AtlasSeed/bin/Debug/net10.0/AtlasSeed.exe");
/** AGHUB_E2E_WEBROOT points the smoke at another build. */
export const webRoot = process.env.AGHUB_E2E_WEBROOT ?? resolve(repo, "web/apps/web/dist");

/** The installed service's port: never a test hub's. */
export const livePort = 18960;

export interface HubState {
  root: string;
  slot: number;
  port: number;
  args: string[];
  pid: number;
  seedArgs: string[];
}

/** Enrolment tokens from SiteTokenSeed over the database while the hub is stopped (the hub has no test endpoint). */
export function issueLinks(root: string, seedArgs: string[], count: number): string[] {
  return tokensOf(execFileSync(seedExe, [String(count), ...seedArgs], { cwd: root, encoding: "utf8", windowsHide: true }), count);
}

export async function issueLinksAsync(root: string, seedArgs: string[], count: number): Promise<string[]> {
  const { stdout } = await promisify(execFile)(seedExe, [String(count), ...seedArgs], { cwd: root, encoding: "utf8", windowsHide: true });
  return tokensOf(stdout, count);
}

function tokensOf(out: string, count: number): string[] {
  const tokens = out.split(/\r?\n/).filter((l) => /^[A-Za-z0-9_-]{43}$/.test(l));
  if (tokens.length !== count) throw new Error(`SiteTokenSeed printed ${tokens.length} links, not ${count}:\n${out}`);
  return tokens;
}

/** Links are issued in batches while the hub is stopped, so a full run rarely has to restart it for more. */
export const linkBatch = 40;
/** A pooled link is handed out only while it has at least this long left of its 10 minutes, for the test that is about to use it. */
const linkMargin = 3 * 60_000;
const linkLife = 10 * 60_000;
type LinkPool = { issued: number; tokens: string[] };
const poolFile = (root: string) => join(root, "links.json");

/** `issued` is taken before the seed ran, so a link's age is never under-counted. */
export function poolLinks(root: string, tokens: string[], issued: number) {
  writeFileSync(poolFile(root), JSON.stringify({ issued, tokens } satisfies LinkPool));
}

function takePooled(root: string): string | undefined {
  const file = poolFile(root);
  if (!existsSync(file)) return undefined;
  const pool = JSON.parse(readFileSync(file, "utf8")) as LinkPool;
  if (Date.now() - pool.issued > linkLife - linkMargin) return undefined;
  const token = pool.tokens.shift();
  if (token) writeFileSync(file, JSON.stringify(pool));
  return token;
}

/** A pooled link, or a new batch (which stops and restarts the hub). */
export async function freshLink(): Promise<string> {
  const s = readState();
  const pooled = (await healthy(s)) ? takePooled(s.root) : undefined;
  if (pooled) return `${origin(s)}/enroll#${pooled}`;
  stopHub(s);
  await waitDown(s);
  const issued = Date.now();
  const [token, ...rest] = issueLinks(s.root, s.seedArgs, linkBatch);
  poolLinks(s.root, rest, issued);
  await startHub(s, true);
  return `${origin(s)}/enroll#${token}`;
}

async function waitDown(s: HubState) {
  for (let i = 0; i < 100 && (await healthy(s)); i++) await new Promise((r) => setTimeout(r, 100));
}

export const origin = (s: HubState) => `http://localhost:${s.port}`;

/** The run's root, made by global setup; a process without it was not started by playwright.config.ts. */
export function runRoot(): string {
  const run = process.env.AGHUB_E2E_RUN;
  if (!run) throw new Error("AGHUB_E2E_RUN is not set: the smoke runs through playwright.config.ts");
  return run;
}

export const slotRoot = (slot: number) => join(runRoot(), `w${slot}`);

/** The root of the empty hub this process swapped in (support.ts emptyHub); a swap another worker left is never read. */
let swapRoot: string | undefined;
export function allowSwap(root: string | undefined) {
  swapRoot = root;
}

/**
 * This worker's hub only: a missing state file, a foreign root or the live port throws, so no spec reads a hub it did
 * not seed.
 */
export function readState(): HubState {
  const file = process.env.AGHUB_E2E_STATE;
  const slot = process.env.AGHUB_E2E_SLOT;
  if (!file || slot === undefined) throw new Error("no worker hub: the spec imports test from ./coverage/fixture, which starts one per worker");
  const root = slotRoot(Number(slot));
  if (resolve(file) !== resolve(root, "state.json")) throw new Error(`${file} is not the state of worker slot ${slot}`);
  const s = JSON.parse(readFileSync(file, "utf8")) as HubState;
  if (s.slot !== Number(slot) || s.port === livePort) throw new Error(`${file} names slot ${s.slot}, port ${s.port}: not worker slot ${slot}'s test hub`);
  const own = resolve(s.root) === resolve(root) || (swapRoot !== undefined && resolve(s.root) === resolve(swapRoot));
  if (!own) throw new Error(`${file} names root ${s.root}: not worker slot ${slot}'s hub nor this worker's swap`);
  return s;
}

export function writeState(s: HubState) {
  writeFileSync(process.env.AGHUB_E2E_STATE!, JSON.stringify(s, null, 2));
}

export async function healthy(s: HubState): Promise<boolean> {
  try {
    const r = await fetch(`http://127.0.0.1:${s.port}/healthz`);
    return r.ok && (await r.text()) === "ok";
  } catch {
    return false;
  }
}

/**
 * Starts the core and waits for /healthz. `outlive` keeps it out of the worker's job object (Windows would kill it with
 * the worker).
 */
export async function startHub(s: HubState, outlive = false): Promise<HubState> {
  // only what this start appends is searched for the busy port
  const logFile = join(s.root, "hub.log");
  const logFrom = existsSync(logFile) ? statSync(logFile).size : 0;
  const log = openSync(logFile, "a");
  const child = spawn(coreExe, s.args, {
    cwd: s.root,
    windowsHide: true,
    detached: outlive,
    stdio: ["ignore", log, log],
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: "Production", DOTNET_ENVIRONMENT: "Production" },
  });
  closeSync(log);
  if (outlive) child.unref();
  const next = { ...s, pid: child.pid ?? 0 };
  writeState(next);
  const end = Date.now() + 60_000;
  while (Date.now() < end) {
    if (child.exitCode !== null) throw new Error(`the test hub exited with ${child.exitCode}`);
    if (readFileSync(logFile).subarray(logFrom).includes(busyLine)) {
      stopHub(next);
      throw new PortTaken(`the test hub found port ${s.port} taken and turned its site off`);
    }
    if (await healthy(next)) {
      const holders = listeners(s.port);
      if (holders.length > 0 && holders.every((pid) => pid === next.pid)) {
        unbound = false;
        return next;
      }
      stopHub(next);
      throw new PortTaken(`port ${s.port} answers /healthz, but from pid ${holders.join(", ") || "none"}, not the test hub's ${next.pid}`);
    }
    await new Promise((r) => setTimeout(r, 200));
  }
  throw new Error("the test hub did not answer /healthz within 60 s");
}

/** A start that found its port held by another program; worker-hub.ts picks another port for a seed. */
export class PortTaken extends Error {}

/** The start of the core's SitePortBusyMessage (Program.cs). */
const busyLine = "the site is off: port ";

export function listeners(port: number): number[] {
  const out = execFileSync("netstat", ["-ano"], { encoding: "utf8", windowsHide: true });
  const pids = new Set<number>();
  for (const line of out.split(/\r?\n/)) {
    const m = /^\s*TCP\s+(\S+):(\d+)\s+\S+\s+LISTENING\s+(\d+)\s*$/.exec(line);
    if (m && Number(m[2]) === port) pids.add(Number(m[3]));
  }
  return [...pids];
}

/** The hub of `s` answers on its port, and the port is held by its process alone, not a foreign hub's. */
export async function ours(s: HubState): Promise<boolean> {
  if (!s.pid || !(await healthy(s))) return false;
  const holders = listeners(s.port);
  return holders.length > 0 && holders.every((pid) => pid === s.pid);
}

/** Kills the hub process (the hub going away at once, as a crash or a stopped service does). */
export function stopHub(s: HubState) {
  unbound = true;
  if (s.pid) spawnSync("taskkill", ["/PID", String(s.pid), "/T", "/F"], { windowsHide: true, stdio: "ignore" });
}

/** This process stopped its hub and no start of it has answered since: nobody listens on the port (support.ts). */
let unbound = false;
export const portUnbound = () => unbound;

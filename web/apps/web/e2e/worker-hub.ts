// One test hub per Playwright worker, with its own database, keys, backups, memory roots, pipe and port; a spec never
// reads another worker's hub or the live one.
import { copyFileSync, cpSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { execFile, execFileSync } from "node:child_process";
import { promisify } from "node:util";
import { createServer } from "node:net";
import { basename, join, resolve } from "node:path";
import { seedSlice } from "./aghub";
import { atlasSeedExe, graphSeedExe, healthy, issueLinksAsync, linkBatch, livePort, memorySeedExe, ours, poolLinks, PortTaken, repo, runRoot, slotRoot, startHub, stopHub, webRoot, type HubState } from "./hub";
import { killCore } from "./hub-processes";
import { copyTemplate, templateRoot, templateSlot } from "./hub-template";
import { memoryDirs, memoryRootArgs } from "./memory";

const freePort = () =>
  new Promise<number>((done, fail) => {
    const server = createServer();
    server.once("error", fail);
    server.listen(0, "127.0.0.1", () => {
      const port = (server.address() as { port: number }).port;
      server.close(() => done(port));
    });
  });

const stamp = (d: Date) => d.toISOString().replace(/[-:]/g, "").replace("T", "-").slice(0, 15);

/** Invented memory cards copied byte for byte into the test root, so no real memory directory is read. */
function copyFixtures(root: string) {
  const fixtures = resolve(repo, "tests/AgentsHub.Memory.Tests/Fixtures");
  const dirs = memoryDirs(root);
  cpSync(join(fixtures, "tree", "personal", "memory"), dirs.personal, { recursive: true });
  for (const f of ["bom.md", "plain-crlf.md", "no-final-newline.md"]) copyFileSync(join(fixtures, f), join(dirs.personal, f));
  cpSync(join(fixtures, "tree", "work", "memory"), dirs.work, { recursive: true });
  mkdirSync(dirs.org, { recursive: true });
  copyFileSync(join(fixtures, "why-how.md"), join(dirs.org, "why-how.md"));
  mkdirSync(join(root, "repo-WK"), { recursive: true });
}

/**
 * The usage snapshot and exporter paths stay inside the test root; the exporter path names no file, so a refresh runs
 * nothing.
 */
const usageArgs = (root: string) => [`--AgentUsage:Snapshot=${join(root, "agent-usage", "agent-usage.json")}`, `--AgentUsage:Exporter=${join(root, "agent-usage", "no-exporter.js")}`];

/** Seeds a port at most this often when the picked one turns out taken (hub.ts PortTaken). */
const portTries = 3;

/** Points this process at the hub of `slot`: seeds and starts it the first time, starts it again when an earlier worker of the
 * slot left it stopped. A seed that never finished (no `seeded` marker) or a swap a killed worker left is seeded again from
 * scratch. A hub that does not start throws, which fails every test of the worker. */
export async function workerHub(slot: number): Promise<HubState> {
  const root = slotRoot(slot);
  const file = join(root, "state.json");
  process.env.AGHUB_E2E_SLOT = String(slot);
  process.env.AGHUB_E2E_STATE = file;
  if (existsSync(file)) {
    const s = JSON.parse(readFileSync(file, "utf8")) as HubState;
    if (s.slot === slot && resolve(s.root) === resolve(root) && existsSync(join(root, "seeded"))) return (await ours(s)) ? s : await startHub({ ...s, pid: 0 }, true);
    // the hub of a half-done seed or a left swap stops; its pid is killed only while it still runs that database
    const data = s.args.find((a) => a.startsWith("--Hub:DataPath="));
    if (data) killCore(s.pid, data);
  }
  for (let attempt = 1; ; attempt++) {
    // what a failed seed of the slot left behind is never reused
    rmSync(root, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
    mkdirSync(root, { recursive: true });
    try {
      return await seedHub(root, slot);
    } catch (e) {
      dropHub(root, file);
      if (!(e instanceof PortTaken) || attempt >= portTries) throw e;
    }
  }
}

async function slotState(root: string, slot: number): Promise<{ state: HubState; data: string; backups: string; pipe: string }> {
  const data = join(root, "data", "hub.db");
  const backups = join(root, "backups");
  let port = await freePort();
  while (port === livePort) port = await freePort();
  const pipe = `agents-hub-web-e2e-${basename(runRoot())}-w${slot}`;
  const common = [`--Hub:DataPath=${data}`, "--Logging:LogLevel:Default=Warning", "--Memory:Enabled=true", "--Graph:Enabled=true", "--Scheduling:Enabled=true", ...memoryRootArgs(root), ...usageArgs(root)];
  const state: HubState = {
    root,
    slot,
    port,
    seedArgs: [...common, `--Hub:PipeName=${pipe}-seed`],
    pid: 0,
    args: [...common, `--Hub:PipeName=${pipe}`, `--Hub:SitePort=${port}`, `--Hub:WebRoot=${webRoot}`, `--Hub:BackupDir=${backups}`, "--environment=Production"],
  };
  return { state, data, backups, pipe };
}

/** Global setup: seeds the template slot once (hub-template.ts), its hub left stopped; a failed seed fails the run. */
export async function seedTemplate() {
  const root = templateRoot();
  const file = join(root, "state.json");
  process.env.AGHUB_E2E_SLOT = String(templateSlot);
  process.env.AGHUB_E2E_STATE = file;
  try {
    for (let attempt = 1; ; attempt++) {
      rmSync(root, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
      mkdirSync(root, { recursive: true });
      try {
        await seedData(root);
        writeFileSync(join(root, "seeded"), "");
        return;
      } catch (e) {
        dropHub(root, file);
        if (!(e instanceof PortTaken) || attempt >= portTries) throw e;
      }
    }
  } finally {
    delete process.env.AGHUB_E2E_SLOT;
    delete process.env.AGHUB_E2E_STATE;
  }
}

/** Tasks first (DM takes the first colour slot), then the graph, Atlas and memory seeds over the stopped hub's database. */
async function seedData(root: string) {
  mkdirSync(join(root, "data"));
  mkdirSync(join(root, "backups"));
  copyFixtures(root);
  const { state, pipe } = await slotState(root, templateSlot);
  const first = await startHub(state);
  seedSlice();
  stopHub(first);
  for (let i = 0; i < 100 && (await healthy(first)); i++) await new Promise((r) => setTimeout(r, 100));
  await seedGraphAtlasMemory(root, state.seedArgs, pipe);
}

/** A worker's hub: the template copied and rebased, its own batch of single-use links, a backup and a started hub. */
async function seedHub(root: string, slot: number): Promise<HubState> {
  copyTemplate(root);
  const { state, data, backups, pipe } = await slotState(root, slot);
  // links are issued while the hub is stopped
  const issued = Date.now();
  poolLinks(root, await issueLinksAsync(root, [`--Hub:DataPath=${data}`, "--Logging:LogLevel:Default=Warning", `--Hub:PipeName=${pipe}-links`], linkBatch), issued);
  // a current backup keeps the status bar healthy
  copyFileSync(data, join(backups, `hub-${stamp(new Date())}Z.db`));
  // out of the worker's job object: a worker that a failure restarts finds the slot's hub running
  const hub = await startHub(state, true);
  // written last: a slot without this marker is seeded again
  writeFileSync(join(root, "seeded"), "");
  return hub;
}

async function seedGraphAtlasMemory(root: string, seedArgs: string[], pipe: string) {
  // The Atlas seed reads only what seedSlice made, so it runs beside the graph seed on its own pipe, without memory or
  // scheduling.
  const atlasArgs = [...seedArgs.filter((a) => !/^--(Hub:PipeName|Memory:Enabled|Scheduling:Enabled)=/.test(a)), `--Hub:PipeName=${pipe}-atlas`, "--Memory:Enabled=false", "--Scheduling:Enabled=false"];
  const atlas = promisify(execFile)(atlasSeedExe, [join(root, "repo-DM"), ...atlasArgs], { cwd: root, encoding: "utf8", windowsHide: true, timeout: 120_000 });
  let out: string;
  try {
    // after DM: with memory on, the graph seed adds a project (GS) for the facts of `small`
    execFileSync(graphSeedExe, ["small", "big", ...seedArgs], { cwd: root, stdio: "inherit", windowsHide: true });
    // the memory seed needs only the graph seed's project, so it runs beside the Atlas seed
    out = execFileSync(memorySeedExe, [...seedArgs, "--flip", memoryDirs(root).org], { cwd: root, encoding: "utf8", windowsHide: true });
  } finally {
    // the Atlas seed never outlives this call over the slot's root; its own error is thrown below
    await atlas.catch(() => undefined);
  }
  const { stdout } = await atlas;
  if (!/^atlas: generation 1 at \S+, \d+ edges added; generation 2 at \S+, \d+ edges added$/m.test(stdout)) throw new Error(`AtlasSeed did not seed the Atlas:\n${stdout}`);
  if (!/^roots 3, directories 3, .*flipped 1, stale 2$/m.test(out)) throw new Error(`MemorySeed did not seed the memory:\n${out}`);
}

/** Stops the hub of a slot whose seed failed, prints the end of its log and removes the slot's root, so the next worker of the slot
 * seeds afresh. */
function dropHub(root: string, file: string) {
  if (existsSync(file)) stopHub(JSON.parse(readFileSync(file, "utf8")) as HubState);
  const log = join(root, "hub.log");
  if (existsSync(log)) process.stderr.write(`the test hub's log (${log}), its last lines:\n${readFileSync(log, "utf8").split(/\r?\n/).slice(-40).join("\n")}\n`);
  try {
    rmSync(root, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
  } catch {
    // the seed's error is the one to report; global teardown removes the run's root
  }
}

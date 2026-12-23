// A throwaway hub filled with the demo shop: startDemoHub() returns its address, a CLI runner, a signed-in page and stop().
import { execFile, execFileSync, spawn } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, rmdirSync, rmSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { setTimeout as sleep } from "node:timers/promises";
import { promisify } from "node:util";
import { claims, closed, facts, files, landscape, links, notes, tasks } from "./demo-shop.mjs";

const SHOP = "C:\\src\\demo-shop";
const PORT = 18977;
const PIPE = "agents-hub-readme-pictures";
const ORIGIN = `http://localhost:${PORT}`;
const START_MS = 300_000;
const CALL_MS = 120_000;
const SESSIONS = ["7c41d2e8-0b6f-4a35-9d17-2f8e5b90c3a1", "b2590f6d-83ea-4c17-a4d0-61c7e93f25b8"];

async function healthy() {
  try {
    return (await fetch(`${ORIGIN}/healthz`, { signal: AbortSignal.timeout(2000) })).status === 200;
  } catch {
    return false;
  }
}

async function until(what, ms, check) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(500)) if (await check()) return;
  throw new Error(`${what}: not within ${ms / 1000} s`);
}

/** The environment of a caller: nothing of the terminal that runs this script reaches the demo data. */
function callerEnv(queue, by) {
  const env = { ...process.env, AGHUB_PIPE: PIPE, AGHUB_QUEUE_DIR: queue, AGHUB_CALL_DEADLINE_SECONDS: "60" };
  for (const name of ["CLAUDE_CONFIG_DIR", "CLAUDE_CODE_SESSION_ID", "AI_AGENT"]) delete env[name];
  return by === undefined ? env : { ...env, AI_AGENT: "claude-code", CLAUDE_CODE_SESSION_ID: SESSIONS[by] };
}

function writeShop() {
  for (const [path, text] of Object.entries(files)) {
    mkdirSync(dirname(join(SHOP, path)), { recursive: true });
    writeFileSync(join(SHOP, path), text);
  }
  writeFileSync(join(SHOP, "landscape.json"), JSON.stringify(landscape, null, 2));
  const git = (...args) => execFileSync("git", ["-C", SHOP, "-c", "user.name=Demo", "-c", "user.email=demo@example.com", "-c", "core.hooksPath=", ...args], { windowsHide: true, stdio: "ignore", timeout: CALL_MS });
  git("init", "-b", "main");
  git("add", "-A");
  git("commit", "-m", "Demo shop");
}

function seed(aghub) {
  aghub(["project", "add", "--key", "DEMO", "--name", "Demo shop", "--path", SHOP]);
  for (const t of tasks) aghub(["add", t.title, "--p", t.p, "--size", t.size, "--body", t.body, "--label", t.label, ...(t.acceptance ? ["--acceptance", t.acceptance] : [])], t.by);
  for (const l of links) aghub(["link", ...l]);
  for (const n of notes) aghub(["note", n.id, "--text", n.text], n.by);
  for (const c of claims) aghub(["claim", c.id], c.by);
  for (const c of closed) aghub(["close", c.id, "--outcome", c.outcome], c.by);
  for (const f of facts) {
    const id = /F-\d+/.exec(aghub(["fact", "add", "--type", f.type, "--text", f.text, ...(f.why ? ["--why", f.why] : [])], 0))[0];
    for (const node of f.about) aghub(["graph", "link", `fact:${id}`, "relates", node], 0);
  }
  aghub(["atlas", "push", "--config", join(SHOP, "landscape.json"), "--write"]);
  aghub(["backup", "--now"]);
}

/** A page signed in with a passkey of a virtual authenticator. The enrolment link is never printed. */
async function signedIn(browser, aghub, options) {
  const link = /http:\/\/[^\s"]+/.exec(aghub(["site", "enroll"]))[0];
  const context = await browser.newContext(options);
  const page = await context.newPage();
  const cdp = await context.newCDPSession(page);
  await cdp.send("WebAuthn.enable");
  await cdp.send("WebAuthn.addVirtualAuthenticator", {
    options: { protocol: "ctap2", transport: "internal", hasResidentKey: true, hasUserVerification: true, isUserVerified: true },
  });
  await page.goto(link);
  await page.getByRole("button", { name: "Register passkey" }).click();
  await page.getByText("Passkey registered").waitFor();
  await page.getByRole("button", { name: "Open Agents Hub" }).click();
  await page.getByRole("navigation", { name: "Tool windows", exact: true }).waitFor();
  return page;
}

/** `build`: a checkout with the .NET solution and the web site built; `launch`: Playwright options of the browser. Needs an elevated terminal. */
export async function startDemoHub(build, launch) {
  if (existsSync(SHOP)) throw new Error(`${SHOP} exists: this script creates and deletes it, move yours away first`);
  if (await healthy()) throw new Error(`port ${PORT} is taken`);
  const exe = (project, name) => join(build, "src", project, "bin", "Debug", "net11.0", name);
  const { chromium } = createRequire(join(build, "web", "apps", "web", "package.json"))("@playwright/test");
  const temp = mkdtempSync(join(tmpdir(), "agents-hub-pictures-"));
  for (const dir of ["data", "backup", "queue"]) mkdirSync(join(temp, dir));
  let hub, browser, spawnError;
  const parentWasThere = existsSync(dirname(SHOP));
  mkdirSync(SHOP, { recursive: true });
  const exited = () => !hub || spawnError || hub.exitCode !== null || hub.signalCode !== null;

  const cli = exe("AgentsHub.Cli", "aghub.exe");
  const optionsOf = (by) => ({ cwd: SHOP, env: callerEnv(join(temp, "queue"), by), encoding: "utf8", windowsHide: true, timeout: CALL_MS });
  const aghub = (args, by) => {
    try {
      return execFileSync(cli, args, optionsOf(by)).trim();
    } catch (e) {
      throw new Error(`aghub ${args.slice(0, 3).join(" ")}: exit ${e.status}: ${e.stdout}${e.stderr}`, { cause: e });
    }
  };
  /** The same call while the script goes on, for a recording. */
  const aghubAsync = (args, by) => promisify(execFile)(cli, args, optionsOf(by));
  const stop = async () => {
    await browser?.close();
    if (!exited()) {
      hub.kill();
      await until("the hub stops", 30_000, exited);
    }
    for (const dir of [SHOP, temp]) rmSync(dir, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
    if (!parentWasThere) rmdirSync(dirname(SHOP));
  };

  try {
    writeShop();
    const args = [
      `--Hub:DataPath=${join(temp, "data", "hub.db")}`,
      `--Hub:BackupDir=${join(temp, "backup")}`,
      `--Hub:PipeName=${PIPE}`,
      `--Hub:SitePort=${PORT}`,
      `--Hub:WebRoot=${join(build, "web", "apps", "web", "dist")}`,
      "--Memory:Enabled=true",
      "--Graph:Enabled=true",
      "--Search:Enabled=true",
      "--Scheduling:Enabled=true",
      "--Logging:LogLevel:Default=Warning",
      "--environment=Production",
    ];
    hub = spawn(exe("AgentsHub.Core", "AgentsHub.Core.exe"), args, { cwd: temp, windowsHide: true, stdio: "ignore" });
    hub.on("error", (e) => (spawnError = e));
    await until("the hub answers", START_MS, async () => {
      if (exited()) throw new Error(`the hub ended before it answered: ${spawnError?.message ?? `exit ${hub.exitCode}`}`);
      return healthy();
    });
    seed(aghub);
    browser = await chromium.launch(launch);
    return { origin: ORIGIN, aghub, aghubAsync, browser, signedIn: (options) => signedIn(browser, aghub, options), stop };
  } catch (e) {
    await stop();
    throw e;
  }
}

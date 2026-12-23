// Runs the repo's aghub against the test hub's pipe as a human user (AI_AGENT removed unless a call sets it). Specs seed
// the hub with it and compare its counts with the site's.
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { readState, repo } from "./hub";

export const aghubExe = resolve(repo, "src/AgentsHub.Cli/bin/Debug/net10.0/aghub.exe");

export interface AghubResult {
  code: number;
  stdout: string;
  stderr: string;
  /** The parsed stdout when the call asked for `--json` and the hub's reply parsed. */
  json?: unknown;
}

function pipeName(): string {
  const arg = readState().args.find((a) => a.startsWith("--Hub:PipeName="));
  if (!arg) throw new Error("the test hub's state names no pipe");
  return arg.slice("--Hub:PipeName=".length);
}

/**
 * `cwd` is where the CLI reads its project from (default: the hub's temp root, which belongs to no project); `agent`
 * sets AI_AGENT, `session` the recorded session id.
 */
export function aghub(args: string[], opts: { cwd?: string; agent?: string; session?: string } = {}): AghubResult {
  const env: NodeJS.ProcessEnv = { ...process.env, AGHUB_PIPE: pipeName() };
  delete env.AI_AGENT;
  if (opts.agent) env.AI_AGENT = opts.agent;
  if (opts.session) env.CLAUDE_CODE_SESSION_ID = opts.session;
  const r = spawnSync(aghubExe, args, { cwd: opts.cwd ?? readState().root, env, encoding: "utf8", windowsHide: true });
  if (r.error) throw new Error(`aghub ${args.join(" ")}: ${r.error.message}`);
  const out: AghubResult = { code: r.status ?? -1, stdout: r.stdout, stderr: r.stderr };
  if (args.includes("--json")) {
    try {
      out.json = JSON.parse(r.stdout);
    } catch {
      // not JSON (the call failed before the hub answered): `code` and `stderr` say why
    }
  }
  return out;
}

function ok(args: string[], opts?: { cwd?: string; agent?: string }): AghubResult {
  const r = aghub(args, opts);
  if (r.code !== 0) throw new Error(`aghub ${args.join(" ")} exited ${r.code}:\n${r.stdout}${r.stderr}`);
  return r;
}

/** Registers a confirmed project with a repository directory under the hub's temp root and returns that path for `--cwd`. */
export function seedProject(key: string, name: string, work = false): string {
  const path = join(readState().root, `repo-${key}`);
  mkdirSync(path, { recursive: true });
  ok(["project", "add", "--key", key, "--name", name, "--path", path, ...(work ? ["--work"] : [])]);
  return path;
}

/**
 * `aghub import backlog` writes only open, watch, done and needs-owner decisions; `dropped` is an open row closed with
 * `--drop` afterwards.
 */
const importable = { open: "open", watch: "watch", done: "done", dropped: "open", decision: "decision" } as const;

/**
 * The first free number: the import keys rows by `backlog:<n>` across projects, so a number another project used is
 * refused.
 */
function firstFreeNumber(key: string): number {
  let high = 0;
  let after: string[] = [];
  for (;;) {
    // outside a project the list reads every project, by number
    const r = ok(["list", "--status", "all", "--limit", "200", "--json", ...after]);
    type Listed = { id: string; displayId: string; projectKey: string; externalSystem?: string; externalId?: string };
    const reply = r.json as { tasks?: Listed[]; remaining?: number } | undefined;
    const tasks = reply?.tasks ?? [];
    for (const t of tasks) {
      const number = Number(t.displayId.slice(t.displayId.lastIndexOf("-") + 1));
      if (t.projectKey === key) high = Math.max(high, number);
      if (t.externalSystem === "backlog" && /^\d+$/.test(t.externalId ?? "")) high = Math.max(high, Number(t.externalId));
    }
    if (!reply?.remaining || tasks.length === 0) return high + 1;
    const last = tasks[tasks.length - 1]!;
    after = ["--after", last.displayId.slice(last.displayId.lastIndexOf("-") + 1), "--after-id", last.id];
  }
}

/**
 * Creates tasks in `key` through `aghub import backlog` and returns their display ids. A status or label the import
 * cannot express throws.
 */
export function seedTasks(cwd: string, key: string, rows: { title: string; status?: string; labels?: string[] }[]): string[] {
  const first = firstFreeNumber(key);
  const lines = rows.map((row, i) => {
    const labels = row.labels ?? [];
    const needsOwner = labels.includes("needs-owner");
    const other = labels.filter((l) => l !== "needs-owner");
    const status = row.status ?? (needsOwner ? "decision" : "open");
    const where = `row ${i + 1} "${row.title}"`;
    if (other.length > 0) throw new Error(`seedTasks ${where}: the import sets no label but needs-owner (${other.join(", ")})`);
    // `waiting` is what a needs-owner decision is; a waiting task without the label has no CLI path
    const mapped = status === "waiting" && needsOwner ? "decision" : (importable as Record<string, string | undefined>)[status];
    if (!mapped) throw new Error(`seedTasks ${where}: the import cannot write status "${status}"`);
    if (needsOwner && mapped !== "decision") throw new Error(`seedTasks ${where}: needs-owner comes with the status waiting, not "${status}"`);
    if (row.title.includes("**") || row.title.length > 80) throw new Error(`seedTasks ${where}: a title is at most 80 characters without "**"`);
    // a bold span is taken whole as the title, not its first sentence
    return JSON.stringify({ id: first + i, status: mapped, item: `**${row.title}**` });
  });
  const dir = mkdtempSync(join(tmpdir(), "aghub-seed-"));
  const file = join(dir, "backlog.jsonl");
  writeFileSync(file, lines.join("\n") + "\n");
  ok(["import", "backlog", "--file", file, "--project", key], { cwd });
  const ids = rows.map((_, i) => `${key}-${first + i}`);
  const dropped = ids.filter((_, i) => rows[i]!.status === "dropped");
  if (dropped.length > 0) ok(["close", ...dropped, "--drop", "--outcome", "seed: dropped", "--write"], { cwd });
  return ids;
}

/** A task as `aghub show --json` prints it (proto JSON: int64 as a string, defaults omitted). */
export interface ShownTask {
  displayId: string;
  title: string;
  status: string;
  displayStatus?: string;
  priority: string;
  labels: string[];
  revision: number;
}

export function showTask(cwd: string, id: string): ShownTask {
  const r = ok(["show", id, "--json"], { cwd });
  const item = (r.json as { items?: { task?: Record<string, unknown> }[] } | undefined)?.items?.[0]?.task;
  if (!item) throw new Error(`aghub show ${id}: no task in the reply:\n${r.stdout}`);
  return {
    displayId: String(item.displayId),
    title: String(item.title ?? ""),
    status: String(item.status ?? ""),
    displayStatus: item.displayStatus as string | undefined,
    priority: String(item.priority ?? ""),
    labels: (item.labels as string[] | undefined) ?? [],
    revision: Number(item.revision ?? 0),
  };
}

export function addTask(cwd: string, title: string, opts: { agent?: string; labels?: string[] } = {}): string {
  const r = ok(["add", "--title", title, ...(opts.labels ?? []).flatMap((l) => ["--label", l]), "--json"], { cwd, agent: opts.agent });
  const id = (r.json as { task?: { displayId?: string } } | undefined)?.task?.displayId;
  if (!id) throw new Error(`aghub add: no display id in the reply:\n${r.stdout}`);
  return id;
}

/**
 * Seeds project DM (250 tasks of mixed statuses) and an unconfirmed project UP. Idempotent: the first call seeds.
 * Returns DM's `--cwd`.
 */
export function seedSlice(): string {
  const root = readState().root;
  const cs = join(root, "repo-DM");
  const projects = ok(["projects", "--json"]).json as { projects?: { key: string }[] } | undefined;
  const keys = new Set((projects?.projects ?? []).map((p) => p.key));
  if (!keys.has("DM")) {
    seedProject("DM", "Demo Project");
    const rows: { title: string; status?: string; labels?: string[] }[] = [];
    const pad = (n: number) => String(n).padStart(3, "0");
    for (let i = 1; i <= 200; i++) rows.push({ title: `Seed task ${pad(i)}` });
    for (let i = 1; i <= 15; i++) rows.push({ title: `Seed waiting ${pad(i)}` });
    for (let i = 1; i <= 5; i++) rows.push({ title: `Seed decision ${pad(i)}`, labels: ["needs-owner"] });
    for (let i = 1; i <= 10; i++) rows.push({ title: `Seed watch ${pad(i)}`, status: "watch" });
    for (let i = 1; i <= 15; i++) rows.push({ title: `Seed done ${pad(i)}`, status: "done" });
    for (let i = 1; i <= 5; i++) rows.push({ title: `Seed dropped ${pad(i)}`, status: "dropped" });
    seedTasks(cs, "DM", rows);
  }
  if (!keys.has("UP")) {
    const up = join(root, "repo-UP");
    mkdirSync(up, { recursive: true });
    ok(["project", "add", "--key", "UP", "--name", "Unconfirmed probe", "--path", up], { agent: "claude" });
  }
  return cs;
}

/** The `--status` count: the tasks of the page plus `remaining`, which proto JSON omits when 0. */
export function cliCount(cwd: string, status: string): number {
  const r = ok(["list", "--status", status, "--json"], { cwd });
  const reply = r.json as { tasks?: unknown[]; remaining?: number } | undefined;
  if (!reply) throw new Error(`aghub list --status ${status}: no JSON reply:\n${r.stdout}`);
  return (reply.tasks?.length ?? 0) + (reply.remaining ?? 0);
}

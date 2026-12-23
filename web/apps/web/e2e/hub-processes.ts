// Test hub processes found by command line: a hard-killed run leaves them running, so global setup reaps them. A pid is
// killed only while its command line still names the root.
import { execFileSync, spawnSync } from "node:child_process";
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const runnerFile = (run: string) => join(run, "runner.json");

export function writeRunner(run: string) {
  writeFileSync(runnerFile(run), JSON.stringify({ pid: process.pid }));
}

interface Core {
  pid: number;
  commandLine: string;
}

function cores(pid?: number): Core[] {
  const filter = pid ? `ProcessId=${pid} AND Name='AgentsHub.Core.exe'` : "Name='AgentsHub.Core.exe'";
  const script = `@(Get-CimInstance Win32_Process -Filter "${filter}" | ForEach-Object { [pscustomobject]@{ pid = $_.ProcessId; commandLine = [string]$_.CommandLine } }) | ConvertTo-Json -Compress -AsArray`;
  const out = execFileSync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", script], { encoding: "utf8", windowsHide: true }).trim();
  return out ? (JSON.parse(out) as Core[]) : [];
}

/** Kills `pid` only while it is a core whose command line still contains `mustContain` (a pid the system reused is left alone). */
export function killCore(pid: number, mustContain: string): boolean {
  if (!pid) return false;
  const [core] = cores(pid);
  if (!core || !core.commandLine.toLowerCase().includes(mustContain.toLowerCase())) return false;
  spawnSync("taskkill", ["/PID", String(pid), "/T", "/F"], { windowsHide: true, stdio: "ignore" });
  return true;
}

const alive = (pid: number) => {
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
};

/**
 * Kills cores of earlier runs: those under a smoke temp root that is gone or whose runner is dead. A root without
 * runner.json is left alone. Returns the pids killed.
 */
export function reapOrphans(): number[] {
  const prefix = join(tmpdir(), "aghub-web-e2e-").toLowerCase();
  const killed: number[] = [];
  for (const core of cores()) {
    const data = /--Hub:DataPath=(\S+)/i.exec(core.commandLine)?.[1];
    if (!data || !data.toLowerCase().startsWith(prefix)) continue;
    const end = data.indexOf("\\", prefix.length);
    if (end < 0) continue;
    const run = data.slice(0, end);
    const runner = runnerFile(run);
    const orphan = !existsSync(run) || (existsSync(runner) && !alive((JSON.parse(readFileSync(runner, "utf8")) as { pid: number }).pid));
    if (orphan && killCore(core.pid, `--Hub:DataPath=${data}`)) killed.push(core.pid);
  }
  return killed;
}

import { execFileSync } from "node:child_process";
import { existsSync, mkdtempSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { aghubExe } from "./aghub";
import { atlasSeedExe, coreExe, graphSeedExe, memorySeedExe, repo, seedExe, webRoot } from "./hub";
import { reapOrphans, writeRunner } from "./hub-processes";
import { seedTemplate } from "./worker-hub";

// Builds the tools once and makes the run's root; each worker seeds and starts its own hub under it.
export default async function globalSetup() {
  if (!existsSync(join(webRoot, "index.html"))) throw new Error(`${webRoot} has no build: run pnpm --dir web build`);
  // One build for all tools. AGHUB_E2E_TOOLS_BUILT=1 skips it when the caller has just built the whole solution.
  if (process.env.AGHUB_E2E_TOOLS_BUILT !== "1") execFileSync("dotnet", ["build", resolve(import.meta.dirname, "tools.slnf"), "-nologo", "-v", "q"], { cwd: repo, stdio: "inherit", windowsHide: true });
  const missing = [coreExe, seedExe, memorySeedExe, graphSeedExe, atlasSeedExe, aghubExe].filter((exe) => !existsSync(exe));
  if (missing.length > 0) throw new Error(`not built: ${missing.join(", ")}`);

  // the hubs a hard-killed earlier run left (they outlive their workers)
  const reaped = reapOrphans();
  if (reaped.length > 0) console.warn(`stopped ${reaped.length} test hub(s) of earlier runs: pid ${reaped.join(", ")}`);
  // workers inherit the run's root
  process.env.AGHUB_E2E_RUN = mkdtempSync(join(tmpdir(), "aghub-web-e2e-"));
  writeRunner(process.env.AGHUB_E2E_RUN);
  delete process.env.AGHUB_E2E_STATE;
  delete process.env.AGHUB_E2E_SLOT;
  await seedTemplate();
}

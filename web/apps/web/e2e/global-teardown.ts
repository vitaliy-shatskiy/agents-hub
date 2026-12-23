import { existsSync, readdirSync, readFileSync, rmSync } from "node:fs";
import { join } from "node:path";
import { runRoot, stopHub, type HubState } from "./hub";

// Stops every worker's hub (they outlive their workers) and removes the run's root.
export default async function globalTeardown() {
  const run = runRoot();
  for (const slot of existsSync(run) ? readdirSync(run) : []) {
    const file = join(run, slot, "state.json");
    if (existsSync(file)) stopHub(JSON.parse(readFileSync(file, "utf8")) as HubState);
  }
  // the hubs' files close with their processes; a second try covers a slow exit
  for (let i = 0; i < 20; i++) {
    try {
      rmSync(run, { recursive: true, force: true });
      return;
    } catch {
      await new Promise((r) => setTimeout(r, 250));
    }
  }
}

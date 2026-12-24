import { defineConfig, devices } from "@playwright/test";
import { playwrightWorkers, thisMachine } from "./e2e/workers";

// Desktop sizes (D101, D115) in as many workers as the machine allows (e2e/workers.ts; AH_PW_WORKERS overrides), each
// with its own test hub. A serial file stays in one worker; other files are fully parallel, so a test never relies on an
// earlier one of its file.
// The count is fixed in the runner: workers load this file again with less free memory.
process.env.AH_PW_WORKERS = String(playwrightWorkers(process.env, thisMachine()));
// 1920x1080 runs every spec; 2560x1440 only those asserting geometry at the project's own viewport.
const atEveryViewport = ["drag-resize", "atlas", "graph", "tasks", "waiting", "snippet", "facts", "memcard"].map((name) => `**/${name}.spec.ts`);
export default defineConfig({
  testDir: "e2e",
  workers: Number(process.env.AH_PW_WORKERS),
  fullyParallel: true,
  timeout: 90_000,
  expect: { timeout: 10_000 },
  reporter: [["list"]],
  globalSetup: "./e2e/global-setup.ts",
  globalTeardown: "./e2e/global-teardown.ts",
  use: { ...devices["Desktop Chrome"], browserName: "chromium", trace: "off" },
  projects: [
    { name: "2560x1440", use: { viewport: { width: 2560, height: 1440 } }, testMatch: atEveryViewport },
    { name: "1920x1080", use: { viewport: { width: 1920, height: 1080 } } },
  ],
});

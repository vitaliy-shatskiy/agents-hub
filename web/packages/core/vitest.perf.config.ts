import { defineConfig } from "vitest/config";

// The timing run (`pnpm --dir web perf`): *.perf.ts files only.
export default defineConfig({ test: { include: ["src/**/*.perf.ts"], fileParallelism: false, testTimeout: 60_000, silent: false } });

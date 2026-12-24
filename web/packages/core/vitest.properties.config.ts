import { defineConfig } from "vitest/config";

// The full property run (`pnpm --dir web properties`): 1,000 runs a property.
export default defineConfig({ test: { include: ["src/**/*.properties.test.ts"], env: { LAYOUT_PROPERTY_RUNS: "1000" }, testTimeout: 180_000 } });

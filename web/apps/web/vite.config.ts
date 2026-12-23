import { resolve } from "node:path";
import babel from "@rolldown/plugin-babel";
import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";
import { ahIcons, persistedMap } from "./build/plugins";

const here = import.meta.dirname;

export default defineConfig({
  // babel-plugin-relay turns each graphql`` tag into an import of the compiler's artifact.
  plugins: [react(), babel({ plugins: ["relay"] }), tailwindcss(), persistedMap(resolve(here, "persisted-operations.json")), ahIcons(resolve(here, "src/design/bundle.js"))],
  // css: the pressed-state sheet is loaded in jsdom, so tests can read computed style.
  // maxWorkers: core's vitest runs beside this one; a higher share starves plain tests into their timeout.
  // projects: unit and integration (*.integration.ts); both use the 60 s hang guard, so a deadline test runs on fake
  // timers with its own limit.
  test: {
    maxWorkers: "50%",
    setupFiles: ["src/test-setup.ts"],
    css: { include: [/ui[\\/]pressed\.css$/] },
    projects: [
      { extends: true, test: { name: "unit", include: ["src/**/*.test.{ts,tsx}", "build/**/*.test.ts", "e2e/live/*.unit.ts"], testTimeout: 60_000, hookTimeout: 60_000 } },
      { extends: true, test: { name: "integration", include: ["e2e/live/*.integration.ts"], testTimeout: 60_000, hookTimeout: 60_000 } },
    ],
  },
});

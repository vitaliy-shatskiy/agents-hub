import { defineConfig } from "vite";

/** One file Node runs (`aghub atlas view` ships it beside aghub.exe): the view functions of @agentshub/core bundled in, nothing external
 * but Node's own modules. */
export default defineConfig({
  build: {
    ssr: "src/main.ts",
    target: "node24",
    outDir: "dist",
    emptyOutDir: true,
    minify: false,
    rollupOptions: { output: { entryFileNames: "atlas-view.mjs", format: "es" } },
  },
  ssr: { noExternal: true, target: "node" },
});

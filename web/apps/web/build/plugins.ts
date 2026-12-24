import { existsSync, readFileSync } from "node:fs";
import type { Plugin } from "vite";

/** The relay compiler's id -> text map goes into dist/, where the hub's persisted-operation store reads it. */
export const persistedMap = (file: string): Plugin => ({
  name: "agentshub-persisted-operations",
  apply: "build",
  generateBundle() {
    if (!existsSync(file)) throw new Error(`${file} is missing: run pnpm relay`);
    this.emitFile({ type: "asset", fileName: "persisted-operations.json", source: readFileSync(file) });
  },
});

const virtualId = "virtual:ah-icons";
const resolvedId = "\0" + virtualId;

/**
 * `virtual:ah-icons`: the icon set of the synced design bundle (name -> size -> [fill, svg markup]); the bundle itself
 * is never shipped (D102).
 */
export const ahIcons = (bundle: string): Plugin => ({
  name: "agentshub-icons",
  resolveId: (id) => (id === virtualId ? resolvedId : undefined),
  load(id) {
    if (id !== resolvedId) return undefined;
    if (!existsSync(bundle)) throw new Error(`${bundle} is missing: run pnpm sync-design`);
    const json = /^\s*var ICONS = (\{.*\});\s*$/m.exec(readFileSync(bundle, "utf8"))?.[1];
    if (!json) throw new Error(`${bundle} holds no icon data (var ICONS = {...};)`);
    return `export default ${JSON.stringify(JSON.parse(json))};`;
  },
});

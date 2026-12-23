import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { describe, expect, it } from "vitest";

/** Operation ids in the relay compiler's artifacts under `src` that the persisted map does not hold. */
function missingIds(src, mapFile) {
  const ids = [];
  const walk = (dir) => {
    for (const e of readdirSync(dir, { withFileTypes: true })) {
      const p = join(dir, e.name);
      if (e.isDirectory()) {
        if (e.name !== "node_modules" && e.name !== "design") walk(p);
      } else if (dir.endsWith("__generated__") && e.name.endsWith(".graphql.ts")) for (const m of readFileSync(p, "utf8").matchAll(/"id":\s*"([0-9a-f]{32,64})"/g)) ids.push(m[1]);
    }
  };
  walk(src);
  const map = existsSync(mapFile) ? JSON.parse(readFileSync(mapFile, "utf8")) : {};
  return ids.filter((id) => !(id in map));
}

const artifact = (id) => `const node = { "params": { "cacheID": "c", "id": "${id}", "metadata": {}, "name": "Q", "operationKind": "query", "text": null } };`;

describe("persisted map", () => {
  it("names an artifact id the map lacks, and an absent map", () => {
    const root = mkdtempSync(join(tmpdir(), "persisted-map-"));
    try {
      const gen = join(root, "src/shell/__generated__");
      mkdirSync(gen, { recursive: true });
      const known = "a".repeat(64),
        unknown = "b".repeat(64);
      writeFileSync(join(gen, "AQuery.graphql.ts"), artifact(known));
      writeFileSync(join(gen, "BQuery.graphql.ts"), artifact(unknown));
      const map = join(root, "persisted-operations.json");
      expect(missingIds(join(root, "src"), map)).toEqual([known, unknown]);
      writeFileSync(map, JSON.stringify({ [known]: "query AQuery { viewer { name } }" }));
      expect(missingIds(join(root, "src"), map)).toEqual([unknown]);
    } finally {
      rmSync(root, { recursive: true, force: true });
    }
  });

  it("every operation the web app builds is in its persisted map", () => {
    const app = resolve(import.meta.dirname, "../apps/web");
    expect(missingIds(join(app, "src"), join(app, "persisted-operations.json"))).toEqual([]);
  });
});

// Run with `node --test`; the name keeps it out of Playwright's testMatch.
import assert from "node:assert/strict";
import { mkdirSync, mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { buildMap, decodeMappings, defaultOut, toLineRanges } from "./build-map.mjs";
import { executedRanges } from "./ranges.ts";

test("VLQ: two lines, the second one original line further", () => {
  assert.deepEqual(decodeMappings("AAAA;AACA"), [
    [0, 0, 0, 0],
    [1, 0, 0, 1],
  ]);
  assert.deepEqual(decodeMappings("AAAA,KAAK"), [
    [0, 0, 0, 0],
    [0, 5, 0, 0],
  ]);
});

test("executed ranges: an uncalled inner function and a skipped branch are cut out", () => {
  const r = executedRanges([
    { ranges: [{ startOffset: 0, endOffset: 100, count: 1 }] },
    { ranges: [{ startOffset: 10, endOffset: 30, count: 0 }] },
    {
      ranges: [
        { startOffset: 40, endOffset: 60, count: 2 },
        { startOffset: 45, endOffset: 50, count: 0 },
      ],
    },
  ]);
  assert.deepEqual(r, [
    [0, 10],
    [30, 45],
    [50, 100],
  ]);
  assert.deepEqual(executedRanges([{ ranges: [{ startOffset: 0, endOffset: 9, count: 0 }] }]), []);
});

test("line ranges merge neighbours", () =>
  assert.deepEqual(toLineRanges([5, 1, 2, 3, 9]), [
    [1, 3],
    [5, 5],
    [9, 9],
  ]));

test("default out: env first", () => {
  assert.equal(defaultOut({ AGENTSHUB_PW_MAP: "x.json" }), "x.json");
  assert.match(defaultOut({ LOCALAPPDATA: "L" }), /agentshub-affected[\\/]pw-map\.json$/);
});

function site() {
  const repo = mkdtempSync(join(tmpdir(), "pwmap-"));
  const web = join(repo, "web/apps/web/dist");
  mkdirSync(join(web, "assets"), { recursive: true });
  // gen line 0 -> src/a.ts line 1; gen line 1 -> src/a.ts line 5; gen line 2 -> src/b.ts line 2; a node_modules source is skipped
  const text = "a();\nb();\nc();\nd();\n//# sourceMappingURL=main.js.map\n";
  writeFileSync(join(web, "assets/main.js"), text);
  writeFileSync(join(web, "assets/main.js.map"), JSON.stringify({ version: 3, sources: ["../../src/a.ts", join(repo, "web/apps/web/src/b.ts").replaceAll("\\", "/"), "../../../../node_modules/x/i.js"], mappings: "AAAA;AAIA;ACHA;ACAA" }));
  writeFileSync(join(web, "assets/nomap.js"), "x();\n");
  return { repo, web, len: text.length };
}

test("map: specs and routes by executed line; failed spec left out; unmapped bundle counted", () => {
  const { repo, web, len } = site();
  const url = "http://127.0.0.1:1/assets/main.js";
  const records = [
    {
      t: "take",
      spec: "e2e/one.spec.ts",
      routes: ["/tasks"],
      cov: [
        { url, len, ranges: [[0, 4]] },
        { url: "http://127.0.0.1:1/assets/nomap.js", len: 5, ranges: [[0, 4]] },
      ],
    },
    { t: "take", spec: "e2e/two.spec.ts", routes: ["/facts", "/graph"], cov: [{ url, len, ranges: [[5, 14]] }] },
    { t: "take", spec: "e2e/bad.spec.ts", routes: ["/x"], cov: [{ url, len, ranges: [[0, 20]] }] },
    { t: "test", spec: "e2e/one.spec.ts", status: "passed", expected: "passed" },
    { t: "test", spec: "e2e/two.spec.ts", status: "passed", expected: "passed" },
    { t: "test", spec: "e2e/bad.spec.ts", status: "failed", expected: "passed" },
    { t: "test", spec: "e2e/seed.spec.ts", status: "passed", expected: "passed" },
  ];
  const m = buildMap(records, { webRoot: web, repoRoot: repo });
  assert.deepEqual(m.specs["e2e/one.spec.ts"], { "web/apps/web/src/a.ts": [[1, 1]] });
  assert.deepEqual(m.specs["e2e/two.spec.ts"], { "web/apps/web/src/a.ts": [[5, 5]], "web/apps/web/src/b.ts": [[2, 2]] });
  assert.deepEqual(m.specs["e2e/seed.spec.ts"], {}, "a spec that ran and executed nothing is measured, empty");
  assert.equal(m.specs["e2e/bad.spec.ts"], undefined);
  assert.deepEqual(m.failedSpecs, ["e2e/bad.spec.ts"]);
  assert.deepEqual(m.routes["/graph"], m.routes["/facts"]);
  assert.deepEqual(m.routes["/tasks"], { "web/apps/web/src/a.ts": [[1, 1]] });
  assert.deepEqual(
    m.unmappedBundles.map((u) => u.why),
    ["no source map"],
  );
});

test("map: a bundle whose length differs from the run's maps nothing", () => {
  const { repo, web, len } = site();
  const m = buildMap(
    [
      { t: "take", spec: "e2e/one.spec.ts", routes: ["/"], cov: [{ url: "http://h/assets/main.js", len: len + 1, ranges: [[0, 4]] }] },
      { t: "test", spec: "e2e/one.spec.ts", status: "passed", expected: "passed" },
    ],
    { webRoot: web, repoRoot: repo },
  );
  assert.deepEqual(m.specs["e2e/one.spec.ts"], {});
  assert.equal(m.unmappedBundles.length, 1);
});

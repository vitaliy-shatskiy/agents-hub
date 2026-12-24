import fc from "fast-check";
import { describe, expect, it } from "vitest";
import { selectLayout } from "./select";
import { layoutTables, type TableLayoutInput } from "./tables";
import { boxOverlaps, edgeBuckets, labelProblems, lineProblems, outOfCanvas } from "./testing/audit";
import { bandLineProblems } from "./testing/bands";
import { mulberry32 } from "./testing/graphs";
import { generateTables } from "./testing/tables";
import type { GraphLayout, Id, PlateOf } from "./types";

/** Any module: `generateTables` (3 to 40 tables, 0 to 3 outside, references self, soft and from keys) at any width and cap. */
const arbCase = fc
  .record({ seed: fc.integer(), width: fc.integer({ min: 900, max: 2560 }), edgeCap: fc.integer({ min: 1, max: 60 }), maxRows: fc.integer({ min: 4, max: 16 }), sel: fc.nat() })
  .map((p) => ({ i: { ...generateTables(p.seed), viewport: { width: p.width, height: 1080 }, edgeCap: p.edgeCap, maxRows: p.maxRows }, sel: p.sel }));
type Case = { i: TableLayoutInput; sel: number };

const plate: PlateOf = (x) => {
  const text = x.headA || x.headB ? "references" : "soft reference";
  return { text, width: text.length * 7 + 12 };
};
const pick = (l: GraphLayout, sel: number): Id => (l.nodes[sel % l.nodes.length] as GraphLayout["nodes"][number]).id;
const T = 180_000;
// `pnpm test` runs 300 per property, `pnpm --dir web properties` 1,000.
const RUNS = Number(process.env.LAYOUT_PROPERTY_RUNS ?? 300);
const run = (prop: (c: Case) => void, numRuns = RUNS) => fc.assert(fc.property(arbCase, prop), { seed: 0x3e, numRuns, plugins: [fc.interruptAfterTimeLimit(150_000, { failOnInterrupt: true })] });

describe("table layout properties over generated modules", () => {
  it(
    "no two boxes intersect; every box inside the canvas",
    () =>
      run(({ i, sel }) => {
        const l = layoutTables(i);
        expect(boxOverlaps(l)).toEqual([]);
        expect(outOfCanvas(l, selectLayout(l, { selected: pick(l, sel) }, plate))).toEqual([]);
      }),
    T,
  );

  it(
    "no segment enters a table it does not end on or runs along an edge; no collinear overlap between lines that share no end; all integer and orthogonal; labels clean",
    () =>
      run(({ i, sel }) => {
        const l = layoutTables(i);
        const base = l.lines.filter((x) => !x.capped);
        expect(bandLineProblems(l, l.lines)).toEqual([]);
        expect(lineProblems(base, l)).toEqual([]);
        const s = selectLayout(l, { selected: pick(l, sel) }, plate);
        expect(lineProblems(s.lines, l)).toEqual([]);
        expect(labelProblems(l, s, plate)).toEqual([]);
        expect(labelProblems(l, selectLayout(l, { selected: null }, plate), plate)).toEqual([]);
      }),
    T,
  );

  it(
    "counts sum: nodes total = tables; edges total = drawn + capped, the buckets = the audit's",
    () =>
      run(({ i }) => {
        const l = layoutTables(i);
        const n = l.counts.nodes;
        expect([n.total, n.drawn, l.nodes.length]).toEqual([i.tables.length, i.tables.length, i.tables.length]);
        const e = l.counts.edges;
        const b = edgeBuckets({ edges: i.refs }, l, () => false);
        expect([e.total, e.drawn, e.held.cap, e.drawn + e.held.cap, e.aggregated, e.held.jump, e.held.inside, e.held.quiet]).toEqual([i.refs.length, b.drawn.size, b.cap.size, i.refs.length, 0, 0, 0, 0]);
        expect(e.lines).toBe(Math.min(i.edgeCap, i.refs.length));
      }),
    T,
  );

  it(
    "shuffled references, same JSON",
    () =>
      run(({ i, sel }) => {
        const rnd = mulberry32(sel);
        const refs = [...i.refs];
        for (let k = refs.length - 1; k > 0; k--) {
          const j = Math.floor(rnd() * (k + 1));
          [refs[k], refs[j]] = [refs[j] as (typeof refs)[number], refs[k] as (typeof refs)[number]];
        }
        expect(JSON.stringify(layoutTables({ ...i, refs }))).toBe(JSON.stringify(layoutTables(i)));
      }),
    T,
  );
});

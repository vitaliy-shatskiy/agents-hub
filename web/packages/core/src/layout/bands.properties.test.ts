import fc from "fast-check";
import { beforeAll, describe, expect, it } from "vitest";
import { layoutBands, layoutBandsAt, type BandLayoutInput } from "./bands";
import { selectLayout } from "./select";
import { labelProblems, lineProblems, outOfCanvas } from "./testing/audit";
import { bandBoxProblems, bandBuckets, bandLineProblems, bandPlate, generateBands, shuffleBands } from "./testing/bands";
import { sharedCases } from "./testing/shared";
import type { GraphLayout, Id } from "./types";

/** Any band canvas: 1 to 5 bands, 1 to 13 groups (one nested or not), up to 160 nodes and 240 edges (self edges or not), every option. */
const small = fc.record({
  seed: fc.integer(),
  axis: fc.constantFrom("rows" as const, "columns" as const),
  bands: fc.integer({ min: 1, max: 5 }),
  groups: fc.integer({ min: 1, max: 13 }),
  nodes: fc.integer({ min: 1, max: 160 }),
  edges: fc.integer({ min: 0, max: 240 }),
  nested: fc.boolean(),
  selfEdges: fc.boolean(),
  zoom: fc.constantFrom("far" as const, "middle" as const, "near" as const),
  wrap: fc.constantFrom(undefined, "fit" as const, 1, 2, 3, 6),
  widths: fc.constantFrom("fixed" as const, "fit" as const),
  split: fc.boolean(),
  rank: fc.constantFrom("default" as const, "diff-first" as const),
  width: fc.integer({ min: 900, max: 2560 }),
  height: fc.integer({ min: 700, max: 1440 }),
  edgeCap: fc.integer({ min: 1, max: 60 }),
  sel: fc.nat(),
});
/** The landscape's size: 13 groups in 4 bands, 400 to 600 nodes. */
const large = small.chain((p) => fc.record({ nodes: fc.integer({ min: 400, max: 600 }), edges: fc.integer({ min: 500, max: 800 }) }).map((q) => ({ ...p, ...q, groups: 13, bands: 4, zoom: "far" as const })));
type Params = typeof small extends fc.Arbitrary<infer T> ? T : never;
type Case = { i: BandLayoutInput; sel: number };
const makeCase = (p: Params): Case => {
  const g = generateBands(p.seed, { axis: p.axis, bands: p.bands, groups: p.groups, nodes: p.nodes, edges: p.edges, nested: p.nested, selfEdges: p.selfEdges });
  const i: BandLayoutInput = {
    ...g,
    zoom: p.zoom,
    widths: p.widths,
    rank: p.rank,
    viewport: { width: p.width, height: p.height },
    edgeCap: p.edgeCap,
    ...(p.wrap !== undefined ? { wrap: p.wrap } : {}),
    ...(p.split && p.axis === "columns" ? { split: true } : {}),
  };
  return { i, sel: p.sel };
};
// One case per parameter set, laid out once and frozen.
const { toCase, layoutOf } = sharedCases(makeCase, (c: Case) => layoutBands(c.i));
const arbCase = fc.oneof({ weight: 19, arbitrary: small }, { weight: 1, arbitrary: large }).map(toCase);

const pick = (l: GraphLayout, sel: number): Id => (l.nodes[sel % l.nodes.length] as GraphLayout["nodes"][number]).id;
const T = 180_000;
// Fixed seed, bounded by time; `pnpm test` runs 300 per property, `pnpm --dir web properties` 1,000.
const RUNS = Number(process.env.LAYOUT_PROPERTY_RUNS ?? 300);
const run = (prop: (c: Case, l: GraphLayout) => void, numRuns = RUNS) =>
  fc.assert(
    fc.property(arbCase, (c) => prop(c, layoutOf(c))),
    { seed: 0x3e, numRuns, plugins: [fc.interruptAfterTimeLimit(150_000, { failOnInterrupt: true })] },
  );

/** The width step `layoutBands` took cut the label zones: a node narrower than the last step, or 176 wide and not the uncut 176 layout. */
function cutOf(i: BandLayoutInput, l: GraphLayout): boolean {
  if (i.axis !== "columns" || i.widths !== "fit") return false;
  const w = l.nodes[0]?.box.w;
  if (w === undefined || w > 176) return false;
  if (w < 176) return true;
  const json = JSON.stringify(l);
  return [false, true].every((tight) => JSON.stringify(layoutBandsAt(i, { nodeW: 176, cut: false }, tight)) !== json);
}
/** The rows of a column moved `rowGapTight` (8) closer: two nodes of one group above one another 8 px apart. */
function tightOf(l: GraphLayout): boolean {
  const byCol = new Map<string, GraphLayout["nodes"][number][]>();
  for (const n of l.nodes) byCol.set(`${n.group ?? ""}@${n.box.x}`, [...(byCol.get(`${n.group ?? ""}@${n.box.x}`) ?? []), n]);
  for (const list of byCol.values()) {
    const s = [...list].sort((a, b) => a.box.y - b.box.y);
    for (let k = 1; k < s.length; k++) if ((s[k] as { box: { y: number } }).box.y - ((s[k - 1] as { box: { y: number; h: number } }).box.y + (s[k - 1] as { box: { h: number } }).box.h) === 8) return true;
  }
  return false;
}

describe("band layout properties over generated inputs", () => {
  let mix: readonly Case[] = [];
  beforeAll(() => {
    mix = fc.sample(arbCase, { seed: 0x3e, numRuns: 1000 });
    for (const c of mix) layoutOf(c);
  }, T);

  it(
    "the case mix: nested groups and stacks in >= 20 % of 1,000 cases, cut zones >= 5 %, tightened rows >= 3 %, the landscape's size >= 3 %, self edges >= 10 %",
    () => {
      const shares = { nested: 0, stacks: 0, cut: 0, tight: 0, large: 0, self: 0 };
      expect(mix).toHaveLength(1000);
      for (const c of mix) {
        const l = layoutOf(c);
        if (l.groups.some((g) => g.parent !== undefined)) shares.nested++;
        if (l.nodes.some((n) => n.kind === "stack")) shares.stacks++;
        if (cutOf(c.i, l)) shares.cut++;
        if (tightOf(l)) shares.tight++;
        if (c.i.nodes.length >= 400) shares.large++;
        if (c.i.edges.some((e) => e.from === e.to)) shares.self++;
      }
      expect(shares.nested).toBeGreaterThanOrEqual(200);
      expect(shares.stacks).toBeGreaterThanOrEqual(200);
      expect(shares.cut).toBeGreaterThanOrEqual(50);
      expect(shares.tight).toBeGreaterThanOrEqual(30);
      expect(shares.large).toBeGreaterThanOrEqual(30);
      expect(shares.self).toBeGreaterThanOrEqual(100);
    },
    T,
  );

  it(
    "no two node boxes intersect; groups never overlap and hold only their members",
    () =>
      run((_c, l) => {
        expect(bandBoxProblems(l)).toEqual([]);
      }),
    T,
  );

  it(
    "no segment enters a box it does not end on; no collinear overlap between lines that share no end; all integer and orthogonal",
    () =>
      run(({ sel }, l) => {
        const base = l.lines.filter((x) => !x.capped && !x.quiet);
        expect(bandLineProblems(l, base)).toEqual([]);
        expect(lineProblems(base, l)).toEqual([]);
        const s = selectLayout(l, { selected: pick(l, sel) }, bandPlate(l));
        expect(bandLineProblems(l, s.lines)).toEqual([]);
        expect(lineProblems(s.lines, l)).toEqual([]);
      }),
    T,
  );

  it(
    "labels inside their zone and the canvas; no label over a node, a group title or a label (nothing and a random node selected)",
    () =>
      run(({ sel }, l) => {
        for (const selected of [null, pick(l, sel)]) expect(labelProblems(l, selectLayout(l, { selected }, bandPlate(l)), bandPlate(l))).toEqual([]);
      }),
    T,
  );

  it(
    "counts sum: nodes total = drawn + stacked = sum(byType); every edge in one bucket, the buckets = the audit's",
    () =>
      run(({ i }, l) => {
        const n = l.counts.nodes;
        expect([n.total, n.drawn + n.stacked, Object.values(n.byType).reduce((s, x) => s + x, 0), n.piled]).toEqual([i.nodes.length, i.nodes.length, i.nodes.length, 0]);
        expect(n.drawn).toBe(l.nodes.filter((x) => x.kind === "node").length);
        const e = l.counts.edges;
        const b = bandBuckets(i, l);
        expect(e).toMatchObject({ total: i.edges.length, drawn: b.drawn.size, aggregated: b.aggregated.size, held: { jump: b.jump.size, inside: b.inside.size, cap: b.cap.size, offPath: 0, quiet: b.quiet.size } });
        expect(e.drawn + e.aggregated + e.held.jump + e.held.inside + e.held.cap + e.held.quiet).toBe(e.total);
        expect(e.lines).toBe(l.lines.filter((x) => !x.capped && !x.quiet).length);
      }),
    T,
  );

  it(
    "shuffled input, same JSON",
    () =>
      run(({ i, sel }, l) => {
        expect(JSON.stringify(layoutBands(shuffleBands(i, sel)))).toBe(JSON.stringify(l));
      }),
    T,
  );

  it(
    "selection never moves a box or a line point and never changes a count",
    () =>
      run(({ sel }, l) => {
        const before = JSON.stringify(l);
        const routed = new Map([...l.lines, ...l.jumps, ...(l.selectLines ?? [])].map((x) => [x.id, x.points]));
        for (const selected of [null, pick(l, sel)]) {
          const s = selectLayout(l, { selected }, bandPlate(l));
          expect(s.counts).toBe(l.counts);
          for (const x of s.lines) expect(x.points).toEqual(routed.get(x.id));
        }
        expect(JSON.stringify(l)).toBe(before);
      }),
    T,
  );

  it(
    "every box inside [0, width] x [0, height]",
    () =>
      run(({ sel }, l) => {
        expect(outOfCanvas(l, selectLayout(l, { selected: pick(l, sel) }, bandPlate(l)))).toEqual([]);
      }),
    T,
  );

  // Known limit: Far does not fit the canvas (about 1188 x 900 at 1920 x 1080) for landscape-sized inputs. The property
  // must fail by returning false; this test turns red the day every input fits.
  it(
    "far at 1920 x 1080 (its canvas, about 1188 x 900) does not yet fit every input of at most 13 groups and 600 nodes (known limit)",
    () => {
      const r = fc.check(
        fc.property(fc.record({ seed: fc.integer(), groups: fc.integer({ min: 1, max: 13 }), bands: fc.integer({ min: 1, max: 4 }), nodes: fc.integer({ min: 1, max: 600 }) }), (p) => {
          const g = generateBands(p.seed, { bands: p.bands, groups: p.groups, nodes: p.nodes, edges: Math.round(p.nodes * 1.4) });
          const l = layoutBands({ ...g, zoom: "far", viewport: { width: 1188, height: 900 } });
          return l.width <= 1188 && l.height <= 900;
        }),
        { seed: 0x3e, numRuns: 1000, endOnFailure: true },
      );
      expect(r.failed).toBe(true);
      expect((r.errorInstance as Error).message).toBe("Property failed by returning false");
    },
    T,
  );
});

import fc from "fast-check";
import { beforeAll, describe, expect, it } from "vitest";
import { layoutGraph } from "./layout";
import { selectLayout } from "./select";
import { boxOverlaps, edgeBuckets, labelProblems, lineProblems, outOfCanvas } from "./testing/audit";
import { generate, shuffle, type GenerateOptions } from "./testing/graphs";
import { sharedCases } from "./testing/shared";
import type { GraphLayout, GraphLayoutInput, Id, Line, PlateOf } from "./types";

const modes = fc.constantFrom("neighbourhood" as const, "impact" as const, "path" as const);
const sideModes = fc.constantFrom("neighbourhood" as const, "impact" as const);
// Densities as whole tenths: fast-check spreads doubles over their bit patterns, which puts nearly every double near 0.
const tenths = (min: number, max: number) => fc.integer({ min, max }).map((d) => d / 10);
const common = {
  seed: fc.integer(),
  depth: fc.integer({ min: 1, max: 4 }),
  zoom: fc.constantFrom("far" as const, "middle" as const, "near" as const),
  width: fc.integer({ min: 720, max: 2560 }),
  open: fc.integer({ min: 0, max: 3 }),
  cap: fc.integer({ min: 1, max: 400 }),
  unicodeNames: fc.boolean(),
  sel: fc.nat(),
  plateBase: fc.integer({ min: 0, max: 40 }), // the plate measure differs per case: no formula fits them all
  plateChar: fc.integer({ min: 1, max: 12 }),
};
/** Three arms: any graph; a dense one (brackets, jumps, parallel lines, port contention); one over the pile limit. */
const arbOptions = fc.oneof(
  { weight: 2, arbitrary: fc.record({ ...common, mode: modes, nodes: fc.integer({ min: 1, max: 200 }), density: tenths(0, 30) }) },
  { weight: 3, arbitrary: fc.record({ ...common, mode: sideModes, nodes: fc.integer({ min: 40, max: 150 }), density: tenths(15, 30) }) },
  { weight: 2, arbitrary: fc.record({ ...common, mode: sideModes, nodes: fc.integer({ min: 152, max: 200 }), density: tenths(0, 30), zoom: fc.constant("near" as const) }) },
);

type Options = GenerateOptions & { seed: number; sel: number; plateBase: number; plateChar: number };
type Case = { i: GraphLayoutInput; sel: number; plate: PlateOf };
const makeCase = (p: Options): Case => ({
  i: generate(p.seed, p),
  sel: p.sel,
  plate: (line: Line) => {
    const text = line.type === "mixed" ? `${line.ids.length} edges` : line.type;
    return { text, width: p.plateBase + p.plateChar * text.length };
  },
});
// One case object per options and one layout per case, frozen: the case mix lays the 1,000 cases out once (beforeAll)
// and every property draws the first 300 (or 1,000) of them again from the same seed.
const { toCase, layoutOf } = sharedCases(makeCase, (c: Case) => layoutGraph(c.i));
const arbCase = arbOptions.map(toCase);

/** The selected node: one of the placed nodes, by the case's own number. */
const pick = (l: GraphLayout, sel: number): Id => (l.nodes[sel % l.nodes.length] as GraphLayout["nodes"][number]).id;

// fast-check stops a property after 25 s and reports seed and path; Vitest's 40 s is the backstop. A returned `false`
// would fail the property.
const run = (prop: (c: Case, l: GraphLayout) => void, numRuns = 300) =>
  fc.assert(
    fc.property(arbCase, (c) => prop(c, layoutOf(c))),
    { seed: 0x3d, numRuns, plugins: [fc.interruptAfterTimeLimit(25_000, { failOnInterrupt: true })] },
  );
const T = 40_000;

/** Every check of the suite on one case. */
function problems({ i, sel, plate }: Case): string[] {
  const l = layoutGraph(i);
  const s = selectLayout(l, { selected: pick(l, sel) }, plate);
  return [...boxOverlaps(l), ...lineProblems(l.lines, l), ...lineProblems(s.lines, l), ...labelProblems(l, s, plate), ...outOfCanvas(l, s)];
}

describe("layout properties over generated graphs", () => {
  let mix: readonly Case[] = [];
  beforeAll(() => {
    mix = fc.sample(arbCase, { seed: 0x3d, numRuns: 1000 });
    for (const c of mix) layoutOf(c);
  }, T);

  it(
    "the case mix: piles, jumps, brackets, parallel lines and five-port nodes each in at least 20 % of 1,000 cases",
    () => {
      const shares = { piled: 0, jumps: 0, brackets: 0, parallel: 0, fivePorts: 0 };
      expect(mix).toHaveLength(1000);
      for (const c of mix) {
        const l = layoutOf(c);
        if (l.counts.nodes.piles > 0) shares.piled++;
        if (l.jumps.length > 0) shares.jumps++;
        if (l.lines.some((x) => x.kind === "bracket")) shares.brackets++;
        if (l.lines.some((x) => x.ids.length > 1)) shares.parallel++;
        if (l.nodes.some((n) => [-16, -8, 0, 8, 16].every((p) => n.ports.includes(p)))) shares.fivePorts++;
      }
      for (const v of Object.values(shares)) expect(v).toBeGreaterThanOrEqual(200);
    },
    T,
  );

  it(
    "no two node boxes intersect; groups hold only their members",
    () =>
      run((_c, l) => {
        expect(boxOverlaps(l)).toEqual([]);
      }, 1000),
    T,
  );

  it(
    "no segment enters a node box; drawn lines that share no end node never overlap collinearly; all integer and orthogonal",
    () =>
      run(({ sel, plate }, l) => {
        expect(lineProblems(l.lines, l)).toEqual([]);
        const s = selectLayout(l, { selected: pick(l, sel) }, plate);
        expect(lineProblems(s.lines, l)).toEqual([]);
      }),
    T,
  );
  // the drawn lines: the base lines, then those plus one node's jumps; jump candidates of different nodes are never drawn together

  it(
    "every line ends where it starts and stops: its first and last points lie on the faces of its two end boxes",
    () =>
      run(({ sel, plate }, l) => {
        const box = new Map(l.nodes.map((n) => [n.id, n.box]));
        const onFace = (p: readonly number[], id: Id) => {
          const b = box.get(id);
          if (!b) return false;
          const [x, y] = p as [number, number];
          const inX = x >= b.x && x <= b.x + b.w;
          const inY = y >= b.y && y <= b.y + b.h;
          return ((x === b.x || x === b.x + b.w) && inY) || ((y === b.y || y === b.y + b.h) && inX);
        };
        const loose = (lines: readonly Line[]) =>
          lines
            .filter((x) => {
              const p = x.points[0] as readonly number[];
              const q = x.points[x.points.length - 1] as readonly number[];
              return !((onFace(p, x.a) && onFace(q, x.b)) || (onFace(p, x.b) && onFace(q, x.a)));
            })
            .map((x) => `${x.kind} ${x.id} ${JSON.stringify([x.points[0], x.points.at(-1)])}`);
        expect(loose(l.lines)).toEqual([]);
        expect(loose(selectLayout(l, { selected: pick(l, sel) }, plate).lines)).toEqual([]);
      }),
    T,
  );
  it(
    "labels inside their zone and the canvas; no label over a node, a group title or a label; box width = plate(line).width",
    () =>
      run(({ sel, plate }, l) => {
        expect(labelProblems(l, selectLayout(l, { selected: pick(l, sel) }, plate), plate)).toEqual([]);
      }),
    T,
  );

  it(
    "counts against the input: nodes total = input.nodes.length; edges total = input.edges.length; buckets = audit.edgeBuckets",
    () =>
      run(({ i }, l) => {
        const n = l.counts.nodes;
        expect(n.total).toBe(i.nodes.length);
        let drawn = 0;
        let piled = 0;
        let stacked = 0;
        for (const p of l.nodes) {
          if (p.kind === "node") drawn++;
          else if (p.kind === "pile" || p.id.startsWith("more:")) piled += p.members?.length ?? 0;
          else stacked += p.members?.length ?? 0;
        }
        expect([n.drawn, n.piled, n.stacked]).toEqual([drawn, piled, stacked]);
        expect(drawn + piled + stacked).toBe(i.nodes.length);
        const byType: Record<string, number> = {};
        for (const x of i.nodes) byType[x.type] = (byType[x.type] ?? 0) + 1;
        expect(n.byType).toEqual(byType);
        const e = l.counts.edges;
        expect(e.total).toBe(i.edges.length);
        const b = edgeBuckets(i, l);
        expect(e).toMatchObject({ drawn: b.drawn.size, aggregated: b.aggregated.size, held: { jump: b.jump.size, inside: b.inside.size, cap: b.cap.size, offPath: b.offPath.size, quiet: 0 } });
        expect(Object.values(b).reduce((s, x) => s + x.size, 0)).toBe(i.edges.length);
        expect(e.lines).toBe(l.lines.filter((x) => !x.capped).length);
      }),
    T,
  );

  it(
    "shuffled input, same JSON",
    () =>
      run(({ i }, l) => {
        expect(JSON.stringify(layoutGraph(shuffle(i, 11)))).toBe(JSON.stringify(l));
      }),
    T,
  );

  it(
    "selection never moves a box or a line point and never changes a count",
    () =>
      run(({ sel, plate }, l) => {
        const before = JSON.stringify(l);
        const routed = new Map([...l.lines, ...l.jumps].map((x) => [x.id, x.points]));
        for (const selected of [null, pick(l, sel)]) {
          const s = selectLayout(l, { selected }, plate);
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
      run(({ sel, plate }, l) => {
        expect(outOfCanvas(l, selectLayout(l, { selected: pick(l, sel) }, plate))).toEqual([]);
      }),
    T,
  );
});

describe("a dense 1,000-node walk (the server's caps: 1,000 nodes, about 4,000 edges)", () => {
  const big = (zoom: "near" | "middle" | "far", seed: number) => generate(seed, { nodes: 1000, density: 3, mode: "neighbourhood", depth: 3, zoom, open: 2 });
  for (const zoom of ["near", "middle", "far"] as const)
    it(
      `${zoom}: every check passes, buckets add up, shuffled input gives the same JSON`,
      () => {
        const i = big(zoom, 9);
        expect(i.edges.length).toBeGreaterThanOrEqual(3990);
        const c: Case = { i, sel: 17, plate: (line) => ({ text: line.type, width: 9 + 6 * line.type.length }) };
        expect(problems(c)).toEqual([]);
        const l = layoutGraph(i);
        for (const n of l.nodes) if (l.jumps.some((j) => j.a === n.id || j.b === n.id)) expect(lineProblems(selectLayout(l, { selected: n.id }, c.plate).lines, l)).toEqual([]);
        const b = edgeBuckets(i, l);
        expect(Object.values(b).reduce((s, x) => s + x.size, 0)).toBe(i.edges.length);
        expect(JSON.stringify(layoutGraph(shuffle(i, 5)))).toBe(JSON.stringify(l));
      },
      T,
    );
});

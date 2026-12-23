import { describe, expect, it } from "vitest";
import { bandWidthSteps, bandZoneRounds, fitBandLevel, gapOwners, layoutBands, layoutBandsAt, pairKey, type BandEdgeIn, type BandGroupIn, type BandLayoutInput, type BandNodeIn } from "./bands";
import { busOwner, nearerFocus, type LaneContext } from "./lanes";
import { layoutGraph } from "./layout";
import { selectLayout } from "./select";
import { labelProblems, lineProblems, outOfCanvas, plateDrops } from "./testing/audit";
import { bandBase, bandBoxProblems, bandPlate, bandBuckets, bandLineProblems, be, bg, bn, deployment, generateBands, hooks, intoOne, landscape, twoBands, withBandDegrees } from "./testing/bands";
import { expectGolden } from "./testing/golden";
import { piled401, plateStub } from "./testing/graphs";
import { toSvg } from "./testing/svg";
import type { Box, GraphLayout, Id, Line, Point } from "./types";

const lineOf = (l: GraphLayout, id: Id) => [...l.lines, ...l.jumps].find((x) => x.id === id);
const nodeOf = (l: GraphLayout, id: Id) => l.nodes.find((n) => n.id === id);
const boxOfEnd = (l: GraphLayout, end: Id): Box => (end.startsWith("group:") ? l.groups.find((g) => g.id === end.slice(6))?.box : nodeOf(l, end)?.box) as Box;
const onEdge = (p: readonly [number, number], b: Box) => ((p[0] === b.x || p[0] === b.x + b.w) && p[1] >= b.y && p[1] <= b.y + b.h) || ((p[1] === b.y || p[1] === b.y + b.h) && p[0] >= b.x && p[0] <= b.x + b.w);

/** One group of twelve nodes n00..n11, degree = its number, optionally flagged. */
function twelve(flagged: readonly number[] = []): BandLayoutInput {
  const nodes: BandNodeIn[] = Array.from({ length: 12 }, (_, k) => bn(`n${String(k).padStart(2, "0")}`, "g:a", { degree: k, ...(flagged.includes(k) ? { flag: 1 } : {}) }));
  return { ...bandBase(), groups: [bg("g:a", 0, 0)], nodes, edges: [] };
}

/** Band 0: 45 nodes on one grid line, each its own end, the k-th with 1 + k mod 3 edges to its twin in band 1; plus g:x (90 nodes, two grid lines at 45 a line: none alone in its grid column) with ten edges to t00. */
function fortySix(): BandLayoutInput {
  const pad = (k: number) => String(k).padStart(2, "0");
  const groups = [bg("g:s", 0, 0), bg("g:x", 0, 1), bg("g:t", 1, 0)];
  const nodes = [...Array.from({ length: 45 }, (_, k) => bn(`s${pad(k)}`, "g:s")), ...Array.from({ length: 45 }, (_, k) => bn(`t${pad(k)}`, "g:t")), ...Array.from({ length: 90 }, (_, k) => bn(`x${pad(k)}`, "g:x"))];
  const edges = [];
  for (let k = 0; k < 45; k++) for (let j = 0; j <= k % 3; j++) edges.push(be(`e:${pad(k)}:${j}`, `s${pad(k)}`, `t${pad(k)}`));
  for (let j = 0; j < 10; j++) edges.push(be(`e:x:${j}`, `x0${j % 4}`, "t00"));
  return withBandDegrees({ ...bandBase(), groups, nodes, edges });
}
/** g:s and g:t on one grid line each (every node alone in its grid column), g:x on two. */
const fortySixLaid = (o: Partial<BandLayoutInput> = {}) => {
  const i = { ...fortySix(), ...o };
  return { i, l: layoutBands({ ...i, wrap: 45 }) };
};

describe("band layout", () => {
  it("refuses a node of a missing group, a group nested twice, an edge to a missing node", () => {
    const ok = twoBands();
    expect(() => layoutBands({ ...ok, nodes: [...ok.nodes, bn("z1", "g:none")] })).toThrow(RangeError);
    expect(() => layoutBands({ ...ok, groups: [...ok.groups, bg("g:p", 0, 5), bg("g:q", 0, 6, { parent: "g:p" }), bg("g:r", 0, 7, { parent: "g:q" })] })).toThrow(RangeError);
    expect(() => layoutBands({ ...ok, edges: [...ok.edges, be("e:bad", "a1", "nobody")] })).toThrow(RangeError);
    expect(() => layoutBands({ ...ok, groups: [...ok.groups, bg("g:h", 0.5, 9)] })).toThrow(RangeError);
    expect(() => layoutBands({ ...ok, nodes: [...ok.nodes, bn("a1", "g:b")] })).toThrow(RangeError);
    expect(() => layoutBands(ok)).not.toThrow();
    // "|" joins a line's ends into its id: a node "q|quiet" would merge the quiet and the normal line of p - q
    expect(() => layoutBands({ ...ok, nodes: [...ok.nodes, bn("d1|quiet", "g:d")] })).toThrow(RangeError);
    expect(() => layoutBands({ ...ok, groups: [...ok.groups, bg("g|x", 0, 9)] })).toThrow(RangeError);
  });

  it("far keeps 3 per group by flag, then degree; middle 8; near all; the rest one +N more stack per group", () => {
    const plain = (l: GraphLayout) =>
      l.nodes
        .filter((n) => n.kind === "node")
        .map((n) => n.id)
        .sort();
    const far = layoutBands({ ...twelve(), zoom: "far" });
    expect(plain(far)).toEqual(["n09", "n10", "n11"]);
    expect(far.nodes.filter((n) => n.kind === "stack")).toMatchObject([{ id: "stack:g:a", count: 9, group: "g:a" }]);
    expect(far.counts.nodes).toMatchObject({ total: 12, drawn: 3, stacked: 9 });
    const middle = layoutBands({ ...twelve(), zoom: "middle" });
    expect(plain(middle)).toEqual(["n04", "n05", "n06", "n07", "n08", "n09", "n10", "n11"]);
    expect(nodeOf(middle, "stack:g:a")).toMatchObject({ count: 4, members: ["n00", "n01", "n02", "n03"] });
    const near = layoutBands({ ...twelve(), zoom: "near" });
    expect(plain(near)).toHaveLength(12);
    expect(near.nodes.some((n) => n.kind === "stack")).toBe(false);
    expect(near.counts.nodes).toMatchObject({ total: 12, drawn: 12, stacked: 0 });
  });

  it("flagged nodes rank first inside K at every level; flagged nodes past K are counted on the stack (flag = k)", () => {
    const i = twelve([0, 1, 2, 3, 5]);
    const far = layoutBands({ ...i, zoom: "far" });
    expect(
      far.nodes
        .filter((n) => n.kind === "node")
        .map((n) => n.id)
        .sort(),
    ).toEqual(["n02", "n03", "n05"]);
    expect(nodeOf(far, "stack:g:a")).toMatchObject({ count: 9, flag: 2 });
    const middle = layoutBands({ ...i, zoom: "middle" });
    expect(
      middle.nodes
        .filter((n) => n.kind === "node")
        .map((n) => n.id)
        .sort(),
    ).toEqual(["n00", "n01", "n02", "n03", "n05", "n09", "n10", "n11"]);
    expect("flag" in (nodeOf(middle, "stack:g:a") ?? {})).toBe(false);
    expect(nodeOf(far, "n05")).toMatchObject({ flag: 1 });
  });

  it("groups of a band never overlap; frames 24 apart; a node lies inside its own frame and no other", () => {
    for (const i of [twoBands(), twoBands("columns"), landscape(1), { ...landscape(2), zoom: "far" as const }, { ...landscape(1), zoom: "far" as const }, deployment(), hooks(), generateBands(3, { nested: true })]) {
      const l = layoutBands(i);
      expect(bandBoxProblems(l)).toEqual([]);
      const rows = i.axis === "rows";
      for (const band of new Set(l.groups.map((g) => g.band))) {
        const top = l.groups.filter((g) => g.band === band && g.parent === undefined).sort((a, b) => (rows ? a.box.x - b.box.x : a.box.y - b.box.y));
        for (let k = 0; k + 1 < top.length; k++) {
          const a = (top[k] as (typeof top)[number]).box;
          const b = (top[k + 1] as (typeof top)[number]).box;
          expect(rows ? b.x - (a.x + a.w) : b.y - (a.y + a.h)).toBe(24);
        }
      }
    }
  });

  it("a node not alone in its grid column is represented by its group: one line from the group frame per pair of ends - 'runs 70' for one kind, '4 edges' for mixed kinds", () => {
    const l = layoutBands(twoBands());
    const runs = lineOf(l, "group:g:a|group:g:c") as Line;
    expect(runs).toMatchObject({ type: "runs", ids: ["e:r1", "e:r2", "e:r3"] });
    expect([runs.type, runs.ids.length]).toEqual(["runs", 3]); // the plate "runs 3" is the caller's: the kind and ids.length
    const mixed = lineOf(l, "group:g:a|d1") as Line;
    expect(mixed).toMatchObject({ type: "mixed", ids: ["e:m1", "e:m2", "e:m3", "e:m4"], headA: true, headB: true });
    expect([mixed.type, mixed.ids.length]).toEqual(["mixed", 4]); // plated "4 edges"
    expect(lineOf(l, "b1|group:g:c")).toMatchObject({ ids: ["e:b1"], type: "mentions" });
    expect(
      l.lines
        .filter((x) => !x.quiet)
        .map((x) => x.id)
        .sort(),
    ).toEqual(["a2|d1", "b1|group:g:c", "group:g:a|d1", "group:g:a|group:g:c"]);
    // a group-frame line ends on the frame, not on a node
    expect(onEdge(runs.points[0] as [number, number], boxOfEnd(l, runs.a)) || onEdge(runs.points[0] as [number, number], boxOfEnd(l, runs.b))).toBe(true);
  });

  it("a node alone in its grid column is its own end", () => {
    for (const axis of ["rows", "columns"] as const) {
      const l = layoutBands(twoBands(axis));
      const own = lineOf(l, "a2|d1") as Line;
      expect(own).toMatchObject({ a: "a2", b: "d1", ids: ["e:n1"], type: "links" });
      const ends = [own.points[0], own.points[own.points.length - 1]] as [number, number][];
      expect(ends.some((p) => onEdge(p, boxOfEnd(l, "a2"))) && ends.some((p) => onEdge(p, boxOfEnd(l, "d1")))).toBe(true);
      // a1 and a3 share a grid column (rows) / a grid row (columns): no line names them
      expect([...l.lines, ...l.jumps].some((x) => ["a1", "a3", "c1", "c2", "c3", "c4"].some((n) => x.a === n || x.b === n))).toBe(false);
    }
  });

  it("bus owner greedy per gap: the end with the most unowned lines takes them all, ties by more edges then the smaller id; counts retaken after each pick", () => {
    const ids = (n: number, k: string) => Array.from({ length: n }, (_, j) => `e:${k}:${j}`);
    const lines = [
      { a: "n:A", b: "n:1", ids: ids(5, "a1") },
      { a: "n:A", b: "n:2", ids: ids(5, "a2") },
      { a: "n:A", b: "n:3", ids: ids(1, "a3") },
      { a: "n:B", b: "n:1", ids: ids(1, "b1") },
      { a: "n:B", b: "n:2", ids: ids(1, "b2") },
      { a: "n:C", b: "n:3", ids: ids(1, "c3") },
      { a: "n:D", b: "n:4", ids: ids(1, "d4") },
      { a: "n:D", b: "n:5", ids: ids(3, "d5") },
      { a: "n:E", b: "n:4", ids: ids(2, "e4") },
      { a: "n:E", b: "n:6", ids: ids(2, "e6") },
    ];
    const o = gapOwners(lines);
    // n:A has three lines; then n:1 and n:2 (two lines each at first, six edges) have one left each, so n:B (two) owns its own
    expect(["n:1", "n:2", "n:3"].map((b) => o.get(pairKey("n:A", b)))).toEqual(["n:A", "n:A", "n:A"]);
    expect([o.get(pairKey("n:B", "n:1")), o.get(pairKey("n:B", "n:2"))]).toEqual(["n:B", "n:B"]);
    // n:D, n:E and n:4 have two lines each: n:D and n:E carry four edges, n:4 three; n:D is the smaller id
    expect([o.get(pairKey("n:D", "n:4")), o.get(pairKey("n:D", "n:5"))]).toEqual(["n:D", "n:D"]);
    expect([o.get(pairKey("n:E", "n:4")), o.get(pairKey("n:E", "n:6"))]).toEqual(["n:E", "n:E"]);
    // one line left, one edge, both ends with one line: the smaller id
    expect(o.get(pairKey("n:C", "n:3"))).toBe("n:3");
    expect(o.size).toBe(lines.length);
  });

  it("owners reach the lane router through LaneContext.owner as a pair lookup; without it nearerFocus is unchanged", () => {
    const ctx: LaneContext = { mode: "impact", columns: [0, 1], col: (id) => (id === "a" ? 0 : 1), from: "", to: undefined };
    expect(busOwner({ a: "a", b: "b", cls: "bus" }, ctx)).toBe("a");
    expect(nearerFocus("a", "b")).toBe("a");
    const owners = new Map([[pairKey("a", "b"), "b"]]);
    expect(busOwner({ a: "a", b: "b", cls: "bus" }, { ...ctx, owner: (a, b) => owners.get(pairKey(a, b)) as Id })).toBe("b");
    // in a layout: d1 (band 1) has two lines from band 0, more than any band-0 end, so it owns them - each starts on d1's box
    const l = layoutBands(twoBands());
    for (const id of ["a2|d1", "group:g:a|d1"]) {
      const x = lineOf(l, id) as Line;
      expect(onEdge(x.points[0] as [number, number], boxOfEnd(l, "d1"))).toBe(true);
      expect(onEdge(x.points[x.points.length - 1] as [number, number], boxOfEnd(l, x.a))).toBe(true);
    }
  });

  it("edges inside a group and over a band are held back (inside, jump); quiet edges held as quiet", () => {
    const l = layoutBands(twoBands());
    expect(l.counts.edges).toMatchObject({ total: 12, lines: 4, drawn: 1, aggregated: 8, held: { inside: 1, jump: 1, quiet: 1, cap: 0, offPath: 0 } });
    expect(l.jumps.map((x) => [x.id, x.kind, x.ids])).toEqual([["a2|e1", "jump", ["e:j1"]]]);
    expect([...l.lines, ...l.jumps].some((x) => x.ids.includes("e:in"))).toBe(false);
    expect([...l.lines, ...l.jumps].filter((x) => x.quiet).map((x) => x.ids)).toEqual([["e:q1"]]);
    const base = selectLayout(l, { selected: null }, plateStub).lines;
    expect(base.some((x) => x.quiet || x.kind === "jump")).toBe(false);
    expect(base).toHaveLength(4);
    expect(selectLayout(l, { selected: "b1" }, plateStub).lines.some((x) => x.quiet)).toBe(true);
    // a quiet line has its own id beside the pair's normal line; a quiet edge over a band counts as quiet, not as a jump
    expect(l.lines.find((x) => x.quiet)?.id).toBe("b1|d1|quiet");
    const i = twoBands();
    const q = layoutBands({ ...i, edges: [...i.edges, be("e:qj", "a2", "e1", { quiet: true }), be("e:qn", "a2", "d1", { quiet: true })] });
    expect(q.counts.edges).toMatchObject({ total: 14, lines: 4, drawn: 1, held: { quiet: 3, jump: 1, inside: 1 } });
    expect(q.jumps.find((x) => x.quiet)).toMatchObject({ id: "a2|e1|quiet", ids: ["e:qj"] });
    expect([lineOf(q, "a2|d1")?.ids, lineOf(q, "a2|d1|quiet")?.ids]).toEqual([["e:n1"], ["e:qn"]]);
    const ids = [...q.lines, ...q.jumps, ...(q.selectLines ?? [])].map((x) => x.id);
    expect(new Set(ids).size).toBe(ids.length);
  });

  it("at most 40 lines drawn, strongest first; a line from a group counts once; every line after the 40th capped; 'showing X of Y' = the edges the drawn lines carry", () => {
    const { i, l } = fortySixLaid();
    expect(l.lines).toHaveLength(46);
    const kept = l.lines.filter((x) => !x.capped);
    const cappedLines = l.lines.filter((x) => x.capped);
    expect([kept.length, cappedLines.length]).toEqual([40, 6]);
    expect(lineOf(l, "group:g:x|t00")).toMatchObject({ capped: false, ids: { length: 10 } });
    expect(Math.min(...kept.map((x) => x.ids.length))).toBeGreaterThanOrEqual(Math.max(...cappedLines.map((x) => x.ids.length)));
    expect(cappedLines.every((x) => x.ids.length === 1 && x.points.length >= 2)).toBe(true);
    const shown = kept.reduce((s, x) => s + x.ids.length, 0);
    expect(l.counts.edges).toMatchObject({ total: i.edges.length, lines: 40, held: { cap: 6 } });
    expect(l.counts.edges.drawn + l.counts.edges.aggregated).toBe(shown);
    expect(l.counts.edges.aggregated).toBe(10);
    expect(layoutBands({ ...i, wrap: 45, edgeCap: 46 }).lines.some((x) => x.capped)).toBe(false);
  });

  it("diff-first ranks lines carrying a marked edge before the cap", () => {
    const i = fortySix();
    const edges = i.edges.map((e) => (e.id === "e:00:0" ? { ...e, diff: "added" as const } : e));
    const marked = layoutBands({ ...i, edges, wrap: 45, edgeCap: 1, rank: "diff-first" });
    expect(marked.lines.filter((x) => !x.capped).map((x) => x.id)).toEqual(["s00|t00"]);
    expect(lineOf(marked, "s00|t00")).toMatchObject({ diff: "added" });
    // cap before aggregated: the capped group-frame line's ten edges are capped, not aggregated
    expect(lineOf(marked, "group:g:x|t00")).toMatchObject({ capped: true });
    expect(marked.counts.edges).toMatchObject({ lines: 1, drawn: 1, aggregated: 0, held: { cap: i.edges.length - 1 } });
    const plain = layoutBands({ ...i, edges, wrap: 45, edgeCap: 1 });
    expect(plain.lines.filter((x) => !x.capped).map((x) => x.id)).toEqual(["group:g:x|t00"]);
    expect(plain.counts.edges).toMatchObject({ lines: 1, drawn: 0, aggregated: 10, held: { cap: i.edges.length - 10 } });
    // one mark for a merged line: none when no edge is marked, the mark when the marked edges agree, "changed" when they differ
    const two = twoBands();
    const mark = (marks: Record<string, "added" | "removed" | "changed">) => layoutBands({ ...two, edges: two.edges.map((e) => (marks[e.id] ? { ...e, diff: marks[e.id] } : e)) });
    expect(lineOf(mark({ "e:m1": "added", "e:m3": "added" }), "group:g:a|d1")).toMatchObject({ diff: "added" });
    expect(lineOf(mark({ "e:m1": "added", "e:m2": "removed" }), "group:g:a|d1")).toMatchObject({ diff: "changed" });
    expect("diff" in (lineOf(mark({ "e:m1": "added" }), "a2|d1") as Line)).toBe(false);
  });

  it("counts: nodes total = drawn + stacked = sum(byType); every edge in its first bucket (inside > quiet > jump > cap > aggregated > drawn); buckets sum to total", () => {
    for (const i of [twoBands(), twoBands("columns"), fortySix(), landscape(1), { ...landscape(2), zoom: "far" as const }, { ...landscape(1), zoom: "far" as const }, { ...landscape(3), zoom: "middle" as const }, deployment(), hooks()]) {
      const l = layoutBands(i);
      const n = l.counts.nodes;
      expect(n.total).toBe(i.nodes.length);
      expect(n.drawn + n.stacked).toBe(n.total);
      expect([n.piled, n.piles]).toEqual([0, 0]);
      expect(Object.values(n.byType).reduce((s, x) => s + x, 0)).toBe(n.total);
      expect(n.drawn).toBe(l.nodes.filter((x) => x.kind === "node").length);
      const b = bandBuckets(i, l);
      const e = l.counts.edges;
      expect({ drawn: e.drawn, aggregated: e.aggregated, held: e.held }).toEqual({
        drawn: b.drawn.size,
        aggregated: b.aggregated.size,
        held: { jump: b.jump.size, inside: b.inside.size, cap: b.cap.size, offPath: 0, quiet: b.quiet.size },
      });
      expect(e.drawn + e.aggregated + e.held.jump + e.held.inside + e.held.cap + e.held.quiet).toBe(i.edges.length);
      expect(e.total).toBe(i.edges.length);
      expect(e.lines).toBe(l.lines.filter((x) => !x.capped && !x.quiet).length);
      expect(e.lines).toBeLessThanOrEqual(i.edgeCap);
    }
  });

  it("the layout carries the input's edgeTypeOrder and the metrics' labelH (the lane router's required fields)", () => {
    const i = twoBands();
    expect(layoutBands(i)).toMatchObject({ edgeTypeOrder: [...i.edgeTypeOrder], labelH: 20, level: "near", compact: false });
    expect(layoutBands({ ...i, edgeTypeOrder: ["runs", "links"], metrics: { labelH: 24 } })).toMatchObject({ edgeTypeOrder: ["runs", "links"], labelH: 24 });
  });

  it("every edge has one selectLine and is counted by its base-picture line only: selectLines are in no bucket", () => {
    for (const i of [twoBands(), twoBands("columns"), generateBands(5)]) {
      const l = layoutBands(i);
      const carried = (l.selectLines ?? []).flatMap((x) => x.ids).sort();
      expect(carried).toEqual(i.edges.map((e) => e.id).sort());
      for (const x of l.selectLines ?? []) {
        const e = i.edges.find((y) => y.id === x.ids[0]);
        expect([x.a, x.b].sort()).toEqual([e?.from, e?.to].sort());
      }
      const without: GraphLayout = { ...l };
      delete (without as { selectLines?: unknown }).selectLines;
      expect(bandBuckets(i, l)).toEqual(bandBuckets(i, without));
      expect(bandLineProblems(l, l.selectLines ?? [])).toEqual([]);
      const s = selectLayout(l, { selected: i.edges[0]?.from as Id }, plateStub);
      expect(s.counts).toBe(l.counts);
      // a selectLine is never a base line or a jump, and never shares an id with one
      const sel = l.selectLines ?? [];
      const baseIds = new Set([...l.lines, ...l.jumps].map((x) => x.id));
      expect(sel.some((x) => baseIds.has(x.id) || l.lines.includes(x) || l.jumps.includes(x))).toBe(false);
      expect(new Set(sel.map((x) => x.id)).size).toBe(sel.length);
      // jumps are the edges over a band alone (not quiet, not inside a group)
      const bandOf = new Map(i.nodes.map((n) => [n.id, i.groups.find((g) => g.id === n.group)?.band as number]));
      const present = [...new Set(i.groups.map((g) => g.band))].sort((a, b) => a - b);
      const over = i.edges.filter((e) => !e.quiet && Math.abs(present.indexOf(bandOf.get(e.from) as number) - present.indexOf(bandOf.get(e.to) as number)) > 1);
      expect(l.counts.edges.held.jump).toBe(over.length);
    }
    // Far and Middle: an end behind a stack is the stack; the lines still enter no box, and selecting the stack draws them
    for (const i of [
      { ...landscape(2), zoom: "far" as const },
      { ...landscape(1), zoom: "far" as const },
      { ...generateBands(5), zoom: "middle" as const },
      { ...twelve(), zoom: "far" as const, edges: [be("e:ss", "n00", "n01"), be("e:sn", "n00", "n11")] },
    ]) {
      const l = layoutBands(i);
      const sel = l.selectLines ?? [];
      const placed = new Set(l.nodes.map((n) => n.id));
      expect(sel).toHaveLength(i.edges.length);
      expect(sel.every((x) => placed.has(x.a) && placed.has(x.b) && x.points.length >= 2)).toBe(true);
      expect(bandLineProblems(l, sel)).toEqual([]);
      const stack = l.nodes.find((n) => n.kind === "stack" && sel.some((x) => x.a === n.id || x.b === n.id));
      expect(stack).toBeDefined();
      const drawn = selectLayout(l, { selected: stack?.id as Id }, plateStub).lines.filter((x) => x.id.startsWith("sel:"));
      expect(drawn.map((x) => x.id).sort()).toEqual(
        sel
          .filter((x) => x.a === stack?.id || x.b === stack?.id)
          .map((x) => x.id)
          .sort(),
      );
    }
  });

  it("every group's band is the band it was given; a graph layout's band-0 groups still lay out", () => {
    const i = generateBands(4, { bands: 4, groups: 9, nested: true });
    const l = layoutBands(i);
    expect(l.groups.map((g) => [g.id, g.band]).sort()).toEqual(i.groups.map((g) => [g.id, g.band]).sort());
    expect(l.groups.filter((g) => g.parent !== undefined).map((g) => [g.id, g.parent])).toEqual(i.groups.filter((g) => g.parent !== undefined).map((g) => [g.id, g.parent]));
    for (const g of l.groups) expect(g.count).toBe(i.nodes.filter((n) => n.group === g.id || i.groups.find((c) => c.id === n.group)?.parent === g.id).length);
    const d = layoutGraph(piled401({ open: 1 }));
    expect(d.groups.length).toBeGreaterThan(0);
    expect(d.groups.every((g) => g.band === 0)).toBe(true);
  });

  it("no layout input carries a width measured from a font; the same input with any plate sizes gives the same boxes and points", () => {
    const i = landscape(1);
    const l = layoutBands(i);
    const before = JSON.stringify(l);
    expect(JSON.stringify(layoutBands(JSON.parse(JSON.stringify(i)) as BandLayoutInput))).toBe(before);
    const sel = l.lines[0]?.a ?? null;
    const narrow = selectLayout(l, { selected: sel }, plateStub);
    const wide = selectLayout(l, { selected: sel }, () => ({ text: "a much longer plate than any other", width: 400 }));
    expect(JSON.stringify(l)).toBe(before);
    expect(wide.lines.map((x) => [x.id, x.tone, x.points])).toEqual(narrow.lines.map((x) => [x.id, x.tone, x.points]));
    expect(narrow.lines.length).toBeGreaterThan(0);
    // type-level: no input type has a measured-size field (`widths` is the "fixed" | "fit" mode, not a size); a new one fails tsc here
    type Measured = Extract<keyof BandLayoutInput | keyof BandGroupIn | keyof BandNodeIn | keyof BandEdgeIn, "width" | "height" | "w" | "h" | `font${string}` | `measure${string}` | `${string}Width` | `${string}Height` | `${string}Px`>;
    const none: [Measured] extends [never] ? true : false = true;
    expect(none).toBe(true);
    for (const n of l.nodes) expect([n.box.x, n.box.y, n.box.w, n.box.h].every(Number.isInteger)).toBe(true);
  });

  it("columns axis: the same groups, ends, line set and counts as the rows axis for the same input (boxes differ: nodes are not square)", () => {
    for (const make of [() => twoBands(), () => generateBands(6, { nested: true }), () => ({ ...landscape(2), zoom: "middle" as const })]) {
      const i = { ...make(), wrap: 3 }; // the default wrap follows the viewport's share along the band, which differs by axis
      const r = layoutBands({ ...i, axis: "rows" });
      const c = layoutBands({ ...i, axis: "columns" });
      const shape = (l: GraphLayout) => ({
        groups: l.groups.map((g) => [g.id, g.band, g.count, g.parent ?? null]),
        nodes: l.nodes.map((n) => [n.id, n.kind, n.group ?? null, n.count ?? null]).sort(),
        lines: l.lines.map((x) => [x.id, x.a, x.b, x.ids, x.capped, x.kind]),
        jumps: l.jumps.map((x) => [x.id, x.ids]),
        counts: l.counts,
      });
      expect(shape(c)).toEqual(shape(r));
      expect(c.nodes.every((n) => n.box.w > n.box.h) && r.nodes.every((n) => n.box.w > n.box.h)).toBe(true);
    }
  });

  it("no segment enters a node box or a group frame it does not end on; orthogonal; integer", () => {
    for (const i of [
      twoBands(),
      twoBands("columns"),
      fortySix(),
      landscape(1),
      { ...landscape(2), zoom: "far" as const },
      { ...landscape(1), zoom: "far" as const },
      deployment(),
      hooks(),
      generateBands(3, { nested: true }),
      generateBands(8, { axis: "columns", nested: true }),
    ]) {
      const l = layoutBands(i);
      expect(bandLineProblems(l)).toEqual([]);
      // two lines that share no end never lie on top of each other (the base picture)
      expect(
        lineProblems(
          l.lines.filter((x) => !x.capped && !x.quiet),
          { ...l, nodes: [], groups: [] },
        ),
      ).toEqual([]);
      for (const x of [...l.lines, ...l.jumps]) {
        const ends = [x.points[0], x.points[x.points.length - 1]] as [number, number][];
        expect(ends.some((p) => onEdge(p, boxOfEnd(l, x.a))) && ends.some((p) => onEdge(p, boxOfEnd(l, x.b))), x.id).toBe(true);
      }
    }
  });

  it("two lines that share no end never lie on top of each other: an inner and an outer owner on one row, and 240 generated layouts", () => {
    const overlaps = (l: GraphLayout) =>
      lineProblems(
        l.lines.filter((x) => !x.capped && !x.quiet),
        { ...l, nodes: [], groups: [] },
      );
    const nodes = ["m1", "m2", "m3"].map((n) => bn(n, "g:m")).concat(["b1", "b2", "b3"].map((n) => bn(n, "g:b")));
    const edges = [be("e:1", "m1", "b2"), be("e:2", "m1", "b3"), be("e:3", "b1", "m2"), be("e:4", "b1", "m3")];
    expect(overlaps(layoutBands({ ...bandBase(), wrap: 3, groups: [bg("g:m", 0, 0), bg("g:b", 1, 0)], nodes, edges }))).toEqual([]);
    expect(overlaps(layoutBands(generateBands(70)))).toEqual([]);
    for (let seed = 0; seed < 120; seed++)
      for (const axis of ["rows", "columns"] as const) {
        const i = { ...generateBands(seed, { axis, nested: seed % 3 === 0, bands: 2 + (seed % 3), groups: 4 + (seed % 5), nodes: 20 + seed, edges: 30 + 2 * seed }), zoom: (["near", "middle", "far"] as const)[seed % 3] as "near" };
        const l = layoutBands(i);
        expect(overlaps(l), `seed ${seed} ${axis}`).toEqual([]);
        expect(bandLineProblems(l), `seed ${seed} ${axis}`).toEqual([]);
      }
  });

  it("a line never crosses a group title plate, whatever the title's length; the plate ends short of the first line that can cross the frame's top pad", () => {
    for (const axis of ["rows", "columns"] as const)
      for (const title of ["", "Hub", "AgentsHub.Memory.Infrastructure", "x".repeat(200)]) {
        const two = twoBands(axis);
        const i = { ...two, groups: two.groups.map((g) => ({ ...g, title })) };
        const nested = generateBands(3, { axis, nested: true });
        for (const input of [i, { ...nested, groups: nested.groups.map((g) => ({ ...g, title })) }]) {
          const l = layoutBands(input);
          expect(bandLineProblems(l), `${axis} '${title.slice(0, 8)}'`).toEqual([]);
          expect(bandLineProblems(l, l.selectLines ?? []), `${axis} '${title.slice(0, 8)}' select`).toEqual([]);
          expect(bandBoxProblems(l)).toEqual([]);
          for (const g of l.groups) expect(g.titleBox.w).toBeLessThanOrEqual(title.length * 7 + 12);
        }
        // rows: a one-node frame keeps 92 px of plate (12 px in, 4 px short of the node's first port); columns: the frame's width less 12 px each side
        const d = layoutBands(i).groups.find((g) => g.id === "g:d");
        if (title.length > 100) expect(d?.titleBox.w).toBe(axis === "rows" ? 92 : 208 + 48 - 24);
      }
  });

  it("band labels: every aggregated base line is plated with nothing selected (labelAggregated), inside its zone and over no node", () => {
    for (const i of [twoBands(), twoBands("columns"), generateBands(5), { ...landscape(1), zoom: "far" as const }]) {
      const l = layoutBands(i);
      expect(l.labelAggregated).toBe(true);
      const s = selectLayout(l, { selected: null }, plateStub);
      const plain = new Set(l.nodes.filter((n) => n.kind === "node").map((n) => n.id));
      const aggregated = s.lines.filter((x) => !(plain.has(x.a) && plain.has(x.b)));
      expect(s.labels.length + s.dropped).toBe(aggregated.length);
      expect(labelProblems(l, s, plateStub)).toEqual([]);
    }
    // a frame that owns its run (the inner end) and one whose run the outer end owns: both plated in the gap's label zone
    for (const axis of ["rows", "columns"] as const) {
      const groups = [bg("g:m", 0, 0), bg("g:p", 1, 0), bg("g:q", 1, 1)];
      const nodes = [...["m1", "m2", "m3", "m4"].map((n) => bn(n, "g:m")), bn("p1", "g:p"), bn("q1", "g:q")];
      const l = layoutBands({ ...bandBase(axis), wrap: 2, groups, nodes, edges: [be("e:1", "m1", "p1"), be("e:2", "m2", "q1", { type: "runs" })] });
      const s = selectLayout(l, { selected: null }, plateStub);
      expect(s.labels.map((x) => [x.line, x.text]).sort()).toEqual([
        ["group:g:m|p1", "links"],
        ["group:g:m|q1", "runs"],
      ]);
      expect(labelProblems(l, s, plateStub)).toEqual([]);
    }
    for (const axis of ["rows", "columns"] as const) {
      const s = selectLayout(layoutBands(twoBands(axis)), { selected: null }, plateStub);
      expect([s.labels.map((x) => x.line).sort(), s.dropped]).toEqual([["b1|group:g:c", "group:g:a|d1", "group:g:a|group:g:c"], 0]);
    }
  });

  it("a selected picture never shows a capped or quiet line on top of a base line that shares no end with it (held lines share a lane)", () => {
    let shown = 0;
    for (let seed = 0; seed < 40; seed++)
      for (const axis of ["rows", "columns"] as const) {
        const l = layoutBands({ ...generateBands(seed, { axis, bands: 2 + (seed % 3), groups: 4 + (seed % 5), nodes: 30 + seed, edges: 60 + 2 * seed }), edgeCap: 6, wrap: 6 });
        const heldLines = l.lines.filter((x) => x.capped || x.quiet);
        for (const n of new Set(heldLines.flatMap((x) => [x.a, x.b])).values()) {
          if (!l.nodes.some((x) => x.id === n)) continue;
          const s = selectLayout(l, { selected: n }, plateStub);
          expect(
            lineProblems(
              s.lines.filter((x) => !x.id.startsWith("sel:")),
              { ...l, nodes: [], groups: [] },
            ),
            `seed ${seed} ${axis} ${n}`,
          ).toEqual([]);
          shown++;
        }
      }
    expect(shown).toBeGreaterThan(100);
  });

  it("a selected picture never shows a jump on top of a base line that shares no end with it", () => {
    let pictures = 0;
    for (let seed = 0; seed < 60; seed++)
      for (const axis of ["rows", "columns"] as const) {
        const l = layoutBands(generateBands(seed, { axis, bands: 3 + (seed % 3), groups: 6 + (seed % 5), nodes: 24 + seed, edges: 40 + 2 * seed }));
        for (const n of new Set(l.jumps.flatMap((x) => [x.a, x.b]))) {
          const s = selectLayout(l, { selected: n }, plateStub);
          expect(
            lineProblems(
              s.lines.filter((x) => !x.id.startsWith("sel:")),
              { ...l, nodes: [], groups: [] },
            ),
            `seed ${seed} ${axis} ${n}`,
          ).toEqual([]);
          pictures++;
        }
      }
    expect(pictures).toBeGreaterThan(100);
  });

  // Known limit: the landscape at Far is 1240 x 1980 and does not fit its canvas (about 1188 x 900 at 1920 x 1080). The
  // test turns red the day it fits, or when the layout throws.
  it("the landscape at Far does not yet fit its canvas at 1920 x 1080 (about 1188 x 900) (known limit)", () => {
    const far = layoutBands({ ...landscape(1), zoom: "far", viewport: { width: 1188, height: 900 } });
    expect(far.width <= 1188 && far.height <= 900).toBe(false);
  });
  it("goldens: atlas-landscape-far-1920, atlas-landscape-near, atlas-two-bands, atlas-deployment", () => {
    // the landscape and deployment goldens keep the number of selectLines, not their points (one per edge)
    const lean = (l: GraphLayout) => ({ ...l, selectLines: l.selectLines?.length });
    const far = layoutBands({ ...landscape(1), zoom: "far" });
    expect(far.width).toBeLessThanOrEqual(1920);
    expectGolden("atlas-landscape-far-1920", lean(far), toSvg(far));
    const near = layoutBands(landscape(1));
    expectGolden("atlas-landscape-near", { width: near.width, height: near.height, groups: near.groups, counts: near.counts, lines: near.lines.filter((x) => !x.capped) }, toSvg(near));
    const two = layoutBands(twoBands());
    expectGolden("atlas-two-bands", two, toSvg(two));
    const dep = layoutBands(deployment());
    expectGolden("atlas-deployment", lean(dep), toSvg(dep));
  });
});

describe("band layout - selection, zones, widths", () => {
  const ownerOf = (l: GraphLayout) => {
    const o = new Map<Id, Id>();
    for (const n of l.nodes) {
      if (n.kind === "node") o.set(n.id, n.id);
      for (const x of n.members ?? []) o.set(x, n.id);
    }
    return o;
  };
  /** The extent along u (across the bands) of each band's top-level frames. */
  const bandSpan = (l: GraphLayout, rows: boolean) => {
    const out = new Map<number, [number, number]>();
    for (const g of l.groups) {
      const [lo, hi] = rows ? [g.box.y, g.box.y + g.box.h] : [g.box.x, g.box.x + g.box.w];
      const s = out.get(g.band) ?? [lo, hi];
      out.set(g.band, [Math.min(s[0], lo), Math.max(s[1], hi)]);
    }
    return out;
  };

  it("a selection corridor takes no height another line runs at across its gap (shrunk property case)", () => {
    // seed 44: a corridor fell at the height of another line's run to a frame
    const g = layoutBands({ ...generateBands(44, { axis: "columns", bands: 2, groups: 4, nodes: 12, edges: 36 }), zoom: "near" });
    for (const n of g.nodes) expect(lineProblems(selectLayout(g, { selected: n.id }, bandPlate(g)).lines, g), n.id).toEqual([]);
    // a corridor with every height of its cell gap taken keeps the middle and is flagged: the audit reports it
    expect(g.corridorCrowded).toBeUndefined();
    expect(bandLineProblems({ ...g, corridorCrowded: true }, [])).toEqual(["layout: a selection corridor found no free height"]);
  });

  it("a selection corridor takes no height its own group's frame port runs at, cells rowGapTight apart (shrunk property case)", () => {
    // columns with tight rows: a frame port and the last corridor fell at one height, so a selection line rode the frame
    // line's run
    const groups = [bg("g:00", 0, 0), bg("g:01", 0, 1), bg("g:02", 0, 2)];
    const at: [Id, Id][] = [
      ["n:0000", "g:00"],
      ["n:0001", "g:01"],
      ["n:0002", "g:02"],
      ["n:0003", "g:01"],
      ["n:0004", "g:01"],
      ["n:0005", "g:01"],
      ["n:0006", "g:02"],
      ["n:0007", "g:02"],
      ["n:0008", "g:00"],
      ["n:0009", "g:00"],
    ];
    const i: BandLayoutInput = {
      ...bandBase("columns"),
      viewport: { width: 900, height: 852 },
      zoom: "far",
      edgeCap: 1,
      wrap: 3,
      groups,
      nodes: at.map(([id, g]) => bn(id, g)),
      edges: [be("e:0000", "n:0002", "n:0001", { type: "mentions" }), be("e:0001", "n:0004", "n:0007", { type: "blocks" })],
    };
    const l = layoutBands(i);
    for (const n of l.nodes) expect(lineProblems(selectLayout(l, { selected: n.id }, bandPlate(l)).lines, l), n.id).toEqual([]);
  });

  it("every node's node-to-node lines exist in selectLines, through channels and selection lanes, entering no box", () => {
    const i = landscape(1);
    const l = layoutBands(i);
    const owner = ownerOf(l);
    let checked = 0;
    for (const n of l.nodes) {
      const want = i.edges
        .filter((e) => owner.get(e.from) === n.id || owner.get(e.to) === n.id)
        .map((e) => `sel:${e.id}`)
        .sort();
      const sel = selectLayout(l, { selected: n.id }, plateStub).lines.filter((x) => x.id.startsWith("sel:"));
      expect(sel.map((x) => x.id).sort()).toEqual(want);
      expect(bandLineProblems(l, sel), n.id).toEqual([]);
      checked += sel.length;
    }
    expect(checked).toBeGreaterThan(i.edges.length);
  });

  it("selectLayout shows exactly the selected node's selectLines, jumps and capped lines; nothing moves; counts unchanged", () => {
    const pad = (k: number) => String(k).padStart(2, "0");
    const many = withBandDegrees({
      ...bandBase(),
      wrap: 45,
      groups: [bg("g:s", 0, 0), bg("g:t", 1, 0), bg("g:u", 2, 0)],
      nodes: [...Array.from({ length: 45 }, (_, k) => bn(`s${pad(k)}`, "g:s")), ...Array.from({ length: 45 }, (_, k) => bn(`t${pad(k)}`, "g:t")), bn("u0", "g:u")],
      edges: [...Array.from({ length: 45 }, (_, k) => be(`e:${pad(k)}`, `s${pad(k)}`, `t${pad(k)}`)), be("e:j", "s00", "u0")],
    });
    for (const i of [twoBands(), many, generateBands(5)]) {
      const l = layoutBands(i);
      const before = JSON.stringify(l);
      const all = [...l.lines, ...l.jumps, ...(l.selectLines ?? [])];
      const base = l.lines.filter((x) => !x.capped && !x.quiet).map((x) => x.id);
      for (const n of l.nodes) {
        const mine = (x: Line) => x.a === n.id || x.b === n.id;
        const s = selectLayout(l, { selected: n.id }, plateStub);
        const want = [...base, ...l.lines.filter((x) => (x.capped || x.quiet) && mine(x)).map((x) => x.id), ...l.jumps.filter(mine).map((x) => x.id), ...(l.selectLines ?? []).filter(mine).map((x) => x.id)];
        expect(s.lines.map((x) => x.id).sort()).toEqual(want.sort());
        for (const x of s.lines) expect(x.points).toEqual(all.find((y) => y.id === x.id)?.points);
        expect(s.counts).toBe(l.counts);
      }
      expect(JSON.stringify(l)).toBe(before);
    }
    expect(layoutBands(many).lines.some((x) => x.capped)).toBe(true);
  });

  it("aggregated lines carry their plate always, in the gap's zone; others only for the selected node", () => {
    for (const i of [twoBands(), twoBands("columns"), generateBands(5), { ...landscape(1), zoom: "far" as const }]) {
      const l = layoutBands(i);
      const plain = new Set(l.nodes.filter((n) => n.kind === "node").map((n) => n.id));
      const agg = (x: Line) => !(plain.has(x.a) && plain.has(x.b));
      const byId = new Map([...l.lines, ...l.jumps, ...(l.selectLines ?? [])].map((x) => [x.id, x]));
      const none = selectLayout(l, { selected: null }, plateStub);
      expect(none.labels.every((lab) => agg(byId.get(lab.line) as Line))).toBe(true);
      expect(none.labels.length + none.dropped).toBe(none.lines.filter(agg).length);
      const n = [...plain].find((p) => l.lines.some((x) => !x.capped && !agg(x) && (x.a === p || x.b === p)));
      if (n === undefined) continue;
      const s = selectLayout(l, { selected: n }, plateStub);
      const mine = (x: Line) => x.a === n || x.b === n;
      expect(s.labels.every((lab) => agg(byId.get(lab.line) as Line) || mine(byId.get(lab.line) as Line))).toBe(true);
      expect(s.labels.length + s.dropped).toBe(s.lines.filter((x) => agg(x) || mine(x)).length);
      expect(labelProblems(l, s, plateStub)).toEqual([]);
    }
  });

  it("a gap's zone packs its plates from both ends: two plates on one run take the zone's two label rows (rows) or its two ends (columns); the graph layout keeps centred first", () => {
    for (const axis of ["rows", "columns"] as const) {
      const l = layoutBands(twoBands(axis));
      expect(l.labelPack).toBe(true);
      const s = selectLayout(l, { selected: null }, plateStub);
      const z = l.lines.find((x) => x.id === "group:g:a|group:g:c")?.zone as NonNullable<Line["zone"]>;
      const both = s.labels.filter((x) => x.line === "group:g:a|group:g:c" || x.line === "b1|group:g:c").map((x) => x.box);
      expect(both).toHaveLength(2);
      // rows: each plate on one of the zone's two label rows (here both on the top row, one either side of the run)
      if (axis === "rows") expect(both.every((b) => b.y === z.from[1] || b.y === z.to[1] - 20)).toBe(true);
      else
        expect(both.map((b) => [b.x, b.x + b.w]).sort((p, q) => (p[0] as number) - (q[0] as number))).toEqual([
          [z.from[0], z.from[0] + 68],
          [z.to[0] - 40, z.to[0]],
        ]);
    }
  });

  it("the label zone is 44 px on the rows axis (two label rows) and 112 px on the columns axis while its plates fit; a gap grows where a run needs more", () => {
    // twoBands on the columns axis: "runs 3" finds no room beside "4 edges" and "mentions 1" in 112 px - that gap grows by its 54 px plate and 4
    for (const axis of ["rows", "columns"] as const) {
      const rows = axis === "rows";
      const l = layoutBands(twoBands(axis));
      const span = bandSpan(l, rows);
      const buses = l.lines.filter((x) => x.kind === "bus");
      expect(buses.length).toBe(5);
      for (const x of buses) {
        const z = x.zone as NonNullable<Line["zone"]>;
        expect(z).not.toBeNull();
        const [a, b] = rows ? [z.from[1], z.to[1]] : [z.from[0], z.to[0]];
        expect(rows ? z.from[0] === z.to[0] : z.from[1] === z.to[1]).toBe(true);
        expect(b - a).toBe(rows ? 44 : 112 + 54 + 4);
        // the strip ends where band 1 starts, after band 0's frames and the gap's lanes
        expect(b).toBe(span.get(1)?.[0]);
        expect(a).toBeGreaterThan(span.get(0)?.[1] as number);
      }
    }
  });

  it("a label never leaves its zone or the canvas and never meets a node, a group title or a label; dropped otherwise and counted", () => {
    let placed = 0;
    let dropped = 0;
    for (let seed = 0; seed < 30; seed++)
      for (const axis of ["rows", "columns"] as const) {
        const l = layoutBands(generateBands(seed, { axis, bands: 2 + (seed % 3), groups: 4 + (seed % 4), nodes: 20 + seed, edges: 40 + seed }));
        for (const sel of [null, ...l.nodes.slice(0, 4).map((n) => n.id)]) {
          const s = selectLayout(l, { selected: sel }, plateStub);
          expect(labelProblems(l, s, plateStub), `seed ${seed} ${axis} ${sel}`).toEqual([]);
          placed += s.labels.length;
          dropped += s.dropped;
        }
      }
    expect(placed).toBeGreaterThan(100);
    expect(dropped).toBeGreaterThan(0);
  });

  /** One band of two groups of four on one line each, a second band of one node; rows: 2024 px wide at 208, 1768 at 176. */
  const twoWide = (viewport: number) =>
    withBandDegrees({
      ...bandBase(),
      viewport: { width: viewport, height: 1080 },
      wrap: 4,
      widths: "fit" as const,
      groups: [bg("g:a", 0, 0), bg("g:b", 0, 1), bg("g:c", 1, 0)],
      nodes: [...["a1", "a2", "a3", "a4"].map((n) => bn(n, "g:a")), ...["b1", "b2", "b3", "b4"].map((n) => bn(n, "g:b")), bn("c1", "g:c")],
      edges: [be("e:1", "a1", "c1"), be("e:2", "b4", "c1", { type: "runs" })],
    });
  /** Columns: six bands of one node each, chained by `runs` edges ("runs" = 40 px of plate). */
  const chain6 = (viewport: number) =>
    withBandDegrees({
      ...bandBase("columns"),
      viewport: { width: viewport, height: 1080 },
      widths: "fit" as const,
      groups: Array.from({ length: 6 }, (_, k) => bg(`g:${k}`, k, 0)),
      nodes: Array.from({ length: 6 }, (_, k) => bn(`n${k}`, `g:${k}`)),
      edges: Array.from({ length: 5 }, (_, k) => be(`e:${k}`, `n${k}`, `n${k + 1}`, { type: "runs" })),
    });

  it("widths fit: 208 at 2560, 176 at 1920, then each label-zone column cut to fit its longest edge label (length x charW + platePad), then -4 to 152; the first without a sideways scroll wins; no edge label is cut", () => {
    const nodeW = (l: GraphLayout) => l.nodes[0]?.box.w;
    expect(bandWidthSteps({ axis: "rows", widths: "fit" }).map((s) => s.nodeW)).toEqual([208, 176, 172, 168, 164, 160, 156, 152]);
    expect(bandWidthSteps({ axis: "columns", widths: "fit" })).toEqual([{ nodeW: 208, cut: false }, { nodeW: 176, cut: false }, { nodeW: 176, cut: true }, ...[172, 168, 164, 160, 156, 152].map((nodeW) => ({ nodeW, cut: true }))]);
    expect(bandWidthSteps({ axis: "rows", widths: "fixed" })).toEqual([{ nodeW: 208, cut: false }]);
    // rows: the node width along the band
    expect([2560, 1920, 1700, 1000].map((w) => nodeW(layoutBands(twoWide(w))))).toEqual([208, 176, 164, 152]);
    expect(layoutBands(twoWide(1920)).width).toBe(1768);
    // columns: 208 at 2560 with 112 px zones; at 1920 neither 208 nor 176 fits with them, 176 with the zones cut does
    const wide = layoutBands(chain6(2560));
    expect([wide.nodes[0]?.box.w, wide.lines[0]?.zone && wide.lines[0].zone.to[0] - wide.lines[0].zone.from[0]]).toEqual([208, 112]);
    const cut = layoutBands(chain6(1920));
    expect(cut.nodes.every((n) => n.box.w === 176)).toBe(true);
    expect(cut.width).toBeLessThanOrEqual(1920);
    expect(layoutBandsAt(chain6(1920), { nodeW: 176, cut: false }).width).toBeGreaterThan(1920);
    for (const x of cut.lines) expect((x.zone?.to[0] ?? 0) - (x.zone?.from[0] ?? 0)).toBe("runs".length * 7 + 12);
    // the oracle: the first step without a sideways scroll
    for (const i of [chain6(1920), chain6(1500), twoWide(1700), { ...landscape(1), axis: "columns" as const, widths: "fit" as const, zoom: "far" as const }]) {
      const steps = bandWidthSteps(i);
      const first = steps.find((s) => layoutBandsAt(i, s).width <= i.viewport.width) ?? steps[steps.length - 1];
      expect(layoutBands(i).nodes[0]?.box.w).toBe(first?.nodeW);
    }
    // no edge label is cut: every plate is whole and inside its zone
    for (const n of ["n1", "n3"]) {
      const s = selectLayout(cut, { selected: n }, plateStub);
      // the two gap lines are plated, and the node's two selectLines in the free room of their gaps' zones
      expect([s.labels.length, s.dropped, labelProblems(cut, s, plateStub)]).toEqual([4, 0, []]);
      expect(s.labels.every((x) => x.text === "runs" && x.box.w === 40)).toBe(true);
    }
  });

  it("a group line's plate prints its kind and count ('runs 3'); under widths fit its cut zone holds that plate whole", () => {
    const i: BandLayoutInput = {
      ...bandBase("columns"),
      viewport: { width: 700, height: 1080 },
      widths: "fit",
      wrap: 1,
      groups: [bg("g:a", 0, 0), bg("g:t", 1, 0)],
      nodes: [...["a1", "a2", "a3"].map((n) => bn(n, "g:a")), bn("t1", "g:t")],
      edges: ["a1", "a2", "a3"].map((n, k) => be(`e:${k}`, n, "t1", { type: "runs" })),
    };
    const l = layoutBands(i);
    const line = l.lines[0] as Line;
    expect([line.id, bandPlate(l)(line).text]).toEqual(["group:g:a|t1", "runs 3"]);
    expect(l.nodes[0]?.box.w).toBeLessThan(208);
    expect((line.zone?.to[0] ?? 0) - (line.zone?.from[0] ?? 0)).toBe(12 + 7 * "runs 3".length);
    const s = selectLayout(l, { selected: null }, bandPlate(l));
    expect([s.labels.map((x) => x.text), s.dropped, labelProblems(l, s, bandPlate(l))]).toEqual([["runs 3"], 0, []]);
  });

  it("an edge label is never cut: an uncut zone grows to a plate wider than 112 px", () => {
    const i: BandLayoutInput = {
      ...bandBase("columns"),
      wrap: 1,
      groups: [bg("g:a", 0, 0), bg("g:t", 1, 0)],
      nodes: [...["a1", "a2"].map((n) => bn(n, "g:a")), bn("t1", "g:t")],
      edges: ["a1", "a2"].map((n, k) => be(`e:${k}`, n, "t1", { type: "implemented-by-x" })),
    };
    const l = layoutBands(i);
    const line = l.lines[0] as Line;
    expect(bandPlate(l)(line).width).toBe(12 + 7 * "implemented-by-x 2".length);
    expect((line.zone?.to[0] ?? 0) - (line.zone?.from[0] ?? 0)).toBe(bandPlate(l)(line).width);
    const s = selectLayout(l, { selected: null }, bandPlate(l));
    expect([s.labels.length, s.dropped, labelProblems(l, s, bandPlate(l))]).toEqual([1, 0, []]);
    // a short plate keeps the 112 px zone
    const short = layoutBands({ ...i, edges: ["a1", "a2"].map((n, k) => be(`e:${k}`, n, "t1", { type: "runs" })) }).lines[0]?.zone as NonNullable<Line["zone"]>;
    expect(short.to[0] - short.from[0]).toBe(112);
  });

  /** Columns: two lines of "implemented-by-x" from g:a's two nodes into t1 - one group line plated "implemented-by-x 2" (138 px). */
  const longKind = (width: number): BandLayoutInput => ({
    ...bandBase("columns"),
    viewport: { width, height: 1080 },
    widths: "fit",
    wrap: 1,
    groups: [bg("g:a", 0, 0), bg("g:t", 1, 0)],
    nodes: [...["a1", "a2"].map((n) => bn(n, "g:a")), bn("t1", "g:t")],
    edges: ["a1", "a2"].map((n, k) => be(`e:${k}`, n, "t1", { type: "implemented-by-x" })),
  });

  it("a cut zone is never narrower than its widest plate: the width search goes on or reports no fit, never buying a fit by dropping a label", () => {
    for (const width of [1920, 900, 700]) {
      const l = layoutBands(longKind(width));
      const line = l.lines[0] as Line;
      const s = selectLayout(l, { selected: null }, bandPlate(l));
      expect([s.labels.length, s.dropped, labelProblems(l, s, bandPlate(l))], `${width}`).toEqual([1, 0, []]);
      expect((line.zone?.to[0] ?? 0) - (line.zone?.from[0] ?? 0), `${width}`).toBe(12 + 7 * "implemented-by-x 2".length);
    }
    // 900: the search goes on past 160 (where a 112 px zone fitted by dropping the plate) to 152, which fits whole;
    // 700: nothing fits - the last step, and the canvas scrolls
    expect([900, 700].map((width) => [layoutBands(longKind(width)).nodes[0]?.box.w, layoutBands(longKind(width)).width])).toEqual([
      [152, 898],
      [152, 898],
    ]);
  });

  /** Rows: one group line per group of `from` (two nodes each, wrap 1: frame ends) into t1, alone in band 1. */

  it("rows: a plate longer than the room beside its run widens the canvas; it is never dropped for want of room", () => {
    const i = intoOne(["a"], "implemented-by-a-very-long-kind-name");
    const l = layoutBands(i);
    const s = selectLayout(l, { selected: null }, bandPlate(l));
    expect([s.labels.length, s.dropped, labelProblems(l, s, bandPlate(l))]).toEqual([1, 0, []]);
    expect(outOfCanvas(l, s)).toEqual([]);
    // a short plate leaves the canvas as it was
    expect(layoutBands(intoOne(["a"], "runs")).width).toBe(400);
  });

  it("rows: three plates on one run of a 44 px zone take its two label rows, the third the other side of the run", () => {
    const l = layoutBands(intoOne(["a", "b", "c"], "runs"));
    const s = selectLayout(l, { selected: null }, bandPlate(l));
    expect([s.labels.length, s.dropped, labelProblems(l, s, bandPlate(l))]).toEqual([3, 0, []]);
    const z = (l.lines[0] as Line).zone as NonNullable<Line["zone"]>;
    expect(z.to[1] - z.from[1]).toBe(44);
    expect(s.labels.map((x) => [x.box.x < z.from[0] ? "left" : "right", x.box.y - z.from[1]])).toEqual([
      ["right", 0],
      ["right", 24],
      ["left", 0],
    ]);
  });

  it("rows: a fifth plate on one run finds no room in the 44 px zone's four places (two rows a side) - the zone grows one label row (24 px)", () => {
    const l = layoutBands(intoOne(["a", "b", "c", "d", "e"], "runs"));
    const s = selectLayout(l, { selected: null }, bandPlate(l));
    expect([s.labels.length, s.dropped, labelProblems(l, s, bandPlate(l))]).toEqual([5, 0, []]);
    const z = (l.lines[0] as Line).zone as NonNullable<Line["zone"]>;
    expect([new Set(l.lines.map((x) => x.zone?.from[0])).size, z.to[1] - z.from[1]]).toEqual([1, 44 + 24]);
  });

  it("rows: a gap grows in one round by the rows its runs need - ten plates on one run take five rows a side (116 px); 36 plates that fit after their run only take 36 rows", () => {
    const ten = bandZoneRounds(
      intoOne(
        Array.from({ length: 10 }, (_, k) => `x${k}`),
        "runs",
      ),
      { nodeW: 208, cut: false },
    );
    const z = (ten.l.lines[0] as Line).zone as NonNullable<Line["zone"]>;
    const s = selectLayout(ten.l, { selected: null }, bandPlate(ten.l));
    expect([ten.rounds, z.to[1] - z.from[1], s.labels.length, s.dropped]).toEqual([1, 5 * 24 - 4, 10, 0]);
    // a 264 px plate cannot sit before a run 200 px from the canvas's edge: one side, one row each
    const long = bandZoneRounds(
      intoOne(
        Array.from({ length: 36 }, (_, k) => `x${String(k).padStart(2, "0")}`),
        "implemented-by-a-very-long-kind-name",
      ),
      { nodeW: 208, cut: false },
    );
    const zl = (long.l.lines[0] as Line).zone as NonNullable<Line["zone"]>;
    const sl = selectLayout(long.l, { selected: null }, bandPlate(long.l));
    expect([long.rounds, zl.to[1] - zl.from[1], sl.labels.length, sl.dropped, long.l.zoneGrowthCapped, labelProblems(long.l, sl, bandPlate(long.l))]).toEqual([1, 36 * 24 - 4, 36, 0, undefined, []]);
  });

  it("selectLane: a gap keeps 12 px empty for the selected node's lines where the metric says so - the next band starts 4 px later; unset, one lane (8 px) as before", () => {
    const input = intoOne(["a", "b"], "runs");
    const top = (l: ReturnType<typeof layoutBands>) => Math.max(...l.groups.map((g) => g.box.y));
    const plain = layoutBandsAt(input, { nodeW: 208, cut: false });
    const wide = layoutBandsAt({ ...input, metrics: { ...input.metrics, selectLane: 12 } }, { nodeW: 208, cut: false });
    expect(top(wide) - top(plain)).toBe(4);
    expect(wide.height - plain.height).toBe(4);
    expect(layoutBandsAt({ ...input, metrics: { ...input.metrics, selectLane: 8 } }, { nodeW: 208, cut: false })).toEqual(plain);
  });

  it("zone fixed: the 44 px zone never grows - of ten plates on one run four find a place, six are dropped and counted; unset, the zone grows as before", () => {
    const input = intoOne(
      Array.from({ length: 10 }, (_, k) => `x${k}`),
      "runs",
    );
    const fixed = bandZoneRounds({ ...input, zone: "fixed" }, { nodeW: 208, cut: false });
    const z = (fixed.l.lines[0] as Line).zone as NonNullable<Line["zone"]>;
    const s = selectLayout(fixed.l, { selected: null }, bandPlate(fixed.l));
    expect([fixed.rounds, z.to[1] - z.from[1], s.labels.length, s.dropped, fixed.l.zoneGrowthCapped]).toEqual([0, 44, 4, 6, undefined]);
    // no plate on a node, a title or another plate
    expect(labelProblems(fixed.l, s, bandPlate(fixed.l)).filter((p) => !/dropped|no room|left out/i.test(p))).toEqual([]);
    const grown = bandZoneRounds(input, { nodeW: 208, cut: false });
    expect(grown.rounds).toBe(1);
    expect(fixed.l.height).toBeLessThan(grown.l.height);
  });

  it("zone growth takes a second round where the first one's estimate falls short (seed 6, columns); a layout stopped at the round cap is a label problem", () => {
    const i = generateBands(6, { axis: "columns", bands: 2, groups: 6, nodes: 26, edges: 46 });
    const { l, rounds } = bandZoneRounds(i, { nodeW: 208, cut: false });
    const s = selectLayout(l, { selected: null }, bandPlate(l));
    expect([rounds, s.dropped, l.zoneGrowthCapped, labelProblems(l, s, bandPlate(l))]).toEqual([2, 0, undefined, []]);
    expect(plateDrops({ ...l, zoneGrowthCapped: true }, s, bandPlate(l))).toEqual(["layout: zone growth stopped at its round cap"]);
  });

  it("a held line whose plate can never show (both ends group frames) does not widen a zone; one with a node end does - it is plated when that node is selected", () => {
    const long = "implemented-by-a-long-kind";
    // band 0: g:a, g:b; band 1: g:t, g:v - two nodes each, wrap 1, so their lines join frames; v1 alone in g:v
    const base = (edges: BandEdgeIn[], edgeCap = 40): BandLayoutInput => ({
      ...bandBase("columns"),
      wrap: 1,
      edgeCap,
      groups: [bg("g:a", 0, 0), bg("g:b", 0, 1), bg("g:t", 1, 0), bg("g:v", 1, 1)],
      nodes: [bn("a1", "g:a"), bn("a2", "g:a"), bn("b1", "g:b"), bn("b2", "g:b"), bn("t1", "g:t"), bn("t2", "g:t"), bn("v1", "g:v")],
      edges,
    });
    const zoneW = (l: GraphLayout) => {
      const z = (l.lines.find((x) => x.id === "group:g:a|group:g:t") as Line).zone as NonNullable<Line["zone"]>;
      return z.to[0] - z.from[0];
    };
    const runs = [be("e:r1", "a1", "t1", { type: "runs" }), be("e:r2", "a2", "t2", { type: "runs" })];
    // quiet between two frames: never shown
    expect(zoneW(layoutBands(base([...runs, be("e:q", "a1", "t2", { type: long, quiet: true })])))).toBe(112);
    // capped between two frames (edgeCap 1 keeps the two-edge line): never shown
    const capped = layoutBands(base([...runs, be("e:c", "b1", "t1", { type: long })], 1));
    expect([capped.lines.find((x) => x.type === long)?.capped, zoneW(capped)]).toEqual([true, 112]);
    // quiet with a node end (v1): shown with its plate when v1 is selected, so it widens the zone to that plate
    const withNode = layoutBands(base([...runs, be("e:q", "a1", "v1", { type: long, quiet: true })]));
    const q = withNode.lines.find((x) => x.quiet) as Line;
    expect(zoneW(withNode)).toBe(bandPlate(withNode)(q).width);
    const s = selectLayout(withNode, { selected: "v1" }, bandPlate(withNode));
    expect([s.labels.some((x) => x.line === q.id), labelProblems(withNode, s, bandPlate(withNode))]).toEqual([true, []]);
  });
  it("a node whose id starts 'group:' or 'stack:' is a plain node: its plate prints the kind alone; an id that is a group's frame or stack end is refused", () => {
    for (const id of ["group:x", "stack:x"]) {
      const l = layoutBands({ ...bandBase("columns"), wrap: 1, groups: [bg("g:a", 0, 0), bg("g:t", 1, 0)], nodes: [bn("a1", "g:a"), bn(id, "g:t")], edges: [be("e:0", "a1", id, { type: "runs" })] });
      expect([l.lines[0]?.id, bandPlate(l)(l.lines[0] as Line).text, (l.lines[0]?.zone?.to[0] ?? 0) - (l.lines[0]?.zone?.from[0] ?? 0)]).toEqual([`a1|${id}`, "runs", 112]);
    }
    for (const id of ["group:g:a", "stack:g:a"]) expect(() => layoutBands({ ...bandBase("columns"), groups: [bg("g:a", 0, 0), bg("g:t", 1, 0)], nodes: [bn("a1", "g:a"), bn(id, "g:t")], edges: [] }), id).toThrow(RangeError);
  });

  it("no aggregated plate is dropped for want of room: landscape(1) at Far and Near and 30 columns-axis seeds", () => {
    const dropped = (i: BandLayoutInput) => {
      const l = layoutBands(i);
      return selectLayout(l, { selected: null }, bandPlate(l)).dropped;
    };
    expect([dropped({ ...landscape(1), zoom: "far" }), dropped(landscape(1))]).toEqual([0, 0]);
    let seeds = 0;
    for (let seed = 0; seed < 30; seed++) seeds += dropped(generateBands(seed, { axis: "columns", bands: 2 + (seed % 3), groups: 4 + (seed % 4), nodes: 20 + seed, edges: 40 + seed }));
    expect(seeds).toBe(0);
  });

  it("selecting any node of landscape(1) moves no box: the aggregated plates keep their places, the selection's plates take free room or are dropped and counted", () => {
    const l = layoutBands(landscape(1));
    const plate = bandPlate(l);
    const before = JSON.stringify(l);
    const none = selectLayout(l, { selected: null }, plate);
    expect(none.dropped).toBe(0);
    const at = new Map(none.labels.map((x) => [x.line, x.box]));
    const plain = new Set(l.nodes.filter((n) => n.kind === "node").map((n) => n.id));
    let selectionPlates = 0;
    for (const n of l.nodes) {
      const s = selectLayout(l, { selected: n.id }, plate);
      const placed = new Map(s.labels.map((x) => [x.line, x.box]));
      for (const [line, box] of at) expect(placed.get(line), `${n.id} ${line}`).toEqual(box);
      expect(s.labels.length + s.dropped, n.id).toBe(s.lines.filter((x) => x.tone === "selected" || !(plain.has(x.a) && plain.has(x.b))).length);
      expect(labelProblems(l, s, plate), n.id).toEqual([]);
      selectionPlates += s.labels.filter((x) => (l.selectLines ?? []).some((y) => y.id === x.line)).length;
    }
    expect(JSON.stringify(l)).toBe(before);
    expect(selectionPlates).toBeGreaterThan(0);
  });

  it("the audit: an aggregated plate dropped is a label problem; a selected line's plate its zone cannot hold too (zone shorter than the plate, no zone, no room in the canvas)", () => {
    const l = layoutBands(twoBands("columns"));
    const agg = "group:g:a|group:g:c";
    const mine = "a2|d1"; // a plain line: plated only while a2 or d1 is selected
    const shrink = (g: GraphLayout, id: Id, zone: Line["zone"] | ((z: NonNullable<Line["zone"]>) => Line["zone"])) => ({
      ...g,
      lines: g.lines.map((x) => (x.id === id && x.zone ? { ...x, zone: typeof zone === "function" ? zone(x.zone) : zone } : x)),
    });
    const to30 = (z: NonNullable<Line["zone"]>): Line["zone"] => ({ from: z.from, to: [z.from[0] + 30, z.from[1]] as Point });
    const a = shrink(l, agg, to30);
    expect(plateDrops(a, selectLayout(a, { selected: null }, plateStub), plateStub)).toEqual([`${agg}: aggregated plate dropped`]);
    const short = shrink(l, mine, to30);
    const w = plateStub(l.lines.find((x) => x.id === mine) as Line).width;
    expect(plateDrops(short, selectLayout(short, { selected: "a2" }, plateStub), plateStub)).toEqual([`${mine}: plate ${w} wider than its zone 30`]);
    const none = shrink(l, mine, null);
    expect(plateDrops(none, selectLayout(none, { selected: "a2" }, plateStub), plateStub)).toEqual([`${mine}: must carry its plate and has no zone`]);
    // rows: a run beside which the plate fits on neither side of the canvas
    const r = layoutBands(twoBands());
    const z = (r.lines.find((x) => x.id === mine) as Line).zone as NonNullable<Line["zone"]>;
    const narrow = { ...r, width: z.from[0] + 10 };
    const wide = (x: Line) => ({ text: x.type, width: z.from[0] + 20 });
    expect(plateDrops(narrow, selectLayout(narrow, { selected: "a2" }, wide), wide)).toContain(`${mine}: plate ${z.from[0] + 20} has no room beside its zone inside the canvas`);
    // a graph layout (no labelAggregated) is never audited this way
    expect(plateDrops({ ...a, labelAggregated: false }, selectLayout(a, { selected: null }, plateStub), plateStub)).toEqual([]);
  });
  /** Columns: one band, one group of 40 components. */
  const components = (height: number, o: Partial<BandLayoutInput> = {}): BandLayoutInput => ({
    ...bandBase("columns"),
    viewport: { width: 1920, height },
    groups: [bg("g:c", 0, 0)],
    nodes: Array.from({ length: 40 }, (_, k) => bn(`c${String(k).padStart(2, "0")}`, "g:c")),
    edges: [],
    ...o,
  });
  const subColumns = (l: GraphLayout) => new Set(l.nodes.map((n) => n.box.x)).size;
  const pitch = (l: GraphLayout) => {
    const ys = [...new Set(l.nodes.map((n) => n.box.y))].sort((a, b) => a - b);
    return (ys[1] as number) - (ys[0] as number);
  };

  it("a column a little taller than the canvas moves its rows to 8 px before it scrolls", () => {
    // 20 a sub-column: 1536 px with 16 px between cells, 1384 with 8 - at 1440 the rows move closer, at 1600 they need not
    const at1440 = layoutBands(components(1440, { split: true }));
    expect([subColumns(at1440), pitch(at1440), at1440.height]).toEqual([2, 60, 1384]);
    const at1600 = layoutBands(components(1600, { split: true }));
    expect([subColumns(at1600), pitch(at1600), at1600.height]).toEqual([2, 68, 1536]);
    // far taller (40 on one line): moving the rows closer does not make it fit, so they keep 16 px and the canvas scrolls
    const tall = layoutBands(components(1440, { wrap: 40 }));
    expect([subColumns(tall), pitch(tall)]).toEqual([1, 68]);
    // rows axis: the channel between grid lines
    const rows = layoutBands({ ...components(1080), axis: "rows", wrap: 4 });
    expect(pitch(rows)).toBe(52 + 16);
  });

  it("rows moved to 8 px apart keep the selection lines off every node's edge (the channel and the corridor are half the gap used)", () => {
    const nodes = [...Array.from({ length: 12 }, (_, k) => bn(`a${String(k).padStart(2, "0")}`, "g:a")), bn("t1", "g:t")];
    const edges = Array.from({ length: 12 }, (_, k) => be(`e:${k}`, `a${String(k).padStart(2, "0")}`, "t1"));
    for (const [axis, height] of [
      ["rows", 560],
      ["columns", 430],
    ] as const) {
      const i: BandLayoutInput = { ...bandBase(axis), viewport: { width: 1920, height }, wrap: 4, groups: [bg("g:a", 0, 0), bg("g:t", 1, 0)], nodes, edges };
      const l = layoutBands(i);
      expect(l.height).toBeLessThanOrEqual(height);
      expect(layoutBandsAt(i, { nodeW: 208, cut: false }).height, axis).toBeGreaterThan(height);
      expect(bandLineProblems(l, l.selectLines ?? []), axis).toEqual([]);
      expect(bandLineProblems(l)).toEqual([]);
    }
  });

  it("split divides a band's top-level groups only; a child group keeps its own wrap", () => {
    const i: BandLayoutInput = {
      ...components(1080),
      groups: [bg("g:c", 0, 0), bg("g:k", 0, 1, { parent: "g:c" })],
      nodes: [...components(1080).nodes, ...Array.from({ length: 10 }, (_, k) => bn(`k${k}`, "g:k"))],
    };
    const shape = (l: GraphLayout) => {
      const kids = l.nodes.filter((n) => n.group === "g:k");
      return [new Set(kids.map((n) => n.box.x)).size, new Set(kids.map((n) => n.box.y)).size];
    };
    const split = layoutBands({ ...i, split: true });
    expect(new Set(split.nodes.filter((n) => n.group === "g:c").map((n) => n.box.x)).size).toBe(3);
    expect(shape(split)).toEqual(shape(layoutBands(i)));
    expect(bandBoxProblems(split)).toEqual([]);
  });

  it("split: 40 components -> 3 sub-columns at 1080 height, 2 at 1440", () => {
    expect(subColumns(layoutBands(components(1080, { split: true })))).toBe(3);
    expect(subColumns(layoutBands(components(1440, { split: true })))).toBe(2);
    // rows divided evenly: 14, 14, 12
    const l = layoutBands(components(1080, { split: true }));
    const perColumn = [...new Set(l.nodes.map((n) => n.box.x))].sort((a, b) => a - b).map((x) => l.nodes.filter((n) => n.box.x === x).length);
    expect(perColumn).toEqual([14, 14, 12]);
    // split is the columns axis's: the rows axis ignores it
    expect(JSON.stringify(layoutBands({ ...components(1080, { split: true }), axis: "rows" }))).toBe(JSON.stringify(layoutBands({ ...components(1080), axis: "rows" })));
  });

  /** Hooks: five bands, one group of twelve hooks each, as many a grid line as the band holds. */
  const hookBands = (width: number): BandLayoutInput => ({
    ...bandBase(),
    viewport: { width, height: 1440 },
    wrap: "fit",
    groups: Array.from({ length: 5 }, (_, k) => bg(`g:${k}`, k, 0)),
    nodes: Array.from({ length: 60 }, (_, k) => bn(`h${String(k).padStart(2, "0")}`, `g:${Math.floor(k / 12)}`)),
    edges: [],
  });
  const perLine = (l: GraphLayout) => l.nodes.filter((n) => n.group === "g:0" && n.box.y === l.nodes.find((x) => x.group === "g:0")?.box.y).length;

  it("wrap fit: 4 hooks per line at 1920, 6 at 2560", () => {
    // the viewport is the canvas, not the screen. Nodes a line = floor((width - 2 margin - 2 groupPad + cellGap) /
    // (nodeW + cellGap))
    expect([perLine(layoutBands(hookBands(1188))), perLine(layoutBands(hookBands(1708)))]).toEqual([4, 6]);
    expect([perLine(layoutBands(hookBands(1295))), perLine(layoutBands(hookBands(1296)))]).toEqual([4, 5]);
  });

  it("fitBandLevel picks far for landscape(1) at 1920x1080", () => {
    // fitBandLevel: the widest level that fits, Far when none does
    const i = landscape(1);
    for (const zoom of ["near", "middle"] as const) {
      const l = layoutBands({ ...i, zoom });
      expect(l.width > 1920 || l.height > 1080).toBe(true);
    }
    expect(fitBandLevel(i)).toBe("far");
    // and a canvas that fits at Near is Near; one that fits only at Middle is Middle
    expect(fitBandLevel(twoBands())).toBe("near");
    const big: BandLayoutInput = { ...bandBase(), viewport: { width: 1920, height: 800 }, groups: [bg("g:a", 0, 0)], nodes: Array.from({ length: 200 }, (_, k) => bn(`n${String(k).padStart(3, "0")}`, "g:a")), edges: [] };
    const near = layoutBands(big);
    expect(near.height).toBeGreaterThan(800);
    expect(layoutBands({ ...big, zoom: "middle" }).height).toBeLessThanOrEqual(800);
    expect(fitBandLevel(big)).toBe("middle");
  });
});

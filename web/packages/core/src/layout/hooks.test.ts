import { describe, expect, it } from "vitest";
import { edgeCounts } from "./counts";
import { layoutGraph } from "./layout";
import { capLines, type EndKind, type RoutePreLine } from "./route";
import { selectLayout } from "./select";
import { edgeBuckets, labelProblems } from "./testing/audit";
import { base, brackets, capped, edge, EDGE_TYPES, fan, FOCUS, jumpsAcross, node, pathOf, piled401, plateStub, star, withDegrees } from "./testing/graphs";
import { defaultCap, type CapRule, type GraphLayout, type GraphLayoutInput, type Id, type LayoutEdgeIn, type Line } from "./types";

/** The band stage's cap rule. */
const atlas: CapRule = { unit: "lines", ends: "all", rank: "edgeCount" };

/** 41 lines from the focus, the i-th of 1 + (5i mod 12) edges (1 to 12). */
function lines41(): GraphLayoutInput {
  const nodes = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  for (let i = 0; i < 41; i++) {
    const id = `k:${String(i).padStart(2, "0")}`;
    nodes.push(node(id, 1));
    for (let j = 0; j <= (i * 5) % 12; j++) edges.push(edge(`e:${id}:${String(j).padStart(2, "0")}`, FOCUS, id));
  }
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges, edgeCap: 40 });
}

const pl = (a: Id, b: Id, n: number, o: Partial<RoutePreLine> = {}): RoutePreLine => ({
  id: `${a}|${b}`,
  ids: Array.from({ length: n }, (_, k) => `e:${a}:${b}:${k}`),
  a,
  b,
  cls: "bus",
  type: "links",
  types: ["links"],
  headA: false,
  headB: true,
  towardFocus: false,
  planned: false,
  origin: "file",
  ...o,
});
const kindOf = (id: Id): EndKind => (id.startsWith("group:") ? "group" : id.startsWith("pile:") ? "pile" : id.startsWith("stack:") ? "stack" : "node");
const env = { focus: FOCUS, edgeTypeOrder: EDGE_TYPES, kindOf };
/** The ranking the cap uses, read off the cap itself: the line that is kept first, second, ... as the cap grows by one line. */
function ranking(pre: readonly RoutePreLine[], rule: CapRule): Id[] {
  const out: Id[] = [];
  for (let n = 1; n <= pre.length; n++) {
    const cappedNow = capLines(pre, { ...rule, unit: "lines" }, n, env);
    const kept = pre.filter((l) => !cappedNow.has(l.id) && !out.includes(l.id) && l.cls !== "jump").map((l) => l.id);
    out.push(...kept);
  }
  return out;
}

const placedOf = (l: GraphLayout) => ({ placed: new Map(l.nodes.map((n) => [n.id, n])) });
/** `edgeCounts` over a layout's public lines; the inside and off-path ids come from the audit (neither is under test here). */
function recount(i: GraphLayoutInput, l: GraphLayout) {
  const b = edgeBuckets(i, l);
  return { b, c: edgeCounts(i, placedOf(l), l.lines, l.jumps, [...b.inside], [...b.offPath]) };
}
const sizes = (b: ReturnType<typeof edgeBuckets>) => ({ drawn: b.drawn.size, aggregated: b.aggregated.size, held: { jump: b.jump.size, inside: b.inside.size, cap: b.cap.size, offPath: b.offPath.size, quiet: b.quiet.size } });

describe("the cap rule", () => {
  it("cap default: an input with cap = the default rule lays out to the same JSON as one without", () => {
    for (const i of [star(40), fan(3, 5), brackets(), piled401({ open: 1 }), pathOf([2, 3, 3]), capped(10), jumpsAcross(), lines41()]) expect(JSON.stringify(layoutGraph({ ...i, cap: defaultCap }))).toBe(JSON.stringify(layoutGraph(i)));
    expect(defaultCap).toEqual({ unit: "edges", ends: "nodes", rank: "focus" });
  });

  it("cap unit lines: 41 lines of 1 to 12 edges with edgeCap 40 -> 40 kept, the 41st capped, whatever the edges they carry", () => {
    const i = lines41();
    const l = layoutGraph({ ...i, cap: { unit: "lines", ends: "nodes", rank: "focus" } });
    expect(l.lines).toHaveLength(41);
    expect(new Set(l.lines.map((x) => x.ids.length)).size).toBe(12);
    expect(l.lines.filter((x) => x.capped).map((x) => x.id)).toEqual(["f:0|k:40"]);
    const last = l.lines.find((x) => x.capped) as Line;
    expect(l.counts.edges).toMatchObject({ lines: 40, drawn: i.edges.length - last.ids.length, held: { cap: last.ids.length } });
    expect(i.edges.length).toBeGreaterThan(200);
  });

  it("unit edges: the running edge sum stays within edgeCap", () => {
    const l = layoutGraph(lines41());
    const byId = [...l.lines].sort((a, b) => (a.id < b.id ? -1 : 1));
    const firstCapped = byId.findIndex((x) => x.capped);
    expect(firstCapped).toBeGreaterThan(0);
    expect(byId.slice(firstCapped).every((x) => x.capped)).toBe(true);
    const kept = byId.slice(0, firstCapped).reduce((s, x) => s + x.ids.length, 0);
    expect(kept).toBeLessThanOrEqual(40);
    expect(kept + (byId[firstCapped] as Line).ids.length).toBeGreaterThan(40);
    expect(l.counts.edges).toMatchObject({ drawn: kept, lines: firstCapped });
  });

  it("cap ends all: a group-frame, a pile and a stack line are ranked and capped like node lines; a jump never", () => {
    const pre = [pl("group:a", "n:x", 9), pl("pile:1:task", "n:y", 7), pl("n:z", "stack:2", 5), pl("n:p", "n:q", 3), pl("n:j", "n:k", 50, { cls: "jump" })];
    expect([...capLines(pre, atlas, 2, env)].sort()).toEqual(["n:p|n:q", "n:z|stack:2"]);
    expect([...capLines(pre, atlas, 0, env)].sort()).toEqual(["group:a|n:x", "n:p|n:q", "n:z|stack:2", "pile:1:task|n:y"]);
    // through the engine: 8 pile lines of 50 edges at a cap of 5 lines; stacks at Far; jumps never
    const p = piled401();
    const l = layoutGraph({ ...p, edgeCap: 5, cap: atlas });
    expect(l.lines.map((x) => x.capped)).toEqual([false, false, false, false, false, true, true, true]);
    const f: GraphLayoutInput = { ...fan(5, 40), zoom: "far", edgeCap: 3, cap: atlas };
    const far = layoutGraph(f);
    expect(far.lines.filter((x) => !x.capped)).toHaveLength(3);
    expect(far.lines.some((x) => x.capped && [x.a, x.b].some((e) => e.startsWith("stack:")))).toBe(true);
    const j = layoutGraph({ ...jumpsAcross(), edgeCap: 0, cap: atlas });
    expect(j.lines.every((x) => x.capped)).toBe(true);
    expect(j.jumps.length).toBeGreaterThan(0);
    expect(j.jumps.some((x) => x.capped)).toBe(false);
  });

  it("ends nodes: a pile line is never capped", () => {
    const pre = [pl("group:a", "n:x", 9), pl("pile:1:task", "n:y", 7), pl("n:z", "stack:2", 5), pl("n:p", "n:q", 3)];
    expect([...capLines(pre, { unit: "lines", ends: "nodes", rank: "edgeCount" }, 0, env)]).toEqual(["n:p|n:q"]);
    const l = layoutGraph({ ...piled401(), edgeCap: 5, cap: { unit: "lines", ends: "nodes", rank: "edgeCount" } });
    expect(l.lines.every((x) => !x.capped)).toBe(true);
  });

  const ranked = () => [
    pl(FOCUS, "n:a", 1, { towardFocus: true }),
    pl("n:b", "n:x", 5, { type: "cites", types: ["cites"] }),
    pl("n:c", "n:x", 5),
    pl("n:d", "n:x", 5, { type: "mixed", types: ["cites", "links"] }),
    pl("n:e", "n:x", 6, { type: "touched-by", types: ["touched-by"] }),
    pl("n:f", "n:x", 2, { towardFocus: true, type: "mentions", types: ["mentions"] }),
  ];

  it("cap rank edgeCount: ids.length desc, then edgeTypeOrder (a mixed line by its strongest type), then id - incidence to the focus ignored", () => {
    expect(ranking(ranked(), atlas)).toEqual(["n:e|n:x", "n:c|n:x", "n:d|n:x", "n:b|n:x", "n:f|n:x", "f:0|n:a"]);
  });

  it("rank focus: the graph layout's order", () => {
    expect(ranking(ranked(), { unit: "lines", ends: "all", rank: "focus" })).toEqual(["f:0|n:a", "n:f|n:x", "n:c|n:x", "n:d|n:x", "n:b|n:x", "n:e|n:x"]);
  });

  it("diffFirst: a line carrying a DiffMark edge ranks before a heavier unmarked line", () => {
    const pre = [...ranked(), pl("n:m", "n:x", 1, { diff: "changed" })];
    expect(ranking(pre, { ...atlas, diffFirst: true })[0]).toBe("n:m|n:x");
    expect(ranking(pre, atlas).indexOf("n:m|n:x")).toBe(6);
    expect(ranking(pre, atlas)[0]).toBe("n:e|n:x");
  });

  it("a quiet line is never capped and takes no place under the cap", () => {
    const pre = [pl("n:q", "n:x", 9, { quiet: true }), pl("n:c", "n:x", 5), pl("n:d", "n:x", 4)];
    expect([...capLines(pre, atlas, 1, env)]).toEqual(["n:d|n:x"]);
  });
});

describe("the first bucket", () => {
  it("first bucket: an edge both quiet and a jump counts as quiet", () => {
    const i = jumpsAcross();
    const l = layoutGraph(i);
    const q: GraphLayout = { ...l, jumps: l.jumps.map((x, k) => (k === 0 ? { ...x, quiet: true } : x)) };
    const ids = (q.jumps[0] as Line).ids;
    const { b, c } = recount(i, q);
    expect([...b.quiet]).toEqual(ids);
    expect(ids.some((id) => b.jump.has(id))).toBe(false);
    expect(c.held).toMatchObject({ quiet: ids.length, jump: l.counts.edges.held.jump - ids.length });
    expect(c.total).toBe(l.counts.edges.total);
  });

  it("first bucket: an edge on a capped aggregated line counts as cap", () => {
    const i: GraphLayoutInput = { ...piled401(), edgeCap: 5, cap: atlas };
    const l = layoutGraph(i);
    expect(l.counts.edges).toMatchObject({ total: 400, lines: 5, drawn: 0, aggregated: 250, held: { cap: 150 } });
    const b = edgeBuckets(i, l);
    expect([b.aggregated.size, b.cap.size]).toEqual([250, 150]);
    for (const x of l.lines.filter((y) => y.capped)) for (const id of x.ids) expect(b.cap.has(id)).toBe(true);
  });

  it("edgeCounts = audit.edgeBuckets on the same layout, quiet included", () => {
    const quietSome = (l: GraphLayout): GraphLayout => ({
      ...l,
      lines: l.lines.map((x, k) => (k % 3 === 0 ? { ...x, quiet: true } : x)),
      jumps: l.jumps.map((x, k) => (k % 2 === 0 ? { ...x, quiet: true } : x)),
    });
    const cases: GraphLayoutInput[] = [jumpsAcross(), capped(10), { ...piled401({ open: 1 }), edgeCap: 5, cap: atlas }, { ...fan(5, 40), zoom: "far", edgeCap: 3, cap: atlas }, pathOf([2, 3, 3])];
    let quiet = 0;
    for (const i of cases)
      for (const l of [layoutGraph(i), quietSome(layoutGraph(i))]) {
        const { b, c } = recount(i, l);
        expect({ drawn: c.drawn, aggregated: c.aggregated, held: c.held }).toEqual(sizes(b));
        expect(c.drawn + c.aggregated + c.held.jump + c.held.inside + c.held.cap + c.held.offPath + c.held.quiet).toBe(i.edges.length);
        expect(c.lines).toBe(l.lines.filter((x) => !x.capped && !x.quiet).length);
        quiet += c.held.quiet;
      }
    expect(quiet).toBeGreaterThan(0);
  });

  it("a quiet line in the base lines is held back: not drawn until one of its ends is selected, never moved", () => {
    const l = layoutGraph(fan(3, 5));
    const src = l.lines.find((x) => x.a !== FOCUS && x.b !== FOCUS) as Line;
    const q: GraphLayout = { ...l, lines: l.lines.map((x) => (x.id === src.id ? { ...x, quiet: true } : x)) };
    expect(selectLayout(q, { selected: null }, plateStub).lines.some((x) => x.id === src.id)).toBe(false);
    expect(selectLayout(q, { selected: FOCUS }, plateStub).lines.some((x) => x.id === src.id)).toBe(false);
    expect(selectLayout(q, { selected: src.a }, plateStub).lines.find((x) => x.id === src.id)).toMatchObject({ tone: "selected", points: src.points });
  });
});

describe("aggregated labels", () => {
  it("placeLabels plates every aggregated line only when labelAggregated is set", () => {
    const l = layoutGraph({ ...fan(5, 40), zoom: "far" });
    const plain = new Set(l.nodes.filter((n) => n.kind === "node").map((n) => n.id));
    const ofFocus = (x: Line) => x.a === FOCUS || x.b === FOCUS;
    const aggregated = (x: Line) => !(plain.has(x.a) && plain.has(x.b));
    const off = selectLayout(l, { selected: null }, plateStub);
    expect(off.labels.length + off.dropped).toBe(off.lines.filter(ofFocus).length);
    const withFlag: GraphLayout = { ...l, labelAggregated: true };
    const on = selectLayout(withFlag, { selected: null }, plateStub);
    const extra = on.lines.filter((x) => !ofFocus(x) && aggregated(x));
    expect(extra.length).toBeGreaterThan(0);
    expect(on.labels.length + on.dropped).toBe(on.lines.filter(ofFocus).length + extra.length);
    const byId = new Map(on.lines.map((x) => [x.id, x]));
    for (const lab of on.labels) {
      const x = byId.get(lab.line) as Line;
      expect(ofFocus(x) || aggregated(x)).toBe(true);
    }
    expect(on.labels.some((lab) => !ofFocus(byId.get(lab.line) as Line))).toBe(true);
    // the focus's labels come first and are the ones placed without the flag
    expect(on.labels.slice(0, off.labels.length)).toEqual(off.labels);
    expect(labelProblems(withFlag, on, plateStub)).toEqual([]);
    expect(on.lines).toEqual(off.lines);
  });
});

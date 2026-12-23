import { describe, expect, it } from "vitest";
import { assignLanes, type PreLine } from "./lanes";
import { layoutGraph } from "./layout";
import { brackets, edge, FOCUS, jumpsAcross, node, star, withDegrees } from "./testing/graphs";
import { defaultMetrics, type GraphLayout, type GraphLayoutInput, type Line } from "./types";

const laneOf = (l: GraphLayout, line: Line) => {
  const n = l.nodes.find((x) => x.id === line.a);
  return (line.points[1]?.[0] ?? 0) - ((n?.box.x ?? 0) + (n?.box.w ?? 0));
};

describe("lanes", () => {
  it("one bus per owner: all edges of the focus to column 1 share one run 16 px beside it", () => {
    const l = layoutGraph(star(7));
    const f = l.nodes.find((n) => n.id === FOCUS);
    const right = l.lines.filter((x) => x.a === FOCUS && x.b.startsWith("s:") && l.nodes.find((n) => n.id === x.b)?.column === 1);
    expect(right).toHaveLength(4);
    const bent = right.filter((x) => x.points.length > 2);
    expect(bent.length).toBeGreaterThanOrEqual(3);
    for (const x of bent) expect(x.points[1]?.[0]).toBe((f?.box.x ?? 0) + 200 + 16);
    const left = l.lines.filter((x) => l.nodes.find((n) => n.id === x.b)?.column === -1);
    for (const x of left.filter((y) => y.points.length > 2)) expect(x.points[1]?.[0]).toBe((f?.box.x ?? 0) - 16);
  });

  it("brackets nest, the shortest innermost; every bracket has its own lane from 16 px, 8 apart (disjoint spans too)", () => {
    const l = layoutGraph(brackets());
    const lanes = Object.fromEntries(l.lines.filter((x) => x.kind === "bracket").map((x) => [x.id, laneOf(l, x)]));
    expect(lanes).toEqual({ "b:0|b:1": 16, "b:1|b:2": 24, "b:3|b:4": 32, "b:0|b:2": 40, "b:2|b:4": 48, "b:0|b:4": 56 });
  });

  it("bus runs start after the brackets of the same column", () => {
    const b = brackets();
    const i = withDegrees({ ...b, nodes: [...b.nodes, node("o:1", 2, { via: "b:0" })], edges: [...b.edges, edge("e:o", "b:0", "o:1")] });
    const l = layoutGraph(i);
    const bus = l.lines.find((x) => x.id === "b:0|o:1") as Line;
    expect(laneOf(l, bus)).toBe(64);
  });

  it("one gap's lanes in order: brackets, then the jump leg, then the buses, from 16 px, 8 apart", () => {
    // gap 1>2: r:1|r:2 is a bracket, l:2 -> r:3 jumps down its leg there, r:1 and r:2 own the buses to r:3
    const j = jumpsAcross();
    const l = layoutGraph(withDegrees({ ...j, edges: [...j.edges, edge("e:br", "r:1", "r:2", { type: "mentions" }), edge("e:r23", "r:2", "r:3")] }));
    const r1 = l.nodes.find((n) => n.id === "r:1");
    const face = (r1?.box.x ?? 0) + (r1?.box.w ?? 0);
    const at = (x: Line | undefined, k: number) => (x?.points.at(k)?.[0] ?? 0) - face;
    const line = (id: string) => l.lines.find((x) => x.id === id);
    // r:1 and r:3 share a row: that run is straight and takes no lane, so r:2's bus is the first after the jump leg
    expect(line("r:1|r:3")?.points).toHaveLength(2);
    expect([
      at(line("r:1|r:2"), 1),
      at(
        l.jumps.find((x) => x.id === "l:2|r:3"),
        -2,
      ),
      at(line("r:2|r:3"), 1),
    ]).toEqual([16, 24, 32]);
  });

  it("buses whose spans do not overlap still take a lane each", () => {
    // gap 1>2: a (row 0) -> a2 (row 1) and b (row 4) -> b2 (row 5): disjoint spans, yet two lanes
    const pre = (a: string, b: string): PreLine => ({ id: `${a}|${b}`, ids: [`e:${a}`], a, b, cls: "bus", type: "links", types: ["links"], headA: false, headB: true, towardFocus: true, planned: false, origin: "file" });
    const cols = new Map([
      ["a", 1],
      ["b", 1],
      ["a2", 2],
      ["b2", 2],
    ]);
    const y = new Map([
      ["a", 0],
      ["a2", 64],
      ["b", 256],
      ["b2", 320],
    ]);
    const gaps = assignLanes([pre("a", "a2"), pre("b", "b2")], y, defaultMetrics, { mode: "neighbourhood", columns: [1, 2], col: (id) => cols.get(id) as number, from: FOCUS, to: undefined });
    // both downward: the lower owner innermost (disjoint spans cross in neither order)
    expect(gaps.get("1>2")?.buses).toEqual([
      { owner: "a", lane: 24 },
      { owner: "b", lane: 16 },
    ]);
  });

  it("a gap widens by 8 per lane past what 152 holds and keeps 24 px after the last lane", () => {
    const wide = (owners: number): GraphLayoutInput => {
      const nodes = [node(FOCUS, 0), node("t", 2, { via: "o:0" })];
      const edges = [];
      for (let k = 0; k < owners; k++) {
        nodes.push(node(`o:${k}`, 1));
        edges.push(edge(`e:f${k}`, FOCUS, `o:${k}`), edge(`e:t${k}`, `o:${k}`, "t"));
      }
      return withDegrees({ ...star(0), nodes, edges });
    };
    const gapOf = (l: GraphLayout) => {
      const x1 = l.nodes.find((n) => n.column === 1)?.box.x ?? 0;
      const x2 = l.nodes.find((n) => n.column === 2)?.box.x ?? 0;
      return x2 - x1 - 200;
    };
    expect(gapOf(layoutGraph(wide(5)))).toBe(152);
    // the owner on t's row runs straight and takes no lane: n owners, n - 1 lanes
    expect(gapOf(layoutGraph(wide(20)))).toBe(16 + 8 * 18 + 24);
    expect(gapOf(layoutGraph(wide(21)))).toBe(16 + 8 * 19 + 24);
  });

  it("owners whose lines are all held back (ctx.held) take no lane of their own: they share one after the live owners of their column", () => {
    const pre = (a: string, b: string): PreLine => ({ id: `${a}|${b}`, ids: [`e:${a}:${b}`], a, b, cls: "bus", type: "links", types: ["links"], headA: false, headB: true, towardFocus: true, planned: false, origin: "file" });
    const y = new Map([
      ["a1", 0],
      ["a2", 64],
      ["a3", 128],
      ["a4", 192],
      ["b1", 64],
      ["b2", 128],
      ["b3", 192],
      ["b4", 256],
    ]);
    const ctx = { mode: "impact" as const, columns: [1, 2], col: (id: string) => (id.startsWith("a") ? 1 : 2), from: "", to: undefined };
    const lines = [pre("a1", "b1"), pre("a2", "b2"), pre("a3", "b3"), pre("a4", "b4")];
    const all = assignLanes(lines, y, defaultMetrics, ctx).get("1>2");
    expect([all?.buses.length, new Set(all?.buses.map((b) => b.lane)).size, all?.need]).toEqual([4, 4, 16 + 8 * 3 + 24]);
    const g = assignLanes(lines, y, defaultMetrics, { ...ctx, held: new Set(["a2|b2", "a3|b3", "a4|b4"]) }).get("1>2");
    expect(g?.buses).toEqual([
      { owner: "a1", lane: 16 },
      { owner: "a2", lane: 24 },
      { owner: "a3", lane: 24 },
      { owner: "a4", lane: 24 },
    ]);
    expect(g?.need).toBe(16 + 8 + 24);
    // an owner with one live line keeps its own lane
    const one = assignLanes([...lines, pre("a2", "b1")], y, defaultMetrics, { ...ctx, held: new Set(["a2|b2", "a3|b3", "a4|b4"]) }).get("1>2");
    expect(new Set(one?.buses.filter((b) => b.owner !== "a3" && b.owner !== "a4").map((b) => b.lane)).size).toBe(2);
    expect(one?.need).toBe(16 + 8 * 2 + 24);
  });

  it("an owner in the gap's outer column takes its lane after every inner-column owner (band owner policy): two owners on one row keep their runs apart", () => {
    const pre = (a: string, b: string): PreLine => ({ id: `${a}|${b}`, ids: [`e:${a}:${b}`], a, b, cls: "bus", type: "links", types: ["links"], headA: false, headB: true, towardFocus: true, planned: false, origin: "file" });
    const y = new Map([
      ["m1", 0],
      ["m2", 64],
      ["m3", 128],
      ["b1", 0],
      ["b2", 64],
      ["b3", 128],
    ]);
    const ctx = { mode: "impact" as const, columns: [1, 2], col: (id: string) => (id.startsWith("m") ? 1 : 2), from: "", to: undefined, owner: (a: string) => (a === "m1" ? "m1" : "b1") };
    const g = assignLanes([pre("m1", "b2"), pre("m1", "b3"), pre("m2", "b1"), pre("m3", "b1")], y, defaultMetrics, ctx).get("1>2");
    // m1's run leaves the inner face, b1's the outer face, both on row 0: m1 inside (16), b1 beyond it (24), so they never share a stretch
    expect(g?.buses).toEqual([
      { owner: "b1", lane: 24 },
      { owner: "m1", lane: 16 },
    ]);
  });
});

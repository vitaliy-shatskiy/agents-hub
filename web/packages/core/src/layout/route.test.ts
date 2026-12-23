import { describe, expect, it } from "vitest";
import { assignLanes, type PreLine } from "./lanes";
import { layoutGraph } from "./layout";
import { routeLines } from "./route";
import { edgeBuckets, lineProblems } from "./testing/audit";
import { expectGolden } from "./testing/golden";
import { base, brackets, capped, edge, fan, FOCUS, jumpsAcross, node, pathOf, piled401, star, withDegrees } from "./testing/graphs";
import { toSvg } from "./testing/svg";
import { defaultMetrics, type GraphLayout, type GraphLayoutInput, type Id, type LayoutEdgeIn, type LayoutNodeIn, type Line, type Point } from "./types";

function impact4(): GraphLayoutInput {
  const nodes: LayoutNodeIn[] = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  for (let c = 1; c <= 4; c++)
    for (let k = 0; k < 3; k++) {
      const via = c === 1 ? FOCUS : `i:${c - 1}:${k}`;
      nodes.push(node(`i:${c}:${k}`, c, { via, type: k ? "fact" : "task" }));
      edges.push(edge(`e:${c}:${k}`, via, `i:${c}:${k}`, { type: "blocks" }));
    }
  edges.push(edge("e:jump", "i:1:0", "i:3:2", { type: "blocks" }), edge("e:br", "i:2:0", "i:2:2", { type: "cites" }), edge("e:x", "i:1:1", "i:2:0"));
  return withDegrees({ ...base("impact"), focus: FOCUS, nodes, edges });
}

function sixInto(): GraphLayoutInput {
  const nodes: LayoutNodeIn[] = [node(FOCUS, 0), node("t", 2, { via: "o:0" })];
  const edges: LayoutEdgeIn[] = [];
  for (let k = 0; k < 6; k++) {
    nodes.push(node(`o:${k}`, 1));
    edges.push(edge(`e:f${k}`, FOCUS, `o:${k}`), edge(`e:t${k}`, `o:${k}`, "t"));
  }
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges });
}

/**
 * Column 1: r:0..r:6 on rows 0..6; column 2: "t" alone (row 3), or "x" (via r:1, row 2) and "y" (via r:4, row 3) when
 * an edge names them; `into` lists the edges [source row, far node].
 */
function seven(into: readonly (readonly [number, string])[]): GraphLayoutInput {
  const nodes: LayoutNodeIn[] = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  for (let r = 0; r < 7; r++) {
    nodes.push(node(`r:${r}`, 1));
    edges.push(edge(`e:${r}`, FOCUS, `r:${r}`));
  }
  const fars = [...new Set(into.map(([, f]) => f))].sort();
  for (const f of fars) nodes.push(node(f, 2, { via: f === "y" ? "r:4" : "r:1" }));
  into.forEach(([r, f], k) => edges.push(edge(`e:${f}${k}`, `r:${r}`, f)));
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges });
}

/** Proper crossings between the given lines: a horizontal segment of one through the interior of another's vertical. */
function crossings(lines: readonly Line[]): number {
  const segs = (x: Line) => x.points.slice(1).map((q, k) => [x.points[k] as Point, q] as const);
  let n = 0;
  for (const p of lines)
    for (const q of lines) {
      if (p === q) continue;
      for (const [h1, h2] of segs(p)) {
        if (h1[1] !== h2[1]) continue;
        const y = h1[1];
        n += segs(q).filter(([v1, v2]) => v1[0] === v2[0] && v1[0] > Math.min(h1[0], h2[0]) && v1[0] < Math.max(h1[0], h2[0]) && y > Math.min(v1[1], v2[1]) && y < Math.max(v1[1], v2[1])).length;
      }
    }
  return n;
}

function acrossPiles(): GraphLayoutInput {
  const s = star(151);
  return withDegrees({ ...s, edges: [...s.edges, edge("e:across", "s:001", "s:000")] });
}

const fixtures = (): [string, GraphLayoutInput][] => [
  ["fan", fan(3, 5)],
  ["fan-both", fan(5, 6)],
  ["brackets", brackets()],
  ["star", star(40)],
  ["piled", piled401({ open: 1 })],
  ["path", pathOf([2, 3, 3])],
  ["path-direct", pathOf([1, 3, 4])],
  ["impact", impact4()],
  ["six", sixInto()],
  ["jumps", jumpsAcross()],
  ["capped", capped(10)],
];

/** The base lines, then the base lines plus one node's jumps (jumps of different nodes are never drawn together). */
function drawnSets(l: GraphLayout): (readonly Line[])[] {
  const base = l.lines.filter((x) => !x.capped);
  const out: (readonly Line[])[] = [l.lines];
  for (const n of l.nodes) {
    const own = l.jumps.filter((j) => j.a === n.id || j.b === n.id);
    if (own.length) out.push([...base, ...l.lines.filter((x) => x.capped && (x.a === n.id || x.b === n.id)), ...own]);
  }
  return out;
}

const pointsOf = (l: GraphLayout, id: Id) => [...l.lines, ...l.jumps].find((x) => x.id === id)?.points ?? [];

describe("routing", () => {
  it("no segment enters a node box (fan, brackets, piled-401, path)", () => {
    for (const [name, i] of fixtures()) {
      const l = layoutGraph(i);
      expect(
        lineProblems([...l.lines, ...l.jumps], l).filter((p) => p.includes("enters")),
        name,
      ).toEqual([]);
    }
  });

  it("no collinear overlap between two lines that share no end node", () => {
    for (const [name, i] of fixtures()) {
      const l = layoutGraph(i);
      for (const set of drawnSets(l)) expect(lineProblems(set, l), name).toEqual([]);
    }
  });

  it("a far run takes the next port when port 0 lies on another owner's run", () => {
    // o:2 sits on t's row and owns a run to u; o:0's line into t must not ride o:2's horizontal.
    const i = sixInto();
    const j = withDegrees({ ...i, nodes: [...i.nodes, node("u", 2, { via: "o:2" })], edges: i.edges.filter((e) => e.id !== "e:t2").concat(edge("e:u", "o:2", "u")) });
    const l = layoutGraph(j);
    expect(lineProblems(l.lines, l)).toEqual([]);
  });

  it("six buses into one node: ports in the sources' order, the middle two share port 0 and overlap only lines into that node", () => {
    const l = layoutGraph(sixInto());
    const t = l.nodes.find((n) => n.id === "t");
    const cy = (t?.box.y ?? 0) + 26;
    const ends = [0, 1, 2, 3, 4, 5].map((k) => (pointsOf(l, `o:${k}|t`).at(-1)?.[1] ?? 0) - cy);
    expect(ends).toEqual([-16, -8, 0, 0, 8, 16]);
    expect(t?.ports).toEqual([-16, -8, 0, 8, 16]);
    expect(lineProblems(l.lines, l)).toEqual([]);
  });

  it("buses into one node cross zero times: two sources above, two below, one above and one below (the shortest span innermost)", () => {
    for (const [name, from] of [
      ["above", [0, 1]],
      ["below", [5, 6]],
      ["mixed", [1, 5]],
    ] as const) {
      const l = layoutGraph(seven(from.map((r) => [r, "t"])));
      expect(crossings(l.lines.filter((x) => x.b === "t")), name).toBe(0);
    }
  });

  it("interleaved spans may cross: r:1 down to y (span rows 1-3) and r:4 up to x (rows 2-4) cross once, the minimum of both lane orders", () => {
    const l = layoutGraph(
      seven([
        [1, "y"],
        [4, "x"],
      ]),
    );
    expect(crossings(l.lines.filter((x) => x.b === "x" || x.b === "y"))).toBe(1);
  });

  it("interleaved one-direction buses cross zero times: downward, the lower owner innermost; upward, the upper", () => {
    for (const [name, into] of [
      [
        "down",
        [
          [0, "x"],
          [1, "y"],
        ],
      ],
      [
        "up",
        [
          [4, "x"],
          [5, "y"],
        ],
      ],
    ] as const) {
      const l = layoutGraph(seven(into));
      expect(crossings(l.lines.filter((x) => x.b === "x" || x.b === "y")), name).toBe(0);
    }
  });

  it("a straight run takes no lane: 150 owners each straight across one gap leave it at its minimum width", () => {
    const nodes: LayoutNodeIn[] = [node(FOCUS, 0)];
    const edges: LayoutEdgeIn[] = [];
    for (let k = 0; k < 150; k++) {
      const a = `a:${String(k).padStart(3, "0")}`;
      const b = `b:${String(k).padStart(3, "0")}`;
      nodes.push(node(a, 1), node(b, 2, { via: a }));
      edges.push(edge(`e:${a}`, FOCUS, a), edge(`e:${b}`, a, b));
    }
    const l = layoutGraph(withDegrees({ ...base(), focus: FOCUS, nodes, edges, metrics: { pileOver: 400 } }));
    const x1 = l.nodes.find((n) => n.column === 1)?.box.x ?? 0;
    const x2 = l.nodes.find((n) => n.column === 2)?.box.x ?? 0;
    expect(x2 - x1 - 200).toBe(152);
    expect(l.lines.filter((x) => x.a.startsWith("a:")).every((x) => x.points.length === 2)).toBe(true);
  });

  it("a straight run keeps port 0 when a source below enters the same node", () => {
    const l = layoutGraph(
      seven([
        [3, "t"],
        [5, "t"],
      ]),
    );
    expect(pointsOf(l, "r:3|t")).toHaveLength(2);
    const t = l.nodes.find((n) => n.id === "t");
    expect((pointsOf(l, "r:5|t").at(-1)?.[1] ?? 0) - ((t?.box.y ?? 0) + 26)).toBe(8);
    expect(lineProblems(l.lines, l)).toEqual([]);
  });

  it("ports follow the sources' height: the upper source enters above, so the two lines do not cross", () => {
    // column 1: a (row 0), b (row 1), c (row 2); t in column 2 on row 1; a -> t and c -> t
    const i = withDegrees({
      ...base(),
      focus: FOCUS,
      nodes: [node(FOCUS, 0), node("a", 1), node("b", 1), node("c", 1), node("t", 2, { via: "a" })],
      edges: [edge("e:a", FOCUS, "a"), edge("e:b", FOCUS, "b"), edge("e:c", FOCUS, "c"), edge("e:at", "a", "t"), edge("e:ct", "c", "t")],
    });
    const l = layoutGraph(i);
    const t = l.nodes.find((n) => n.id === "t");
    const cy = (t?.box.y ?? 0) + 26;
    expect(["a|t", "c|t"].map((id) => (pointsOf(l, id).at(-1)?.[1] ?? 0) - cy)).toEqual([-8, 0]);
    // a's far run passes c's lane above c's vertical: no crossing
    const a = pointsOf(l, "a|t");
    const b = pointsOf(l, "c|t");
    const bLane = b[1]?.[0] ?? 0;
    const bTop = Math.min(b[1]?.[1] ?? 0, b[2]?.[1] ?? 0);
    expect((a.at(-1)?.[1] ?? 0) < bTop && (a.at(-2)?.[0] ?? 0) < bLane).toBe(true);
  });

  it("every polyline is orthogonal and integer", () => {
    for (const [, i] of fixtures()) {
      const l = layoutGraph(i);
      for (const x of [...l.lines, ...l.jumps]) {
        expect(x.points.length).toBeGreaterThanOrEqual(2);
        x.points.forEach((p, k) => {
          expect(Number.isInteger(p[0]) && Number.isInteger(p[1])).toBe(true);
          const q = x.points[k + 1];
          if (q) expect(p[0] === q[0] || p[1] === q[1]).toBe(true);
        });
      }
    }
  });

  it("edges into the owner share one head; into far nodes each keeps its head", () => {
    const i = withDegrees({
      ...base(),
      focus: FOCUS,
      nodes: [node(FOCUS, 0), node("a", 1), node("b", 1), node("c", 1), node("d", 1)],
      edges: [edge("e:a", "a", FOCUS), edge("e:b", "b", FOCUS), edge("e:c", FOCUS, "c"), edge("e:d", FOCUS, "d")],
    });
    const l = layoutGraph(i);
    const into = l.lines.filter((x) => x.headA);
    expect(into.map((x) => x.id).sort()).toEqual(["f:0|a", "f:0|b"]);
    expect(new Set(into.map((x) => String(x.points[0])))).toHaveLength(1);
    const out = l.lines.filter((x) => x.headB);
    expect(new Set(out.map((x) => String(x.points.at(-1))))).toHaveLength(2);
  });

  it("parallel edges between two placed nodes are one line; mixed kinds key 'mixed'", () => {
    const c = capped(200);
    const l = layoutGraph({ ...c, edges: [...c.edges, edge("e:mix", "k:0", FOCUS, { type: "cites" })] });
    expect(l.lines.map((x) => [x.id, x.ids.length, x.type, x.headA, x.headB])).toEqual([
      ["f:0|k:0", 4, "mixed", true, true],
      ["f:0|k:1", 4, "links", false, true],
      ["f:0|k:2", 5, "links", false, true],
    ]);
  });

  it("jump edges are routed into the reserved lanes and held back; the lane exists even with nothing selected", () => {
    const l = layoutGraph(jumpsAcross());
    expect(l.jumps.map((x) => x.id)).toEqual(["l:1|r:2", "l:2|r:3", "l:1|r:1"]); // links, cites, blocks
    expect(l.lines.some((x) => x.kind === "jump")).toBe(false);
    expect(l.counts.edges.held.jump).toBe(3);
    const laneXs = new Set(l.jumps.flatMap((j) => [j.points[1]?.[0], j.points.at(-2)?.[0]]));
    for (const x of l.lines) for (const p of x.points.slice(1, -1)) expect(laneXs.has(p[0])).toBe(false);
    const f = l.nodes.find((n) => n.id === FOCUS);
    // the gap right of the focus: the jump lane at 16, the focus's bus after it at 24
    expect(laneXs.has((f?.box.x ?? 0) + 200 + 16)).toBe(true);
    expect(l.lines.find((x) => x.id === "f:0|r:2")?.points[1]?.[0]).toBe((f?.box.x ?? 0) + 200 + 24);
  });

  it("jumps leave and enter at -20 (over the top) or +20 (under), inside the 52 px node", () => {
    const l = layoutGraph(jumpsAcross());
    const r1 = l.nodes.find((n) => n.id === "r:1");
    expect(r1?.ports).toContain(-20);
    for (const j of l.jumps) {
      const ends = [j.points[0], j.points.at(-1)];
      const boxes = [l.nodes.find((n) => n.id === j.a), l.nodes.find((n) => n.id === j.b)];
      ends.forEach((p, k) => expect(Math.abs((p?.[1] ?? 0) - ((boxes[k]?.box.y ?? 0) + 26))).toBe(20));
    }
  });

  it("path: rows straight, the first gap owned by 'from', the last by 'to'; edges on no path are offPath", () => {
    const l = layoutGraph(pathOf([2, 3, 3]));
    const from = l.nodes.find((n) => n.id === "p:from");
    const to = l.nodes.find((n) => n.id === "p:to");
    expect(l.lines.every((x) => x.kind === "row")).toBe(true);
    const middle = l.lines.filter((x) => x.a !== "p:from" && x.b !== "p:to");
    for (const x of middle) expect(x.points).toHaveLength(2);
    for (const x of l.lines.filter((y) => y.a === "p:from")) expect(x.points[0]).toEqual([(from?.box.x ?? 0) + 200, (from?.box.y ?? 0) + 26]);
    const runs = new Set(l.lines.filter((y) => y.b === "p:to" && y.points.length > 2).map((y) => y.points[1]?.[0]));
    expect([...runs]).toEqual([(to?.box.x ?? 0) - 16]);
    expect(l.counts.edges.held.offPath).toBe(1);
  });

  it("cap counts edges: cap 10 over lines of 3, 4, 5 edges keeps 3 + 4 and caps the 5 and every later line", () => {
    const l = layoutGraph(capped(10));
    expect(l.lines.map((x) => [x.ids.length, x.capped])).toEqual([
      [3, false],
      [4, false],
      [5, true],
    ]);
    expect(l.counts.edges).toMatchObject({ drawn: 7, lines: 2, held: { cap: 5 } });
    // a later line of one edge would still fit (7 + 1): it is capped too, the cut is a prefix of the ranking
    const c4 = capped(10);
    const four = layoutGraph(withDegrees({ ...c4, nodes: [...c4.nodes, node("k:3", 1)], edges: [...c4.edges, edge("e:3:0", FOCUS, "k:3")] }));
    expect(four.lines.map((x) => [x.id, x.capped])).toEqual([
      ["f:0|k:0", false],
      ["f:0|k:1", false],
      ["f:0|k:2", true],
      ["f:0|k:3", true],
    ]);
    expect(four.counts.edges).toMatchObject({ drawn: 7, held: { cap: 6 } });
    const c = capped(10);
    const later = layoutGraph({ ...c, edges: c.edges.map((e) => (e.to === "k:2" ? e : { ...e, type: "cites" })) });
    // k:2's line ranks first by edge type (links before cites): 5 kept, then 3 fits (8), then 4 would pass 10 - capped
    expect(later.lines.map((x) => [x.ids.length, x.capped])).toEqual([
      [5, false],
      [3, false],
      [4, true],
    ]);
  });

  it("lines with a pile end are never capped: piled-401 at cap 10 draws all 8 pile lines", () => {
    const l = layoutGraph({ ...piled401(), edgeCap: 10 });
    expect(l.lines).toHaveLength(8);
    expect(l.lines.every((x) => !x.capped)).toBe(true);
    expect(l.counts.edges).toMatchObject({ aggregated: 400, drawn: 0, lines: 8 });
  });

  it("every input edge in exactly one bucket: buckets from audit.edgeBuckets equal counts, and total === input.edges.length", () => {
    for (const i of [star(40), fan(3, 5), piled401({ open: 1 }), pathOf([2, 3, 3]), capped(10), jumpsAcross(), acrossPiles(), impact4()]) {
      const l = layoutGraph(i);
      const b = edgeBuckets(i, l);
      expect(l.counts.edges.total).toBe(i.edges.length);
      expect(l.counts.edges).toMatchObject({
        drawn: b.drawn.size,
        aggregated: b.aggregated.size,
        held: { jump: b.jump.size, inside: b.inside.size, cap: b.cap.size, offPath: b.offPath.size, quiet: b.quiet.size },
      });
      const sum = Object.values(b).reduce((s, x) => s + x.size, 0);
      expect(sum).toBe(i.edges.length);
    }
  });

  it("the graph layout sets no Atlas field: held.quiet 0, no line quiet or diff, no node diff, heat or flag, every group band 0 without parent, labelAggregated and selectLines unset", () => {
    for (const [, i] of fixtures()) {
      const l = layoutGraph(i);
      expect(l.counts.edges.held.quiet).toBe(0);
      for (const x of [...l.lines, ...l.jumps]) expect("quiet" in x || "diff" in x).toBe(false);
      for (const n of l.nodes) expect("diff" in n || "heat" in n || "flag" in n).toBe(false);
      for (const g of l.groups) expect([g.band, "parent" in g, "planned" in g]).toEqual([0, false, false]);
      expect("labelAggregated" in l || "selectLines" in l || "labelPack" in l).toBe(false);
    }
  });

  it("selectLines are in no bucket: edgeBuckets and counts are equal with and without hand-made selectLines that carry input edges", () => {
    const i = fan(3, 5);
    const l = layoutGraph(i);
    const extra = l.lines.slice(0, 3).map((x) => ({ ...x, id: `sel:${x.id}` }));
    const withSel: GraphLayout = { ...l, selectLines: extra };
    expect(edgeBuckets(i, withSel)).toEqual(edgeBuckets(i, l));
    expect(withSel.counts).toBe(l.counts);
  });

  it("an aggregated line that jumps the focus counts as jump", () => {
    const i = acrossPiles();
    const l = layoutGraph(i);
    const j = l.jumps.find((x) => x.ids.includes("e:across"));
    expect(j && [j.a, j.b]).toEqual(["pile:-1:fact", "pile:1:task"]);
    expect(edgeBuckets(i, l).jump.has("e:across")).toBe(true);
    expect(l.counts.edges.held.jump).toBe(1);
  });

  it("a bus whose owner is the outer end (band owner policy) starts on the outer face, runs to its lane beside the inner face and enters the inner end; without a policy the inner end owns it", () => {
    const pre: PreLine = { id: "a|b", ids: ["e:1"], a: "a", b: "b", cls: "bus", type: "links", types: ["links"], headA: false, headB: true, towardFocus: true, planned: false, origin: "file" };
    const y = new Map([
      ["a", 0],
      ["b", 128],
    ]);
    const x = new Map([
      [0, 0],
      [1, 400],
    ]);
    const run = (owner?: Id) => {
      const ctx = { mode: "impact" as const, columns: [0, 1], col: (id: Id) => (id === "a" ? 0 : 1), from: "a", to: undefined, ...(owner ? { owner: () => owner } : {}) };
      const gaps = assignLanes([pre], y, defaultMetrics, ctx);
      const input: GraphLayoutInput = { ...base("impact"), focus: "a", nodes: [], edges: [] };
      return routeLines([pre], gaps, y, x, 200, input, defaultMetrics, { ...ctx, height: 400, nodeH: 52, kindOf: () => "node", tops: { min: 0, max: 180 } }).lines[0] as Line;
    };
    expect(run()).toMatchObject({
      points: [
        [200, 26],
        [216, 26],
        [216, 154],
        [400, 154],
      ],
      zone: { from: [224, 154], to: [392, 154] },
    });
    // owner b: from b's face (the outer column's, x 400) along b's row to the lane 16 px beside a's column, then into a
    expect(run("b")).toMatchObject({
      points: [
        [400, 154],
        [216, 154],
        [216, 26],
        [200, 26],
      ],
      zone: null,
    });
  });

  it("goldens: brackets, fan-3x5-routed, piled-401-routed, path-3, impact-4", () => {
    for (const [name, i] of [
      ["brackets", brackets()],
      ["fan-3x5-routed", fan(3, 5)],
      ["piled-401-routed", piled401({ open: 1 })],
      ["path-3", pathOf([2, 3, 3])],
      ["impact-4", impact4()],
    ] as const) {
      const l = layoutGraph(i);
      expectGolden(name, l, toSvg(l));
    }
  });
});

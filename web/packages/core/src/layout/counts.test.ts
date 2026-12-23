import { describe, expect, it } from "vitest";
import { layoutGraph } from "./layout";
import { expectGolden } from "./testing/golden";
import { fan, piled401, star } from "./testing/graphs";
import { toSvg } from "./testing/svg";
import type { GraphLayout, GraphLayoutInput } from "./types";

/** Node counts recomputed from the placed kinds and members only. */
function fromPlaced(l: GraphLayout) {
  let drawn = 0;
  let piled = 0;
  let stacked = 0;
  for (const n of l.nodes) {
    if (n.kind === "node") drawn++;
    else if (n.kind === "pile" || n.id.startsWith("more:")) piled += n.members?.length ?? 0;
    else stacked += n.members?.length ?? 0;
  }
  return { drawn, piled, stacked };
}

describe("node counts", () => {
  it("node counts against the input", () => {
    const cases: GraphLayoutInput[] = [];
    for (const i of [star(200), fan(5, 40)]) for (const zoom of ["near", "middle", "far"] as const) cases.push({ ...i, zoom });
    cases.push(piled401({ open: 2 }));
    cases.push({ ...star(200), openPiles: { "pile:1:task": 24, "pile:-1:fact": 12 } });
    for (const i of cases) {
      const l = layoutGraph(i);
      const c = l.counts.nodes;
      expect(c.total).toBe(i.nodes.length);
      const byType: Record<string, number> = {};
      for (const n of i.nodes) byType[n.type] = (byType[n.type] ?? 0) + 1;
      expect(c.byType).toEqual(byType);
      expect({ drawn: c.drawn, piled: c.piled, stacked: c.stacked }).toEqual(fromPlaced(l));
      expect(c.drawn + c.piled + c.stacked).toBe(i.nodes.length);
    }
  });

  it("piles count open and closed piles", () => {
    expect(layoutGraph(piled401()).counts.nodes).toMatchObject({ total: 401, drawn: 1, piled: 400, piles: 8 });
    expect(layoutGraph(piled401({ open: 1 })).counts.nodes).toMatchObject({ total: 401, drawn: 13, piled: 388, piles: 8 });
    expect(layoutGraph({ ...fan(5, 40), zoom: "far" }).counts.nodes).toMatchObject({ drawn: 16, stacked: 185, piles: 0 });
  });

  it("golden piled-401", () => {
    const l = layoutGraph(piled401());
    expectGolden("piled-401", { nodes: l.nodes.map((n) => ({ id: n.id, kind: n.kind, box: n.box, count: n.count })), counts: l.counts.nodes }, toSvg(l));
  });
});

import { describe, expect, it } from "vitest";
import { layoutGraph } from "../layout/layout";
import { edgeBuckets } from "../layout/testing/audit";
import { capped, fan, jumpsAcross, pathOf, piled401, star } from "../layout/testing/graphs";
import type { Counts } from "../layout/types";
import { footerMismatch, graphFooter, walkEdgeCap, walkNodeCap, type ServerCaps } from "./footer";

const noCaps: ServerCaps = { nodesCapped: false, edgesCapped: false, edgesTotal: 0 };
const keys = (parts: { key: string }[]) => parts.map((p) => p.key);

describe("graphFooter", () => {
  it('piled: keys and args for "401 nodes in 8 piles · 400 edges · 9 drawn"', () => {
    const i = piled401();
    const l = layoutGraph(i);
    const parts = graphFooter(l, "near", "neighbourhood", noCaps, 0);
    // 9 drawn = the boxes on the canvas: the focus and the 8 piles
    expect(l.nodes).toHaveLength(9);
    expect(parts).toEqual([
      { key: "graph.footer.nodesInPiles", args: { count: i.nodes.length, piles: 8 } },
      { key: "graph.footer.edges", args: { count: i.edges.length } },
      { key: "graph.footer.drawn", args: { count: l.nodes.length } },
    ]);
  });

  it("near without piles: nodes and edges only", () => {
    const i = fan(3, 5);
    const parts = graphFooter(layoutGraph(i), "near", "neighbourhood", noCaps, 0);
    expect(parts).toEqual([
      { key: "graph.footer.nodes", args: { count: i.nodes.length } },
      { key: "graph.footer.edges", args: { count: i.edges.length } },
    ]);
  });

  it('cap: "showing 200 of 431 edges" args = drawn + aggregated and total', () => {
    const i = capped(7); // lines of 3, 4, 5 edges: 3 + 4 kept, 5 capped
    const l = layoutGraph(i);
    const b = edgeBuckets(i, l);
    const cap = graphFooter(l, "near", "neighbourhood", noCaps, 0).find((p) => p.key === "graph.footer.cap");
    expect(cap).toEqual({ key: "graph.footer.cap", args: { shown: b.drawn.size + b.aggregated.size, total: i.edges.length } });
    expect(cap?.args).toEqual({ shown: 7, total: 12 });
    expect(keys(graphFooter(layoutGraph(capped(200)), "near", "neighbourhood", noCaps, 0))).not.toContain("graph.footer.cap");
  });

  it("held back across the focus", () => {
    const i = jumpsAcross();
    const l = layoutGraph(i);
    const jumps = edgeBuckets(i, l).jump.size;
    expect(jumps).toBeGreaterThan(0);
    expect(graphFooter(l, "near", "neighbourhood", noCaps, 0)).toContainEqual({ key: "graph.footer.heldAcross", args: { count: jumps } });
  });

  it('server edge cap: "first 4,000 of 5,210 edges"', () => {
    const c = layoutGraph(fan(3, 5));
    const parts = graphFooter(c, "near", "neighbourhood", { nodesCapped: false, edgesCapped: true, edgesTotal: 5210 }, 0);
    expect(parts).toContainEqual({ key: "graph.footer.edgesCapped", args: { shown: walkEdgeCap, total: 5210 } });
    expect(walkEdgeCap).toBe(4000);
    expect(keys(graphFooter(c, "near", "neighbourhood", { nodesCapped: false, edgesCapped: false, edgesTotal: 5210 }, 0))).not.toContain("graph.footer.edgesCapped");
  });

  it("level word at middle/far", () => {
    const i = fan(5, 40);
    for (const level of ["middle", "far"] as const) {
      const l = layoutGraph({ ...i, zoom: level });
      const parts = graphFooter(l, level, "neighbourhood", noCaps, 0);
      const drawn = l.nodes.filter((n) => n.kind === "node").length;
      expect(parts).toEqual([
        { key: "graph.footer.nodes", args: { count: i.nodes.length } },
        { key: "graph.footer.edges", args: { count: i.edges.length } },
        { key: "graph.footer.drawn", args: { count: drawn } },
        { key: `graph.footer.level.${level}`, args: {} },
      ]);
    }
    expect(keys(graphFooter(layoutGraph(i), "near", "neighbourhood", noCaps, 0)).some((k) => k.startsWith("graph.footer.level."))).toBe(false);
  });

  it('walk capped: "first 1,000 nodes"; unreachable last', () => {
    const c = layoutGraph(fan(3, 5));
    const parts = graphFooter(c, "near", "neighbourhood", { nodesCapped: true, edgesCapped: true, edgesTotal: 5210 }, 3);
    expect(walkNodeCap).toBe(1000);
    expect(keys(parts).slice(-3)).toEqual(["graph.footer.walkCapped", "graph.footer.edgesCapped", "graph.footer.unreachable"]);
    expect(parts).toContainEqual({ key: "graph.footer.walkCapped", args: { count: walkNodeCap } });
    expect(parts).toContainEqual({ key: "graph.footer.unreachable", args: { count: 3 } });
  });

  it("path mode: edges off the path are held back", () => {
    const c: Counts = {
      nodes: { total: 5, drawn: 5, piled: 0, stacked: 0, piles: 0, byType: {} },
      edges: { total: 7, lines: 5, drawn: 5, aggregated: 0, held: { jump: 0, inside: 0, cap: 0, offPath: 2, quiet: 0 } },
    };
    expect(graphFooter({ counts: c, nodes: [] }, "near", "path", noCaps, 0)).toEqual([
      { key: "graph.footer.nodes", args: { count: 5 } },
      { key: "graph.footer.edges", args: { count: 7 } },
      { key: "graph.footer.offPath", args: { count: 2 } },
    ]);
  });

  it("every key it can return is listed", async () => {
    const { graphFooterKeys } = await import("./footer");
    const seen = new Set<string>();
    const l = layoutGraph(piled401());
    const all = { ...l, counts: { ...l.counts, edges: { ...l.counts.edges, held: { jump: 1, inside: 0, cap: 1, offPath: 1, quiet: 0 } } } };
    for (const level of ["near", "middle", "far"] as const)
      for (const mode of ["neighbourhood", "path"] as const) for (const p of graphFooter(all, level, mode, { nodesCapped: true, edgesCapped: true, edgesTotal: 5000 }, 1)) seen.add(p.key);
    for (const p of graphFooter(layoutGraph(fan(3, 5)), "near", "neighbourhood", noCaps, 0)) seen.add(p.key);
    expect([...seen].sort()).toEqual([...graphFooterKeys].sort());
  });

  it("an opened pile counts as the members it shows, at near and at far", () => {
    // one pile opened to 12: the focus, 12 members, 7 closed piles drawn; its "+N more" is no drawn node
    const l = layoutGraph(piled401({ open: 1 }));
    const boxes = l.nodes.filter((n) => n.kind === "node").length + l.nodes.filter((n) => n.kind === "pile").length;
    expect(boxes).toBe(1 + 12 + 7);
    expect(graphFooter(l, "near", "neighbourhood", noCaps, 0)).toContainEqual({ key: "graph.footer.drawn", args: { count: 20 } });
    // far: the stacks are not drawn nodes either
    const far = layoutGraph({ ...star(200), zoom: "far", openPiles: { "pile:1:task": 12 } });
    const shown = far.nodes.filter((n) => n.kind === "node").length;
    expect(far.nodes.some((n) => n.kind === "stack")).toBe(true);
    expect(graphFooter(far, "far", "neighbourhood", noCaps, 0)).toContainEqual({ key: "graph.footer.drawn", args: { count: shown } });
  });

  it("no level word in Path, which never culls", () => {
    const i = pathOf([2, 3]);
    for (const level of ["middle", "far"] as const) {
      const parts = graphFooter(layoutGraph({ ...i, zoom: level }), level, "path", noCaps, 0);
      expect(keys(parts).some((k) => k.startsWith("graph.footer.level."))).toBe(false);
    }
  });

  it("footerMismatch: null on the fixtures, named on a disagreement", () => {
    const fixtures = [piled401(), piled401({ open: 2 }), fan(3, 5), { ...fan(5, 40), zoom: "far" as const }, capped(7), jumpsAcross(), pathOf([2, 3, 4])];
    for (const i of fixtures) expect(footerMismatch(layoutGraph(i), { ...noCaps, edgesTotal: i.edges.length }, i.edges.length)).toBeNull();
    const l = layoutGraph(capped(7));
    expect(footerMismatch(l, { nodesCapped: false, edgesCapped: true, edgesTotal: 3000 })).toMatch(/server: edges capped/);
    expect(footerMismatch(l, { nodesCapped: false, edgesCapped: false, edgesTotal: 5 }, 12)).toMatch(/edgesTotal 5 < 12/);
    const bad = { ...l, counts: { ...l.counts, edges: { ...l.counts.edges, drawn: l.counts.edges.drawn + 1 } } };
    expect(footerMismatch(bad, noCaps)).toMatch(/buckets/);
    const badNodes = { ...l, counts: { ...l.counts, nodes: { ...l.counts.nodes, drawn: l.counts.nodes.drawn - 1, stacked: 1 } } };
    expect(footerMismatch(badNodes, noCaps)).toMatch(/placed nodes/);
  });
});

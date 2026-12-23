import { describe, expect, it } from "vitest";
import { layoutGraph } from "../layout";
import { selectLayout } from "../select";
import type { GraphLayoutInput } from "../types";
import { generate, plateStub } from "./graphs";
import { median, report } from "./timing";

/** A 150-node neighbourhood of depth 3 (7 columns) with about 400 edges, near. */
const mid = (): GraphLayoutInput => generate(7, { nodes: 150, density: 1.67, mode: "neighbourhood", depth: 3, zoom: "near" });
/** A 1,000-node walk with about 4,000 edges: piled. */
const big = (): GraphLayoutInput => generate(9, { nodes: 1000, density: 3, mode: "neighbourhood", depth: 3, zoom: "near" });

describe("layout timing budgets (medians, run alone)", () => {
  it("layoutGraph, 150 nodes / 400 edges, near, 7 columns: <= 15 ms", () => {
    const i = mid();
    const l = layoutGraph(i);
    expect([i.nodes.length, l.counts.nodes.piles, new Set(i.nodes.map((n) => n.column)).size]).toEqual([150, 0, 7]);
    expect(Math.abs(i.edges.length - 400)).toBeLessThanOrEqual(5);
    const ms = median(() => layoutGraph(i));
    report("layoutGraph 150/400", ms, 15);
    expect(ms).toBeLessThanOrEqual(15);
  });

  it("layoutGraph, 1,000 nodes / 4,000 edges (piled): <= 30 ms", () => {
    const i = big();
    expect(layoutGraph(i).counts.nodes.piles).toBeGreaterThan(0);
    expect(Math.abs(i.edges.length - 4000)).toBeLessThanOrEqual(5);
    const ms = median(() => layoutGraph(i));
    report("layoutGraph 1000/4000", ms, 30);
    expect(ms).toBeLessThanOrEqual(30);
  });

  it("selectLayout, 150 / 400: <= 3 ms", () => {
    const l = layoutGraph(mid());
    const sel = l.nodes.find((n) => Math.abs(n.column) === 2)?.id ?? null;
    const ms = median(() => selectLayout(l, { selected: sel }, plateStub));
    report("selectLayout 150/400", ms, 3);
    expect(ms).toBeLessThanOrEqual(3);
  });
});

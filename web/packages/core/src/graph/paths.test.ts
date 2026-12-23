import { describe, expect, it } from "vitest";
import { layoutGraph } from "../layout/layout";
import { edgeBuckets } from "../layout/testing/audit";
import { pathView, type PathsData } from "./paths";
import { we, wn } from "./testing/walks";
import { layoutInputOf } from "./view";

/** a -> m -> b (path 1), a -> p -> q -> b (path 2); others: m - p, q -> m. */
function twoPaths(): PathsData {
  const [a, m, b, p, q] = [wn("task:a"), wn("task:m"), wn("task:b"), wn("fact:p", { fact: { stale: true, retired: false, staleReason: "x" } }), wn("file:q")];
  return {
    from: a,
    to: b,
    paths: [
      { nodes: [a, m, b], edges: [we("1", "task:a", "task:m", "blocks"), we("2", "task:m", "task:b", "blocks")] },
      { nodes: [a, p, q, b], edges: [we("3", "fact:p", "task:a", "cites"), we("4", "fact:p", "file:q", "cites"), we("5", "file:q", "task:b", "links-to")] },
    ],
    others: [we("6", "task:m", "fact:p", "names"), we("7", "file:q", "task:m", "relates")],
    maxSteps: 6,
  };
}
const input = (p: PathsData) => layoutInputOf(pathView(p, 0), { viewport: { width: 2560, height: 1440 }, zoom: "near", openPiles: {} });

describe("pathView", () => {
  it("others become offPath edges", () => {
    const p = twoPaths();
    const i = input(p);
    const l = layoutGraph(i);
    expect(l.counts.edges.held.offPath).toBe(p.others.length);
    expect([...edgeBuckets(i, l).offPath].sort()).toEqual(["6", "7"]);
    expect(
      i.edges
        .filter((e) => e.onPath === undefined)
        .map((e) => e.id)
        .sort(),
    ).toEqual(["6", "7"]);
  });

  it("both ends and path 1 on row 0, path 2 on row 1; columns are the steps", () => {
    const v = pathView(twoPaths(), 0);
    const at = Object.fromEntries(v.nodes.map((n) => [n.id, [n.column, n.row ?? 0, n.via]]));
    expect(at).toEqual({
      "task:a": [0, 0, null],
      "task:b": [3, 0, null],
      "task:m": [1, 0, "task:a"],
      "fact:p": [1, 1, "task:a"],
      "file:q": [2, 1, "fact:p"],
    });
    expect(v.nodes.find((n) => n.id === "file:q")?.viaType).toBe("cites");
  });

  it("rows disabled in Path mode; badge = what layoutGraph counts", () => {
    const p = twoPaths();
    const v = pathView(p, 1);
    for (const r of [...v.nodeRows, ...v.edgeRows]) expect(r).toMatchObject({ checked: true, disabled: true });
    const i = input(p);
    expect(v.badge).toEqual({ nodes: 5, edges: 7 });
    expect(layoutGraph(i).counts.nodes.total).toBe(i.nodes.length);
    expect(layoutGraph(i).counts.edges.total).toBe(i.edges.length);
    expect(v.badge.nodes).toBe(i.nodes.length);
    expect(v.badge.edges).toBe(i.edges.length);
    expect(v.staleInView).toBe(1);
    expect(v.unreachable).toBe(0);
  });

  it("no path: the two ends only", () => {
    const p: PathsData = { ...twoPaths(), paths: [], others: [] };
    const i = input(p);
    expect(i.nodes.map((n) => [n.id, n.column])).toEqual([
      ["task:a", 0],
      ["task:b", 1],
    ]);
    expect(layoutGraph(i).counts.nodes.total).toBe(2);
  });
});

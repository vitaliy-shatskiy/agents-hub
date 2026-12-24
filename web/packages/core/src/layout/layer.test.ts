import { describe, expect, it } from "vitest";
import { classify } from "./layer";
import { layoutGraph } from "./layout";
import { edge, jumpsAcross, node, pathOf, piled401, star } from "./testing/graphs";

describe("validate and layer", () => {
  it("refuses a focus that is not a node", () => expect(() => layoutGraph({ ...star(3), focus: "task:X" })).toThrow(RangeError));

  it("refuses duplicate ids and an edge to a missing node", () => {
    const s = star(3);
    expect(() => layoutGraph({ ...s, nodes: [...s.nodes, s.nodes[1] as never] })).toThrow(/duplicate node id/);
    expect(() => layoutGraph({ ...s, edges: [...s.edges, s.edges[0] as never] })).toThrow(/duplicate edge id/);
    expect(() => layoutGraph({ ...s, edges: [...s.edges, edge("e:x", "f:0", "task:none")] })).toThrow(/not a node/);
  });

  it('refuses an opened pile\'s count that is not a positive multiple of 12 (pileStep), so "+N more" never moves rows', () => {
    const p = piled401({ open: 1 });
    for (const v of [5, 13, 0, -12, 12.5]) expect(() => layoutGraph({ ...p, openPiles: { "pile:1:task": v } }), String(v)).toThrow(/multiple of 12/);
    for (const v of [12, 24, 60]) expect(() => layoutGraph({ ...p, openPiles: { "pile:1:task": v } }), String(v)).not.toThrow();
    expect(() => layoutGraph({ ...p, openPiles: { "pile:1:task": 10 }, metrics: { pileStep: 10 } })).not.toThrow();
  });

  it("refuses node ids holding '|' or starting with an engine prefix", () => {
    const s = star(3);
    for (const id of ["task:a|b", "pile:1:task", "more:1:task", "stack:1"]) expect(() => layoutGraph({ ...s, nodes: [...s.nodes, node(id, 1)] }), id).toThrow(/engine prefix/);
    expect(() => layoutGraph({ ...s, nodes: [...s.nodes, node("task:piles", 1)] })).not.toThrow();
  });

  it("refuses column 4 in neighbourhood depth 3 and a negative column in impact", () => {
    const s = star(3);
    expect(() => layoutGraph({ ...s, nodes: [...s.nodes, node("x", 4)] })).toThrow(/outside neighbourhood/);
    expect(() => layoutGraph({ ...s, mode: "impact" })).toThrow(/outside impact/);
    expect(() => layoutGraph({ ...s, nodes: [...s.nodes, node("x", 0)] })).toThrow(/column 0/);
  });

  it("refuses a path row on a non-path input and an edge on a path outside Path mode", () => {
    const s = star(3);
    expect(() => layoutGraph({ ...s, nodes: [...s.nodes, node("x", 1, { row: 1 })] })).toThrow(/path row/);
    expect(() => layoutGraph({ ...s, edges: [...s.edges, edge("e:x", "f:0", "s:000", { onPath: 0 })] })).toThrow(/on a path/);
  });

  it("refuses a path edge that runs through another node", () => {
    const p = pathOf([2, 3]);
    expect(() => layoutGraph({ ...p, edges: [...p.edges, edge("e:x", "p:from", "p:to", { onPath: 0 })] })).toThrow(/runs through/);
    expect(() => layoutGraph({ ...p, edges: [...p.edges, edge("e:y", "p:1:1", "p:to", { onPath: 1 })] })).toThrow(/runs through/);
  });

  it("classifies same column as bracket, neighbouring columns on one side as bus, across the focus as jump", () => {
    const j = jumpsAcross();
    const { edgeClass } = classify({ ...j, edges: [...j.edges, edge("e:br", "r:1", "r:2")] });
    expect(edgeClass.get("e:br")).toBe("bracket");
    expect(edgeClass.get("e:r1")).toBe("bus");
    expect(edgeClass.get("e:l1")).toBe("bus");
    expect(edgeClass.get("e:r3")).toBe("bus");
    expect(edgeClass.get("e:j1")).toBe("jump");
    expect(edgeClass.get("e:j2")).toBe("jump");
    const impact = { ...j, mode: "impact" as const, nodes: [node("f:0", 0), node("a", 1), node("b", 2)], edges: [edge("e:ab", "a", "b"), edge("e:fb", "f:0", "b")] };
    expect(classify(impact).edgeClass.get("e:fb")).toBe("jump");
    expect(classify(impact).edgeClass.get("e:ab")).toBe("bus");
  });

  it("path mode: edges on a path are rows, edges on none have no class", () => {
    const { edgeClass } = classify(pathOf([2, 3]));
    expect(edgeClass.get("e:0:0")).toBe("row");
    expect(edgeClass.has("e:off")).toBe(false);
  });
});

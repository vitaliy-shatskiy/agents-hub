import { describe, expect, it } from "vitest";
import { classify } from "./layer";
import { orderColumns } from "./order";
import { base, FOCUS, node, shuffle, star } from "./testing/graphs";
import type { GraphLayoutInput } from "./types";

const orderOf = (i: GraphLayoutInput) => {
  const o = orderColumns(i, classify(i).columns);
  return [...o.keys()].sort((a, b) => a - b).map((c) => [c, o.get(c)]);
};

const input = (nodes: GraphLayoutInput["nodes"]): GraphLayoutInput => ({ ...base(), focus: FOCUS, nodes: [node(FOCUS, 0), ...nodes], edges: [] });

describe("order inside a column", () => {
  it("hop 1 orders by edge type, then node type, then name, then id", () => {
    const i = input([
      node("d", 1, { viaType: "cites", type: "task", name: "a" }),
      node("c", 1, { viaType: "links", type: "fact", name: "a" }),
      node("b", 1, { viaType: "links", type: "task", name: "b" }),
      node("a2", 1, { viaType: "links", type: "task", name: "a" }),
      node("a1", 1, { viaType: "links", type: "task", name: "a" }),
    ]);
    expect(orderColumns(i, classify(i).columns).get(1)).toEqual(["a1", "a2", "b", "c", "d"]);
  });

  it("hop 2 sits under its parent: children of the first hop-1 node come first", () => {
    const i = input([
      node("p1", 1, { name: "a" }),
      node("p2", 1, { name: "b" }),
      node("k1", 2, { via: "p2", name: "a" }),
      node("k2", 2, { via: "p1", name: "z" }),
      node("k3", 2, { via: "p1", name: "y" }),
      node("k4", 2, { via: "gone", name: "a" }),
    ]);
    expect(orderColumns(i, classify(i).columns).get(2)).toEqual(["k3", "k2", "k1", "k4"]);
  });

  it("names compare by UTF-16 code unit: 'Zeta' before 'alpha', 'é' after 'z'", () => {
    const i = input([node("x1", 1, { name: "é" }), node("x2", 1, { name: "alpha" }), node("x3", 1, { name: "z" }), node("x4", 1, { name: "Zeta" })]);
    expect(orderColumns(i, classify(i).columns).get(1)).toEqual(["x4", "x2", "x3", "x1"]);
  });

  it("input order does not change the order", () => {
    const a = star(30);
    expect(orderOf(shuffle(a, 7))).toEqual(orderOf(a));
  });
});

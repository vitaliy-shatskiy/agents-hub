import { describe, expect, it } from "vitest";
import { cull } from "./cull";
import { classify } from "./layer";
import { layoutGraph, metricsOf } from "./layout";
import { orderColumns } from "./order";
import { base, edge, fan, FOCUS, node, piled401, star, TYPES } from "./testing/graphs";
import type { GraphLayoutInput } from "./types";

const culled = (i: GraphLayoutInput) => cull(i, orderColumns(i, classify(i).columns), metricsOf(i));
const kinds = (i: GraphLayoutInput) => layoutGraph(i).nodes.map((n) => n.kind);

describe("cull", () => {
  it("151 nodes besides the focus pile by (column, type), 150 do not", () => {
    expect(kinds(star(150)).every((k) => k === "node")).toBe(true);
    const l = layoutGraph(star(151));
    expect(l.nodes.filter((n) => n.kind === "node").map((n) => n.id)).toEqual([FOCUS]);
    expect(l.nodes.filter((n) => n.kind === "pile").map((n) => n.id)).toEqual(["pile:-1:fact", "pile:-1:rule", "pile:1:task", "pile:1:card"]);
  });

  it("a pile's title count is its members; piles keep typeOrder inside a column", () => {
    const l = layoutGraph(piled401());
    const piles = l.nodes.filter((n) => n.kind === "pile");
    expect(piles.map((p) => p.type)).toEqual(TYPES.slice(0, 8));
    for (const p of piles) {
      expect(p.count).toBe(50);
      expect(p.members).toHaveLength(50);
    }
    expect(piles.map((p) => p.box.y)).toEqual(piles.map((_, k) => 72 + 64 * k));
  });

  it('an opened pile shows its first 12 members in column order and a "+N more" node; 24 after one more step', () => {
    const i = piled401({ open: 1 });
    const c = culled(i);
    const g = c.groups[0];
    expect(c.groups).toHaveLength(1);
    expect(g?.pile).toBe("pile:1:task");
    expect(g?.total).toBe(50);
    const order = orderColumns(i, classify(i).columns).get(1) ?? [];
    const tasks = order.filter((id) => i.nodes.find((n) => n.id === id)?.type === "task");
    expect(g?.members).toEqual([...tasks.slice(0, 12), "more:1:task"]);
    expect(c.placed.get("more:1:task")).toMatchObject({ kind: "stack", members: tasks.slice(12), group: "pile:1:task" });
    expect(c.owner.get(tasks[12] as string)).toBe("more:1:task");
    const l = layoutGraph(i);
    expect(l.groups).toHaveLength(1);
    expect(l.groups[0]).toMatchObject({ id: "pile:1:task", type: "task", count: 50, band: 0 });
    expect(l.nodes.filter((n) => n.group === "pile:1:task")).toHaveLength(13);
    const c24 = culled({ ...i, openPiles: { "pile:1:task": 24 } });
    expect(c24.groups[0]?.members).toHaveLength(25);
    expect(c24.placed.get("more:1:task")?.members).toHaveLength(26);
    const all = culled({ ...i, openPiles: { "pile:1:task": 60 } });
    expect(all.groups[0]?.members).toEqual(tasks);
  });

  it('middle keeps the 8 most connected per column (ties by order) and one "+N more" per column; far keeps 3', () => {
    const s = star(40);
    const order = orderColumns(s, classify(s).columns).get(1) ?? [];
    const hot = new Set([order[19], order[17], order[3]]);
    const i: GraphLayoutInput = { ...s, nodes: s.nodes.map((n) => (hot.has(n.id) ? { ...n, degree: 9 } : n)), zoom: "middle" };
    const c = culled(i);
    const kept = (c.columnsOf.get(1) ?? []).filter((id) => !id.startsWith("stack:"));
    expect(kept).toEqual(order.filter((id, k) => hot.has(id) || k < 6));
    expect(c.placed.get("stack:1")?.members).toHaveLength(12);
    expect(c.columnsOf.get(1)?.at(-1)).toBe("stack:1");
    const far = culled({ ...i, zoom: "far" });
    expect((far.columnsOf.get(1) ?? []).filter((id) => !id.startsWith("stack:"))).toEqual(order.filter((id) => hot.has(id)));
    expect(far.placed.get("stack:-1")?.members).toHaveLength(17);
  });

  it('one node never stands behind a pile, a "+1 more" or a level\'s stack of one: the node itself is drawn', () => {
    const s = star(151);
    const lone: GraphLayoutInput = { ...s, nodes: [...s.nodes, node("x:1", 1, { type: "skill" })], edges: [...s.edges, edge("e:x", FOCUS, "x:1")] };
    const c = culled(lone);
    expect(c.placed.get("pile:1:skill")).toBeUndefined();
    expect(c.placed.get("x:1")).toMatchObject({ kind: "node", column: 1 });
    expect(c.columnsOf.get(1)).toContain("x:1");
    expect(layoutGraph(lone).counts.nodes).toMatchObject({ total: 153, piles: 4 });
    // an opened pile with one member left draws it, no "+1 more"
    const agents = Array.from({ length: 13 }, (_, k) => `a:${String(k).padStart(2, "0")}`);
    const thirteen: GraphLayoutInput = { ...s, nodes: [...s.nodes, ...agents.map((id) => node(id, 1, { type: "agent" }))], edges: [...s.edges, ...agents.map((id) => edge(`e:${id}`, FOCUS, id))] };
    const open = culled({ ...thirteen, openPiles: { "pile:1:agent": 12 } });
    expect(open.placed.get("more:1:agent")).toBeUndefined();
    expect([...(open.groups.find((g) => g.id === "pile:1:agent")?.members ?? [])].sort()).toEqual(agents);
    // far keeps 3 a column: a fourth is drawn, never "+1 more"
    const four: GraphLayoutInput = { ...base(), focus: FOCUS, zoom: "far", nodes: [node(FOCUS, 0), ...[1, 2, 3, 4].map((k) => node(`n:${k}`, 1))], edges: [1, 2, 3, 4].map((k) => edge(`e:${k}`, FOCUS, `n:${k}`)) };
    const far = culled(four);
    expect(far.columnsOf.get(1)).toEqual(["n:1", "n:2", "n:3", "n:4"]);
  });

  it("the focus is never culled", () => {
    for (const zoom of ["near", "middle", "far"] as const) {
      const l = layoutGraph({ ...fan(5, 40), zoom });
      expect(l.nodes.find((n) => n.id === FOCUS)).toMatchObject({ kind: "node", current: true });
    }
  });
});

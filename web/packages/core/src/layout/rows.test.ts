import { describe, expect, it } from "vitest";
import { layoutGraph } from "./layout";
import { placeRows } from "./rows";
import { chain, edge, fan, FOCUS, node, pathOf, piled401, star, TYPES, withDegrees } from "./testing/graphs";
import { expectGolden } from "./testing/golden";
import { toSvg } from "./testing/svg";
import { defaultMetrics as m } from "./types";

const ys = (l: ReturnType<typeof layoutGraph>, column: number) => l.nodes.filter((n) => n.column === column).map((n) => n.box.y);

describe("rows", () => {
  it("rows are 64 apart and every column is centred on the tallest by whole rows", () => {
    const columns = new Map([
      [0, ["f"]],
      [1, ["a", "b", "c", "d", "e"]],
      [2, ["g", "h"]],
    ]);
    const { y, rows } = placeRows(columns, [], "neighbourhood", m, 48);
    expect(rows).toBe(5);
    expect(["a", "b", "c", "d", "e"].map((id) => y.get(id))).toEqual([48, 112, 176, 240, 304]);
    expect(y.get("f")).toBe(48 + 64 * 2);
    expect([y.get("g"), y.get("h")]).toEqual([48 + 64, 48 + 128]);
  });

  it("a group takes an empty row above and below; its frame is 24 px around its members", () => {
    const columns = new Map([[1, ["a", "m1", "m2", "z"]]]);
    const { y, groupRows, rows } = placeRows(columns, [{ id: "g", members: ["m1", "m2"] }], "neighbourhood", m, 0);
    expect(rows).toBe(6);
    expect(["a", "m1", "m2", "z"].map((id) => y.get(id))).toEqual([0, 128, 192, 320]);
    expect(groupRows.get("g")).toEqual({ y: 104, h: 64 + 52 + 48, titleY: 94 });
  });

  it("path mode: the ends and path 1 on one row (straight), paths 2 and 3 below, two grid rows apart", () => {
    const l = layoutGraph(pathOf([2, 3, 3]));
    const y = new Map(l.nodes.map((n) => [n.id, n.box.y]));
    expect(y.get("p:from")).toBe(72);
    expect(y.get("p:to")).toBe(72);
    expect(y.get("p:0:1")).toBe(72);
    expect(y.get("p:1:2")).toBe(72 + 2 * 64);
    expect(y.get("p:2:1")).toBe(72 + 4 * 64);
    expect(l.lines.filter((x) => x.onPath === 0).every((x) => x.points.length === 2)).toBe(true);
    expect(l.height).toBe(2 * 72 + 4 * 64 + 52);
  });

  it("columns of a star sit 352 apart, rows 64 apart, centred, standard margin 72", () => {
    const l = layoutGraph(star(7));
    expect([...new Set(l.nodes.map((n) => n.box.x))].sort((a, b) => a - b)).toEqual([72, 424, 776]);
    expect(ys(l, 1)).toEqual([72, 136, 200, 264]);
    expect(ys(l, -1)).toEqual([72, 136, 200]);
  });

  it('"+N more" adds the next 12 and nothing above moves (the column of the pile is the tallest)', () => {
    const at12 = layoutGraph(piled401({ open: 1 }));
    const at24 = layoutGraph({ ...piled401({ open: 1 }), openPiles: { "pile:1:task": 24 } });
    const more = at12.nodes.find((n) => n.id === "more:1:task")?.box.y ?? 0;
    const above = at12.nodes.filter((n) => n.box.y < more);
    expect(above.length).toBeGreaterThan(12);
    for (const n of above) expect(at24.nodes.find((x) => x.id === n.id)?.box, n.id).toEqual(n.box);
    expect(at24.nodes.filter((n) => n.group === "pile:1:task" && n.kind === "node")).toHaveLength(24);
  });

  it('"+N more" adds the next 12 and nothing above moves (a shorter column than its neighbour)', () => {
    // column -1: 16 piles of 13, one opened at 12 (30 rows); column 1: piled-401 with its task pile opened (22 rows, then 34)
    const p = piled401({ open: 1 });
    const left = TYPES.flatMap((t) => Array.from({ length: 13 }, (_, k) => node(`w:${t}:${String(k).padStart(2, "0")}`, -1, { type: t })));
    const i = withDegrees({ ...p, nodes: [...p.nodes, ...left], edges: [...p.edges, ...left.map((n) => edge(`e:${n.id}`, n.id, FOCUS))], openPiles: { "pile:1:task": 12, "pile:-1:task": 12 } });
    const at12 = layoutGraph(i);
    const at24 = layoutGraph({ ...i, openPiles: { "pile:1:task": 24, "pile:-1:task": 12 } });
    expect(at12.nodes.find((n) => n.id === FOCUS)?.box.y).toBe(at24.nodes.find((n) => n.id === FOCUS)?.box.y);
    const more = at12.nodes.find((n) => n.id === "more:1:task")?.box.y ?? 0;
    for (const n of at12.nodes.filter((x) => x.box.y < more)) expect(at24.nodes.find((x) => x.id === n.id)?.box, n.id).toEqual(n.box);
  });

  it("goldens: star-7, fan-3x5, chain-3 (node boxes)", () => {
    for (const [name, i] of [
      ["star-7", star(7)],
      ["fan-3x5", fan(3, 5)],
      ["chain-3", chain(3)],
    ] as const) {
      const l = layoutGraph(i);
      expectGolden(
        name,
        l.nodes.map((n) => ({ id: n.id, kind: n.kind, column: n.column, box: n.box })),
        toSvg(l),
      );
    }
  });
});

import { describe, expect, it } from "vitest";
import { selectLayout } from "./select";
import { layoutTables, tableRows, tableWidth, visibleColumns, type TableIn, type TableLayoutInput } from "./tables";
import { boxOverlaps, edgeBuckets, labelProblems, lineProblems, outOfCanvas } from "./testing/audit";
import { bandLineProblems } from "./testing/bands";
import { expectGolden } from "./testing/golden";
import { toSvg } from "./testing/svg";
import { generateTables, memoryModule, tableBase } from "./testing/tables";
import type { Box, GraphLayout, Id, Line, PlateOf } from "./types";

const nodeOf = (l: GraphLayout, id: Id) => l.nodes.find((n) => n.id === id) as GraphLayout["nodes"][number];
const boxOf = (l: GraphLayout, id: Id): Box => nodeOf(l, id).box;
/** The centre of row k as EntityTable draws it: the 1 px border, the 28 px header, 24 px rows. */
const rowCentre = (b: Box, k: number) => b.y + 1 + 28 + 24 * k + 12;
const lineOf = (l: GraphLayout, id: Id) => l.lines.find((x) => x.id === id) as Line;
const plate: PlateOf = (x) => {
  const text = x.headA || x.headB ? "references" : "soft reference";
  return { text, width: text.length * 7 + 12 };
};
const cols = (n: number) => Array.from({ length: n }, (_, k) => ({ name: `c${k}`, type: "bigint", ...(k === 0 ? { key: "pk" as const } : {}) }));
const plainTables = (rows: readonly number[]): TableIn[] => rows.map((n, k) => ({ id: `t${k}`, name: `t${k}`, columns: cols(n) }));
const input = (tables: TableIn[], o: Partial<TableLayoutInput> = {}): TableLayoutInput => ({ ...tableBase(), tables, refs: [], ...o });
/** Module tables by column, left to right, each column top to bottom. */
const columnsOf = (l: GraphLayout): Id[][] => {
  const xs = [...new Set(l.nodes.filter((n) => n.table !== undefined).map((n) => n.box.x))].sort((a, b) => a - b);
  return xs.map((x) =>
    l.nodes
      .filter((n) => n.table !== undefined && n.box.x === x)
      .sort((a, b) => a.box.y - b.box.y)
      .map((n) => n.id),
  );
};
const span = (l: GraphLayout, ids: readonly Id[]) => {
  const bs = ids.map((id) => boxOf(l, id));
  return Math.max(...bs.map((b) => b.y + b.h)) - Math.min(...bs.map((b) => b.y));
};

describe("layoutTables", () => {
  it("tables in schema order in columns of equal height, as many columns as the width holds", () => {
    // six tables of 208 x 102: 72 + n x 208 + (n - 1) x 40 + 72 -> 3 columns fit 1000 (848), 4 fit 1100 (1096), 1 fits 400
    const six = plainTables([3, 3, 3, 3, 3, 3]);
    const l3 = layoutTables(input(six, { viewport: { width: 1000, height: 1080 } }));
    expect(columnsOf(l3)).toEqual([
      ["t0", "t1"],
      ["t2", "t3"],
      ["t4", "t5"],
    ]);
    expect(l3.width).toBeLessThanOrEqual(1000);
    expect(new Set(columnsOf(l3).map((c) => span(l3, c))).size).toBe(1);
    const l4 = layoutTables(input(six, { viewport: { width: 1100, height: 1080 } }));
    expect(columnsOf(l4).length).toBe(4);
    expect(columnsOf(l4).flat()).toEqual(["t0", "t1", "t2", "t3", "t4", "t5"]);
    expect(columnsOf(layoutTables(input(six, { viewport: { width: 400, height: 1080 } })))).toEqual([["t0", "t1", "t2", "t3", "t4", "t5"]]);
    // equal height is the lowest tallest column, not an equal count: 318 alone beside three of 54
    const tall = layoutTables(input(plainTables([12, 1, 1, 1]), { viewport: { width: 700, height: 1080 } }));
    expect(columnsOf(tall)).toEqual([["t0"], ["t1", "t2", "t3"]]);
    // the gutters' lanes count: seven columns of 208 would fit 1920 bare, the memory module's lanes leave room for six
    const mem = layoutTables(memoryModule());
    expect(columnsOf(mem).length).toBe(6);
    expect(mem.width).toBeLessThanOrEqual(1920);
  });

  it("a table's height = 28 + 24 x rows + 2 (the 1 px borders); over 12 columns -> keys and referenced columns, then '+ N more'", () => {
    const i = memoryModule();
    const l = layoutTables(i);
    const fact = nodeOf(l, "mem_Fact");
    expect(fact.table).toEqual({ columns: ["Id", "OrgId", "ProjectId", "MergedIntoId", "SupersedesId"], more: 21 });
    expect(fact.box.h).toBe(28 + 24 * 6 + 2);
    expect(nodeOf(l, "mem_Card").table).toEqual({ columns: ["Id", "OrgId", "HeldFromOrgId"], more: 10 });
    expect(nodeOf(l, "mem_CardFact").table).toEqual({ columns: i.tables[1]?.columns.map((c) => c.name), more: 0 });
    for (const n of l.nodes) if (n.table) expect(n.box.h, n.id).toBe(28 + 24 * (n.table.columns.length + (n.table.more > 0 ? 1 : 0)) + 2);
    // exactly twelve columns: all shown, no "+ N more" row
    expect(tableRows({ id: "x", name: "x", columns: cols(12) }, [], 12)).toEqual({ shown: cols(12), more: 0 });
    expect(tableRows({ id: "x", name: "x", columns: cols(13) }, [{ id: "r", from: "x", fromColumn: "c7", to: "y", soft: true }], 12)).toEqual({ shown: [cols(13)[0], cols(13)[7]], more: 11 });
  });

  it("a reference enters the row of its foreign key and ends on the target's primary-key row", () => {
    const i = memoryModule();
    const l = layoutTables(i);
    const ref = lineOf(l, "r:cardfact-fact");
    const from = boxOf(l, "mem_CardFact");
    const to = boxOf(l, "mem_Fact");
    expect(ref.points[0]).toEqual([expect.any(Number), rowCentre(from, 2)]);
    expect(ref.points.at(-1)?.[1]).toBe(rowCentre(to, 0));
    for (const r of i.refs) {
      const x = lineOf(l, r.id);
      const s = nodeOf(l, r.from);
      const t = nodeOf(l, r.to);
      const [p0, pn] = [x.points[0] as readonly [number, number], x.points.at(-1) as readonly [number, number]];
      expect([s.box.x, s.box.x + s.box.w], r.id).toContain(p0[0]);
      expect(p0[1], r.id).toBe(rowCentre(s.box, s.table?.columns.indexOf(r.fromColumn) as number));
      expect([t.box.x, t.box.x + t.box.w], r.id).toContain(pn[0]);
      expect(pn[1], r.id).toBe(t.table ? rowCentre(t.box, 0) : t.box.y + 18);
      expect([x.a, x.b, x.ids], r.id).toEqual([r.from, r.to, [r.id]]);
    }
  });

  it("one gutter lane per target table in each gutter it is entered from; a line between neighbouring columns never goes over the top", () => {
    const i = memoryModule();
    const l = layoutTables(i);
    const laneOf = new Map<string, Set<number>>();
    const targetAt = new Map<number, Set<Id>>();
    for (const x of l.lines) {
      const lane = (x.points.at(-2) as readonly [number, number])[0]; // the lane the line enters its target from
      const face = (x.points.at(-1) as readonly [number, number])[0]; // the face it enters: one per gutter
      laneOf.set(`${x.b}@${face}`, (laneOf.get(`${x.b}@${face}`) ?? new Set()).add(lane));
      for (const [k, p] of x.points.entries()) {
        const q = x.points[k + 1];
        if (q && p[0] === q[0]) targetAt.set(p[0], (targetAt.get(p[0]) ?? new Set()).add(x.b));
      }
    }
    for (const [t, lanes] of laneOf) expect([t, lanes.size]).toEqual([t, 1]);
    for (const [x, targets] of targetAt) expect([x, targets.size]).toEqual([x, 1]);
    expect(new Set([...laneOf.keys()].map((k) => k.split("@")[0])).size).toBe(5);
    // neighbours (and one column) run straight through their shared gutter: face, lane, face - at most four points.
    // The one exception: a line leaving a primary-key row whose face toward the target is where that row is entered.
    for (const inp of [i, ...Array.from({ length: 40 }, (_, k) => generateTables(k + 1))]) {
      const g = layoutTables(inp);
      for (const r of inp.refs) {
        const s = nodeOf(g, r.from);
        const pkRow = inp.tables.find((t) => t.id === r.from)?.columns.find((c) => c.key === "pk")?.name === r.fromColumn;
        if (Math.abs(s.column - nodeOf(g, r.to).column) <= 1 && !pkRow) expect(lineOf(g, r.id).points.length, r.id).toBeLessThanOrEqual(4);
      }
    }
  });

  it("a reference from a primary-key row leaves on a face where that row is not entered", () => {
    // B.Id -> C and C.BId -> B: C (right of B) enters B's key row on B's right face, so B's own line leaves on the left
    const b: TableIn = {
      id: "B",
      name: "B",
      columns: [
        { name: "Id", type: "uuid", key: "pk" },
        { name: "Name", type: "text" },
      ],
    };
    const c: TableIn = {
      id: "C",
      name: "C",
      columns: [
        { name: "Id", type: "uuid", key: "pk" },
        { name: "BId", type: "uuid", key: "fk" },
      ],
    };
    const l = layoutTables(
      input([b, c], {
        refs: [
          { id: "r1", from: "B", fromColumn: "Id", to: "C", soft: false },
          { id: "r2", from: "C", fromColumn: "BId", to: "B", soft: false },
        ],
      }),
    );
    const bb = boxOf(l, "B");
    expect(bb.x).toBeLessThan(boxOf(l, "C").x);
    expect(lineOf(l, "r2").points.at(-1)).toEqual([bb.x + bb.w, rowCentre(bb, 0)]);
    expect(lineOf(l, "r1").points[0]).toEqual([bb.x, rowCentre(bb, 0)]);
    expect(lineProblems(l.lines, l)).toEqual([]);
  });

  it("a soft reference has no head", () => {
    const l = layoutTables(memoryModule());
    expect([lineOf(l, "r:fact-merged").headA, lineOf(l, "r:fact-merged").headB]).toEqual([false, false]);
    expect([lineOf(l, "r:cardfact-card").headA, lineOf(l, "r:cardfact-card").headB]).toEqual([false, true]);
  });

  it("a table's width = max(208, header, widest row), each as EntityTable draws it (bundle.css:600-609)", () => {
    const name = "a_very_long_table_name_of_forty_chars_xx";
    const t: TableIn = {
      id: "t",
      name,
      columns: [
        { name: "Id", type: "uuid", key: "pk" },
        { name: "VeryLongColumnNameNumberOne", type: "timestamptz" },
      ],
    };
    const rows = { shown: [...t.columns], more: 0 };
    // header 42 + 40 x 7 = 322; row 58 + 27 x 7.2 + 11 x 6.6 = 325
    expect(tableWidth(t, rows)).toBe(325);
    expect(tableWidth({ ...t, columns: [] }, { shown: [], more: 0 })).toBe(322);
    expect(tableWidth({ ...t, columns: [], tag: "planned" }, { shown: [], more: 0 })).toBe(390); // + 8 + 10 + 7 x 7.04
    expect(tableWidth({ ...t, columns: [], count: 1234 }, { shown: [], more: 0 })).toBe(365); // + 8 + 8 + 4 x 6.6
    expect(tableWidth({ ...t, columns: [], count: 7 }, { shown: [], more: 0 })).toBe(346); // + 8 + the badge's 16 min
    expect(tableWidth({ ...t, columns: [], end: true }, { shown: [], more: 0 })).toBe(346); // + 8 + a 16 px icon
    expect(tableWidth({ id: "s", name: "s", columns: [] }, { shown: [], more: 0 })).toBe(208);
    expect(tableWidth({ id: "s", name: "s", columns: [] }, { shown: [], more: 123456789012345 })).toBe(217); // "+ 123456789012345 more": 58 + 22 x 7.2
    const i = memoryModule();
    const l = layoutTables(i);
    for (const tab of i.tables) if (!tab.outside) expect(boxOf(l, tab.id).w, tab.id).toBe(tableWidth(tab, tableRows(tab, i.refs, i.maxRows)));
  });

  it("tables of other modules stand outside as 36 px nodes in a last column", () => {
    const l = layoutTables(memoryModule());
    const inner = l.nodes.filter((n) => n.table !== undefined);
    const outer = ["org_Org", "ubt_Project"].map((id) => nodeOf(l, id));
    const right = Math.max(...inner.map((n) => n.box.x + n.box.w));
    for (const n of outer) {
      expect(n.table).toBeUndefined();
      expect(n.box.h).toBe(36);
      expect(n.box.w).toBe(144);
      expect(n.box.x).toBeGreaterThan(right);
      expect(n.box.x).toBe(outer[0]?.box.x);
    }
    expect((outer[0] as { box: Box }).box.y).toBeLessThan((outer[1] as { box: Box }).box.y);
  });

  it("no two boxes intersect; no segment enters a table it does not end on, runs along an edge or overlaps an unrelated line", () => {
    for (const i of [memoryModule(), ...Array.from({ length: 40 }, (_, k) => generateTables(k + 1))]) {
      const l = layoutTables(i);
      expect(boxOverlaps(l)).toEqual([]);
      expect(outOfCanvas(l)).toEqual([]);
      const base = l.lines.filter((x) => !x.capped);
      expect(lineProblems(base, l)).toEqual([]);
      expect(bandLineProblems(l, l.lines)).toEqual([]);
      // a selected table shows its capped lines too: they overlap only lines that share an end
      for (const n of l.nodes) {
        const s = selectLayout(l, { selected: n.id }, plate);
        expect(lineProblems(s.lines, l), n.id).toEqual([]);
        expect(labelProblems(l, s, plate), n.id).toEqual([]);
      }
    }
  });

  it("counts: nodes total = tables; edges total = drawn + capped", () => {
    const i = { ...memoryModule(), edgeCap: 10 };
    const l = layoutTables(i);
    expect(l.counts.nodes).toEqual({ total: 15, drawn: 15, piled: 0, stacked: 0, piles: 0, byType: { table: 15 } });
    expect(l.counts.edges).toEqual({ total: 23, lines: 10, drawn: 10, aggregated: 0, held: { jump: 0, inside: 0, cap: 13, offPath: 0, quiet: 0 } });
    // the cap keeps the first ten by id (each line carries one edge)
    expect(l.lines.filter((x) => !x.capped).map((x) => x.id)).toEqual([...i.refs.map((r) => r.id)].sort().slice(0, 10));
    const b = edgeBuckets({ edges: i.refs.map((r) => ({ id: r.id, from: r.from, to: r.to })) }, l, () => false);
    expect([b.drawn.size, b.cap.size]).toEqual([10, 13]);
    for (const k of [1, 2, 3, 4, 5]) {
      const g = layoutTables(generateTables(k));
      expect(g.counts.edges.drawn + g.counts.edges.held.cap).toBe(g.counts.edges.total);
      expect(g.counts.nodes.total).toBe(g.nodes.length);
    }
  });

  it("the layout carries edgeTypeOrder ['references'] and the metrics' labelH", () => {
    const l = layoutTables({ ...memoryModule(), metrics: { labelH: 22 } });
    expect([l.edgeTypeOrder, l.labelH]).toEqual([["references"], 22]);
    expect(layoutTables(memoryModule()).labelH).toBe(20);
    expect(new Set(l.lines.map((x) => x.type))).toEqual(new Set(["references"]));
  });

  it("refuses a duplicate id, a reference to a missing table and a foreign key that is no column", () => {
    const i = memoryModule();
    expect(() => layoutTables({ ...i, tables: [...i.tables, i.tables[0] as TableIn] })).toThrow(RangeError);
    expect(() => layoutTables({ ...i, refs: [...i.refs, { id: "r:x", from: "mem_Card", fromColumn: "OrgId", to: "nope", soft: false }] })).toThrow(/missing/);
    expect(() => layoutTables({ ...i, refs: [...i.refs, { id: "r:x", from: "mem_Card", fromColumn: "Nope", to: "org_Org", soft: false }] })).toThrow(/column/);
  });

  it("the same input in another order of references gives the same layout; whole pixels", () => {
    const i = memoryModule();
    const a = layoutTables(i);
    expect(JSON.stringify(layoutTables({ ...i, refs: [...i.refs].reverse() }))).toBe(JSON.stringify(a));
    for (const n of a.nodes) for (const v of Object.values(n.box)) expect(Number.isInteger(v)).toBe(true);
  });

  it("golden: the memory module at 1920", () => {
    const l = layoutTables(memoryModule());
    expectGolden("atlas-tables-memory", l, toSvg(l));
  });
});

describe("visibleColumns: the kit's cut of a long table", () => {
  const cols = (n: number, keys: Record<number, "pk" | "fk"> = {}) => Array.from({ length: n }, (_, i) => ({ name: `c${i}`, type: "text", ...(keys[i] ? { key: keys[i] } : {}) }));
  it("a table of maxRows columns or fewer shows every one", () => {
    expect(visibleColumns(cols(10), 10)).toEqual({ shown: cols(10), hidden: [] });
  });
  it("a longer one shows maxRows - 1 and hides the last plain columns; keys and `keep` are never hidden; schema order is kept", () => {
    const v = visibleColumns(cols(13, { 0: "pk", 11: "fk" }), 10);
    expect(v.shown.map((c) => c.name)).toEqual(["c0", "c1", "c2", "c3", "c4", "c5", "c6", "c7", "c11"]);
    expect(v.hidden.map((c) => c.name)).toEqual(["c8", "c9", "c10", "c12"]);
    const kept = visibleColumns(
      cols(13).map((c, i) => (i === 12 ? { ...c, keep: true } : c)),
      10,
    );
    expect(kept.shown.at(-1)?.name).toBe("c12");
    expect(kept.shown).toHaveLength(9);
  });
  it("more keys than rows: every key is shown, every plain column hidden", () => {
    const keys = Object.fromEntries(Array.from({ length: 11 }, (_, i) => [i, "fk" as const]));
    const v = visibleColumns(cols(13, keys), 10);
    expect([v.shown.length, v.hidden.map((c) => c.name)]).toEqual([11, ["c11", "c12"]]);
  });
  it("tableRows with the kit's rule: the column a reference leaves from keeps its row, so the router finds it; the height is 30 + 24 x rows", () => {
    const t = { id: "t", name: "t", columns: cols(13, { 0: "pk" }) };
    const other = { id: "o", name: "o", columns: cols(1, { 0: "pk" }) };
    const refs = [{ id: "r", from: "t", fromColumn: "c12", to: "o", soft: false }];
    const rows = tableRows(t, refs, 10, "kit");
    expect(rows.shown.map((c) => c.name)).toEqual(["c0", "c1", "c2", "c3", "c4", "c5", "c6", "c7", "c12"]);
    expect([rows.more, rows.hidden?.map((c) => c.name)]).toEqual([4, ["c8", "c9", "c10", "c11"]]);
    const l = layoutTables({ tables: [t, other], refs, viewport: { width: 1920, height: 1080 }, edgeCap: 40, maxRows: 10, rows: "kit" });
    expect(l.nodes.find((n) => n.id === "t")?.box.h).toBe(30 + 24 * 10);
    expect(l.lines).toHaveLength(1);
  });
});

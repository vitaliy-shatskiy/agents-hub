import { describe, expect, it } from "vitest";
import { layoutBands, type BandLayoutInput } from "../layout/bands";
import { layoutTables, type TableLayoutInput } from "../layout/tables";
import { bandId } from "./canvas";
import { deriveDataModel } from "./dataModel";
import { diffSets } from "./diff";
import { dataModelSet } from "./testing/sets";
import { cardCounts } from "./units";
import { defaultAtlasUrl } from "./url";

const ctx = { viewport: { width: 1920, height: 1080 }, diff: null };
const url = (...path: string[]) => ({ ...defaultAtlasUrl("data-model"), path });
const T = (n: string) => `table:repo@${n}`;

describe("deriveDataModel", () => {
  it("Modules: every table in its module's frame, references added up between modules", () => {
    const r = deriveDataModel(dataModelSet(), url(), ctx);
    expect(r.level).toBe("modules");
    const i = r.canvas.input as BandLayoutInput;
    expect(i.nodes.map((n) => [n.id, n.group]).sort()).toEqual([
      [bandId(T("mem_Fact")), "module:Memory"],
      [bandId(T("mem_Source")), "module:Memory"],
      [bandId(T("srch_Index")), "module:Search"],
      [bandId(T("ubt_Comment")), "module:Tasks"],
      [bandId(T("ubt_Task")), "module:Tasks"],
    ]);
    expect(i.edges.map((e) => e.id).sort()).toEqual(["1", "2", "3"]);
    const l = layoutBands(i);
    expect(l.counts.edges.total).toBe(3);
    expect(r.canvas.totals).toEqual(cardCounts("data-model", dataModelSet()));
  });

  it("Columns: one module's tables with every column, outside tables as plain nodes", () => {
    const r = deriveDataModel(dataModelSet(), url("Tasks"), ctx);
    expect(r.level).toBe("columns");
    const i = r.canvas.input as TableLayoutInput;
    expect(i.maxRows).toBe(10);
    expect(i.tables.map((t) => [t.id, t.columns.length, t.outside === true])).toEqual([
      [bandId(T("ubt_Comment")), 4, false],
      [bandId(T("ubt_Task")), 2, false],
      [bandId(T("mem_Fact")), 0, true],
    ]);
    expect(i.tables[0]?.columns.map((c) => [c.name, c.key])).toEqual([
      ["Id", "pk"],
      ["TaskId", "fk"],
      ["ParentId", "fk"],
      ["FactId", undefined],
    ]);
    // two foreign keys to one table: one edge, two references, each from its own row
    expect(i.refs.map((x) => [x.from, x.fromColumn, x.to, x.soft])).toEqual([
      [bandId(T("ubt_Comment")), "TaskId", bandId(T("ubt_Task")), false],
      [bandId(T("ubt_Comment")), "ParentId", bandId(T("ubt_Task")), false],
      [bandId(T("ubt_Comment")), "FactId", bandId(T("mem_Fact")), true],
    ]);
    expect(() => layoutTables(i)).not.toThrow();
  });

  it("a feature-off module is planned and names its switch", () => {
    const modules = deriveDataModel(dataModelSet(), url(), ctx);
    expect((modules.canvas.input as BandLayoutInput).groups.find((g) => g.id === "module:Search")?.planned).toBe(true);
    expect((modules.canvas.input as BandLayoutInput).groups.find((g) => g.id === "module:Tasks")?.planned).toBeUndefined();
    expect(modules.canvas.notes.get(bandId(T("srch_Index")))?.offSwitch).toBe("Search:Enabled");
    const columns = deriveDataModel(dataModelSet(), url("Search"), ctx);
    expect((columns.canvas.input as TableLayoutInput).tables.map((t) => t.planned)).toEqual([true]);
  });

  it("filters, cap line, footer and as-of count the open module only", () => {
    const now = dataModelSet();
    const r = deriveDataModel(now, url("Tasks"), ctx);
    const l = layoutTables(r.canvas.input as TableLayoutInput);
    // the module's two tables and the one it references; its references, none of Memory's own
    expect(l.counts.nodes.total).toBe(3);
    expect(l.counts.edges.total).toBe(3);
    expect(r.canvas.badge).toEqual({ nodes: 3, edges: 3 });
    expect(r.canvas.nodeRows).toEqual([{ type: "table", count: 3, checked: true }]);
    // as-of: marks of the open module only
    const then = { ...now, edges: now.edges.filter((e) => e.id !== "2"), nodes: now.nodes };
    const thenChanged = { ...then, edges: then.edges.map((e) => (e.id === "3" ? { ...e, attrs: { refs: [{ column: "FactId", soft: true }] } } : e)) };
    const diff = diffSets(thenChanged, now);
    expect(diff.edges).toEqual({ added: 1, removed: 0, changed: 1 });
    const d = deriveDataModel(now, url("Tasks"), { ...ctx, diff });
    const refs = (d.canvas.input as TableLayoutInput).refs;
    expect(refs.filter((x) => x.diff !== undefined).map((x) => [x.fromColumn, x.diff])).toEqual([["FactId", "added"]]);
    expect(d.canvas.extra.marked).toBe(1);
  });
});
describe("the data model's table nodes", () => {
  it("a reference to the table itself is the word on its column, never a line; a table shows ten rows at most", () => {
    const base = dataModelSet();
    const comment = base.nodes.find((n) => n.ref === T("ubt_Comment"))!;
    const self = { ...base.edges[0]!, id: "self", from: comment.ref, to: comment.ref, attrs: { refs: [{ column: "ParentId", soft: false }] } };
    const set = { ...base, edges: [...base.edges, self] };
    const plain = deriveDataModel(base, url("Tasks"), ctx).canvas.input as TableLayoutInput;
    const input = deriveDataModel(set, url("Tasks"), ctx).canvas.input as TableLayoutInput;
    expect(input.refs).toEqual(plain.refs);
    expect(
      input.tables
        .find((x) => x.id === bandId(comment.ref))
        ?.columns.filter((c) => c.self)
        .map((c) => c.name),
    ).toEqual(["ParentId"]);
    expect(plain.tables.flatMap((x) => x.columns).some((c) => c.self)).toBe(false);
    expect([input.maxRows, input.rows]).toEqual([10, "kit"]);
    expect(() => layoutTables(input)).not.toThrow();
  });
});

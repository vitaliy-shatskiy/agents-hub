import { describe, expect, it } from "vitest";
import { t } from "../i18n/t";
import { edgeCounts } from "../layout/counts";
import { selectLayout } from "../layout/select";
import type { Counts, GraphLayout, Id, Line, PlacedNode } from "../layout/types";
import { atlasFooter, capLine } from "./footer";
import { partsText, type AtlasPart } from "./plural";
import { cafeSets } from "./testing/cafe";
import { cardCounts } from "./units";
import { atlasViewIds } from "./views";

const noCaps = { nodesCapped: false, edgesCapped: false, edgesTotal: 0 };
const counts = (nodes: number, drawn: number, edges: number): Counts => ({
  nodes: { total: nodes, drawn, piled: 0, stacked: nodes - drawn, piles: 0, byType: {} },
  edges: { total: edges, lines: 0, drawn: edges, aggregated: 0, held: { jump: 0, inside: 0, cap: 0, offPath: 0, quiet: 0 } },
});
const levelParts = (parts: (AtlasPart & { totals?: true })[]) => parts.filter((p) => !p.totals);

const box = { x: 0, y: 0, w: 10, h: 10 };
const placed = (id: Id): PlacedNode => ({ id, kind: "node", box, column: 0, type: "file", current: false, ports: [] });
function line(id: Id, a: Id, b: Id, ids: Id[], o: Partial<Line> = {}): Line {
  return {
    id,
    ids,
    a,
    b,
    type: "runs",
    kind: "bus",
    points: [
      [0, 0],
      [10, 0],
    ],
    headA: false,
    headB: true,
    towardFocus: false,
    planned: false,
    origin: "file",
    capped: false,
    zone: null,
    ...o,
  };
}
const ids = (prefix: string, n: number) => Array.from({ length: n }, (_, i) => `${prefix}${i}`);
/** A layout whose counts are the engine's own (`edgeCounts`) over the given lines. */
function layoutOf(o: { nodes: Id[]; lines: Line[]; jumps?: Line[]; inside?: Id[]; total: number; selectLines?: Line[] }): GraphLayout {
  const nodes = o.nodes.map(placed);
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const edges = ids("in", o.total).map((id) => ({ id, from: "x", to: "y", type: "runs", origin: "file" as const }));
  const e = edgeCounts({ edges }, { placed: byId }, o.lines, o.jumps ?? [], o.inside ?? [], []);
  return {
    width: 100,
    height: 100,
    compact: false,
    level: "near",
    nodes,
    groups: [],
    lines: o.lines,
    jumps: o.jumps ?? [],
    counts: { nodes: { total: nodes.length, drawn: nodes.length, piled: 0, stacked: 0, piles: 0, byType: {} }, edges: e },
    edgeTypeOrder: ["runs"],
    labelH: 20,
    ...(o.selectLines ? { selectLines: o.selectLines } : {}),
  };
}
const text = (p: AtlasPart) => t(p.key, p.args);

describe("atlasFooter", () => {
  it('"530 nodes in 13 groups · 720 edges · 39 nodes drawn · far"', () => {
    const parts = atlasFooter("landscape", counts(530, 39, 720), { groups: 13 }, "far", noCaps, []);
    expect(partsText(levelParts(parts))).toBe("530 nodes in 13 groups · 720 edges · 39 nodes drawn · far");
  });

  it("one of each reads in the singular, never '1 nodes'; every node drawn and near say nothing more", () => {
    expect(partsText(levelParts(atlasFooter("landscape", counts(1, 1, 1), { groups: 1 }, "near", noCaps, [])))).toBe("1 node in 1 group · 1 edge");
    expect(partsText(levelParts(atlasFooter("hooks", counts(5, 1, 0), {}, null, noCaps, [])))).toBe("5 nodes · 0 edges · 1 node drawn");
  });

  it("deployment's form", () => {
    const parts = atlasFooter("deployment", counts(2, 2, 1), { groups: 2, mismatches: 1, observedOnly: 0, declaredOnly: 0 }, null, noCaps, []);
    expect(partsText(levelParts(parts))).toBe("2 nodes in 2 groups · 1 edge · 1 mismatch · 0 observed, not declared · 0 declared, not observed");
  });

  it("matrix's form", () => {
    const parts = atlasFooter("matrix", null, { projects: 25, packages: 60, dependencies: 370, direct: 119, transitive: 251, conflicts: 2 }, null, noCaps, []);
    expect(partsText(levelParts(parts))).toBe("25 projects x 60 packages · 370 dependencies · 119 direct, 251 transitive · 2 version conflicts");
    // between projects the footer ends on the cycles, never on version conflicts
    const projects = atlasFooter("matrix", null, { projects: 1, dependencies: 1, direct: 1, transitive: 0, cycles: 0, cycleProjects: 0 }, null, noCaps, []);
    expect(partsText(levelParts(projects))).toBe("1 project · 1 dependency · 1 direct, 0 transitive · 0 cycles");
    const cyclic = (cycles: number, cycleProjects: number) => partsText(levelParts(atlasFooter("matrix", null, { projects: 9, dependencies: 12, direct: 9, transitive: 3, cycles, cycleProjects }, null, noCaps, [])));
    expect(cyclic(1, 3)).toBe("9 projects · 12 dependencies · 9 direct, 3 transitive · 1 cycle, 3 projects");
    expect(cyclic(2, 5)).toBe("9 projects · 12 dependencies · 9 direct, 3 transitive · 2 cycles, 5 projects");
  });

  it("matrix: the cells are dependencies (direct + transitive), never the card's references (D180: reference edges)", () => {
    const parts = atlasFooter("matrix", null, { projects: 35, dependencies: 217, direct: 81, transitive: 136, cycles: 0, cycleProjects: 0 }, null, noCaps, [
      { unit: "projects", count: 35 },
      { unit: "packages", count: 19 },
      { unit: "references", count: 127 },
    ]);
    const text = partsText(parts);
    const m = /(\d+) dependencies · (\d+) direct, (\d+) transitive/.exec(text);
    expect(m).not.toBeNull();
    expect(Number(m![1])).toBe(Number(m![2]) + Number(m![3]));
    expect(partsText(levelParts(parts))).not.toContain("references");
    expect(text).toContain("127 references"); // the View totals keep D180's unit
  });

  it('scenario\'s form ("6 participants · 20 of 64 steps · 3 of 7 sections")', () => {
    const parts = atlasFooter("dynamic", null, { participants: 6, shown: 20, steps: 64, sectionsShown: 3, sections: 7 }, null, noCaps, []);
    expect(partsText(levelParts(parts))).toBe("6 participants · 20 of 64 steps · 3 of 7 sections");
    const one = atlasFooter("dynamic", null, { participants: 1, shown: 1, steps: 64, sectionsShown: 0, sections: 1 }, null, noCaps, []);
    expect(partsText(levelParts(one))).toBe("1 participant · 1 of 64 steps · 0 of 1 section");
  });

  it("the server's caps are said: 2000 nodes shown as a share per kind (not the first by id), first 6000 of N edges", () => {
    const parts = atlasFooter("landscape", counts(2000, 2000, 6000), {}, "near", { nodesCapped: true, edgesCapped: true, edgesTotal: 7200 }, []);
    expect(partsText(levelParts(parts))).toBe("2000 nodes · 6000 edges · 2000 nodes shown, a share per kind · first 6000 of 7200 edges");
  });

  it("every view's footer carries its View totals line = cardCounts", () => {
    for (const { view, set } of cafeSets()) {
      const totals = cardCounts(view, set);
      const canvas = view !== "matrix" && view !== "dynamic";
      const parts = atlasFooter(view, canvas ? counts(set.nodes.length, set.nodes.length, set.edges.length) : null, {}, null, set.server, totals);
      const line = parts.filter((p) => p.totals);
      expect(line[0]?.key, view).toBe("atlas.footer.totals");
      expect(
        line.slice(1).map((p) => p.args.count),
        view,
      ).toEqual(totals.map((u) => u.count));
      expect(
        line.slice(1).map((p) => p.key.replace(/\.(one|other)$/, "")),
        view,
      ).toEqual(totals.map((u) => `atlas.unit.${u.unit}`));
    }
    expect(partsText(atlasFooter("landscape", counts(55, 55, 67), {}, null, noCaps, cardCounts("landscape", cafeSets()[0]!.set)).filter((p) => p.totals))).toBe("View totals · 55 nodes · 67 edges");
  });

  it("a set whose attributes the server cut marks its View totals line", () => {
    const totals = [{ unit: "tables" as const, count: 3 }];
    const marked = atlasFooter("data-model", counts(3, 3, 0), {}, null, { ...noCaps, attrsCapped: true }, totals).filter((p) => p.totals);
    expect(partsText(marked)).toBe("View totals · 3 tables · attributes cut at 8 MiB");
    expect(atlasFooter("data-model", counts(3, 3, 0), {}, null, { ...noCaps, attrsCapped: false }, totals).some((p) => p.key === "atlas.footer.attrsCapped")).toBe(false);
  });

  it("every key it returns is in the catalogue with every argument it needs, for counts 0, 1 and 2", () => {
    for (const view of atlasViewIds)
      for (const n of [0, 1, 2]) {
        const extra = { groups: n, mismatches: n, observedOnly: n, declaredOnly: n, projects: n, packages: n, dependencies: n, direct: n, transitive: n, conflicts: n, participants: n, shown: n, steps: n, sectionsShown: n, sections: n };
        const c = view === "matrix" || view === "dynamic" ? null : counts(n, 0, n);
        const totals = cardCounts(view, { view, nodes: [], edges: [], server: noCaps, generation: null, asOf: null, attrsCapped: false });
        for (const p of atlasFooter(view, c, extra, n === 1 ? "far" : "middle", { nodesCapped: true, edgesCapped: true, edgesTotal: n }, totals)) expect(() => text(p), p.key).not.toThrow();
      }
  });
});

describe("capLine", () => {
  it('"showing 40 of 117 edges" with a tooltip naming the held-back buckets', () => {
    const n = ids("n", 40);
    const m = ids("m", 40);
    const lines = n.map((a, i) => line(`l${i}`, a, m[i] as Id, [`d${i}`]));
    lines.push(line("capped", "n0", "m1", ids("c", 25), { capped: true }), line("quiet", "n1", "m2", ids("q", 2), { quiet: true }));
    const l = layoutOf({ nodes: [...n, ...m], lines, jumps: [line("j", "n2", "m3", ids("j", 30), { kind: "jump" })], inside: ids("i", 20), total: 117 });
    const c = capLine(l, null, null, 0);
    expect(text(c)).toBe("showing 40 of 117 edges");
    expect(c.more).toEqual([]);
    expect(c.tooltip).toBe("Held back until a node is selected: 20 edges inside groups · 30 edges across bands · 25 edges past the line cap · 2 access lines");
    const all = layoutOf({ nodes: ["a", "b"], lines: [line("l", "a", "b", ["e"])], total: 1 });
    expect(text(capLine(all, null, null, 0))).toBe("showing 1 of 1 edge");
    expect(capLine(all, null, null, 0).tooltip).toBe("Every edge is drawn");
  });

  it('no line drawn and every edge held for a selection (the container level, the hook pipeline): "14 edges, drawn for the selected node", never "showing 0 of 14"', () => {
    const jumps = layoutOf({ nodes: ["a", "b"], lines: [], jumps: [line("j", "a", "b", ids("j", 14), { kind: "jump" })], total: 14 });
    expect(text(capLine(jumps, null, null, 0))).toBe("14 edges, drawn for the selected node");
    const quiet = layoutOf({ nodes: ["a", "b"], lines: [line("q", "a", "b", ["q"], { quiet: true })], total: 1 });
    expect(text(capLine(quiet, null, null, 0))).toBe("1 edge, drawn for the selected node");
    // an edge inside a group is drawn for no selection: the count stays as it is
    const inside = layoutOf({ nodes: ["a", "b"], lines: [], inside: ["i"], total: 1 });
    expect(text(capLine(inside, null, null, 0))).toBe("showing 0 of 1 edge");
    // edges inside groups beside one jump: not every edge waits for a selection, the count stays as it is
    const mixed = layoutOf({ nodes: ["a", "b"], lines: [], jumps: [line("j", "a", "b", ["j"], { kind: "jump" })], inside: ["i1", "i2"], total: 3 });
    expect(text(capLine(mixed, null, null, 0))).toBe("showing 0 of 3 edges");
  });

  it('X counts the edges the drawn lines carry: 40 lines, two of them group lines of 12 and 9 edges -> "showing 59 of N edges"', () => {
    const n = ids("n", 38);
    const m = ids("m", 38);
    const lines = n.map((a, i) => line(`l${i}`, a, m[i] as Id, [`d${i}`]));
    lines.push(line("g1", "group:g1", "n0", ids("g", 12)), line("g2", "n1", "stack:g2", ids("h", 9)), line("capped", "n3", "m4", ids("c", 30), { capped: true }));
    const l = layoutOf({ nodes: [...n, ...m], lines, total: 89 });
    expect(l.counts.edges.lines).toBe(40);
    expect(text(capLine(l, null, null, 0))).toBe("showing 59 of 89 edges");
  });

  it('selected: "showing 27 of 27 edges of reindex.ps1"', () => {
    const others = ids("t", 27);
    const selectLines = others.map((o, i) => line(`s${i}`, "script:reindex", o, [`e${i}`]));
    const base = [line("g", "group:scripts", "t0", ids("e", 27)), line("other", "t1", "t2", ["x"])];
    const l = layoutOf({ nodes: ["script:reindex", ...others], lines: base, total: 28, selectLines });
    const sel = selectLayout(l, { selected: "script:reindex" }, (x) => ({ text: x.type, width: 40 }));
    expect(text(capLine(l, sel, { id: "script:reindex", name: "reindex.ps1" }, 0))).toBe("showing 27 of 27 edges of reindex.ps1");
    // a dropped plate still counts as an edge; the tooltip says how many have none
    expect(sel.labels).toEqual([]);
    expect(capLine(l, sel, { id: "script:reindex", name: "reindex.ps1" }, 0).tooltip).toBe(
      "27 edges of it have no plate: plates are drawn for 14 edges or fewer, next to a far node that stands alone; the inspector names every edge by kind.",
    );
    // every edge of the node plated: the tooltip is the held-back words, as with nothing selected
    const plated = { ...sel, labels: sel.lines.filter((x) => x.tone === "selected").map((x) => ({ line: x.id, box, text: "runs", icon: "file" as const })) };
    expect(capLine(l, plated, { id: "script:reindex", name: "reindex.ps1" }, 0).tooltip).toBe("Every edge is drawn");
  });

  it("the labels that found no free place are said in the tooltip, before what is held back", () => {
    const l = layoutOf({ nodes: ["a", "b"], lines: [line("l", "a", "b", ["e"]), line("c", "a", "b", ["f"], { capped: true })], total: 2 });
    const none = selectLayout(l, { selected: null }, (x) => ({ text: x.type, width: 40 }));
    expect(capLine(l, { ...none, dropped: 8 }, null, 0).tooltip).toBe("8 labels had no free place and are left out: select a node or a stack to read its links in the inspector. Held back until a node is selected: 1 edge past the line cap");
    const all = layoutOf({ nodes: ["a", "b"], lines: [line("l", "a", "b", ["e"])], total: 1 });
    expect(capLine(all, { ...selectLayout(all, { selected: null }, (x) => ({ text: x.type, width: 40 })), dropped: 1 }, null, 0).tooltip).toBe(
      "1 label had no free place and is left out: select a node or a stack to read its links in the inspector.",
    );
    expect(capLine(all, { ...none, dropped: 0 }, null, 0).tooltip).toBe("Every edge is drawn");
  });

  it('diff: "1 changed edge held back"', () => {
    const l = layoutOf({ nodes: ["a", "b"], lines: [line("l", "a", "b", ["e"]), line("c", "a", "b", ["f"], { capped: true })], total: 2 });
    const c = capLine(l, null, null, 1);
    expect(text(c)).toBe("showing 1 of 2 edges");
    expect(c.more.map(text)).toEqual(["1 changed edge held back"]);
    expect(capLine(l, null, null, 3).more.map(text)).toEqual(["3 changed edges held back"]);
  });
});

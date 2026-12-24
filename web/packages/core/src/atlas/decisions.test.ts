import { describe, expect, it } from "vitest";
import { layoutBands, type BandLayoutInput } from "../layout/bands";
import { bandId } from "./canvas";
import { deriveDecisions } from "./decisions";
import { decisionsSet } from "./testing/sets";
import { defaultAtlasUrl } from "./url";

const ctx = { viewport: { width: 1920, height: 1080 }, diff: null };
const id = (n: string) => bandId(`decision:repo@${n}`);

describe("deriveDecisions", () => {
  it("superseded struck with its successor; uncited flagged, ranked first at Far, past K counted on the stack", () => {
    const c = deriveDecisions(decisionsSet(), defaultAtlasUrl("decisions"), ctx);
    expect(c.notes.get(id("D2"))).toMatchObject({ struck: true, successor: "D5" });
    expect(c.notes.get(id("D6"))?.tag?.key).toBe("atlas.decisions.amended");
    for (const n of ["D10", "D11", "D12", "D13", "D14"]) expect(c.notes.get(id(n))?.flagIcon, n).toBe("disconnected");
    expect(c.notes.get(bandId("file:repo/docs/notes.md"))?.flagIcon).toBe("warning");
    const input = c.input as BandLayoutInput;
    expect(input.zoom).toBe("far");
    // areas top and bottom, citing files and tests in the middle
    expect(input.groups.map((g) => [g.id, g.band])).toEqual([
      ["area:Atlas", 0],
      ["cite:files", 1],
      ["cite:tests", 1],
      ["area:Graph", 2],
    ]);
    const l = layoutBands(input);
    const graph = l.nodes
      .filter((n) => n.group === "area:Graph" && n.kind === "node")
      .map((n) => n.id)
      .sort();
    // seven decisions in Graph, five uncited: Far draws 3, all flagged, the stack holds 4 and says 2 flagged
    expect(graph).toHaveLength(3);
    for (const g of graph) expect(c.notes.get(g)?.flagIcon).toBe("disconnected");
    const stack = l.nodes.find((n) => n.kind === "stack" && n.group === "area:Graph");
    expect(stack?.count ?? stack?.members?.length).toBe(4);
    expect(stack?.flag).toBe(2);
  });

  it("the uncited and cites-superseded chips count what they would leave and narrow to it", () => {
    const set = decisionsSet();
    const c = deriveDecisions(set, defaultAtlasUrl("decisions"), ctx);
    expect(c.chips.map((x) => [x.id, x.count, x.on])).toEqual([
      ["uncited", 5, false],
      ["cites-superseded", 1, false],
    ]);
    const u = deriveDecisions(set, { ...defaultAtlasUrl("decisions"), only: "uncited" }, ctx);
    expect(u.badge.nodes).toBe(5);
    expect(u.chips[0]?.on).toBe(true);
    const s = deriveDecisions(set, { ...defaultAtlasUrl("decisions"), only: "cites-superseded" }, ctx);
    expect((s.input as BandLayoutInput).nodes.map((n) => n.id)).toEqual([bandId("file:repo/docs/notes.md")]);
  });

  it("the state filter (hideStates=) hides decisions of a state and keeps the count it hides; badge = the checked rows of the kinds", () => {
    const set = decisionsSet();
    const all = deriveDecisions(set, defaultAtlasUrl("decisions"), ctx);
    const rows = all.filters.states ?? [];
    expect(rows.every((r) => r.checked)).toBe(true);
    const superseded = rows.find((r) => r.type === "superseded")?.count ?? 0;
    expect(superseded).toBeGreaterThan(0);
    const hidden = deriveDecisions(set, { ...defaultAtlasUrl("decisions"), hideStates: ["superseded"] }, ctx);
    expect(hidden.filters.states?.find((r) => r.type === "superseded")).toMatchObject({ count: superseded, checked: false });
    expect((hidden.input as BandLayoutInput).nodes.map((n) => n.id)).not.toContain(id("D2"));
    expect(hidden.badge.nodes).toBe(all.badge.nodes - superseded);
    expect(layoutBands(hidden.input as BandLayoutInput).counts.nodes.total).toBe(hidden.badge.nodes);
    expect(hidden.badge.edges).toBe(hidden.edgeRows.filter((r) => r.checked).reduce((n, r) => n + r.count, 0));
  });

  it("a decision whose source changed after the generation is flagged for the layout", () => {
    const base = decisionsSet();
    const set = { ...base, nodes: base.nodes.map((n) => (n.ref === "decision:repo@D5" ? { ...n, sourceChanged: { path: "docs/spec.md", at: "2026-10-10T09:30:00Z" } } : n)) };
    const input = deriveDecisions(set, defaultAtlasUrl("decisions"), ctx).input as BandLayoutInput;
    expect(input.nodes.find((n) => n.id === bandId("decision:repo@D5"))!.flag).toBe(1);
    expect(input.nodes.find((n) => n.id === bandId("decision:repo@D1"))!.flag).toBeUndefined();
  });
});

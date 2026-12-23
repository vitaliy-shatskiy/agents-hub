import { describe, expect, it } from "vitest";
import { layoutBands, plateText, type BandLayoutInput } from "../layout/bands";
import { landscape } from "../layout/testing/bands";
import type { Line } from "../layout/types";
import { atlasPlate, bandId, type AtlasCanvas, type CanvasContext } from "./canvas";
import { deriveDecisions } from "./decisions";
import { deriveDeployment } from "./deployment";
import { diffSets } from "./diff";
import { atlasFooter } from "./footer";
import { deriveHooks } from "./hooks";
import { deriveLandscape, landscapeBands } from "./landscape";
import { deriveProject } from "./project";
import { cafeSet, decisionsSet, deploymentSet, hooksSet, projectSet } from "./testing/sets";
import { rawEdge, rawNode, setOf } from "./testing/build";
import { cardCounts } from "./units";
import { defaultAtlasUrl, parseAtlasUrl, type AtlasUrl } from "./url";
import type { AtlasSet } from "./views";

const ctx: CanvasContext = { viewport: { width: 1920, height: 1080 }, diff: null };
type Derive = (set: AtlasSet, url: AtlasUrl, ctx: CanvasContext) => AtlasCanvas;
const views: [string, Derive, () => AtlasSet][] = [
  ["landscape (cafe)", deriveLandscape, () => cafeSet("landscape")],
  ["decisions (cafe)", deriveDecisions, () => cafeSet("decisions")],
  ["decisions", deriveDecisions, decisionsSet],
  ["hooks (cafe)", deriveHooks, () => cafeSet("hooks")],
  ["hooks", deriveHooks, hooksSet],
  ["deployment (cafe)", deriveDeployment, () => cafeSet("deployment")],
  ["deployment", deriveDeployment, deploymentSet],
];
const bands = (c: AtlasCanvas) => c.input as BandLayoutInput;
/** the landscape leaves out kinds outside its groups, with their edges; other views draw all */
const drawnOf = (set: AtlasSet) => {
  if (set.view !== "landscape") return { nodes: set.nodes, edges: set.edges };
  const nodes = set.nodes.filter((n) => landscapeBands.flat().includes(n.kind));
  const refs = new Set(nodes.map((n) => n.ref));
  return { nodes, edges: set.edges.filter((e) => refs.has(e.from) && refs.has(e.to)) };
};

describe("canvas derivations", () => {
  it("per view: view totals = cardCounts; footer all checked = the set's nodes and edges the view draws; notPlaced = 0 for the fixture", () => {
    for (const [name, derive, make] of views) {
      const set = make();
      const shown = drawnOf(set);
      const c = derive(set, defaultAtlasUrl(set.view), ctx);
      const l = layoutBands(bands(c));
      expect(c.totals, name).toEqual(cardCounts(set.view, set));
      expect(c.notPlaced, name).toBe(0);
      expect(l.counts.nodes.total, name).toBe(shown.nodes.length);
      expect(l.counts.edges.total, name).toBe(shown.edges.length);
      expect(c.badge, name).toEqual({ nodes: shown.nodes.length, edges: shown.edges.length });
      expect(l.counts.nodes.drawn + l.counts.nodes.stacked, name).toBe(l.counts.nodes.total);
      const footer = atlasFooter(set.view, l.counts, c.extra, l.level, set.server, c.totals);
      expect(footer[0]?.args.count, name).toBe(shown.nodes.length);
      expect(footer[1]?.args.count, name).toBe(shown.edges.length);
    }
  });

  it("unchecking a row drops the total by its count and the row shows it", () => {
    for (const [name, derive, make] of views) {
      const set = make();
      const shown = drawnOf(set);
      const url = defaultAtlasUrl(set.view);
      const all = derive(set, url, ctx);
      const row = all.nodeRows.find((r) => r.count > 0 && all.nodeRows.length > 1) ?? all.nodeRows[0]!;
      const off = derive(set, { ...url, hide: [row.type] }, ctx);
      expect(layoutBands(bands(off)).counts.nodes.total, name).toBe(shown.nodes.length - row.count);
      expect(off.badge.nodes, name).toBe(shown.nodes.length - row.count);
      expect(
        off.nodeRows.find((r) => r.type === row.type),
        name,
      ).toEqual({ type: row.type, count: row.count, checked: false });
      const edgeRow = all.edgeRows[0];
      if (edgeRow === undefined) continue;
      const offE = derive(set, { ...url, hideEdges: [edgeRow.type] }, ctx);
      expect(layoutBands(bands(offE)).counts.edges.total, name).toBe(shown.edges.length - edgeRow.count);
      expect(
        offE.edgeRows.find((r) => r.type === edgeRow.type),
        name,
      ).toEqual({ type: edgeRow.type, count: edgeRow.count, checked: false });
    }
  });

  it("zoom from the URL; Far by default on the landscape", () => {
    const set = cafeSet("landscape");
    expect(bands(deriveLandscape(set, parseAtlasUrl("/atlas/landscape", ""), ctx)).zoom).toBe("far");
    expect(bands(deriveLandscape(set, parseAtlasUrl("/atlas/landscape", "?zoom=middle"), ctx)).zoom).toBe("middle");
    expect(bands(deriveHooks(hooksSet(), parseAtlasUrl("/atlas/hooks", ""), ctx)).zoom).toBe("near");
    expect(bands(deriveDecisions(decisionsSet(), parseAtlasUrl("/atlas/decisions", ""), ctx)).zoom).toBe("far");
  });

  it("no derived node id starts with group: or stack:", () => {
    const tricky = setOf(
      "landscape",
      [rawNode("group:kind:hook"), rawNode("stack:kind:hook"), rawNode("hook:a|b"), rawNode("hook:x"), rawNode("~hook:x")],
      [rawEdge("1", "group:kind:hook", "runs", "hook:x"), rawEdge("2", "stack:kind:hook", "runs", "hook:a|b")],
    );
    const sets: [Derive, AtlasSet][] = [...views.map(([, d, make]): [Derive, AtlasSet] => [d, make()]), [deriveLandscape, tricky]];
    for (const [derive, set] of sets) {
      const c = derive(set, defaultAtlasUrl(set.view), ctx);
      for (const n of bands(c).nodes) expect(n.id.startsWith("group:") || n.id.startsWith("stack:"), n.id).toBe(false);
      expect(() => layoutBands(bands(c))).not.toThrow();
      for (const [id, node] of c.byRef) expect(c.idOf.get(node.ref)).toBe(id);
    }
    expect(new Set(tricky.nodes.map((n) => bandId(n.ref))).size).toBe(tricky.nodes.length);
  });

  it("atlasPlate and plateText print the same text for every line of landscape(1) (base lines, jumps and selectLines)", () => {
    const input = landscape(1);
    const l = layoutBands(input);
    const measure = (text: string, icon: boolean) => text.length * 7 + (icon ? 16 : 0) + 12;
    const plate = atlasPlate(input, measure);
    const placed = new Set(l.nodes.filter((n) => n.kind === "node").map((n) => n.id));
    const lines: Line[] = [...l.lines, ...l.jumps, ...(l.selectLines ?? [])];
    expect(lines.length).toBeGreaterThan(100);
    expect(lines.some((x) => x.ids.length > 1)).toBe(true);
    for (const line of lines) {
      const p = plate(line);
      expect(p.text, line.id).toBe(plateText(line, (id) => placed.has(id)));
      expect(p.width).toBe(measure(p.text, line.origin !== "file"));
    }
  });

  it("atlasPlate reads plain ends from the layout input: the project's Component and Code levels and a diff union print what the engine sized", () => {
    const measure = (text: string, icon: boolean) => text.length * 7 + (icon ? 16 : 0) + 12;
    const now = cafeSet("landscape");
    const gone = now.nodes.find((n) => n.kind === "skill")!;
    // the then-set holds a node now removed: the union carries it, the set does not
    const then = now;
    const removedNow = { ...now, nodes: now.nodes.filter((n) => n.ref !== gone.ref), edges: now.edges.filter((e) => e.from !== gone.ref && e.to !== gone.ref) };
    const inputs: BandLayoutInput[] = [
      bands(deriveProject(projectSet(), { ...defaultAtlasUrl("project"), path: ["agents-hub", "component", "hub"], zoom: "near" }, ctx).canvas),
      bands(deriveProject(projectSet(), { ...defaultAtlasUrl("project"), path: ["agents-hub", "code", "hub", "AgentsHub.Modules.Tasks", "AgentsHub.Modules.Tasks.TaskService"], zoom: "near" }, ctx).canvas),
      bands(deriveLandscape(removedNow, { ...defaultAtlasUrl("landscape"), zoom: "near" }, { ...ctx, diff: diffSets(then, removedNow) })),
    ];
    for (const input of inputs) {
      const l = layoutBands(input);
      const plain = new Set(input.nodes.map((n) => n.id));
      const lines = [...l.lines, ...l.jumps, ...(l.selectLines ?? [])];
      expect(lines.length).toBeGreaterThan(0);
      const plate = atlasPlate(input, measure);
      for (const line of lines) expect(plate(line).text, line.id).toBe(plateText(line, (id) => plain.has(id)));
    }
    // a line between two module lines prints its kind alone
    const component = layoutBands(inputs[0]!);
    expect(component.lines.map((x) => atlasPlate(inputs[0]!, measure)(x).text)).toContain("references");
  });

  it("diff: marks from diffSets land on nodes and lines; rank diff-first", () => {
    const now = cafeSet("landscape");
    const gone = now.nodes.find((n) => n.kind === "skill")!;
    const then = { ...now, nodes: now.nodes.filter((n) => n.ref !== gone.ref), edges: now.edges.filter((e) => e.from !== gone.ref && e.to !== gone.ref) };
    const diff = diffSets(then, now);
    const c = deriveLandscape(now, defaultAtlasUrl("landscape"), { ...ctx, diff });
    const input = bands(c);
    expect(input.rank).toBe("diff-first");
    expect(input.nodes.find((n) => n.id === bandId(gone.ref))?.diff).toBe("added");
    const marked = input.edges.filter((e) => e.diff === "added").map((e) => e.id);
    expect(marked.length).toBe(drawnOf(now).edges.filter((e) => diff.edgeMarks.get(e.id) === "added").length);
    expect(marked.length).toBeGreaterThan(0);
    const l = layoutBands({ ...input, zoom: "near" });
    const all = [...l.lines, ...l.jumps, ...(l.selectLines ?? [])];
    for (const id of marked)
      expect(
        all.some((x) => x.ids.includes(id) && x.diff !== undefined),
        id,
      ).toBe(true);
    expect(() => deriveLandscape(now, defaultAtlasUrl("landscape"), { ...ctx, diff: diffSets(hooksSet(), hooksSet()) })).toThrow(RangeError);
  });
});

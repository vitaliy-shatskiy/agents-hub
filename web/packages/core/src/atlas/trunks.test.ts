import { describe, expect, it } from "vitest";
import { layoutBands, plateText, type BandLayoutInput } from "../layout/bands";
import { selectLayout } from "../layout/select";
import type { GraphLayout, Line, PlateOf } from "../layout/types";
import { deriveDecisions } from "./decisions";
import { decisionsSet } from "./testing/sets";
import { trunkPlates, trunksOf } from "./trunks";
import { defaultAtlasUrl } from "./url";

/** The decisions fixture with GraphTests.cs citing D1 too: the files frame and GraphTests.cs both reach the Graph area's top face. */
function twoIntoGraph() {
  const s = decisionsSet();
  const set = { ...s, edges: [...s.edges, { ...s.edges[0]!, id: "6", from: "file:repo/tests/GraphTests.cs", to: "decision:repo@D1" }] };
  const c = deriveDecisions(set, { ...defaultAtlasUrl("decisions"), zoom: "near" }, { viewport: { width: 1920, height: 1080 }, diff: null });
  const input = c.input as BandLayoutInput;
  return { input, l: layoutBands(input), plain: (id: string) => input.nodes.some((n) => n.id === id) };
}
const stub =
  (plain: (id: string) => boolean): PlateOf =>
  (x) => ({ text: plateText(x, plain), width: 10 });

describe("trunksOf", () => {
  it("given two lines into the Graph area's top face, when grouped, then they are one trunk and every plated line is in exactly one trunk", () => {
    const { l, plain } = twoIntoGraph();
    const trunks = trunksOf(l, plain);
    const graph = trunks.find((x) => x.key === "group:area:Graph@top");
    expect(graph?.lines.map((x) => x.ids.length).sort()).toEqual([1, 3]);
    const all = trunks.flatMap((x) => x.lines.map((y) => y.id));
    expect(new Set(all).size).toBe(all.length);
    expect(all.sort()).toEqual(
      l.lines
        .filter((x) => x.zone !== null && !x.capped && !x.quiet)
        .map((x) => x.id)
        .sort(),
    );
  });
});

describe("trunkPlates", () => {
  it("given the two-line trunk, when plated, then one plate on the line with more edges sums both and its tooltip names each line", () => {
    const { input, l, plain } = twoIntoGraph();
    const graph = trunksOf(l, plain).find((x) => x.key === "group:area:Graph@top")!;
    const big = graph.lines.find((x) => x.ids.length === 3)!;
    const small = graph.lines.find((x) => x.ids.length === 1)!;
    const t = trunkPlates(l, input, stub(plain));
    // then
    expect(t.carried).toEqual(new Map([[small.id, big.id]]));
    expect(t.plate(big).text).toBe("4 edges");
    expect(t.plate(big).tip).toBe(`4 edges on one trunk: 3 edges (${input.groups.find((g) => g.id === "cite:files")!.title}), cites 1 (GraphTests.cs)`);
    // a line alone on its face keeps its own plate and no tooltip
    const alone = l.lines.find((x) => x.id === "group:area:Atlas|group:cite:files")!;
    expect(t.plate(alone)).toEqual({ text: "cites 1", width: 10 });
  });

  it("given a trunk plate that finds no free spot, when laid, then every line of the trunk counts as dropped, as without trunks", () => {
    // given: plates wider than any canvas, so no plate fits anywhere
    const { input, l, plain } = twoIntoGraph();
    const wide: PlateOf = (x) => ({ text: plateText(x, plain), width: 100_000 });
    const t = trunkPlates(l, input, wide);
    const trunked = selectLayout(l, { selected: null }, t.plate, t.carried);
    const own = selectLayout(l, { selected: null }, wide);
    // the four plated lines (two of them one trunk) all count; none placed
    expect(trunked.labels).toEqual([]);
    expect(own.dropped).toBe(4);
    expect(trunked.dropped).toBe(4);
  });

  it("given the far end of a carried line selected, when laid, then the trunk plate takes the selected tone", () => {
    // given: GraphTests.cs selected - its line into the Graph area is carried by the files frame's line, which is not its own
    const { input, l, plain } = twoIntoGraph();
    const t = trunkPlates(l, input, stub(plain));
    const graph = trunksOf(l, plain).find((x) => x.key === "group:area:Graph@top")!;
    const big = graph.lines.find((x) => x.ids.length === 3)!;
    const s = selectLayout(l, { selected: "file:repo/tests/GraphTests.cs" }, t.plate, t.carried);
    // then: the carrying line itself is not selected, its plate is
    expect(s.lines.find((x) => x.id === big.id)?.tone).not.toBe("selected");
    expect(s.labels.find((b) => b.line === big.id)?.tone).toBe("selected");
    // and every other plate keeps no tone of its own
    expect(new Set(s.labels.filter((b) => b.line !== big.id).map((b) => b.tone))).toEqual(new Set([undefined]));
  });

  it("given an edge two lines of one trunk carry and a line with no edge, when plated, then the edge counts once and the empty line stays in the breakdown", () => {
    // given: a frame f with three lines into its top face from the plain nodes p, q and r; e1 rides p's and q's, r's carries none
    const box = { x: 0, y: 100, w: 200, h: 100 };
    const line = (id: string, from: string, ids: string[]): Line => ({
      id,
      ids,
      a: from,
      b: "group:f",
      type: "cites",
      kind: "bus",
      points: [],
      headA: false,
      headB: true,
      towardFocus: false,
      planned: false,
      origin: "file",
      capped: false,
      zone: { from: [50, 56], to: [50, 100] },
    });
    const l = { nodes: [], groups: [{ id: "f", box }], lines: [line("p|f", "p", ["e1", "e2"]), line("q|f", "q", ["e1"]), line("r|f", "r", [])] } as unknown as GraphLayout;
    const input = { nodes: ["p", "q", "r"].map((id) => ({ id, name: id.toUpperCase() })), groups: [{ id: "f", title: "F" }] } as unknown as Pick<BandLayoutInput, "nodes" | "groups">;
    const plain = (id: string) => ["p", "q", "r"].includes(id);
    const t = trunkPlates(l, input, stub(plain));
    expect(t.plate(l.lines[0]!).text).toBe("cites 2");
    expect(t.plate(l.lines[0]!).tip).toBe("cites 2 on one trunk: cites 2 (P), cites 1 (Q), cites 0 (R)");
    expect([...t.carried].sort()).toEqual([
      ["q|f", "p|f"],
      ["r|f", "p|f"],
    ]);
  });
});

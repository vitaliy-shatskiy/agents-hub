import { describe, expect, it } from "vitest";
import { layoutBands, type BandGroupIn, type BandLayoutInput, type BandNodeIn } from "./bands";
import { bandBoxProblems, bandLineProblems } from "./testing/bands";
import type { GraphLayout, ZoomLevel } from "./types";

/** The metrics the landscape design draws a map with. */
const frame = { nodeH: 36, widthSteps: [168], cellGap: 16, channel: 6, groupGap: 48, groupPad: 14, groupPadLead: 18, margin: 48 };

function map(counts: readonly number[], zoom: ZoomLevel, o: Partial<BandLayoutInput> = {}): BandLayoutInput {
  const groups: BandGroupIn[] = counts.map((_, i) => ({ id: `g:${i}`, band: 0, order: i, title: `Group ${i}`, type: "skill" }));
  const nodes: BandNodeIn[] = counts.flatMap((n, g) => Array.from({ length: n }, (_, i) => ({ id: `n:${g}:${String(i).padStart(3, "0")}`, group: `g:${g}`, type: "skill", name: `n${String(i).padStart(3, "0")}`, degree: 0 })));
  return { axis: "rows", groups, nodes, edges: [], typeOrder: ["skill"], edgeTypeOrder: [], viewport: { width: 1200, height: 900 }, zoom, edgeCap: 40, wrap: "level", titles: "border", metrics: frame, ...o };
}
const columns = (l: GraphLayout, group: string) => {
  const xs = new Map<number, number>();
  for (const n of l.nodes) if (n.group === group) xs.set(n.box.x, (xs.get(n.box.x) ?? 0) + 1);
  return [...xs].sort((a, b) => a[0] - b[0]).map(([, n]) => n);
};
const groupOf = (l: GraphLayout, id: string) => l.groups.find((g) => g.id === id) as GraphLayout["groups"][number];

describe("band layout - the frame's packing", () => {
  it("wrap level, Near: columns of 16 at most, evened out, filled top to bottom", () => {
    const l = layoutBands(map([58, 14, 17], "near"));
    expect(columns(l, "g:0")).toEqual([15, 15, 15, 13]);
    expect(columns(l, "g:1")).toEqual([14]);
    expect(columns(l, "g:2")).toEqual([9, 8]);
    // a column reads top to bottom in name order
    const first = l.nodes
      .filter((n) => n.group === "g:0")
      .sort((a, b) => a.box.x - b.box.x || a.box.y - b.box.y)
      .slice(0, 3)
      .map((n) => n.id);
    expect(first).toEqual(["n:0:000", "n:0:001", "n:0:002"]);
    expect(bandBoxProblems(l)).toEqual([]);
  });

  it("wrap level, Middle: two columns over five cells; Far: one column; halves: two columns over `middleSplit` at every level", () => {
    expect(columns(layoutBands(map([58], "middle")), "g:0")).toEqual([5, 4]); // 8 kept and the stack
    expect(columns(layoutBands(map([5], "middle")), "g:0")).toEqual([5]);
    expect(columns(layoutBands(map([58], "far")), "g:0")).toEqual([4]); // 3 kept and the stack
    expect(columns(layoutBands(map([7], "near", { wrap: "halves", metrics: { ...frame, middleSplit: 6 } })), "g:0")).toEqual([4, 3]);
    expect(columns(layoutBands(map([6], "near", { wrap: "halves", metrics: { ...frame, middleSplit: 6 } })), "g:0")).toEqual([6]);
  });

  it("the frame's sizes: a node 168 x 36, rows 42 apart, columns 184 apart; a frame 14 px around its nodes and 18 above", () => {
    const l = layoutBands(map([20], "near"));
    const g = groupOf(l, "g:0");
    const ns = l.nodes.filter((n) => n.group === "g:0").sort((a, b) => a.box.x - b.box.x || a.box.y - b.box.y);
    const [a, b] = [ns[0], ns[1]] as [(typeof ns)[number], (typeof ns)[number]];
    expect([a.box.w, a.box.h, b.box.y - a.box.y]).toEqual([168, 36, 42]);
    expect((ns[10] as (typeof ns)[number]).box.x - a.box.x).toBe(184);
    expect([a.box.x - g.box.x, a.box.y - g.box.y]).toEqual([14, 18]);
    expect(g.box.w).toBe(14 + 168 + 16 + 168 + 14);
    expect(g.box.h).toBe(18 + 10 * 36 + 9 * 6 + 14);
  });

  it("align centre: a band is centred in a world as wide as the viewport at least; groups keep `groupGap`", () => {
    const l = layoutBands(map([3, 3], "near", { align: "centre" }));
    const [a, b] = [groupOf(l, "g:0"), groupOf(l, "g:1")];
    expect(l.width).toBe(1200);
    expect(a.box.x).toBe(1200 - (b.box.x + b.box.w));
    expect(b.box.x - (a.box.x + a.box.w)).toBe(48);
    // wider than the viewport: the world grows, the margins stay
    const wide = layoutBands(map([58, 58, 58], "near", { align: "centre" }));
    expect(groupOf(wide, "g:0").box.x).toBe(48);
    expect(wide.width).toBeGreaterThan(1200);
    expect(bandBoxProblems(wide)).toEqual([]);
  });

  it("titles border: the plate is centred on the frame's top border and as wide as its words, its icon and its count; nodes stay clear of it", () => {
    const l = layoutBands(map([3], "near", { titles: "border" }));
    const g = groupOf(l, "g:0");
    expect(g.titleBox.y).toBe(g.box.y - 10);
    expect(g.titleBox.w).toBe(("Group 0".length + 2) * 7 + 12 + 20);
    expect(bandBoxProblems(l)).toEqual([]);
    expect(bandLineProblems(l, l.lines)).toEqual([]);
    // unset: inside the top pad
    const inside = layoutBands(map([3], "near", { titles: undefined, metrics: undefined }));
    expect(groupOf(inside, "g:0").titleBox.y).toBe(groupOf(inside, "g:0").box.y + 2);
  });

  it("frameMin: a top-level frame is at least that long along its band", () => {
    const l = layoutBands(map([1], "near", { wrap: "fit", metrics: { ...frame, frameMin: 900 } }));
    expect(groupOf(l, "g:0").box.w).toBe(900);
    expect(bandBoxProblems(l)).toEqual([]);
  });

  it("compact: a band wider than the canvas closes the group gap 48 -> 32 and the margins, once; five groups at Far are 1108 px", () => {
    const m = { ...frame, margin: 24, channel: 4, compact: { groupGap: 32, margin: 16 } };
    const five = (width: number) => layoutBands(map([9, 9, 9, 9, 9], "far", { align: "centre", viewport: { width, height: 900 }, metrics: m }));
    const span = (l: GraphLayout) => Math.max(...l.groups.map((g) => g.box.x + g.box.w)) - Math.min(...l.groups.map((g) => g.box.x));
    const roomy = five(1230);
    expect([span(roomy), roomy.width]).toEqual([5 * 196 + 4 * 48, 1230]);
    const tight = five(1188);
    expect([span(tight), tight.width]).toEqual([1108, 1188]); // fits: no sideways scroll from 1140 px
    expect(five(1140).width).toBe(1140);
    expect(five(1139).width).toBe(1140); // still too wide: the canvas scrolls, never a scale
    expect(groupOf(tight, "g:0").box.h).toBe(18 + 4 * 36 + 3 * 4 + 14); // three nodes and the stack: 188
    expect(bandBoxProblems(tight)).toEqual([]);
  });

  it("the map's margins: 76 before the first band, 44 after the last - which gives way, down to the side margin, while the picture would be taller than the canvas", () => {
    const m = { ...frame, margin: 24, marginLead: 76, marginTrail: 44 };
    const l = layoutBands(map([3], "near", { metrics: m }));
    const g = groupOf(l, "g:0");
    expect(g.box.y).toBe(76);
    expect(l.height).toBe(76 + g.box.h + 44);
    const h = 76 + g.box.h;
    expect(layoutBands(map([3], "near", { metrics: m, viewport: { width: 1200, height: h + 30 } })).height).toBe(h + 30);
    expect(layoutBands(map([3], "near", { metrics: m, viewport: { width: 1200, height: h + 5 } })).height).toBe(h + 24);
    // unset: `margin` on both sides, as before
    const old = layoutBands(map([3], "near", { metrics: { ...frame, margin: 24 } }));
    expect([groupOf(old, "g:0").box.y, old.height]).toEqual([24, 24 + g.box.h + 24]);
  });

  it("stackMin 2: at Far a group of four draws its four nodes, and every edge keeps one selection line between drawn ends", () => {
    const i = map([4, 9], "far", { stackMin: 2 });
    const edges = [
      { id: "e1", from: "n:0:003", to: "n:1:000", type: "runs", origin: "file" as const },
      { id: "e2", from: "n:0:003", to: "n:1:008", type: "runs", origin: "file" as const },
    ];
    const l = layoutBands({ ...i, edges, edgeTypeOrder: ["runs"] });
    expect(l.nodes.filter((n) => n.group === "g:0").map((n) => n.kind)).toEqual(["node", "node", "node", "node"]);
    expect(l.nodes.find((n) => n.id === "stack:g:1")?.count).toBe(6);
    const placed = new Set(l.nodes.map((n) => n.id));
    expect((l.selectLines ?? []).map((x) => x.ids[0]).sort()).toEqual(["e1", "e2"]);
    for (const x of l.selectLines ?? []) expect(placed.has(x.a) && placed.has(x.b)).toBe(true);
    expect(bandBoxProblems(l)).toEqual([]);
    expect(bandLineProblems(l, l.selectLines ?? [])).toEqual([]);
  });

  it("the counts and the cap of a level do not change with the packing", () => {
    const a = layoutBands(map([58, 14], "middle"));
    const b = layoutBands(map([58, 14], "middle", { wrap: undefined, metrics: undefined }));
    expect(a.counts).toEqual(b.counts);
    expect(a.nodes.map((n) => n.id).sort()).toEqual(b.nodes.map((n) => n.id).sort());
  });
});

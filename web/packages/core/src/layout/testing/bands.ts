import { plateText, type BandAxis, type BandEdgeIn, type BandGroupIn, type BandLayoutInput, type BandNodeIn } from "../bands";
import { intersects, segmentEntersBox } from "../geometry";
import type { Box, GraphLayout, Id, Line, PlateOf, Point } from "../types";
import { edgeBuckets, type Bucket } from "./audit";
import { EDGE_TYPES, mulberry32, TYPES } from "./graphs";

/** The caller's plate on a band canvas, as `atlasPlate` prints it ("runs 70", "4 edges", the kind), 7 px a character plus 12; a plain end is one of the layout's nodes of kind "node". */
export const bandPlate = (l: Pick<GraphLayout, "nodes">): PlateOf => {
  const plain = new Set(l.nodes.filter((n) => n.kind === "node").map((n) => n.id));
  return (line: Line) => {
    const text = plateText(line, (id) => plain.has(id));
    return { text, width: 12 + 7 * text.length };
  };
};

/** The fields every band fixture shares: rows, 1920 x 1080, near, 40 lines. */
export function bandBase(axis: BandAxis = "rows"): Omit<BandLayoutInput, "groups" | "nodes" | "edges"> {
  return { axis, typeOrder: TYPES, edgeTypeOrder: EDGE_TYPES, viewport: { width: 1920, height: 1080 }, zoom: "near", edgeCap: 40 };
}
export const bg = (id: Id, band: number, order: number, o: Partial<BandGroupIn> = {}): BandGroupIn => ({ id, band, order, title: `AgentsHub.Memory.Infrastructure ${id}`, type: "project", ...o });
export const bn = (id: Id, group: Id, o: Partial<BandNodeIn> = {}): BandNodeIn => ({ id, group, type: "task", name: id, degree: 1, ...o });
export const be = (id: Id, from: Id, to: Id, o: Partial<BandEdgeIn> = {}): BandEdgeIn => ({ id, from, to, type: "links", origin: "file", ...o });

/** Sets every node's degree to its edges in view. */
export function withBandDegrees(i: BandLayoutInput): BandLayoutInput {
  const d = new Map<Id, number>();
  for (const e of i.edges) {
    d.set(e.from, (d.get(e.from) ?? 0) + 1);
    if (e.to !== e.from) d.set(e.to, (d.get(e.to) ?? 0) + 1);
  }
  return { ...i, nodes: i.nodes.map((n) => ({ ...n, degree: d.get(n.id) ?? 0 })) };
}

/**
 * Three bands, two grid cells a line. Band 0: g:a = a1, a2 / a3 (a2 alone in its grid column, a1 and a3 share one) and
 * g:b = b1; band 1: g:c = c1, c2 / c3, c4 and g:d = d1; band 2: g:e = e1. Edges: three `runs` between g:a's and g:c's
 * shared columns, four of three kinds from g:a's shared column to d1, a2 -> d1, b1 -> c4, a1 -> a2 inside g:a,
 * b1 -> d1 quiet, a2 -> e1 over band 1.
 */
export function twoBands(axis: BandAxis = "rows"): BandLayoutInput {
  const groups = [bg("g:a", 0, 0), bg("g:b", 0, 1), bg("g:c", 1, 0), bg("g:d", 1, 1), bg("g:e", 2, 0)];
  const nodes = [...["a1", "a2", "a3"].map((n) => bn(n, "g:a")), bn("b1", "g:b"), ...["c1", "c2", "c3", "c4"].map((n) => bn(n, "g:c")), bn("d1", "g:d"), bn("e1", "g:e")];
  const edges = [
    be("e:r1", "a1", "c1", { type: "runs" }),
    be("e:r2", "a3", "c2", { type: "runs" }),
    be("e:r3", "a1", "c3", { type: "runs" }),
    be("e:m1", "a1", "d1"),
    be("e:m2", "a3", "d1", { type: "cites" }),
    be("e:m3", "d1", "a3", { type: "blocks" }),
    be("e:m4", "a1", "d1", { type: "cites" }),
    be("e:n1", "a2", "d1"),
    be("e:b1", "b1", "c4", { type: "mentions" }),
    be("e:in", "a1", "a2"),
    be("e:q1", "b1", "d1", { quiet: true }),
    be("e:j1", "a2", "e1"),
  ];
  return withBandDegrees({ ...bandBase(axis), wrap: 2, groups, nodes, edges });
}

export interface GenerateBandsOptions {
  axis?: BandAxis;
  bands?: number;
  groups?: number;
  nodes?: number;
  edges?: number;
  nested?: boolean;
  selfEdges?: boolean; // about one edge in ten from a node to itself (else such a pick is skipped)
}
/** A seeded band input: `groups` groups over `bands` bands, `nodes` nodes, `edges` edges between random nodes (some quiet, flagged, marked; with `selfEdges` some from a node to itself). */
export function generateBands(seed: number, o: GenerateBandsOptions = {}): BandLayoutInput {
  const r = mulberry32(seed);
  const int = (n: number) => Math.floor(r() * n);
  const bands = o.bands ?? 3;
  const nG = o.groups ?? 6;
  const nN = o.nodes ?? 40;
  const nE = o.edges ?? 60;
  const groups: BandGroupIn[] = [];
  for (let g = 0; g < nG; g++) groups.push(bg(`g:${String(g).padStart(2, "0")}`, g % bands, Math.floor(g / bands), { type: TYPES[g % 4] as string }));
  if (o.nested && nG > bands) {
    const child = groups[bands] as BandGroupIn;
    child.parent = (groups[0] as BandGroupIn).id;
    child.band = 0;
  }
  const nodes: BandNodeIn[] = [];
  for (let n = 0; n < nN; n++) {
    const g = groups[n < nG ? n : int(nG)] as BandGroupIn;
    nodes.push(bn(`n:${String(n).padStart(4, "0")}`, g.id, { type: TYPES[int(6)] as string, name: `n${String(int(900)).padStart(3, "0")}`, ...(int(12) === 0 ? { flag: 1 + int(3) } : {}) }));
  }
  const edges: BandEdgeIn[] = [];
  for (let e = 0; e < nE; e++) {
    const a = nodes[int(nN)] as BandNodeIn;
    const b = o.selfEdges === true && int(10) === 0 ? a : (nodes[int(nN)] as BandNodeIn);
    if (a.id === b.id && o.selfEdges !== true) continue;
    edges.push(be(`e:${String(e).padStart(4, "0")}`, a.id, b.id, { type: EDGE_TYPES[int(4)] as string, ...(int(15) === 0 ? { quiet: true } : {}), ...(int(20) === 0 ? { diff: "changed" as const } : {}) }));
  }
  return withBandDegrees({ ...bandBase(o.axis ?? "rows"), groups, nodes, edges });
}

/** Like the design's landscape: 13 groups in 4 bands, about 530 nodes and 720 edges. */
export const landscape = (seed: number): BandLayoutInput => generateBands(seed, { bands: 4, groups: 13, nodes: 530, edges: 740 });
/** Deployment: bands left to right, groups top to bottom. */
export const deployment = (): BandLayoutInput => generateBands(7, { axis: "columns", bands: 3, groups: 7, nodes: 30, edges: 40 });
/** The hook pipeline: one group a band, as many nodes a grid line as the band holds. */
export const hooks = (): BandLayoutInput => ({ ...generateBands(11, { bands: 5, groups: 5, nodes: 34, edges: 45 }), wrap: "fit" });

/** Rows, one grid cell a line: per name g a group g:<g> in band 0 with two nodes, each with one edge of `type` to t1 alone in band 1 (the plates of one run). */
export const intoOne = (from: readonly string[], type: string): BandLayoutInput => ({
  ...bandBase("rows"),
  wrap: 1,
  groups: [...from.map((g, k) => bg(`g:${g}`, 0, k)), bg("g:t", 1, 0)],
  nodes: [...from.flatMap((g) => [bn(`${g}1`, `g:${g}`), bn(`${g}2`, `g:${g}`)]), bn("t1", "g:t")],
  edges: from.flatMap((g, k) => [be(`e:${k}a`, `${g}1`, "t1", { type }), be(`e:${k}b`, `${g}2`, "t1", { type })]),
});

/** The same input with its groups, nodes and edges in a seeded other order. */
export function shuffleBands(i: BandLayoutInput, seed: number): BandLayoutInput {
  const rnd = mulberry32(seed);
  const mix = <T>(xs: readonly T[]): T[] => {
    const a = [...xs];
    for (let k = a.length - 1; k > 0; k--) {
      const j = Math.floor(rnd() * (k + 1));
      [a[k], a[j]] = [a[j] as T, a[k] as T];
    }
    return a;
  };
  return { ...i, groups: mix(i.groups), nodes: mix(i.nodes), edges: mix(i.edges) };
}

const groupOf = (i: BandLayoutInput) => new Map(i.nodes.map((n) => [n.id, n.group]));

/** The edge buckets of a band layout: the audit's one oracle (`edgeBuckets`) with the bands' inside rule - both ends in one group. */
export function bandBuckets(i: BandLayoutInput, l: GraphLayout): Record<Bucket, Set<Id>> {
  const group = groupOf(i);
  return edgeBuckets(i, l, (e) => group.get(e.from) === group.get(e.to));
}
/** An orthogonal segment lying on a box's edge for more than a point. */
function alongEdge(p: Point, q: Point, b: Box): boolean {
  if (p[1] === q[1] && (p[1] === b.y || p[1] === b.y + b.h)) return Math.min(Math.max(p[0], q[0]), b.x + b.w) - Math.max(Math.min(p[0], q[0]), b.x) > 0;
  if (p[0] === q[0] && (p[0] === b.x || p[0] === b.x + b.w)) return Math.min(Math.max(p[1], q[1]), b.y + b.h) - Math.max(Math.min(p[1], q[1]), b.y) > 0;
  return false;
}
const segs = (pts: readonly Point[]) => pts.slice(1).map((q, k) => [pts[k] as Point, q] as const);

/** Off-grid or diagonal segments, segments through a node box or a group title plate, and segments through a group frame the line does not end in (an end node's own group and that group's parent are its own); a layout whose selection corridor found no free height (`corridorCrowded`). */
export function bandLineProblems(l: GraphLayout, lines: readonly Line[] = [...l.lines, ...l.jumps]): string[] {
  const out: string[] = l.corridorCrowded === true ? ["layout: a selection corridor found no free height"] : [];
  const groupOfNode = new Map(l.nodes.map((n) => [n.id, n.group]));
  const parent = new Map(l.groups.map((g) => [g.id, g.parent]));
  for (const line of lines) {
    if (line.points.length < 2) out.push(`${line.id}: fewer than two points`);
    const own = new Set<Id>();
    for (const end of [line.a, line.b]) {
      const g = groupOfNode.get(end) ?? parent.get(end.startsWith("group:") ? end.slice(6) : "");
      if (g !== undefined) {
        own.add(g);
        const p = parent.get(g);
        if (p !== undefined) own.add(p);
      }
    }
    for (const [x, y] of line.points) if (!Number.isInteger(x) || !Number.isInteger(y)) out.push(`${line.id}: point ${x},${y} off the grid`);
    for (const [p, q] of segs(line.points)) {
      if (p[0] !== q[0] && p[1] !== q[1]) {
        out.push(`${line.id}: diagonal segment`);
        continue;
      }
      for (const n of l.nodes) {
        if (segmentEntersBox(p, q, n.box)) out.push(`${line.id}: enters ${n.id}`);
        else if (alongEdge(p, q, n.box)) out.push(`${line.id}: runs along the edge of ${n.id}`);
      }
      for (const g of l.groups) {
        if (!own.has(g.id) && segmentEntersBox(p, q, g.box)) out.push(`${line.id}: enters group ${g.id}`);
        if (g.titleBox.w > 0 && segmentEntersBox(p, q, g.titleBox)) out.push(`${line.id}: crosses the title of ${g.id}`);
      }
    }
  }
  return out;
}

/** Frames that intersect without one being the other's parent, nodes outside their frame, nodes inside a frame that is neither theirs nor its parent, node boxes that intersect. */
export function bandBoxProblems(l: GraphLayout): string[] {
  const out: string[] = [];
  const parent = new Map(l.groups.map((g) => [g.id, g.parent]));
  for (const g of l.groups)
    for (const h of l.groups) {
      if (h.id >= g.id || parent.get(h.id) === g.id || parent.get(g.id) === h.id) continue;
      if (intersects(g.box, h.box)) out.push(`group ${h.id} x ${g.id}`);
    }
  for (const n of l.nodes) {
    for (const g of l.groups) {
      const mine = n.group === g.id || (n.group !== undefined && parent.get(n.group) === g.id);
      const within = n.box.x >= g.box.x && n.box.y >= g.box.y && n.box.x + n.box.w <= g.box.x + g.box.w && n.box.y + n.box.h <= g.box.y + g.box.h;
      if (mine && !within) out.push(`${n.id} outside ${g.id}`);
      if (!mine && intersects(n.box, g.box)) out.push(`${n.id} inside ${g.id}`);
      if (intersects(n.box, g.titleBox)) out.push(`${n.id} under the title of ${g.id}`);
    }
    for (const o of l.nodes) if (o.id < n.id && intersects(o.box, n.box)) out.push(`${o.id} x ${n.id}`);
  }
  return out;
}

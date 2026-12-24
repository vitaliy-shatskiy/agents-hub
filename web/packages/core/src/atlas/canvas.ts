import type { FilterRow } from "../graph/view";
import { edgeOriginOf } from "../graph/vocab";
import { plateText, type BandAxis, type BandEdgeIn, type BandGroupIn, type BandLayoutInput, type BandMetrics, type BandNodeIn } from "../layout/bands";
import { byCodeUnit } from "../layout/geometry";
import type { TableLayoutInput } from "../layout/tables";
import type { Id, LayoutMetrics, Line, PlateOf } from "../layout/types";
import { atlasLineCap } from "./caps";
import type { AtlasDiff } from "./diff";
import type { AtlasPart } from "./plural";
import { cardCounts, type AtlasUnit } from "./units";
import type { ViewUrl } from "./url";
import type { AtlasEdge, AtlasNode, AtlasSet, AtlasViewId } from "./views";

/** No text is measured here. In diff mode the derivation lays out `diff.union` with its marks. */
export interface CanvasContext {
  viewport: { width: number; height: number };
  diff: AtlasDiff | null;
}
/** What the face of a node says beyond its kind and name (the view components draw it). */
export interface NodeNote {
  struck?: boolean; // a superseded decision
  successor?: string | null;
  flagIcon?: "disconnected" | "warning" | "time";
  flagWord?: string; // the flag in the node's own words where they say more than the legend's ("cites the superseded D10")
  tag?: AtlasPart;
  access?: { hub: string | null; owner: string | null };
  count?: number; // a module line's component count (project, Component level)
  offSwitch?: string; // D177: the feature switch that is off for the node's module
  deploy?: "mismatch" | "observed-only" | "declared-only"; // deployment: what the fact's declared and observed sides say
}
/** A derived node (module line, method): not a graph node, never in the View totals. */
export function syntheticNode(ref: string, kind: string, label: string, o: Partial<AtlasNode> = {}): AtlasNode {
  return { ref, kind, key: ref, label, work: false, unresolved: false, attrs: {}, byOrigin: {}, attrRows: [], planned: false, source: null, projectKeys: [], sourceChanged: null, offSwitch: null, ...o };
}
export function syntheticEdge(id: string, from: string, kind: string, to: string, o: Partial<AtlasEdge> = {}): AtlasEdge {
  return { id, from, to, kind, origin: "derived", sourcePath: null, line: null, work: false, attrs: {}, attrsJson: null, planned: false, quiet: false, ...o };
}
export interface AtlasChip {
  id: string;
  label: AtlasPart;
  count: number;
  on: boolean;
}
export interface AtlasCanvas {
  input: BandLayoutInput | TableLayoutInput;
  nodeRows: FilterRow<string>[]; // by node kind
  edgeRows: FilterRow<string>[]; // by edge kind
  chips: AtlasChip[];
  byRef: ReadonlyMap<string, AtlasNode>; // layout id -> node
  idOf: ReadonlyMap<string, string>; // node ref -> layout id
  notPlaced: number; // nodes and edges of the view the derivation could not place (0 on every fixture)
  badge: { nodes: number; edges: number }; // = the checked rows' sums = the layout's node and edge totals
  extra: Record<string, number>; // the footer's extra numbers (`atlasFooter`)
  totals: AtlasUnit[]; // the View totals line: cardCounts of the view's set
  notes: ReadonlyMap<string, NodeNote>; // by layout id
  filters: Readonly<Record<string, FilterRow<string>[]>>; // a view's own filters (hooks: effects, impl)
  view?: AtlasViewId; // the view whose faces the canvas draws (`atlasFace`'s per-view table)
}

/**
 * A node's layout id: its ref, escaped where the engine would read it as a frame or stack end ("group:", "stack:") or it
 * holds "|". Injective: an escaped id starts with "~".
 */
export function bandId(ref: string): Id {
  const risky = ref.startsWith("group:") || ref.startsWith("stack:") || ref.startsWith("~") || ref.includes("|");
  return risky ? `~${ref.replace(/%/g, "%25").replace(/\|/g, "%7C")}` : ref;
}

/** Edge kinds in the order every Atlas canvas ranks them. */
export const atlasEdgeKinds: readonly string[] = ["runs", "implements", "references", "cites", "names", "links-to", "holds", "relates", "blocks"];

/**
 * A line's label text and width. A `plain` end is a laid-out node (never judged by id prefix); the origin icon is added
 * when the line is not from a file.
 */
export function atlasPlate(input: Pick<BandLayoutInput, "nodes">, measure: (text: string, icon: boolean) => number): PlateOf {
  const ids = new Set(input.nodes.map((n) => n.id));
  const plain = (id: Id) => ids.has(id);
  return (line: Line) => {
    const text = plateText(line, plain);
    return { text, width: measure(text, line.origin !== "file") };
  };
}

/** A band group of the canvas; `rank` orders groups within the band. */
export interface CanvasGroup {
  id: string;
  band: number;
  title: string;
  type?: string;
  planned?: boolean;
}
export interface BandCanvasSpec {
  view: AtlasViewId;
  set: AtlasSet;
  url: ViewUrl;
  ctx: CanvasContext;
  /** The nodes and edges to lay out when the derivation makes them (a level of the project); else the set (the union in diff mode). */
  source?: { nodes: readonly AtlasNode[]; edges: readonly AtlasEdge[] };
  axis: BandAxis;
  kindOrder: readonly string[];
  groups: readonly CanvasGroup[]; // in order: band, then order within the band
  groupOf: (n: AtlasNode) => string | null;
  keep?: (n: AtlasNode) => boolean; // a chip's or a view filter's narrowing, before the rows count
  flag?: (n: AtlasNode) => number;
  planned?: (n: AtlasNode) => boolean;
  name?: (n: AtlasNode) => string;
  quiet?: (e: AtlasEdge) => boolean;
  notes?: (n: AtlasNode) => NodeNote | null;
  chips?: AtlasChip[];
  extra?: (inView: readonly AtlasNode[]) => Record<string, number>;
  filters?: Record<string, FilterRow<string>[]>;
  wrap?: "fit" | "level" | "halves" | number;
  widths?: "fixed" | "fit";
  split?: boolean;
  /** The view's sizes as its frame draws them (`mapMetrics`, `columnMetrics`); a band canvas is always centred, its titles on the borders. */
  metrics?: Partial<LayoutMetrics & BandMetrics>;
}

/** Sizes of a map on the rows axis, as designed. */
export const mapMetrics = (nodeW: number, far: boolean, groupGap = 48): Partial<LayoutMetrics & BandMetrics> => ({
  nodeH: 36,
  widthSteps: [nodeW],
  cellGap: 16,
  channel: far ? 4 : 6,
  groupGap,
  groupPad: 14,
  groupPadLead: 18,
  margin: 24,
  marginLead: 76,
  marginTrail: 44,
  busOffset: 12,
  selectLane: 12,
  compact: { groupGap: 32, margin: 16 },
});
/** Sizes of a picture on the columns axis, as designed. */
export const columnMetrics = (nodeH: 36 | 52, widthSteps: readonly number[], gap = 12): Partial<LayoutMetrics & BandMetrics> => ({ nodeH, widthSteps, cellGap: gap, channel: 8, groupGap: 20, groupPad: 14, groupPadLead: 18, margin: 56 });

const bump = (m: Map<string, number>, k: string) => m.set(k, (m.get(k) ?? 0) + 1);
const rank = (order: readonly string[], k: string) => {
  const i = order.indexOf(k);
  return i < 0 ? order.length : i;
};
/** Filter rows: one per kind present, in the view's order (then by code unit), with its count and whether it is checked. */
export function rowsOf(counts: ReadonlyMap<string, number>, order: readonly string[], hidden: readonly string[]): FilterRow<string>[] {
  return [...counts.keys()].sort((a, b) => rank(order, a) - rank(order, b) || byCodeUnit(a, b)).map((type) => ({ type, count: counts.get(type) as number, checked: !hidden.includes(type) }));
}
const checkedSum = (rows: readonly FilterRow<string>[]) => rows.reduce((s, r) => (r.checked ? s + r.count : s), 0);

/** The source of a derivation: the union in diff mode (both moments), else the set; a diff of another view is refused. */
export function sourceOf(set: AtlasSet, ctx: CanvasContext): AtlasSet {
  if (ctx.diff === null) return set;
  if (ctx.diff.union.view !== set.view) throw new RangeError(`atlas: a ${ctx.diff.union.view} diff on the ${set.view} view`);
  return ctx.diff.union;
}

/**
 * The common band derivation: the source narrowed by `keep`, rows by node and edge kind, groups, degrees, diff marks.
 * The badge is the checked rows' sums; the totals are cardCounts of the view's set.
 */
export function bandCanvas(s: BandCanvasSpec): AtlasCanvas {
  const src = s.source ?? sourceOf(s.set, s.ctx);
  const keep = s.keep ?? (() => true);
  const narrowed = src.nodes.filter(keep);
  const nodeCount = new Map<string, number>();
  for (const n of narrowed) bump(nodeCount, n.kind);
  const nodeRows = rowsOf(nodeCount, s.kindOrder, s.url.hide);
  const groupIds = new Set(s.groups.map((g) => g.id));
  let notPlaced = 0;
  const inView: AtlasNode[] = [];
  const groupOf = new Map<string, string>();
  for (const n of narrowed) {
    if (s.url.hide.includes(n.kind)) continue;
    const g = s.groupOf(n);
    if (g === null || !groupIds.has(g)) {
      notPlaced++;
      continue;
    }
    groupOf.set(n.ref, g);
    inView.push(n);
  }
  const refs = new Set(inView.map((n) => n.ref));
  const edgeCount = new Map<string, number>();
  const edgesInView: AtlasEdge[] = [];
  const seen = new Set<string>();
  for (const e of src.edges) {
    if (!refs.has(e.from) || !refs.has(e.to)) continue;
    if (seen.has(e.id)) {
      notPlaced++;
      continue;
    }
    seen.add(e.id);
    bump(edgeCount, e.kind);
    if (!s.url.hideEdges.includes(e.kind)) edgesInView.push(e);
  }
  const edgeRows = rowsOf(edgeCount, atlasEdgeKinds, s.url.hideEdges);
  const degree = new Map<string, number>();
  for (const e of edgesInView) {
    bump(degree, e.from);
    if (e.to !== e.from) bump(degree, e.to);
  }
  const marks = s.ctx.diff;
  const byRef = new Map<string, AtlasNode>();
  const idOf = new Map<string, string>();
  const notes = new Map<string, NodeNote>();
  const nodes: BandNodeIn[] = inView.map((n) => {
    const id = bandId(n.ref);
    byRef.set(id, n);
    idOf.set(n.ref, id);
    const note = s.notes?.(n) ?? null;
    if (note !== null) notes.set(id, note);
    const flag = s.flag?.(n) ?? 0;
    const diff = marks?.nodeMarks.get(n.ref);
    const planned = s.planned ? s.planned(n) : n.planned;
    return { id, group: groupOf.get(n.ref) as string, type: n.kind, name: s.name ? s.name(n) : n.label, degree: degree.get(n.ref) ?? 0, ...(flag > 0 ? { flag } : {}), ...(planned ? { planned: true } : {}), ...(diff ? { diff } : {}) };
  });
  const edges: BandEdgeIn[] = edgesInView.map((e) => {
    const diff = marks?.edgeMarks.get(e.id);
    const quiet = e.quiet || (s.quiet?.(e) ?? false);
    return { id: e.id, from: bandId(e.from), to: bandId(e.to), type: e.kind, origin: edgeOriginOf(e.origin), ...(e.planned ? { planned: true } : {}), ...(quiet ? { quiet: true } : {}), ...(diff ? { diff } : {}) };
  });
  const used = new Set(nodes.map((n) => n.group));
  const groups: BandGroupIn[] = [];
  const order = new Map<number, number>();
  for (const g of s.groups) {
    if (!used.has(g.id)) continue;
    const o = order.get(g.band) ?? 0;
    order.set(g.band, o + 1);
    groups.push({ id: g.id, band: g.band, order: o, title: g.title, type: g.type ?? "group", ...(g.planned ? { planned: true } : {}) });
  }
  // bands numbered from 0 without holes, in the spec's order
  const bands = [...new Set(groups.map((g) => g.band))].sort((a, b) => a - b);
  for (const g of groups) g.band = bands.indexOf(g.band);
  const kinds = [...new Set([...s.kindOrder, ...inView.map((n) => n.kind).sort(byCodeUnit)])];
  const input: BandLayoutInput = {
    axis: s.axis,
    groups,
    nodes,
    edges,
    typeOrder: kinds,
    edgeTypeOrder: [...new Set([...atlasEdgeKinds, ...edges.map((e) => e.type).sort(byCodeUnit)])],
    viewport: s.ctx.viewport,
    zoom: s.url.zoom,
    edgeCap: atlasLineCap,
    rank: marks ? "diff-first" : "default",
    ...(s.wrap !== undefined ? { wrap: s.wrap } : {}),
    ...(s.widths !== undefined ? { widths: s.widths } : {}),
    ...(s.split !== undefined ? { split: s.split } : {}),
    ...(s.metrics !== undefined ? { metrics: s.metrics } : {}),
    align: "centre",
    titles: "border",
    stackMin: 2,
    // the label zone is fixed: a plate with no free place is dropped and counted in the cap line's tooltip
    zone: "fixed",
  };
  return {
    input,
    nodeRows,
    edgeRows,
    chips: s.chips ?? [],
    byRef,
    idOf,
    notPlaced,
    badge: { nodes: checkedSum(nodeRows) - countUnplaced(narrowed, s, groupIds), edges: checkedSum(edgeRows) },
    extra: { groups: groups.length, ...(s.extra ? s.extra(inView) : {}) },
    totals: cardCounts(s.view, s.set),
    notes,
    filters: s.filters ?? {},
    view: s.view,
  };
}
/** Nodes of checked kinds the derivation could not place: out of the badge, as out of the layout (and said by `notPlaced`). */
function countUnplaced(narrowed: readonly AtlasNode[], s: BandCanvasSpec, groupIds: ReadonlySet<string>): number {
  let n = 0;
  for (const x of narrowed) {
    if (s.url.hide.includes(x.kind)) continue;
    const g = s.groupOf(x);
    if (g === null || !groupIds.has(g)) n++;
  }
  return n;
}

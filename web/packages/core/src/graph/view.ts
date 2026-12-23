import { byCodeUnit } from "../layout/geometry";
import type { GraphLayoutInput, GraphMode, LayoutEdgeIn, LayoutMetrics, LayoutNodeIn, ZoomLevel } from "../layout/types";
import { edgeOriginOf, edgeTypeOf, edgeTypes, nodeTypeOf, nodeTypes, type EdgeType, type NodeType } from "./vocab";

export interface WalkNode {
  ref: string;
  kind: string;
  key: string;
  label: string;
  work: boolean;
  unresolved: boolean;
  fact?: { stale: boolean; retired: boolean; staleReason: string | null } | null;
  task?: { code: string; title: string; status: string; project: string; colourSlot: number | null } | null;
}
export interface WalkEdge {
  id: string;
  from: string;
  to: string;
  kind: string;
  origin: string;
  sourcePath: string | null;
  confidence: number;
  work: boolean;
}
export interface WalkData {
  focus: string;
  mode: "neighbourhood" | "impact";
  depth: number;
  nodes: WalkNode[];
  edges: WalkEdge[];
  rules: { kind: string; direction: "BOTH" | "OUT" | "IN" }[];
  nodesCapped: boolean;
  edgesTotal: number;
  edgesCapped: boolean;
}
export interface GraphFilter {
  hiddenNodeTypes: ReadonlySet<NodeType>;
  hiddenEdgeTypes: ReadonlySet<EdgeType>;
  freshness: boolean;
}
export interface FilterRow<T> {
  type: T;
  count: number;
  checked: boolean;
  disabled?: boolean;
}
/** The view the engine lays out. `badge` = the checked rows' sums = what `layoutGraph` counts. */
export interface DerivedView {
  nodes: LayoutNodeIn[];
  edges: LayoutEdgeIn[];
  nodeRows: FilterRow<NodeType>[];
  edgeRows: FilterRow<EdgeType>[];
  badge: { nodes: number; edges: number };
  staleInView: number;
  unreachable: number;
  byRef: ReadonlyMap<string, WalkNode>;
  mode: GraphMode;
  focus: string;
  target?: string;
}

/** Edges drawn one by one (D160). */
export const graphEdgeCap = 200;
/** The deepest walk the engine's columns hold per mode. */
export const maxDepth: Readonly<Record<"neighbourhood" | "impact", number>> = { neighbourhood: 3, impact: 4 };

/** Edge ids compare as numbers (the server's ids are integers); a non-numeric id sorts after them by code unit. */
export function compareEdgeIds(a: string, b: string): number {
  const na = /^\d+$/.test(a);
  const nb = /^\d+$/.test(b);
  if (na && nb) {
    const x = a.replace(/^0+(?=\d)/, "");
    const y = b.replace(/^0+(?=\d)/, "");
    return x.length - y.length || byCodeUnit(x, y) || byCodeUnit(a, b);
  }
  if (na !== nb) return na ? -1 : 1;
  return byCodeUnit(a, b);
}

interface Reached {
  hop: number;
  via: string | null;
  edge: WalkEdge | null;
  side: -1 | 0 | 1;
}

/**
 * BFS from the focus to `depth` over edge kinds with a rule, in the rule's direction. A node's `via` is the smallest
 * (predecessor ref, edge id) of its level; its side is its hop-1 ancestor's.
 */
function reach(walk: WalkData, refs: ReadonlySet<string>, hidden: ReadonlySet<EdgeType>, depth: number): Map<string, Reached> {
  const direction = new Map<string, "BOTH" | "OUT" | "IN">();
  for (const r of walk.rules) direction.set(r.kind, r.direction);
  const steps = new Map<string, { to: string; e: WalkEdge }[]>();
  const add = (from: string, to: string, e: WalkEdge) => {
    const list = steps.get(from);
    if (list) list.push({ to, e });
    else steps.set(from, [{ to, e }]);
  };
  for (const e of walk.edges) {
    if (e.from === e.to || !refs.has(e.from) || !refs.has(e.to) || hidden.has(edgeTypeOf(e.kind))) continue;
    const d = direction.get(e.kind);
    if (d === undefined) continue;
    if (d !== "IN") add(e.from, e.to, e);
    if (d !== "OUT") add(e.to, e.from, e);
  }
  const out = new Map<string, Reached>([[walk.focus, { hop: 0, via: null, edge: null, side: 0 }]]);
  let frontier = [walk.focus];
  for (let hop = 1; hop <= depth && frontier.length > 0; hop++) {
    const best = new Map<string, { via: string; e: WalkEdge }>();
    for (const u of frontier)
      for (const s of steps.get(u) ?? []) {
        if (out.has(s.to)) continue;
        const b = best.get(s.to);
        if (!b || byCodeUnit(u, b.via) < 0 || (u === b.via && compareEdgeIds(s.e.id, b.e.id) < 0)) best.set(s.to, { via: u, e: s.e });
      }
    const next = [...best.keys()].sort(byCodeUnit);
    for (const v of next) {
      const b = best.get(v) as { via: string; e: WalkEdge };
      const side = hop === 1 ? (b.e.to === walk.focus ? -1 : 1) : (out.get(b.via) as Reached).side;
      out.set(v, { hop, via: b.via, edge: b.e, side });
    }
    frontier = next;
  }
  return out;
}

const typeOf = (n: WalkNode): NodeType => nodeTypeOf(n.kind, n.unresolved);

/** A walk edge as the engine takes it: its display type and its origin's label icon. */
export function viewEdge(e: WalkEdge, extra: Partial<LayoutEdgeIn> = {}): LayoutEdgeIn {
  return { id: e.id, from: e.from, to: e.to, type: edgeTypeOf(e.kind), origin: edgeOriginOf(e.origin), ...extra };
}

/** Degrees, rows and the badge from a finished node and edge list (shared with `pathView`). */
export function finishView(
  o: { nodes: LayoutNodeIn[]; edges: LayoutEdgeIn[]; byRef: ReadonlyMap<string, WalkNode>; mode: GraphMode; focus: string; target?: string },
  rows: { nodeCount: ReadonlyMap<NodeType, number>; edgeCount: ReadonlyMap<EdgeType, number>; nodeChecked: (t: NodeType) => boolean; edgeChecked: (t: EdgeType) => boolean; disabled: boolean | ((t: NodeType) => boolean) },
  unreachable: number,
): DerivedView {
  const degree = new Map<string, number>();
  for (const e of o.edges) {
    degree.set(e.from, (degree.get(e.from) ?? 0) + 1);
    if (e.to !== e.from) degree.set(e.to, (degree.get(e.to) ?? 0) + 1);
  }
  const nodes = o.nodes.map((n) => ({ ...n, degree: degree.get(n.id) ?? 0 }));
  const row = <T>(t: T, count: number, checked: boolean, disabled: boolean): FilterRow<T> => ({ type: t, count, checked, ...(disabled ? { disabled: true } : {}) });
  const off = rows.disabled;
  const nodeRows = nodeTypes.map((t) => row(t, rows.nodeCount.get(t) ?? 0, rows.nodeChecked(t), typeof off === "boolean" ? off : off(t)));
  const edgeRows = edgeTypes.map((t) => row(t, rows.edgeCount.get(t) ?? 0, rows.edgeChecked(t), off === true));
  const sum = (rs: FilterRow<unknown>[]) => rs.reduce((s, r) => (r.checked ? s + r.count : s), 0);
  let staleInView = 0;
  for (const n of nodes) if (o.byRef.get(n.id)?.fact?.stale) staleInView++;
  return {
    nodes,
    edges: o.edges,
    nodeRows,
    edgeRows,
    badge: { nodes: sum(nodeRows), edges: sum(edgeRows) },
    staleInView,
    unreachable,
    byRef: o.byRef,
    mode: o.mode,
    focus: o.focus,
    ...(o.target !== undefined ? { target: o.target } : {}),
  };
}

const bump = <K>(m: Map<K, number>, k: K) => m.set(k, (m.get(k) ?? 0) + 1);

/**
 * Places every node reached over unhidden edge types (column = side x hops, Impact = hops); nodes reachable only through
 * hidden types count as `unreachable`. The node-type filter then removes nodes but keeps columns; the focus is never
 * removed.
 */
export function deriveView(walk: WalkData, filter: GraphFilter): DerivedView {
  const sorted = [...walk.nodes].sort((a, b) => byCodeUnit(a.ref, b.ref));
  const byRef = new Map<string, WalkNode>();
  for (const n of sorted) if (!byRef.has(n.ref)) byRef.set(n.ref, n);
  const focusNode = byRef.get(walk.focus);
  if (!focusNode) throw new RangeError(`deriveView: the focus ${walk.focus} is not a walk node`);
  const refs = new Set(byRef.keys());
  const depth = Math.max(0, Math.min(Math.floor(walk.depth), maxDepth[walk.mode]));
  const reached = reach(walk, refs, filter.hiddenEdgeTypes, depth);
  const reachedAll = filter.hiddenEdgeTypes.size > 0 ? reach(walk, refs, new Set(), depth) : reached;
  let unreachable = 0;
  for (const r of reachedAll.keys()) if (!reached.has(r)) unreachable++;

  const focusType = typeOf(focusNode);
  const nodeChecked = (t: NodeType) => t === focusType || !filter.hiddenNodeTypes.has(t);
  const nodeCount = new Map<NodeType, number>();
  const nodes: LayoutNodeIn[] = [];
  for (const [ref, r] of [...reached].sort((a, b) => byCodeUnit(a[0], b[0]))) {
    const n = byRef.get(ref) as WalkNode;
    const type = typeOf(n);
    bump(nodeCount, type);
    if (!nodeChecked(type)) continue;
    nodes.push({
      id: ref,
      type,
      name: n.label,
      column: walk.mode === "impact" ? r.hop : r.side * r.hop,
      via: r.via,
      viaType: r.edge ? edgeTypeOf(r.edge.kind) : null,
      degree: 0,
    });
  }
  const inView = new Set(nodes.map((n) => n.id));
  const edgeCount = new Map<EdgeType, number>();
  const edges: LayoutEdgeIn[] = [];
  const seen = new Set<string>();
  for (const e of [...walk.edges].sort((a, b) => compareEdgeIds(a.id, b.id))) {
    if (seen.has(e.id) || !inView.has(e.from) || !inView.has(e.to)) continue;
    seen.add(e.id);
    const type = edgeTypeOf(e.kind);
    bump(edgeCount, type);
    if (!filter.hiddenEdgeTypes.has(type)) edges.push(viewEdge(e));
  }
  return finishView({ nodes, edges, byRef, mode: walk.mode, focus: walk.focus }, { nodeCount, edgeCount, nodeChecked, edgeChecked: (t) => !filter.hiddenEdgeTypes.has(t), disabled: (t) => t === focusType }, unreachable);
}

/** The whole `layoutGraph` input of a view: filter order for node types, the design's order for edge types, cap 200. */
export function layoutInputOf(v: DerivedView, o: { viewport: { width: number; height: number }; zoom: ZoomLevel; openPiles: Readonly<Record<string, number>>; edgeCap?: number; metrics?: Partial<LayoutMetrics> }): GraphLayoutInput {
  return {
    mode: v.mode,
    focus: v.focus,
    ...(v.target !== undefined ? { target: v.target } : {}),
    nodes: v.nodes,
    edges: v.edges,
    typeOrder: nodeTypes,
    edgeTypeOrder: edgeTypes,
    viewport: o.viewport,
    zoom: o.zoom,
    openPiles: o.openPiles,
    edgeCap: o.edgeCap ?? graphEdgeCap,
    ...(o.metrics ? { metrics: o.metrics } : {}),
  };
}

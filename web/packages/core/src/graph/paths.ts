import type { LayoutEdgeIn, LayoutNodeIn } from "../layout/types";
import { finishView, viewEdge, type DerivedView, type WalkEdge, type WalkNode } from "./view";
import { edgeTypeOf, nodeTypeOf, type EdgeType, type NodeType } from "./vocab";

/**
 * The server's `graphPaths`: `edges[i]` joins `nodes[i]` and `nodes[i + 1]`; `others` are edges no path uses (counted as
 * offPath).
 */
export interface PathsData {
  from: WalkNode;
  to: WalkNode;
  paths: { nodes: WalkNode[]; edges: WalkEdge[] }[];
  others: WalkEdge[];
  maxSteps: number;
}

const bump = <K>(m: Map<K, number>, k: K) => m.set(k, (m.get(k) ?? 0) + 1);

/**
 * Path mode: `from` in the first column, `to` in the last, path k's middle nodes on row k (path 1 straight). Filters do
 * not apply; `chosen` only changes tones (`selectLayout`).
 */
export function pathView(p: PathsData, chosen: 0 | 1 | 2): DerivedView {
  void chosen;
  const last = Math.max(1, ...p.paths.map((x) => x.edges.length));
  const byRef = new Map<string, WalkNode>();
  const nodes: LayoutNodeIn[] = [];
  const place = (n: WalkNode, column: number, row: number, via: string | null, viaType: string | null) => {
    if (byRef.has(n.ref)) return;
    byRef.set(n.ref, n);
    nodes.push({ id: n.ref, type: nodeTypeOf(n.kind, n.unresolved), name: n.label, column, row, via, viaType, degree: 0 });
  };
  place(p.from, 0, 0, null, null);
  place(p.to, last, 0, null, null);
  p.paths.slice(0, 3).forEach((path, k) => {
    for (let i = 1; i + 1 < path.nodes.length; i++) {
      const step = path.edges[i - 1];
      place(path.nodes[i] as WalkNode, i, k, (path.nodes[i - 1] as WalkNode).ref, step ? edgeTypeOf(step.kind) : null);
    }
  });
  const edges: LayoutEdgeIn[] = [];
  const used = new Set<string>();
  const take = (e: WalkEdge, extra: Partial<LayoutEdgeIn>) => {
    if (used.has(e.id) || !byRef.has(e.from) || !byRef.has(e.to)) return;
    used.add(e.id);
    edges.push(viewEdge(e, extra));
  };
  p.paths.slice(0, 3).forEach((path, k) => {
    for (const e of path.edges) take(e, { onPath: k as 0 | 1 | 2 });
  });
  for (const e of p.others) take(e, {});
  const nodeCount = new Map<NodeType, number>();
  for (const n of nodes) bump(nodeCount, n.type as NodeType);
  const edgeCount = new Map<EdgeType, number>();
  for (const e of edges) bump(edgeCount, e.type as EdgeType);
  return finishView({ nodes, edges, byRef, mode: "path", focus: p.from.ref, target: p.to.ref }, { nodeCount, edgeCount, nodeChecked: () => true, edgeChecked: () => true, disabled: true }, 0);
}

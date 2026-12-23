import type { GraphLayout, GraphMode, ZoomLevel } from "../layout/types";

/** The walk's caps on the server: nodes, and edges among them. */
export const walkNodeCap = 1000;
export const walkEdgeCap = 4000;

/** `GraphWalk.nodesCapped/edgesCapped/edgesTotal`. */
export interface ServerCaps {
  nodesCapped: boolean;
  edgesCapped: boolean;
  edgesTotal: number;
}
export interface FooterPart {
  key: string;
  args: Record<string, number | string>;
}

/** Every key `graphFooter` can return; each needs a catalogue string. */
export const graphFooterKeys: readonly string[] = [
  "graph.footer.nodes",
  "graph.footer.nodesInPiles",
  "graph.footer.edges",
  "graph.footer.drawn",
  "graph.footer.heldAcross",
  "graph.footer.cap",
  "graph.footer.offPath",
  "graph.footer.level.middle",
  "graph.footer.level.far",
  "graph.footer.walkCapped",
  "graph.footer.edgesCapped",
  "graph.footer.unreachable",
];

const whole = (n: number) => Math.max(0, Math.floor(n));

/** The footer reads the layout's counts and its placed nodes (closed piles are boxes; an opened pile shows its members). */
export type FooterLayout = Pick<GraphLayout, "counts" | "nodes">;

/** Boxes drawn for nodes: drawn nodes and closed piles; an opened pile counts as the members it shows, and no stack
 * ("+N more" or a level's stack) counts - the same rule at every level. */
const drawnOf = (l: FooterLayout) => l.counts.nodes.drawn + l.nodes.filter((n) => n.kind === "pile").length;

/**
 * Footer message keys in order. Every number is the layout's or the server's; shown counts are clamped to totals, and
 * `footerMismatch` names what a clamp hides.
 */
export function graphFooter(l: FooterLayout, level: ZoomLevel, mode: GraphMode, server: ServerCaps, unreachable: number): FooterPart[] {
  const out: FooterPart[] = [];
  const n = l.counts.nodes;
  const e = l.counts.edges;
  const total = whole(e.total);
  out.push(n.piles > 0 ? { key: "graph.footer.nodesInPiles", args: { count: whole(n.total), piles: whole(n.piles) } } : { key: "graph.footer.nodes", args: { count: whole(n.total) } });
  out.push({ key: "graph.footer.edges", args: { count: total } });
  if (n.piled + n.stacked > 0) out.push({ key: "graph.footer.drawn", args: { count: whole(drawnOf(l)) } });
  if (e.held.jump > 0) out.push({ key: "graph.footer.heldAcross", args: { count: whole(e.held.jump) } });
  if (e.held.cap > 0) out.push({ key: "graph.footer.cap", args: { shown: Math.min(whole(e.drawn + e.aggregated), total), total } });
  if (mode === "path" && e.held.offPath > 0) out.push({ key: "graph.footer.offPath", args: { count: whole(e.held.offPath) } });
  if (level !== "near" && mode !== "path") out.push({ key: `graph.footer.level.${level}`, args: {} });
  if (server.nodesCapped) out.push({ key: "graph.footer.walkCapped", args: { count: walkNodeCap } });
  if (server.edgesCapped) out.push({ key: "graph.footer.edgesCapped", args: { shown: walkEdgeCap, total: Math.max(whole(server.edgesTotal), walkEdgeCap) } });
  if (unreachable > 0) out.push({ key: "graph.footer.unreachable", args: { count: whole(unreachable) } });
  return out;
}

/** The first disagreement the footer's clamps would hide, or null. */
export function footerMismatch(l: FooterLayout, server: ServerCaps, walkEdges?: number): string | null {
  const n = l.counts.nodes;
  const e = l.counts.edges;
  const h = e.held;
  if (n.drawn + n.piled + n.stacked !== n.total) return `nodes: drawn ${n.drawn} + piled ${n.piled} + stacked ${n.stacked} != total ${n.total}`;
  const placed = l.nodes.filter((x) => x.kind === "node").length;
  if (placed !== n.drawn) return `nodes: ${placed} placed nodes != drawn ${n.drawn}`;
  const buckets = e.drawn + e.aggregated + h.jump + h.inside + h.cap + h.offPath + h.quiet;
  if (buckets !== e.total) return `edges: buckets ${buckets} != total ${e.total}`;
  if (e.drawn + e.aggregated > e.total) return `edges: shown ${e.drawn + e.aggregated} > total ${e.total}`;
  if (server.edgesCapped && server.edgesTotal < walkEdgeCap) return `server: edges capped with ${server.edgesTotal} edges in all (< ${walkEdgeCap})`;
  if (walkEdges !== undefined && server.edgesTotal < walkEdges) return `server: edgesTotal ${server.edgesTotal} < ${walkEdges} edges returned`;
  return null;
}

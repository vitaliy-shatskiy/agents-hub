import { atlasSetOf, type AtlasSet, type AtlasViewId, type RawAtlasEdge, type RawAtlasNode, type RawAttrRow } from "../views";

/** A raw node from its ref ("kind:key"); label = key. */
export function rawNode(ref: string, o: Partial<RawAtlasNode> = {}): RawAtlasNode {
  const i = ref.indexOf(":");
  const key = ref.slice(i + 1);
  return { ref, kind: ref.slice(0, i), key, label: key, work: false, unresolved: false, attrs: [], sourcePath: null, line: null, projectKeys: [], ...o };
}
export function rawEdge(id: string, from: string, kind: string, to: string, o: Partial<RawAtlasEdge> = {}): RawAtlasEdge {
  return { id, from, to, kind, origin: "parser:test", sourcePath: "src.md", line: null, attrs: null, work: false, ...o };
}
/** An attribute row; an object is stored as `JSON.stringify` writes it. */
export function row(origin: string, json: string | Record<string, unknown>, sourcePath = "src.md", line: number | null = null): RawAttrRow {
  return { origin, sourcePath, line, json: typeof json === "string" ? json : JSON.stringify(json) };
}
export function setOf(view: AtlasViewId, nodes: RawAtlasNode[], edges: RawAtlasEdge[] = [], o: { asOf?: string; capped?: boolean } = {}): AtlasSet {
  const capped = o.capped === true;
  return atlasSetOf(view, { nodes, edges, server: { nodesCapped: capped, edgesCapped: false, edgesTotal: edges.length }, generation: null, asOf: o.asOf ?? null });
}

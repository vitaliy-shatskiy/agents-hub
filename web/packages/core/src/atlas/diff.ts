import { byCodeUnit } from "../layout/geometry";
import type { DiffMark } from "../layout/types";
import { overlayOrigin, probeOrigin, type AtlasEdge, type AtlasNode, type AtlasSet } from "./views";

/**
 * Counts and marks between two moments of one view, and their union (D170, D175). `changed` edges are counted too, so
 * the numbers equal the sizes of the mark maps.
 */
export interface AtlasDiff {
  nodes: { added: number; removed: number; changed: number };
  edges: { added: number; removed: number; changed: number };
  nodeMarks: ReadonlyMap<string, DiffMark>; // by node ref
  edgeMarks: ReadonlyMap<string, DiffMark>; // by the union's edge id
  union: AtlasSet;
}

/** JSON with object keys in code-unit order, so two equal values print alike whatever order their keys came in. */
export function canonicalJson(v: unknown): string {
  if (Array.isArray(v)) return `[${v.map(canonicalJson).join(",")}]`;
  if (typeof v === "object" && v !== null)
    return `{${Object.keys(v)
      .sort(byCodeUnit)
      .map((k) => `${JSON.stringify(k)}:${canonicalJson((v as Record<string, unknown>)[k])}`)
      .join(",")}}`;
  return JSON.stringify(v) ?? "null";
}

/**
 * What may mark a node changed: label, resolution and attribute rows, without overlay rows (D175), the probe's
 * `observedAt` (D174) and line numbers (D166).
 */
function nodeFace(n: AtlasNode): string {
  const rows = n.attrRows
    .filter((r) => r.origin !== overlayOrigin)
    .map((r) => {
      let value: unknown = r.value ?? r.json;
      if (r.value !== null && r.origin === probeOrigin) {
        const { observedAt: _, ...rest } = r.value;
        value = rest;
      }
      if (r.value !== null && n.kind === "component" && Array.isArray(r.value.methods)) {
        const methods = (r.value.methods as unknown[]).map((m) => {
          if (typeof m !== "object" || m === null || Array.isArray(m)) return m;
          const { line: _, ...rest } = m as Record<string, unknown>;
          return rest;
        });
        value = { ...(value as Record<string, unknown>), methods };
      }
      return `${r.origin}\u0000${r.sourcePath}\u0000${canonicalJson(value)}`;
    })
    .sort(byCodeUnit);
  return canonicalJson([n.label, n.unresolved, rows]);
}

/** An edge's identity is its origin, source, ends and kind, so a re-added row is the same edge. */
const edgeKey = (e: AtlasEdge) => [e.origin, e.sourcePath ?? "", e.from, e.kind, e.to].join("\u0000");
/** What of an edge may mark it changed: its attributes; its line never (D166). */
const edgeFace = (e: AtlasEdge) => canonicalJson(e.attrs);

/**
 * Removed items stay in the union with their old data (a reused edge id becomes `then:<id>`). Two different views are
 * refused.
 */
export function diffSets(then: AtlasSet, now: AtlasSet): AtlasDiff {
  if (then.view !== now.view) throw new RangeError(`diffSets: ${then.view} against ${now.view}`);
  const nodeMarks = new Map<string, DiffMark>();
  const edgeMarks = new Map<string, DiffMark>();
  const nodes = { added: 0, removed: 0, changed: 0 };
  const edges = { added: 0, removed: 0, changed: 0 };

  const thenNodes = new Map(then.nodes.map((n) => [n.ref, n]));
  const nowRefs = new Set(now.nodes.map((n) => n.ref));
  const unionNodes: AtlasNode[] = [];
  const seen = new Set<string>();
  for (const n of now.nodes) {
    if (seen.has(n.ref)) continue;
    seen.add(n.ref);
    unionNodes.push(n);
    const old = thenNodes.get(n.ref);
    if (old === undefined) {
      nodeMarks.set(n.ref, "added");
      nodes.added++;
    } else if (nodeFace(old) !== nodeFace(n)) {
      nodeMarks.set(n.ref, "changed");
      nodes.changed++;
    }
  }
  for (const n of then.nodes) {
    if (nowRefs.has(n.ref) || seen.has(n.ref)) continue;
    seen.add(n.ref);
    unionNodes.push(n);
    nodeMarks.set(n.ref, "removed");
    nodes.removed++;
  }

  const thenEdges = new Map<string, AtlasEdge>();
  for (const e of then.edges) if (!thenEdges.has(edgeKey(e))) thenEdges.set(edgeKey(e), e);
  const nowKeys = new Set<string>();
  const unionEdges: AtlasEdge[] = [];
  for (const e of now.edges) {
    const k = edgeKey(e);
    if (nowKeys.has(k)) continue;
    nowKeys.add(k);
    unionEdges.push(e);
    const old = thenEdges.get(k);
    if (old === undefined) {
      edgeMarks.set(e.id, "added");
      edges.added++;
    } else if (edgeFace(old) !== edgeFace(e)) {
      edgeMarks.set(e.id, "changed");
      edges.changed++;
    }
  }
  const liveIds = new Set(now.edges.map((e) => e.id));
  for (const [k, e] of thenEdges) {
    if (nowKeys.has(k)) continue;
    const id = liveIds.has(e.id) ? `then:${e.id}` : e.id;
    unionEdges.push(id === e.id ? e : { ...e, id });
    edgeMarks.set(id, "removed");
    edges.removed++;
  }
  return { nodes, edges, nodeMarks, edgeMarks, union: { ...now, nodes: unionNodes, edges: unionEdges } };
}

import type { ServerCaps } from "../graph/footer";
import { atlasKindFace, kindFaceOf } from "../graph/vocab";
import { byCodeUnit } from "../layout/geometry";
import { containerAttrs, mergeAttrs, parseJsonObject } from "./attrs";
import type { AtlasKey } from "./plural";
import type { IconName } from "../icons";

/** The eight views (D101). */
export type AtlasViewId = "landscape" | "project" | "dynamic" | "deployment" | "data-model" | "matrix" | "decisions" | "hooks";
export interface AtlasViewInfo {
  id: AtlasViewId;
  icon: IconName;
  titleKey: AtlasKey;
  questionKey: AtlasKey;
  jump: string; // the second key of `G` then <jump>
  canvas: "bands" | "tables" | "matrix" | "sequence";
}
export const atlasViews: readonly AtlasViewInfo[] = [
  { id: "landscape", icon: "services", titleKey: "atlas.view.landscape.title", questionKey: "atlas.view.landscape.question", jump: "L", canvas: "bands" },
  { id: "project", icon: "project", titleKey: "atlas.view.project.title", questionKey: "atlas.view.project.question", jump: "P", canvas: "bands" },
  { id: "dynamic", icon: "activity", titleKey: "atlas.view.dynamic.title", questionKey: "atlas.view.dynamic.question", jump: "D", canvas: "sequence" },
  { id: "deployment", icon: "cloud", titleKey: "atlas.view.deployment.title", questionKey: "atlas.view.deployment.question", jump: "Y", canvas: "bands" },
  { id: "data-model", icon: "table", titleKey: "atlas.view.data-model.title", questionKey: "atlas.view.data-model.question", jump: "M", canvas: "tables" },
  { id: "matrix", icon: "curly-brackets", titleKey: "atlas.view.matrix.title", questionKey: "atlas.view.matrix.question", jump: "X", canvas: "matrix" },
  { id: "decisions", icon: "flag", titleKey: "atlas.view.decisions.title", questionKey: "atlas.view.decisions.question", jump: "C", canvas: "bands" },
  { id: "hooks", icon: "pipeline", titleKey: "atlas.view.hooks.title", questionKey: "atlas.view.hooks.question", jump: "H", canvas: "bands" },
];
export const atlasViewIds: readonly AtlasViewId[] = atlasViews.map((v) => v.id);

/** The commit overlay (D175): not part of the map, ignored by `diffSets`. */
export const overlayOrigin = "parser:overlay-commits";
/** The deployment probe (D174): its `observedAt` is never a change. */
export const probeOrigin = "parser:deploy-probe";

const P = (n: string) => `parser:${n}`;
const harness = [P("settings-hooks"), P("hook-callees"), P("skills"), P("agents"), P("rules"), P("mcp-config"), P("claude-md"), P("hook-wiring"), P("configs")];
/** Origins each view reads, in attribute merge order; unlisted origins come after, the overlay last. */
export const viewOrigins: Readonly<Record<AtlasViewId, readonly string[]>> = {
  landscape: harness,
  project: [P("c4"), P("planned"), P("slnx"), P("csproj"), P("proto"), P("cli-verbs"), P("hook-verbs")],
  dynamic: [P("scenarios")],
  // the probe first: it carries the observed half and the verdict
  deployment: [probeOrigin, P("deploy-script")],
  "data-model": [P("ef-model")],
  matrix: [P("csproj")],
  decisions: [P("decision-citations")],
  hooks: [P("settings-hooks"), P("rules")],
};

/** One attribute row as the server keeps it (one per origin and source file): `json` is the stored canonical JSON text; `value` its
 * object, null when the text is no JSON object. */
export interface AtlasAttrRow {
  origin: string;
  sourcePath: string;
  line: number | null;
  json: string;
  value: Readonly<Record<string, unknown>> | null;
}
export interface AtlasNode {
  ref: string;
  kind: string;
  key: string;
  label: string;
  work: boolean;
  unresolved: boolean;
  attrs: Readonly<Record<string, unknown>>; // the origins' objects merged by mergeAttrs
  byOrigin: Readonly<Record<string, Readonly<Record<string, unknown>>>>;
  attrRows: readonly AtlasAttrRow[]; // the server's rows as stored: what cardCounts and diffSets read
  planned: boolean;
  source: { path: string; line: number | null } | null;
  projectKeys: readonly string[];
  sourceChanged: { path: string; at: string } | null;
  offSwitch: string | null; // the config key of the switched-off feature of the node's module
}
export interface AtlasEdge {
  id: string;
  from: string;
  to: string;
  kind: string;
  origin: string;
  sourcePath: string | null;
  line: number | null;
  work: boolean;
  attrs: Readonly<Record<string, unknown>>;
  attrsJson: string | null;
  planned: boolean;
  quiet: boolean;
}
export interface AtlasSet {
  view: AtlasViewId;
  nodes: readonly AtlasNode[];
  edges: readonly AtlasEdge[];
  server: ServerCaps;
  generation: { id: string; at: string } | null;
  asOf: string | null;
  attrsCapped: boolean; // the server cut the attributes at 8 MiB (C# AtlasSet.AttrsCapped): the inspector reads one node's through atlasNode
}

/** The set as GraphQL returns it (the shape of `atlas-cafe-set.json`). */
export interface RawAttrRow {
  origin: string;
  sourcePath: string;
  line?: number | null;
  json: string | Readonly<Record<string, unknown>>;
}
export interface RawAtlasNode {
  ref: string;
  kind: string;
  key: string;
  label: string;
  work: boolean;
  unresolved: boolean;
  attrs: readonly RawAttrRow[];
  sourcePath: string | null;
  line: number | null;
  projectKeys: readonly string[];
  sourceChanged?: { path: string; at: string } | null;
  offSwitch?: string | null;
}
export interface RawAtlasEdge {
  id: string;
  from: string;
  to: string;
  kind: string;
  origin: string;
  sourcePath: string | null;
  line: number | null;
  attrs: string | Readonly<Record<string, unknown>> | null;
  work: boolean;
}
export interface RawAtlasSet {
  nodes: readonly RawAtlasNode[];
  edges: readonly RawAtlasEdge[];
  server: ServerCaps;
  generation?: { id: string; at: string } | null;
  asOf?: string | null;
  attrsCapped?: boolean;
}

/** A server view name (`DataModel`, `DATA_MODEL`, `data-model`) as its id; null for an unknown one. */
export function atlasViewOf(name: string): AtlasViewId | null {
  const flat = name.replace(/[-_]/g, "").toLowerCase();
  return atlasViewIds.find((v) => v.replace("-", "") === flat) ?? null;
}

/** The merge order of a node's origins: the view's, then the rest by code unit, the overlay last. */
export function originOrder(view: AtlasViewId, origins: Iterable<string>): string[] {
  const listed = viewOrigins[view];
  const rest = [...new Set(origins)].filter((o) => !listed.includes(o) && o !== overlayOrigin).sort(byCodeUnit);
  return [...listed, ...rest, overlayOrigin];
}

const textOf = (json: string | Readonly<Record<string, unknown>>): string => (typeof json === "string" ? json : JSON.stringify(json));

/**
 * Package overrides arrive one row per project file: an origin's rows are joined, once per project; a malformed list is
 * left for the reader to refuse.
 */
function joinOverrides(have: unknown, more: readonly unknown[]): unknown {
  if (have !== undefined && !Array.isArray(have)) return have;
  const out = [...((have as unknown[] | undefined) ?? [])];
  const projects = new Set(out.map((o) => (typeof o === "object" && o !== null ? (o as { project?: unknown }).project : undefined)));
  for (const o of more) {
    const p = typeof o === "object" && o !== null ? (o as { project?: unknown }).project : undefined;
    if (p !== undefined && projects.has(p)) continue;
    projects.add(p);
    out.push(o);
  }
  return out;
}

/** The server's set as the model reads it: rows kept as stored, merged per origin (rows of one origin by source path, the first wins;
 * `overrides` lists join across them, `joinOverrides`),
 * planned from a row's `planned: true` or an off feature switch, edge attrs parsed. */
export function atlasSetOf(view: AtlasViewId, raw: RawAtlasSet): AtlasSet {
  const nodes = raw.nodes.map((n): AtlasNode => {
    const attrRows = n.attrs.map((r): AtlasAttrRow => {
      const json = textOf(r.json);
      return { origin: r.origin, sourcePath: r.sourcePath, line: r.line ?? null, json, value: parseJsonObject(json) };
    });
    const byOrigin: Record<string, Record<string, unknown>> = {};
    const sorted = [...attrRows].sort((a, b) => byCodeUnit(a.origin, b.origin) || byCodeUnit(a.sourcePath, b.sourcePath));
    for (const r of sorted) {
      if (r.value === null) continue;
      const into = (byOrigin[r.origin] ??= {});
      for (const [k, v] of Object.entries(r.value)) {
        if (k === "overrides" && Array.isArray(v)) into[k] = joinOverrides(into[k], v);
        else if (!Object.prototype.hasOwnProperty.call(into, k)) into[k] = v;
      }
    }
    const offSwitch = n.offSwitch ?? null;
    return {
      ref: n.ref,
      kind: n.kind,
      key: n.key,
      label: n.label,
      work: n.work,
      unresolved: n.unresolved,
      attrs: mergeAttrs(byOrigin, originOrder(view, Object.keys(byOrigin))),
      byOrigin,
      attrRows,
      planned: offSwitch !== null || attrRows.some((r) => r.value?.planned === true),
      source: n.sourcePath === null ? null : { path: n.sourcePath, line: n.line },
      projectKeys: n.projectKeys,
      sourceChanged: n.sourceChanged ?? null,
      offSwitch,
    };
  });
  const edges = raw.edges.map((e): AtlasEdge => {
    const attrsJson = e.attrs === null ? null : textOf(e.attrs);
    const attrs = attrsJson === null ? {} : (parseJsonObject(attrsJson) ?? {});
    return {
      id: e.id,
      from: e.from,
      to: e.to,
      kind: e.kind,
      origin: e.origin,
      sourcePath: e.sourcePath,
      line: e.line,
      work: e.work,
      attrs,
      attrsJson,
      planned: attrs.planned === true,
      quiet: attrs.quiet === true,
    };
  });
  return { view, nodes, edges, server: raw.server, generation: raw.generation ?? null, asOf: raw.asOf ?? null, attrsCapped: raw.attrsCapped === true };
}

export type Family = 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8;
/** What a C4 node is built as and its face (D190). */
const builtAsFace: Readonly<Record<string, { icon: IconName; family: Family }>> = {
  process: { icon: "services", family: 1 },
  service: { icon: "services", family: 1 },
  store: { icon: "table", family: 5 },
  files: { icon: "folder", family: 8 },
  index: { icon: "branches", family: 4 },
  endpoint: { icon: "link", family: 6 },
  client: { icon: "terminal", family: 6 },
};
const c4Kinds = new Set(["system", "container", "component"]);
/** Graph kinds that would look alike within one Atlas view get their own icon here; the family stays the type's (D190). */
export const atlasGraphKindIcon: Readonly<Record<string, IconName>> = {
  model: "lamp",
  tool: "settings",
  "claude-md": "file",
  decision: "flag",
  "cli-verb": "run",
  rpc: "connected",
  "test-project": "checkmark",
};
/** Per-view faces where the design differs: no two kinds on one canvas share an icon. */
export const atlasViewKindFace: Readonly<Partial<Record<AtlasViewId, Readonly<Record<string, { icon: IconName; family: Family }>>>>> = {
  landscape: {
    account: { icon: "user", family: 7 },
    repo: { icon: "project", family: 3 },
    "claude-md": { icon: "file", family: 8 },
    rule: { icon: "shield", family: 2 },
    agent: { icon: "agents", family: 2 },
    skill: { icon: "puzzle", family: 2 },
    command: { icon: "run", family: 6 },
    hook: { icon: "pipeline", family: 6 },
    model: { icon: "lamp", family: 4 },
    "mcp-server": { icon: "connected", family: 6 },
    service: { icon: "services", family: 1 },
    config: { icon: "parameters", family: 6 },
    script: { icon: "terminal", family: 6 },
    // left off the landscape's canvas
    file: { icon: "article", family: 8 },
    doc: { icon: "bookmark", family: 8 },
    "hook-verb": { icon: "code", family: 6 },
  },
  project: {
    module: { icon: "folder", family: 3 },
    table: { icon: "table", family: 5 },
    rpc: { icon: "link", family: 6 },
    "cli-verb": { icon: "terminal", family: 6 },
    method: { icon: "code", family: 4 },
  },
  decisions: { file: { icon: "file", family: 6 } },
};
/** Node kinds each view reads (C# `AtlasViewDef.NodeKinds`). */
export const viewKinds: Readonly<Record<AtlasViewId, readonly string[]>> = {
  landscape: ["hook", "script", "skill", "agent", "rule", "mcp-server", "claude-md", "tool", "model", "file", "repo", "config", "command"],
  project: ["system", "container", "component", "solution-project", "test-project", "rpc", "cli-verb", "hook-verb", "table", "file", "repo"],
  dynamic: ["scenario"],
  deployment: ["service", "account", "directory", "endpoint", "registry-key", "file"],
  "data-model": ["table", "file"],
  matrix: ["solution-project", "test-project", "package"],
  decisions: ["decision", "file"],
  hooks: ["hook", "rule", "script"],
};

/**
 * A C4 node is drawn as what it is built as (a service by default); an unknown role or kind is named in `unknown`. Other
 * kinds use the graph vocabulary.
 */
/** C# type kinds a component may have besides `store`; each is built as a service. */
const typeKinds = new Set(["class", "interface", "enum", "record", "struct"]);
export function atlasFace(node: Pick<AtlasNode, "kind" | "unresolved" | "attrs">, view?: AtlasViewId): { icon: IconName; family: Family; chipIcon: IconName; unknown?: string } {
  const own = view === undefined || node.unresolved ? undefined : atlasViewKindFace[view];
  if (own !== undefined && Object.prototype.hasOwnProperty.call(own, node.kind)) {
    const f = own[node.kind] as { icon: IconName; family: Family };
    return { icon: f.icon, family: f.family, chipIcon: f.icon };
  }
  if (node.unresolved || !c4Kinds.has(node.kind)) {
    const f = kindFaceOf(node.kind, node.unresolved);
    const icon = !node.unresolved && Object.prototype.hasOwnProperty.call(atlasGraphKindIcon, node.kind) ? (atlasGraphKindIcon[node.kind] as IconName) : f.icon;
    return { icon, family: f.family, chipIcon: icon };
  }
  const chipIcon = (atlasKindFace[node.kind] as { icon: IconName }).icon;
  let builtAs: string | null;
  let unknown: string | null = null;
  if (node.kind === "component") {
    const k = node.attrs.kind;
    builtAs = k === "store" ? "store" : "service";
    if (k !== undefined && k !== null && !(typeof k === "string" && (k === "store" || typeKinds.has(k)))) unknown = String(k);
  } else {
    const r = containerAttrs(node.attrs);
    builtAs = r.ok ? r.value.role : null;
    if (!r.ok) unknown = String(node.attrs[r.field]);
  }
  const f = (builtAs !== null && Object.prototype.hasOwnProperty.call(builtAsFace, builtAs) ? builtAsFace[builtAs] : builtAsFace.service) as { icon: IconName; family: Family };
  return { icon: f.icon, family: f.family, chipIcon, ...(unknown !== null ? { unknown } : {}) };
}

/**
 * Its ref, else key, else label, else the part after `@`; null when none or several match at the first matching rule.
 * `kind` restricts.
 */
export function findNode(set: Pick<AtlasSet, "nodes">, name: string, kind: string | null = null): AtlasNode | null {
  const nodes = kind === null ? set.nodes : set.nodes.filter((n) => n.kind === kind);
  const rules: ((n: AtlasNode) => boolean)[] = [(n) => n.ref === name, (n) => n.key === name, (n) => n.label === name, (n) => n.key.slice(n.key.lastIndexOf("@") + 1) === name];
  for (const r of rules) {
    const hits = nodes.filter(r);
    if (hits.length === 1) return hits[0] as AtlasNode;
    if (hits.length > 1) return null;
  }
  return null;
}

import { byCodeUnit } from "../layout/geometry";
import { t } from "../i18n/t";
import { componentAttrs } from "./attrs";
import { columnMetrics, bandCanvas, sourceOf, syntheticEdge, syntheticNode, type AtlasCanvas, type CanvasContext, type CanvasGroup } from "./canvas";
import { projectPath, type ViewUrl, type C4Level } from "./url";
import { overlayOrigin, type AtlasEdge, type AtlasNode, type AtlasSet } from "./views";

export type { C4Level } from "./url";
const levels: readonly C4Level[] = ["context", "container", "component", "code"];
/** A module's commit days are the union of its components' (a commit touching two counts once). */
export function moduleCommits(components: readonly AtlasNode[]): AtlasNode["byOrigin"] {
  const rows = components.flatMap((c) => (c.byOrigin[overlayOrigin] === undefined ? [] : [c.byOrigin[overlayOrigin]]));
  if (rows.length === 0) return {};
  const days = new Set<string>();
  let last: string | null = null;
  for (const r of rows) {
    if (Array.isArray(r.commitDays)) for (const d of r.commitDays) if (typeof d === "string") days.add(d);
    if (typeof r.lastCommitAt === "string" && !Number.isNaN(Date.parse(r.lastCommitAt)) && (last === null || Date.parse(r.lastCommitAt) > Date.parse(last))) last = r.lastCommitAt;
  }
  return { [overlayOrigin]: { lastCommitAt: last, commitDays: [...days].sort(byCodeUnit) } };
}

/** A component's module is its namespace, else its project, so every module has a name. */
export const componentModule = (n: AtlasNode): string => {
  const r = componentAttrs(n.attrs);
  return r.ok ? r.value.namespace || r.value.project || "" : "";
};
const moduleOf = componentModule;
const folderOf = (module: string) => (module.includes(".") ? module.slice(0, module.lastIndexOf(".")) : module);
/** The dotted prefix every name shares ("AgentsHub." for AgentsHub.Modules.Tasks and AgentsHub.Core.Indexing), never a whole name. */
export function sharedPrefix(names: readonly string[]): string {
  if (names.length === 0) return "";
  const parts = names.map((x) => x.split("."));
  let k = 0;
  for (;;) {
    const seg = parts[0]?.[k];
    if (seg === undefined || !parts.every((p) => p[k] === seg && p.length > k + 1)) break;
    k++;
  }
  return k === 0 ? "" : `${(parts[0] as string[]).slice(0, k).join(".")}.`;
}

/** Nodes left of, in and right of a subject: callers (an edge into it), the subject, what it uses (an edge from it). */
function around(subject: readonly AtlasNode[], pool: readonly AtlasNode[], edges: readonly AtlasEdge[]): { callers: AtlasNode[]; uses: AtlasNode[] } {
  const inside = new Set(subject.map((n) => n.ref));
  const byRef = new Map(pool.map((n) => [n.ref, n]));
  const callers = new Map<string, AtlasNode>();
  const uses = new Map<string, AtlasNode>();
  for (const e of edges) {
    if (inside.has(e.to) && !inside.has(e.from) && byRef.has(e.from)) callers.set(e.from, byRef.get(e.from) as AtlasNode);
    if (inside.has(e.from) && !inside.has(e.to) && byRef.has(e.to)) uses.set(e.to, byRef.get(e.to) as AtlasNode);
  }
  for (const r of callers.keys()) uses.delete(r);
  return { callers: [...callers.values()], uses: [...uses.values()] };
}

/**
 * `url.path` = [project, level, container, module, component]. Bands on the columns axis: Context, Containers, Component
 * (one line per module, or an opened module's components), Code (CLI verbs, RPCs, methods, tables).
 */
/** A crumb carries its path, never joined text: a key may hold "/". */
export interface ProjectCrumb {
  id: string;
  label: string;
  path: string[];
}
export function deriveProject(set: AtlasSet, url: ViewUrl, ctx: CanvasContext): { level: C4Level; crumbs: ProjectCrumb[]; canvas: AtlasCanvas } {
  const src = sourceOf(set, ctx);
  const key = url.path[0] ?? null;
  const level = (levels as readonly string[]).includes(url.path[1] ?? "") ? (url.path[1] as C4Level) : "context";
  const [containerKey, moduleName, componentKey] = [url.path[2] ?? null, url.path[3] ?? null, url.path[4] ?? null];
  const mine = key === null ? [] : src.nodes.filter((n) => n.projectKeys.includes(key));
  const refs = new Set(mine.map((n) => n.ref));
  const edges = src.edges.filter((e) => refs.has(e.from) && refs.has(e.to));
  const components = mine.filter((n) => n.kind === "component");
  const prefix = sharedPrefix([...new Set(components.map(moduleOf))].filter((x) => x !== ""));
  const short = (module: string) => (prefix !== "" && module.startsWith(prefix) ? module.slice(prefix.length) : module);
  const container = containerKey === null ? null : (mine.find((n) => n.kind === "container" && (n.key === containerKey || n.label === containerKey)) ?? null);
  const inContainer = (c: AtlasNode) => {
    if (container === null) return true;
    const r = componentAttrs(c.attrs);
    const project = r.ok ? r.value.project : null;
    return project === container.key || project === container.label || edges.some((e) => (e.from === container.ref && e.to === c.ref) || (e.to === container.ref && e.from === c.ref));
  };
  const component = componentKey === null ? null : (components.find((n) => n.key === componentKey) ?? null);

  const crumbs: ProjectCrumb[] = [];
  const crumb = (label: string, path: string[] | null) => {
    if (path !== null) crumbs.push({ id: String(crumbs.length), label, path });
  };
  // the project is named by its one internal system, else by its key
  const systems = mine.filter((n) => n.kind === "system" && n.attrs.c4 !== "external" && n.label !== "");
  if (key !== null) crumb(systems.length === 1 ? (systems[0] as AtlasNode).label : key, projectPath(key, "container"));
  if (key !== null && level !== "context") crumb(t("atlasProject.crumb.containers"), projectPath(key, "container"));
  if (containerKey !== null && level !== "context" && level !== "container") crumb(container?.label ?? containerKey, projectPath(key, "component", containerKey));
  if (moduleName !== null) crumb(short(moduleName), projectPath(key, "component", containerKey, moduleName));
  if (componentKey !== null) crumb(component?.label ?? componentKey, projectPath(key, "code", containerKey, moduleName, componentKey));

  const base = { view: "project" as const, set, url, ctx, axis: "columns" as const, widths: "fit" as const, metrics: level === "component" ? columnMetrics(36, [176]) : columnMetrics(52, [208, 176]) };
  const sides = (subject: readonly AtlasNode[], pool: readonly AtlasNode[], poolEdges: readonly AtlasEdge[], title: string, split = false, given?: { callers: AtlasNode[]; uses: AtlasNode[] }): AtlasCanvas => {
    const { callers, uses } = given ?? around(subject, pool, poolEdges);
    const where = new Map<string, string>([...callers.map((n): [string, string] => [n.ref, "callers"]), ...subject.map((n): [string, string] => [n.ref, "subject"]), ...uses.map((n): [string, string] => [n.ref, "uses"])]);
    const groups: CanvasGroup[] = [
      { id: "callers", band: 0, title: t("atlas.project.callers") },
      { id: "subject", band: 1, title },
      { id: "uses", band: 2, title: t("atlas.project.uses") },
    ];
    const nodes = [...where.keys()].map((r) => pool.find((n) => n.ref === r) as AtlasNode);
    return bandCanvas({ ...base, source: { nodes, edges: poolEdges }, kindOrder: ["system", "repo", "container", "component"], groups, groupOf: (n) => where.get(n.ref) ?? null, split });
  };

  let canvas: AtlasCanvas;
  if (level === "context") {
    const pool = mine.filter((n) => n.kind === "system" || n.kind === "repo");
    const external = (n: AtlasNode) => n.attrs.c4 === "external";
    canvas = sides(
      pool.filter((n) => !external(n)),
      pool,
      edges,
      key ?? "",
    );
  } else if (level === "container") {
    const pool = mine.filter((n) => n.kind === "container");
    const poolRefs = new Set(pool.map((n) => n.ref));
    const own = edges.filter((e) => poolRefs.has(e.from) && poolRefs.has(e.to));
    const hasIn = new Set(own.map((e) => e.to));
    const hasOut = new Set(own.map((e) => e.from));
    // every container is drawn, not only the subject's neighbours
    const callers = pool.filter((n) => hasOut.has(n.ref) && !hasIn.has(n.ref));
    const uses = pool.filter((n) => hasIn.has(n.ref) && !hasOut.has(n.ref));
    const subject = pool.filter((n) => hasIn.has(n.ref) === hasOut.has(n.ref));
    canvas = subject.length > 0 ? sides(subject, pool, own, key ?? "", false, { callers, uses }) : sides(pool, pool, own, key ?? "");
  } else if (level === "component" && moduleName === null) {
    const comps = components.filter(inContainer);
    const modules = [...new Set(comps.map(moduleOf))].sort(byCodeUnit);
    const nodes = modules.map((m) => syntheticNode(`module:${m}`, "module", short(m), { byOrigin: moduleCommits(comps.filter((c) => moduleOf(c) === m)) }));
    const count = new Map(modules.map((m) => [m, comps.filter((c) => moduleOf(c) === m).length]));
    const modOf = new Map(comps.map((c) => [c.ref, moduleOf(c)]));
    const modEdges: AtlasEdge[] = [];
    for (const e of edges) {
      const a = modOf.get(e.from);
      const b = modOf.get(e.to);
      if (a !== undefined && b !== undefined && a !== b) modEdges.push(syntheticEdge(e.id, `module:${a}`, e.kind, `module:${b}`, { origin: e.origin }));
    }
    const folders = [...new Set(modules.map(folderOf))].sort(byCodeUnit);
    canvas = bandCanvas({
      ...base,
      source: { nodes, edges: modEdges },
      kindOrder: ["module"],
      groups: folders.map((f) => ({ id: `folder:${f}`, band: 0, title: f })),
      groupOf: (n) => `folder:${folderOf(n.ref.slice("module:".length))}`,
      notes: (n) => ({ count: count.get(n.ref.slice("module:".length)) ?? 0 }),
      split: true,
    });
  } else if (level === "component") {
    const subject = components.filter((c) => inContainer(c) && moduleOf(c) === moduleName);
    canvas = sides(
      subject,
      components,
      edges.filter((e) => refs.has(e.from) && refs.has(e.to)),
      moduleName ?? "",
      true,
    );
  } else {
    canvas = codeCanvas(component, mine, edges, base);
  }
  return { level, crumbs, canvas };
}

/** The Code level in four bands: CLI verbs, RPCs, methods, tables. */
function codeCanvas(component: AtlasNode | null, mine: readonly AtlasNode[], edges: readonly AtlasEdge[], base: { view: "project"; set: AtlasSet; url: ViewUrl; ctx: CanvasContext; axis: "columns"; widths: "fit" }): AtlasCanvas {
  const r = component === null ? null : componentAttrs(component.attrs);
  const methods = r?.ok ? r.value.methods : [];
  const byRef = new Map(mine.map((n) => [n.ref, n]));
  const rpcs = [...new Set(methods.flatMap((m) => m.rpcs))].filter((x) => byRef.get(x)?.kind === "rpc");
  const tables = [...new Set(methods.flatMap((m) => m.tables))].filter((x) => byRef.get(x)?.kind === "table");
  const rpcSet = new Set(rpcs);
  const verbEdges = edges.filter((e) => byRef.get(e.from)?.kind === "cli-verb" && rpcSet.has(e.to));
  const verbs = [...new Set(verbEdges.map((e) => e.from))];
  const owner = component?.key ?? "";
  const methodNodes = methods.map((m) => syntheticNode(`method:${owner}#${m.name}`, "method", m.name, { source: component?.source ? { path: component.source.path, line: m.line } : null }));
  const derived: AtlasEdge[] = [...verbEdges];
  methods.forEach((m) => {
    const id = `method:${owner}#${m.name}`;
    for (const x of m.rpcs) if (rpcSet.has(x)) derived.push(syntheticEdge(`${x}>${id}`, x, "runs", id));
    for (const x of m.tables) if (tables.includes(x)) derived.push(syntheticEdge(`${id}>${x}`, id, "references", x));
  });
  const where = new Map<string, string>([
    ...verbs.map((x): [string, string] => [x, "verbs"]),
    ...rpcs.map((x): [string, string] => [x, "rpcs"]),
    ...methodNodes.map((x): [string, string] => [x.ref, "methods"]),
    ...tables.map((x): [string, string] => [x, "tables"]),
  ]);
  const nodes = [...verbs, ...rpcs, ...tables].map((x) => byRef.get(x) as AtlasNode).concat(methodNodes);
  return bandCanvas({
    ...base,
    source: { nodes, edges: derived },
    kindOrder: ["cli-verb", "rpc", "method", "table"],
    groups: [
      { id: "verbs", band: 0, title: t("atlas.project.verbs") },
      { id: "rpcs", band: 1, title: t("atlas.project.rpcs") },
      { id: "methods", band: 2, title: t("atlas.project.methods") },
      { id: "tables", band: 3, title: t("atlas.project.tables") },
    ],
    groupOf: (n) => where.get(n.ref) ?? null,
  });
}

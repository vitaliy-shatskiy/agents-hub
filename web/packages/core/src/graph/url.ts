import { defaultMetrics, type ZoomLevel } from "../layout/types";
import { byCodeUnit } from "../layout/geometry";
import { edgeTypes, nodeTypes, type EdgeType, type NodeType } from "./vocab";

/** The explorer's URL state: /graph?focus=&mode=n|i|p&depth=&to=&path=&sel=&hide=&hideEdges=&level=&open=&fresh=&project=&org=&asof= */
export interface GraphUrl {
  focus: string | null;
  mode: "neighbourhood" | "impact" | "path";
  depth: number;
  to: string | null;
  path: 0 | 1 | 2;
  selected: string | null;
  hiddenNodeTypes: NodeType[];
  hiddenEdgeTypes: EdgeType[];
  level: ZoomLevel;
  open: Record<string, number>;
  freshness: boolean;
  project: string | null;
  org: string | null;
  asOf: string | null; // an ISO instant (D154)
}

export const defaultGraphUrl = (): GraphUrl => ({
  focus: null,
  mode: "neighbourhood",
  depth: 1,
  to: null,
  path: 0,
  selected: null,
  hiddenNodeTypes: [],
  hiddenEdgeTypes: [],
  level: "near",
  open: {},
  freshness: false,
  project: null,
  org: null,
  asOf: null,
});

/** `sel`, else the focus; Path starts with nothing selected. */
export const selectionOf = (u: GraphUrl): string | null => u.selected ?? (u.mode === "path" ? null : u.focus);

const modeCode = { neighbourhood: "n", impact: "i", path: "p" } as const;
const modeOf: Readonly<Record<string, GraphUrl["mode"]>> = { n: "neighbourhood", i: "impact", p: "path" };
const levels: readonly ZoomLevel[] = ["far", "middle", "near"];
/** Depth 1..3; Impact 1..4 (Path ignores it and keeps 1..3). */
const depthMax = (mode: GraphUrl["mode"]) => (mode === "impact" ? 4 : 3);
/** An instant: a full ISO 8601 date-time with seconds and an offset (`Z` or `+hh:mm`); Date.parse alone takes `1`. */
const instant = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(\.\d{1,9})?(Z|[+-](\d{2}):(\d{2}))$/;
/** A calendar-valid instant (`2026-02-30...` is not one), else null. */
function strictInstant(v: string | null): string | null {
  const m = v === null ? null : instant.exec(v);
  if (!m) return null;
  const [y, mo, d, h, mi, s] = m.slice(1, 7).map(Number) as [number, number, number, number, number, number];
  const days = new Date(Date.UTC(y, mo, 0)).getUTCDate();
  const offOk = m[8] === "Z" || (Number(m[9]) <= 23 && Number(m[10]) <= 59);
  return mo >= 1 && mo <= 12 && d >= 1 && d <= days && h <= 23 && mi <= 59 && s <= 59 && offOk ? v : null;
}
const pileId = /^(pile:-?\d+:([a-z-]+)):(\d+)$/;

const own = (o: object, k: string) => Object.prototype.hasOwnProperty.call(o, k);
const nonEmpty = (v: string | null): string | null => (v ? v : null);
/** Every value of a repeated key in vocabulary order, once each; a single unknown value drops the whole key. */
function list<T extends string>(order: readonly T[], vs: string[]): T[] {
  if (!vs.every((v) => (order as readonly string[]).includes(v))) return [];
  return order.filter((t) => vs.includes(t));
}
/** `open=pile:<col>:<type>:<n>` per opened pile; n a positive multiple of 12; one malformed value drops the whole key. */
function opened(vs: string[]): Record<string, number> {
  const out: Record<string, number> = {};
  for (const v of vs) {
    const m = pileId.exec(v);
    const n = m ? Number(m[3]) : Number.NaN;
    if (!m || !(nodeTypes as readonly string[]).includes(m[2] as string) || !(n > 0) || n % defaultMetrics.pileStep !== 0 || own(out, m[1] as string)) return {};
    out[m[1] as string] = n;
  }
  return out;
}

/** The same view around another node; Path has no selection of its own and starts at its first path. */
export const focusOn = (u: GraphUrl, ref: string): GraphUrl => (u.mode === "path" ? { ...u, focus: ref, selected: null, open: {}, path: 0 } : { ...u, focus: ref, selected: ref, open: {} });

/** The URL's state; an unknown or malformed value falls back to its default, never throws; depth is clamped to the mode. */
export function parseGraphUrl(search: string): GraphUrl {
  const p = new URLSearchParams(search);
  const d = defaultGraphUrl();
  const m = p.get("mode");
  const mode = m !== null && own(modeOf, m) ? (modeOf[m] as GraphUrl["mode"]) : d.mode;
  const ds = p.get("depth");
  const depth = ds !== null && /^\d{1,3}$/.test(ds) ? Math.min(depthMax(mode), Math.max(1, Number(ds))) : d.depth;
  const path = p.get("path");
  const level = p.get("level");
  const asOf = p.get("asof");
  return {
    focus: nonEmpty(p.get("focus")),
    mode,
    depth,
    to: nonEmpty(p.get("to")),
    path: path === "1" || path === "2" || path === "3" ? ((Number(path) - 1) as 0 | 1 | 2) : d.path,
    selected: nonEmpty(p.get("sel")),
    hiddenNodeTypes: list(nodeTypes, p.getAll("hide")),
    hiddenEdgeTypes: list(edgeTypes, p.getAll("hideEdges")),
    level: level !== null && (levels as readonly string[]).includes(level) ? (level as ZoomLevel) : d.level,
    open: opened(p.getAll("open")),
    freshness: p.get("fresh") === "1",
    project: nonEmpty(p.get("project")),
    org: nonEmpty(p.get("org")),
    asOf: strictInstant(asOf),
  };
}

/** The URL's search part ("" or "?..."): only what differs from the defaults, keys in a fixed order, lists in vocabulary
 * order, opened piles by id. `path` is written 1-based, as the toolbar names it. */
export function formatGraphUrl(u: GraphUrl): string {
  const d = defaultGraphUrl();
  const p = new URLSearchParams();
  if (u.focus) p.append("focus", u.focus);
  if (u.mode !== d.mode) p.append("mode", modeCode[u.mode]);
  if (u.depth !== d.depth) p.append("depth", String(u.depth));
  if (u.to) p.append("to", u.to);
  if (u.path !== d.path) p.append("path", String(u.path + 1));
  if (u.selected) p.append("sel", u.selected);
  for (const t of nodeTypes) if (u.hiddenNodeTypes.includes(t)) p.append("hide", t);
  for (const t of edgeTypes) if (u.hiddenEdgeTypes.includes(t)) p.append("hideEdges", t);
  if (u.level !== d.level) p.append("level", u.level);
  for (const id of Object.keys(u.open).sort(byCodeUnit)) p.append("open", `${id}:${u.open[id] as number}`);
  if (u.freshness) p.append("fresh", "1");
  if (u.project) p.append("project", u.project);
  if (u.org) p.append("org", u.org);
  if (u.asOf) p.append("asof", u.asOf);
  const s = p.toString();
  return s ? `?${s}` : "";
}

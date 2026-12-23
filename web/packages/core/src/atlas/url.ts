import type { ZoomLevel } from "../layout/types";
import type { AtlasViewId } from "./views";

export type C4Level = "context" | "container" | "component" | "code";
/**
 * The Atlas's URL state. `path`: project [key, level, container?, module?, component?], data-model [module?], matrix
 * ["projects" | "packages"], dynamic [scenario].
 * A segment is never empty, "." or ".."; state is written only through `writeAtlasUrl`, which refuses what a reload
 * would not read back.
 */
export interface AtlasUrl {
  view: AtlasViewId | null;
  path: readonly string[];
  node: string | null;
  zoom: ZoomLevel;
  hide: readonly string[];
  hideEdges: readonly string[];
  /** Decision states hidden on the decisions view; empty shows all, so a new state shows by default. */
  hideStates: readonly string[];
  only: string | null;
  overlay: "commits" | "tasks" | null;
  asOf: string | null;
  diff: boolean;
  effects: readonly string[];
  impl: readonly string[];
  row: string | null;
  col: string | null;
  /** The selected step: its 1-based place in the scenario (`orderedSteps`), never the source's number. */
  step: number | null;
  /** Steps open in the dynamic view; null = the first twenty. */
  steps: number | null;
  q: string | null;
  project: string | null;
  org: string | null;
}

/** The keys of the address that say what is selected. Only the one resolver (`resolveSelection`, selection.ts) reads them: a view never
 * does - its URL type has none of them. */
export type SelectionKey = "node" | "row" | "col" | "step";
/** The address as a view gets it: without the selection keys, which reach it only resolved. */
export type ViewUrl = Omit<AtlasUrl, SelectionKey>;
/** Nothing selected. */
export const noSelection: Pick<AtlasUrl, SelectionKey> = { node: null, row: null, col: null, step: null };
/** The view's part of an address: the object itself has no selection key (not only its type). */
export function viewUrl(u: AtlasUrl): ViewUrl {
  const { node: _node, row: _row, col: _col, step: _step, ...rest } = u;
  return rest;
}

/** A view's level of detail when the URL names none: Far on the landscape and the decisions map, Near elsewhere. */
export const defaultZoom = (view: AtlasViewId | null): ZoomLevel => (view === "landscape" || view === "decisions" ? "far" : "near");

export function defaultAtlasUrl(view: AtlasViewId | null = null): AtlasUrl {
  return {
    view,
    path: [],
    node: null,
    zoom: defaultZoom(view),
    hide: [],
    hideEdges: [],
    hideStates: [],
    only: null,
    overlay: null,
    asOf: null,
    diff: false,
    effects: [],
    impl: [],
    row: null,
    col: null,
    step: null,
    steps: null,
    q: null,
    project: null,
    org: null,
  };
}

const zooms: readonly ZoomLevel[] = ["far", "middle", "near"];
const levels: readonly C4Level[] = ["context", "container", "component", "code"];
/** The deepest project path of each level: [key, level], then the container (component level), the module, the component (code). */
const levelDepth: Readonly<Record<C4Level, number>> = { context: 2, container: 2, component: 4, code: 5 };
/** The key naming the selected node: `table=` on the data model, `hook=` on hooks, else `node=`. */
export const nodeKeyOf = (view: AtlasViewId | null): "table" | "hook" | "node" => (view === "data-model" ? "table" : view === "hooks" ? "hook" : "node");
const viewIds: readonly AtlasViewId[] = ["landscape", "project", "dynamic", "deployment", "data-model", "matrix", "decisions", "hooks"];
/** An instant: a full ISO 8601 date-time with seconds and an offset, calendar-valid (as the graph URL's `asof`). */
const instant = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(\.\d{1,9})?(Z|[+-](\d{2}):(\d{2}))$/;
function strictInstant(v: string | null): string | null {
  const m = v === null ? null : instant.exec(v);
  if (!m) return null;
  const [y, mo, d, h, mi, s] = m.slice(1, 7).map(Number) as [number, number, number, number, number, number];
  const days = new Date(Date.UTC(y, mo, 0)).getUTCDate();
  const offOk = m[8] === "Z" || (Number(m[9]) <= 23 && Number(m[10]) <= 59);
  return mo >= 1 && mo <= 12 && d >= 1 && d <= days && h <= 23 && mi <= 59 && s <= 59 && offOk ? v : null;
}
const nonEmpty = (v: string | null): string | null => (v ? v : null);
/**
 * A list key: each item is any word, percent-encoded; the raw query is split on the literal comma. Sorted, unique, empty
 * items dropped; an undecodable item drops the key. A leading "-" in `effects` and `impl` means hide.
 */
function list(search: string, key: string, signed = false): string[] {
  const out: string[] = [];
  for (const pair of search.replace(/^\?/, "").split("&")) {
    const eq = pair.indexOf("=");
    if ((eq < 0 ? pair : pair.slice(0, eq)) !== key) continue;
    for (const raw of (eq < 0 ? "" : pair.slice(eq + 1)).split(",")) {
      try {
        // as a form reads a query: "+" is a space
        // a signed list: only the literal dash that opens an item is the sign - a word's own dash arrives percent-encoded
        const hidden = signed && raw.startsWith("-");
        const word = decodeURIComponent((hidden ? raw.slice(1) : raw).replace(/\+/g, " "));
        const item = signed ? signedItem(word, hidden) : word;
        if (item !== "") out.push(item);
      } catch {
        return [];
      }
    }
  }
  return [...new Set(out)].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
}
/** The first character of a word that a signed list would read as something else: the dash (the sign) and the percent sign the dash is
 * kept under. */
const escWord = (w: string) => (w.startsWith("-") ? `%2D${w.slice(1)}` : w.startsWith("%") ? `%25${w.slice(1)}` : w);
const unescWord = (r: string) => (r.startsWith("%2D") ? `-${r.slice(3)}` : r.startsWith("%25") ? `%${r.slice(3)}` : r);
/**
 * "-x" hides x, a bare "x" keeps only the listed ones; a word's own leading "-" or "%" stays percent-encoded, so only a
 * sign is a bare dash.
 */
export const signedItem = (word: string, hidden: boolean): string => `${hidden ? "-" : ""}${escWord(word)}`;
export const signedWord = (item: string): { hidden: boolean; word: string } => (item.startsWith("-") ? { hidden: true, word: unescWord(item.slice(1)) } : { hidden: false, word: unescWord(item) });
/** An item in the one form an address holds it ("--x", as a hand writes it, is "-%2Dx"). */
export const normalSigned = (item: string): string => {
  const s = signedWord(item);
  return signedItem(s.word, s.hidden);
};

/** A path segment an address can carry: not empty (`/a//b` reads as no path) and no dot segment (a browser resolves "." and ".." away,
 * percent-encoded or not). */
export const carriable = (seg: string): boolean => seg !== "" && seg !== "." && seg !== "..";

/** A project's path as deep as the level takes; null without a key, with a gap, or with a part no address carries. */
export function projectPath(key: string | null | undefined, level: C4Level, container?: string | null, module?: string | null, component?: string | null): string[] | null {
  if (key === null || key === undefined) return null;
  const given = [container ?? null, module ?? null, component ?? null].slice(0, levelDepth[level] - 2);
  const end = given.indexOf(null);
  const parts = (end < 0 ? given : given.slice(0, end)) as string[];
  // a part after a missing one has no place in the path
  if (given.slice(parts.length).some((x) => x !== null)) return null;
  const path = [key, level, ...parts];
  return path.every(carriable) ? path : null;
}

function pathOf(view: AtlasViewId, segs: string[]): string[] {
  if (!segs.every(carriable)) return [];
  switch (view) {
    case "project":
      if (segs.length <= 1) return segs;
      return (levels as readonly string[]).includes(segs[1] as string) && segs.length <= levelDepth[segs[1] as C4Level] ? segs : [];
    case "data-model":
    case "dynamic":
      return segs.length <= 1 ? segs : [];
    case "matrix":
      return segs.length === 0 || (segs.length === 1 && (segs[0] === "projects" || segs[0] === "packages")) ? segs : [];
    default:
      return [];
  }
}

/** The URL's state; an unknown or malformed value falls back to its default, never throws. `node=`, `table=` and `hook=` all name the
 * selected node in every view (in that order when several are given). */
export function parseAtlasUrl(pathname: string, search: string): AtlasUrl {
  const raw = pathname.split("/").filter((s, i) => i > 0 || s !== "");
  let segs: string[] = [];
  let view: AtlasViewId | null = null;
  if (raw[0] === "atlas" && raw.length > 1) {
    try {
      const decoded = raw.slice(1).map((s) => decodeURIComponent(s));
      const v = decoded[0] as string;
      if ((viewIds as readonly string[]).includes(v)) {
        view = v as AtlasViewId;
        segs = pathOf(view, decoded.slice(1));
      }
    } catch {
      view = null;
      const v = raw[1] as string;
      if ((viewIds as readonly string[]).includes(v)) view = v as AtlasViewId;
    }
  }
  const p = new URLSearchParams(search);
  const d = defaultAtlasUrl(view);
  const zoom = p.get("zoom");
  const overlay = p.get("overlay");
  const step = p.get("step");
  const steps = p.get("steps");
  const asOf = strictInstant(p.get("asof"));
  return {
    view,
    path: segs,
    node: nonEmpty(p.get("node")) ?? nonEmpty(p.get("table")) ?? nonEmpty(p.get("hook")),
    zoom: zoom !== null && (zooms as readonly string[]).includes(zoom) ? (zoom as ZoomLevel) : d.zoom,
    hide: list(search, "hide"),
    hideEdges: list(search, "hideEdges"),
    hideStates: list(search, "hideStates"),
    only: nonEmpty(p.get("only")),
    overlay: overlay === "commits" || overlay === "tasks" ? overlay : null,
    asOf,
    diff: asOf !== null && p.get("diff") === "1",
    effects: list(search, "effects", true),
    impl: list(search, "impl", true),
    row: nonEmpty(p.get("row")),
    col: nonEmpty(p.get("col")),
    step: step !== null && /^[1-9]\d{0,5}$/.test(step) ? Number(step) : null,
    steps: steps !== null && /^[1-9]\d{0,5}$/.test(steps) ? Number(steps) : null,
    q: nonEmpty(p.get("q")),
    project: nonEmpty(p.get("project")),
    org: nonEmpty(p.get("org")),
  };
}

/** A text an address can encode: a lone surrogate (half of a pair; `encodeURIComponent` throws on it) becomes U+FFFD - the state then
 * reads back as another one, and the writer refuses it. */
const wellFormed = (v: string) => v.replace(/[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]/g, "\uFFFD");
const encSeg = (v: string) => encodeURIComponent(wellFormed(v));
/** A query value: percent-encoded, with `:`, `/`, `,` and `@` kept readable (each is literal in a query). */
const enc = (v: string) => encSeg(v).replace(/%3A/g, ":").replace(/%2F/g, "/").replace(/%2C/g, ",").replace(/%40/g, "@");
/** A list item: as a query value, but its own comma stays encoded - the literal comma separates the items - and so does a dash that
 * opens it: in a signed list a bare one is the sign, and the plain lists write a word as the signed ones do. */
const encItem = (v: string) => encSeg(v).replace(/%3A/g, ":").replace(/%2F/g, "/").replace(/%40/g, "@").replace(/^-/, "%2D");
const encSigned = (item: string) => {
  const s = signedWord(item);
  return `${s.hidden ? "-" : ""}${encItem(s.word)}`;
};

/**
 * The address of a state, never throwing; writers use `writeAtlasUrl`. Only non-default keys, in a fixed order, lists
 * sorted.
 */
export function formatAtlasUrl(u: AtlasUrl): string {
  const d = defaultAtlasUrl(u.view);
  const q: string[] = [];
  const add = (k: string, v: string | null) => {
    if (v) q.push(`${k}=${enc(v)}`);
  };
  const addList = (k: string, vs: readonly string[], signed = false) => {
    const items = [...new Set(vs.filter((v) => v !== "").map((v) => (signed ? normalSigned(v) : v)))].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
    if (items.length > 0) q.push(`${k}=${items.map(signed ? encSigned : encItem).join(",")}`);
  };
  if (u.zoom !== d.zoom) add("zoom", u.zoom);
  add(nodeKeyOf(u.view), u.node);
  addList("hide", u.hide);
  addList("hideEdges", u.hideEdges);
  addList("hideStates", u.hideStates);
  add("only", u.only);
  addList("effects", u.effects, true);
  addList("impl", u.impl, true);
  add("row", u.row);
  add("col", u.col);
  if (u.steps !== null) add("steps", String(u.steps));
  if (u.step !== null) add("step", String(u.step));
  add("overlay", u.overlay);
  add("asof", u.asOf);
  if (u.diff && u.asOf) add("diff", "1");
  add("q", u.q);
  add("project", u.project);
  add("org", u.org);
  const path = u.view === null ? "/atlas" : ["/atlas", u.view, ...u.path.map(encSeg)].join("/");
  return q.length > 0 ? `${path}?${q.join("&")}` : path;
}

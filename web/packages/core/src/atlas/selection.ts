import { carriable, formatAtlasUrl, noSelection, viewUrl, type AtlasUrl, type SelectionKey as UrlSelectionKey, type ViewUrl } from "./url";
import type { AtlasViewId } from "./views";

/** A selected "+N more" stack's id in `node=` (the band engine's "stack:<group>"). */
export const stackRefPrefix = "stack:";
export const isStackRef = (ref: string): boolean => ref.startsWith(stackRefPrefix);

/** What the open view draws that a selection key can name, besides the nodes of its set: the "+N more" stacks of its level by id, the
 * matrix's rows and columns as `row=` and `col=` name them, the scenario's step numbers. */
export interface AtlasDrawn {
  /**
   * Refs the view draws at this address (a node in a "+N more" stack counts). The matrix and scenario select by other
   * keys.
   */
  nodes: readonly string[];
  stacks: readonly string[];
  rows: readonly string[];
  cols: readonly string[];
  steps: readonly number[];
}
export const nothingDrawn: AtlasDrawn = { nodes: [], stacks: [], rows: [], cols: [], steps: [] };

/** What is selected: a node of the set (`reading`: not in the capped set, being read alone), a stack, a matrix cell or one header line,
 * a scenario step. */
export type AtlasSelected = { kind: "node"; ref: string; reading: boolean } | { kind: "stack"; id: string } | { kind: "cell"; row: string | null; col: string | null } | { kind: "step"; n: number };

/** Whether a node ref names a node that can be shown: "yes" - it is here; "reading" - it is being read; "no". */
export type Known = (ref: string) => "yes" | "reading" | "no";

/**
 * Only a node the view draws can be selected; `alone` covers a node past the server's cap. `drawn` null: the view has
 * not reported yet.
 */
export function knownDrawn(drawn: AtlasDrawn | null, inSet: (ref: string) => boolean, alone: Known): Known {
  return (ref) => (drawn === null ? "reading" : drawn.nodes.includes(ref) ? "yes" : inSet(ref) ? "no" : alone(ref));
}

/**
 * The set holding a node of the open picture: the current one, or in diff mode the past one for a removed node. Null:
 * past the cap.
 */
export function holderOf<S extends { readonly nodes: readonly { readonly ref: string }[] }>(ref: string, now: S | null, then: S | null): { set: S; removed: boolean } | null {
  // until the set now is read nothing is known to be removed
  if (now === null) return null;
  if (now.nodes.some((n) => n.ref === ref)) return { set: now, removed: false };
  return then !== null && then.nodes.some((n) => n.ref === ref) ? { set: then, removed: true } : null;
}

const nodeOf = (node: string | null, known: Known, drawn: AtlasDrawn | null): AtlasSelected | null => {
  if (node === null) return null;
  const k = known(node);
  if (k === "yes") return { kind: "node", ref: node, reading: false };
  // a stack is the layout's, never a node to read: it is selected only while its level draws it
  if (isStackRef(node)) return drawn !== null && drawn.stacks.includes(node) ? { kind: "stack", id: node } : null;
  return k === "reading" ? { kind: "node", ref: node, reading: true } : null;
};
const cellOf = (row: string | null, col: string | null, drawn: AtlasDrawn | null): AtlasSelected | null => {
  if (drawn === null || (row === null && col === null)) return null;
  const r = row !== null && drawn.rows.includes(row);
  const c = col !== null && drawn.cols.includes(col);
  // a cell needs both of its names drawn; one name alone is its header line
  if (row !== null && col !== null) return r && c ? { kind: "cell", row, col } : null;
  return r ? { kind: "cell", row, col: null } : c ? { kind: "cell", row: null, col } : null;
};

/**
 * The one resolver of the selection: what the URL's selection keys name in what is drawn, or null. Views and the frame
 * use this, never the raw keys.
 */
export function resolveSelection(url: Pick<AtlasUrl, "node" | "row" | "col" | "step">, known: Known, drawn: AtlasDrawn | null): AtlasSelected | null {
  return nodeOf(url.node, known, drawn) ?? cellOf(url.row, url.col, drawn) ?? (url.step !== null && drawn !== null && drawn.steps.includes(url.step) ? { kind: "step", n: url.step } : null);
}

/** URL selection keys that name nothing; the next write drops them. None while the view has not reported. */
export function staleKeys(url: Pick<AtlasUrl, "node" | "row" | "col" | "step">, known: Known, drawn: AtlasDrawn | null): { node: boolean; cell: boolean; step: boolean } {
  const pending = url.node !== null && (isStackRef(url.node) && known(url.node) !== "yes" ? drawn === null : known(url.node) === "reading");
  return {
    node: url.node !== null && !pending && nodeOf(url.node, known, drawn) === null,
    cell: drawn !== null && (url.row !== null || url.col !== null) && cellOf(url.row, url.col, drawn) === null,
    step: drawn !== null && url.step !== null && !drawn.steps.includes(url.step),
  };
}

/** `next` without the stale selection keys it carries over from `url` unchanged: a write never keeps what names nothing. */
export function dropStale(url: AtlasUrl, next: AtlasUrl, stale: { node: boolean; cell: boolean; step: boolean }): AtlasUrl {
  const node = stale.node && next.node === url.node;
  const cell = stale.cell && next.row === url.row && next.col === url.col;
  const step = stale.step && next.step === url.step;
  return node || cell || step ? { ...next, ...(node ? { node: null } : {}), ...(cell ? { row: null, col: null } : {}), ...(step ? { step: null } : {}) } : next;
}

/** A change besides selecting: zoom, path, narrowing (`only=`) or a filter row. */
export type AtlasChange = "zoom" | "path" | "narrow" | "filter";
type SelectionKey = "node" | "stack" | "cell" | "step";

/**
 * What a change keeps of the selection; the only place the rule is written.
 *           node       stack     cell      step
 *  zoom     kept       dropped   kept      kept
 *  path     kept (1)   dropped   dropped   dropped
 *  narrow   dropped    dropped   dropped   kept
 *  filter   kept       dropped   kept      kept
 * (1) dropped in the project view, whose levels draw other kinds.
 */
const keeps = (change: AtlasChange, key: SelectionKey, view: AtlasViewId | null): boolean => {
  if (key === "stack") return false;
  if (change === "zoom" || change === "filter") return true;
  if (change === "path") return key === "node" && view !== "project";
  // a narrowing leaves nodes out of the picture, the selected one too
  return key === "step";
};

/** The URL after a change: `next` applied, and the selection keys the change does not keep cleared - unless `next` sets them itself. */
export function changed(url: AtlasUrl, change: AtlasChange, next: Partial<AtlasUrl>): AtlasUrl {
  const out: AtlasUrl = { ...url, ...next };
  if (!("node" in next) && url.node !== null && !keeps(change, isStackRef(url.node) ? "stack" : "node", url.view)) out.node = null;
  if (!keeps(change, "cell", url.view)) {
    if (!("row" in next)) out.row = null;
    if (!("col" in next)) out.col = null;
  }
  if (!keeps(change, "step", url.view)) {
    if (!("step" in next)) out.step = null;
    if (!("steps" in next)) out.steps = null;
  }
  return out;
}

/** What a view's report of what it draws is good for: the URL without its selection keys. A selection changes nothing that is drawn;
 * any other key may. */
export const layoutStamp = (url: ViewUrl): string => formatAtlasUrl({ ...url, ...noSelection });

/**
 * What a view asks the frame to write: `base` (no selection key), `set`, and `change`, by which the frame keeps or
 * clears the selection.
 */
export interface ViewWrite {
  base: ViewBase;
  set: Partial<AtlasUrl>;
  change: AtlasChange | null;
}
/** A type that refuses an object carrying a selection key. */
type NoSelectionKey = { readonly [K in UrlSelectionKey]?: never };
/** The base of a write: the view's part of the address, never a whole one. */
export type ViewBase = ViewUrl & NoSelectionKey;
/** A view sets keys and changes nothing else: a selection (`node`, `row` and `col`, `step`), the steps open, an overlay. */
export const put = (url: ViewBase, set: Partial<AtlasUrl>): ViewWrite => ({ base: url, set, change: null });
/** A view's change besides selecting (`changed`'s rule decides what of the selection stays). */
export const changedView = (url: ViewBase, change: AtlasChange, set: Partial<AtlasUrl>): ViewWrite => ({ base: url, set, change });
/** Another place, whole: a view opening another view's address (a table in the data model, an rpc's scenario, a hook in the landscape). */
export const opened = (next: AtlasUrl): ViewWrite => ({ base: viewUrl(next), set: { node: next.node, row: next.row, col: next.col, step: next.step }, change: null });

/** What the frame's own controls change (the level of detail, the path, a filter row, the search text): keys of the view's part only -
 * a selection key does not type-check here. */
export type Move = Partial<ViewUrl> & NoSelectionKey;
/** The address after a change of the frame's own; the selection follows the `changed` rule. */
export const moved = (url: AtlasUrl, change: AtlasChange | null, set: Move): AtlasUrl => applyWrite(url, { base: viewUrl(url), set, change });

declare const answered: unique symbol;
/** A place a control may select. Only this module makes one, so a control cannot write an unverified selection key. */
export type Target = { readonly [answered]: true } & (
  | { readonly at: "here"; readonly node: string; readonly reveal: Move | null }
  | { readonly at: "view"; readonly view: AtlasViewId; readonly path: readonly string[]; readonly node: string | null; readonly row: string | null; readonly step: number | null }
);
const here = (node: string, reveal: Move | null): Target => ({ at: "here", node, reveal }) as Target;

/** Why a control cannot select a node: a filter hides it ("hidden"); the open level, mode or module does not draw it ("level"); the
 * view has not said what it draws yet ("reading"). */
export type Reach = { target: Target; why: null } | { target: null; why: "hidden" | "level" | "reading" };

/**
 * Whether a control may offer to select a node: a drawn node as it is, an undrawn one only if the view can reveal it,
 * else `why`.
 */
export function reach(ref: string, known: Known, held: boolean, why: "hidden" | "level", reveal: Move | null = null): Reach {
  const k = known(ref);
  if (k === "yes") return { target: here(ref, null), why: null };
  if (k === "reading") return { target: null, why: "reading" };
  if (!held) return { target: here(ref, null), why: null };
  return reveal !== null ? { target: here(ref, reveal), why: null } : { target: null, why };
}

/** The node kinds the matrix lists as rows (matrix.ts: its projects). */
const matrixRowKinds: ReadonlySet<string> = new Set(["solution-project", "test-project"]);
/**
 * Where a search hit opens: the matrix selects a project's row, the dynamic view a scenario and step, maps the node;
 * otherwise the view opens with nothing selected.
 */
export function hitTarget(view: AtlasViewId, hit: { ref: string; kind: string; key: string; scenario?: string | null; step?: number | null }): Target {
  const there = (path: readonly string[], sel: { node?: string; row?: string; step?: number }): Target => ({ at: "view", view, path, node: sel.node ?? null, row: sel.row ?? null, step: sel.step ?? null }) as Target;
  if (view === "matrix") return there([], matrixRowKinds.has(hit.kind) ? { row: hit.ref } : {});
  if (view === "dynamic") {
    const scenario = hit.kind === "scenario" ? hit.key : (hit.scenario ?? null);
    if (scenario === null || !carriable(scenario)) return there([], {});
    return there([scenario], hit.kind !== "scenario" && typeof hit.step === "number" && Number.isInteger(hit.step) && hit.step >= 1 ? { step: hit.step } : {});
  }
  if (view === "project" || (view === "data-model" && hit.kind !== "table")) return there([], {});
  return there([], { node: hit.ref });
}
/** The address after a view's write, from the whole current address. */
export function applyWrite(current: AtlasUrl, w: ViewWrite): AtlasUrl {
  const from: AtlasUrl = { ...current, ...w.base };
  return w.change === null ? { ...from, ...w.set } : changed(from, w.change, w.set);
}
/** A view's write as an address of its own, with nothing selected but what it sets: what `canWriteView` and a view's writer test. */
export const writeAlone = (w: ViewWrite): AtlasUrl => applyWrite({ ...w.base, ...noSelection }, w);
export type { ViewUrl };

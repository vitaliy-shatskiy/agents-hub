import { byCodeUnit } from "../layout/geometry";
import type { TableColIn, TableIn, TableLayoutInput, TableRefIn } from "../layout/tables";
import { t } from "../i18n/t";
import { edgeRefs, tableAttrs } from "./attrs";
import { atlasLineCap } from "./caps";
import { mapMetrics, bandCanvas, bandId, rowsOf, sourceOf, type AtlasCanvas, type CanvasContext, type CanvasGroup, type NodeNote } from "./canvas";
import { cardCounts } from "./units";
import { carriable, type ViewUrl } from "./url";
import type { AtlasNode, AtlasSet } from "./views";

const modulesPerBand = 4;
/** A longer table shows nine columns and "+N more columns". */
export const tableMaxRows = 10;

const moduleOf = (n: AtlasNode): string => {
  const r = tableAttrs(n.attrs);
  return r.ok ? (r.value.module ?? "") : "";
};

/** Selecting a table of another module opens that module with the table selected; null for anything else. */
export function tableReveal(url: Pick<ViewUrl, "path">, n: AtlasNode): { path: string[] } | null {
  if (n.kind !== "table") return null;
  const m = moduleOf(n);
  return carriable(m) && url.path[0] !== m ? { path: [m] } : null;
}

/**
 * Modules level: tables framed by module with the references between them; a module whose feature switch is off is
 * planned (D177).
 * Columns level (`url.path[0]`): the module's tables with every column, referenced tables of other modules as plain
 * nodes; counts cover the open module only.
 */
export function deriveDataModel(set: AtlasSet, url: ViewUrl, ctx: CanvasContext): { level: "modules" | "columns"; canvas: AtlasCanvas } {
  const src = sourceOf(set, ctx);
  const open = url.path[0];
  if (open === undefined) {
    const tables = src.nodes.filter((n) => n.kind === "table");
    const modules = [...new Set(tables.map(moduleOf))].sort(byCodeUnit);
    const off = new Set(tables.filter((n) => n.offSwitch !== null).map(moduleOf));
    const groups: CanvasGroup[] = modules.map((m, i) => ({
      id: `module:${m}`,
      band: Math.floor(i / modulesPerBand),
      title: m === "" ? t("atlas.dataModel.noModule") : m,
      type: "table",
      ...(off.has(m) ? { planned: true } : {}),
    }));
    const canvas = bandCanvas({
      view: "data-model",
      set,
      url,
      ctx,
      axis: "rows",
      // a module of more than six tables takes two columns
      wrap: "halves",
      metrics: { ...mapMetrics(184, false), middleSplit: 6 },
      kindOrder: ["table"],
      groups,
      keep: (n) => n.kind === "table",
      groupOf: (n) => `module:${moduleOf(n)}`,
      notes: (n) => (n.offSwitch !== null ? { offSwitch: n.offSwitch } : null),
    });
    return { level: "modules", canvas };
  }

  const marks = ctx.diff;
  const byRef = new Map(src.nodes.map((n) => [n.ref, n]));
  const inModule = src.nodes.filter((n) => n.kind === "table" && moduleOf(n) === open).sort((a, b) => byCodeUnit(a.label, b.label) || byCodeUnit(a.ref, b.ref));
  const own = new Set(inModule.map((n) => n.ref));
  let notPlaced = 0;
  const allRefs: TableRefIn[] = [];
  const outside = new Map<string, AtlasNode>();
  const selfColumns = new Set<string>();
  const columnsOf = new Map(inModule.map((n) => [n.ref, tableAttrs(n.attrs)]));
  const edges = src.edges.filter((e) => e.kind === "references" && own.has(e.from)).sort((a, b) => byCodeUnit(a.id, b.id));
  for (const e of edges) {
    const to = byRef.get(e.to);
    const r = edgeRefs(e.attrs);
    const cols = columnsOf.get(e.from);
    if (to === undefined || to.kind !== "table" || !r.ok || cols === undefined || !cols.ok) {
      notPlaced++;
      continue;
    }
    if (!own.has(to.ref) && e.from !== e.to) outside.set(to.ref, to);
    const diff = marks?.edgeMarks.get(e.id);
    r.value.forEach((x, i) => {
      if (!cols.value.columns.some((c) => c.name === x.column)) {
        notPlaced++;
        return;
      }
      // a self reference is the word "self" on its column, never a line
      if (e.from === e.to) {
        selfColumns.add(`${e.from}|${x.column}`);
        return;
      }
      allRefs.push({ id: `${e.id}:${i}`, from: bandId(e.from), fromColumn: x.column, to: bandId(to.ref), soft: x.soft, ...(diff ? { diff } : {}) });
    });
  }
  const notes = new Map<string, NodeNote>();
  const tableIn = (n: AtlasNode, isOutside: boolean): TableIn => {
    const r = tableAttrs(n.attrs);
    const columns: TableColIn[] = isOutside || !r.ok ? [] : r.value.columns.map((c) => ({ name: c.name, type: c.type, ...(c.key !== null ? { key: c.key } : {}), ...(selfColumns.has(`${n.ref}|${c.name}`) ? { self: true } : {}) }));
    const diff = marks?.nodeMarks.get(n.ref);
    if (n.offSwitch !== null) notes.set(bandId(n.ref), { offSwitch: n.offSwitch });
    return { id: bandId(n.ref), name: n.label, columns, ...(n.planned ? { planned: true } : {}), ...(isOutside ? { outside: true } : {}), ...(diff ? { diff } : {}) };
  };
  const outsideNodes = [...outside.values()].sort((a, b) => byCodeUnit(a.label, b.label) || byCodeUnit(a.ref, b.ref));
  // an unchecked references row draws none, and its row still counts them
  const refs = url.hideEdges.includes("references") ? [] : allRefs;
  const tables = [...inModule.map((n) => tableIn(n, false)), ...outsideNodes.map((n) => tableIn(n, true))];
  const shown = [...inModule, ...outsideNodes];
  const input: TableLayoutInput = { tables, refs, viewport: ctx.viewport, edgeCap: atlasLineCap, maxRows: tableMaxRows, rows: "kit", frame: true, metrics: { tableMin: 240 } };
  const nodeRows = rowsOf(new Map(shown.length > 0 ? [["table", shown.length]] : []), ["table"], []);
  const edgeRows = rowsOf(new Map(allRefs.length > 0 ? [["references", allRefs.length]] : []), ["references"], url.hideEdges);
  const marked = tables.filter((x) => x.diff !== undefined).length + refs.filter((x) => x.diff !== undefined).length;
  return {
    level: "columns",
    canvas: {
      input,
      nodeRows,
      edgeRows,
      chips: [],
      byRef: new Map(shown.map((n) => [bandId(n.ref), n])),
      idOf: new Map(shown.map((n) => [n.ref, bandId(n.ref)])),
      notPlaced,
      badge: { nodes: shown.length, edges: refs.length },
      extra: { marked },
      totals: cardCounts("data-model", set),
      notes,
      filters: {},
    },
  };
}

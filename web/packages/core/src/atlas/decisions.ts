import { t } from "../i18n/t";
import { byCodeUnit } from "../layout/geometry";
import { decisionAttrs } from "./attrs";
import { mapMetrics, bandCanvas, rowsOf, type AtlasCanvas, type CanvasContext, type CanvasGroup, type NodeNote } from "./canvas";
import type { ViewUrl } from "./url";
import type { AtlasNode, AtlasSet } from "./views";

const noArea = "";
const areaOf = (n: AtlasNode): string => {
  const r = decisionAttrs(n.attrs);
  return r.ok && r.value.area !== null ? r.value.area : noArea;
};
const stateOf = (n: AtlasNode) => {
  const r = decisionAttrs(n.attrs);
  return r.ok ? r.value : null;
};
/** A decision's state for the left column's filter: planned (not yet in code), superseded, amended or in code. */
export const decisionStateWords: readonly string[] = ["in-code", "amended", "planned", "superseded"];
export function decisionStateOf(n: AtlasNode): string {
  const s = stateOf(n)?.state;
  if (s === "superseded") return "superseded";
  if (n.planned) return "planned";
  return s === "amended" ? "amended" : "in-code";
}

/** Where a citing node sits in the middle band: modules (projects), tests (a test project or a file under a tests folder), files. */
const citerGroup = (n: AtlasNode): "modules" | "tests" | "files" => {
  if (n.kind === "test-project") return "tests";
  if (n.kind === "solution-project" || n.kind === "component") return "modules";
  return /(^|[\\/])tests?[\\/]/i.test(n.key) ? "tests" : "files";
};

/** A decision cited by nothing is `disconnected`; a node citing a superseded one is `warning`. */
export function decisionFlags(set: AtlasSet): { uncited: Set<string>; citesSuperseded: Set<string>; cited: Map<string, string[]> } {
  const cited = new Set<string>();
  const superseded = new Set(set.nodes.filter((n) => n.kind === "decision" && stateOf(n)?.state === "superseded").map((n) => n.ref));
  const citesSuperseded = new Set<string>();
  const names = new Map(set.nodes.filter((n) => n.kind === "decision").map((n) => [n.ref, n.label || n.key]));
  const which = new Map<string, string[]>();
  for (const e of set.edges) {
    if (e.kind !== "cites") continue;
    cited.add(e.to);
    if (superseded.has(e.to)) {
      citesSuperseded.add(e.from);
      // the superseded decisions a node cites, by name, each once (the flag's words: "cites the superseded D10")
      const name = names.get(e.to) ?? e.to;
      const list = which.get(e.from) ?? which.set(e.from, []).get(e.from)!;
      if (!list.includes(name)) list.push(name);
    }
  }
  const uncited = new Set(set.nodes.filter((n) => n.kind === "decision" && !cited.has(n.ref)).map((n) => n.ref));
  return { uncited, citesSuperseded, cited: which };
}

/**
 * Decision areas in the top and bottom bands, what cites them in the middle; flagged first; `only=` narrows to a flag; a
 * superseded decision is struck, an amended one tagged.
 */
export function deriveDecisions(set: AtlasSet, url: ViewUrl, ctx: CanvasContext): AtlasCanvas {
  const src = ctx.diff?.union ?? set;
  const flags = decisionFlags(src);
  const areas = [...new Set(src.nodes.filter((n) => n.kind === "decision").map(areaOf))].sort(byCodeUnit);
  const top = Math.ceil(areas.length / 2);
  const groups: CanvasGroup[] = [
    ...areas.slice(0, top).map((a) => ({ id: `area:${a}`, band: 0, title: a === noArea ? t("atlas.decisions.noArea") : a, type: "decision" })),
    { id: "cite:modules", band: 1, title: t("atlas.decisions.modules"), type: "repo" },
    { id: "cite:files", band: 1, title: t("atlas.decisions.files"), type: "file" },
    { id: "cite:tests", band: 1, title: t("atlas.decisions.tests"), type: "test-project" },
    ...areas.slice(top).map((a) => ({ id: `area:${a}`, band: 2, title: a === noArea ? t("atlas.decisions.noArea") : a, type: "decision" })),
  ];
  const flagged = (n: AtlasNode) => flags.uncited.has(n.ref) || flags.citesSuperseded.has(n.ref);
  const only = url.only === "uncited" ? flags.uncited : url.only === "cites-superseded" ? flags.citesSuperseded : null;
  // `hideStates=` is counted after the chips; a hidden state keeps its count
  const states = new Map<string, number>();
  for (const n of src.nodes) if (n.kind === "decision" && (only === null || only.has(n.ref))) states.set(decisionStateOf(n), (states.get(decisionStateOf(n)) ?? 0) + 1);
  const stateHidden = (n: AtlasNode) => n.kind === "decision" && url.hideStates.includes(decisionStateOf(n));
  return bandCanvas({
    view: "decisions",
    set,
    url,
    ctx,
    axis: "rows",
    wrap: "level",
    metrics: mapMetrics(190, url.zoom === "far", 40),
    kindOrder: ["decision", "solution-project", "test-project", "component", "file"],
    groups,
    groupOf: (n) => (n.kind === "decision" ? `area:${areaOf(n)}` : `cite:${citerGroup(n)}`),
    keep: (n) => (only === null || only.has(n.ref)) && !stateHidden(n),
    filters: { states: rowsOf(states, decisionStateWords, url.hideStates) },
    // flagged first: uncited, cites superseded, or a source changed after the generation (D169)
    flag: (n) => (flagged(n) || n.sourceChanged !== null ? 1 : 0),
    notes: (n): NodeNote | null => {
      const note: NodeNote = {};
      const s = n.kind === "decision" ? stateOf(n) : null;
      if (s?.state === "superseded") {
        note.struck = true;
        note.successor = s.successor;
      }
      if (s?.state === "amended") note.tag = { key: "atlas.decisions.amended", args: {} };
      if (flags.uncited.has(n.ref)) note.flagIcon = "disconnected";
      else if (flags.citesSuperseded.has(n.ref)) {
        note.flagIcon = "warning";
        note.flagWord = t("atlas.decisions.citesThe", { decisions: [...(flags.cited.get(n.ref) ?? [])].sort().join(", ") });
      }
      return Object.keys(note).length > 0 ? note : null;
    },
    chips: [
      { id: "uncited", label: { key: "atlas.chip.uncited", args: {} }, count: flags.uncited.size, on: url.only === "uncited" },
      { id: "cites-superseded", label: { key: "atlas.chip.cites-superseded", args: {} }, count: flags.citesSuperseded.size, on: url.only === "cites-superseded" },
    ],
  });
}

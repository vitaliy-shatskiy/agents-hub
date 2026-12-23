import type { BandLayoutInput } from "@agentshub/core/layout/bands";
import type { TableLayoutInput } from "@agentshub/core/layout/tables";
import type { Counts } from "@agentshub/core/layout/types";
import { t } from "@agentshub/core/i18n/t";
import type { AtlasCanvas, CanvasContext, NodeNote } from "@agentshub/core/atlas/canvas";
import { atlasEdgeKinds } from "@agentshub/core/atlas/canvas";
import { deriveDataModel } from "@agentshub/core/atlas/dataModel";
import { deriveDecisions } from "@agentshub/core/atlas/decisions";
import { deriveDeployment } from "@agentshub/core/atlas/deployment";
import { atlasFooter } from "@agentshub/core/atlas/footer";
import { deriveHooks } from "@agentshub/core/atlas/hooks";
import { deriveLandscape } from "@agentshub/core/atlas/landscape";
import { deriveMatrix, matrixFooterExtra } from "@agentshub/core/atlas/matrix";
import { partsText } from "@agentshub/core/atlas/plural";
import { deriveProject } from "@agentshub/core/atlas/project";
import { deriveScenario, scenarioStep } from "@agentshub/core/atlas/scenario";
import { cardCounts } from "@agentshub/core/atlas/units";
import { parseAtlasUrl, viewUrl, type AtlasUrl, type ViewUrl } from "@agentshub/core/atlas/url";
import { atlasSetOf, atlasViewIds, findNode, viewKinds, type AtlasSet, type AtlasViewId, type RawAtlasSet } from "@agentshub/core/atlas/views";
import { flowchart, seqText, type FlowEdge, type FlowGroup, type FlowNode } from "./mermaid";
import { line, table, type Cell } from "./toon";

/** What `aghub atlas view` hands the bundle on stdin. */
export interface ViewInput {
  /** The site's address of the view: `/atlas/<view>/<path...>` (segments percent-encoded) and its query (`?hide=file&node=...`). */
  path: string;
  search: string;
  /** The hub's raw set, as `atlasSetOf` takes it. */
  set: RawAtlasSet;
  scope: string;
  limit: number;
  /** The command that printed this, without the view's path and `--limit`: the next-step lines extend it. */
  command: string;
  /** The generation the set was read at (its number and instant), null: none at or before the instant read. */
  generation: { id: string; at: string } | null;
}

/** the derivations read the viewport only for band widths; nothing here lays out */
const ctx: CanvasContext = { viewport: { width: 1920, height: 1080 }, diff: null };

const quoteArg = (s: string) => (/^[A-Za-z0-9_.:@/\\-]+$/.test(s) ? s : `"${s.replace(/"/g, '\\"')}"`);

interface Out {
  text: string;
}
const put = (o: Out, s: string) => {
  o.text += s;
};

function capped(o: Out, name: string, fields: readonly string[], rows: readonly (readonly Cell[])[], limit: number, more: (n: number) => string) {
  put(o, table(name, fields, rows.slice(0, limit)));
  if (rows.length > limit) put(o, `more: ${rows.length - limit} not shown${more(rows.length)}\n`);
}

const noteText = (n: NodeNote | undefined): string | null => {
  if (!n) return null;
  const parts: string[] = [];
  if (n.struck) parts.push(`superseded${n.successor ? ` by ${n.successor}` : ""}`);
  if (n.flagWord) parts.push(n.flagWord);
  else if (n.flagIcon) parts.push(n.flagIcon);
  if (n.tag) parts.push(t(n.tag.key, n.tag.args));
  if (n.count !== undefined) parts.push(`${n.count} components`);
  if (n.offSwitch) parts.push(`switch off: ${n.offSwitch}`);
  if (n.deploy) parts.push(n.deploy);
  if (n.access) parts.push(`access hub ${n.access.hub ?? "-"} owner ${n.access.owner ?? "-"}`);
  return parts.length > 0 ? parts.join("; ") : null;
};

const isTables = (i: BandLayoutInput | TableLayoutInput): i is TableLayoutInput => "tables" in i;

/** The footer's words for a canvas: the canvas's own counts (every node and edge it holds), the server's caps, the View totals. */
function canvasFooter(view: AtlasViewId, set: AtlasSet, c: AtlasCanvas, level: string | null): string {
  const counts = { nodes: { total: c.badge.nodes, drawn: c.badge.nodes }, edges: { total: c.badge.edges } } as unknown as Counts;
  return partsText(atlasFooter(view, counts, c.extra, level, { ...set.server, attrsCapped: set.attrsCapped }, c.totals));
}

/** Unknown words in a filter: said, never silently ignored. */
function unknownFilters(o: Out, view: AtlasViewId, url: AtlasUrl, set: AtlasSet) {
  const kinds = new Set([...viewKinds[view], ...set.nodes.map((n) => n.kind), ...(view === "matrix" ? ["direct", "tests", "transitive"] : [])]);
  for (const k of url.hide) if (!kinds.has(k)) put(o, `warning: --hide ${k}: no such kind in the ${view} view (its kinds: ${[...kinds].join(", ")})\n`);
  const edgeKinds = new Set([...atlasEdgeKinds, ...set.edges.map((e) => e.kind)]);
  for (const k of url.hideEdges) if (!edgeKinds.has(k)) put(o, `warning: --hide-edges ${k}: no such edge kind (kinds: ${[...edgeKinds].join(", ")})\n`);
  if (url.diff) put(o, "warning: --diff not shown: the CLI reads one moment; the site's diff compares two (not built here)\n");
  if (url.overlay !== null) put(o, `warning: --overlay ${url.overlay} not shown: the overlays are drawn by the site only (not built here)\n`);
  if (url.q !== null) put(o, "warning: --q not used: search is the site's (not built here)\n");
}

function canvasSection(o: Out, view: AtlasViewId, set: AtlasSet, c: AtlasCanvas, limit: number, more: (n: number) => string) {
  const rows = (name: string, r: readonly { type: string; count: number; checked: boolean }[]) =>
    put(
      o,
      table(
        name,
        ["kind", "count", "shown"],
        r.map((x) => [x.type, x.count, x.checked]),
      ),
    );
  rows("nodeKinds", c.nodeRows);
  rows("edgeKinds", c.edgeRows);
  for (const [name, r] of Object.entries(c.filters)) rows(name, r);
  if (c.chips.length > 0)
    put(
      o,
      table(
        "chips",
        ["id", "label", "count", "on"],
        c.chips.map((x) => [x.id, t(x.label.key, x.label.args), x.count, x.on]),
      ),
    );
  if (c.notPlaced > 0) put(o, `warning: ${c.notPlaced} nodes or edges of the view could not be placed by the view's derivation (the site leaves them out too)\n`);
  const refOf = (id: string) => c.byRef.get(id)?.ref ?? id;
  let groups: FlowGroup[] = [];
  let nodes: FlowNode[];
  let edges: FlowEdge[];
  if (isTables(c.input)) {
    const input = c.input;
    const cols = input.tables.flatMap((x) => x.columns.map((col): Cell[] => [x.name, col.name, col.type, col.key ?? null]));
    capped(
      o,
      "tables",
      ["table", "ref", "columns", "outside", "planned", "note"],
      input.tables.map((x) => [x.name, refOf(x.id), x.columns.length, x.outside === true, x.planned === true, noteText(c.notes.get(x.id))]),
      limit,
      more,
    );
    capped(o, "columns", ["table", "column", "type", "key"], cols, limit, more);
    const names = new Map(input.tables.map((x) => [x.id, x.name]));
    capped(
      o,
      "references",
      ["from", "column", "to", "soft"],
      input.refs.map((r) => [names.get(r.from) ?? r.from, r.fromColumn, names.get(r.to) ?? r.to, r.soft]),
      limit,
      more,
    );
    nodes = input.tables.map((x) => {
      const shown = x.columns.slice(0, 9).map((col) => `${col.name} ${col.type}${col.key ? ` ${col.key.toUpperCase()}` : ""}`);
      const rest = x.columns.length - shown.length;
      return { id: x.id, group: null, label: [x.name, ...shown, ...(rest > 0 ? [`+${rest} more columns`] : [])].join(" | "), planned: x.planned === true };
    });
    edges = input.refs.map((r) => ({ from: r.from, to: r.to, label: r.fromColumn, planned: r.soft }));
  } else {
    const input = c.input;
    const order = new Map(input.groups.map((g, i) => [g.id, i]));
    const byGroup = [...input.nodes].sort((a, b) => (order.get(a.group) ?? 1e9) - (order.get(b.group) ?? 1e9));
    const title = new Map(input.groups.map((g) => [g.id, g.title]));
    const members = new Map<string, number>();
    for (const n of input.nodes) members.set(n.group, (members.get(n.group) ?? 0) + 1);
    put(
      o,
      table(
        "groups",
        ["group", "title", "band", "nodes", "planned"],
        input.groups.map((g) => [g.id, g.title, g.band, members.get(g.id) ?? 0, g.planned === true]),
      ),
    );
    capped(
      o,
      "nodes",
      ["group", "kind", "label", "ref", "degree", "planned", "note"],
      byGroup.map((n) => [title.get(n.group) ?? n.group, n.type, n.name, refOf(n.id), n.degree, n.planned === true, noteText(c.notes.get(n.id))]),
      limit,
      more,
    );
    capped(
      o,
      "edges",
      ["kind", "from", "to", "origin", "planned"],
      input.edges.map((e) => [e.type, refOf(e.from), refOf(e.to), e.origin, e.planned === true]),
      limit,
      more,
    );
    groups = input.groups.map((g) => ({ id: g.id, title: g.title, planned: g.planned === true }));
    nodes = byGroup.map((n) => ({ id: n.id, group: n.group, label: n.name, planned: n.planned === true }));
    edges = input.edges.map((e) => ({ from: e.from, to: e.to, label: e.type, planned: e.planned === true }));
  }
  const flow = flowchart(isTables(c.input) || c.input.axis === "rows" ? "LR" : "TB", groups, nodes, edges);
  const d = flow.drawn;
  put(
    o,
    `mermaid: ${d.piles ? `${d.nodes} piles (one per group: ${nodes.length} nodes are over the ${40} the diagram draws one by one)` : `${d.nodes} nodes`}, ${d.edges} lines${d.edgesLeft > 0 ? `, ${d.edgesLeft} more lines not drawn (the tables above hold every edge up to --limit)` : ""}${d.groupsLeft > 0 ? `, ${d.groupsLeft + 1} groups in "others"` : ""}\n`,
  );
  put(o, "```mermaid\n" + flow.text + "```\n");
}

function selected(o: Out, view: AtlasViewId, set: AtlasSet, name: string, limit: number) {
  const kind = view === "data-model" ? "table" : view === "hooks" ? "hook" : null;
  const n = findNode(set, name, kind);
  if (n === null) {
    put(o, line("selected", `not found: no ${kind ?? "node"} or more than one answers to ${name} (by ref, key, label, then the key's end)`));
    return;
  }
  put(o, line("selected", n.ref));
  put(o, line("label", n.label));
  put(o, line("source", n.source === null ? null : `${n.source.path}${n.source.line !== null ? `:${n.source.line}` : ""}`));
  if (n.sourceChanged) put(o, line("sourceChanged", `${n.sourceChanged.path} at ${n.sourceChanged.at}`));
  if (n.offSwitch) put(o, line("offSwitch", n.offSwitch));
  const attrs = JSON.stringify(n.attrs);
  const cap = 2000;
  put(o, line("attrs", attrs.length > cap ? attrs.slice(0, cap) : attrs));
  if (attrs.length > cap) put(o, `more: attrs cut at ${cap} of ${attrs.length} characters (--json prints the whole set)\n`);
  const touching = set.edges.filter((e) => e.from === n.ref || e.to === n.ref);
  capped(
    o,
    "selectedEdges",
    ["kind", "direction", "other", "origin", "source"],
    touching.map((e) => [e.kind, e.from === n.ref ? "out" : "in", e.from === n.ref ? e.to : e.from, e.origin, e.sourcePath]),
    limit,
    () => "",
  );
}

/** The view as TOON tables and one Mermaid diagram, through the site's own derivation of the view. */
export function renderView(input: ViewInput): string {
  const url = parseAtlasUrl(input.path, input.search);
  if (url.view === null) throw new RangeError(`atlas view: ${input.path} names no view (${atlasViewIds.join(", ")})`);
  return renderSet(atlasSetOf(url.view, input.set), input);
}

/** `renderView` over a set the model already reads (the tests' sets). */
export function renderSet(set: AtlasSet, input: Omit<ViewInput, "set">): string {
  const url = parseAtlasUrl(input.path, input.search);
  if (url.view === null || url.view !== set.view) throw new RangeError(`atlas view: ${input.path} is not the ${set.view} view`);
  const view = url.view;
  const v: ViewUrl = viewUrl(url);
  const limit = Math.max(1, Math.floor(input.limit));
  const pathArgs = url.path.map(quoteArg).join(" ");
  const cmd = (path: string) => `${input.command.replace("{path}", path).replace(/\s+/g, " ").trim()}`;
  const more = (total: number) => ` (all: ${cmd(pathArgs)} --limit ${Math.min(Math.max(total, limit * 2), 2000)})`;
  const o: Out = { text: "" };
  put(o, line("view", view));
  if (url.path.length > 0) put(o, line("path", url.path.join("/")));
  put(o, line("scope", input.scope));
  put(o, line("generation", input.generation === null ? null : `${input.generation.id} at ${input.generation.at}`));
  if (set.asOf !== null) put(o, line("asOf", set.asOf));
  if (input.generation === null) put(o, `note: no Atlas generation ${set.asOf !== null ? "at or before that instant" : "yet"} in this scope (aghub atlas push --config <file> --write, or aghub atlas refresh)\n`);
  if (set.nodes.length === 0) put(o, `note: the ${view} view holds no node in scope ${input.scope}\n`);
  unknownFilters(o, view, url, set);

  switch (view) {
    case "matrix": {
      const m = deriveMatrix(set, v);
      put(o, line("mode", m.mode));
      put(o, line("counts", partsText(atlasFooter("matrix", null, matrixFooterExtra(m), null, { ...set.server, attrsCapped: set.attrsCapped }, cardCounts("matrix", set)))));
      put(
        o,
        table(
          "kinds",
          ["kind", "count", "shown"],
          m.kinds.map((k) => [k.type, k.count, k.checked]),
        ),
      );
      put(
        o,
        table(
          "chips",
          ["id", "count", "on"],
          m.chips.map((c) => [c.id, c.count, c.on]),
        ),
      );
      if (m.capped.rows > 0 || m.capped.cols > 0) put(o, `warning: the matrix holds 200 headers a side: ${m.capped.rows} rows and ${m.capped.cols} columns left out (as on the site)\n`);
      capped(
        o,
        "rows",
        ["id", "label", "error"],
        m.rows.map((r) => [r.id, r.label, r.error]),
        limit,
        more,
      );
      capped(
        o,
        "cols",
        ["id", "label", "note", "error", "warning"],
        m.cols.map((c) => [c.id, c.label, c.note ?? null, c.error === true, c.warning === true]),
        limit,
        more,
      );
      const label2 = new Map([...m.rows, ...m.cols].map((x) => [x.id, x.label]));
      const cells = url.row !== null || url.col !== null ? m.cells.filter((c) => (url.row === null || c.row === url.row) && (url.col === null || c.col === url.col)) : m.cells;
      if (url.row !== null || url.col !== null) put(o, line("selected", `row ${url.row ?? "any"}, column ${url.col ?? "any"}: ${cells.length} cells`));
      capped(
        o,
        "cells",
        ["row", "col", "kind", "loop"],
        cells.map((c) => [label2.get(c.row) ?? c.row, label2.get(c.col) ?? c.col, c.kind, c.loop ? c.loop.join(" > ") : null]),
        limit,
        more,
      );
      const ids = new Set(cells.flatMap((c) => [c.row, c.col]));
      const flow = flowchart(
        "LR",
        [],
        [...ids].map((id) => ({ id, group: null, label: label2.get(id) ?? id, planned: false })),
        cells.map((c) => ({ from: c.row, to: c.col, label: c.kind, planned: c.kind === "transitive" })),
      );
      const d = flow.drawn;
      put(o, `mermaid: ${d.piles ? `${d.nodes} piles` : `${d.nodes} nodes`}, ${d.edges} lines${d.edgesLeft > 0 ? `, ${d.edgesLeft} more not drawn` : ""}\n`);
      put(o, "```mermaid\n" + flow.text + "```\n");
      break;
    }
    case "dynamic": {
      const scenarios = set.nodes.filter((n) => n.kind === "scenario").sort((a, b) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0));
      capped(
        o,
        "scenarios",
        ["key", "label"],
        scenarios.map((s) => [s.key, s.label]),
        limit,
        more,
      );
      const shownLimit = url.steps ?? scenarioStep;
      const s = deriveScenario(set, v, shownLimit, url.step);
      put(o, line("scenario", url.path[0] ?? scenarios[0]?.key ?? null));
      if (url.path[0] !== undefined && s.total === 0) put(o, `note: no scenario ${url.path[0]} with steps in this set (the scenarios above are the ones there are)\n`);
      else if (s.total === 0 && scenarios.length > 1) put(o, `note: the first scenario by key has no steps; name another: ${cmd("<key>")}\n`);
      put(
        o,
        line(
          "counts",
          partsText(
            atlasFooter(
              "dynamic",
              null,
              { participants: s.actors.length, shown: s.shown, steps: s.total, sectionsShown: s.sections.shown, sections: s.sections.total },
              null,
              { ...set.server, attrsCapped: set.attrsCapped },
              cardCounts("dynamic", set),
            ),
          ),
        ),
      );
      put(
        o,
        table(
          "actors",
          ["id", "label", "planned"],
          s.actors.map((a) => [a.id, a.label, a.planned]),
        ),
      );
      const steps = s.messages.flatMap((m) => ("section" in m ? [] : [m]));
      put(
        o,
        table(
          "steps",
          ["n", "from", "to", "label", "state", "file", "line"],
          steps.map((m) => [m.n, m.from, m.to, m.label, m.state ?? null, m.file, m.line]),
        ),
      );
      if (s.total > s.shown) put(o, `more: ${s.total - s.shown} steps not shown (all: ${cmd(pathArgs)} --steps ${s.total})\n`);
      if (url.step !== null) {
        const hit = steps.find((m) => m.n === url.step);
        put(o, line("selected", hit ? `step ${hit.n}: ${hit.from} -> ${hit.to} ${hit.label}` : `not found: step ${url.step} (the scenario has ${s.total})`));
      }
      const alias = new Map(s.actors.map((a, i) => [a.id, `a${i}`]));
      const seq = ["sequenceDiagram", ...s.actors.map((a, i) => `  participant a${i} as ${seqText(a.label)}`)];
      for (const m of s.messages) {
        if ("section" in m) {
          if (s.actors.length > 0) seq.push(`  Note over a0,a${s.actors.length - 1}: ${seqText(m.section)}`);
          continue;
        }
        const from = alias.get(m.from);
        const to = alias.get(m.to);
        if (from === undefined || to === undefined) continue;
        seq.push(`  ${from}->>${to}: ${seqText(`${m.n}. ${m.label}${m.state ? ` (${m.state})` : ""}`)}`);
      }
      put(o, `mermaid: ${s.actors.length} participants, ${s.shown} steps\n`);
      put(o, "```mermaid\n" + seq.join("\n") + "\n```\n");
      break;
    }
    default: {
      let canvas: AtlasCanvas;
      let level: string | null = null;
      if (view === "project") {
        const keys = new Map<string, number>();
        for (const n of set.nodes) for (const k of n.projectKeys) keys.set(k, (keys.get(k) ?? 0) + 1);
        put(
          o,
          table(
            "projects",
            ["key", "nodes"],
            [...keys.entries()].sort((a, b) => (a[0] < b[0] ? -1 : 1)).map(([k, n]) => [k, n]),
          ),
        );
        if (url.path[0] === undefined) put(o, `note: name a project to draw it: ${cmd(`${[...keys.keys()][0] ?? "<key>"}`)} (then a level: context, container, component <container> [<module> [<component>]], code)\n`);
        const p = deriveProject(set, v, ctx);
        canvas = p.canvas;
        level = p.level;
        put(o, line("level", p.level));
        put(
          o,
          table(
            "crumbs",
            ["label", "path"],
            p.crumbs.map((c) => [c.label, c.path.join("/")]),
          ),
        );
      } else if (view === "data-model") {
        const d = deriveDataModel(set, v, ctx);
        canvas = d.canvas;
        level = d.level;
        put(o, line("level", d.level));
        if (d.level === "modules") put(o, `note: open a module for its columns: ${cmd("<module>")}\n`);
      } else if (view === "landscape") canvas = deriveLandscape(set, v, ctx);
      else if (view === "deployment") canvas = deriveDeployment(set, v, ctx);
      else if (view === "decisions") canvas = deriveDecisions(set, v, ctx);
      else canvas = deriveHooks(set, v, ctx);
      put(o, line("counts", canvasFooter(view, set, canvas, level)));
      canvasSection(o, view, set, canvas, limit, more);
    }
  }
  if (url.node !== null) selected(o, view, set, url.node, limit);
  return o.text;
}

export const viewIds: readonly AtlasViewId[] = atlasViewIds;

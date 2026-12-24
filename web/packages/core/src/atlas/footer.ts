import type { ServerCaps } from "../graph/footer";
import { viewNodeCap, viewEdgeCap } from "./caps";
import type { Counts, GraphLayout, Id, SelectedLayout } from "../layout/types";
import { t } from "../i18n/t";
import { pl, pl2, type AtlasKey, type AtlasPart } from "./plural";
import type { AtlasUnit } from "./units";
import type { AtlasViewId } from "./views";

/** A footer part; `totals` marks the parts of the "View totals" line (D180), after the level's own counts. */
export interface AtlasFooterPart extends AtlasPart {
  totals?: true;
}

const whole = (n: number | undefined) => Math.max(0, Math.floor(n ?? 0));
const levelKeys: Readonly<Record<string, AtlasKey>> = {
  far: "atlas.footer.level.far",
  middle: "atlas.footer.level.middle",
  modules: "atlas.footer.level.modules",
  columns: "atlas.footer.level.columns",
  context: "atlas.footer.level.context",
  container: "atlas.footer.level.container",
  component: "atlas.footer.level.component",
  code: "atlas.footer.level.code",
};

/**
 * The footer of a view as parts, in order: the view's counts (canvas views from the layout's counts, matrix and scenario
 * from `extra`), the server's caps, then the View totals (D180), marked when the server cut the attributes.
 */
export function atlasFooter(view: AtlasViewId, c: Counts | null, extra: Readonly<Record<string, number>>, level: string | null, server: ServerCaps & { attrsCapped?: boolean }, totals: readonly AtlasUnit[]): AtlasFooterPart[] {
  const out: AtlasFooterPart[] = [];
  const x = (k: string) => whole(extra[k]);
  if (view === "matrix") {
    const projects = x("projects");
    if (extra.packages !== undefined) out.push({ key: pl2("atlas.footer.grid", projects, x("packages")), args: { projects, packages: x("packages") } });
    else out.push({ key: pl("atlas.footer.projects", projects), args: { projects } });
    // cells count dependencies, never the View totals' reference edges (D180)
    out.push({ key: pl("atlas.footer.dependencies", x("dependencies")), args: { count: x("dependencies") } });
    out.push({ key: "atlas.footer.directTransitive", args: { direct: x("direct"), transitive: x("transitive") } });
    // packages mode ends on version conflicts, projects mode on cycles and the projects on them
    if (extra.packages !== undefined) out.push({ key: pl("atlas.footer.conflicts", x("conflicts")), args: { count: x("conflicts") } });
    else if (x("cycles") === 0) out.push({ key: "atlas.footer.cycles.none", args: {} });
    else out.push({ key: pl("atlas.footer.cycles", x("cycles")), args: { count: x("cycles"), projects: x("cycleProjects") } });
  } else if (view === "dynamic") {
    out.push({ key: pl("atlas.footer.participants", x("participants")), args: { count: x("participants") } });
    out.push({ key: pl("atlas.footer.steps", x("steps")), args: { shown: Math.min(x("shown"), x("steps")), total: x("steps") } });
    out.push({ key: pl("atlas.footer.sections", x("sections")), args: { shown: Math.min(x("sectionsShown"), x("sections")), total: x("sections") } });
  } else if (c !== null) {
    const nodes = whole(c.nodes.total);
    if (extra.groups !== undefined) out.push({ key: pl2("atlas.footer.nodesInGroups", nodes, x("groups")), args: { count: nodes, groups: x("groups") } });
    else out.push({ key: pl("atlas.footer.nodes", nodes), args: { count: nodes } });
    out.push({ key: pl("atlas.footer.edges", whole(c.edges.total)), args: { count: whole(c.edges.total) } });
    if (c.nodes.drawn < c.nodes.total) out.push({ key: pl("atlas.footer.drawn", whole(c.nodes.drawn)), args: { count: whole(c.nodes.drawn) } });
    if (view === "deployment") {
      out.push({ key: pl("atlas.footer.mismatches", x("mismatches")), args: { count: x("mismatches") } });
      out.push({ key: "atlas.footer.observedOnly", args: { count: x("observedOnly") } });
      out.push({ key: "atlas.footer.declaredOnly", args: { count: x("declaredOnly") } });
    }
    const lk = level === null ? undefined : levelKeys[level];
    if (lk !== undefined) out.push({ key: lk, args: {} });
  }
  if (server.nodesCapped) out.push({ key: "atlas.footer.nodesCapped", args: { count: viewNodeCap } });
  if (server.edgesCapped) out.push({ key: "atlas.footer.edgesCapped", args: { shown: viewEdgeCap, total: Math.max(whole(server.edgesTotal), viewEdgeCap) } });
  if (totals.length > 0) {
    out.push({ key: "atlas.footer.totals", args: {}, totals: true });
    for (const u of totals) out.push({ key: pl(`atlas.unit.${u.unit}`, u.count), args: { count: whole(u.count) }, totals: true });
    if (server.attrsCapped === true) out.push({ key: "atlas.footer.attrsCapped", args: {}, totals: true });
  }
  return out;
}

/** The distinct input edges the lines carry. */
const carried = (lines: Iterable<{ ids: readonly Id[] }>) => {
  const s = new Set<Id>();
  for (const l of lines) for (const id of l.ids) s.add(id);
  return s.size;
};

/**
 * "showing X of Y edges": X carried by drawn lines, Y the view's total; the tooltip names the held-back buckets. With a
 * selection it counts that node's edges; in diff mode, held-back marked edges are reported.
 */
export function capLine(l: GraphLayout, sel: SelectedLayout | null, selected: { id: Id; name: string } | null, heldMarked: number): AtlasPart & { more: AtlasPart[]; tooltip: string } {
  const e = l.counts.edges;
  const more: AtlasPart[] = heldMarked > 0 ? [{ key: pl("atlas.cap.heldMarked", heldMarked), args: { count: whole(heldMarked) } }] : [];
  const held: [number, "atlas.cap.tip.inside" | "atlas.cap.tip.jump" | "atlas.cap.tip.cap" | "atlas.cap.tip.quiet"][] = [
    [e.held.inside, "atlas.cap.tip.inside"],
    [e.held.jump, "atlas.cap.tip.jump"],
    [e.held.cap, "atlas.cap.tip.cap"],
    [e.held.quiet, "atlas.cap.tip.quiet"],
  ];
  const named = held.filter(([n]) => n > 0).map(([n, base]) => t(pl(base, n), { count: n }));
  const heldTip = named.length === 0 ? t("atlas.cap.tip.none") : `${t("atlas.cap.tip.head")} ${named.join(t("atlas.footer.join"))}`;
  // plates with no free place are reported first
  const lost = sel?.dropped ?? 0;
  const tooltip = lost > 0 && selected === null ? [t(pl("atlas.cap.tip.labelsLost", lost), { count: lost }), ...(named.length > 0 ? [heldTip] : [])].join(" ") : heldTip;
  if (sel !== null && selected !== null) {
    const mine = (x: { a: Id; b: Id }) => x.a === selected.id || x.b === selected.id;
    const total = carried([...l.lines, ...l.jumps, ...(l.selectLines ?? [])].filter(mine));
    const shown = Math.min(carried(sel.lines.filter((x) => x.tone === "selected")), total);
    // the line counts edges, so edges without a plate are only in the tooltip
    const plated = new Set(sel.labels.map((x) => x.line));
    const bare = Math.max(0, total - carried(sel.lines.filter((x) => x.tone === "selected" && plated.has(x.id))));
    return { key: pl("atlas.cap.selected", total), args: { shown, total, name: selected.name }, more, tooltip: bare > 0 ? t(pl("atlas.cap.tip.noPlate", bare), { count: bare }) : tooltip };
  }
  const total = whole(e.total);
  const shown = Math.min(whole(e.drawn + e.aggregated), total);
  // every edge waits for a selection: say that, not "0 of N"
  if (shown === 0 && total > 0 && e.held.jump + e.held.cap + e.held.quiet >= e.total) return { key: pl("atlas.cap.onSelect", total), args: { total }, more, tooltip };
  return { key: pl("atlas.cap.showing", total), args: { shown, total }, more, tooltip };
}

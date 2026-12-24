import { useEffect, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { FilterRow } from "@agentshub/core/graph/view";
import { kindFaceOf } from "@agentshub/core/graph/vocab";
import { kindTitle, landscapeBands } from "@agentshub/core/atlas/landscape";
import { atlasViews, type AtlasSet, type AtlasViewId } from "@agentshub/core/atlas/views";
import { FilterList, type FilterListRow } from "../ui/FilterList";
import { Freshness } from "../ui/Freshness";
import { WorkMarker } from "../ui/ProjectBadge";
import { ToolWindow } from "../ui/ToolWindow";
import { Tree, type TreeNode } from "../ui/Tree";
import { Icon } from "../ui/ui";
import { grouped, staleReason } from "./atlasText";
import type { AtlasFilterKey, AtlasFilters, AtlasHomeData } from "./types";

/** Fallback rows until the open view sends its filters (D18). */
export function kindRows(kinds: readonly string[], hidden: readonly string[]): FilterRow<string>[] {
  const counts = new Map<string, number>();
  for (const k of kinds) counts.set(k, (counts.get(k) ?? 0) + 1);
  return [...counts.entries()].sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0)).map(([type, count]) => ({ type, count, checked: !hidden.includes(type) }));
}

/** Thirteen kinds in band order, zero counts kept; any other kind is not on the landscape and has no row. */
export function landscapeKindRows(kinds: readonly string[], hidden: readonly string[]): FilterRow<string>[] {
  const named = landscapeBands.flat();
  const counts = new Map<string, number>(named.map((k) => [k, 0]));
  for (const k of kinds) if (counts.has(k)) counts.set(k, (counts.get(k) ?? 0) + 1);
  return [...counts.entries()].map(([type, count]) => ({ type, count, checked: !hidden.includes(type) }));
}

export const canvasViews: ReadonlySet<AtlasViewId> = new Set(atlasViews.filter((v) => v.canvas === "bands" || v.canvas === "tables").map((v) => v.id));

export function fallbackFilters(view: AtlasViewId, set: AtlasSet, hide: readonly string[], hideEdges: readonly string[]): AtlasFilters {
  return {
    nodes:
      view === "landscape"
        ? landscapeKindRows(
            set.nodes.map((n) => n.kind),
            hide,
          )
        : undefined,
    edges: canvasViews.has(view)
      ? kindRows(
          set.edges.map((e) => e.kind),
          hideEdges,
        )
      : undefined,
  };
}

export interface AtlasTreeProject {
  key: string;
  name: string;
  colourSlot: number | null;
  work: boolean;
  confirmed: boolean;
}

export interface AtlasSidebarProps {
  home: AtlasHomeData | null;
  view: AtlasViewId | null;
  filters: AtlasFilters | null;
  onOpen: (view: AtlasViewId | null) => void;
  projects?: readonly AtlasTreeProject[] | null;
  path?: readonly string[];
  scope?: string | null;
  scenarios?: readonly { key: string; label: string }[] | null;
  onOpenAt?: (view: AtlasViewId, path: string[]) => void;
  onToggle: (key: AtlasFilterKey, value: string, shown: boolean) => void;
  onReset?: () => void;
  collapsed: boolean;
  onCollapse: (collapsed: boolean) => void;
}

function Filter(p: { title: string; rows: readonly FilterRow<string>[]; badge: string; icons: boolean; label?: (type: string) => string; onChange: (value: string, shown: boolean) => void }) {
  const sum = p.rows.filter((r) => r.checked).reduce((n, r) => n + r.count, 0);
  const rows: FilterListRow[] = p.rows.map((r) => {
    const face = p.icons ? kindFaceOf(r.type, false) : null;
    return { id: r.type, word: p.label ? p.label(r.type) : r.type, count: grouped(r.count), checked: r.checked, disabled: r.disabled, family: face?.family, icon: face?.icon, data: { "data-kind": r.type, "data-count": r.count } };
  });
  return <FilterList id={p.badge} block="ah-atlas" title={p.title} badge={grouped(sum)} rows={rows} onChange={p.onChange} />;
}

const childId = (view: AtlasViewId, key: string) => `${view}:${key}`;

export function AtlasSidebar(p: AtlasSidebarProps) {
  const stale = new Map((p.home?.cards ?? []).map((c) => [c.view, staleReason(c.stale)]));
  const projects = p.projects ?? [];
  const scenarios = p.scenarios ?? p.home?.scenarios ?? [];
  const [open, setOpen] = useState<ReadonlySet<string>>(() => new Set(["project"]));
  const children = (view: AtlasViewId): TreeNode[] | undefined =>
    view === "project"
      ? projects.map((x) => ({ id: childId("project", x.key), label: x.name, color: x.confirmed ? x.colourSlot : null, unconfirmed: !x.confirmed, end: x.work ? <WorkMarker /> : undefined }))
      : view === "dynamic"
        ? scenarios.map((s) => ({ id: childId("dynamic", s.key), label: s.label }))
        : undefined;
  const nodes: TreeNode[] = atlasViews.map((v) => {
    const reason = stale.get(v.id);
    return { id: v.id, label: t(v.titleKey), icon: v.icon, end: reason ? <Freshness state="check" title={reason} /> : undefined, children: children(v.id) };
  });
  const head = p.path?.[0] ?? (p.view === "dynamic" ? scenarios.map((s) => s.key).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0))[0] : undefined);
  const selected =
    p.view === null
      ? "home"
      : p.view === "project" && head !== undefined && projects.some((x) => x.key === head)
        ? childId("project", head)
        : p.view === "dynamic" && head !== undefined && scenarios.some((s) => s.key === head)
          ? childId("dynamic", head)
          : p.view;
  // With no project in scope the Project row opens nothing but stays selectable, so the arrows go on from it.
  const [cursor, setCursor] = useState<string | null>(null);
  useEffect(() => setCursor(null), [selected]);
  const expanded = new Set(open);
  if (selected.includes(":")) expanded.add(selected.slice(0, selected.indexOf(":")));
  const expand = (id: string, on: boolean) =>
    setOpen((was) => {
      const next = new Set(was);
      if (on) next.add(id);
      else next.delete(id);
      return next;
    });
  const pick = (id: string) => {
    setCursor(null);
    if (id === "home") return p.onOpen(null);
    const at = id.indexOf(":");
    if (at > 0) return p.onOpenAt?.(id.slice(0, at) as AtlasViewId, [id.slice(at + 1)]);
    if (id === "project" && projects.length > 0) {
      if (p.scope && p.onOpenAt) return p.onOpenAt("project", [p.scope]);
      setCursor("project");
      return expand("project", true);
    }
    if (id === "dynamic") expand("dynamic", true);
    p.onOpen(id as AtlasViewId);
  };
  const f = p.view !== null ? p.filters : null;
  return (
    <ToolWindow
      title={t("atlasFrame.home")}
      collapsible
      collapsed={p.collapsed}
      onCollapse={p.onCollapse}
      actions={
        <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon" aria-label={t("atlasFrame.resetFilters")} title={t("atlasFrame.resetFilters")} data-atlas-reset="" disabled={!p.onReset} onClick={p.onReset}>
          <Icon name="undo" />
        </button>
      }
    >
      <Tree
        label={t("atlasFrame.viewsTree")}
        nodes={[{ id: "home", label: t("atlasFrame.homeNode"), icon: "services" }, ...nodes]}
        selectedId={cursor ?? selected}
        onSelect={pick}
        expanded={expanded}
        onExpand={expand}
        onOpen={(n) => pick(n.id)}
      />
      {f?.nodes && <Filter title={t("atlasFrame.nodeKinds")} badge="nodes" icons label={kindTitle} rows={f.nodes} onChange={(v, on) => p.onToggle("hide", v, on)} />}
      {f?.edges && <Filter title={t("atlasFrame.edgeKinds")} badge="edges" icons={false} rows={f.edges} onChange={(v, on) => p.onToggle("hideEdges", v, on)} />}
      {f?.groups?.map((g) => (
        <Filter key={g.id} title={t(g.title.key, g.title.args)} badge={g.id} icons={false} rows={g.rows} onChange={(v, on) => p.onToggle(g.key, v, on)} />
      ))}
    </ToolWindow>
  );
}

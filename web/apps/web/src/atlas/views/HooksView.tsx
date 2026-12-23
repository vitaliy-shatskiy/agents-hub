import { useEffect, useMemo, useRef } from "react";
import { budgetText, deriveHooks, hookFacts, hookFiles, hookRuleCounts, hookScope, relatedHooks } from "@agentshub/core/atlas/hooks";
import { pl } from "@agentshub/core/atlas/plural";
import { defaultAtlasUrl } from "@agentshub/core/atlas/url";
import { opened } from "@agentshub/core/atlas/selection";
import { t } from "@agentshub/core/i18n/t";
import type { Id, ZoomLevel } from "@agentshub/core/layout/types";
import { Icon } from "../../ui/ui";
import type { AtlasCanvasProps } from "../types";
import { CanvasStage } from "./canvasStage";

import { mapFaces, mapLevels, useMapView } from "./mapView";

const effectFamily: Readonly<Record<string, 1 | 2 | 5>> = { deny: 2, context: 1, observe: 5 };

export function HooksView(p: AtlasCanvasProps) {
  const m = useMapView(
    p,
    "hooks",
    deriveHooks,
    (c) => [
      ...(c.filters.effects ? [{ id: "effects", title: { key: "atlasMaps.effects" as const, args: {} }, key: "effects" as const, rows: c.filters.effects }] : []),
      ...(c.filters.impl ? [{ id: "impl", title: { key: "atlasMaps.impl" as const, args: {} }, key: "impl" as const, rows: c.filters.impl }] : []),
    ],
    (n) => {
      if (n.kind !== "hook") return null;
      const count = relatedHooks(p.set, n.ref).size - 1;
      return t(pl("atlas.hooks.shares", count), { count, name: n.label || n.key });
    },
  );
  // The pipeline draws no lines: a selection dims the hooks that share no rule with it.
  const laid = useMemo(() => (m.laid.view.lines.length === 0 && m.laid.view.labels.length === 0 ? m.laid : { ...m.laid, view: { ...m.laid.view, lines: [], labels: [] } }), [m.laid]);
  const selected = m.laid.selectedId === null ? null : (m.canvas.byRef.get(m.laid.selectedId) ?? null);
  const dimmed = useMemo(() => {
    if (!selected || selected.kind !== "hook") return null;
    const keep = relatedHooks(p.set, selected.ref);
    const out = new Set<Id>();
    for (const [id, n] of m.canvas.byRef) if (n.kind === "hook" && !keep.has(n.ref)) out.add(id);
    return out;
  }, [selected, p.set, m.canvas]);
  const rules = useMemo(() => hookRuleCounts(p.set), [p.set]);
  const faces = useMemo(() => {
    const out = mapFaces(m.canvas, m.laid, dimmed);
    for (const [id, n] of m.canvas.byRef) {
      const face = out.get(id);
      if (!face || n.kind !== "hook") continue;
      const f = hookFacts(n);
      const budget = budgetText(f.budgetMs);
      const count = rules.get(n.ref) ?? 0;
      const enforces = t(pl("atlas.hooks.rules", count), { count });
      const scope =
        hookFiles(n)
          .map(hookScope)
          .find((x) => x !== null) ?? null;
      const tail = scope === null ? t("atlas.hooks.sub", { matcher: "", budget }) : t("atlas.hooks.subScope", { matcher: "", budget, scope: t(`atlas.hooks.scope.${scope}`) });
      out.set(id, {
        ...face,
        icon: f.impl === "host" ? "services" : "terminal",
        family: effectFamily[f.effect] ?? face.family,
        subtitle: f.matcher + tail,
        sub: (
          <>
            <span className="ah-mono">{f.matcher}</span>
            {tail}
          </>
        ),
        ...(f.effect in effectFamily ? { tag: f.effect } : {}),
        tooltip: [face.tooltip, f.impl, enforces].join(t("atlasMaps.tipJoin")),
        end: (
          <>
            {face.end}
            <span className="ah-badge" title={enforces}>
              {count}
            </span>
          </>
        ),
      });
    }
    for (const g of m.laid.layout.groups) {
      const face = out.get(g.id);
      const event = g.id.startsWith("event:") ? g.id.slice("event:".length) : null;
      if (face && event !== null && face.title.startsWith(event)) out.set(g.id, { ...face, title: event, subtitle: face.title.slice(event.length).replace(/^[^\p{L}\p{N}]+/u, "") });
    }
    return out;
  }, [m.canvas, m.laid, dimmed, rules]);
  const legend = useMemo(
    () => [
      { viz: 2 as const, label: t("atlasMaps.legend.deny") },
      { viz: 1 as const, label: t("atlasMaps.legend.context") },
      { viz: 5 as const, label: t("atlasMaps.legend.observe") },
      { kind: "icon" as const, icon: "terminal" as const, label: t("atlasMaps.legend.script") },
      { kind: "icon" as const, icon: "services" as const, label: t("atlasMaps.legend.host") },
      { kind: "box" as const, state: "planned" as const, label: t("atlasMaps.legend.planned") },
      { kind: "icon" as const, icon: "time" as const, color: "var(--warning)", label: t("atlasMaps.legend.changed") },
    ],
    [],
  );
  const openInLandscape = (ref: string) => m.write(opened({ ...defaultAtlasUrl("landscape"), node: ref, project: p.url.project, org: p.url.org }), true);
  const onOpen = (id: Id) => {
    const n = m.canvas.byRef.get(id);
    if (n?.kind === "hook") openInLandscape(n.ref);
    else if (!n) m.openStack(id);
  };

  const hookRef = selected?.kind === "hook" ? selected.ref : null;
  const hookEvent = selected?.kind === "hook" ? hookFacts(selected).event : "";
  // A single string, so the effect below runs again only when the files change.
  const hookIn =
    selected?.kind === "hook"
      ? hookFiles(selected)
          .map((path) => (hookScope(path) === null ? path : t("atlas.hooks.file", { path, scope: t(`atlas.hooks.scope.${hookScope(path) as "user"}`) })))
          .join("\n")
      : "";
  const inspector = useRef(p.onInspector);
  inspector.current = p.onInspector;
  const open = useRef(openInLandscape);
  open.current = openInLandscape;
  useEffect(() => {
    inspector.current(
      m.stack !== null ? (
        m.stack
      ) : hookRef === null ? null : (
        <>
          <dl className="ah-props">
            {hookIn !== "" && (
              <>
                <dt>{t("atlas.hooks.installed")}</dt>
                <dd data-hook-installed="" style={{ whiteSpace: "pre-line" }}>
                  {hookIn}
                </dd>
              </>
            )}
            <dt>{t("atlas.hooks.runsLabel")}</dt>
            <dd data-hook-runs="">{t("atlas.hooks.runs", { event: hookEvent })}</dd>
          </dl>
          <button type="button" className="ah-btn ah-btn--sm" data-open-landscape="" onClick={() => open.current(hookRef)}>
            <Icon name="connected" />
            {t("atlasMaps.openInLandscape")}
          </button>
        </>
      ),
    );
  }, [hookRef, hookEvent, hookIn, m.stack]);
  useEffect(() => () => inspector.current(null), []);

  return (
    <CanvasStage
      label={t("atlasMaps.canvas.hooks")}
      canvas={m.canvas}
      laid={laid}
      faces={faces}
      legend={legend}
      levels={mapLevels}
      level={p.url.zoom}
      onLevel={(id) => m.setZoom(id as ZoomLevel)}
      onFit={m.fit}
      onSelect={m.select}
      onOpen={onOpen}
      onZoom={m.zoomBy}
      onKey={m.onKey}
      onViewport={p.onViewport}
      url={p.url}
      onWrite={m.write}
      minimap={false}
      scroll="y"
    />
  );
}

import { useEffect, useMemo, useRef } from "react";
import { decisionAttrs } from "@agentshub/core/atlas/attrs";
import { deriveDecisions } from "@agentshub/core/atlas/decisions";
import type { AtlasNode } from "@agentshub/core/atlas/views";
import { t } from "@agentshub/core/i18n/t";
import type { ZoomLevel } from "@agentshub/core/layout/types";
import { Chip } from "../../ui/Chip";
import type { AtlasCanvasProps } from "../types";
import { CanvasStage } from "./canvasStage";

import { mapFaces, mapLevels, useMapView } from "./mapView";

function nameOf(n: AtlasNode): string {
  const label = n.label || n.key;
  if (n.kind === "decision") {
    const r = decisionAttrs(n.attrs);
    return r.ok && r.value.summary ? `${label} ${r.value.summary}` : label;
  }
  const cut = Math.max(label.lastIndexOf("/"), label.lastIndexOf("\\"));
  return cut >= 0 && cut < label.length - 1 ? label.slice(cut + 1) : label;
}

export function DecisionsView(p: AtlasCanvasProps) {
  const m = useMapView(p, "decisions", deriveDecisions, (c) => (c.filters.states ? [{ id: "states", title: { key: "atlasMaps.states" as const, args: {} }, key: "hideStates" as const, rows: c.filters.states }] : undefined));
  const faces = useMemo(() => {
    const out = mapFaces(m.canvas, m.laid, null, nameOf);
    for (const [id, n] of m.canvas.byRef) {
      const face = out.get(id);
      if (face && n.kind !== "decision" && nameOf(n) !== (n.label || n.key)) out.set(id, { ...face, marks: [...(face.marks ?? []), n.label || n.key] });
    }
    return out;
  }, [m.canvas, m.laid]);
  const legend = useMemo(
    () =>
      // The legend's own marks: the node kinds are the left column's rows.
      [
        { kind: "box" as const, label: t("atlasMaps.legend.inCode") },
        { kind: "icon" as const, icon: "history" as const, label: t("atlasMaps.legend.superseded") },
        { kind: "icon" as const, icon: "disconnected" as const, label: t("atlasMaps.legend.uncited") },
        { kind: "icon" as const, icon: "warning" as const, color: "var(--warning)", label: t("atlasMaps.legend.citesSuperseded") },
        { kind: "icon" as const, icon: "time" as const, color: "var(--warning)", label: t("atlasMaps.legend.changed") },
        { kind: "icon" as const, icon: "more-options" as const, label: t("atlasMaps.legend.more") },
      ],
    [],
  );
  const onOpen = m.openStack;

  const selectedId = m.laid.selectedId;
  const note = selectedId === null ? undefined : m.canvas.notes.get(selectedId);
  const successor = note?.struck ? (note.successor ?? null) : undefined;
  const inspector = useRef(p.onInspector);
  inspector.current = p.onInspector;
  useEffect(() => {
    inspector.current(
      m.stack !== null ? (
        m.stack
      ) : successor === undefined ? null : (
        <div data-successor="">
          <p className="ah-atlas__chips">
            <Chip icon="history">{successor === null ? t("atlasMaps.superseded") : t("atlas.decisions.successor", { successor })}</Chip>
          </p>
          <dl className="ah-props">
            <dt>{t("atlasMaps.state")}</dt>
            <dd data-state="">{successor === null ? t("atlasMaps.superseded") : t("atlasMaps.tip.superseded", { successor })}</dd>
          </dl>
        </div>
      ),
    );
  }, [successor, m.stack]);
  useEffect(() => () => inspector.current(null), []);

  return (
    <CanvasStage
      label={t("atlasMaps.canvas.decisions")}
      canvas={m.canvas}
      laid={m.laid}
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
    />
  );
}

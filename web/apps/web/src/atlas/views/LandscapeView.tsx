import { useEffect, useMemo, useRef } from "react";
import { deriveLandscape } from "@agentshub/core/atlas/landscape";
import { t } from "@agentshub/core/i18n/t";
import type { ZoomLevel } from "@agentshub/core/layout/types";
import type { AtlasCanvasProps } from "../types";
import { CanvasStage } from "./canvasStage";
import { mapFaces, mapLegend, mapLevels, useMapView } from "./mapView";

export function LandscapeView(p: AtlasCanvasProps) {
  const m = useMapView(p, "landscape", deriveLandscape);
  const faces = useMemo(() => mapFaces(m.canvas, m.laid), [m.canvas, m.laid]);
  const legend = useMemo(() => mapLegend([{ kind: "icon", icon: "briefcase", label: t("atlasMaps.legend.work") }]), []);
  const onOpen = m.openStack;
  const inspector = useRef(p.onInspector);
  inspector.current = p.onInspector;
  useEffect(() => inspector.current(m.stack), [m.stack]);
  useEffect(() => () => inspector.current(null), []);
  return (
    <CanvasStage
      label={t("atlasMaps.canvas.landscape")}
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

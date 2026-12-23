import { useMemo } from "react";
import { deployAttrs } from "@agentshub/core/atlas/attrs";
import type { BandLayoutInput } from "@agentshub/core/layout/bands";
import { deriveDeployment } from "@agentshub/core/atlas/deployment";
import { partsText } from "@agentshub/core/atlas/plural";
import { changedView } from "@agentshub/core/atlas/selection";
import { t } from "@agentshub/core/i18n/t";
import type { ZoomLevel } from "@agentshub/core/layout/types";
import { Chip } from "../../ui/Chip";
import type { AtlasCanvasProps } from "../types";
import { CanvasStage, CapLine, facesOf, useFooter, useLaidOut, useToolbar } from "./canvasStage";
import { isStack, saidFaces, selected as selectedUrl, stackOpened, useStackPanel, zoomStep } from "./mapView";
import { DeclaredObserved } from "./DeclaredObserved";
import { noteEnd, noteWords } from "./nodeNotes";
import { bandLevels, fitLevel, useCanvasContext, useDrawn, useOnUrl, useSlot } from "./viewHooks";
import type { IconName } from "@agentshub/core/icons";

const chipLook: Readonly<Record<string, { icon: IconName; tone?: "error" | "info" }>> = {
  mismatch: { icon: "warning", tone: "error" },
  "observed-only": { icon: "eye", tone: "info" },
  "declared-only": { icon: "file" },
};

export function DeploymentView(p: AtlasCanvasProps) {
  const ctx = useCanvasContext(p);
  const canvas = useMemo(() => deriveDeployment(p.set, p.url, ctx), [p.set, p.url, ctx]);
  const laid = useLaidOut(canvas, p.selection, p.measure);
  useDrawn(p, laid.drawn);
  useFooter("deployment", p.set, canvas, laid.layout, null, p.onFooter);
  const faces = useMemo(() => {
    const out = saidFaces(
      canvas,
      laid,
      facesOf(canvas, laid, (id) => {
        const n = canvas.byRef.get(id);
        const r = n ? deployAttrs(n.attrs) : null;
        return noteEnd(canvas.notes.get(id), r?.ok ? { declared: r.value.declared, observed: r.value.observed, fact: r.value.fact } : null, false);
      }),
      (id, n) => {
        const r = deployAttrs(n.attrs);
        return noteWords(canvas.notes.get(id), r.ok ? { declared: r.value.declared, observed: r.value.observed, fact: r.value.fact } : null);
      },
    );
    for (const [id, n] of canvas.byRef) {
      const face = out.get(id);
      const tag = canvas.notes.get(id)?.tag;
      if (face) out.set(id, { ...face, ...(n.kind !== "service" ? { code: true } : {}), ...(tag ? { tag: partsText([tag]) } : {}) });
    }
    return out;
  }, [canvas, laid]);

  const legend = useMemo(
    () =>
      // The legend's own marks: the node kinds are the left column's rows.
      [
        { kind: "box" as const, label: t("atlasProject.deploy.legendBoth") },
        { kind: "box" as const, state: "planned" as const, label: t("atlasProject.deploy.declaredOnly") },
        { kind: "icon" as const, icon: "eye" as const, label: t("atlasProject.deploy.legendObserved") },
        { kind: "icon" as const, icon: "warning" as const, color: "var(--error-text)", label: t("atlasProject.deploy.legendMismatch") },
        { kind: "icon" as const, icon: "permission" as const, label: t("atlasProject.deploy.legendAccess") },
        { kind: "icon" as const, icon: "time" as const, label: t("atlasProject.deploy.legendCheck") },
      ],
    [],
  );
  const url = p.url;
  const onUrl = useOnUrl(p);
  const selectedName = laid.selectedId === null ? null : (canvas.byRef.get(laid.selectedId)?.label ?? null);
  const toolbar = useMemo(
    () => (
      <>
        {canvas.chips
          .filter((c) => c.count > 0 || c.on)
          .map((c) => {
            const look = chipLook[c.id] ?? { icon: "file" };
            return (
              <Chip
                key={c.id}
                icon={look.icon}
                tone={c.on || c.id === "mismatch" ? (look.tone ?? "info") : "neutral"}
                pressed={c.on}
                title={t(`atlasProject.deploy.chipTip.${c.id as "mismatch"}`)}
                onClick={() => onUrl(changedView(url, "narrow", { only: c.on ? null : c.id }))}
              >
                {`${partsText([c.label])} ${c.count}`}
              </Chip>
            );
          })}
        <CapLine laid={laid} name={selectedName} />
      </>
    ),
    [canvas, laid, selectedName, url, onUrl],
  );
  useToolbar(p.onToolbar, toolbar);
  useSlot(
    p.onFilters,
    useMemo(() => ({ nodes: canvas.nodeRows, edges: canvas.edgeRows }), [canvas]),
  );
  const selected = laid.selectedId === null ? null : (canvas.byRef.get(laid.selectedId) ?? null);
  const own = useMemo(() => (selected === null ? null : <DeclaredObserved node={selected} />), [selected]);
  const stack = useStackPanel(url, onUrl, canvas, laid);
  useSlot(p.onInspector, stack ?? own);
  const zoomTo = (dir: 1 | -1) => {
    const next = zoomStep(url.zoom, dir);
    if (next) onUrl(changedView(url, "zoom", { zoom: next }));
  };
  const select = (id: string | null) => {
    const next = selectedUrl(url, canvas, laid, id);
    if (next) onUrl(next);
  };
  const open = (id: string) => (isStack(laid, id) ? onUrl(stackOpened(url)) : select(id));
  return (
    <CanvasStage
      label={t("atlasProject.deploy.label")}
      canvas={canvas}
      laid={laid}
      faces={faces}
      legend={legend}
      levels={bandLevels}
      level={url.zoom}
      onLevel={(id) => onUrl(changedView(url, "zoom", { zoom: id as ZoomLevel }))}
      onFit={() => onUrl(changedView(url, "zoom", { zoom: fitLevel(canvas.input as BandLayoutInput) }))}
      onSelect={select}
      onOpen={open}
      onZoom={zoomTo}
      onViewport={p.onViewport}
      url={url}
      onWrite={onUrl}
    />
  );
}

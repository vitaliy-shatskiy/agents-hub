import { useMemo } from "react";
import { tableAttrs } from "@agentshub/core/atlas/attrs";
import { deriveDataModel } from "@agentshub/core/atlas/dataModel";
import { changedView, put } from "@agentshub/core/atlas/selection";
import { canWriteView } from "@agentshub/core/atlas/write";
import type { AtlasNode } from "@agentshub/core/atlas/views";
import { t } from "@agentshub/core/i18n/t";
import type { ZoomLevelItem } from "../../ui/diagram/ZoomControls";
import { EmptyState } from "../../ui/EmptyState";
import type { AtlasCanvasProps } from "../types";
import { lineLegend, noteEnd, noteWords } from "./nodeNotes";
import { CanvasStage, CapLine, facesOf, useFooter, useLaidOut, useToolbar, type StageKey } from "./canvasStage";
import { saidFaces } from "./mapView";
import { useCanvasContext, useDrawn, useOnUrl, useSlot } from "./viewHooks";
import { MODULE as tablesModule } from "@agentshub/core/layout/tables";

const levels: readonly ZoomLevelItem[] = [
  { id: "modules", label: t("atlasProject.dataModel.modules"), title: t("atlasProject.dataModel.modulesTip") },
  { id: "columns", label: t("atlasProject.dataModel.columns"), title: t("atlasProject.dataModel.columnsTip") },
];

export const moduleOfTable = (n: AtlasNode): string => {
  const r = tableAttrs(n.attrs);
  return r.ok ? (r.value.module ?? "") : "";
};

/** Modules level: every table framed by its module, `Enter` opens it. Columns level: that module's tables with
 * every column; `Backspace` goes back. */
export function DataModelView(p: AtlasCanvasProps) {
  const ctx = useCanvasContext(p);
  const derived = useMemo(() => deriveDataModel(p.set, p.url, ctx), [p.set, p.url, ctx]);
  const { canvas, level } = derived;
  const laid = useLaidOut(canvas, p.selection, p.measure);
  useDrawn(p, laid.drawn);
  useFooter("data-model", p.set, canvas, laid.layout, level, p.onFooter);
  const opened = p.url.path[0];
  const faces = useMemo(() => {
    const out = saidFaces(
      canvas,
      laid,
      facesOf(canvas, laid, (id) => noteEnd(canvas.notes.get(id))),
      (id) => noteWords(canvas.notes.get(id)),
    );
    const frame = out.get(tablesModule);
    if (frame && level === "columns" && opened !== undefined) out.set(tablesModule, { ...frame, title: opened, icon: "table", tooltip: opened });
    return out;
  }, [canvas, laid, level, opened]);
  const legend = useMemo(
    () =>
      // The legend's own marks: the node kinds are the left column's rows.
      [
        { kind: "box" as const, label: t("atlasMaps.legend.exists") },
        ...(level === "columns" ? [{ kind: "line" as const, arrow: true, label: t("atlasProject.dataModel.reference") }, { kind: "line" as const, label: t("atlasProject.dataModel.soft") }, ...lineLegend.slice(1)] : lineLegend),
      ],
    [level],
  );
  const { url, set } = p;
  const onUrl = useOnUrl(p);
  /** The table stays selected; a module no address can carry opens nothing. */
  const toPath = (path: string[], node?: string) => {
    const next = changedView(url, "path", node === undefined ? { path } : { path, node });
    if (canWriteView(next)) onUrl(next, true);
  };
  const selectedName = laid.selectedId === null ? null : (canvas.byRef.get(laid.selectedId)?.label ?? null);
  const toolbar = useMemo(() => <CapLine laid={laid} name={selectedName} />, [laid, selectedName]);
  useToolbar(p.onToolbar, toolbar);
  useSlot(
    p.onFilters,
    useMemo(() => ({ nodes: canvas.nodeRows, edges: canvas.edgeRows }), [canvas]),
  );

  const nodeOf = (id: string | null) => (id === null ? null : (canvas.byRef.get(id) ?? null));
  const open = (n: AtlasNode | null) => {
    if (n === null || n.kind !== "table") return;
    const module = moduleOfTable(n);
    if (module === "" || (level === "columns" && module === url.path[0])) return;
    toPath([module], n.ref);
  };
  const toLevel = (id: string) => {
    if (id === "modules") toPath([]);
    else if (level === "modules") {
      const chosen = nodeOf(laid.selectedId);
      const first = set.nodes
        .filter((n) => n.kind === "table")
        .map(moduleOfTable)
        .filter((m) => m !== "")
        .sort()[0];
      const module = chosen !== null && chosen.kind === "table" && moduleOfTable(chosen) !== "" ? moduleOfTable(chosen) : first;
      if (module !== undefined) toPath([module]);
    }
  };
  const onKey = (e: StageKey) => {
    if (e.key === "Backspace" && level === "columns" && !e.ctrlKey && !e.altKey && !e.metaKey) {
      toPath([]);
      return true;
    }
    return false;
  };
  return (
    <CanvasStage
      label={t("atlasProject.dataModel.label")}
      canvas={canvas}
      laid={laid}
      faces={faces}
      legend={legend}
      levels={levels}
      level={level}
      onLevel={toLevel}
      onFit={() => toLevel("modules")}
      empty={
        level === "columns" && laid.layout.nodes.length === 0 ? (
          <EmptyState
            icon="table"
            title={t("atlasProject.empty.module.title", { name: url.path[0] ?? "" })}
            actions={
              <button type="button" className="ah-btn ah-btn--primary" data-all-modules="" onClick={() => toLevel("modules")}>
                {t("atlasProject.empty.module.all")}
              </button>
            }
          >
            {t("atlasProject.empty.module.body")}
          </EmptyState>
        ) : undefined
      }
      onSelect={(id) => onUrl(put(url, { node: nodeOf(id)?.ref ?? null }))}
      onOpen={(id) => open(nodeOf(id))}
      onKey={onKey}
      onViewport={p.onViewport}
      url={url}
      onWrite={onUrl}
    />
  );
}

import { useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { markTally } from "@agentshub/core/atlas/overlays";
import { atlasPlate, type AtlasCanvas } from "@agentshub/core/atlas/canvas";
import { trunkPlates } from "@agentshub/core/atlas/trunks";
import { atlasFooter, capLine, type AtlasFooterPart } from "@agentshub/core/atlas/footer";
import { kindTitle } from "@agentshub/core/atlas/landscape";
import { partsText } from "@agentshub/core/atlas/plural";
import { changedView, nothingDrawn, put, type AtlasDrawn, type AtlasSelected, type ViewWrite } from "@agentshub/core/atlas/selection";
import type { ViewUrl } from "@agentshub/core/atlas/url";
import { atlasFace, type AtlasSet } from "@agentshub/core/atlas/views";
import { t } from "@agentshub/core/i18n/t";
import { layoutBands } from "@agentshub/core/layout/bands";
import { selectLayout } from "@agentshub/core/layout/select";
import { layoutTables, tableRows, type TableLayoutInput } from "@agentshub/core/layout/tables";
import type { GraphLayout, Id, Line, SelectedLayout } from "@agentshub/core/layout/types";

import { showMoment } from "../../ui/AsOfControl";
import { EmptyState } from "../../ui/EmptyState";
import { Diagram, type EntityFace, type NodeFace } from "../../ui/diagram/Diagram";
import { Legend, type LegendItem } from "../../ui/diagram/Legend";
import { Minimap } from "../../ui/diagram/Minimap";
import { ZoomControls, type ZoomLevelItem } from "../../ui/diagram/ZoomControls";
import { onLayoutReset, readLayout, writeLayout } from "../../ui/layoutStore";
import { pressedKey } from "../../ui/shortcut";
// The stage and scroller styles are the graph canvas's (`.ah-graph__stage`, `.ah-graph__canvas`).
import "../../graph/graph.css";
import { AtlasDiffContext } from "./viewHooks";

export const diffLegend: readonly LegendItem[] = [
  { kind: "icon", icon: "add", label: t("atlasAsof.legend.added") },
  { kind: "icon", icon: "remove", label: t("atlasAsof.legend.removed") },
  { kind: "icon", icon: "changes", label: t("atlasAsof.legend.changed") },
];

/** The corner badge alone is silent to a screen reader, so each mark is also said in words. */
export function markedFaces(faces: ReadonlyMap<Id, NodeFace>, layout: GraphLayout): ReadonlyMap<Id, NodeFace> {
  if (!layout.nodes.some((n) => n.diff !== undefined)) return faces;
  const out = new Map(faces);
  for (const n of layout.nodes) {
    const face = faces.get(n.id);
    if (n.diff === undefined || !face) continue;
    const word = t(`atlasAsof.legend.${n.diff}`);
    out.set(n.id, { ...face, tooltip: [face.tooltip, word].join(t("atlasMaps.tipJoin")), marks: [...(face.marks ?? []), word] });
  }
  return out;
}

export interface LaidOut {
  layout: GraphLayout;
  view: SelectedLayout;
  selectedId: Id | null;
  tables: TableLayoutInput | null;
  drawn: AtlasDrawn;
}

const isTables = (input: AtlasCanvas["input"]): input is TableLayoutInput => "tables" in input;
const noPlate = (_: Line) => ({ text: "", width: 0 });

export function useLaidOut(canvas: AtlasCanvas, selection: AtlasSelected | null, measure: ((text: string, icon: boolean) => number) | null): LaidOut {
  const plain = useMemo(() => (isTables(canvas.input) ? layoutTables(canvas.input) : layoutBands(canvas.input)), [canvas]);
  const wanted = selection?.kind === "node" ? (canvas.idOf.get(selection.ref) ?? null) : null;
  // The selected node is always drawn: a level that keeps it in a stack lays it out last in its group.
  const keep = wanted !== null && !isTables(canvas.input) && !plain.nodes.some((n) => n.id === wanted) ? wanted : null;
  const layout = useMemo(() => (keep === null || isTables(canvas.input) ? plain : layoutBands({ ...canvas.input, keep })), [plain, keep, canvas]);
  // A "+N more" stack is selectable by its own id while the level draws it.
  const drawn = useMemo((): AtlasDrawn => ({ ...nothingDrawn, nodes: [...canvas.idOf.keys()], stacks: layout.nodes.filter((n) => n.kind === "stack").map((n) => n.id) }), [layout, canvas]);
  const selectedId = selection?.kind === "node" ? wanted : selection?.kind === "stack" && drawn.stacks.includes(selection.id) ? selection.id : null;
  const view = useMemo(() => {
    const input = canvas.input;
    const plate = isTables(input) || measure === null ? noPlate : atlasPlate(input, measure);
    // The decisions map prints one summed plate per trunk, breakdown in the tooltip: separate plates pile up.
    const trunks = canvas.view === "decisions" && !isTables(input) && measure !== null ? trunkPlates(layout, input, plate) : null;
    const s = trunks ? selectLayout(layout, { selected: selectedId }, trunks.plate, trunks.carried) : selectLayout(layout, { selected: selectedId }, plate);
    if (measure === null || isTables(input)) return { ...s, labels: [], dropped: 0 };
    return quietPlates(layout, s);
  }, [layout, selectedId, canvas, measure]);
  // Memoized: views memoize their toolbar and inspector nodes on it, and a new object every render would loop through
  // `onToolbar`.
  return useMemo(() => ({ layout, view, selectedId, tables: isTables(canvas.input) ? canvas.input : null, drawn }), [layout, view, selectedId, canvas, drawn]);
}

export const plateEdgesMax = 14;

/** A node with more than `plateEdgesMax` edges gets no plates on its own lines; the cap line's tooltip says how
 * many have none. */
export function quietPlates(layout: GraphLayout, s: SelectedLayout): SelectedLayout {
  const mine = s.lines.filter((x) => x.tone === "selected");
  if (mine.reduce((n, x) => n + Math.max(1, x.ids.length), 0) <= plateEdgesMax) return s;
  // Base lines keep their plates: selecting never lays out again.
  const base = new Set(layout.lines.filter((x) => !x.capped && x.quiet !== true).map((x) => x.id));
  const own = new Set(mine.filter((x) => !base.has(x.id)).map((x) => x.id));
  const labels = s.labels.filter((b) => !own.has(b.line));
  return labels.length === s.labels.length ? s : { ...s, labels };
}

export function useFooter(
  view: Parameters<typeof atlasFooter>[0],
  set: AtlasSet,
  canvas: AtlasCanvas,
  layout: GraphLayout,
  level: string | null,
  onFooter: (parts: readonly AtlasFooterPart[]) => void,
  own: readonly AtlasFooterPart[] | null = null,
): readonly AtlasFooterPart[] {
  const parts = useMemo(() => own ?? atlasFooter(view, layout.counts, canvas.extra, level, set.server, canvas.totals), [view, layout, canvas, level, set, own]);
  const latest = useRef(onFooter);
  latest.current = onFooter;
  useEffect(() => latest.current(parts), [parts]);
  return parts;
}

export function useToolbar(onToolbar: (node: ReactNode | null) => void, node: ReactNode) {
  const latest = useRef(onToolbar);
  latest.current = onToolbar;
  useEffect(() => latest.current(node), [node]);
  useEffect(() => () => latest.current(null), []);
}

export function CapLine({ laid, name }: { laid: LaidOut; name: string | null }) {
  // A marked edge the layout holds back is counted, not dropped silently.
  const diff = useContext(AtlasDiffContext);
  const marks = useMemo(() => (diff === null ? null : markTally(diff, laid.layout)), [diff, laid.layout]);
  const cap = capLine(laid.layout, laid.view, laid.selectedId !== null && name !== null ? { id: laid.selectedId, name } : null, marks?.edges.held ?? 0);
  const said = marks === null ? {} : { "data-node-marks-drawn": marks.nodes.drawn, "data-node-marks-held": marks.nodes.held, "data-edge-marks-drawn": marks.edges.drawn, "data-edge-marks-held": marks.edges.held };
  return (
    <span className="ah-graph__footer" data-atlas-cap="" data-labels-lost={laid.view.dropped} title={cap.tooltip} {...said}>
      {partsText([cap, ...cap.more])}
    </span>
  );
}

export function facesOf(canvas: AtlasCanvas, laid: LaidOut, end: (id: Id) => ReactNode = () => undefined): Map<Id, NodeFace> {
  const m = new Map<Id, NodeFace>();
  for (const n of laid.layout.nodes) {
    const node = canvas.byRef.get(n.id);
    if (node) {
      const f = atlasFace(node, canvas.view);
      m.set(n.id, {
        title: node.label,
        subtitle: kindTitle(node.kind),
        icon: f.icon,
        family: f.family,
        ...(node.planned ? { planned: true } : {}),
        ...(node.work ? { work: true } : {}),
        tooltip: node.work ? [node.label, t("uiList.work")].join(t("atlasMaps.tipJoin")) : node.label,
        end: end(n.id),
      });
    } else m.set(n.id, { title: n.id, subtitle: "", icon: "unrelated", family: 1, tooltip: n.id });
  }
  const groups = isTables(canvas.input) ? [] : canvas.input.groups;
  for (const g of laid.layout.groups) {
    const gi = groups.find((x) => x.id === g.id);
    const f = atlasFace({ kind: gi?.type ?? g.type, unresolved: false, attrs: {} }, canvas.view);
    m.set(g.id, { title: gi?.title ?? g.id, subtitle: "", icon: f.icon, family: f.family, ...((gi?.type ?? g.type) === "group" ? { bare: true } : {}), ...(gi?.planned ? { planned: true } : {}), tooltip: gi?.title ?? g.id });
  }
  return m;
}

export function legendOf(canvas: AtlasCanvas, more: readonly LegendItem[] = []): LegendItem[] {
  const kinds = canvas.nodeRows.filter((r) => r.checked && r.count > 0);
  return [...kinds.map((r) => ({ viz: atlasFace({ kind: r.type, unresolved: false, attrs: {} }, canvas.view).family, label: kindTitle(r.type) })), ...more];
}

export interface StageKey {
  key: string;
  code?: string;
  shiftKey?: boolean;
  ctrlKey: boolean;
  metaKey: boolean;
  altKey: boolean;
}

export interface CanvasStageProps {
  label: string;
  canvas: AtlasCanvas;
  laid: LaidOut;
  faces: ReadonlyMap<Id, NodeFace>;
  legend: readonly LegendItem[];
  levels: readonly ZoomLevelItem[];
  level: string;
  onLevel: (id: string) => void;
  onFit: () => void;
  onSelect: (id: Id | null) => void;
  onOpen: (id: Id) => void;
  onKey?: (e: StageKey) => boolean;
  empty?: ReactNode;
  /** With these an empty canvas says why and offers the way back, unless the view gives its own `empty`. */
  url?: ViewUrl;
  onWrite?: (next: ViewWrite, push?: boolean) => void;
  minimap?: boolean;
  scroll?: "both" | "y";
  /** `Ctrl` + wheel: one level in (1) or out (-1); the page does not zoom. */
  onZoom?: (dir: 1 | -1) => void;
  onViewport?: (v: { width: number; height: number }) => void;
}

const narrows = (u: ViewUrl) => u.only !== null || u.hide.length > 0 || u.hideStates.length > 0 || u.effects.length > 0 || u.impl.length > 0;

/** Says why a canvas has no node: the filters, the as-of instant, or neither. Undefined while a node is drawn. */
export function nothingToDraw(url: ViewUrl, laid: LaidOut, onWrite: (next: ViewWrite, push?: boolean) => void): ReactNode | undefined {
  if (laid.layout.nodes.length > 0) return undefined;
  if (narrows(url))
    return (
      <EmptyState
        icon="filter"
        title={t("atlasMaps.empty.filters.title")}
        actions={
          <button type="button" className="ah-btn" data-clear-filters="" onClick={() => onWrite(changedView(url, "filter", { hide: [], hideEdges: [], hideStates: [], effects: [], impl: [], only: null }))}>
            {t("atlasMaps.empty.filters.clear")}
          </button>
        }
      >
        {t("atlasMaps.empty.filters.body")}
      </EmptyState>
    );
  if (url.asOf !== null)
    return (
      <EmptyState
        icon="time"
        title={t("atlasMaps.empty.asOf.title", { at: showMoment(url.asOf) })}
        actions={
          <button type="button" className="ah-btn" data-back-to-now="" onClick={() => onWrite(put(url, { asOf: null, diff: false }))}>
            {t("atlasMaps.empty.asOf.back")}
          </button>
        }
      >
        {t("atlasMaps.empty.asOf.body")}
      </EmptyState>
    );
  return (
    <EmptyState icon="info" title={t("atlasMaps.empty.none.title")}>
      {t("atlasMaps.empty.none.body")}
    </EmptyState>
  );
}

/** The scroll offset nearest `at` that shows the span whole; a span longer than the view shows its start. */
export function nearest(at: number, view: number, from: number, size: number): number {
  if (from < at || size > view) return Math.max(0, from);
  if (from + size > at + view) return Math.max(0, from + size - view);
  return at;
}

/** At this scale the 11 px text token still draws at about 9 px, the least that reads. */
export const fitScaleMin = 0.8;
/** 1 when the world fits or the canvas is not laid out yet; null below `fitScaleMin`. */
export function fitScale(world: { width: number; height: number }, view: { width: number; height: number }): number | null {
  if (view.width <= 0 || view.height <= 0 || world.width <= 0 || world.height <= 0) return 1;
  const s = Math.min(1, view.width / world.width, view.height / world.height);
  return s >= fitScaleMin ? s : null;
}

export const legendTop = 8;
export const fitSlack = 2;
/** The user's minimap choice, kept per browser. Without one the minimap shows only on a canvas at least
 * `minimapMinHeight` high. */
export const atlasMinimapKey = "atlas.minimap";
/** Below this canvas height the minimap would cover the picture, so it starts off. Same number as the Graph
 * explorer's, kept apart: the Atlas imports no Graph module. */
export const minimapMinHeight = 900;

export const wheelStep = 50;
/** An unfinished wheel turn is forgotten after this pause. */
export const wheelIdleMs = 200;
export const wheelGapMs = 250;

/** The Atlas keys (`F`, `Enter`) do not act inside these. */
const keyless = 'input, textarea, select, [contenteditable=""], [contenteditable="true"], [role="menu"], [role="dialog"], [role="alertdialog"], [role="listbox"], [popover], .ah-popover';
const pressable = 'button, a[href], summary, [role="button"], [role="tab"], [role="treeitem"], [role="option"], [role="switch"], [role="checkbox"]';
export function atlasKeyHere(target: EventTarget | null, key: string): boolean {
  const el = target instanceof Element ? target : null;
  if (el?.closest(keyless)) return false;
  return key !== "Enter" || !el?.closest(pressable);
}

export function CanvasStage(p: CanvasStageProps) {
  const scroller = useRef<HTMLDivElement>(null);
  const [scroll, setScroll] = useState({ x: 0, y: 0, width: 0, height: 0 });
  const onViewport = useRef(p.onViewport);
  onViewport.current = p.onViewport;
  useEffect(() => {
    const el = scroller.current;
    if (!el) return;
    const read = () => {
      setScroll({ x: el.scrollLeft, y: el.scrollTop, width: el.clientWidth, height: el.clientHeight });
      // A canvas not laid out yet reports nothing, so the frame keeps its guess.
      if (el.clientWidth > 0 && el.clientHeight > 0) onViewport.current?.({ width: el.clientWidth, height: el.clientHeight });
    };
    read();
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(read);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);
  const stage = useRef<HTMLDivElement>(null);
  const onZoom = useRef(p.onZoom);
  onZoom.current = p.onZoom;
  useEffect(() => {
    const el = stage.current;
    if (!el) return;
    // React's wheel listener is passive, so our own stops the page zoom. One level per notch, not per event: a
    // touchpad sends many small deltas, and a browser zoomed above 100 % fewer pixels a notch.
    let turned = 0;
    let last = 0;
    let stepped = 0;
    const on = (e: WheelEvent) => {
      if (!e.ctrlKey || !onZoom.current || e.deltaY === 0) return;
      e.preventDefault();
      const now = Date.now();
      if (Math.sign(turned) !== Math.sign(e.deltaY) || now - last > wheelIdleMs) turned = 0;
      last = now;
      turned += e.deltaY;
      if (Math.abs(turned) < wheelStep) return;
      const dir = turned < 0 ? 1 : -1;
      turned = 0;
      if (now - stepped < wheelGapMs) return;
      stepped = now;
      onZoom.current(dir);
    };
    el.addEventListener("wheel", on, { passive: false });
    return () => el.removeEventListener("wheel", on);
  }, []);
  const { layout, view, selectedId, tables } = p.laid;
  const empty = p.empty ?? (p.url && p.onWrite ? nothingToDraw(p.url, p.laid, p.onWrite) : undefined);
  // `F` and the first open also scale to fit, and only the level they leave is scaled. Null: adopt the next level the
  // view lands on.
  const [fitAt, setFitAt] = useState<string | null>(null);
  useEffect(() => {
    if (fitAt === null) setFitAt(p.level);
  }, [fitAt, p.level]);
  const fitOn = fitAt === null || fitAt === p.level;
  const keys = useRef({ onKey: p.onKey, onOpen: p.onOpen, onFit: p.onFit, selectedId });
  keys.current = { onKey: p.onKey, onOpen: p.onOpen, onFit: p.onFit, selectedId };
  useEffect(() => {
    const on = (e: globalThis.KeyboardEvent) => {
      const el = stage.current;
      if (e.defaultPrevented || !el || e.ctrlKey || e.metaKey || e.altKey || (e.target instanceof Node && el.contains(e.target)) || !atlasKeyHere(e.target, e.key)) return;
      const k = keys.current;
      if (e.key === "Enter") {
        if (k.selectedId === null) return;
        k.onOpen(k.selectedId);
        e.preventDefault();
      } else if (pressedKey(e, ["f"]) !== null) {
        setFitAt(null);
        if (!k.onKey?.(e)) k.onFit();
        e.preventDefault();
      }
    };
    window.addEventListener("keydown", on);
    return () => window.removeEventListener("keydown", on);
  }, []);
  const diffMode = useContext(AtlasDiffContext) !== null;
  const faces = useMemo(() => markedFaces(p.faces, layout), [p.faces, layout]);
  const legend = useMemo(() => (diffMode ? [...p.legend, ...diffLegend] : p.legend), [p.legend, diffMode]);
  // Scrolled once per selection: a node fully in sight never moves, and a new layout of the same selection scrolls
  // nothing.
  const layoutNow = useRef(layout);
  layoutNow.current = layout;
  const drawn = selectedId !== null && layout.nodes.some((n) => n.id === selectedId);
  const padNow = useRef(0);
  const scaleNow = useRef(1);
  useEffect(() => {
    const el = scroller.current;
    const box = selectedId === null ? undefined : layoutNow.current.nodes.find((n) => n.id === selectedId)?.box;
    if (!el || !box || el.clientWidth <= 0 || el.clientHeight <= 0) return;
    const k = scaleNow.current;
    const left = nearest(el.scrollLeft, el.clientWidth, box.x * k, box.w * k);
    const top = nearest(el.scrollTop, el.clientHeight, box.y * k + padNow.current, box.h * k);
    if (left !== el.scrollLeft || top !== el.scrollTop) el.scrollTo?.({ left, top });
  }, [selectedId, drawn]);
  // When the legend wraps past the layout's top margin, the world moves down so it never covers a node.
  const legendBox = useRef<HTMLDivElement>(null);
  const [legendHeight, setLegendHeight] = useState(0);
  useEffect(() => {
    const el = legendBox.current;
    if (!el) return;
    const read = () => setLegendHeight(el.offsetHeight);
    read();
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(read);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);
  // A group's title rises above its box (CSS `top`, read from the drawn title): the legend keeps clear of it.
  const [titleRise, setTitleRise] = useState(0);
  useLayoutEffect(() => {
    const title = scroller.current?.querySelector<HTMLElement>(".ah-group__title");
    const rise = title ? Math.max(0, -(Number.parseFloat(getComputedStyle(title).top) || 0)) : 0;
    setTitleRise((was) => (was === rise ? was : rise));
  }, [layout]);
  const firstTop = useMemo(
    () =>
      Math.min(
        layout.groups.reduce((y, g) => Math.min(y, g.box.y - titleRise), Number.POSITIVE_INFINITY),
        layout.nodes.reduce((y, n) => Math.min(y, n.box.y), Number.POSITIVE_INFINITY),
      ),
    [layout, titleRise],
  );
  const pad = legendHeight > 0 && Number.isFinite(firstTop) ? Math.max(0, Math.ceil(legendTop + legendHeight + legendTop - firstTop)) : 0;
  padNow.current = pad;
  // A picture wider than the canvas opens on its middle. The corner controls stay clear below the picture.
  const corner = useRef<HTMLDivElement>(null);
  const [cornerHeight, setCornerHeight] = useState(0);
  useEffect(() => {
    const el = corner.current;
    if (!el) return;
    const read = () => setCornerHeight(el.offsetHeight);
    read();
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(read);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);
  const padBottom = cornerHeight > 0 ? cornerHeight + legendTop : 0;
  const sized = scroll.width > 0;
  const oneWay = p.scroll === "y";
  const fitted = fitOn && sized && !oneWay ? fitScale({ width: layout.width, height: layout.height }, { width: scroll.width, height: scroll.height - pad - padBottom }) : 1;
  const scale = fitted ?? 1;
  const fromLeft = fitted === null;
  scaleNow.current = scale;
  const width = layout.width * scale;
  const height = layout.height * scale;
  useEffect(() => {
    const el = scroller.current;
    if (!el || !sized || selectedId !== null || oneWay) return;
    const left = fromLeft ? 0 : Math.max(0, Math.round((el.scrollWidth - el.clientWidth) / 2));
    if (left !== el.scrollLeft) el.scrollTo?.({ left, top: 0 });
  }, [layout.width, layout.height, sized, scale, fromLeft]);
  const fits = width <= scroll.width + fitSlack && height + pad <= scroll.height + fitSlack;
  const [minimapChoice, setMinimapChoice] = useState<boolean | null>(() => readLayout(atlasMinimapKey, (raw) => (typeof raw === "boolean" ? raw : null)));
  useEffect(() => onLayoutReset((keys) => keys.includes(atlasMinimapKey) && setMinimapChoice(null)), []);
  const minimapOn = minimapChoice ?? scroll.height >= minimapMinHeight;
  const hasMinimap = p.minimap !== false && scroll.width > 0 && !fits;

  const entities = useMemo(() => {
    const m = new Map<Id, EntityFace>();
    if (!tables) return m;
    for (const n of layout.nodes) {
      const tin = tables.tables.find((x) => x.id === n.id);
      if (!tin) continue;
      const rows = tableRows(tin, tables.refs, tables.maxRows, tables.rows);
      const hidden = rows.hidden ?? [];
      m.set(n.id, {
        name: tin.name,
        columns: rows.shown.map((c) => ({ name: c.name, type: c.type, ...(c.key ? { key: c.key } : {}), ...(c.diff ? { diff: c.diff } : {}), ...(c.self ? { self: true } : {}) })),
        more: rows.more,
        ...(hidden.length > 0 ? { moreTitle: hidden.map((c) => c.name).join(", ") } : {}),
        ...(tin.planned ? { state: "planned" as const, tag: t("diagram.node.planned") } : {}),
        tooltip: p.canvas.byRef.get(n.id)?.label ?? tin.name,
        flags: [...rows.shown.filter((c) => c.self).map((c) => t("uiAtlas.entity.selfFlag", { name: c.name })), ...(rows.more > 0 ? [t("uiAtlas.entity.moreFlag", { n: rows.more })] : [])],
      });
    }
    return m;
  }, [tables, layout, p.canvas]);
  return (
    <div
      className="ah-graph__stage"
      data-atlas-stage=""
      ref={stage}
      onKeyDown={(e) => {
        const isFit = pressedKey(e, ["f"]) !== null && !e.ctrlKey && !e.metaKey && !e.altKey && atlasKeyHere(e.target, e.key);
        if (isFit) setFitAt(null);
        if (p.onKey?.(e)) e.preventDefault();
        else if (isFit) {
          p.onFit();
          e.preventDefault();
        }
      }}
    >
      <div
        className={p.scroll === "y" ? "ah-graph__canvas ah-atlas__canvas--y" : "ah-graph__canvas"}
        data-atlas-canvas=""
        ref={scroller}
        onScroll={(e) => setScroll({ x: e.currentTarget.scrollLeft, y: e.currentTarget.scrollTop, width: e.currentTarget.clientWidth, height: e.currentTarget.clientHeight })}
      >
        {empty !== undefined ? (
          <div className="ah-atlas__empty" data-canvas-empty="">
            {empty}
          </div>
        ) : (
          <div className="ah-atlas__world" style={pad > 0 || padBottom > 0 ? { ...(pad > 0 ? { paddingTop: pad } : {}), ...(padBottom > 0 ? { paddingBottom: padBottom } : {}) } : undefined}>
            <div className="ah-atlas__picture" style={{ width, height }} data-scale={scale < 1 ? scale.toFixed(3) : undefined}>
              <div className="ah-atlas__scaled" style={{ width: layout.width, height: layout.height, ...(scale < 1 ? { transform: `scale(${scale})` } : {}) }}>
                <Diagram label={p.label} layout={layout} view={view} faces={faces} entities={entities} focusId={layout.nodes[0]?.id ?? null} selectedId={selectedId} onSelect={p.onSelect} onOpen={p.onOpen} />
              </div>
            </div>
          </div>
        )}
      </div>
      <div className="ah-atlas__legend" ref={legendBox} hidden={empty !== undefined}>
        <Legend items={legend} row />
      </div>
      <div className="ah-atlas__corner" ref={corner} hidden={empty !== undefined}>
        {hasMinimap && minimapOn && (
          <Minimap
            world={{ width: layout.width, height: layout.height }}
            viewport={scroll}
            nodes={layout.nodes.map((n) => ({ id: n.id, x: n.box.x, y: n.box.y, width: n.box.w, height: n.box.h, selected: n.id === selectedId }))}
            onMove={(to) => scroller.current?.scrollTo?.({ left: to.x, top: to.y })}
          />
        )}
        <ZoomControls
          levels={p.levels}
          level={p.level}
          onLevel={p.onLevel}
          onFit={() => {
            setFitAt(null);
            p.onFit();
          }}
          minimap={
            hasMinimap
              ? {
                  on: minimapOn,
                  onToggle: () => {
                    setMinimapChoice(!minimapOn);
                    writeLayout(atlasMinimapKey, !minimapOn);
                  },
                }
              : undefined
          }
        />
      </div>
    </div>
  );
}

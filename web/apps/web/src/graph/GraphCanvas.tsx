import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties, type ReactNode, type RefObject } from "react";
import { offscreenEnds, type EndMarker } from "@agentshub/core/graph/offscreen";
import { t } from "@agentshub/core/i18n/t";
import type { IconName } from "@agentshub/core/icons";
import { Icon } from "../ui/ui";
import type { GraphLayout, Id, SelectedLayout, ZoomLevel } from "@agentshub/core/layout/types";
import { Diagram, type NodeFace } from "../ui/diagram/Diagram";
import { fitScale } from "../ui/diagram/fitScale";
import { Minimap } from "../ui/diagram/Minimap";
import { ZoomControls } from "../ui/diagram/ZoomControls";
import { onLayoutReset, readLayout, writeLayout } from "../ui/layoutStore";

export const zoomLevels: readonly ZoomLevel[] = ["far", "middle", "near"];

const legendGap = 8;
/** Below this canvas height the minimap starts off: it would cover the picture. */
export const minimapMinHeight = 900;
export const minimapKey = "graph.minimap";
const parseOn = (raw: unknown) => (typeof raw === "boolean" ? raw : null);
/** A tall picture gets a narrow map, never one that covers the canvas's side. */
const minimapSide = 160;
const minimapWidth = (w: number, h: number) => Math.max(1, Math.min(minimapSide, Math.floor((minimapSide * w) / Math.max(1, h))));
/** An off-screen end marker: 24 px in a 32 px gutter around the scroller, so it never covers content and
 * coordinates stay the scroller's own. */
const markerHalf = 12;
const gutter = 32;
const markerGap = (gutter - 2 * markerHalf) / 2;
type Side = EndMarker["side"];
const markerIcon: Record<Side, IconName> = { left: "arrow-left", right: "arrow-right", top: "arrow-up", bottom: "arrow-down" };

/** Centres the focus once per new place or canvas size; a selection or an opened pile below does not scroll. When
 * only `offsetX` changes the view moves with the diagram, keeping the reader's scroll. */
export function useCentredFocus(scroller: RefObject<HTMLElement | null>, layout: GraphLayout, offsetX = 0, scale = 1) {
  const done = useRef<{ key: string; offsetX: number } | null>(null);
  const focus = layout.nodes.find((n) => n.current);
  useLayoutEffect(() => {
    const el = scroller.current;
    if (!el || !focus || el.clientWidth === 0) return;
    const key = `${focus.id}@${focus.box.x},${focus.box.y} in ${el.clientWidth}x${el.clientHeight} at ${scale}`;
    if (done.current?.key === key) {
      if (done.current.offsetX !== offsetX) el.scrollLeft = Math.max(0, el.scrollLeft + offsetX - done.current.offsetX);
    } else {
      el.scrollLeft = Math.max(0, offsetX + focus.box.x + focus.box.w / 2 - el.clientWidth / 2);
      el.scrollTop = Math.max(0, focus.box.y + focus.box.h / 2 - el.clientHeight / 2);
    }
    done.current = { key, offsetX };
  });
}

/** The scale of a picture the reader asked to see whole, above the corner controls. It has no least value: a zoom level
 * draws full size again. */
function wholeScale(layout: GraphLayout, canvas: { width: number; height: number }, cornerRoom: number): number {
  if (layout.width <= canvas.width && layout.height <= canvas.height) return 1;
  return fitScale(layout, { width: canvas.width, height: canvas.height - cornerRoom }, 0) ?? 1;
}

export interface GraphCanvasProps {
  label: string;
  layout: GraphLayout;
  view: SelectedLayout;
  faces: ReadonlyMap<Id, NodeFace>;
  focusId: Id | null;
  selectedId: Id | null;
  onSelect: (id: Id | null) => void;
  onOpen: (id: Id) => void;
  level: ZoomLevel;
  onLevel: (level: ZoomLevel) => void;
  onFit: () => void;
  /** The reader asked for the whole picture: it is scaled down until every node is in the canvas. */
  fitted?: boolean;
  /** False hides the zoom controls (Path mode has one level). */
  zoom?: boolean;
  changed: number;
  onRefresh: () => void;
  onViewport?: (v: { width: number; height: number }) => void;
  children?: ReactNode;
}

export function GraphCanvas(p: GraphCanvasProps) {
  const scroller = useRef<HTMLDivElement>(null);
  const [scroll, setScroll] = useState({ x: 0, y: 0, width: 0, height: 0 });
  const latest = useRef(p);
  latest.current = p;

  const corner = useRef<HTMLDivElement>(null);
  const [overlays, setOverlays] = useState({ cornerHeight: 0 });
  useEffect(() => {
    const measure = () => setOverlays((was) => (was.cornerHeight === (corner.current?.offsetHeight ?? 0) ? was : { cornerHeight: corner.current?.offsetHeight ?? 0 }));
    measure();
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(measure);
    if (corner.current) ro.observe(corner.current);
    return () => ro.disconnect();
  }, []);
  const cornerRoom = overlays.cornerHeight > 0 ? overlays.cornerHeight + legendGap : 0;
  const scale = p.fitted ? wholeScale(p.layout, scroll, cornerRoom) : 1;
  const picture = { width: Math.floor(p.layout.width * scale), height: Math.floor(p.layout.height * scale) };
  const padLeft = Math.max(0, Math.floor((scroll.width - picture.width) / 2));
  const [minimapChoice, setMinimapChoice] = useState<boolean | null>(() => readLayout(minimapKey, parseOn));
  useEffect(() => onLayoutReset((keys) => keys.includes(minimapKey) && setMinimapChoice(null)), []);
  const minimapOn = minimapChoice ?? scroll.height + 2 * gutter >= minimapMinHeight;
  const toggleMinimap = () => {
    setMinimapChoice(!minimapOn);
    writeLayout(minimapKey, !minimapOn);
  };
  const larger = scroll.width > 0 && (picture.width + padLeft > scroll.width || picture.height > scroll.height);
  const padBottom = larger ? cornerRoom : 0;
  useCentredFocus(scroller, p.layout, padLeft, scale);

  const report = useRef(() => {});
  report.current = () => {
    const el = scroller.current;
    if (el && el.clientWidth > 0 && el.clientHeight > 0) latest.current.onViewport?.({ width: el.clientWidth, height: el.clientHeight });
  };

  useEffect(() => {
    const el = scroller.current;
    if (!el) return;
    // A native listener: React's wheel listener is passive and cannot keep Ctrl + wheel from the page zoom.
    const onWheel = (e: WheelEvent) => {
      if (!e.ctrlKey || e.deltaY === 0) return;
      e.preventDefault();
      const { level, onLevel } = latest.current;
      const at = zoomLevels.indexOf(level) + (e.deltaY > 0 ? -1 : 1);
      const next = zoomLevels[at];
      if (next && next !== level) onLevel(next);
    };
    el.addEventListener("wheel", onWheel, { passive: false });
    return () => el.removeEventListener("wheel", onWheel);
  }, []);

  // Measured before the first paint, so the minimap toggle never shows "off" for one frame.
  useLayoutEffect(() => {
    const el = scroller.current;
    if (!el) return;
    const measure = () => {
      setScroll({ x: el.scrollLeft, y: el.scrollTop, width: el.clientWidth, height: el.clientHeight });
      report.current();
    };
    measure();
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  // Recomputed on scroll, resize or a new picture only: a pointer move renders nothing.
  const markers = scale < 1 ? [] : offscreenEnds(p.layout.nodes, p.view.lines, scroll, padLeft);
  const goTo = (id: Id) => {
    const el = scroller.current;
    const n = p.layout.nodes.find((x) => x.id === id);
    if (!el || !n) return;
    el.scrollLeft = Math.max(0, padLeft + n.box.x + n.box.w / 2 - el.clientWidth / 2);
    el.scrollTop = Math.max(0, n.box.y + n.box.h / 2 - el.clientHeight / 2);
  };
  const levels = zoomLevels.map((id) => ({ id, label: t(`diagram.zoom.${id}`), title: t(`graphFrame.level.${id}`) }));
  return (
    <div className="ah-graph__stage ah-graph__stage--gutter" style={{ "--graph-gutter": `${gutter}px` } as CSSProperties}>
      <div
        className="ah-graph__canvas"
        data-graph-canvas=""
        data-graph-path={p.zoom === false ? "" : undefined}
        ref={scroller}
        style={{ inset: gutter }}
        onScroll={(e) => {
          const el = e.currentTarget;
          setScroll({ x: el.scrollLeft, y: el.scrollTop, width: el.clientWidth, height: el.clientHeight });
        }}
      >
        <div style={{ width: "fit-content", padding: `0 0 ${padBottom}px ${padLeft}px` }}>
          <div style={picture}>
            <div style={scale < 1 ? { width: p.layout.width, transform: `scale(${scale})`, transformOrigin: "0 0" } : undefined}>
              <Diagram label={p.label} layout={p.layout} view={p.view} faces={p.faces} focusId={p.focusId} selectedId={p.selectedId} onSelect={p.onSelect} onOpen={p.onOpen} openTip={t("graphFrame.openTip")} />
            </div>
          </div>
        </div>
      </div>
      {p.changed > 0 && (
        <button type="button" className="ah-btn ah-btn--sm ah-graph__pill" data-graph-changed="" title={t("graphFrame.changedTip")} aria-keyshortcuts="R" onClick={p.onRefresh}>
          {t("graphFrame.changed", { count: p.changed })}
        </button>
      )}
      {markers.map((m) => {
        const title = p.faces.get(m.node)?.title ?? m.node;
        const name = m.more === undefined ? t("graphFrame.offscreen", { name: title }) : t("graphFrame.offscreenMore", { name: title, count: m.more });
        // The gutter's corners stay empty, so a left and a top marker never overlap.
        const across = gutter + m.at - markerHalf;
        const pos =
          m.side === "left"
            ? { left: markerGap, top: across }
            : m.side === "right"
              ? { left: gutter + scroll.width + markerGap, top: across }
              : m.side === "top"
                ? { top: markerGap, left: across }
                : { top: gutter + scroll.height + markerGap, left: across };
        return (
          <button key={m.node} type="button" className="ah-graph__offscreen" style={pos} aria-label={name} title={name} onClick={() => goTo(m.node)}>
            <Icon name={markerIcon[m.side]} size={12} />
          </button>
        );
      })}
      <div className="ah-graph__corner" ref={corner}>
        {scroll.width > 0 && minimapOn && (
          <Minimap
            world={{ width: picture.width + padLeft, height: picture.height + padBottom }}
            width={minimapWidth(picture.width + padLeft, picture.height + padBottom)}
            viewport={scroll}
            nodes={p.layout.nodes.map((n) => ({ id: n.id, x: n.box.x * scale + padLeft, y: n.box.y * scale, width: n.box.w * scale, height: n.box.h * scale, selected: n.id === p.selectedId }))}
            onMove={(to) => scroller.current?.scrollTo?.({ left: to.x, top: to.y })}
          />
        )}
        {p.zoom !== false && <ZoomControls levels={levels} level={p.level} onLevel={(id) => p.onLevel(id as ZoomLevel)} onFit={p.onFit} minimap={{ on: minimapOn, onToggle: toggleMinimap }} />}
      </div>
      {p.children}
    </div>
  );
}

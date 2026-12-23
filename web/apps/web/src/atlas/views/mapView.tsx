import { useEffect, useMemo, useRef, type ReactNode } from "react";
import type { AtlasCanvas, CanvasContext } from "@agentshub/core/atlas/canvas";
import { kindTitle } from "@agentshub/core/atlas/landscape";
import { changedView, put, type ViewWrite } from "@agentshub/core/atlas/selection";
import type { ViewUrl } from "@agentshub/core/atlas/url";
import type { AtlasNode, AtlasSet, AtlasViewId } from "@agentshub/core/atlas/views";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { fitBandLevel, stackRanked, type BandLayoutInput } from "@agentshub/core/layout/bands";
import type { Id, ZoomLevel } from "@agentshub/core/layout/types";
import type { NodeFace } from "../../ui/diagram/Diagram";
import type { LegendItem } from "../../ui/diagram/Legend";
import type { ZoomLevelItem } from "../../ui/diagram/ZoomControls";
import { Chip } from "../../ui/Chip";
import { Kbd } from "../../ui/Kbd";
import { Icon } from "../../ui/ui";
import type { AtlasCanvasProps, AtlasFilters } from "../types";
import { pressedKey } from "../../ui/shortcut";
import { CapLine, facesOf, useFooter, useLaidOut, useToolbar, type LaidOut, type StageKey } from "./canvasStage";
import { nameOf, tipOf, type Said } from "./nodeNotes";
import { useCanvasContext, useDrawn, useOnUrl } from "./viewHooks";

/** Each level is a new layout, never a scale. */
export const mapLevels: readonly ZoomLevelItem[] = (["far", "middle", "near"] as const).map((id) => ({
  id,
  label: t(`atlasMaps.level.${id}`),
  title: t(`atlasMaps.level.${id}Tip`),
}));

/** Names of these kinds are file names: cut in the middle so the end stays. */
const fileKinds = new Set(["file", "script", "claude-md", "config", "doc"]);

/** Selection is not in the key: selecting never lays out again. */
const derivationKey = (u: ViewUrl) => JSON.stringify([u.zoom, u.hide, u.hideEdges, u.hideStates, u.only, u.effects, u.impl]);

export interface MapView {
  canvas: AtlasCanvas;
  laid: LaidOut;
  selectedName: string | null;
  setZoom: (zoom: ZoomLevel) => void;
  zoomBy: (dir: 1 | -1) => void;
  fit: () => void;
  openStack: (id: Id) => void;
  select: (id: Id | null) => void;
  write: (next: ViewWrite, push?: boolean) => void;
  stack: ReactNode | null;
  onKey: (e: StageKey) => boolean;
}

export function useMapView(
  p: AtlasCanvasProps,
  view: AtlasViewId,
  derive: (set: AtlasSet, url: ViewUrl, ctx: CanvasContext) => AtlasCanvas,
  groups: (canvas: AtlasCanvas) => AtlasFilters["groups"] = () => undefined,
  capWords: (selected: AtlasNode) => string | null = () => null,
): MapView {
  const ctx = useCanvasContext(p);
  const key = derivationKey(p.url);
  const canvas = useMemo(() => derive(p.set, p.url, ctx), [p.set, key, ctx, derive]);
  const laid = useLaidOut(canvas, p.selection, p.measure);
  useDrawn(p, laid.drawn);
  useFooter(view, p.set, canvas, laid.layout, p.url.zoom, p.onFooter);

  const onFilters = useRef(p.onFilters);
  onFilters.current = p.onFilters;
  useEffect(() => onFilters.current({ nodes: canvas.nodeRows, edges: canvas.edgeRows, groups: groups(canvas) }), [canvas]);
  useEffect(() => () => onFilters.current(null), []);

  const node = laid.selectedId === null ? null : (canvas.byRef.get(laid.selectedId) ?? null);
  const selectedName = node ? node.label || node.key : null;
  const write = useOnUrl(p);
  const words = useRef(capWords);
  words.current = capWords;
  const own = useMemo(() => (node ? words.current(node) : null), [node, p.set]);
  const toolbar = useMemo(
    (): ReactNode => (
      <>
        {own === null ? (
          <CapLine laid={laid} name={selectedName} />
        ) : (
          <span className="ah-graph__footer" data-atlas-cap="" data-cap-own="">
            {own}
          </span>
        )}
        {canvas.chips.length > 0 && (
          <span className="ah-atlas__chips" role="group" aria-label={t("atlasMaps.chips")}>
            {canvas.chips.map((c) => (
              <Chip key={c.id} pressed={c.on} onClick={() => write(changedView(p.url, "narrow", { only: c.on ? null : c.id }))}>
                {t("atlasMaps.chip", { label: t(c.label.key, c.label.args), count: c.count })}
              </Chip>
            ))}
          </span>
        )}
      </>
    ),
    [laid, selectedName, canvas, p.url, own],
  );
  useToolbar(p.onToolbar, toolbar);

  const setZoom = (zoom: ZoomLevel) => {
    if (zoom !== p.url.zoom) write(changedView(p.url, "zoom", { zoom }));
  };
  const fit = () => {
    const { zoom: _zoom, ...rest } = canvas.input as BandLayoutInput;
    setZoom(fitBandLevel(rest));
  };
  const zoomBy = (dir: 1 | -1) => {
    const next = zoomStep(p.url.zoom, dir);
    if (next) setZoom(next);
  };
  const openStack = (id: Id) => {
    if (isStack(laid, id)) write(stackOpened(p.url));
  };
  const select = (id: Id | null) => {
    const next = selected(p.url, canvas, laid, id);
    if (next) write(next);
  };
  const stack = useStackPanel(p.url, write, canvas, laid);
  /** With `Ctrl`, `Meta` or `Alt` the key is the browser's (`Ctrl+F` finds in the page). */
  const onKey = (e: StageKey) => {
    if (e.ctrlKey || e.metaKey || e.altKey || pressedKey(e, ["f"]) === null) return false;
    fit();
    return true;
  };
  return { canvas, laid, selectedName, setZoom, zoomBy, fit, openStack, select, write, stack, onKey };
}

const zoomOrder: readonly ZoomLevel[] = ["far", "middle", "near"];

export const zoomStep = (z: ZoomLevel, dir: 1 | -1): ZoomLevel | null => zoomOrder[zoomOrder.indexOf(z) + dir] ?? null;

export const isStack = (laid: LaidOut, id: Id): boolean => laid.layout.nodes.find((x) => x.id === id)?.kind === "stack";

/** null clears the selection; undefined means the click changes nothing. */
export function selected(url: ViewUrl, canvas: AtlasCanvas, laid: LaidOut, id: Id | null): ViewWrite | undefined {
  if (id === null) return put(url, { node: null });
  const node = canvas.byRef.get(id);
  if (node) return put(url, { node: node.ref });
  return isStack(laid, id) ? put(url, { node: id }) : undefined;
}

export const stackOpened = (url: ViewUrl): ViewWrite => changedView(url, "zoom", { zoom: zoomIn(url.zoom) });

export const stackGroup = (canvas: AtlasCanvas, n: { group?: Id; type: string }): string => ("groups" in canvas.input ? canvas.input.groups.find((g) => g.id === n.group)?.title : undefined) || kindTitle(n.type);

export function useStackPanel(url: ViewUrl, onUrl: (next: ViewWrite, push?: boolean) => void, canvas: AtlasCanvas, laid: LaidOut): ReactNode | null {
  const write = useRef(onUrl);
  write.current = onUrl;
  return useMemo(() => {
    const n = laid.selectedId === null ? undefined : laid.layout.nodes.find((x) => x.id === laid.selectedId && x.kind === "stack");
    if (!n) return null;
    const ranked = "groups" in canvas.input && n.group !== undefined ? stackRanked(canvas.input, n.group) : [];
    const members = (ranked.length > 0 ? ranked : (n.members ?? [])).flatMap((id) => canvas.byRef.get(id) ?? []);
    const count = n.count ?? members.length;
    const group = stackGroup(canvas, n);
    const flagged = n.flag ?? 0;
    return (
      <div data-stack-panel="">
        <h4 className="ah-rule-title">{t("atlasMaps.stack.title", { count, group })}</h4>
        <p className="ah-atlas__chips" data-stack-chips="">
          <Chip icon={false}>{group}</Chip>
          {flagged > 0 && (
            <Chip tone="warning" data={{ "data-stack-flagged": String(flagged) }}>
              {t("atlasMaps.stack.flaggedChip", { flagged })}
            </Chip>
          )}
        </p>
        <h4 className="ah-rule-title">{t("atlasMaps.stack.notDrawn")}</h4>
        <div className="ah-links">
          {members.slice(0, stackNext).map((m) => (
            <button key={m.ref} type="button" className="ah-links__row" title={m.ref} data-stack-member={m.ref} onClick={() => write.current(put(url, { node: m.ref }))}>
              {m.sourceChanged !== null && <Icon name="time" label={t("atlasMaps.flag.changed")} />}
              <span className="ah-links__title">{m.label || m.key}</span>
            </button>
          ))}
        </div>
        <button type="button" className="ah-btn ah-btn--sm ah-btn--primary" data-stack-zoom="" aria-keyshortcuts="Enter" onClick={() => write.current(stackOpened(url))}>
          {t("atlasMaps.stack.zoomIn")}
          <Kbd>Enter</Kbd>
        </button>
      </div>
    );
  }, [laid, canvas, url]);
}
export const stackNext = 12;

export function stackFace(n: { type: string; count?: number; members?: readonly Id[]; flag?: number }, face: NodeFace, group: string): NodeFace {
  const count = n.count ?? n.members?.length ?? 0;
  const flagged = n.flag ?? 0;
  const title = flagged > 0 ? t("atlasMaps.stack.flagged", { count, flagged }) : t("atlasMaps.stack.more", { count });
  const tooltip = flagged > 0 ? t("atlasMaps.stack.tipFlagged", { count, flagged, group: group.toLowerCase() }) : t("atlasMaps.stack.tip", { count, group: group.toLowerCase() });
  return { ...face, title, subtitle: group, icon: "more-options", bare: true, tooltip, ...(flagged > 0 ? { tone: "warning" as const } : {}) };
}

/** The words also go to the tooltip and the accessible name: the icons alone are silent there. */
export function saidFaces(canvas: AtlasCanvas, laid: LaidOut, faces: Map<Id, NodeFace>, says: (id: Id, node: AtlasNode) => readonly Said[] = () => []): Map<Id, NodeFace> {
  for (const n of laid.layout.nodes) {
    const node = canvas.byRef.get(n.id);
    const face = faces.get(n.id);
    if (!node && face && n.kind === "stack") faces.set(n.id, stackFace(n, face, stackGroup(canvas, n)));
    if (!node || !face) continue;
    const words = [...says(n.id, node)];
    const changed = node.sourceChanged !== null;
    if (words.length === 0 && !changed) continue;
    faces.set(n.id, {
      ...face,
      tooltip: [face.tooltip, ...words.map(tipOf), ...(changed ? [changedTip(node)] : [])].join(t("atlasMaps.tipJoin")),
      marks: [...(face.marks ?? []), ...words.map(nameOf), ...(changed ? [t("atlasMaps.flag.changed")] : [])],
      ...(changed
        ? {
            tone: "warning" as const,
            end: (
              <>
                {face.end}
                <Icon name="time" label={t(flagWords.time)} />
              </>
            ),
          }
        : {}),
    });
  }
  return faces;
}

/** What the marks mean, not the list of kinds (the left column lists them). */
export const mapLegend = (more: readonly LegendItem[] = []): LegendItem[] => [
  { kind: "box", label: t("atlasMaps.legend.built") },
  { kind: "box", state: "planned", label: t("atlasMaps.legend.planned") },
  { kind: "icon", icon: "more-options", label: t("atlasMaps.legend.more") },
  { kind: "icon", icon: "time", color: "var(--warning)", label: t("atlasMaps.legend.changed") },
  ...more,
  { kind: "line", label: t("atlasMaps.legend.link") },
];

export const changedTip = (node: Pick<AtlasNode, "sourceChanged">): string => {
  const c = node.sourceChanged;
  if (c === null) return "";
  const at = new Date(c.at);
  return t("atlasMaps.tip.changed", { file: c.path.slice(c.path.replace(/\\/g, "/").lastIndexOf("/") + 1), at: Number.isNaN(at.getTime()) ? c.at : formatDateTime(at) });
};

const flagWords = { time: "atlasMaps.legend.changed", disconnected: "atlasMaps.legend.uncited", warning: "atlasMaps.legend.citesSuperseded" } as const;

export const zoomIn = (z: ZoomLevel): ZoomLevel => (z === "far" ? "middle" : "near");

export function mapFaces(canvas: AtlasCanvas, laid: LaidOut, dimmed: ReadonlySet<Id> | null = null, name: (n: AtlasNode) => string = (n) => n.label || n.key): Map<Id, NodeFace> {
  const faces = facesOf(canvas, laid);
  for (const n of laid.layout.nodes) {
    const node = canvas.byRef.get(n.id);
    const face = faces.get(n.id);
    if (!face) continue;
    if (node) {
      const note = canvas.notes.get(n.id);
      const marks: ReactNode[] = [];
      if (note?.tag)
        marks.push(
          <span key="tag" className="ah-badge">
            {t(note.tag.key, note.tag.args)}
          </span>,
        );
      const says: string[] = [];
      const tips: string[] = [];
      const names: string[] = [];
      if (note?.struck) {
        tips.push(note.successor ? t("atlasMaps.tip.superseded", { successor: note.successor }) : t("atlasMaps.superseded"));
        names.push(t("atlasMaps.flag.noLonger"), note.successor ? t("atlas.decisions.successor", { successor: note.successor }) : t("atlasMaps.superseded"));
      }
      const changed = node.sourceChanged !== null;
      if (changed) {
        marks.push(<Icon key="time" name="time" label={t(flagWords.time)} />);
        tips.push(changedTip(node));
      }
      if (note?.flagIcon && note.flagIcon !== "time") {
        const word = note.flagWord ?? t(flagWords[note.flagIcon]);
        marks.push(<Icon key="flag" name={note.flagIcon} label={word} />);
        says.push(word);
      }
      const full = node.label && node.label !== node.key ? `${node.label}\n${node.key}` : node.key;
      faces.set(n.id, {
        ...face,
        title: name(node),
        subtitle: kindTitle(node.kind),
        clip: fileKinds.has(node.kind) ? "middle" : "end",
        tooltip: [full, ...(node.work ? [t("uiList.work")] : []), ...says, ...tips].join(t("atlasMaps.tipJoin")),
        ...(says.length > 0 || names.length > 0 || changed ? { marks: [...names, ...says, ...(changed ? [t("atlasMaps.flag.changed")] : [])] } : {}),
        ...(note?.struck ? { struck: true } : {}),
        ...(changed ? { tone: "warning" as const } : {}),
        ...(dimmed !== null ? { dimmed: dimmed.has(n.id) } : {}),
        end: marks.length > 0 ? <>{marks}</> : undefined,
      });
    } else if (n.kind === "stack") faces.set(n.id, stackFace(n, face, stackGroup(canvas, n)));
  }
  return faces;
}

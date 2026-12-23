import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { useSideWidth } from "../ui/SideColumn";
import { diffSets } from "@agentshub/core/atlas/diff";
import { overlayOn, type TaskOverlay } from "@agentshub/core/atlas/overlays";
import { t } from "@agentshub/core/i18n/t";
import { atlasFooter, type AtlasFooterPart } from "@agentshub/core/atlas/footer";
import { tableReveal } from "@agentshub/core/atlas/dataModel";
import {
  applyWrite,
  dropStale,
  hitTarget,
  holderOf,
  knownDrawn,
  layoutStamp,
  moved,
  reach,
  resolveSelection,
  staleKeys,
  type AtlasChange,
  type AtlasDrawn,
  type Known,
  type Move,
  type Reach,
  type Target,
  type ViewWrite,
} from "@agentshub/core/atlas/selection";
import { cardCounts } from "@agentshub/core/atlas/units";
import { defaultAtlasUrl, projectPath, signedItem, signedWord, viewUrl, type AtlasUrl, type C4Level } from "@agentshub/core/atlas/url";
import { writeAtlasUrl } from "@agentshub/core/atlas/write";
import { atlasViewOf, atlasViews, type AtlasSet, type AtlasViewId } from "@agentshub/core/atlas/views";
import type { ZoomLevel } from "@agentshub/core/layout/types";
import { EmptyState } from "../ui/EmptyState";
import { Skeleton } from "../ui/Skeleton";
import { TabBar } from "../ui/TabBar";
import { Banner, Icon } from "../ui/ui";
import { pressedKey } from "../ui/shortcut";
import { toast } from "../shell/toasts";
import { AtlasFooter, atlasHints } from "./AtlasFooter";
import { AtlasHome, homeFooterText, homeViewsText } from "./AtlasHome";
import { AtlasInspector, type AtlasSelection } from "./AtlasInspector";
import { AtlasSidebar, fallbackFilters, type AtlasSidebarProps } from "./AtlasSidebar";
import { AtlasToolbar } from "./AtlasToolbar";
import { AtlasAsOf, AtlasAsOfBanner, noMarkViews, OverlayChips } from "./Overlays";
import { AtlasDiffContext } from "./views/viewHooks";
import { viewInfo, viewTitle } from "./atlasText";
import type { AtlasCanvases, AtlasFilterKey, AtlasFilters, AtlasGenerations, AtlasHit, AtlasHitGroup, AtlasHomeData } from "./types";
import { TreeOverInbox } from "../ui/SplitPane";
import "./atlas.css";

export const atlasLeftCollapseBelow = 1600;
export const atlasRightOverlayAtMost = 1280;

export interface AtlasFrameProps {
  url: AtlasUrl;
  home: AtlasHomeData | null;
  /** The set now, or at `url.asOf`; under `diff` the set now, with `then` holding the past one. */
  set: AtlasSet | null;
  then: AtlasSet | null;
  /** The set now, for the banner's numbers in an as-of view without `diff`; null while it is read. */
  now?: AtlasSet | null;
  tasks?: TaskOverlay | null;
  /** A failed overlay read shows on its chip, never in the frame's Banner. */
  tasksLoading?: boolean;
  tasksError?: string | null;
  loading: boolean;
  error: string | null;
  /** Null until fonts are ready: lines draw, plates wait, and nothing moves when it arrives. */
  measure: ((text: string, icon: boolean) => number) | null;
  viewport: { width: number; height: number };
  onUrl: (next: AtlasUrl, push?: boolean) => void;
  onRefresh: () => void;
  /** Generation events since the picture was read; above 0 shows the refresh pill. */
  regenerated: number;
  search?: readonly AtlasHitGroup[] | null;
  searchError?: string | null;
  /** The selected node read alone when the capped set lacks it, and whether that read runs. */
  nodeSet?: AtlasSet | null;
  nodeLoading?: boolean;
  generations?: AtlasGenerations | null;
  inbox?: ReactNode;
  projects?: AtlasSidebarProps["projects"];
  canvases?: AtlasCanvases;
  onViewport?: (v: { width: number; height: number }) => void;
  origin?: string;
  copy?: (text: string) => Promise<void>;
}

const jumps: Readonly<Record<string, AtlasViewId | null>> = Object.fromEntries<AtlasViewId | null>([["A", null] as const, ...atlasViews.map((v) => [v.jump, v.id] as const)]);
const jumpKeys = Object.keys(jumps).map((k) => k.toLowerCase());
const frameKeys = ["g", "/", "+", "-", "1", "2", "3", "4"] as const;
const zooms: readonly ZoomLevel[] = ["far", "middle", "near"];

/** Inputs that take no text: a key pressed on them is still the frame's. */
const keyless = new Set(["checkbox", "radio", "button", "submit", "reset", "range", "color", "file", "image"]);
const editable = (el: EventTarget | null) =>
  el instanceof HTMLElement &&
  (el.isContentEditable ||
    (el instanceof HTMLInputElement && !keyless.has(el.type)) ||
    ["TEXTAREA", "SELECT"].includes(el.tagName) ||
    el.closest("[role='dialog'],[role='alertdialog'],[role='menu'],[role='listbox'],[popover],.ah-popover") !== null);

function useWindowWidth() {
  const [w, setW] = useState(() => window.innerWidth);
  useEffect(() => {
    const on = () => setW(window.innerWidth);
    window.addEventListener("resize", on);
    return () => window.removeEventListener("resize", on);
  }, []);
  return w;
}

export const openUrl = (url: AtlasUrl, view: AtlasViewId | null): AtlasUrl => ({
  ...defaultAtlasUrl(view),
  project: url.project,
  org: url.org,
});

/** The one place that turns a selection into an address. It takes a resolved `Target`, never a bare ref. */
const selecting = (url: AtlasUrl, to: Target): AtlasUrl =>
  to.at === "here" ? { ...(to.reveal === null ? url : moved(url, "path", to.reveal)), node: to.node } : { ...openUrl(url, to.view), path: [...to.path], node: to.node, row: to.row, step: to.step };

const filterSet = (key: AtlasFilterKey, list: readonly string[]): Move =>
  key === "hide" ? { hide: list } : key === "hideEdges" ? { hideEdges: list } : key === "hideStates" ? { hideStates: list } : key === "effects" ? { effects: list } : { impl: list };

/** The screen passes the origin: the frame never reads the browser's location. */
export const linkOf = (url: AtlasUrl, origin = "") => `${origin}${writeAtlasUrl(url, url).href}`;

/** The Atlas page, pure: all state is the URL (`onUrl`). Every write goes through `write`, by `go` (no selection
 * keys), `select` (a resolved `Target`), `fromView` or `open`. */
export function AtlasFrame(p: AtlasFrameProps) {
  const { url } = p;
  const width = useWindowWidth();
  const [leftOpen, setLeftOpen] = useState<boolean | null>(null);
  const leftCollapsed = leftOpen === null ? width < atlasLeftCollapseBelow : !leftOpen;
  const [leftWidth, leftHandle] = useSideWidth("atlas", "left", leftCollapsed);
  const [tabs, setTabs] = useState<AtlasViewId[]>(() => (url.view ? [url.view] : []));
  const [canvasFooter, setCanvasFooter] = useState<{ view: AtlasViewId | null; parts: readonly AtlasFooterPart[] } | null>(null);
  const root = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (url.view && !tabs.includes(url.view)) setTabs((x) => [...x, url.view as AtlasViewId]);
  }, [url.view]);

  const write = (next: AtlasUrl, push = false) => {
    // A state a reload would not read back is refused; a stale selection key is not carried over.
    const w = writeAtlasUrl(url, dropStale(url, next, stale));
    if (!w.refused) p.onUrl(w.url, push);
  };
  const go = (change: AtlasChange | null, set: Move, push = false) => write(moved(url, change, set), push);
  const select = (to: Target) => write(selecting(url, to), to.at === "view");
  const fromView = (w: ViewWrite, push?: boolean) => write(applyWrite(url, w), push);
  const open = (view: AtlasViewId | null) => write(openUrl(url, view), true);
  const copyLink = (u: AtlasUrl) => {
    const text = linkOf(u, p.origin);
    (p.copy ?? ((x: string) => navigator.clipboard.writeText(x)))(text).then(
      () => toast({ tone: "success", title: t("atlasFrame.linkCopied"), text }),
      () => toast({ tone: "error", title: t("atlasFrame.linkFailed"), text }),
    );
  };
  const up = () => {
    if (url.view === null) return false;
    if (url.path.length > 0) {
      const path = url.view === "project" && url.path.length === 2 ? url.path.slice(0, 1) : url.path.slice(0, -1);
      go("path", { path }, true);
    } else open(null);
    return true;
  };
  const focusSearch = () => {
    if (url.view !== null) open(null);
    window.setTimeout(() => root.current?.ownerDocument.querySelector<HTMLInputElement>("[data-atlas-search] input")?.focus(), 0);
    return true;
  };
  const zoomBy = (d: number) => {
    const at = zooms.indexOf(url.zoom) + d;
    const next = zooms[at];
    if (url.view === null || !next) return false;
    go("zoom", { zoom: next });
    return true;
  };
  const setLevel = (level: C4Level) => {
    const path = url.view === "project" ? projectPath(url.path[0], level) : null;
    if (path === null) return false;
    go("path", { path }, true);
    return true;
  };

  // Registered once: it acts through the latest render's actions.
  const now = { open, up, focusSearch, zoomBy, setLevel };
  const actions = useRef(now);
  actions.current = now;
  useEffect(() => {
    let g = false;
    const onKey = (e: KeyboardEvent) => {
      if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.altKey || editable(e.target)) return;
      const a = actions.current;
      let done = false;
      if (g) {
        g = false;
        const jump = pressedKey(e, jumpKeys)?.toUpperCase();
        if (jump !== undefined) {
          a.open(jumps[jump] ?? null);
          done = true;
        }
      } else {
        const k = pressedKey(e, frameKeys);
        if (k === "g") {
          g = true;
          done = true;
        } else if (k === "/") done = a.focusSearch();
        else if (e.key === "Backspace") done = a.up();
        else if (k === "+") done = a.zoomBy(1);
        else if (k === "-") done = a.zoomBy(-1);
        else if (k !== null) done = a.setLevel((["context", "container", "component", "code"] as const)[Number(k) - 1] as C4Level);
      }
      if (done) e.preventDefault();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  // One callback for the frame's life (a canvas may call it in an effect), bound to the view it was rendered for.
  const viewNow = useRef(url.view);
  viewNow.current = url.view;
  const onFooter = useCallback((parts: readonly AtlasFooterPart[]) => setCanvasFooter({ view: viewNow.current, parts }), []);
  const [toolbar, setToolbar] = useState<{ view: AtlasViewId | null; node: ReactNode } | null>(null);
  const onToolbar = useCallback((node: ReactNode | null) => setToolbar(node === null ? null : { view: viewNow.current, node }), []);
  const [viewFilters, setViewFilters] = useState<{ view: AtlasViewId | null; f: AtlasFilters } | null>(null);
  const onFilters = useCallback((f: AtlasFilters | null) => setViewFilters(f === null ? null : { view: viewNow.current, f }), []);
  const [viewInspector, setViewInspector] = useState<{ view: AtlasViewId | null; node: ReactNode } | null>(null);
  const onInspector = useCallback((node: ReactNode | null) => setViewInspector(node === null ? null : { view: viewNow.current, node }), []);
  const stamp = layoutStamp(url);
  const stampNow = useRef(stamp);
  stampNow.current = stamp;
  // One object while only the selection changes, so the view does not lay out again.
  const forView = useMemo(() => viewUrl(url), [stamp]);
  const [viewDrawn, setViewDrawn] = useState<{ view: AtlasViewId | null; at: string; set: AtlasSet | null; then: AtlasSet | null; drawn: AtlasDrawn } | null>(null);
  const setsNow = useRef<{ set: AtlasSet | null; then: AtlasSet | null }>({ set: null, then: null });
  const onDrawn = useCallback((drawn: AtlasDrawn | null) => setViewDrawn(drawn === null ? null : { view: viewNow.current, at: stampNow.current, ...setsNow.current, drawn }), []);

  const toggled = (list: readonly string[], kind: string, shown: boolean) => (shown ? list.filter((x) => x !== kind) : [...list.filter((x) => x !== kind), kind]);
  /** A hidden list gains or loses the value; a signed list ("-x" hides x, bare words keep only themselves) stays
   * consistent. */
  const toggle = (key: AtlasFilterKey, value: string, shown: boolean) => {
    if (key === "effects" || key === "impl") {
      const list = url[key];
      // A word may itself start with a dash.
      const [hidden, kept] = [signedItem(value, true), signedItem(value, false)];
      const rest = list.filter((x) => x !== hidden && x !== kept);
      const bare = rest.some((x) => !signedWord(x).hidden);
      go("filter", filterSet(key, shown ? (bare ? [...rest, kept] : rest) : bare ? rest : [...rest, hidden]));
    } else go("filter", filterSet(key, toggled(url[key], value, shown)));
  };

  const set = url.view !== null && p.set ? p.set : null;
  setsNow.current = { set, then: p.then };
  const past = url.asOf === null ? null : url.diff ? p.then : set;
  const present = url.asOf === null ? null : url.diff ? set : (p.now ?? null);
  const diff = useMemo(() => (past && present && past.view === present.view && past.view === url.view ? diffSets(past, present) : null), [past, present, url.view]);
  const marks = url.diff && url.view !== null && !noMarkViews.has(url.view) ? diff : null;
  // Overlays count at the as-of instant, else at the moment the picture was read.
  const [clock] = useState(() => new Date().toISOString());
  const at = url.asOf ?? p.home?.readAt ?? clock;
  const tasks = overlayOn(url) === "tasks" ? (p.tasks ?? null) : null;
  const Canvas = url.view !== null ? p.canvases?.[url.view] : undefined;
  const reported = canvasFooter && canvasFooter.view === url.view ? canvasFooter.parts : null;
  const footerParts = url.view !== null && set ? (reported ?? atlasFooter(url.view, null, {}, null, { ...set.server, attrsCapped: set.attrsCapped }, cardCounts(url.view, set))) : undefined;

  // Until the view reports what it draws at a new address, the selection is resolved against the last report so it
  // does not blink; a stale key is judged against the current report only.
  const said = viewDrawn && viewDrawn.view === url.view && viewDrawn.at === stamp && viewDrawn.set === set && viewDrawn.then === p.then ? viewDrawn.drawn : null;
  const drawn = said ?? (viewDrawn && viewDrawn.view === url.view ? viewDrawn.drawn : null);
  // A node removed since is held by the past set.
  const holder = (ref: string) => holderOf(ref, set, url.view !== null && url.diff ? p.then : null);
  const inSet = (ref: string) => holder(ref) !== null;
  const alone: Known = (ref) => (p.nodeSet?.nodes.some((n) => n.ref === ref) ? "yes" : (set === null ? p.loading : !!p.nodeLoading) ? "reading" : "no");
  const known: Known =
    url.view === null
      ? (ref) => (p.home === null ? "reading" : p.home.cards.some((c) => c.view === atlasViewOf(ref)) ? "yes" : "no")
      : // With a canvas: a node it draws, or one past the cap read alone.
        Canvas && set
        ? knownDrawn(drawn, inSet, alone)
        : (ref) => (inSet(ref) ? "yes" : alone(ref));
  const picked = resolveSelection(url, known, drawn);
  const stale = staleKeys(url, url.view !== null && Canvas && set ? knownDrawn(said, inSet, alone) : known, said);
  // A selection key the view declared stale leaves the address at once, by a replace: only after the view reported
  // for this address and both sets are read, and once per address so a refused write cannot loop.
  const settled = url.view !== null && !!Canvas && set !== null && said !== null && (!url.diff || (p.then ?? null) !== null);
  const dropNow = settled && (stale.node || stale.cell || stale.step);
  const address = JSON.stringify([stamp, url.node, url.row, url.col, url.step]);
  const droppedAt = useRef<string | null>(null);
  const drop = useRef(() => undefined as void);
  drop.current = () => write(url);
  // A layout effect: a passive one runs after a click on this commit has written its address, and would overwrite it.
  useLayoutEffect(() => {
    if (!dropNow || droppedAt.current === address) return;
    droppedAt.current = address;
    drop.current();
  }, [dropNow, address]);
  const card = url.view === null && picked?.kind === "node" ? atlasViewOf(picked.ref) : null;
  /** A node the set holds but the view does not draw (hidden kind, other level or module) is refused with the
   * reason. */
  const reachOf = (ref: string): Reach => {
    if (url.view === null) return reach(ref, known, true, "hidden");
    const h = holder(ref);
    const node = h?.set.nodes.find((n) => n.ref === ref) ?? null;
    const hidden = node !== null && url.hide.includes(node.kind);
    const byLevel = url.view === "project" || url.view === "data-model";
    return reach(ref, known, h !== null, byLevel && !hidden ? "level" : "hidden", node !== null && !hidden && url.view === "data-model" ? tableReveal(forView, node) : null);
  };
  const pick = (ref: string) => {
    const to = reachOf(ref).target;
    if (to !== null) select(to);
  };
  const pickedSays =
    picked === null
      ? ""
      : picked.kind === "node"
        ? `${url.view === null ? "card" : "node"}:${picked.ref}`
        : picked.kind === "stack"
          ? `stack:${picked.id}`
          : picked.kind === "cell"
            ? `cell:${picked.row ?? ""}|${picked.col ?? ""}`
            : `step:${picked.n}`;

  let body: ReactNode;
  if (url.view === null)
    body = (
      <AtlasHome
        home={p.home}
        loading={p.loading}
        selected={card}
        onSelect={pick}
        onOpen={(v) => open(v)}
        q={url.q ?? ""}
        results={p.search ?? null}
        searchError={p.searchError ?? null}
        onQuery={(q) => go(null, { q: q === "" ? null : q })}
        onHit={(view: AtlasViewId, hit: AtlasHit) => select(hitTarget(view, hit))}
      />
    );
  else if (set && Canvas)
    body = (
      <Canvas
        url={forView}
        selection={picked}
        set={set}
        then={p.then}
        measure={p.measure}
        viewport={p.viewport}
        onUrl={fromView}
        onFooter={onFooter}
        onToolbar={onToolbar}
        onFilters={onFilters}
        onInspector={onInspector}
        onDrawn={onDrawn}
        onViewport={p.onViewport}
        tasks={tasks}
        at={at}
      />
    );
  else if (set)
    body = (
      <EmptyState icon={atlasViews.find((v) => v.id === url.view)?.icon ?? "project"} title={t("atlasFrame.notDrawn")}>
        {t("atlasFrame.notDrawnText")}
      </EmptyState>
    );
  else if (p.loading) body = <Skeleton variant="block" height="100%" label={t("atlasFrame.loading")} />;
  else body = null;

  const hints = useMemo(() => atlasHints(url.view), [url.view]);
  const homeCard = card !== null ? (p.home?.cards.find((c) => c.view === card) ?? null) : null;
  const held = picked?.kind === "node" ? holder(picked.ref) : null;
  const selection: AtlasSelection =
    url.view === null
      ? homeCard
        ? { card: homeCard, generation: p.home?.generation ?? null }
        : null
      : picked === null
        ? null
        : picked.kind === "node"
          ? { view: url.view, set: held?.set ?? p.nodeSet ?? set, ref: picked.ref, loading: picked.reading, removed: held?.removed ?? false }
          : { own: picked.kind };

  return (
    <AtlasDiffContext.Provider value={marks}>
      {/* Collapsed, the column takes its own width but never more than the stored one: the open Waiting island
          would stretch it. */}
      <div className="ah-atlas__left" data-side="left" style={leftCollapsed ? { maxWidth: leftWidth, position: "relative" } : { width: leftWidth, position: "relative" }} ref={root}>
        {leftHandle}
        <TreeOverInbox
          screen="atlas"
          inbox={p.inbox}
          tree={
            <AtlasSidebar
              home={p.home}
              view={url.view}
              filters={url.view === null || !set ? null : viewFilters && viewFilters.view === url.view ? viewFilters.f : fallbackFilters(url.view, set, url.hide, url.hideEdges)}
              onOpen={(v) => open(v)}
              projects={p.projects}
              path={url.path}
              scope={url.project}
              scenarios={url.view === "dynamic" && set ? set.nodes.filter((n) => n.kind === "scenario").map((n) => ({ key: n.key, label: n.label || n.key })) : null}
              onOpenAt={(v, path) => write({ ...openUrl(url, v), path }, true)}
              onToggle={toggle}
              onReset={url.view === null ? undefined : () => go("filter", { hide: [], hideEdges: [], hideStates: [], effects: [], impl: [] })}
              collapsed={leftCollapsed}
              onCollapse={(c) => setLeftOpen(!c)}
            />
          }
        />
      </div>
      <section className="ah-island ah-atlas min-w-0 flex-1" aria-label={t("nav.atlas")}>
        <div className="ah-island__header ah-atlas__tabs">
          <TabBar
            label={t("atlasFrame.tabs")}
            tabs={[{ id: "home", label: t("atlasFrame.home"), icon: "services" }, ...tabs.map((v) => ({ id: v, label: viewTitle(v), icon: viewInfo(v).icon, closable: true }))]}
            active={url.view ?? "home"}
            onSelect={(id) => open(id === "home" ? null : (id as AtlasViewId))}
            onClose={(id) => {
              setTabs((x) => x.filter((v) => v !== id));
              if (id === url.view) open(null);
            }}
          />
        </div>
        <div className="ah-island__header ah-atlas__header" hidden={url.view === null}>
          <AtlasToolbar
            view={url.view}
            path={url.path}
            onCrumb={(depth) => (depth < 0 ? open(null) : go("path", { path: url.path.slice(0, depth) }, true))}
            onLink={() => copyLink(url)}
            extra={toolbar && toolbar.view === url.view ? toolbar.node : null}
            overlays={url.view === null ? null : <OverlayChips url={forView} tasks={tasks} tasksLoading={!!p.tasksLoading} tasksError={p.tasksError ?? null} onUrl={fromView} />}
            asOf={url.view === null ? null : <AtlasAsOf url={forView} generations={p.generations?.rows ?? null} onUrl={fromView} />}
          />
        </div>
        <AtlasAsOfBanner url={forView} diff={diff} onUrl={fromView} />
        {p.error && <Banner tone="error">{t("atlasFrame.failed", { reason: p.error })}</Banner>}
        <div className="ah-atlas__stage">
          {p.regenerated > 0 && url.asOf === null && (
            <button type="button" className="ah-btn ah-btn--sm ah-atlas__pill" data-regenerated="" onClick={p.onRefresh}>
              <Icon name="update" />
              {t("atlasFrame.regeneratedRefresh")}
            </button>
          )}
          <div className="ah-island__body ah-atlas__body">{body}</div>
        </div>
        <AtlasFooter parts={footerParts} text={url.view === null ? (homeFooterText(url.q ?? "", p.search ?? null) ?? ((url.q ?? "").trim() === "" ? homeViewsText(p.home) : null)) : null} hints={hints} />
      </section>
      <AtlasInspector
        selection={selection}
        generations={p.generations ?? null}
        fresh={url.asOf === null ? p.regenerated : 0}
        onRefresh={p.onRefresh}
        selected={pickedSays}
        reach={reachOf}
        onSelect={select}
        onCopyLink={() => copyLink(url)}
        extra={viewInspector && viewInspector.view === url.view ? viewInspector.node : null}
        overlay={width <= atlasRightOverlayAtMost}
      />
    </AtlasDiffContext.Provider>
  );
}

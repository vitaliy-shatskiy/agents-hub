import { useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
import { flushSync } from "react-dom";
import { useSideWidth } from "../ui/SideColumn";
import { t } from "@agentshub/core/i18n/t";
import { graphFooter } from "@agentshub/core/graph/footer";
import { TreeOverInbox } from "../ui/SplitPane";
import { backFocus, pushFocus } from "@agentshub/core/graph/history";
import { focusOn, selectionOf, type GraphUrl } from "@agentshub/core/graph/url";
import { pathView, type PathsData } from "@agentshub/core/graph/paths";
import { deriveView, layoutInputOf, maxDepth, type DerivedView, type WalkData, type WalkNode } from "@agentshub/core/graph/view";
import { edgeTypeKey, edgeTypes, nodeFamily, nodeIcon, nodeTypeKey, nodeTypeOf, type EdgeType, type NodeType } from "@agentshub/core/graph/vocab";
import { fitLevel, layoutGraph } from "@agentshub/core/layout/layout";
import { selectLayout } from "@agentshub/core/layout/select";
import { defaultMetrics, type GraphLayout, type GraphLayoutInput, type Id, type Line, type PlacedNode, type SelectedLayout } from "@agentshub/core/layout/types";
import type { NodeFace } from "../ui/diagram/Diagram";
import type { LegendItem } from "../ui/diagram/Legend";
import { EmptyState } from "../ui/EmptyState";
import { Skeleton } from "../ui/Skeleton";
import { TabBar } from "../ui/TabBar";
import { Banner, Icon } from "../ui/ui";
import { pressedKey } from "../ui/shortcut";
import { AsOfBanner, sharesMinute, type AsOfCounts } from "./AsOfBar";
import { GraphCanvas } from "./GraphCanvas";
import { GraphFooter } from "./GraphFooter";
import { GraphSidebar } from "./GraphSidebar";
import { GraphStart } from "./GraphStart";
import { GraphToolbar } from "./GraphToolbar";
import { chosenPath } from "./useGraphPaths";
import "./graph.css";

export const graphLeftCollapseBelow = 1600;

export interface GraphExplorerProps {
  url: GraphUrl;
  walk: WalkData | null;
  loading: boolean;
  error: string | null;
  notFound?: boolean;
  missingRef?: string | null;
  paths?: PathsData | null;
  asOf?: (AsOfCounts & { before?: readonly string[]; after?: readonly string[] }) | null;
  measure: ((text: string, icon: boolean) => number) | null;
  viewport: { width: number; height: number };
  onViewport?: (v: { width: number; height: number }) => void;
  onUrl: (next: GraphUrl, push?: boolean) => void;
  onRefresh: () => void;
  changed: number;
  inbox?: ReactNode;
  inspector?: ReactNode;
  search?: ReactNode;
  toolbarExtra?: ReactNode;
}

/** Inputs that take no text: a key pressed on them is still the explorer's. */
const keyless = new Set(["checkbox", "radio", "button", "submit", "reset", "range", "color", "file", "image"]);
const editable = (el: EventTarget | null) =>
  el instanceof HTMLElement && (el.isContentEditable || (el instanceof HTMLInputElement && !keyless.has(el.type)) || ["TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu'],[role='listbox']") !== null);
const digits: readonly string[] = ["1", "2", "3", "4", "5", "6", "7", "8", "9"];
const graphKeys = ["/", "r", "f", "+", "-", ...digits];

/** A capture listener, so it runs before the router's: a focus change to this location came from browser history
 * and is not pushed onto the focus history. */
let popped: string | null = null;
if (typeof window !== "undefined") window.addEventListener("popstate", () => (popped = window.location.pathname + window.location.search), { capture: true });

function useWindowWidth() {
  const [w, setW] = useState(() => window.innerWidth);
  useEffect(() => {
    const on = () => setW(window.innerWidth);
    window.addEventListener("resize", on);
    return () => window.removeEventListener("resize", on);
  }, []);
  return w;
}

const isNodeType = (type: string): type is NodeType => Object.hasOwn(nodeIcon, type);
const typeWord = (type: string) => (isNodeType(type) ? t(nodeTypeKey(type) as "graph.type.task") : "");
const isEdgeType = (type: string): type is EdgeType => (edgeTypes as readonly string[]).includes(type);

function faceOf(n: PlacedNode, byRef: ReadonlyMap<string, WalkNode>, freshness: boolean): NodeFace {
  const known = isNodeType(n.type);
  const icon = known ? nodeIcon[n.type as NodeType] : "unrelated";
  const family = known ? nodeFamily[n.type as NodeType] : 1;
  if (n.kind === "pile") return { title: typeWord(n.type), subtitle: t("graphFrame.pile", { count: n.count ?? 0 }), icon, family, tooltip: typeWord(n.type) };
  if (n.kind === "stack") {
    const more = t("graphFrame.more", { count: n.count ?? 0 });
    return { title: more, subtitle: typeWord(n.type), icon, family, tooltip: more };
  }
  const w = byRef.get(n.id);
  const stale = freshness && !!w?.fact?.stale;
  const retired = freshness && !!w?.fact?.retired;
  return {
    title: w?.task?.title || w?.label || n.id,
    subtitle: [typeWord(n.type), w?.fact?.retired && t("graphFrame.retired"), stale && t("graphFrame.check")].filter(Boolean).join(", "),
    clip: clipped.has(n.type) ? "middle" : undefined,
    icon,
    family,
    work: w?.work || undefined,
    planned: n.type === "missing" || undefined,
    tone: stale ? "warning" : undefined,
    dimmed: retired ? true : undefined,
    end: stale ? <Icon name="time" /> : undefined,
    tooltip: n.id,
  };
}

const clipped = new Set(["card", "doc", "script", "config"]);

function litWithout(layout: GraphLayout, view: SelectedLayout): Set<Id> {
  const lit = new Set<Id>();
  const withLines = new Set<Id>();
  for (const l of view.lines) {
    withLines.add(l.a);
    withLines.add(l.b);
    if (l.tone !== "dimmed") lit.add(l.a).add(l.b);
  }
  for (const n of layout.nodes) if (!withLines.has(n.id)) lit.add(n.id);
  return lit;
}

const noCaps = { nodesCapped: false, edgesCapped: false, edgesTotal: 0 };

type Built = { view: DerivedView; input: GraphLayoutInput; layout: GraphLayout } | { failed: string } | null;

/** Pure: every count comes from `deriveView` and the layout, never from what is drawn. State is in the URL; the
 * focus history stays in the page. */
export function GraphExplorer(p: GraphExplorerProps) {
  const { url } = p;
  const pathMode = url.mode === "path";
  const depthMax = url.mode === "impact" ? maxDepth.impact : maxDepth.neighbourhood;
  const width = useWindowWidth();
  const [leftOpen, setLeftOpen] = useState<boolean | null>(null);
  const leftCollapsed = leftOpen === null ? width < graphLeftCollapseBelow : !leftOpen;
  const [leftWidth, leftHandle] = useSideWidth("graph", "left", leftCollapsed);
  const root = useRef<HTMLDivElement>(null);
  const captionId = useId();

  const [history, setHistory] = useState<string[]>(() => (url.focus ? [url.focus] : []));
  const backing = useRef<string | null>(null);
  useEffect(() => {
    if (!url.focus) return;
    if (backing.current === url.focus) {
      backing.current = null;
      return;
    }
    const f = url.focus;
    if (popped !== null && popped === window.location.pathname + window.location.search) {
      popped = null;
      setHistory((h) => {
        const at = h.lastIndexOf(f);
        return at >= 0 ? h.slice(0, at + 1) : pushFocus(h, f);
      });
      return;
    }
    setHistory((h) => pushFocus(h, f));
  }, [url.focus]);

  // Compared by value, so a URL change that keeps them lays nothing out again.
  const hiddenNodes = url.hiddenNodeTypes.join(",");
  const hiddenEdges = url.hiddenEdgeTypes.join(",");
  const filter = useMemo(() => ({ hiddenNodeTypes: new Set(url.hiddenNodeTypes), hiddenEdgeTypes: new Set(url.hiddenEdgeTypes), freshness: url.freshness }), [hiddenNodes, hiddenEdges, url.freshness]);
  const openKey = JSON.stringify(Object.entries(url.open).sort());
  const open = useMemo(() => url.open, [openKey]);
  const vw = p.viewport.width;
  const vh = p.viewport.height;

  const pathsFound = p.paths?.paths.length ?? 0;
  const chosen = chosenPath(url.path, pathsFound);
  const built = useMemo((): Built => {
    if (pathMode ? !p.paths : !p.walk) return null;
    try {
      const view = pathMode ? pathView(p.paths as PathsData, 0) : deriveView(p.walk as WalkData, filter);
      const input = layoutInputOf(view, { viewport: { width: vw, height: vh }, zoom: pathMode ? "near" : url.level, openPiles: pathMode ? {} : open });
      return { view, input, layout: layoutGraph(input) };
    } catch (e) {
      return { failed: e instanceof Error ? e.message : String(e) };
    }
  }, [p.walk, p.paths, pathMode, filter, vw, vh, url.level, open]);
  const ok = built && "layout" in built ? built : null;
  const view = ok?.view ?? null;
  const layout = ok?.layout ?? null;

  const measure = p.measure;
  const plate = useCallback(
    (line: Line) => {
      const text = isEdgeType(line.type) ? t(edgeTypeKey(line.type) as "graph.edge.links") : t("graphFrame.mixed", { count: line.ids.length });
      return { text, width: measure ? measure(text, line.origin !== "file") : 0 };
    },
    [measure],
  );
  // With no `sel` the focus is the selection.
  const sel = selectionOf(url);
  const selected = useMemo((): SelectedLayout | null => {
    if (!layout) return null;
    // A selected focus draws as nothing selected: its lines keep their tones.
    const s = selectLayout(layout, { selected: sel === url.focus ? null : sel, path: chosen }, plate);
    return measure ? s : { ...s, labels: [], dropped: 0 };
  }, [layout, sel, url.focus, chosen, plate, measure]);

  const focusSelected = url.focus !== null && sel === url.focus;
  const faces = useMemo(() => {
    const m = new Map<Id, NodeFace>();
    if (!layout || !view) return m;
    // With the focus selected the kit would dim every node off its lines, so the unselected dimming is kept.
    const lit = focusSelected && selected ? litWithout(layout, selected) : null;
    for (const n of layout.nodes) {
      const f = faceOf(n, view.byRef, url.freshness);
      m.set(n.id, lit && f.dimmed === undefined ? { ...f, dimmed: !lit.has(n.id) } : f);
    }
    for (const g of layout.groups) {
      const known = isNodeType(g.type);
      const face: NodeFace = { title: typeWord(g.type), subtitle: "", icon: known ? nodeIcon[g.type as NodeType] : "unrelated", family: known ? nodeFamily[g.type as NodeType] : 1, tooltip: typeWord(g.type) };
      m.set(g.id, lit ? { ...face, dimmed: !layout.nodes.some((n) => n.group === g.id && lit.has(n.id)) } : face);
    }
    return m;
  }, [layout, view, url.freshness, focusSelected, selected]);

  const legend = useMemo((): LegendItem[] => {
    const types = (view?.nodeRows ?? []).filter((r) => r.checked && r.count > 0);
    return [
      ...types.map((r) => ({ viz: nodeFamily[r.type], label: typeWord(r.type) })),
      { kind: "line" as const, label: t("graphFrame.legend.toward") },
      { kind: "line" as const, state: "dimmed" as const, label: t("graphFrame.legend.other") },
      { kind: "line" as const, state: "selected" as const, label: t("graphFrame.legend.selected") },
    ];
  }, [view]);

  const set = (next: Partial<GraphUrl>, push = false) => p.onUrl({ ...url, ...next }, push);
  const refocus = (id: string) => p.onUrl(focusOn(url, id), true);
  const setDepth = (d: number) => {
    if (d >= 1 && d <= depthMax && d !== url.depth) set({ depth: d });
  };
  const back = () => {
    const b = backFocus(history);
    if (b.focus === null) return false;
    backing.current = b.focus;
    setHistory(b.history);
    refocus(b.focus);
    return true;
  };
  // Kept for the focus it was asked for; a picked level draws full size again.
  const [fitFor, setFitFor] = useState<string | null>(null);
  const fit = () => {
    if (!ok || pathMode) return;
    setFitFor(url.focus);
    const { zoom: _zoom, ...rest } = ok.input;
    const level = fitLevel(rest);
    if (level !== url.level) set({ level });
  };
  const onOpen = (id: Id) => {
    const n = layout?.nodes.find((x) => x.id === id);
    if (n?.kind === "pile") set({ open: { ...url.open, [id]: defaultMetrics.pileStep } });
    else if (n?.kind === "stack" && n.group !== undefined) set({ open: { ...url.open, [n.group]: (url.open[n.group] ?? 0) + defaultMetrics.pileStep } });
    else if (n?.kind === "stack") set({ level: "near" });
    // Refocusing the focus would close the opened piles and push a repeat.
    else if (id !== url.focus || pathMode) refocus(id);
  };
  const focusSearch = () => {
    const el = root.current?.querySelector<HTMLElement>("[data-graph-search] input, [data-graph-search] [tabindex]");
    el?.focus();
    return !!el;
  };
  const openSearch = () => {
    // The collapsed column holds no field: it is drawn first, then focused in the same key press or click.
    if (leftCollapsed) flushSync(() => setLeftOpen(true));
    return focusSearch();
  };

  // Registered once: it acts through the latest render's actions.
  const pickPath = (i: number) => {
    if (i >= pathsFound) return false;
    if (i !== url.path) set({ path: i as 0 | 1 | 2 });
    return true;
  };
  const now = { setDepth, back, fit, focusSearch, openSearch, pickPath, refresh: p.onRefresh, depth: url.depth, enabled: !!url.focus && !pathMode, pathMode };
  const actions = useRef(now);
  actions.current = now;
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      // Ctrl, Alt and Meta chords stay the browser's.
      if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.altKey || editable(e.target)) return;
      const a = actions.current;
      const k = pressedKey(e, graphKeys) ?? e.key;
      const digit = digits.includes(k) ? Number(k) : null;
      let done = false;
      if (k === "/") done = a.openSearch();
      else if (k === "r") {
        a.refresh();
        done = true;
      } else if (k === "Backspace") done = a.back();
      else if (a.pathMode) {
        if (digit !== null && digit <= 3) done = a.pickPath(digit - 1);
      } else if (!a.enabled) return;
      else if (k === "f") {
        a.fit();
        done = true;
      } else if (digit !== null) {
        a.setDepth(digit);
        done = true;
      } else if (k === "+") {
        a.setDepth(a.depth + 1);
        done = true;
      } else if (k === "-") {
        a.setDepth(a.depth - 1);
        done = true;
      }
      if (done) e.preventDefault();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  const noFocus = !url.focus;
  useEffect(() => {
    if (noFocus) actions.current.focusSearch();
  }, [noFocus]);

  const toggled = <T extends string>(list: readonly T[], type: T, shown: boolean) => (shown ? list.filter((x) => x !== type) : [...list.filter((x) => x !== type), type]);
  const focusNode = url.focus ? view?.byRef.get(url.focus) : undefined;
  const focusName = url.focus ? focusNode?.task?.title || focusNode?.label || url.focus : null;
  const failed = p.error ?? (built && "failed" in built ? built.failed : null);

  let body: ReactNode = null;
  if (!url.focus) body = <GraphStart scope={{ project: url.project, org: url.org }} onPick={refocus} onSearch={openSearch} />;
  else if (pathMode && (!url.to || url.to === url.focus))
    body = (
      <EmptyState icon="connected" title={t("graphPath.needTo")}>
        {t("graphPath.needToHint")}
      </EmptyState>
    );
  else if (p.notFound) body = <EmptyState icon="help" title={t("graphFrame.notFound", { ref: p.missingRef ?? url.focus })} />;
  else if (pathMode && p.paths && p.paths.paths.length === 0) body = <EmptyState icon="connected" title={t("graphPath.none", { steps: p.paths.maxSteps })} />;
  else if (layout && selected)
    body = (
      <GraphCanvas
        label={t("graphFrame.canvas", { name: focusName ?? url.focus })}
        layout={layout}
        view={selected}
        faces={faces}
        focusId={url.focus}
        selectedId={sel}
        onSelect={(id) => set({ selected: id })}
        onOpen={onOpen}
        level={url.level}
        onLevel={(level) => {
          if (pathMode) return;
          setFitFor(null);
          set({ level });
        }}
        zoom={!pathMode}
        onFit={fit}
        fitted={!pathMode && fitFor === url.focus}
        changed={p.changed}
        onRefresh={p.onRefresh}
        onViewport={p.onViewport}
      />
    );
  else if (p.loading) body = <Skeleton variant="block" height="100%" label={t(pathMode ? "graphPath.loading" : "graphFrame.loading")} />;

  const footer =
    layout && view && (pathMode ? p.paths && p.paths.paths.length > 0 : p.walk)
      ? graphFooter(layout, url.level, url.mode, pathMode || !p.walk ? noCaps : { nodesCapped: p.walk.nodesCapped, edgesCapped: p.walk.edgesCapped, edgesTotal: p.walk.edgesTotal }, view.unreachable)
      : null;

  return (
    <>
      <div className="ah-graph__left" data-side="left" style={leftCollapsed ? { maxWidth: leftWidth, position: "relative" } : { width: leftWidth, position: "relative" }} ref={root}>
        {leftHandle}
        <TreeOverInbox
          screen="graph"
          inbox={p.inbox}
          tree={
            <GraphSidebar
              search={
                pathMode ? (
                  <>
                    {p.search}
                    <p className="ah-secondary" data-path-caption="" id={captionId}>
                      {t("graphPath.filtersOff")}
                    </p>
                  </>
                ) : (
                  p.search
                )
              }
              describedBy={pathMode ? captionId : undefined}
              nodeRows={view?.nodeRows ?? []}
              edgeRows={view?.edgeRows ?? []}
              badge={view?.badge ?? { nodes: 0, edges: 0 }}
              onNodeType={(type, shown) => set({ hiddenNodeTypes: toggled(url.hiddenNodeTypes, type, shown) })}
              onEdgeType={(type, shown) => set({ hiddenEdgeTypes: toggled(url.hiddenEdgeTypes, type, shown) })}
              collapsed={leftCollapsed}
              onCollapse={(c) => setLeftOpen(!c)}
            />
          }
        />
      </div>
      <section className="ah-island ah-graph min-w-0 flex-1" aria-label={t("nav.graph")}>
        <div className="ah-island__header ah-island__header--ruled">
          <div className="ah-island__tabs">
            <div className="ah-tabstrip">
              <TabBar
                label={t("graphFrame.modes")}
                tabs={[
                  { id: "neighbourhood", label: t("graphFrame.mode.neighbourhood"), icon: "locate" },
                  { id: "path", label: t("graphFrame.mode.path"), icon: "compare" },
                  { id: "impact", label: t("graphFrame.mode.impact"), icon: "activity" },
                ]}
                active={url.mode}
                onSelect={(id) => {
                  const mode = id as GraphUrl["mode"];
                  // Path reads the graph as it is now: entering it leaves the as-of view.
                  if (mode !== url.mode)
                    set({ mode, depth: Math.min(url.depth, mode === "impact" ? maxDepth.impact : maxDepth.neighbourhood), selected: mode === "path" ? null : url.focus, open: {}, ...(mode === "path" ? { asOf: null } : {}) });
                }}
              />
            </div>
          </div>
        </div>
        <div className="ah-island__header ah-graph__header">
          <GraphToolbar
            maxDepth={depthMax}
            depth={url.depth}
            onDepth={setDepth}
            canBack={history.length > 1}
            onBack={back}
            focusName={pathMode ? null : focusName}
            focusType={focusNode ? nodeTypeOf(focusNode.kind, focusNode.unresolved) : null}
            impact={url.mode === "impact"}
            freshness={url.freshness}
            stale={view?.staleInView ?? 0}
            onFreshness={(on) => set({ freshness: on })}
            legend={layout && selected ? legend : undefined}
            extra={p.toolbarExtra}
          />
        </div>
        {!pathMode && url.asOf && <AsOfBanner at={url.asOf} counts={p.asOf ?? null} seconds={sharesMinute(url.asOf, p.asOf?.before, p.asOf?.after)} onBack={() => set({ asOf: null })} />}
        {failed && <Banner tone="error">{t("graphFrame.failed", { reason: failed })}</Banner>}
        <div className="ah-island__body ah-graph__body">{body}</div>
        {footer && <GraphFooter parts={footer} depth={pathMode ? undefined : url.depth} path={pathMode} />}
      </section>
      {p.inspector}
    </>
  );
}

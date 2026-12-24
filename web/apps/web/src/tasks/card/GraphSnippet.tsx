import { useEffect, useMemo, useRef, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { defaultGraphUrl, formatGraphUrl } from "@agentshub/core/graph/url";
import { deriveView, layoutInputOf, type DerivedView, type WalkNode } from "@agentshub/core/graph/view";
import { nodeFamily, nodeIcon, nodeTypeKey, type NodeType } from "@agentshub/core/graph/vocab";
import { layoutGraph } from "@agentshub/core/layout/layout";
import { selectLayout } from "@agentshub/core/layout/select";
import type { GraphLayout, Id, PlacedNode, SelectedLayout } from "@agentshub/core/layout/types";
import { navigate } from "../../routes";
import { session } from "../../state";
import { useGraphWalk, type WalkQuestion } from "../../graph/useGraphWalk";
import { Diagram, type NodeFace } from "../../ui/diagram/Diagram";
import { Button } from "../../ui/Button";
import { Skeleton } from "../../ui/Skeleton";
import { useCentredFocus } from "../../graph/GraphCanvas";

/** What the hub answers to every graph read when `Graph:Enabled` is false. */
const graphOff = "the graph is not enabled on this hub (Graph:Enabled)";

const snippetHeight = 240;
/** Used before the card has been measured. */
const guessWidth = 320;

const isNodeType = (type: string): type is NodeType => Object.hasOwn(nodeIcon, type);
const typeWord = (type: string) => (isNodeType(type) ? t(nodeTypeKey(type) as "graph.type.task") : "");

function faceOf(n: PlacedNode, byRef: ReadonlyMap<string, WalkNode>): NodeFace {
  const known = isNodeType(n.type);
  const icon = known ? nodeIcon[n.type as NodeType] : "unrelated";
  const family = known ? nodeFamily[n.type as NodeType] : 1;
  if (n.kind === "pile") return { title: typeWord(n.type), subtitle: t("graphFrame.pile", { count: n.count ?? 0 }), icon, family, tooltip: typeWord(n.type) };
  if (n.kind === "stack") {
    const more = t("graphFrame.more", { count: n.count ?? 0 });
    return { title: more, subtitle: typeWord(n.type), icon, family, tooltip: more };
  }
  const w = byRef.get(n.id);
  return {
    title: w?.task?.title || w?.label || n.id,
    subtitle: w?.kind ?? "",
    mono: true,
    icon,
    family,
    work: w?.work || undefined,
    planned: n.type === "missing" || undefined,
    tooltip: n.id,
  };
}

const emptyLayout: GraphLayout = { nodes: [], groups: [], lines: [], width: 0, height: 0 } as unknown as GraphLayout;

const graphAt = (focus: string, project: string) => `/graph${formatGraphUrl({ ...defaultGraphUrl(), focus, project })}`;

/** The task's 1-hop neighbourhood, read-only, scoped to its project. No node or no link says so; with the graph
 * off on the hub the section is hidden. A newer answer is drawn at once. */
export function GraphSnippet({ code, project }: { code: string; project: string }) {
  const focus = `task:${code}`;
  const question = useMemo((): WalkQuestion | null => ({ focus, mode: "neighbourhood", depth: 1, project, org: null, asOf: null }), [focus, project]);
  const walk = useGraphWalk(question);

  // A change the walk holds back behind its pill is drawn at once.
  useEffect(() => {
    if (walk.changed > 0) walk.refresh();
  }, [walk.changed, walk.refresh]);

  // A sign-in after a failed read reads again.
  const failed = useRef({ error: walk.error, refresh: walk.refresh });
  failed.current = { error: walk.error, refresh: walk.refresh };
  useEffect(() => {
    let was = session.get();
    return session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && was !== "signedIn" && failed.current.error !== null) failed.current.refresh();
      was = now;
    });
  }, []);

  const box = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(guessWidth);
  useEffect(() => {
    const el = box.current;
    if (!el || typeof ResizeObserver === "undefined") return;
    const measure = () => el.clientWidth > 0 && setWidth(el.clientWidth);
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const [selected, setSelected] = useState<Id | null>(null);
  useEffect(() => setSelected(null), [focus]);

  const built = useMemo((): { view: DerivedView; layout: GraphLayout } | { failed: string } | null => {
    if (!walk.walk) return null;
    try {
      const view = deriveView(walk.walk, { hiddenNodeTypes: new Set(), hiddenEdgeTypes: new Set(), freshness: false });
      const layout = layoutGraph(layoutInputOf(view, { viewport: { width, height: snippetHeight }, zoom: "middle", openPiles: {} }));
      return { view, layout };
    } catch (e) {
      return { failed: e instanceof Error ? e.message : String(e) };
    }
  }, [walk.walk, width]);
  const ok = built && "layout" in built ? built : null;
  const layout: GraphLayout | null = ok?.layout ?? null;
  // Opens with the task's own node in the middle of the visible part.
  const scroller = useRef<HTMLDivElement>(null);
  useCentredFocus(scroller, layout ?? emptyLayout);
  const picture = useMemo((): SelectedLayout | null => {
    if (!layout) return null;
    // No edge labels at this size.
    return { ...selectLayout(layout, { selected }, () => ({ text: "", width: 0 })), labels: [], dropped: 0 };
  }, [layout, selected]);
  const faces = useMemo(() => {
    const m = new Map<Id, NodeFace>();
    if (!layout || !ok) return m;
    for (const n of layout.nodes) m.set(n.id, faceOf(n, ok.view.byRef));
    return m;
  }, [layout, ok]);

  const onOpen = (id: Id) => {
    const n = layout?.nodes.find((x) => x.id === id);
    navigate(graphAt(n?.kind === "node" ? id : focus, project));
  };

  if (walk.error === graphOff) return null;
  const lone = !!walk.walk && walk.walk.nodes.length <= 1 && walk.walk.edges.length === 0;
  const failure = walk.error ?? (built && "failed" in built ? built.failed : null);
  let body = null;
  if (walk.notFound || lone) body = <p className="ah-secondary">{t("graphSnippet.empty")}</p>;
  else if (failure !== null) body = <p className="ah-secondary">{t("graphFrame.failed", { reason: failure })}</p>;
  else if (layout && picture)
    body = (
      // Not the explorer's .ah-graph__canvas: that one is absolutely positioned and would leave the section.
      <div className="overflow-auto" style={{ maxHeight: snippetHeight }} ref={scroller}>
        <Diagram label={t("graphFrame.canvas", { name: ok?.view.byRef.get(focus)?.task?.title || code })} layout={layout} view={picture} faces={faces} focusId={focus} selectedId={selected} onSelect={setSelected} onOpen={onOpen} />
      </div>
    );
  else if (walk.loading) body = <Skeleton variant="block" height={snippetHeight} label={t("graphFrame.loading")} />;

  return (
    <section className="ah-inspector__section" aria-label={t("tasksCard.neighbours.title")} ref={box}>
      <div className="flex items-center justify-between gap-2">
        <h4>{t("tasksCard.neighbours.title")}</h4>
        <Button small icon="connected" onClick={() => navigate(graphAt(focus, project))}>
          {t("graphSnippet.open")}
        </Button>
      </div>
      {body}
    </section>
  );
}

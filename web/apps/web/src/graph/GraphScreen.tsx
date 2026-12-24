import { useEffect, useMemo, useRef, useState } from "react";
import { focusOn, formatGraphUrl, parseGraphUrl, selectionOf, type GraphUrl } from "@agentshub/core/graph/url";
import { deriveView, layoutInputOf, type WalkData } from "@agentshub/core/graph/view";
import { layoutGraph } from "@agentshub/core/layout/layout";
import { t } from "@agentshub/core/i18n/t";
import { parseTasksUrl, tasksUrl } from "@agentshub/core/tasks/filter";
import { location$, navigate } from "../routes";
import { useStore } from "../state";
import { RightColumn } from "../shell/RightTools";
import type { ScreenProps } from "../shell/screen";
import { createPlateMeasurer } from "../ui/diagram/measure";
import type { LiveFeed, TasksPaneProps } from "../tasks/TasksScreen";
import { WaitingIsland } from "../tasks/WaitingIsland";
import { AsOfBar } from "./AsOfBar";
import { GraphExplorer } from "./GraphExplorer";
import { GraphInspector, pileListed, useNodeName, type PileInfo } from "./GraphInspector";
import { GraphSearch } from "./GraphSearch";
import { PathBar, PathSteps } from "./PathBar";
import { chosenPath, pathsQuestionOf, useGraphPaths } from "./useGraphPaths";
import { questionOf, useGraphWalk } from "./useGraphWalk";

/** The Graph's inbox gets no live task updates. */
const quietFeed: LiveFeed = { on: () => () => undefined, onRefetch: () => () => undefined };

const guess = () => ({ width: Math.max(320, window.innerWidth - 400), height: Math.max(240, window.innerHeight - 200) });

/** The layout is a pure function of the same input as the explorer's, so the pile ids agree. */
export function pileOf(walk: WalkData | null, url: GraphUrl, viewport: { width: number; height: number }): PileInfo | null {
  if (!walk || !url.selected?.startsWith("pile:") || url.mode === "path") return null;
  try {
    const view = deriveView(walk, { hiddenNodeTypes: new Set(url.hiddenNodeTypes), hiddenEdgeTypes: new Set(url.hiddenEdgeTypes), freshness: url.freshness });
    const layout = layoutGraph(layoutInputOf(view, { viewport, zoom: url.level, openPiles: url.open }));
    const pile = layout.nodes.find((n) => n.id === url.selected && n.kind === "pile");
    if (pile) {
      const members = (pile.members ?? []).slice(0, pileListed).flatMap((id) => view.byRef.get(id) ?? []);
      return { type: pile.type, count: pile.count ?? pile.members?.length ?? 0, members };
    }
    // An opened pile keeps its id as the group of its first nodes and its "+N more".
    const group = layout.groups.find((g) => g.id === url.selected);
    if (!group) return null;
    const inGroup = layout.nodes.filter((n) => n.group === group.id).flatMap((n) => (n.kind === "node" ? [n.id] : (n.members ?? [])));
    return { type: group.type, count: group.count, members: inGroup.slice(0, pileListed).flatMap((id) => view.byRef.get(id) ?? []) };
  } catch (e) {
    console.error("graph: the selected pile cannot be laid out", e);
    return null;
  }
}

export const refName = (ref: string) =>
  ref
    .slice(ref.indexOf(":") + 1)
    .split(/[\\/]/)
    .pop() || ref;

const toCanvas = () => document.querySelector<HTMLElement>(".ah-diagram [tabindex='0']")?.focus();

export function GraphScreen({ children }: ScreenProps) {
  const loc = useStore(location$);
  const [path = "/graph", search = ""] = loc.split("?");
  const url = useMemo(() => parseGraphUrl(search), [search]);
  const question = questionOf(url);
  const walk = useGraphWalk(question);
  const pathMode = url.mode === "path";
  const paths = useGraphPaths(pathsQuestionOf(url));
  const [measure, setMeasure] = useState<((text: string, icon: boolean) => number) | null>(null);
  const [viewport, setViewport] = useState(guess);
  const [inspectorOpen, setInspectorOpen] = useState(true);

  useEffect(() => {
    let live = true;
    createPlateMeasurer().then(
      (m) => live && setMeasure(() => m),
      (e: unknown) => console.error("graph: label plates cannot be measured; labels stay hidden", e),
    );
    return () => {
      live = false;
    };
  }, []);

  const onUrl = (next: GraphUrl, push = false) => navigate(`${path}${formatGraphUrl(next)}`, !push);
  const scope = { project: url.project, org: url.org };
  // A newer answer makes the inspector read its node again; the first walk of a question does not.
  const drawn = pathMode ? paths.paths : walk.walk;
  const stamp = useRef<{ walk: unknown; n: number }>({ walk: null, n: 0 });
  if (stamp.current.walk !== drawn) stamp.current = { walk: drawn, n: stamp.current.n + (stamp.current.walk && drawn ? 1 : 0) };
  const refocus = (ref: string) => onUrl(focusOn(url, ref), true);
  const found = paths.paths?.paths.length ?? 0;
  const chosen = chosenPath(url.path, found);
  const nameOf = (n: { task?: { title: string } | null; label: string; ref: string }) => n.task?.title || n.label || n.ref;
  const pathNode = (ref: string) => (paths.paths ? [paths.paths.from, paths.paths.to, ...paths.paths.paths.flatMap((x) => x.nodes)].find((n) => n.ref === ref) : undefined);
  useEffect(() => {
    if (pathMode && paths.paths && url.path !== chosen) onUrl({ ...url, path: chosen }, false);
  }, [pathMode, paths.paths, url.path, chosen]);
  const onTo = (ref: string) => onUrl({ ...url, to: ref, path: 0, selected: null }, false);
  const toRef = url.to && url.to !== url.focus ? url.to : null;
  const fromRead = useNodeName(pathMode && !paths.paths ? url.focus : null, scope);
  const toRead = useNodeName(pathMode && !paths.paths ? toRef : null, scope);
  const toolbarExtra = pathMode ? (
    <PathBar
      fromName={paths.paths ? nameOf(paths.paths.from) : (fromRead ?? refName(url.focus ?? ""))}
      toName={toRef ? (paths.paths ? nameOf(paths.paths.to) : (toRead ?? refName(toRef))) : null}
      scope={scope}
      found={found}
      chosen={chosen}
      onTo={onTo}
      onChoose={(path) => onUrl({ ...url, path }, false)}
    />
  ) : (
    <AsOfBar at={url.asOf} before={walk.asOf?.before ?? null} after={walk.asOf?.after ?? null} onPick={(asOf) => onUrl({ ...url, asOf }, false)} />
  );
  // Path reads the graph as it is now, so an instant in the URL is dropped.
  useEffect(() => {
    if (pathMode && url.asOf) onUrl({ ...url, asOf: null }, false);
  }, [pathMode, url.asOf]);
  const hiddenNodes = url.hiddenNodeTypes.join(",");
  const hiddenEdges = url.hiddenEdgeTypes.join(",");
  const openKey = JSON.stringify(Object.entries(url.open).sort());
  const pile = useMemo(() => pileOf(walk.walk, url, viewport), [walk.walk, url.selected, url.mode, hiddenNodes, hiddenEdges, url.freshness, url.level, openKey, viewport]);

  const tasks = useMemo(() => parseTasksUrl(search), [search]);
  const inboxPane: TasksPaneProps = {
    url: tasks,
    filter: tasks.filter,
    setUrl: (u) => navigate(`/tasks${tasksUrl(u)}`),
    scopeName: url.project ?? "",
    active: false,
    live: quietFeed,
    counts: null,
  };

  const sel = url.selected || pathMode || walk.walk?.nodes.some((n) => n.ref === url.focus) ? selectionOf(url) : null;
  const inspector = (
    <GraphInspector
      selected={sel}
      node={sel ? ((pathMode ? pathNode(sel) : walk.walk?.nodes.find((n) => n.ref === sel)) ?? null) : null}
      pile={pile}
      scope={scope}
      isFocus={sel !== null && sel === url.focus}
      onFocus={refocus}
      readStamp={stamp.current.n}
      onClose={() => setInspectorOpen(false)}
    />
  );

  return children({
    main: (
      <GraphExplorer
        url={url}
        walk={walk.walk}
        paths={paths.paths}
        loading={pathMode ? paths.loading : walk.loading}
        error={pathMode ? paths.error : walk.error}
        notFound={pathMode ? paths.missing !== null : walk.notFound}
        missingRef={paths.missing}
        asOf={pathMode ? null : walk.asOf}
        measure={measure}
        viewport={viewport}
        onViewport={(v) => setViewport((was) => (was.width === v.width && was.height === v.height ? was : v))}
        onUrl={onUrl}
        onRefresh={pathMode ? paths.refresh : walk.refresh}
        changed={pathMode ? paths.changed : walk.changed}
        toolbarExtra={toolbarExtra}
        inbox={<WaitingIsland {...inboxPane} startCollapsed />}
        search={<GraphSearch scope={scope} onPick={refocus} onEscape={toCanvas} />}
        inspector={
          <RightColumn tools={[{ id: "inspector", icon: "info", label: t("graphInspector.title"), open: inspectorOpen, onOpen: setInspectorOpen }]} screen="graph">
            {pathMode && paths.paths?.paths[chosen] ? (
              <div style={{ display: "flex", flexDirection: "column", flex: "1 1 0", minHeight: 0 }}>
                <PathSteps path={paths.paths.paths[chosen]} index={chosen} selected={url.selected} onSelect={(ref) => onUrl({ ...url, selected: ref }, false)} compact={url.selected !== null} />
                {url.selected !== null && <div style={{ display: "grid", gridTemplateRows: "minmax(0, 1fr)", flex: "1 1 0", minHeight: 0 }}>{inspector}</div>}
              </div>
            ) : (
              inspector
            )}
          </RightColumn>
        }
      />
    ),
  });
}

import { useEffect, useMemo, useState } from "react";
import { overlayOn } from "@agentshub/core/atlas/overlays";
import { parseAtlasUrl, type AtlasUrl } from "@agentshub/core/atlas/url";
import { writeAtlasUrl } from "@agentshub/core/atlas/write";
import { parseTasksUrl, tasksUrl } from "@agentshub/core/tasks/filter";
import { location$, navigate } from "../routes";
import { useStore } from "../state";
import { projectList } from "../shell/ProjectSwitcher";
import type { ScreenProps } from "../shell/screen";
import { createPlateMeasurer } from "../ui/diagram/measure";
import type { LiveFeed, TasksPaneProps } from "../tasks/TasksScreen";
import { WaitingIsland } from "../tasks/WaitingIsland";
import { AtlasFrame } from "./AtlasFrame";
import type { AtlasCanvases } from "./types";
import { structureCanvases } from "./views/structureCanvases";
import { DecisionsView } from "./views/DecisionsView";
import { DynamicView } from "./views/DynamicView";
import { MatrixView } from "./views/MatrixView";
import { HooksView } from "./views/HooksView";
import { LandscapeView } from "./views/LandscapeView";
import { frameError, useAtlas } from "./useAtlas";
import { useViewport } from "./useViewport";

/** The Atlas's inbox gets no live task updates. */
const quietFeed: LiveFeed = { on: () => () => undefined, onRefetch: () => () => undefined };

export const canvases: AtlasCanvases = { landscape: LandscapeView, decisions: DecisionsView, hooks: HooksView, ...structureCanvases, matrix: MatrixView, dynamic: DynamicView };

export function AtlasScreen({ children }: ScreenProps) {
  const loc = useStore(location$);
  const [path = "/atlas", search = ""] = loc.split("?");
  const url = useMemo(() => parseAtlasUrl(path, search ? `?${search}` : ""), [path, search]);
  const tasksOf = overlayOn(url) === "tasks" ? (url.path[0] ?? null) : null;
  const reads = useAtlas(url.view, { project: url.project, org: url.org }, url.asOf, url.diff, url.view === null ? url.q : null, url.node, tasksOf);
  const [measure, setMeasure] = useState<((text: string, icon: boolean) => number) | null>(null);
  const [viewport, onViewport] = useViewport();
  const projects = useStore(projectList)?.items ?? null;

  useEffect(() => {
    let live = true;
    createPlateMeasurer().then(
      (m) => live && setMeasure(() => m),
      (e: unknown) => console.error("atlas: label plates cannot be measured; labels stay hidden", e),
    );
    return () => {
      live = false;
    };
  }, []);

  // The one place an Atlas state becomes the address.
  const onUrl = (next: AtlasUrl, push = false) => {
    const w = writeAtlasUrl(url, next);
    if (!w.refused) navigate(w.href, !push);
  };

  const tasks = useMemo(() => parseTasksUrl(search ? `?${search}` : ""), [search]);
  const inboxPane: TasksPaneProps = {
    url: tasks,
    filter: tasks.filter,
    setUrl: (u) => navigate(`/tasks${tasksUrl(u)}`),
    scopeName: url.project ?? "",
    active: false,
    live: quietFeed,
    counts: null,
  };

  const error = frameError(reads);
  return children({
    main: (
      <AtlasFrame
        url={url}
        home={reads.home.data}
        set={reads.set.data}
        then={reads.then.data}
        now={reads.now.data}
        tasks={reads.tasks.data}
        tasksLoading={reads.tasks.loading}
        tasksError={reads.tasks.error}
        loading={url.view === null ? reads.home.loading : reads.set.loading}
        error={error}
        measure={measure}
        viewport={viewport}
        onViewport={onViewport}
        onUrl={onUrl}
        onRefresh={reads.refresh}
        regenerated={reads.regenerated}
        search={reads.search.data}
        searchError={reads.search.error}
        nodeSet={reads.node.data}
        nodeLoading={reads.node.loading}
        generations={reads.generations}
        inbox={<WaitingIsland {...inboxPane} startCollapsed />}
        projects={projects}
        canvases={canvases}
        origin={window.location.origin}
      />
    ),
  });
}

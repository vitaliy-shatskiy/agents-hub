import { useCallback, useEffect, useMemo, useRef, useState, type ComponentType, type ReactNode } from "react";
import { useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { parseTasksUrl, savedViewFilter, tasksUrl, type SavedViewId, type TaskFilter, type TasksUrl } from "@agentshub/core/tasks/filter";
import { location$, navigate } from "../routes";
import { useStore } from "../state";
import { scopeKey } from "../shell/WaitingCounter";
import { loadProjects, projectList } from "../shell/ProjectSwitcher";
import { RightColumn, SheetClose, type RightTool } from "../shell/RightTools";
import type { ScreenProps } from "../shell/screen";
import { SegmentedControl } from "../ui/SegmentedControl";
import { ActivitySplit, TreeOverInbox } from "../ui/SplitPane";
import { SideColumn } from "../ui/SideColumn";

import { TabBar } from "../ui/TabBar";
import { ToolWindow } from "../ui/ToolWindow";
import { Icon } from "../ui/ui";
import { pressedKey } from "../ui/shortcut";
import { useOnSignIn } from "./afterSignIn";
import { DeferDialog } from "./dialogs/DeferDialog";
import { StartBlockedDialog } from "./dialogs/StartBlockedDialog";
import { liveKey, replayOf, useLiveTasks, type LiveBatch, type LiveCounts } from "./live";
import { closeTab, listTab, openTask, showList, tabs } from "./tabs";
import { asOfFromSearch } from "./card/AsOfControl";
import { TaskCardPane } from "./card/TaskCard";
import { TaskInspector, type InspectorSelection } from "./TaskInspector";
import { ActivityFeed } from "./ActivityFeed";
import { TaskBoard } from "./TaskBoard";
import { TaskList } from "./TaskList";
import { allNode, loadTreeCounts, projectNode, TaskTree, viewNode } from "./TaskTree";
import { WaitingDetail, WaitingIsland, waitingSelection } from "./WaitingIsland";

export const leftCollapseBelow = 1600;
export const rightOverlayAtMost = 1280;

export interface TasksPaneProps {
  url: TasksUrl;
  filter: TaskFilter;
  setUrl: (u: TasksUrl, replace?: boolean) => void;
  scopeName: string;
  active: boolean;
  /** A pane listens here and never sends its own live request (D14). Listeners run inside the screen's update, so
   * rows and counts change in one render. */
  live: LiveFeed;
  /** Counts of the latest live answer for the current filter and scope; null until there is one, and a pane then
   * uses its own query's. Never another filter's. */
  counts: LiveCounts | null;
  viewSwitch?: ReactNode;
}

export interface LiveFeed {
  /** A listener that comes after an answer for the current filter and scope gets it at once as a replay. Returns
   * the unsubscribe. */
  on: (fn: (b: LiveBatch) => void) => () => void;
  onRefetch: (fn: () => void) => () => void;
}

/** A saved view's filter applies over the URL's scope (projects, org). */
export function effectiveFilter(url: TasksUrl, now: Date): TaskFilter {
  return url.saved ? savedViewFilter(url.saved, url.filter, now) : url.filter;
}

export const panes: {
  list: ComponentType<TasksPaneProps>;
  board: ComponentType<TasksPaneProps>;
  card: ComponentType<TasksPaneProps & { code: string }>;
  waiting: ComponentType<TasksPaneProps>;
  activity: ComponentType<TasksPaneProps & { onClose?: () => void }>;
} = {
  list: TaskList,
  board: TaskBoard,
  card: TaskCardPane,
  waiting: WaitingIsland,
  activity: ActivityFeed,
};

function useWidth() {
  const [w, setW] = useState(() => window.innerWidth);
  useEffect(() => {
    const on = () => setW(window.innerWidth);
    window.addEventListener("resize", on);
    return () => window.removeEventListener("resize", on);
  }, []);
  return w;
}

const editable = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu']") !== null);

export function TasksScreen({ children }: ScreenProps) {
  const env = useRelayEnvironment();
  const loc = useStore(location$);
  const [path = "/tasks", search = ""] = loc.split("?");
  const url = useMemo(() => parseTasksUrl(search), [search]);
  // Compared by value: a URL change that keeps the scope reads nothing again.
  const scopeId = scopeKey({ projects: url.filter.projects, org: url.filter.org });
  const scope = useMemo(() => ({ projects: url.filter.projects, org: url.filter.org }), [scopeId]);
  // A saved view's clock starts when the view or scope is picked, so a selection or order change keeps the filter and
  // the reads.
  const now = useMemo(() => new Date(), [url.saved, scopeId]);
  const filter = useMemo(() => effectiveFilter(url, now), [url, now]);
  const viewKey = liveKey(filter, scope);
  const card = path.startsWith("/tasks/") ? decodeURIComponent(path.slice("/tasks/".length)) : null;
  const width = useWidth();
  const tabState = useStore(tabs);
  const waiting = useStore(waitingSelection);
  const projects = useStore(projectList);

  // `asof` belongs to the card, not to the list.
  const heldAsOf = card ? asOfFromSearch(search) : null;
  // The tree's pick (`node`) is in the URL, so Back and Forward bring it back.
  const treeSel = new URLSearchParams(search).get("node");
  const go = useCallback(
    (u: TasksUrl, node: string | null, replace = false) => {
      const rest = tasksUrl(u);
      const extra = [node ? `node=${encodeURIComponent(node)}` : "", heldAsOf ? `asof=${encodeURIComponent(heldAsOf)}` : ""].filter(Boolean).join("&");
      navigate(`${path}${rest}${extra ? `${rest ? "&" : "?"}${extra}` : ""}`, replace);
    },
    [path, heldAsOf],
  );
  const setUrl = useCallback((u: TasksUrl, replace = false) => go(u, treeSel, replace), [go, treeSel]);
  const latest = useRef({ url, setUrl });
  latest.current = { url, setUrl };

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (pressedKey(e, ["b"]) === null || e.ctrlKey || e.altKey || e.metaKey || e.defaultPrevented || editable(e.target)) return;
      if (tabs.get().active !== listTab) return;
      const { url: u, setUrl: set } = latest.current;
      e.preventDefault();
      set({ ...u, view: u.view === "board" ? "list" : "board" });
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  useEffect(() => {
    if (card && tabs.get().active !== card) openTask(card, true);
    if (!card && path === "/tasks" && tabs.get().active !== listTab) showList();
  }, [card, path]);
  const shownActive = useRef(tabState.active);
  useEffect(() => {
    if (shownActive.current === tabState.active) return;
    shownActive.current = tabState.active;
    const want = tabState.active === listTab ? "/tasks" : `/tasks/${encodeURIComponent(tabState.active)}`;
    // A card's `asof` stays with the card it was set on.
    const kept = search.replace(/(^|&)asof=[^&]*/g, "").replace(/^&/, "");
    if (want !== path) navigate(`${want}${kept ? `?${kept}` : ""}`);
  }, [tabState.active, path, search]);

  useEffect(() => void loadProjects(env), [env]);

  // Live state is kept with the key it was computed for and shown only under it, so an old key's numbers never show.
  // The tree's counts are read once per scope, then kept by the one live request (D14).
  const [views, setViews] = useState<{ scope: string; views: Record<SavedViewId, number> } | null>(null);
  const readCounts = useCallback(() => {
    let live = true;
    const asked = scopeKey(scope);
    void loadTreeCounts(env, scope).then((c) => live && c && setViews({ scope: asked, views: c }));
    return () => {
      live = false;
    };
  }, [env, scope]);
  useEffect(() => readCounts(), [readCounts]);
  // A refused read is not retried by itself: the sign-in reads the counts again.
  useOnSignIn(() => void readCounts());
  const shownViews = views?.scope === scopeId ? views.views : null;

  const [counts, setCounts] = useState<{ key: string; counts: LiveCounts } | null>(null);
  const shownCounts = counts?.key === viewKey ? counts.counts : null;
  const listeners = useRef({ batch: new Set<(b: LiveBatch) => void>(), refetch: new Set<() => void>() });
  const lastBatch = useRef<{ key: string; batch: LiveBatch } | null>(null);
  const currentKey = useRef(viewKey);
  currentKey.current = viewKey;
  const live = useMemo<LiveFeed>(
    () => ({
      on: (fn) => {
        listeners.current.batch.add(fn);
        const last = lastBatch.current;
        if (last && last.key === currentKey.current) fn(replayOf(last.batch, Date.now()));
        return () => void listeners.current.batch.delete(fn);
      },
      onRefetch: (fn) => {
        listeners.current.refetch.add(fn);
        return () => void listeners.current.refetch.delete(fn);
      },
    }),
    [],
  );
  useLiveTasks({
    filter,
    scope,
    onChanged: (changed, c, pulse) => {
      // One callback, so the tree's counts and every pane render together; the hook hands over only answers of the
      // current key.
      const batch: LiveBatch = { changed, counts: c, pulse, replay: false, at: Date.now() };
      setViews({ scope: scopeId, views: c.views });
      setCounts({ key: viewKey, counts: c });
      lastBatch.current = { key: viewKey, batch };
      for (const fn of listeners.current.batch) fn(batch);
    },
    onRefetch: () => {
      // The counts predate the skipped backlog: the panes use their refetched reads until the next answer.
      setCounts(null);
      lastBatch.current = null;
      readCounts();
      for (const fn of listeners.current.refetch) fn();
    },
  });

  const scopeProject = scope.projects?.length === 1 ? scope.projects[0]! : null;
  const scopeItem = projects?.items.find((p) => p.key === scopeProject);
  const scopeName = scopeProject === null ? t("tasksFrame.allProjects") : (scopeItem?.name ?? scopeProject);

  // The inspector shows the active card, else the selected row, else the picked project. With nothing picked the
  // scope's node shows selected: it is the default list.
  const scopeNode = scopeProject === null ? allNode : projectNode(scopeProject);
  const picked = treeSel !== null && treeSel !== scopeNode ? treeSel : null;
  const treeShown = picked ?? (url.saved ? viewNode(url.saved) : scopeNode);
  const seen = useRef({ selected: url.selected, active: tabState.active });
  useEffect(() => {
    const was = seen.current;
    seen.current = { selected: url.selected, active: tabState.active };
    const pickedRow = url.selected !== null && url.selected !== was.selected;
    const opened = tabState.active !== listTab && tabState.active !== was.active;
    if ((pickedRow || opened) && treeSel?.startsWith("p:")) go(url, null, true);
  }, [url.selected, tabState.active, treeSel]);
  // One history entry per pick.
  const onSelect = (id: string) => {
    // A project pick takes the inspector from a Waiting card, so Confirm project stays reachable.
    if (id.startsWith("p:") || id === allNode) waitingSelection.set(null);
    if (id.startsWith("v:")) {
      if (url.saved !== id.slice(2) || treeSel !== null) go({ ...url, saved: id.slice(2) as SavedViewId }, null);
      return;
    }
    // Picking the scope's node drops the view.
    const saved = id === scopeNode ? null : url.saved;
    const selected = id.startsWith("p:") ? null : url.selected;
    const node = id === allNode && id === scopeNode ? null : id;
    if (saved !== url.saved || selected !== url.selected || node !== treeSel) go({ ...url, saved, selected }, node);
  };
  const onReset = () => {
    if (url.saved || treeSel !== null) go({ ...url, saved: null }, null);
  };
  const onOpen = (id: string) => {
    if (id.startsWith("v:") && url.saved === id.slice(2)) return onReset();
    if (id === allNode || id.startsWith("p:")) waitingSelection.set(null);
    if (id === allNode) go({ ...url, filter: { ...url.filter, projects: null } }, null);
    else if (id.startsWith("p:")) go({ ...url, selected: null, filter: { ...url.filter, projects: [id.slice(2)] } }, projectNode(id.slice(2)));
    else onSelect(id);
  };
  const selection: InspectorSelection =
    tabState.active !== listTab ? { kind: "task", code: tabState.active } : url.selected ? { kind: "task", code: url.selected } : treeSel?.startsWith("p:") ? { kind: "project", key: treeSel.slice(2) } : null;

  const [leftOpen, setLeftOpen] = useState<boolean | null>(null);
  const leftCollapsed = leftOpen === null ? width < leftCollapseBelow : !leftOpen;
  const overlay = width <= rightOverlayAtMost;

  const [inspectorOpen, setInspectorOpen] = useState(true);
  const [activityOpen, setActivityOpen] = useState(true);
  // Over an open card in a narrow window the right windows show only when opened from the stripe.
  const [cardSheet, setCardSheet] = useState(false);

  const isList = tabState.active === listTab;
  const cardOverlay = overlay && !isList;
  const viewSwitch = (
    <SegmentedControl<TasksUrl["view"]>
      label={t("tasksFrame.view.label")}
      items={[
        { id: "list", label: t("tasksFrame.view.list"), icon: "table", kbd: t("tasksFrame.view.key"), title: t("tasksFrame.view.tip", { label: t("tasksFrame.view.list") }) },
        { id: "board", label: t("tasksFrame.view.board"), icon: "pipeline", kbd: t("tasksFrame.view.key"), title: t("tasksFrame.view.tip", { label: t("tasksFrame.view.board") }) },
      ]}
      value={url.view}
      onChange={(view) => setUrl({ ...url, view })}
    />
  );
  const pane: TasksPaneProps = { url, filter, setUrl, scopeName, active: isList, live, counts: shownCounts };
  const listPane: TasksPaneProps = { ...pane, viewSwitch };
  const { list: ListPane, board: BoardPane, card: CardPane, waiting: WaitingPane, activity: ActivityPane } = panes;
  const nav = (
    <ToolWindow title={t("tasksFrame.navTitle")} label={t("tasksFrame.nav")} collapsible collapsed={leftCollapsed} onCollapse={(c) => setLeftOpen(!c)}>
      <TaskTree projects={projects?.items ?? []} scope={scopeProject} counts={shownViews} selectedId={treeShown} onSelect={onSelect} onOpen={onOpen} onReset={onReset} />
    </ToolWindow>
  );
  const left = (
    // Never `collapsed`: Waiting stays in the column when the tree folds, so the column keeps its width and drag
    // handle.
    <SideColumn screen="tasks" side="left">
      {leftCollapsed ? (
        <>
          {nav}
          <WaitingPane {...pane} />
        </>
      ) : (
        <TreeOverInbox screen="tasks" tree={nav} inbox={<WaitingPane {...pane} />} />
      )}
    </SideColumn>
  );

  const main = (
    <section className="ah-island min-w-0 flex-1" aria-label={t("nav.tasks")}>
      <div className="ah-island__header ah-island__header--ruled">
        <div className="ah-island__tabs">
          <div className="ah-tabstrip">
            <TabBar
              label={t("tasksFrame.tabs")}
              tabs={[{ id: listTab, label: t("tasksFrame.tab.list"), icon: "task" }, ...tabState.open.map((x) => ({ id: x.id, label: x.id, preview: x.preview, closable: true }))]}
              active={tabState.active}
              onSelect={(id) => (id === listTab ? showList() : openTask(id))}
              onClose={closeTab}
            />
          </div>
        </div>
      </div>
      {/* Tabs stay mounted: an editor keeps its draft, the list its selection and scroll. A closed card tab
          unmounts. */}
      <div className={isList ? "contents" : "hidden"} aria-hidden={isList ? undefined : true}>
        {/* A flex column, so the grid's wrap scrolls the rows and its footer stays pinned at the bottom. */}
        <div className={url.view === "board" ? "ah-island__body" : "ah-island__body ah-island__body--stack"}>{url.view === "board" ? <BoardPane {...listPane} /> : <ListPane {...listPane} />}</div>
      </div>
      {tabState.open.map(({ id }) => {
        const on = id === tabState.active;
        return (
          <div key={id} className={on ? "ah-island__body" : "hidden"} aria-hidden={on ? undefined : true}>
            <CardPane {...pane} active={on} code={id} />
          </div>
        );
      })}
      <StartBlockedDialog />
      <DeferDialog />
    </section>
  );

  const showWaiting = waiting !== null && tabState.active === listTab && url.selected === null;
  const tools: RightTool[] = [
    { id: "inspector", icon: "info", label: t("tasksFrame.inspector"), open: cardOverlay ? cardSheet : inspectorOpen, onOpen: cardOverlay ? setCardSheet : setInspectorOpen },
    { id: "activity", icon: "activity", label: t("tasksFrame.activity"), open: cardOverlay ? cardSheet : activityOpen, onOpen: cardOverlay ? setCardSheet : setActivityOpen },
  ];
  // Over the list or the board the sheet shows what is picked: closing it drops the pick.
  const dropPick = () => {
    waitingSelection.set(null);
    const node = treeSel?.startsWith("p:") ? null : treeSel;
    if (url.selected !== null || node !== treeSel) go({ ...url, selected: null }, node, true);
  };
  const closeSheet = isList ? dropPick : () => setCardSheet(false);
  const openable = isList && selection?.kind === "task" ? selection.code : null;
  const inspectorWindow = (overlay || inspectorOpen) && (
    <ToolWindow
      title={t("tasksFrame.inspector")}
      collapsible={!overlay}
      collapsed={false}
      onCollapse={(c) => setInspectorOpen(!c)}
      actions={
        openable !== null || overlay ? (
          <>
            {openable !== null && (
              <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon" aria-label={t("tasksFrame.inspector.openTab")} title={t("tasksFrame.inspector.openTab")} onClick={() => openTask(openable)}>
                <Icon name="new-window" />
              </button>
            )}
            {overlay && <SheetClose label={t("tasksFrame.sheet.close")} onClose={closeSheet} />}
          </>
        ) : undefined
      }
    >
      {showWaiting ? <WaitingDetail /> : <TaskInspector selection={selection} asOf={tabState.active === listTab ? null : asOfFromSearch(search)} />}
    </ToolWindow>
  );
  const activityWindow = (overlay || activityOpen) && <ActivityPane {...pane} onClose={overlay ? undefined : () => setActivityOpen(false)} />;
  // Closed, the sheet takes no click from the card.
  const right =
    overlay && selection === null && !showWaiting ? undefined : (
      <RightColumn tools={overlay && isList ? [] : tools} overlay={overlay} screen="tasks" onClose={closeSheet}>
        {inspectorWindow && activityWindow ? <ActivitySplit screen="tasks" first={inspectorWindow} second={activityWindow} /> : inspectorWindow || activityWindow}
      </RightColumn>
    );

  return children({ left, main, right });
}

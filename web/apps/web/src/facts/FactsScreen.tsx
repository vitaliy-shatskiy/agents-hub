import { useCallback, useEffect, useMemo, useRef, useState, type ComponentType } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { defaultFactsFilter, factsUrl, parseFactsUrl, type FactsFilter, type FactsUrl } from "@agentshub/core/facts/filter";
import type { ChangedFact } from "@agentshub/core/facts/live";
import { t } from "@agentshub/core/i18n/t";
import { location$, navigate } from "../routes";
import { session, useStore } from "../state";
import { registerPaletteGroup } from "../shell/palette";
import { scopeOf } from "../shell/Toolbar";
import { loadProjects, projectList } from "../shell/ProjectSwitcher";
import type { ScreenProps } from "../shell/screen";
import { parseTasksUrl, tasksUrl } from "@agentshub/core/tasks/filter";
import { leftCollapseBelow, rightOverlayAtMost, type LiveFeed, type TasksPaneProps } from "../tasks/TasksScreen";
import { WaitingIsland } from "../tasks/WaitingIsland";
import { Button } from "../ui/Button";
import { EmptyState } from "../ui/EmptyState";
import { Skeleton } from "../ui/Skeleton";
import { TabBar } from "../ui/TabBar";
import { CodeBlock } from "../ui/CodeBlock";
import { Inspector } from "../ui/Inspector";
import { ToolWindow } from "../ui/ToolWindow";
import { RightColumn, SheetClose, type RightTool } from "../shell/RightTools";
import { SideColumn } from "../ui/SideColumn";
import { TreeOverInbox } from "../ui/SplitPane";
import { FactCardPane } from "./card/FactCard";
import { DirectorySwitch } from "./DirectorySwitch";
import { FactInspector } from "./FactInspector";
import { FactList } from "./FactList";
import { FactTree, nodeOf, type TreeSel } from "./FactTree";
import { ImportReview } from "./ImportReview";
import { useLiveFacts } from "./live";
import { MemoryCardTab } from "./memcard/MemoryCardTab";
import { factsPaletteJump, inWorkMode } from "./paletteFacts";
import { cardLabels, cardOf, cardViews, closeFactTab, directoriesTab, factTabs, importTab, listTab, openCard, openFact, openPlace, pathTab, showFactList, tabPath } from "./tabs";
import type { FactsScreenQuery } from "./__generated__/FactsScreenQuery.graphql";
import "./facts.css";

const enabledQuery = graphql`
  query FactsScreenQuery {
    memoryEnabled
  }
`;

registerPaletteGroup(factsPaletteJump);

export interface FactsLiveFeed {
  on: (fn: (changed: ChangedFact[]) => void) => () => void;
  onRefetch: (fn: () => void) => () => void;
}

export interface FactsPaneProps {
  url: FactsUrl;
  /** The URL's filter with personal facts left out while Org is Work. Every reader of counts uses this one; writes
   * go through `url.filter`. */
  filter: FactsFilter;
  workMode?: boolean;
  setUrl: (u: FactsUrl, replace?: boolean) => void;
  scopeName: string;
  active: boolean;
  live: FactsLiveFeed;
  inCard?: boolean;
}

/** The inbox reads its own list; no live answer of the Tasks screen feeds it. */
const quietFeed: LiveFeed = { on: () => () => undefined, onRefetch: () => () => undefined };

export const factPanes: {
  waiting: ComponentType<TasksPaneProps & { startCollapsed?: boolean }>;
  list: ComponentType<FactsPaneProps>;
  fact: ComponentType<FactsPaneProps & { displayId: string }>;
  card: ComponentType<FactsPaneProps & { cardId: string; view: "facts" | "file" | null }>;
  importReview: ComponentType<FactsPaneProps>;
  directories: ComponentType<FactsPaneProps>;
} = {
  waiting: WaitingIsland,
  list: FactList,

  fact: FactCardPane,

  card: MemoryCardTab,

  importReview: ImportReview,

  directories: DirectorySwitch,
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

function useMemoryEnabled(): [boolean | undefined | "failed", () => void] {
  const env = useRelayEnvironment();
  const [enabled, setEnabled] = useState<boolean | undefined | "failed">(undefined);
  const [again, setAgain] = useState(0);
  useEffect(() => {
    let live = true;
    fetchQuery<FactsScreenQuery>(env, enabledQuery, {}, { fetchPolicy: again > 0 ? "network-only" : "store-or-network" })
      .toPromise()
      .then(
        (d) => live && setEnabled(d ? d.memoryEnabled : "failed"),
        () => live && setEnabled("failed"),
      );
    return () => {
      live = false;
    };
  }, [env, again]);
  // A read refused behind the expired banner is repeated after the sign-in.
  useEffect(() => {
    if (enabled !== "failed") return;
    let was = session.get();
    return session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && was !== "signedIn") setAgain((n) => n + 1);
      was = now;
    });
  }, [enabled]);
  return [enabled, () => setAgain((n) => n + 1)];
}

/** With no project and no organisation the scope is the personal memory (D144). A hub with Memory off shows one
 * empty state naming `Memory:Enabled` (D148, D186). */
export function FactsScreen({ place, children }: ScreenProps) {
  const [enabled, retry] = useMemoryEnabled();
  const [offInspector, setOffInspector] = useState(true);
  const nav = t("facts.frame.nav");
  if (enabled === true) return <FactsFrame place={place}>{children}</FactsFrame>;
  if (enabled === false)
    return children({
      left: (
        <div className="flex flex-none flex-col gap-island" style={{ width: 300 }}>
          <ToolWindow title={t("facts.frame.navTitle")} label={nav}>
            <p className="ah-inspector__section ah-secondary" style={{ padding: "var(--space-4) var(--space-12)" }}>
              {t("facts.frame.off")}
            </p>
          </ToolWindow>
        </div>
      ),
      main: (
        <section className="ah-island min-w-0 flex-1" aria-label={t("nav.facts")}>
          <div className="ah-island__header ah-island__header--ruled">
            <div className="ah-island__tabs">
              <div className="ah-tabstrip">
                <TabBar label={t("facts.frame.tabs")} tabs={[{ id: listTab, label: t("facts.frame.tab.list"), icon: "bookmark" }]} active={listTab} onSelect={() => undefined} />
              </div>
            </div>
          </div>
          <div className="ah-island__body">
            <EmptyState icon="bookmark" title={t("facts.frame.off")}>
              <p>{t("facts.frame.offText")}</p>
              <CodeBlock code={t("facts.frame.offCommand")} lang="text" lineNumbers={false} wrap />
              <p>{t("facts.frame.offHow")}</p>
            </EmptyState>
          </div>
          <footer className="ah-island__footer">
            <span className="ah-secondary">{t("facts.frame.off")}</span>
          </footer>
        </section>
      ),
      right: (
        <RightColumn tools={[{ id: "inspector", icon: "info", label: t("facts.frame.inspector"), open: offInspector, onOpen: setOffInspector }]} screen="facts">
          <ToolWindow title={t("facts.frame.inspector")} collapsible collapsed={false} onCollapse={(c) => setOffInspector(!c)}>
            <Inspector title={t("facts.frame.offInspector")}>
              <div className="ah-inspector__section">
                <h4 className="ah-rule-title">{t("facts.frame.offSection")}</h4>
                <span className="ah-secondary">{t("facts.frame.offNothing")}</span>
              </div>
            </Inspector>
          </ToolWindow>
        </RightColumn>
      ),
    });
  return children({
    main: (
      <section className="ah-island min-w-0 flex-1" aria-label={t("nav.facts")}>
        <div className="ah-island__body">
          {enabled === "failed" ? <EmptyState icon="exception" title={t("facts.frame.failed")} actions={<Button onClick={retry}>{t("common.retry")}</Button>} /> : <Skeleton variant="text" label={t("facts.frame.loading")} delay={300} />}
        </div>
      </section>
    ),
  });
}

function FactsFrame({ children }: ScreenProps) {
  const env = useRelayEnvironment();
  const loc = useStore(location$);
  const [path = "/facts", search = ""] = loc.split("?");
  const url = useMemo(() => parseFactsUrl(search), [search]);
  const workMode = scopeOf(loc).org === "work";
  const filter = useMemo(() => inWorkMode(url.filter, workMode), [url.filter, workMode]);
  const width = useWidth();
  const tabState = useStore(factTabs);
  const labels = useStore(cardLabels);
  const views = useStore(cardViews);
  const projects = useStore(projectList);

  // `org` is the toolbar's: a Facts address change keeps it, never reads it.
  const mode = new URLSearchParams(search).get("org");
  const withMode = useCallback((q: string) => (mode ? `${q}${q ? "&" : "?"}org=${encodeURIComponent(mode)}` : q), [mode]);
  const setUrl = useCallback((u: FactsUrl, replace = false) => navigate(`${path}${withMode(factsUrl(u))}`, replace), [path, withMode]);

  // A toolbar pick wins over an organisation scope opened from the tree: `memory` goes. The tree's own open brings
  // `memory` in with the change.
  const seenScope = useRef<{ project: string | null; mode: string | null; memory: string | null } | null>(null);
  useEffect(() => {
    const q = new URLSearchParams(search);
    const now = { project: q.get("project"), mode: q.get("org"), memory: q.get("memory") };
    const was = seenScope.current;
    seenScope.current = now;
    if (!was || now.memory === null || now.memory !== was.memory) return;
    if (now.project === was.project && now.mode === was.mode) return;
    q.delete("memory");
    const rest = q.toString();
    navigate(`${path}${rest ? `?${rest}` : ""}`, true);
  }, [search, path]);

  const pathTabId = pathTab(path);
  useEffect(() => {
    if (pathTabId === null || factTabs.get().active === pathTabId) return;
    if (pathTabId === listTab) showFactList();
    else if (pathTabId === importTab || pathTabId === directoriesTab) openPlace(pathTabId);
    else {
      const card = cardOf(pathTabId);
      if (card !== null) openCard(card, url.view ?? undefined, true);
      else openFact(pathTabId, true);
    }
  }, [pathTabId, url.view]);
  const shownActive = useRef(tabState.active);
  useEffect(() => {
    if (shownActive.current === tabState.active) return;
    shownActive.current = tabState.active;
    const want = tabPath(tabState.active);
    // A card's `asof` stays with the card it was set on.
    const kept = search.replace(/(^|&)asof=[^&]*/g, "").replace(/^&/, "");
    if (want !== path) navigate(`${want}${kept ? `?${kept}` : ""}`);
  }, [tabState.active, path, search]);

  useEffect(() => void loadProjects(env), [env]);

  // The screen's live request: facts go to the panes, counts into the store. A shown card's Facts view sends its own
  // beside it.
  const listeners = useRef({ changed: new Set<(c: ChangedFact[]) => void>(), refetch: new Set<() => void>() });
  const live = useMemo<FactsLiveFeed>(
    () => ({
      on: (fn) => {
        listeners.current.changed.add(fn);
        return () => void listeners.current.changed.delete(fn);
      },
      onRefetch: (fn) => {
        listeners.current.refetch.add(fn);
        return () => void listeners.current.refetch.delete(fn);
      },
    }),
    [],
  );
  const [treeRefetch, setTreeRefetch] = useState(0);
  useLiveFacts({
    filter,
    onChanged: (changed) => {
      for (const fn of listeners.current.changed) fn(changed);
    },
    onRefetch: () => {
      setTreeRefetch((n) => n + 1);
      for (const fn of listeners.current.refetch) fn();
    },
  });

  const scopeProject = filter.scope.project ? projects?.items.find((p) => p.key === filter.scope.project) : undefined;
  const scopeName = filter.scope.project ? (scopeProject?.name ?? filter.scope.project) : (filter.scope.org ?? t("facts.frame.personal"));

  const [treeSel, setTreeSel] = useState<string | null>(null);
  const treeShown = filter.card ? nodeOf({ kind: "card", id: filter.card }) : treeSel?.startsWith("c:") ? null : treeSel;
  const root = filter.scope.project ? nodeOf({ kind: "project", key: filter.scope.project }) : filter.scope.org ? nodeOf({ kind: "org", name: filter.scope.org }) : nodeOf({ kind: "personal" });
  const onSelect = (sel: TreeSel) => {
    const id = nodeOf(sel);
    setTreeSel(id);
    if (sel.kind === "card") setUrl({ ...url, selected: null, filter: { ...url.filter, card: sel.id } });
    else if (id === root && filter.card) setUrl({ ...url, filter: { ...url.filter, card: null } });
    else if (sel.kind === "import") openPlace(importTab);
    else if (sel.kind === "directories") openPlace(directoriesTab);
  };
  const onOpen = (sel: TreeSel) => {
    if (sel.kind === "card") openCard(sel.id);
    else if (sel.kind === "org" && nodeOf(sel) !== root) {
      const next = defaultFactsFilter(null);
      navigate(`/facts${withMode(factsUrl({ filter: { ...next, scope: { project: null, org: sel.name } }, selected: null, tab: null, view: null, asof: null }))}`);
    } else onSelect(sel);
  };

  const active = tabState.active;
  const isList = active === listTab;
  const factTab = (id: string) => id !== listTab && id !== importTab && id !== directoriesTab && cardOf(id) === null;
  const inspected = factTab(active) ? active : url.selected;

  const [leftOpen, setLeftOpen] = useState<boolean | null>(null);
  const [inspectorOpen, setInspectorOpen] = useState(true);
  const leftCollapsed = leftOpen === null ? width < leftCollapseBelow : !leftOpen;
  const overlay = width <= rightOverlayAtMost;
  // An open fact fills the main part: at narrow widths its Inspector is a sheet the stripe opens, closed at first.
  const [factSheet, setFactSheet] = useState(false);
  const factOverlay = overlay && factTab(active);
  // Over a list the sheet shows the picked fact: closing it drops the pick.
  const closeSheet = factOverlay ? () => setFactSheet(false) : () => setUrl({ ...url, selected: null }, true);
  const inspectorTool: RightTool = { id: "inspector", icon: "info", label: t("facts.frame.inspector"), open: factOverlay ? factSheet : inspectorOpen, onOpen: factOverlay ? setFactSheet : setInspectorOpen };

  const pane: FactsPaneProps = { url, filter, workMode, setUrl, scopeName, active: isList, live };
  const { list: ListPane, fact: FactPane, card: CardPane, importReview: ImportPane, directories: DirectoriesPane } = factPanes;
  const labelOf = (id: string) => {
    if (id === importTab) return t("facts.frame.import");
    if (id === directoriesTab) return t("facts.frame.directories");
    const card = cardOf(id);
    return card !== null ? (labels[card] ?? card) : id;
  };
  const activate = (id: string) => {
    if (id === listTab) showFactList();
    else if (id === importTab || id === directoriesTab) openPlace(id);
    else if (cardOf(id) !== null) openCard(cardOf(id)!);
    else openFact(id);
  };
  const paneOf = (id: string, on: boolean) => {
    const p = { ...pane, active: on };
    if (id === importTab) return <ImportPane {...p} />;
    if (id === directoriesTab) return <DirectoriesPane {...p} />;
    const card = cardOf(id);
    if (card !== null) return <CardPane {...p} cardId={card} view={views[card] ?? null} />;
    return <FactPane {...p} displayId={id} />;
  };

  const tasks = parseTasksUrl(window.location.search);
  const inboxPane: TasksPaneProps = { url: tasks, filter: tasks.filter, setUrl: (u) => navigate(`/tasks${tasksUrl(u)}`), scopeName, active: false, live: quietFeed, counts: null };
  const { waiting: WaitingPane } = factPanes;
  const nav = (
    <ToolWindow title={t("facts.frame.navTitle")} label={t("facts.frame.nav")} collapsible collapsed={leftCollapsed} onCollapse={(c) => setLeftOpen(!c)}>
      <FactTree scope={filter.scope} filter={filter} selected={treeShown} onSelect={onSelect} onOpen={onOpen} refetchKey={treeRefetch} />
    </ToolWindow>
  );
  const left = (
    <SideColumn screen="facts" side="left" collapsed={leftCollapsed}>
      {leftCollapsed ? nav : <TreeOverInbox screen="facts" tree={nav} inbox={<WaitingPane {...inboxPane} startCollapsed />} />}
    </SideColumn>
  );

  const main = (
    <section className="ah-island min-w-0 flex-1" aria-label={t("nav.facts")}>
      <div className="ah-island__header ah-island__header--ruled">
        <div className="ah-island__tabs">
          <div className="ah-tabstrip">
            <TabBar
              label={t("facts.frame.tabs")}
              tabs={[{ id: listTab, label: t("facts.frame.tab.list"), icon: "bookmark" }, ...tabState.open.map((x) => ({ id: x.id, label: labelOf(x.id), preview: x.preview, closable: true }))]}
              active={active}
              onSelect={activate}
              onClose={closeFactTab}
            />
          </div>
        </div>
      </div>
      {/* Every tab stays mounted: an open editor keeps its draft, the list its scroll. */}
      <div className={isList ? "ah-island__body ah-island__body--stack" : "hidden"} aria-hidden={isList ? undefined : true}>
        <ListPane {...pane} />
      </div>
      {tabState.open.map(({ id }) => {
        const on = id === active;
        return (
          <div key={id} className={on ? "ah-island__body" : "hidden"} aria-hidden={on ? undefined : true}>
            {paneOf(id, on)}
          </div>
        );
      })}
    </section>
  );

  const right =
    overlay && inspected === null ? undefined : (
      <RightColumn tools={overlay && !factOverlay ? [] : [inspectorTool]} overlay={overlay} screen="facts" onClose={closeSheet}>
        <ToolWindow
          title={t("facts.frame.inspector")}
          collapsible={!overlay}
          collapsed={false}
          onCollapse={(c) => setInspectorOpen(!c)}
          actions={overlay ? <SheetClose label={t("facts.frame.closeInspector")} onClose={closeSheet} /> : undefined}
        >
          <FactInspector factId={inspected} refetchKey={treeRefetch} />
        </ToolWindow>
      </RightColumn>
    );

  return children({ left, main, right });
}

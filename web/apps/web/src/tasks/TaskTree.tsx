import { useState, type KeyboardEvent, type MouseEvent } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import type { IEnvironment } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import type { OrgScope, SavedViewId } from "@agentshub/core/tasks/filter";
import { useStore } from "../state";
import type { ProjectItem } from "../shell/ProjectSwitcher";
import { scopeKey, waitingNow } from "../shell/WaitingCounter";
import type { TaskTreeCountsQuery } from "./__generated__/TaskTreeCountsQuery.graphql";
import { viewRecord } from "./live";
import { ContextMenu, type MenuEntry, type MenuSpec } from "../ui/ContextMenu";
import { useWriteLock } from "../shell/readOnly";
import { Badge } from "../ui/Chip";
import { Tree, type TreeNode } from "../ui/Tree";
import { confirmProject, confirming } from "./TaskInspector";
import type { IconName } from "@agentshub/core/icons";

export const savedViewIds: readonly SavedViewId[] = ["waiting", "ready", "in-progress", "blocked", "by-agent", "recent"];

const countsQuery = graphql`
  query TaskTreeCountsQuery($projects: [String!], $org: OrgScope!) {
    viewCounts(projects: $projects, org: $org) {
      view
      count
    }
    waitingForMe(projects: $projects, org: $org, first: 1) {
      totalCount
    }
  }
`;

/** An answer for a scope other than the latest asked is one the page has left. */
let askedScope: string | null = null;

/** null when the hub did not answer or a later scope was asked: nothing is written then. */
export async function loadTreeCounts(env: IEnvironment, scope: { projects: string[] | null; org: OrgScope }): Promise<Record<SavedViewId, number> | null> {
  const projects = scope.projects && scope.projects.length > 0 ? scope.projects : null;
  const asked = (askedScope = scopeKey(scope));
  const d = await fetchQuery<TaskTreeCountsQuery>(env, countsQuery, { projects, org: scope.org.toUpperCase() as "ALL" }, { fetchPolicy: "network-only" })
    .toPromise()
    .catch(() => undefined);
  if (!d || askedScope !== asked) return null;
  waitingNow.set({ scope: scopeKey(scope), count: d.waitingForMe.totalCount });
  return viewRecord(d.viewCounts);
}

export const allNode = "all";
export const projectNode = (key: string) => `p:${key}`;
export const viewNode = (id: SavedViewId) => `v:${id}`;

const viewLabel = {
  waiting: "tasksFrame.saved.waiting",
  ready: "tasksFrame.saved.ready",
  "in-progress": "tasksFrame.saved.in-progress",
  blocked: "tasksFrame.saved.blocked",
  "by-agent": "tasksFrame.saved.by-agent",
  recent: "tasksFrame.saved.recent",
} as const satisfies Record<SavedViewId, string>;

const viewIcon: Record<SavedViewId, IconName> = {
  waiting: "user-hourglass",
  ready: "checkmark",
  "in-progress": "spinner-static",
  blocked: "lock",
  "by-agent": "terminal",
  recent: "history",
};

export interface TaskTreeProps {
  projects: ProjectItem[];
  scope: string | null;
  counts: Record<SavedViewId, number> | null;
  selectedId: string | null;
  onSelect: (id: string) => void;
  onOpen: (id: string) => void;
  onReset?: () => void;
}

export function TaskTree(p: TaskTreeProps) {
  const env = useRelayEnvironment();
  const busy = useStore(confirming);
  const scopeNode = p.scope === null ? allNode : projectNode(p.scope);
  const [closed, setClosed] = useState<Set<string>>(new Set());
  const [menu, setMenu] = useState<{ x: number; y: number; key: string } | null>(null);

  const views: TreeNode[] = savedViewIds.map((id) => {
    const n = p.counts?.[id];
    const node = { id: viewNode(id), label: t(viewLabel[id]), icon: viewIcon[id] };
    if (n === undefined) return node;
    if (id === "waiting") return { ...node, end: <Badge tone={n > 0 ? "warning" : undefined}>{n}</Badge> };
    return { ...node, meta: String(n) };
  });
  const withViews = (id: string) => (id === scopeNode ? views : undefined);
  const nodes: TreeNode[] = [
    { id: allNode, label: t("tasksFrame.allProjects"), icon: "project", children: withViews(allNode) },
    ...p.projects.map((x) => ({
      id: projectNode(x.key),
      // The kit's badge has no hollow square yet, so an unconfirmed project says so in words.
      label: x.confirmed ? x.name : t("shell.scope.unconfirmedName", { name: x.name }),
      color: x.confirmed ? x.colourSlot : undefined,
      icon: x.confirmed ? undefined : ("project" as const),
      work: x.work,
      children: withViews(projectNode(x.key)),
    })),
  ];
  const expanded = new Set([scopeNode].filter((id) => !closed.has(id)));

  const projectOf = (id: string | null) => (id?.startsWith("p:") ? p.projects.find((x) => projectNode(x.key) === id) : undefined);

  const openMenu = (id: string, x: number, y: number) => {
    const project = projectOf(id);
    if (!project) return;
    if (id !== p.selectedId) p.onSelect(id);
    setMenu({ x, y, key: project.key });
  };

  const lock = useWriteLock();
  const onContextMenu = (e: MouseEvent<HTMLDivElement>) => {
    const id = (e.target as Element).closest?.("[data-node]")?.getAttribute("data-node");
    if (!id || !projectOf(id)) return;
    e.preventDefault();
    openMenu(id, e.clientX, e.clientY);
  };

  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key === "Escape" && !menu && !e.defaultPrevented && p.onReset && p.selectedId !== scopeNode) {
      e.preventDefault();
      p.onReset();
      (e.currentTarget as HTMLElement).querySelector<HTMLElement>(`[data-node="${CSS.escape(scopeNode)}"]`)?.focus();
      return;
    }
    if (!((e.key === "F10" && e.shiftKey) || e.key === "ContextMenu") || !p.selectedId) return;
    const row = (e.currentTarget as HTMLElement).querySelector(`[data-node="${CSS.escape(p.selectedId)}"]`)?.getBoundingClientRect();
    if (!projectOf(p.selectedId)) return;
    e.preventDefault();
    openMenu(p.selectedId, row ? row.left + 16 : 0, row ? row.bottom : 0);
  };

  const menuProject = menu ? p.projects.find((x) => x.key === menu.key) : undefined;
  const items: MenuSpec[] = menuProject
    ? [
        { id: "show", label: t("tasksFrame.project.showTasks"), icon: "task" },
        ...(menuProject.confirmed ? [] : [{ id: "confirm", label: t("tasksFrame.project.confirm"), icon: "checkmark" as const, disabled: busy !== null || lock.locked !== null }]),
      ]
    : [];
  const onPick = (entry: MenuEntry) => {
    if (!menuProject) return;
    if (entry.id === "show") p.onOpen(projectNode(menuProject.key));
    if (entry.id === "confirm") void confirmProject(env, menuProject);
  };

  return (
    <div className="contents" onContextMenu={onContextMenu} onKeyDown={onKeyDown}>
      <Tree
        label={t("tasksFrame.tree")}
        nodes={nodes}
        selectedId={p.selectedId}
        onSelect={p.onSelect}
        expanded={expanded}
        onExpand={(id, open) => {
          const next = new Set(closed);
          if (open) next.delete(id);
          else next.add(id);
          setClosed(next);
        }}
        onOpen={(n) => p.onOpen(n.id)}
      />
      {menu && <ContextMenu x={menu.x} y={menu.y} items={items} label={t("tasksFrame.project.menu")} onSelect={onPick} onClose={() => setMenu(null)} />}
    </div>
  );
}

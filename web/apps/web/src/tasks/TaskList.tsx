import { WriteButton, WritePriority, WriteStatus } from "../shell/WriteButton";
import { Suspense, startTransition, useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { commitLocalUpdate, fetchQuery, graphql, readInlineData, useLazyLoadQuery, usePaginationFragment, useRelayEnvironment } from "react-relay";
import { ConnectionHandler, type IEnvironment } from "relay-runtime";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { activeFields, toFilterInput, type Grouping, type TaskOrder } from "@agentshub/core/tasks/filter";
import { fieldConflict } from "@agentshub/core/tasks/conflict";
import { footerText } from "@agentshub/core/tasks/footer";
import { appendPage, mergeChanged, newCount, shownCount, type LiveRow, type LiveState } from "@agentshub/core/tasks/live";
import { canMove, moveMessage } from "@agentshub/core/tasks/moves";
import type { Sortable } from "@agentshub/core/tasks/order";
import { fromGql, statusOrder, type DisplayStatus, type Priority as PriorityValue, type Size, type StoredStatus } from "@agentshub/core/tasks/vocab";
import { toast } from "../shell/toasts";
import { Badge } from "../ui/Chip";
import { ContextMenu, type MenuEntry, type MenuSpec } from "../ui/ContextMenu";
import { DataTable, type Column, type SortState } from "../ui/DataTable";
import { ProjectBadge } from "../ui/ProjectBadge";
import { Skeleton } from "../ui/Skeleton";
import { refuseWriteKey, useWriteLock } from "../shell/readOnly";
import { Icon, InlineStatus } from "../ui/ui";
import { pressedKey } from "../ui/shortcut";
import type { TaskList_row$key } from "./__generated__/TaskList_row.graphql";
import type { TaskList_tasks$key } from "./__generated__/TaskList_tasks.graphql";
import type { TaskListFreshQuery } from "./__generated__/TaskListFreshQuery.graphql";
import type { TaskListPaginationQuery } from "./__generated__/TaskListPaginationQuery.graphql";
import type { TaskListPriorityMutation } from "./__generated__/TaskListPriorityMutation.graphql";
import type { TaskListQuery } from "./__generated__/TaskListQuery.graphql";
import { BulkBar, codeIs, commit, reasonOf, toStatusTask } from "./BulkBar";
import { CloseDuplicateDialog } from "./dialogs/CloseDuplicateDialog";
import { NewTaskDialog } from "./dialogs/NewTaskDialog";
import { FilterBar, type FilterOptions } from "./FilterBar";
import { ListBoundary } from "./ListBoundary";
import { Attempt } from "./card/attempt";
import type { LiveBatch } from "./live";
import { openTask } from "./tabs";
import type { TasksPaneProps } from "./TasksScreen";
import { useStatusChange, type StatusConflict } from "./useStatusChange";
import { shortAgent, TaskLabels, TypeMark } from "./taskVisuals";
import { FooterLine } from "../ui/ShortcutHints";

export interface TaskRow {
  id: string;
  rowId: number;
  code: string;
  type: string;
  title: string;
  status: DisplayStatus;
  stored: StoredStatus;
  isBlocked: boolean;
  blockedReason: string[];
  priority: PriorityValue;
  size: Size | null;
  hours: number | null;
  labels: string[];
  deferUntil: string | null;
  dueAt: string | null;
  revision: number;
  work: boolean;
  createdAt: string;
  updatedAt: string;
  project: { key: string; name: string; colourSlot: number | null; work: boolean; confirmed: boolean };
  by: { agent: string | null; session: string | null; at: string };
}

const rowFragment = graphql`
  fragment TaskList_row on Task @inline {
    id
    rowId
    displayId
    type
    title
    status
    storedStatus
    isBlocked
    blockedReason
    priority
    size
    hours
    labels
    deferUntil
    dueAt
    revision
    work
    createdAt
    updatedAt
    project {
      id
      key
      name
      colourSlot
      work
      confirmed
    }
    stats {
      lastChange {
        at
        agent
        session
      }
    }
  }
`;

const listQuery = graphql`
  query TaskListQuery($filter: TaskFilterInput!, $orderBy: TaskOrder!) {
    ...TaskList_tasks @arguments(filter: $filter, orderBy: $orderBy)
    taskLimits {
      bulk
    }
  }
`;

const tasksFragment = graphql`
  fragment TaskList_tasks on Query
  @refetchable(queryName: "TaskListPaginationQuery")
  @argumentDefinitions(filter: { type: "TaskFilterInput!" }, orderBy: { type: "TaskOrder!" }, first: { type: "Int", defaultValue: 100 }, after: { type: "String" }) {
    taskCounts(filter: $filter) {
      total
    }
    tasks(filter: $filter, orderBy: $orderBy, first: $first, after: $after) @connection(key: "TaskList_tasks", filters: ["filter", "orderBy"]) {
      edges {
        node {
          id
          ...TaskList_row
        }
      }
    }
  }
`;

const freshQuery = graphql`
  query TaskListFreshQuery($ids: [ID!]!) {
    nodes(ids: $ids) {
      ... on Task {
        id
        ...TaskList_row @alias(as: "row")
      }
    }
  }
`;

const priorityMutation = graphql`
  mutation TaskListPriorityMutation($id: ID!, $revision: Long!, $priority: Priority!) {
    updateTask(id: $id, revision: $revision, patch: { priority: $priority }) {
      id
      priority
      revision
      updatedAt
    }
  }
`;

export function readRow(ref: TaskList_row$key): TaskRow {
  const d = readInlineData(rowFragment, ref);
  const last = d.stats.lastChange;
  return {
    id: d.id,
    rowId: d.rowId,
    code: d.displayId,
    type: d.type,
    title: d.title,
    status: fromGql(d.status),
    stored: fromGql(d.storedStatus) as StoredStatus,
    isBlocked: d.isBlocked,
    blockedReason: [...d.blockedReason],
    priority: d.priority as PriorityValue,
    size: (d.size as Size | null) ?? null,
    hours: d.hours ?? null,
    labels: [...d.labels],
    deferUntil: d.deferUntil ?? null,
    dueAt: d.dueAt ?? null,
    revision: d.revision,
    work: d.work,
    createdAt: d.createdAt,
    updatedAt: d.updatedAt,
    project: { key: d.project.key, name: d.project.name, colourSlot: d.project.colourSlot ?? null, work: d.project.work, confirmed: d.project.confirmed },
    by: { agent: last.agent ?? null, session: last.session ?? null, at: last.at },
  };
}

export async function refreshTasks(env: IEnvironment, ids: string[]): Promise<TaskRow[]> {
  if (ids.length === 0) return [];
  const d = await fetchQuery<TaskListFreshQuery>(env, freshQuery, { ids }, { fetchPolicy: "network-only" }).toPromise();
  return (d?.nodes ?? []).flatMap((n) => (n?.row ? [readRow(n.row)] : []));
}

/** The order columns leave as the table narrows: the first leaves first, Priority last. */
export const fitOrder = ["hours", "org", "due", "changedBy", "updated", "labels", "size", "type", "project", "priority"];
export const titleMin = 280;
/** In a 1180 px table (a 1920 window) Hours, Org and Due / defer are the ones hidden. */
export const columnWidths = { id: 104, type: 52, status: 130, priority: 88, size: 50, hours: 60, labels: 120, project: 90, org: 80, updated: 124, changedBy: 110, due: 100 } as const;

const orderEnum: Record<TaskOrder, "NUMBER" | "UPDATED_DESC" | "PRIORITY" | "NEWEST"> = { number: "NUMBER", updated: "UPDATED_DESC", priority: "PRIORITY", newest: "NEWEST" };
const sortOf: Record<TaskOrder, SortState | undefined> = {
  number: { key: "id", dir: "asc" },
  updated: { key: "updated", dir: "desc" },
  priority: { key: "priority", dir: "asc" },
  newest: undefined,
};
const orderOfColumn: Record<string, TaskOrder> = { id: "number", updated: "updated", priority: "priority" };

export const closedRow = (r: { stored: StoredStatus }) => r.stored === "done" || r.stored === "dropped";

const numberOf = (code: string) => Number(code.slice(code.lastIndexOf("-") + 1)) || 0;
const sortKey = (r: TaskRow): Sortable => ({ projectKey: r.project.key, number: numberOf(r.code), priority: r.priority, updatedAt: r.updatedAt, createdAt: r.createdAt, rowId: r.rowId });

const whoOf = (by: { agent: string | null; session: string | null }) => by.agent ?? by.session ?? t("tasksList.owner");

type CellNote = { text: string; again?: () => void };

function groupRows(rows: TaskRow[], by: Exclude<Grouping, "none">) {
  const key = (r: TaskRow) => (by === "status" ? r.status : by === "project" ? r.project.key : r.type);
  const title = (r: TaskRow) => (by === "status" ? t(`uiList.status.${r.status}`) : by === "project" ? r.project.name : r.type || t("tasksList.group.noValue"));
  const groups = new Map<string, { id: string; title: string; count: number; rows: TaskRow[] }>();
  for (const r of rows) {
    const k = key(r);
    const g = groups.get(k) ?? { id: k, title: title(r), count: 0, rows: [] };
    g.rows.push(r);
    g.count = g.rows.length;
    groups.set(k, g);
  }
  const list = [...groups.values()];
  return by === "status" ? list.sort((a, b) => statusOrder.indexOf(a.id as DisplayStatus) - statusOrder.indexOf(b.id as DisplayStatus)) : list;
}

export interface ListVars {
  filter: ReturnType<typeof toFilterInput>;
  orderBy: "NUMBER" | "UPDATED_DESC" | "PRIORITY" | "NEWEST";
}

/** Only the new edges are written, so a page or reload that arrived since the last render stays. Exported for its
 * test. */
export function placeRows(env: IEnvironment, vars: ListVars, order: LiveRow[]) {
  commitLocalUpdate(env, (store) => {
    const conn = ConnectionHandler.getConnection(store.getRoot(), "TaskList_tasks", { filter: vars.filter, orderBy: vars.orderBy });
    if (!conn) return;
    const edges = [...(conn.getLinkedRecords("edges") ?? [])];
    const indexOf = (id: string) => edges.findIndex((e) => e?.getLinkedRecord("node")?.getDataID() === id);
    order.forEach((r, i) => {
      if (indexOf(r.id) >= 0) return;
      const node = store.get(r.id);
      if (!node) return;
      const edge = ConnectionHandler.createEdge(store, conn, node, "TaskEdge");
      edge.setValue(`live:${r.id}`, "cursor");
      let at = -1;
      for (let j = i - 1; j >= 0 && at < 0; j--) {
        const k = indexOf(order[j]!.id);
        if (k >= 0) at = k + 1;
      }
      for (let j = i + 1; j < order.length && at < 0; j++) {
        const k = indexOf(order[j]!.id);
        if (k >= 0) at = k;
      }
      edges.splice(Math.max(at, 0), 0, edge);
    });
    conn.setLinkedRecords(edges, "edges");
  });
}

interface ViewState {
  left: string[];
  newIds: string[];
  /** A `#n` suffix restarts a running pulse. */
  pulse: Record<string, string>;
}
const emptyView: ViewState = { left: [], newIds: [], pulse: {} };

const editable = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu']") !== null);

function Body({ pane, vars, onOptions, onPending }: { pane: TasksPaneProps; vars: ListVars; onOptions: (o: FilterOptions) => void; onPending: (n: number, show: () => void) => void }) {
  const { url, setUrl, filter, scopeName, live, active } = pane;
  const env = useRelayEnvironment();
  const status = useStatusChange();
  const attempt = useContext(Attempt);
  const data = useLazyLoadQuery<TaskListQuery>(listQuery, vars, attempt === 0 ? { fetchPolicy: "store-and-network" } : { fetchPolicy: "network-only", fetchKey: attempt });
  const { data: page, loadNext, hasNext, isLoadingNext, refetch } = usePaginationFragment<TaskListPaginationQuery, TaskList_tasks$key>(tasksFragment, data);

  const rows = useMemo(() => (page.tasks?.edges ?? []).flatMap((e) => (e?.node ? [readRow(e.node)] : [])), [page]);
  const byId = useMemo(() => new Map(rows.map((r) => [r.id, r])), [rows]);

  // A changed row keeps the key it was placed by, and so its place.
  const placed = useRef(new Map<string, Sortable>());
  for (const r of rows) if (!placed.current.has(r.id)) placed.current.set(r.id, sortKey(r));

  const [view, setView] = useState<ViewState>(emptyView);
  const viewRef = useRef(view);
  viewRef.current = view;
  const pulseSeq = useRef(0);

  const loaded = new Set(rows.map((r) => r.id));
  const liveState: LiveState = appendPage(
    { rows: [], endReached: false, pulse: {}, left: view.left, newIds: view.newIds },
    rows.map((r) => ({ id: r.id, sort: placed.current.get(r.id)! })),
    !hasNext,
  );
  const shown = shownCount(liveState);
  const pending = newCount(liveState);
  // The total comes in the same answer as the rows, so they cannot disagree.
  const total = page.taskCounts.total;

  const [sel, setSel] = useState<Set<string>>(new Set());
  const [overCap, setOverCap] = useState(false);
  const bulk = data.taskLimits.bulk;
  const [notes, setNotes] = useState<Record<string, CellNote>>({});
  const noteKey = (id: string, field: "status" | "priority") => `${id}:${field}`;
  const setNote = (id: string, field: "status" | "priority", note: CellNote | null) =>
    setNotes((n) => {
      const next = { ...n };
      if (note) next[noteKey(id, field)] = note;
      else delete next[noteKey(id, field)];
      return next;
    });
  const [menu, setMenu] = useState<{ row: TaskRow; x: number; y: number } | null>(null);
  const [duplicate, setDuplicate] = useState<string | null>(null);

  const wrapRef = useRef<HTMLDivElement>(null);
  const pointerOver = useRef(false);
  const scroller = () => wrapRef.current?.querySelector<HTMLElement>(".ah-table-wrap") ?? null;
  const latest = useRef({ rows, hasNext, order: url.order });
  latest.current = { rows, hasNext, order: url.order };

  useEffect(() => {
    const types = [...new Set(rows.map((r) => r.type).filter(Boolean))];
    const labels = [...new Set(rows.flatMap((r) => r.labels))];
    onOptions({ types, labels });
  }, [rows]);

  const reload = useCallback(
    (done?: () => void) => {
      startTransition(() => {
        refetch(
          {},
          {
            fetchPolicy: "network-only",
            onComplete: () => {
              placed.current.clear();
              done?.();
            },
          },
        );
      });
    },
    [refetch],
  );

  useEffect(
    () =>
      live.on((b: LiveBatch) => {
        const cur = latest.current;
        const before = viewRef.current;
        const state: LiveState = {
          rows: cur.rows.map((r) => ({ id: r.id, sort: placed.current.get(r.id) ?? sortKey(r) })),
          endReached: !cur.hasNext,
          pulse: {},
          left: before.left,
          newIds: before.newIds,
        };
        const atTop = (scroller()?.scrollTop ?? 0) <= 0 && !pointerOver.current;
        const next = mergeChanged(state, b.changed, { order: cur.order, atTop, now: Date.now() });
        const have = new Set(cur.rows.map((r) => r.id));
        const added = next.rows.filter((r) => !have.has(r.id));
        if (added.length > 0) {
          for (const r of added) placed.current.set(r.id, r.sort);
          placeRows(env, vars, next.rows);
        }
        const seq = ++pulseSeq.current;
        const pulse = { ...before.pulse };
        for (const id of Object.keys(next.pulse)) {
          const kind = b.pulse[id] ?? (b.replay ? null : "pulse");
          if (kind) pulse[id] = `${kind}#${seq}`;
        }
        // Rows of the same second that went over the cap turn into the edge alone.
        for (const [id, kind] of Object.entries(b.pulse)) if (kind === "trace" && id in pulse && !(id in next.pulse)) pulse[id] = "trace";
        setView({ left: next.left, newIds: next.newIds, pulse });
      }),
    [live, env, vars],
  );
  useEffect(() => live.onRefetch(() => reload(() => setView(emptyView))), [live, reload]);

  const showNew = () => {
    const ids = viewRef.current.newIds.filter((id) => !loaded.has(id));
    const el = scroller();
    if (el) el.scrollTop = 0;
    reload(() => {
      const seq = ++pulseSeq.current;
      setView((v) => ({ ...v, left: [], newIds: [], pulse: { ...v.pulse, ...Object.fromEntries(ids.map((id) => [id, `pulse#${seq}`])) } }));
    });
  };
  // The pill gets the count only after this body has committed.
  const showNewRef = useRef(showNew);
  showNewRef.current = showNew;
  useEffect(() => onPending(pending, () => showNewRef.current()), [pending, onPending]);
  useEffect(() => () => onPending(0, () => {}), [onPending]);

  const failed = (e: unknown) => toast({ tone: "error", title: t("tasksList.cell.failedTitle"), text: t("tasksList.cell.failed", { reason: reasonOf(e) }) });
  const current = (id: string) => latest.current.rows.find((r) => r.id === id);

  const changeStatus = async (row: TaskRow, to: DisplayStatus) => {
    setNote(row.id, "status", null);
    const r = await status.change(toStatusTask(row), to);
    if (r === "refused") {
      const check = canMove(row, to);
      const reason = check.ok === false && check.reason !== "same" ? t(moveMessage[check.reason]) : t("tasksList.cell.refusedHub");
      setNote(row.id, "status", { text: t("tasksList.cell.refused", { reason }) });
    } else if (typeof r === "object") {
      const c: StatusConflict = r;
      await refreshTasks(env, [row.id]);
      setNote(row.id, "status", {
        text: t("tasksList.cell.changedBy", { who: whoOf(c.by) }),
        again: () => {
          const now = current(row.id);
          if (now) void changeStatus(now, to);
        },
      });
    }
  };

  /** Optimistic with the row's revision. On CONFLICT the row is read again and `fieldConflict` decides: resend
   * once, nothing, or a notice. */
  const changePriority = async (row: TaskRow, to: PriorityValue) => {
    if (row.priority === to) return;
    setNote(row.id, "priority", null);
    const send = (revision: number, optimistic: boolean) =>
      commit<TaskListPriorityMutation>(env, priorityMutation, { id: row.id, revision, priority: to }, optimistic ? { updateTask: { id: row.id, priority: to, revision, updatedAt: row.updatedAt } } : undefined);
    try {
      await send(row.revision, true);
      return;
    } catch (e) {
      if (!codeIs(e, "CONFLICT")) return failed(e);
    }
    try {
      let fresh = (await refreshTasks(env, [row.id]))[0];
      if (!fresh) return;
      const outcome = fieldConflict(row.priority, to, fresh.priority);
      if (outcome === "nothing") return;
      if (outcome === "resend") {
        try {
          await send(fresh.revision, false);
          return;
        } catch (e) {
          if (!codeIs(e, "CONFLICT")) return failed(e);
          fresh = (await refreshTasks(env, [row.id]))[0] ?? fresh;
        }
      }
      setNote(row.id, "priority", {
        text: t("tasksList.cell.changedBy", { who: whoOf(fresh.by) }),
        again: () => {
          const now = current(row.id);
          if (now) void changePriority(now, to);
        },
      });
    } catch (e) {
      failed(e);
    }
  };

  const noteOf = (row: TaskRow, field: "status" | "priority") => {
    const n = notes[noteKey(row.id, field)];
    if (!n) return null;
    return (
      <>
        <InlineStatus tone="warning">{n.text}</InlineStatus>
        {n.again && (
          <button type="button" className="ah-link" onClick={n.again}>
            {t("tasksList.cell.setAgain")}
          </button>
        )}
      </>
    );
  };

  const singleProject = (filter.projects?.length ?? 0) === 1;
  const columns = useMemo<Column<TaskRow>[]>(() => {
    const w = columnWidths;
    const chips = { minWidth: 48, maxWidth: 320 };
    const dates = { minWidth: 96, maxWidth: 240 };
    const cols: (Column<TaskRow> | false)[] = [
      { key: "id", label: t("tasksList.col.id"), kind: "id", width: w.id, minWidth: 56, maxWidth: 120, sortable: true, locked: true, always: true, render: (r) => r.code },
      { key: "type", label: t("tasksList.col.type"), kind: "meta", width: w.type, minWidth: 40, maxWidth: 96, render: (r) => <TypeMark type={r.type} /> },
      { key: "title", label: t("tasksList.col.title"), grow: true, strong: true, locked: true, render: (r) => r.title },
      {
        key: "status",
        label: t("tasksList.col.status"),
        width: w.status,
        ...chips,
        locked: true,
        render: (r) => (
          <>
            <WriteStatus status={r.status} deferUntil={r.deferUntil} blockedReason={r.blockedReason} compact onChange={(s) => void changeStatus(r, s)} />
            {noteOf(r, "status")}
          </>
        ),
      },
      {
        key: "priority",
        label: t("tasksList.col.priority"),
        width: w.priority,
        ...chips,
        sortable: true,
        render: (r) => (
          <>
            <WritePriority value={r.priority} onChange={(p) => void changePriority(r, p)} />
            {noteOf(r, "priority")}
          </>
        ),
      },
      { key: "size", label: t("tasksList.col.size"), kind: "meta", width: w.size, ...chips, render: (r) => r.size ?? "" },
      { key: "hours", label: t("tasksList.col.hours"), kind: "num", width: w.hours, ...chips, render: (r) => (r.hours === null ? "" : String(r.hours)) },
      {
        key: "labels",
        label: t("tasksList.col.labels"),
        width: w.labels,
        ...chips,
        render: (r) => <TaskLabels labels={r.labels} line />,
      },
      !singleProject && {
        key: "project",
        label: t("tasksList.col.project"),
        width: w.project,
        ...chips,
        render: (r) => <ProjectBadge color={r.project.colourSlot} code={r.project.key} name={r.project.name} short unconfirmed={!r.project.confirmed} />,
      },
      !singleProject && { key: "org", label: t("tasksList.col.org"), kind: "meta", width: w.org, ...chips, render: (r) => (r.work ? t("tasksList.org.work") : t("tasksList.org.personal")) },
      { key: "updated", label: t("tasksList.col.updated"), kind: "meta", width: w.updated, ...dates, sortable: true, render: (r) => formatDateTime(new Date(r.updatedAt)) },
      {
        key: "changedBy",
        label: t("tasksList.col.changedBy"),
        kind: "meta",
        width: w.changedBy,
        ...dates,
        render: (r) => {
          const agent = r.by.agent !== null && r.by.agent !== "owner";
          return (
            <span className="inline-flex max-w-full items-center gap-1 align-top">
              <Icon name={agent ? "terminal" : "user"} size={12} />
              <span className="truncate" title={agent ? r.by.agent! : undefined}>
                {agent ? shortAgent(r.by.agent!) : t("tasksList.owner")}
              </span>
            </span>
          );
        },
      },
      {
        key: "due",
        label: t("tasksList.col.due"),
        kind: "meta",
        width: w.due,
        ...dates,
        render: (r) => (r.dueAt ? t("tasksList.due", { date: formatDate(new Date(r.dueAt)) }) : r.deferUntil ? t("tasksList.defer", { date: formatDate(new Date(r.deferUntil)) }) : ""),
      },
    ];
    return cols.filter((c): c is Column<TaskRow> => c !== false);
  }, [singleProject, notes, status, env]);

  const selectedId = rows.find((r) => r.code === url.selected)?.id ?? null;
  const selectedRows = rows.filter((r) => sel.has(r.id));
  const onMulti = (next: Set<string>) => {
    if (next.size > bulk) {
      setOverCap(true);
      return;
    }
    setOverCap(false);
    setSel(next);
  };
  /** The hub refuses to close a closed task as a duplicate. */
  const duplicateTarget = (): TaskRow | null => {
    const one = sel.size === 1 ? rows.find((r) => sel.has(r.id)) : sel.size === 0 ? rows.find((r) => r.id === selectedId) : undefined;
    return one && !closedRow(one) ? one : null;
  };

  useEffect(() => {
    if (!active) return;
    const onKey = (e: KeyboardEvent) => {
      if (!e.ctrlKey || e.shiftKey || e.altKey || pressedKey(e, ["d"]) === null || e.defaultPrevented || editable(e.target)) return;
      const target = duplicateTarget();
      if (!target) return;
      e.preventDefault();
      setDuplicate(target.id);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  });

  const lock = useWriteLock();
  const menuItems = (row: TaskRow): MenuSpec[] => [
    { id: "open", label: t("tasksList.menu.open"), icon: "new-window" },
    { id: "copy", label: t("tasksList.menu.copy"), icon: "copy" },
    { group: t("tasksList.menu.status") },
    ...statusOrder.filter((s) => s !== "blocked").map((s): MenuEntry => ({ id: `status:${s}`, label: t(`uiList.status.${s}`), checked: s === row.stored, disabled: canMove(row, s).ok === false || lock.locked !== null })),
    { group: t("tasksList.menu.priority") },
    ...(["P0", "P1", "P2", "P3", "P4"] as PriorityValue[]).map((p): MenuEntry => ({ id: `priority:${p}`, label: p, checked: p === row.priority, disabled: lock.locked !== null })),
    { separator: true },
    ...(closedRow(row) ? [] : [{ id: "duplicate", label: t("tasksList.menu.duplicate"), disabled: lock.locked !== null } as MenuEntry]),
    { id: "drop", label: t("tasksList.menu.drop"), danger: true, disabled: row.stored === "dropped" || lock.locked !== null },
  ];
  const onMenu = (row: TaskRow, e: MenuEntry) => {
    if (e.id === "open") openTask(row.code, true);
    else if (e.id === "copy") void navigator.clipboard?.writeText(row.code);
    else if (e.id.startsWith("status:")) void changeStatus(row, e.id.slice(7) as DisplayStatus);
    else if (e.id.startsWith("priority:")) void changePriority(row, e.id.slice(9) as PriorityValue);
    else if (e.id === "duplicate") setDuplicate(row.id);
    else if (e.id === "drop") void changeStatus(row, "dropped");
  };

  const refresh = (ids: string[]) => refreshTasks(env, ids);
  const groups = url.group === "none" ? undefined : groupRows(rows, url.group);
  const more = hasNext;

  return (
    <div
      ref={wrapRef}
      className="flex min-h-0 flex-1 flex-col gap-2"
      onMouseEnter={() => (pointerOver.current = true)}
      onMouseLeave={() => (pointerOver.current = false)}
      onKeyDownCapture={(e) => {
        if (e.key === "Home" && !e.ctrlKey && !e.altKey && !e.metaKey && !e.shiftKey && pending > 0 && !editable(e.target)) {
          e.preventDefault();
          e.stopPropagation();
          showNew();
        }
      }}
    >
      {selectedRows.length > 0 && (
        <BulkBar
          tasks={selectedRows}
          limit={bulk}
          overCap={overCap}
          onKeep={(ids) => {
            setSel(ids);
            setOverCap(false);
          }}
          refresh={refresh}
          onDuplicate={() => {
            const target = duplicateTarget();
            if (target) setDuplicate(target.id);
          }}
        />
      )}
      <DataTable<TaskRow>
        label={t("tasksList.label")}
        columns={columns}
        rows={groups ? undefined : rows}
        groups={groups}
        rowKey={(r) => r.id}
        selectedId={selectedId}
        onSelect={(id) => {
          const code = byId.get(id)?.code ?? null;
          if (code !== url.selected) setUrl({ ...url, selected: code }, true);
        }}
        onOpen={(r) => openTask(r.code)}
        active={active}
        sort={sortOf[url.order]}
        onSort={(s) => {
          const order = orderOfColumn[s.key];
          if (order && order !== url.order) setUrl({ ...url, order });
        }}
        fixed
        fit={{ order: fitOrder, min: titleMin }}
        layoutKey="tasks.list"
        openButton
        openLabel={(r) => r.code}
        multi={{ selected: sel, onChange: onMulti }}
        pulse={view.pulse}
        outOfFilter={view.left}
        outNote={(r) => t("tasksList.outNote", { code: r.code })}
        onEndReached={() => {
          if (hasNext && !isLoadingNext) loadNext(100);
        }}
        onContextMenu={(row, at) => setMenu({ row, x: at.x, y: at.y })}
        footer={
          <FooterLine
            text={footerText({ shown, total, scope: scopeName, more, filters: activeFields(filter).length, hidden: null })}
            hints={[
              { keys: "Enter", label: t("tasksCore.hint.open") },
              { keys: "Space", label: t("tasksCore.hint.select") },
              { keys: "B", label: t("tasksCore.hint.board") },
            ]}
          />
        }
      />
      {menu && <ContextMenu x={menu.x} y={menu.y} label={t("tasksList.menu.label")} items={menuItems(menu.row)} onSelect={(e) => onMenu(menu.row, e)} onClose={() => setMenu(null)} />}
      <CloseDuplicateDialog
        task={duplicate ? (byId.get(duplicate) ?? null) : null}
        onClose={() => setDuplicate(null)}
        refresh={refresh}
        onDone={() => {
          setDuplicate(null);
          setSel(new Set());
        }}
      />
    </div>
  );
}

export function TaskList(pane: TasksPaneProps) {
  const { url, filter, setUrl, active } = pane;
  const filterKey = JSON.stringify(toFilterInput(filter));
  const vars = useMemo<ListVars>(() => ({ filter: toFilterInput(filter), orderBy: orderEnum[url.order] }), [filterKey, url.order]);
  const [options, setOptions] = useState<FilterOptions>({ types: [], labels: [] });
  const keep = useRef(options);
  const onOptions = useCallback((o: FilterOptions) => {
    const same = (a: string[], b: string[]) => a.length === b.length && a.every((x, i) => x === b[i]);
    if (same(o.types, keep.current.types) && same(o.labels, keep.current.labels)) return;
    keep.current = o;
    setOptions(o);
  }, []);
  const [creating, setCreating] = useState(false);
  const [pending, setPending] = useState(0);
  const showNewRef = useRef<() => void>(() => {});
  const onPending = useCallback((n: number, show: () => void) => {
    showNewRef.current = show;
    setPending(n);
  }, []);

  useEffect(() => {
    if (!active) return;
    const onKey = (e: KeyboardEvent) => {
      if (!e.altKey || e.ctrlKey || e.metaKey || e.key !== "Insert" || e.defaultPrevented || editable(e.target) || refuseWriteKey(e)) return;
      e.preventDefault();
      setCreating(true);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [active]);

  const scopeProject = filter.projects?.length === 1 ? filter.projects[0]! : null;
  const bodyKey = JSON.stringify(vars);
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-2">
      <FilterBar url={url} filter={filter} setUrl={setUrl} options={options} scopeName={pane.scopeName} start={pane.viewSwitch} foldKey={pending}>
        {(fold) => (
          <>
            {pending > 0 && (
              <button type="button" aria-label={t("tasksList.newPillHint", { n: pending })} onClick={() => showNewRef.current()}>
                <Badge variant="new">{t("tasksList.newPill", { n: pending })}</Badge>
              </button>
            )}
            <WriteButton
              variant="primary"
              icon="add"
              kbd={fold >= 1 ? undefined : t("tasksList.newTask.key")}
              iconOnly={fold >= 8}
              label={fold >= 8 ? t("uiList.seg.withKey", { label: t("tasksList.newTask"), key: t("tasksList.newTask.key") }) : undefined}
              onClick={() => setCreating(true)}
            >
              {t("tasksList.newTask")}
            </WriteButton>
          </>
        )}
      </FilterBar>
      <ListBoundary resetKey={bodyKey} name="TaskList" failed={t("tasksList.loadFailed")}>
        <Suspense fallback={<Skeleton variant="table" label={t("tasksList.loading")} />}>
          <Body key={bodyKey} pane={pane} vars={vars} onOptions={onOptions} onPending={onPending} />
        </Suspense>
      </ListBoundary>
      <NewTaskDialog open={creating} onClose={() => setCreating(false)} project={scopeProject} />
    </div>
  );
}

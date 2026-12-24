import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { commitLocalUpdate, fetchQuery, graphql, readInlineData, useFragment, useRelayEnvironment } from "react-relay";
import { ConnectionHandler, createOperationDescriptor, getFragment, getRequest, getSelector, type Disposable, type IEnvironment, type RecordProxy, type RecordSourceSelectorProxy } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import { activeFields, isTaskIdText, toFilterInput, type TaskFilter } from "@agentshub/core/tasks/filter";
import { footerText } from "@agentshub/core/tasks/footer";
import { mergeChanged, type Changed, type LiveRow } from "@agentshub/core/tasks/live";
import { boardColumn, canMove, moveMessage } from "@agentshub/core/tasks/moves";
import type { Sortable } from "@agentshub/core/tasks/order";
import { fromGql, statusOrder, toGql, type DisplayStatus, type Priority, type StoredStatus } from "@agentshub/core/tasks/vocab";
import { Board, type BoardCardData, type BoardColumn } from "../ui/Board";
import { FilterBar, type FilterOptions } from "./FilterBar";
import { Button } from "../ui/Button";
import { InlineStatus } from "../ui/ui";
import { useOnSignIn } from "./afterSignIn";
import { openTask } from "./tabs";
import type { LiveBatch } from "./live";
import type { TasksPaneProps } from "./TasksScreen";
import { useStatusChange } from "./useStatusChange";
import { FooterLine } from "../ui/ShortcutHints";
import { useWriteLock } from "../shell/readOnly";
import type { TaskBoardCard$data, TaskBoardCard$key } from "./__generated__/TaskBoardCard.graphql";
import type { TaskBoardColumn$data, TaskBoardColumn$key } from "./__generated__/TaskBoardColumn.graphql";
import type { TaskBoardColumnQuery, TaskBoardColumnQuery$data } from "./__generated__/TaskBoardColumnQuery.graphql";
import type { TaskBoardCountsQuery } from "./__generated__/TaskBoardCountsQuery.graphql";
import type { TaskBoardFreshQuery } from "./__generated__/TaskBoardFreshQuery.graphql";

export const boardPage = 50;

/** Closed columns start collapsed: their tasks are read when the column opens. */
const collapsedAtStart = (): Record<DisplayStatus, boolean> => Object.fromEntries(statusOrder.map((s) => [s, s === "done" || s === "dropped"])) as Record<DisplayStatus, boolean>;

const cardFragment = graphql`
  fragment TaskBoardCard on Task @inline {
    id
    rowId
    displayId
    title
    status
    storedStatus
    isBlocked
    priority
    revision
    waitingForOwner
    work
    blockedReason
    createdAt
    updatedAt
    project {
      key
      colourSlot
      confirmed
    }
  }
`;

/** Plural, so all open columns are read in one render. */
const columnFragment = graphql`
  fragment TaskBoardColumn on Query @relay(plural: true) @argumentDefinitions(filter: { type: "TaskFilterInput!" }, first: { type: "Int", defaultValue: 50 }, after: { type: "String" }) {
    column: tasks(filter: $filter, orderBy: PRIORITY, first: $first, after: $after) @connection(key: "TaskBoard_column", filters: ["filter"]) {
      edges {
        node {
          id
          ...TaskBoardCard
        }
      }
      pageInfo {
        hasNextPage
        endCursor
      }
    }
  }
`;

const columnQuery = graphql`
  query TaskBoardColumnQuery($filter: TaskFilterInput!, $first: Int!, $after: String) {
    ...TaskBoardColumn @arguments(filter: $filter, first: $first, after: $after)
  }
`;

const countsQuery = graphql`
  query TaskBoardCountsQuery($filter: TaskFilterInput!) {
    taskCounts(filter: $filter) {
      byBoardColumn {
        status
        count
      }
    }
  }
`;

const freshQuery = graphql`
  query TaskBoardFreshQuery($ids: [ID!]!) {
    nodes(ids: $ids) {
      ... on Task {
        id
        ...TaskBoardCard @alias(as: "card")
      }
    }
  }
`;

const noOptions: FilterOptions = { types: [], labels: [] };

type ColumnData = TaskBoardColumn$data[number];

interface Card extends BoardCardData {
  revision: number;
  status: DisplayStatus;
  stored: StoredStatus;
  isBlocked: boolean;
  sort: Sortable;
}

/** The placeholder of a task another actor moved out of a column. */
interface Hole {
  col: DisplayStatus;
  index: number;
  card: Card;
  to: string;
}

/** `ref` null: the filter leaves the column nothing to ask. */
interface ColRead {
  ref: TaskBoardColumnQuery$data | null;
  filter: Record<string, unknown>;
}

interface Read {
  key: string;
  cols: Partial<Record<DisplayStatus, ColRead>>;
  /** Shown until the screen's live answer brings its own counts. */
  own: Partial<Record<DisplayStatus, number>>;
}

type Collapsed = Record<DisplayStatus, boolean>;
type ByColumn<T> = Record<DisplayStatus, T>;
type Loaded = { col: DisplayStatus; filter: Record<string, unknown> }[];

/** "DEMO-139, DEMO-142" from the hub's lines "blocked by DEMO-139 (open)". */
const blockerIds = (lines: readonly string[]) => {
  const ids = lines.flatMap((l) => /^blocked by (\S+)/.exec(l)?.[1] ?? []);
  return ids.length > 0 ? ids.join(", ") : null;
};

const numberOf = (code: string) => Number(code.slice(code.lastIndexOf("-") + 1)) || 0;

function toCard(n: TaskBoardCard$data): Card {
  return {
    id: n.id,
    code: n.displayId,
    color: n.project.colourSlot ?? null,
    work: n.work,
    title: n.title,
    priority: n.priority as Priority,
    waiting: n.waitingForOwner,
    blockedBy: n.isBlocked ? blockerIds(n.blockedReason) : null,
    unconfirmed: !n.project.confirmed,
    revision: n.revision,
    status: fromGql(n.status),
    stored: fromGql(n.storedStatus) as StoredStatus,
    isBlocked: n.isBlocked,
    sort: { projectKey: n.project.key, number: numberOf(n.displayId), priority: n.priority as Priority, updatedAt: n.updatedAt, createdAt: n.createdAt, rowId: n.rowId },
  };
}

const movable = (c: Pick<Card, "status" | "stored" | "isBlocked">) => ({ status: c.status, stored: c.stored, isBlocked: c.isBlocked });

/** In progress also asks for blocked: the hub counts started blocked tasks as `blocked`, and `boardColumn` keeps
 * the rows. null = nothing to ask. */
export function askFor(filter: TaskFilter, col: DisplayStatus): DisplayStatus[] | null {
  const wanted: DisplayStatus[] = col === "in_progress" ? ["in_progress", "blocked"] : [col];
  // A task id typed as text asks every column: the task shows in its own column whatever the status filter.
  const allowed = filter.statuses && filter.statuses.length > 0 && !isTaskIdText(filter.text) ? wanted.filter((s) => filter.statuses!.includes(s)) : wanted;
  return allowed.length > 0 ? allowed : null;
}

const statusLabel = (s: DisplayStatus) => t(`uiList.status.${s}`);
const emptyByColumn = <T,>(make: () => T): ByColumn<T> => Object.fromEntries(statusOrder.map((s) => [s, make()])) as ByColumn<T>;

function cardsOf(col: DisplayStatus, data: ColumnData | undefined): { cards: Card[]; more: string | null } {
  const seen = new Set<string>();
  const cards: Card[] = [];
  for (const e of data?.column?.edges ?? []) {
    if (!e?.node) continue;
    const card = toCard(readInlineData<TaskBoardCard$key>(cardFragment, e.node));
    if (boardColumn(movable(card)) !== col || seen.has(card.id)) continue;
    seen.add(card.id);
    cards.push(card);
  }
  const page = data?.column?.pageInfo;
  return { cards, more: page?.hasNextPage ? (page.endCursor ?? null) : null };
}

function peek(env: IEnvironment, col: DisplayStatus, ref: TaskBoardColumnQuery$data) {
  const selector = getSelector(getFragment(columnFragment), [ref as never]);
  const single = selector && "selectors" in selector ? selector.selectors[0] : null;
  const data = single ? (env.lookup(single).data as unknown as ColumnData | undefined) : undefined;
  return cardsOf(col, data);
}

function sortOf(n: RecordProxy): Sortable {
  const project = n.getLinkedRecord("project");
  return {
    projectKey: String(project?.getValue("key") ?? ""),
    number: numberOf(String(n.getValue("displayId") ?? "")),
    priority: String(n.getValue("priority") ?? "P2") as Priority,
    updatedAt: String(n.getValue("updatedAt") ?? ""),
    createdAt: String(n.getValue("createdAt") ?? ""),
    rowId: Number(n.getValue("rowId") ?? 0),
  };
}

const columnOfRecord = (n: RecordProxy): DisplayStatus => boardColumn({ status: fromGql(String(n.getValue("status"))), stored: fromGql(String(n.getValue("storedStatus"))) as StoredStatus, isBlocked: n.getValue("isBlocked") === true });

interface PlaceInput {
  changed: readonly { id: string; matches: boolean }[];
  filter: TaskFilter;
  loaded: Loaded;
  before: ByColumn<Card[]>;
  holes: Hole[];
  left: string[];
  placed: Map<string, Sortable>;
  outside: (id: string) => boolean;
}

interface PlaceOutput {
  holes: Hole[];
  left: string[];
  /** A note about a card's last read is tied to the revision. */
  revisions: Record<string, number>;
}

/** Moves changed tasks between the store's column connections. One that stopped matching stays, in `left`; one
 * moved out by another actor leaves a placeholder. Touches the store only: the caller sets the state. */
function place(store: RecordSourceSelectorProxy, o: PlaceInput): PlaceOutput {
  const last = new Map<string, { id: string; matches: boolean }>();
  for (const c of o.changed) {
    last.delete(c.id);
    last.set(c.id, c);
  }
  const nodes = new Map<string, RecordProxy>();
  for (const id of last.keys()) {
    const n = store.get(id);
    if (n) nodes.set(id, n);
  }
  let left = o.left;
  let holes = o.holes.map((h) => {
    const n = nodes.get(h.card.id);
    return n ? { ...h, to: statusLabel(columnOfRecord(n)) } : h;
  });
  for (const { col, filter } of o.loaded) {
    const statuses = askFor(o.filter, col);
    const conn = statuses ? ConnectionHandler.getConnection(store.getRoot(), "TaskBoard_column", { filter }) : null;
    if (!conn || !statuses) continue;
    const byId = new Map<string, RecordProxy>();
    const rows: LiveRow[] = [];
    for (const e of conn.getLinkedRecords("edges") ?? []) {
      const n = e?.getLinkedRecord("node");
      if (!e || !n) continue;
      const id = String(n.getDataID());
      byId.set(id, e);
      rows.push({ id, sort: o.placed.get(id) ?? sortOf(n) });
    }
    const gone = new Set<string>();
    const entries: Changed[] = [];
    for (const [id, c] of last) {
      const n = nodes.get(id);
      if (!n) continue;
      if (!statuses.includes(fromGql(String(n.getValue("status"))))) {
        if (byId.has(id)) gone.add(id);
        continue;
      }
      entries.push({ id, matches: c.matches, sort: sortOf(n) });
    }
    const kept = rows.filter((r) => !gone.has(r.id));
    const pageInfo = conn.getLinkedRecord("pageInfo");
    const next = mergeChanged({ rows: kept, endReached: pageInfo?.getValue("hasNextPage") !== true, pulse: {}, left, newIds: [] }, entries, { order: "priority", atTop: true, now: Date.now() });
    left = next.left;
    if (gone.size > 0 || next.rows.length !== kept.length || next.rows.some((r, i) => r.id !== kept[i]?.id)) {
      const edgesNow = next.rows.flatMap((r) => {
        const have = byId.get(r.id);
        if (have) return [have];
        const n = store.get(r.id);
        if (!n) return [];
        const edge = ConnectionHandler.createEdge(store, conn, n, "TaskEdge");
        edge.setValue(`live:${r.id}`, "cursor");
        o.placed.set(r.id, r.sort);
        return [edge];
      });
      conn.setLinkedRecords(edgesNow, "edges");
    }
    for (const id of gone) {
      const index = o.before[col].findIndex((x) => x.id === id);
      const n = nodes.get(id);
      if (index < 0 || !n || !o.outside(id)) continue;
      holes = [...holes.filter((h) => !(h.col === col && h.card.id === id)), { col, index, card: o.before[col][index]!, to: statusLabel(columnOfRecord(n)) }];
    }
  }
  const revisions: Record<string, number> = {};
  for (const [id, n] of nodes) revisions[id] = Number(n.getValue("revision") ?? 0);
  return { holes, left, revisions };
}

/** After the first read the screen's one live request keeps the columns current (D14), moving cards in the same
 * render as the counts. Nothing moves before the hub has answered. */
export function TaskBoard(p: TasksPaneProps) {
  const env = useRelayEnvironment();
  const { change } = useStatusChange();
  const lock = useWriteLock();
  const { filter, live } = p;
  const filterKey = JSON.stringify(toFilterInput(filter));
  const [state, setState] = useState<Read | null>(null);
  const [collapsed, setCollapsed] = useState(collapsedAtStart);
  const [failed, setFailed] = useState<string | null>(null);
  const [pulses, setPulses] = useState<Record<string, string>>({});
  const [holes, setHoles] = useState<Hole[]>([]);
  const [left, setLeft] = useState<string[]>([]);
  /** Card id -> the revision it was read at when "Changed meanwhile" was said. */
  const [notes, setNotes] = useState<Record<string, number>>({});
  const stamp = useRef(0);
  const generation = useRef(0);
  const retained = useRef(new Map<DisplayStatus, Disposable>());
  /** A live answer about a task the user is moving is no outside change. */
  const moving = useRef(new Set<string>());
  /** A read in flight may be older than a live answer, so the tasks named meanwhile are read again and placed when
   * the reads are in. */
  const flight = useRef({ n: 0, since: [] as { id: string; matches: boolean }[] });
  const ready = useRef(false);
  const paging = useRef(new Set<DisplayStatus>());
  const placed = useRef(new Map<string, Sortable>());

  const read = state && state.key === filterKey ? state : null;
  const openKey = statusOrder.filter((c) => read?.cols[c]?.ref).join(",");
  const refs = openKey === "" ? [] : openKey.split(",").map((c) => read!.cols[c as DisplayStatus]!.ref as never);
  const data = useFragment<TaskBoardColumn$key>(columnFragment, refs);
  const shown = useMemo(() => {
    const cards = emptyByColumn<Card[]>(() => []);
    const more = emptyByColumn<string | null>(() => null);
    (openKey === "" ? [] : (openKey.split(",") as DisplayStatus[])).forEach((c, i) => {
      const r = cardsOf(c, data[i]);
      cards[c] = r.cards;
      more[c] = r.more;
    });
    return { cards, more };
  }, [data, openKey]);
  for (const c of statusOrder) for (const x of shown.cards[c]) if (!placed.current.has(x.id)) placed.current.set(x.id, x.sort);

  const latest = useRef({ read, collapsed, filter, filterKey, counts: p.counts, url: p.url, setUrl: p.setUrl, shown, holes, left });
  latest.current = { read, collapsed, filter, filterKey, counts: p.counts, url: p.url, setUrl: p.setUrl, shown, holes, left };

  const colFilter = (f: TaskFilter, col: DisplayStatus) => {
    const statuses = askFor(f, col);
    return statuses ? { ...toFilterInput(f), statuses: statuses.map(toGql) } : null;
  };

  /** Retains the column's operation so its rows stay in the store. */
  const retain = (vars: object): Disposable => env.retain(createOperationDescriptor(getRequest(columnQuery), vars));

  /** The connection handler appends a page when `after` is the end cursor. */
  const readPages = async (col: DisplayStatus, filterInput: Record<string, unknown>, after: string | null, kept: number): Promise<TaskBoardColumnQuery$data> => {
    let cursor = after;
    for (;;) {
      const d = await fetchQuery<TaskBoardColumnQuery>(env, columnQuery, { filter: filterInput, first: boardPage, after: cursor }, { fetchPolicy: "network-only" }).toPromise();
      if (!d) throw new Error(t("tasksBoard.readEmpty"));
      const now = peek(env, col, d);
      if (now.cards.length > kept || now.more === null) return d;
      cursor = now.more;
    }
  };

  const reading = async <T,>(read: () => Promise<T>): Promise<T> => {
    flight.current.n++;
    try {
      return await read();
    } finally {
      flight.current.n--;
    }
  };

  const readColumn = async (f: TaskFilter, col: DisplayStatus): Promise<{ read: ColRead; dispose: () => void }> => {
    const input = colFilter(f, col);
    if (!input) return { read: { ref: null, filter: {} }, dispose: () => undefined };
    const held = retain({ filter: input, first: boardPage, after: null });
    try {
      const ref = await readPages(col, input, null, 0);
      return { read: { ref, filter: input }, dispose: () => held.dispose() };
    } catch (e) {
      held.dispose();
      throw e;
    }
  };

  const fresh = useCallback(
    async (ids: string[]) => {
      if (ids.length > 0) await fetchQuery<TaskBoardFreshQuery>(env, freshQuery, { ids }, { fetchPolicy: "network-only" }).toPromise();
    },
    [env],
  );

  const placeIn = (changed: readonly { id: string; matches: boolean }[], loaded: Loaded, before: ByColumn<Card[]>, holesNow: Hole[], leftNow: string[]) => {
    let out: PlaceOutput = { holes: holesNow, left: leftNow, revisions: {} };
    commitLocalUpdate(env, (store) => {
      out = place(store, { changed, filter: latest.current.filter, loaded, before, holes: holesNow, left: leftNow, placed: placed.current, outside: (id) => !moving.current.has(id) });
    });
    return out;
  };
  const loadedOf = (r: Read | null): Loaded => statusOrder.flatMap((c) => (r?.cols[c]?.ref ? [{ col: c, filter: r.cols[c].filter }] : []));

  const readOwn = async (f: TaskFilter): Promise<Read["own"]> => {
    const d = await fetchQuery<TaskBoardCountsQuery>(env, countsQuery, { filter: toFilterInput(f) }, { fetchPolicy: "network-only" }).toPromise();
    if (!d) throw new Error(t("tasksBoard.readEmpty"));
    return Object.fromEntries(d.taskCounts.byBoardColumn.map((x) => [fromGql(x.status), x.count]));
  };

  /** The reads may have written older rows over the live ones, so the tasks named meanwhile are read again. */
  const catchUp = async (gen: number, loaded: () => Loaded, before: () => ByColumn<Card[]>, from: { holes: Hole[]; left: string[] }) => {
    let out = from;
    while (flight.current.n === 0 && flight.current.since.length > 0 && gen === generation.current) {
      const changed = flight.current.since.splice(0);
      const cards = before();
      await fresh([...new Set(changed.map((c) => c.id))]);
      if (gen !== generation.current) break;
      out = placeIn(changed, loaded(), cards, out.holes, out.left);
    }
    return out;
  };

  const refresh = useCallback(
    async (collapsedNow?: Collapsed) => {
      const gen = ++generation.current;
      ready.current = false;
      flight.current.since = [];
      flight.current.n++;
      const cur = latest.current;
      const key = cur.filterKey;
      const f = cur.filter;
      const shut = collapsedNow ?? cur.collapsed;
      let counted = true;
      const opened: { col: DisplayStatus; read: ColRead; dispose: () => void }[] = [];
      const letGo = () => opened.forEach((o) => o.dispose());
      try {
        const cols = statusOrder.filter((c) => !shut[c]);
        const [results, own] = await Promise.all([Promise.allSettled(cols.map((c) => readColumn(f, c))), readOwn(f)]);
        results.forEach((r, i) => r.status === "fulfilled" && opened.push({ col: cols[i]!, read: r.value.read, dispose: r.value.dispose }));
        const bad = results.find((r) => r.status === "rejected");
        if (bad && bad.status === "rejected") throw bad.reason;
        if (gen !== generation.current) return letGo();
        const next: Read = {
          key,
          cols: Object.fromEntries(opened.map((o) => [o.col, o.read])),
          own,
        };
        flight.current.n--;
        counted = false;
        const done = await catchUp(
          gen,
          () => loadedOf(next),
          () => {
            const cards = emptyByColumn<Card[]>(() => []);
            for (const o of opened) if (o.read.ref) cards[o.col] = peek(env, o.col, o.read.ref).cards;
            return cards;
          },
          { holes: [], left: [] },
        );
        if (gen !== generation.current) return letGo();
        const old = retained.current;
        retained.current = new Map(opened.map((o) => [o.col, { dispose: o.dispose }]));
        old.forEach((d) => d.dispose());
        ready.current = true;
        setFailed(null);
        setHoles(done.holes);
        setLeft(done.left);
        setState(next);
      } catch (e) {
        letGo();
        if (gen === generation.current) setFailed(e instanceof Error ? e.message : String(e));
      } finally {
        if (counted) flight.current.n--;
      }
    },
    [env, fresh],
  );

  /** Until the screen's live answer brings the counts, the board reads its own, so a head never describes a column
   * the card has left. */
  const recount = async () => {
    const cur = latest.current;
    if (cur.counts !== null) return;
    try {
      const own = await readOwn(cur.filter);
      setState((was) => (was && was.key === cur.filterKey ? { ...was, own } : was));
    } catch (e) {
      setFailed(e instanceof Error ? e.message : String(e));
    }
  };

  // The old board is not shown while the new one is read.
  useEffect(() => {
    setPulses({});
    setHoles([]);
    setLeft([]);
    setNotes({});
    placed.current = new Map();
    void refresh();
    return () => void generation.current++;
  }, [filterKey, refresh]);
  useEffect(
    () => () => {
      retained.current.forEach((d) => d.dispose());
      retained.current = new Map();
    },
    [],
  );

  const onBatch = (b: LiveBatch) => {
    if (Object.keys(b.pulse).length > 0)
      setPulses((was) => {
        const next = { ...was };
        for (const [id, kind] of Object.entries(b.pulse)) {
          // A replayed answer is the edge only and never covers a pulse already drawn.
          if (b.replay) next[id] ??= kind;
          else next[id] = `${kind}#${++stamp.current}`;
        }
        return next;
      });
    // A replay was already answered: the rows it names were read after it.
    if (b.replay || b.changed.length === 0) return;
    if (flight.current.n > 0 || !ready.current) flight.current.since.push(...b.changed);
    if (!ready.current) return;
    const cur = latest.current;
    const out = placeIn(b.changed, loadedOf(cur.read), cur.shown.cards, cur.holes, cur.left);
    setHoles(out.holes);
    setLeft(out.left);
  };
  const onBatchRef = useRef(onBatch);
  onBatchRef.current = onBatch;
  const refreshRef = useRef(refresh);
  refreshRef.current = refresh;
  useEffect(() => live.on((b) => onBatchRef.current(b)), [live]);
  useEffect(() => live.onRefetch(() => void refreshRef.current()), [live]);
  // A read refused behind the expired banner is repeated after the sign-in.
  useOnSignIn(() => {
    if (failed !== null) void refreshRef.current();
  });

  const find = (id: string): Card | null => {
    for (const c of statusOrder) {
      const x = latest.current.shown.cards[c].find((k) => k.id === id);
      if (x) return x;
    }
    return null;
  };

  const counts = p.counts?.byBoardColumn ?? read?.own ?? null;
  const columns: BoardColumn[] = statusOrder.map((id) => {
    const cards: BoardCardData[] = shown.cards[id].map((x) => ({ ...x, pulse: pulses[x.id], left: left.includes(x.id) || undefined }));
    const ids = new Set(cards.map((x) => x.id));
    for (const h of holes.filter((x) => x.col === id && !ids.has(x.card.id)).sort((a, b) => a.index - b.index)) cards.splice(Math.min(h.index, cards.length), 0, { ...h.card, pulse: undefined, moved: h.to });
    return { id, cards, total: counts?.[id] ?? 0, collapsed: collapsed[id], excluded: askFor(filter, id) === null || undefined };
  });
  const shownCards = statusOrder.reduce((n, c) => n + shown.cards[c].filter((x) => !left.includes(x.id)).length, 0);
  const totalCards = statusOrder.reduce((n, c) => n + (counts?.[c] ?? 0), 0);
  const selectedId = p.url.selected === null ? null : (statusOrder.flatMap((c) => shown.cards[c]).find((x) => x.code === p.url.selected)?.id ?? null);

  const canDrop = (card: BoardCardData, to: DisplayStatus): true | string => {
    if (lock.locked) return lock.locked;
    const c = find(card.id);
    if (!c) return true;
    const check = canMove(movable(c), to);
    if (check.ok !== false) return true;
    return check.reason === "same" ? t("tasksBoard.same") : t(moveMessage[check.reason]);
  };

  const settle = (id: string): number | undefined => {
    const cur = latest.current;
    const out = placeIn([{ id, matches: true }], loadedOf(cur.read), cur.shown.cards, cur.holes, cur.left);
    setHoles(out.holes);
    setLeft(out.left);
    return out.revisions[id];
  };

  const onMove = async (card: BoardCardData, to: DisplayStatus) => {
    const c = find(card.id);
    if (!c) return;
    moving.current.add(c.id);
    let result: Awaited<ReturnType<typeof change>>;
    try {
      result = await change({ id: c.id, code: c.code, revision: c.revision, status: c.status, stored: c.stored, isBlocked: c.isBlocked }, to);
      if (result === "done") {
        setNotes(({ [c.id]: _gone, ...rest }) => rest);
        settle(c.id);
        void recount();
      }
    } finally {
      moving.current.delete(c.id);
    }
    if (typeof result === "object") {
      try {
        await fresh([c.id]);
        const revision = settle(c.id);
        if (revision !== undefined) setNotes((was) => ({ ...was, [c.id]: revision }));
        void recount();
      } catch (e) {
        setFailed(e instanceof Error ? e.message : String(e));
      }
    }
  };

  const onMore = async (col: DisplayStatus) => {
    const cur = latest.current;
    const after = cur.shown.more[col];
    const colRead = cur.read?.cols[col];
    if (after === null || !colRead?.ref || paging.current.has(col)) return;
    paging.current.add(col);
    const gen = generation.current;
    try {
      await reading(() => readPages(col, colRead.filter, after, cur.shown.cards[col].length));
      const out = await catchUp(
        gen,
        () => loadedOf(latest.current.read),
        () => latest.current.shown.cards,
        { holes: latest.current.holes, left: latest.current.left },
      );
      if (gen === generation.current) {
        setHoles(out.holes);
        setLeft(out.left);
      }
    } catch (e) {
      setFailed(e instanceof Error ? e.message : String(e));
    } finally {
      paging.current.delete(col);
    }
  };

  /** A closed column's cards are not kept: they would be old when it opens again. */
  const onCollapse = (col: DisplayStatus, shut: boolean) => {
    const cur = latest.current;
    if (shut) {
      setCollapsed((was) => ({ ...was, [col]: true }));
      retained.current.get(col)?.dispose();
      retained.current.delete(col);
      setState((was) => (was && was.key === cur.filterKey ? { ...was, cols: Object.fromEntries(Object.entries(was.cols).filter(([c]) => c !== col)) } : was));
      setHoles((was) => was.filter((h) => h.col !== col));
      return;
    }
    if (cur.read === null) {
      setCollapsed((was) => ({ ...was, [col]: false }));
      void refresh({ ...cur.collapsed, [col]: false });
      return;
    }
    const gen = generation.current;
    void (async () => {
      try {
        const { read: r, dispose } = await reading(() => readColumn(cur.filter, col));
        if (gen !== generation.current) return dispose();
        const out = await catchUp(
          gen,
          () => [...loadedOf(latest.current.read).filter((l) => l.col !== col), { col, filter: r.filter }],
          () => ({ ...latest.current.shown.cards, [col]: r.ref ? peek(env, col, r.ref).cards : [] }),
          { holes: latest.current.holes.filter((h) => h.col !== col), left: latest.current.left },
        );
        if (gen !== generation.current) return dispose();
        retained.current.get(col)?.dispose();
        retained.current.set(col, { dispose });
        setCollapsed((was) => ({ ...was, [col]: false }));
        setState((was) => (was && was.key === cur.filterKey ? { ...was, cols: { ...was.cols, [col]: r } } : was));
        setHoles(out.holes);
        setLeft(out.left);
      } catch (e) {
        if (gen === generation.current) setFailed(e instanceof Error ? e.message : String(e));
      }
    })();
  };

  const noteFor = (id: string): ReactNode => {
    const c = find(id);
    if (!c) return null;
    const changed = notes[id] !== undefined && notes[id] === c.revision;
    const out = left.includes(id);
    if (!changed && !out) return null;
    return (
      <>
        {changed && <InlineStatus tone="warning">{t("tasksBoard.changed", { code: c.code })}</InlineStatus>}
        {out && <InlineStatus>{t("tasksBoard.left")}</InlineStatus>}
      </>
    );
  };

  return (
    <div className="flex h-full min-h-0 flex-col gap-2">
      <FilterBar url={p.url} filter={filter} setUrl={p.setUrl} options={noOptions} scopeName={p.scopeName} start={p.viewSwitch} />
      {failed !== null && (
        <div className="ah-inspector__section">
          <InlineStatus tone="error">{t("tasksBoard.failed", { reason: failed })}</InlineStatus>
          <Button onClick={() => void refresh()}>{t("common.retry")}</Button>
        </div>
      )}
      {failed === null && read === null && <InlineStatus busy>{t("tasksBoard.loading")}</InlineStatus>}
      <div className="min-h-0 flex-1">
        {/* A head of 0 before the answer would be a number the hub never gave. */}
        {read !== null && (
          <Board
            label={t("tasksBoard.label")}
            layoutKey="tasks.board"
            columns={columns}
            selectedId={selectedId}
            active={p.active}
            onSelect={(id) => {
              const c = find(id);
              if (c) latest.current.setUrl({ ...latest.current.url, selected: c.code }, true);
            }}
            onOpen={(id) => {
              const c = find(id);
              if (c) openTask(c.code);
            }}
            canDrop={canDrop}
            onMove={(card, to) => void onMove(card, to)}
            onCollapse={onCollapse}
            onMore={(col) => void onMore(col)}
            noteFor={noteFor}
          />
        )}
      </div>
      {read !== null && (
        <footer className="ah-island__footer">
          <FooterLine
            text={footerText({ shown: shownCards, total: totalCards, scope: p.scopeName, more: shownCards < totalCards, filters: activeFields(filter).length })}
            hints={[
              { keys: "\u2190 \u2191 \u2193 \u2192", label: t("tasksCore.hint.move") },
              { keys: "Enter", label: t("tasksCore.hint.open") },
              ...(lock.locked === null ? [{ keys: "Ctrl Shift \u2190 \u2192", label: t("tasksCore.hint.changeStatus") }] : []),
              { keys: "B", label: t("tasksCore.hint.list") },
            ]}
          />
        </footer>
      )}
    </div>
  );
}

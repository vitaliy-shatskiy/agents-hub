import { Suspense, startTransition, useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { commitLocalUpdate, graphql, readInlineData, useLazyLoadQuery, usePaginationFragment, useRelayEnvironment } from "react-relay";
import { ConnectionHandler, type IEnvironment } from "relay-runtime";
import { toFactFilterInput } from "@agentshub/core/facts/filter";
import { factsFooter } from "@agentshub/core/facts/footer";
import { appendFactsPage, mergeChangedFacts, shownFactsCount, type ChangedFact, type FactListOrder, type FactOrderKey, type FactsListState, type LiveFactRow } from "@agentshub/core/facts/live";
import { factColumnsFitOrder, groupOrder, type FactGroup, type Freshness as FreshnessValue } from "@agentshub/core/facts/vocab";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { ListBoundary } from "../tasks/ListBoundary";
import { commit, reasonOf } from "../tasks/BulkBar";
import { Attempt } from "../tasks/card/attempt";
import { useWriteLock } from "../shell/readOnly";
import { Badge, Chip } from "../ui/Chip";
import { ContextMenu, type MenuSpec } from "../ui/ContextMenu";
import { DataTable, type Column } from "../ui/DataTable";
import { Prose } from "../ui/FieldSlot";
import { Freshness } from "../ui/Freshness";
import { FooterLine } from "../ui/ShortcutHints";
import { ProjectBadge, WorkMarker } from "../ui/ProjectBadge";
import { Skeleton } from "../ui/Skeleton";
import { Icon, InlineStatus, type Tone } from "../ui/ui";
import { pressedKey } from "../ui/shortcut";
import { FactFilterBar, type FactChipCounts } from "./FactFilterBar";
import type { FactsPaneProps } from "./FactsScreen";
import { useStore } from "../state";
import { cardLabels, openCard, openFact } from "./tabs";
import type { FactFilterInput, FactListQuery } from "./__generated__/FactListQuery.graphql";
import type { FactList_facts$data, FactList_facts$key } from "./__generated__/FactList_facts.graphql";
import type { FactList_row$key } from "./__generated__/FactList_row.graphql";
import type { FactListCheckMutation } from "./__generated__/FactListCheckMutation.graphql";
import type { FactListPaginationQuery } from "./__generated__/FactListPaginationQuery.graphql";
import type { FactListVerifyMutation } from "./__generated__/FactListVerifyMutation.graphql";

export interface FactRow {
  id: string;
  displayId: string;
  type: string;
  kind: string | null;
  text: string;
  orgName: string;
  work: boolean;
  project: { key: string; name: string; colourSlot: number | null; work: boolean; confirmed: boolean } | null;
  source: { kind: string; ref: string | null };
  verifiedAt: string | null;
  state: FreshnessValue;
  staleReasons: string[];
  needsCheck: boolean;
  checkId: string | null;
  owner: "none" | "file" | "hub";
  fileOwnedPath: string | null;
  cardCount: number;
  revision: number;
  card: { id: string; slug: string } | null;
  conflict: boolean;
  group: FactGroup;
  orderKey: FactOrderKey;
}

/** The inspector's fields plus `conflict`, so a live answer changes a row in place. `cards(first: 5)` matches the
 * inspector's argument, so both read one record. */
const rowFragment = graphql`
  fragment FactList_row on Fact @inline {
    id
    displayId
    type
    kind
    text
    orgName
    work
    project {
      key
      name
      colourSlot
      work
      confirmed
    }
    source {
      kind
      ref
    }
    verifiedAt
    freshness
    staleReasons
    needsCheck
    checkId
    owner
    fileOwnedPath
    cardCount
    revision
    cards(first: 5) {
      id
      slug
    }
    conflict {
      id
    }
  }
`;

const listQuery = graphql`
  query FactListQuery($filter: FactFilterInput!, $orderBy: FactOrder!) {
    ...FactList_facts @arguments(filter: $filter, orderBy: $orderBy)
  }
`;

const listFragment = graphql`
  fragment FactList_facts on Query
  @refetchable(queryName: "FactListPaginationQuery")
  @argumentDefinitions(filter: { type: "FactFilterInput!" }, orderBy: { type: "FactOrder!" }, first: { type: "Int", defaultValue: 100 }, after: { type: "String" }) {
    factCounts(filter: $filter) {
      total
      byGroup {
        group
        count
      }
      stale
      needsCheck
      conflicts
      fileOwned
      personalShown
      retired
    }
    facts(filter: $filter, orderBy: $orderBy, first: $first, after: $after) @connection(key: "FactList_facts", filters: ["filter", "orderBy"]) {
      edges {
        group
        orderKey {
          stale
          updatedAt
          rowId
          ordinal
        }
        node {
          id
          ...FactList_row
        }
      }
    }
  }
`;

/* Both mutations answer in the fact's own scope, so only fields that read the same in every scope are selected;
   the list reads the rest in its scope. */
const verifyMutation = graphql`
  mutation FactListVerifyMutation($id: ID!) {
    markFactVerified(id: $id) {
      id
      revision
      verifiedAt
      freshness
      staleReasons
      checkId
    }
  }
`;

const checkMutation = graphql`
  mutation FactListCheckMutation($id: ID!) {
    runFactCheck(id: $id) {
      holds
      detail
      fact {
        id
        revision
        verifiedAt
        freshness
        staleReasons
        checkId
      }
    }
  }
`;

export const textMin = 300;
/** At 1920 px every default column fits beside a Text column of at least 300 px. */
export const columnWidths = { state: 96, type: 104, card: 196, project: 128, source: 184, verified: 164 } as const;

const lower = <T extends string>(v: string): T => v.toLowerCase() as T;

function readRow(ref: FactList_row$key, group: FactGroup, orderKey: FactOrderKey): FactRow {
  const d = readInlineData(rowFragment, ref);
  const card = d.cards?.[0];
  return {
    id: d.id,
    displayId: d.displayId,
    type: lower(d.type),
    kind: d.kind ?? null,
    text: d.text,
    orgName: d.orgName,
    work: d.work,
    project: d.project ? { key: d.project.key, name: d.project.name, colourSlot: d.project.colourSlot ?? null, work: d.project.work, confirmed: d.project.confirmed } : null,
    source: { kind: d.source.kind, ref: d.source.ref ?? null },
    verifiedAt: d.verifiedAt ?? null,
    state: lower<FreshnessValue>(d.freshness),
    staleReasons: [...(d.staleReasons ?? [])],
    needsCheck: d.needsCheck,
    checkId: d.checkId ?? null,
    owner: lower(d.owner),
    fileOwnedPath: d.fileOwnedPath ?? null,
    cardCount: d.cardCount,
    revision: Number(d.revision),
    card: card ? { id: card.id, slug: card.slug } : null,
    conflict: d.conflict != null,
    group,
    orderKey,
  };
}

export interface ListVars {
  filter: FactFilterInput;
  orderBy: "STALE_FIRST" | "CARD_ORDER";
}

/** Applies a live merge to the page's connection, writing only the difference so a page that arrived since the
 * last render stays. Exported for its test. */
export function syncRows(env: IEnvironment, vars: ListVars, removed: string[], order: LiveFactRow[]) {
  commitLocalUpdate(env, (store) => {
    const conn = ConnectionHandler.getConnection(store.getRoot(), "FactList_facts", { filter: vars.filter, orderBy: vars.orderBy });
    if (!conn) return;
    const gone = new Set(removed);
    const idOf = (e: { getLinkedRecord: (n: string) => { getDataID: () => string } | null | undefined } | null | undefined) => e?.getLinkedRecord("node")?.getDataID();
    const edges = [...(conn.getLinkedRecords("edges") ?? [])].filter((e) => !gone.has(idOf(e) ?? ""));
    const indexOf = (id: string) => edges.findIndex((e) => idOf(e) === id);
    order.forEach((r, i) => {
      if (indexOf(r.id) >= 0) return;
      const node = store.get(r.id);
      if (!node) return;
      const edge = ConnectionHandler.createEdge(store, conn, node, "FactEdge");
      edge.setValue(`live:${r.id}`, "cursor");
      edge.setValue(r.group.toUpperCase(), "group");
      const key = store.create(`client:factOrderKey:${r.id}`, "FactOrderKey");
      key.setValue(r.orderKey.stale, "stale");
      key.setValue(r.orderKey.updatedAt, "updatedAt");
      key.setValue(r.orderKey.rowId, "rowId");
      key.setValue(r.orderKey.ordinal, "ordinal");
      edge.setLinkedRecord(key, "orderKey");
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
  pending: Map<string, LiveFactRow>;
  successors: Map<string, string>;
  /** A `#n` suffix restarts a running pulse. */
  pulse: Record<string, string>;
}
const emptyView: ViewState = { left: [], pending: new Map(), successors: new Map(), pulse: {} };

interface RowNote {
  tone: Tone;
  busy?: boolean;
  text: string;
}

const editable = (el: EventTarget | null) =>
  // A focused filter chip (the toolbar) is not the list.
  el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu'],[role='toolbar']") !== null);
const modifierKeys = new Set(["Shift", "Control", "Alt", "Meta"]);

const upper = (g: FactGroup) => g.toUpperCase() as "OWN" | "ORGANISATION" | "PERSONAL" | "EVERYWHERE";

function Body({ pane, vars, order, onCounts }: { pane: FactsPaneProps; vars: ListVars; order: FactListOrder; onCounts: (c: FactChipCounts) => void }) {
  const { url, setUrl, scopeName, live, active } = pane;
  const env = useRelayEnvironment();
  const attempt = useContext(Attempt);
  const data = useLazyLoadQuery<FactListQuery>(listQuery, vars, attempt === 0 ? { fetchPolicy: "store-and-network" } : { fetchPolicy: "network-only", fetchKey: attempt });
  const { data: page, loadNext, hasNext, isLoadingNext, refetch } = usePaginationFragment<FactListPaginationQuery, FactList_facts$key>(listFragment, data);

  // A changed row keeps the group and key it was placed by.
  const placed = useRef(new Map<string, { group: FactGroup; orderKey: FactOrderKey }>());
  const rows = useMemo(
    () =>
      (page.facts?.edges ?? []).flatMap((e) => {
        if (!e?.node) return [];
        const first = placed.current.get(e.node.id);
        const group = first?.group ?? lower<FactGroup>(e.group);
        const orderKey = first?.orderKey ?? { stale: e.orderKey.stale, updatedAt: e.orderKey.updatedAt, rowId: e.orderKey.rowId, ordinal: e.orderKey.ordinal };
        if (!first) placed.current.set(e.node.id, { group, orderKey });
        return [readRow(e.node, group, orderKey)];
      }),
    [page],
  );
  const byId = useMemo(() => new Map(rows.map((r) => [r.id, r])), [rows]);

  const [view, setView] = useState<ViewState>(emptyView);
  const viewRef = useRef(view);
  viewRef.current = view;
  const pulseSeq = useRef(0);

  const liveState = (rs: FactRow[], v: ViewState, more: boolean): FactsListState =>
    appendFactsPage(
      { rows: [], endReached: false, pulsed: new Set(), left: new Set(v.left), pending: v.pending, newCount: v.pending.size, successors: v.successors },
      rs.map((r) => ({ id: r.id, group: r.group, orderKey: r.orderKey })),
      !more,
    );
  const state = liveState(rows, view, hasNext);
  const shown = shownFactsCount(state, "own");
  const pending = state.newCount;

  // Relay hands `factCounts` as undefined while the store holds the rows but not it (a partial read); the chips keep
  // the last counts until it arrives.
  const counts: FactList_facts$data["factCounts"] | undefined = page.factCounts;
  useEffect(() => {
    if (!counts) return;
    onCounts({ stale: counts.stale, needsCheck: counts.needsCheck, conflicts: counts.conflicts, fileOwned: counts.fileOwned, personalShown: counts.personalShown, retired: counts.retired });
  }, [counts?.stale, counts?.needsCheck, counts?.conflicts, counts?.fileOwned, counts?.personalShown, counts?.retired]);

  const [notes, setNotes] = useState<Record<string, RowNote>>({});
  const setNote = (id: string, note: RowNote | null) =>
    setNotes((n) => {
      const next = { ...n };
      if (note) next[id] = note;
      else delete next[id];
      return next;
    });
  const [menu, setMenu] = useState<{ row: FactRow; x: number; y: number } | null>(null);

  const wrapRef = useRef<HTMLDivElement>(null);
  const pointerOver = useRef(false);
  const scroller = () => wrapRef.current?.querySelector<HTMLElement>(".ah-table-wrap") ?? null;
  const latest = useRef({ rows, hasNext, order });
  latest.current = { rows, hasNext, order };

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

  // `matches` is judged against the filter of the request that hands the facts over.
  useEffect(
    () =>
      live.on((changed: ChangedFact[]) => {
        const cur = latest.current;
        const before = viewRef.current;
        const start: FactsListState = {
          rows: cur.rows.map((r) => ({ id: r.id, group: placed.current.get(r.id)?.group ?? r.group, orderKey: placed.current.get(r.id)?.orderKey ?? r.orderKey })),
          endReached: !cur.hasNext,
          pulsed: new Set(),
          left: new Set(before.left),
          pending: before.pending,
          newCount: before.pending.size,
          successors: before.successors,
        };
        const atTop = (scroller()?.scrollTop ?? 0) <= 0 && !pointerOver.current;
        const next = mergeChangedFacts(start, changed, { order: cur.order, atTop });
        const had = new Set(cur.rows.map((r) => r.id));
        const nowIds = new Set(next.rows.map((r) => r.id));
        const removed = [...had].filter((id) => !nowIds.has(id));
        const added = next.rows.filter((r) => !had.has(r.id));
        // A change never moves a loaded row; a new row is placed by what the change reports.
        for (const r of next.rows) if (!placed.current.has(r.id)) placed.current.set(r.id, { group: r.group, orderKey: r.orderKey });
        if (removed.length > 0 || added.length > 0) syncRows(env, vars, removed, next.rows);
        const seq = ++pulseSeq.current;
        const pulse = { ...before.pulse };
        for (const id of next.pulsed) pulse[id] = `pulse#${seq}`;
        setView({ left: [...next.left], pending: next.pending, successors: next.successors, pulse });
      }),
    [live, env, vars],
  );
  useEffect(() => live.onRefetch(() => reload(() => setView(emptyView))), [live, reload]);

  const showNew = () => {
    const ids = [...viewRef.current.pending.keys()].filter((id) => !byId.has(id));
    const el = scroller();
    if (el) el.scrollTop = 0;
    reload(() => {
      const seq = ++pulseSeq.current;
      setView((v) => ({ ...emptyView, pulse: { ...v.pulse, ...Object.fromEntries(ids.map((id) => [id, `pulse#${seq}`])) } }));
    });
  };

  const verify = async (row: FactRow) => {
    if (row.state === "retired") return;
    // Optimistic: Relay restores the old row on an error.
    try {
      await commit<FactListVerifyMutation>(env, verifyMutation, { id: row.id }, { markFactVerified: { id: row.id, revision: row.revision, verifiedAt: new Date().toISOString(), freshness: "FRESH", staleReasons: [], checkId: row.checkId } });
    } catch (e) {
      setNote(row.id, { tone: "error", text: reasonOf(e) });
    }
  };
  const runCheck = async (row: FactRow) => {
    if (!row.checkId) return;
    setNote(row.id, { tone: "neutral", busy: true, text: t("facts.list.note.running") });
    try {
      const r = await commit<FactListCheckMutation>(env, checkMutation, { id: row.id });
      setNote(row.id, r.runFactCheck.holds ? { tone: "success", text: t("facts.list.note.holds") } : { tone: "warning", text: r.runFactCheck.detail });
    } catch (e) {
      setNote(row.id, { tone: "error", text: reasonOf(e) });
    }
  };

  const selectedId = rows.find((r) => r.displayId === url.selected)?.id ?? null;
  // M marks the selected row verified, C runs its check. In a read-only session either key gives one info toast and
  // sends nothing.
  const keyLock = useWriteLock();
  const keyLocked = useRef(keyLock);
  keyLocked.current = keyLock;
  useEffect(() => {
    if (!active) return;
    const onKey = (e: KeyboardEvent) => {
      if (modifierKeys.has(e.key)) return;
      setNotes((n) => (Object.keys(n).length === 0 ? n : {}));
      const k = pressedKey(e, ["m", "c"]);
      if (k === null || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || e.defaultPrevented || editable(e.target)) return;
      const row = selectedId === null ? undefined : byId.get(selectedId);
      if (!row) return;
      if (keyLocked.current.locked) return keyLocked.current.tried();
      if (k === "m") void verify(row);
      else void runCheck(row);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  });

  const columns = useMemo<Column<FactRow>[]>(() => {
    const w = columnWidths;
    const chips = { minWidth: 48, maxWidth: 320 };
    const dates = { minWidth: 96, maxWidth: 240 };
    return [
      {
        key: "state",
        label: t("facts.list.col.state"),
        width: w.state,
        ...chips,
        locked: true,
        render: (r) => {
          const n = notes[r.id];
          return (
            <span className="ah-facts__stack">
              <Freshness state={r.state} quiet={r.state === "fresh"} title={r.staleReasons.join("\n") || undefined} />
              {r.conflict && (
                <Chip tone="warning" icon={false} title={t("facts.list.conflictTitle")}>
                  {t("facts.list.conflict")}
                </Chip>
              )}
              {n && (
                <span className="ah-facts__note" title={n.text}>
                  <InlineStatus tone={n.tone} busy={n.busy}>
                    {n.text}
                  </InlineStatus>
                </span>
              )}
            </span>
          );
        },
      },
      // React text, never HTML.
      { key: "text", label: t("facts.list.col.text"), grow: true, wrap: true, locked: true, render: (r) => <Prose inline text={r.text} className={r.state === "retired" ? "ah-secondary" : undefined} /> },
      {
        key: "type",
        label: t("facts.list.col.type"),
        width: w.type,
        ...chips,
        render: (r) => (
          <span className="ah-facts__stack">
            <Chip variant="tag">{r.type}</Chip>
            {r.kind && <span className="ah-facts__sub">{r.kind}</span>}
          </span>
        ),
      },
      {
        key: "card",
        label: t("facts.list.col.card"),
        width: w.card,
        ...dates,
        render: (r) =>
          r.card ? (
            <span className="ah-facts__stack">
              <span className="ah-facts__card">
                {r.owner === "file" && (
                  <span className="ah-facts__lock text-text-secondary" title={t("facts.list.lockTitle", { path: r.fileOwnedPath ?? r.card.slug })}>
                    <Icon name="lock" size={12} label={t("facts.list.lockLabel")} />
                  </span>
                )}
                <span className="ah-mono truncate">{r.card.slug}</span>
              </span>
              {r.cardCount > 1 && <span className="ah-facts__sub">{t("facts.list.moreCards", { n: r.cardCount - 1 })}</span>}
            </span>
          ) : (
            <span className="ah-secondary">{t("facts.list.noCard")}</span>
          ),
      },
      {
        key: "project",
        label: t("facts.list.col.project"),
        width: w.project,
        ...chips,
        render: (r) =>
          r.group === "personal" ? (
            <Chip icon="user" title={t("facts.list.personalTitle")}>
              {t("facts.list.personal")}
            </Chip>
          ) : r.project ? (
            <span className="ah-facts__stack">
              <ProjectBadge color={r.project.confirmed ? r.project.colourSlot : null} name={r.project.name} unconfirmed={!r.project.confirmed} />
              {r.project.work && <WorkMarker />}
            </span>
          ) : r.group === "organisation" || r.work ? (
            <span className="ah-facts__stack">
              <span className="ah-facts__card">
                <Icon name="group" size={12} />
                <span className="truncate">{r.orgName}</span>
              </span>
              <WorkMarker />
            </span>
          ) : (
            <span className="ah-secondary">{t("facts.list.everywhere")}</span>
          ),
      },
      { key: "source", label: t("facts.list.col.source"), kind: "mono", width: w.source, minWidth: 96, maxWidth: 480, defaultHidden: true, title: t("facts.list.col.sourceTip"), render: (r) => r.source.ref ?? r.source.kind },
      {
        key: "verified",
        label: t("facts.list.col.verified"),
        width: w.verified,
        ...dates,
        render: (r) =>
          r.verifiedAt ? (
            <span className="ah-facts__card ah-mono">
              {r.needsCheck && <Icon name="time" size={12} />}
              {formatDateTime(new Date(r.verifiedAt))}
            </span>
          ) : (
            <span className="ah-facts__card ah-secondary">
              <Icon name="time" size={12} />
              {t("facts.list.never")}
            </span>
          ),
      },
    ];
  }, [notes]);

  const lock = useWriteLock();
  const menuItems = (row: FactRow): MenuSpec[] => [
    { id: "open", label: t("facts.list.menu.open"), icon: "new-window" },
    { id: "file", label: t("facts.list.menu.file"), icon: "article", disabled: row.card === null },
    { id: "verify", label: t("facts.list.menu.verify"), icon: "checkmark", disabled: row.state === "retired" || lock.locked !== null },
    { id: "check", label: t("facts.list.menu.check"), disabled: !row.checkId || lock.locked !== null },
    { id: "copy", label: t("facts.list.menu.copy"), icon: "copy" },
  ];
  const onMenu = (row: FactRow, id: string) => {
    if (id === "open") openFact(row.displayId, true);
    else if (id === "file" && row.card) openCard(row.card.id, "file", true);
    else if (id === "verify") void verify(row);
    else if (id === "check") void runCheck(row);
    else if (id === "copy") void navigator.clipboard?.writeText(row.displayId);
  };

  const byGroup = Object.fromEntries(groupOrder.map((g) => [g, counts ? (counts.byGroup.find((x) => x.group === upper(g))?.count ?? 0) : rows.filter((r) => r.group === g).length])) as Record<FactGroup, number>;
  const present = groupOrder.filter((g) => rows.some((r) => r.group === g));
  const grouped = present.some((g) => g !== "own");
  const titleOf = (g: FactGroup) =>
    g === "own" ? scopeName : g === "organisation" ? t("facts.list.group.organisation", { name: rows.find((r) => r.group === g)?.orgName ?? "" }) : g === "personal" ? t("facts.list.group.personal") : t("facts.frame.everywhere");
  const groups = grouped
    ? present.map((g) => {
        const rs = rows.filter((r) => r.group === g);
        return { id: g, title: titleOf(g), count: byGroup[g], rows: rs };
      })
    : undefined;

  const hints = [{ keys: "Enter", label: t("facts.list.hint.open") }, ...(lock.locked === null ? [{ keys: "M", label: t("facts.list.hint.verify") }] : [])];
  // Without counts the footer names the loaded rows only, never an invented total.
  const footerText = counts ? factsFooter({ shown, byGroup, scope: scopeName, more: hasNext }) : [t("facts.footer.all", { n: rows.length }), scopeName, ...(hasNext ? [t("facts.footer.more")] : [])].join(t("facts.footer.join"));
  const footer = <FooterLine text={footerText} hints={hints} />;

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
      {pending > 0 && (
        <button type="button" aria-label={pending === 1 ? t("facts.list.newPillOne") : t("facts.list.newPillMany", { n: pending })} onClick={showNew}>
          <Badge variant="new">{t("facts.list.newPill", { n: pending })}</Badge>
        </button>
      )}
      <DataTable<FactRow>
        label={t("facts.list.label")}
        lines={2}
        columns={columns}
        rows={groups ? undefined : rows}
        groups={groups}
        rowKey={(r) => r.id}
        selectedId={selectedId}
        onSelect={(id) => {
          const code = byId.get(id)?.displayId ?? null;
          if (code !== url.selected) setUrl({ ...url, selected: code }, true);
        }}
        onOpen={(r) => openFact(r.displayId)}
        active={active}
        fixed
        fit={{ order: [...factColumnsFitOrder], min: textMin }}
        layoutKey="facts.list"
        openButton
        openLabel={(r) => r.displayId}
        pulse={view.pulse}
        outOfFilter={view.left}
        outNote={(r) => t("facts.list.outNote", { id: r.displayId })}
        onEndReached={() => {
          if (hasNext && !isLoadingNext) loadNext(100);
        }}
        onContextMenu={(row, at) => setMenu({ row, x: at.x, y: at.y })}
        footer={footer}
      />
      {menu && <ContextMenu x={menu.x} y={menu.y} label={t("facts.list.menu.label")} items={menuItems(menu.row)} onSelect={(e) => onMenu(menu.row, e.id)} onClose={() => setMenu(null)} />}
    </div>
  );
}

const sameCounts = (a: FactChipCounts | null, b: FactChipCounts) => a !== null && (Object.keys(b) as (keyof FactChipCounts)[]).every((k) => a[k] === b[k]);

export function FactList(pane: FactsPaneProps) {
  const { url, filter, setUrl } = pane;
  const workMode = pane.workMode ?? false;
  const input = toFactFilterInput(filter) as unknown as FactFilterInput;
  const order: FactListOrder = filter.card ? "card-order" : "stale-first";
  const inputKey = JSON.stringify(input);
  const vars = useMemo<ListVars>(() => ({ filter: input, orderBy: order === "card-order" ? "CARD_ORDER" : "STALE_FIRST" }), [inputKey, order]);
  const [counts, setCounts] = useState<FactChipCounts | null>(null);
  const onCounts = useCallback((c: FactChipCounts) => setCounts((old) => (sameCounts(old, c) ? old : c)), []);

  const bodyKey = JSON.stringify(vars);
  const labels = useStore(cardLabels);
  const inName = filter.card ? (labels[filter.card] ?? filter.card) : pane.scopeName;
  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <FactFilterBar url={url} filter={filter} setUrl={setUrl} counts={counts} workMode={workMode} scopeName={inName} inCard={pane.inCard} />
      <ListBoundary resetKey={bodyKey} name="FactList" failed={t("facts.list.loadFailed")}>
        <Suspense fallback={<Skeleton variant="table" label={t("facts.list.loading")} />}>
          <Body key={bodyKey} pane={pane} vars={vars} order={order} onCounts={onCounts} />
        </Suspense>
      </ListBoundary>
    </div>
  );
}

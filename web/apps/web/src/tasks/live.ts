import { useEffect, useRef } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { toFilterInput, type OrgScope, type SavedViewId, type TaskFilter } from "@agentshub/core/tasks/filter";
import type { Changed } from "@agentshub/core/tasks/live";
import { fromGql, statusOrder, type DisplayStatus, type Priority } from "@agentshub/core/tasks/vocab";
import { HttpError } from "@agentshub/core/relay/environment";
import { session, signInStamp } from "../state";
import { changeBus } from "../shell/changeBus";
import type { ChangeEvent } from "../shell/changes";
import { scopeKey, waitingNow } from "../shell/WaitingCounter";
import type { LiveTasksQuery, LiveTasksQuery$data } from "./__generated__/LiveTasksQuery.graphql";

/** From the same request as the rows. */
export interface LiveCounts {
  total: number;
  byStatus: Record<DisplayStatus, number>;
  byBoardColumn: Record<DisplayStatus, number>;
  views: Record<SavedViewId, number>;
  waiting: number;
}

export type PulseKind = "pulse" | "trace";

/** The task itself, its notes, labels and links. */
export const liveEntities: ReadonlySet<string> = new Set(["task", "note", "task-label", "link"]);

export const liveBatchMs = 250;

/** More rows than this changing in one second get the edge only, no fill (D188). */
export const pulseCap = 10;

const savedViews: readonly SavedViewId[] = ["waiting", "ready", "in-progress", "blocked", "by-agent", "recent"];

const liveQuery = graphql`
  query LiveTasksQuery($afterSeq: Long!, $untilSeq: Long!, $filter: TaskFilterInput!, $projects: [String!], $org: OrgScope!) {
    changedTasks(afterSeq: $afterSeq, untilSeq: $untilSeq, filter: $filter) {
      untilSeq
      truncated
      tasks {
        matches
        task {
          ...TaskBoardCard
          ...TaskList_row
          id
          rowId
          displayId
          type
          title
          status
          storedStatus
          isBlocked
          priority
          size
          hours
          labels
          waitingForOwner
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
      }
    }
    taskCounts(filter: $filter) {
      total
      byStatus {
        status
        count
      }
      byBoardColumn {
        status
        count
      }
    }
    viewCounts(projects: $projects, org: $org) {
      view
      count
    }
    waitingForMe(projects: $projects, org: $org, first: 1) {
      totalCount
    }
  }
`;

const zeroStatuses = () => Object.fromEntries(statusOrder.map((s) => [s, 0])) as Record<DisplayStatus, number>;

function byStatus(rows: readonly { status: string; count: number }[]): Record<DisplayStatus, number> {
  const out = zeroStatuses();
  for (const r of rows) out[fromGql(r.status)] = r.count;
  return out;
}

export function viewRecord(rows: readonly { view: string; count: number }[]): Record<SavedViewId, number> {
  const out = Object.fromEntries(savedViews.map((v) => [v, 0])) as Record<SavedViewId, number>;
  for (const r of rows) if ((savedViews as readonly string[]).includes(r.view)) out[r.view as SavedViewId] = r.count;
  return out;
}

const numberOf = (displayId: string) => Number(displayId.slice(displayId.lastIndexOf("-") + 1)) || 0;

function toChanged(d: LiveTasksQuery$data): Changed[] {
  return d.changedTasks.tasks.map(({ task, matches }) => ({
    id: task.id,
    matches,
    sort: { projectKey: task.project.key, number: numberOf(task.displayId), priority: task.priority as Priority, updatedAt: task.updatedAt, createdAt: task.createdAt, rowId: task.rowId },
  }));
}

function toCounts(d: LiveTasksQuery$data): LiveCounts {
  return {
    total: d.taskCounts.total,
    byStatus: byStatus(d.taskCounts.byStatus),
    byBoardColumn: byStatus(d.taskCounts.byBoardColumn),
    views: viewRecord(d.viewCounts),
    waiting: d.waitingForMe.totalCount,
  };
}

/** Up to `pulseCap` rows of one second pulse; above it every row of that second, earlier ones included, gets the
 * edge only (D188). `recent` is the previous result. */
export function pulseKinds(recent: readonly { id: string; at: number }[], ids: readonly string[], now: number) {
  const kept = recent.filter((r) => r.at > now - 1_000 && !ids.includes(r.id));
  const next = [...kept, ...ids.map((id) => ({ id, at: now }))];
  const over = new Set(next.map((r) => r.id)).size > pulseCap;
  const rows = over ? next.map((r) => r.id) : ids;
  return { kinds: Object.fromEntries(rows.map((id) => [id, over ? "trace" : "pulse"])) as Record<string, PulseKind>, recent: next };
}

export interface LiveBatch {
  changed: Changed[];
  counts: LiveCounts;
  pulse: Record<string, PulseKind>;
  /** A late listener's copy of the last answer (`LiveFeed.on`): no fill is drawn. */
  replay: boolean;
  at: number;
}

/** A replayed row keeps the edge only while the answer is younger than this. */
export const replayStripeMs = 60_000;

export function replayOf(b: LiveBatch, now: number): LiveBatch {
  const pulse = now - b.at < replayStripeMs ? (Object.fromEntries(Object.keys(b.pulse).map((id) => [id, "trace"])) as Record<string, PulseKind>) : {};
  return { ...b, pulse, replay: true };
}

export interface LiveOptions {
  filter: TaskFilter;
  scope: { projects: string[] | null; org: OrgScope };
  onChanged: (c: Changed[], counts: LiveCounts, pulse: Record<string, PulseKind>) => void;
  /** `truncated`: the hub capped a backlog. */
  onRefetch: () => void;
}

/** Each next retry waits twice as long, up to `retryMaxMs`. */
export const retryMs = 250;
export const retryMaxMs = 30_000;

/** What an answer is for: the filter and the scope. A request's live key adds the sign-in it went out under. */
export const liveKey = (filter: TaskFilter, scope: LiveOptions["scope"]) => JSON.stringify([toFilterInput(filter), scopeKey(scope)]);

/** Gathers row events for 250 ms, then sends one query for their Seq range. An answer whose key (sign-in, scope,
 * filter) is no longer current is asked again. A failed request keeps its range and retries, doubling up to 30 s;
 * a 401 pauses until sign-in. */
export function useLiveTasks(o: LiveOptions): void {
  const env = useRelayEnvironment();
  const latest = useRef(o);
  latest.current = o;

  useEffect(() => {
    let first: number | null = null;
    let last = 0;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let busy = false;
    let generation = 0;
    let unmounted = false;
    /** The sign-in a 401 came under; null = not paused. */
    let pausedAt: number | null = null;
    let failures = 0;
    /** The rows of the current second for the pulse cap (D188), per key. */
    let recent: { key: string; rows: { id: string; at: number }[] } = { key: "", rows: [] };

    const keep = (range: { afterSeq: number; untilSeq: number }) => {
      first = first === null ? range.afterSeq + 1 : Math.min(first, range.afterSeq + 1);
      last = Math.max(last, range.untilSeq);
    };

    const schedule = (ms = liveBatchMs) => {
      if (timer === undefined && !busy && first !== null && !unmounted && pausedAt === null) timer = setTimeout(flush, ms);
    };

    const flush = () => {
      timer = undefined;
      if (first === null || unmounted || pausedAt !== null) return;
      const range = { afterSeq: first - 1, untilSeq: last };
      first = null;
      busy = true;
      const gen = generation;
      const stamp = signInStamp();
      const { filter, scope } = latest.current;
      const key = liveKey(filter, scope);
      // A skipped backlog makes the answer moot: the refetch reads it.
      const moot = () => unmounted || gen !== generation;
      const sameKey = () => stamp === signInStamp() && liveKey(latest.current.filter, latest.current.scope) === key;
      fetchQuery<LiveTasksQuery>(
        env,
        liveQuery,
        { ...range, filter: toFilterInput(filter), projects: scope.projects && scope.projects.length > 0 ? scope.projects : null, org: scope.org.toUpperCase() as "ALL" },
        { fetchPolicy: "network-only" },
      )
        .toPromise()
        .then(
          (d) => {
            failures = 0;
            if (moot() || !d) return;
            if (!sameKey()) return keep(range);
            if (d.changedTasks.truncated) return latest.current.onRefetch();
            const counts = toCounts(d);
            waitingNow.set({ scope: scopeKey(scope), count: counts.waiting });
            const changed = toChanged(d);
            const p = pulseKinds(
              recent.key === key ? recent.rows : [],
              changed.map((c) => c.id),
              Date.now(),
            );
            recent = { key, rows: p.recent };
            latest.current.onChanged(changed, counts, p.kinds);
          },
          (e: unknown) => {
            if (moot()) return;
            keep(range);
            if (e instanceof HttpError && e.status === 401) {
              // Wait for the next sign-in, unless one came since this request went out.
              if (stamp === signInStamp()) pausedAt = stamp;
              return;
            }
            failures++;
          },
        )
        .finally(() => {
          busy = false;
          schedule(failures > 0 ? Math.min(retryMs * 2 ** (failures - 1), retryMaxMs) : liveBatchMs);
        });
    };

    // The banner's sign-in keeps the screen mounted: it resumes a paused hook with what it kept.
    const offSession = session.subscribe(() => {
      if (pausedAt === null || signInStamp() === pausedAt) return;
      pausedAt = null;
      failures = 0;
      schedule();
    });

    const off = changeBus.on((e: ChangeEvent) => {
      if (e.truncated) {
        generation++;
        first = null;
        clearTimeout(timer);
        timer = undefined;
        latest.current.onRefetch();
        return;
      }
      if (e.entity === null || !liveEntities.has(e.entity)) return;
      first = first === null ? e.seq : Math.min(first, e.seq);
      last = Math.max(last, e.seq);
      schedule();
    });

    return () => {
      unmounted = true;
      off();
      offSession();
      clearTimeout(timer);
    };
  }, [env]);
}

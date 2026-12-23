import { useEffect, useRef } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { toFactFilterInput, type FactsFilter } from "@agentshub/core/facts/filter";
import type { ChangedFact } from "@agentshub/core/facts/live";
import type { FactGroup } from "@agentshub/core/facts/vocab";
import { HttpError } from "@agentshub/core/relay/environment";
import { session, signInStamp } from "../state";
import { changeBus } from "../shell/changeBus";
import type { ChangeEvent } from "../shell/changes";
import { liveBatchMs, retryMaxMs, retryMs } from "../tasks/live";
import type { FactFilterInput, LiveFactsQuery, LiveFactsQuery$data } from "./__generated__/LiveFactsQuery.graphql";

/** The log rows that change a fact row or the tree's counts (a switched directory makes its facts hub-owned). */
export const factsLiveEntities: ReadonlySet<string> = new Set(["fact", "card-fact", "conflict", "memory-dir"]);

export const factsBatchMs = liveBatchMs;

const liveQuery = graphql`
  query LiveFactsQuery($afterSeq: Long!, $untilSeq: Long!, $filter: FactFilterInput!, $scope: FactScopeInput!) {
    changedFacts(afterSeq: $afterSeq, untilSeq: $untilSeq, filter: $filter) {
      untilSeq
      truncated
      facts {
        matches
        group
        orderKey {
          stale
          updatedAt
          rowId
          ordinal
        }
        fact {
          id
          supersededBy {
            id
          }
          ...FactInspector_fact
          # the list row's own fields beyond the inspector's (FactList_row): a new conflict shows its chip, a row
          # inserted live carries its revision
          revision
          conflict {
            id
          }
        }
      }
    }
    ...FactTree_data @arguments(scope: $scope, filter: $filter)
  }
`;

/** An answer for another key is asked again under the current filter. */
export const factsLiveKey = (filter: FactsFilter) => JSON.stringify(toFactFilterInput(filter));

function toChanged(d: LiveFactsQuery$data): ChangedFact[] {
  return d.changedFacts.facts.map((c) => ({
    id: c.fact.id,
    matches: c.matches,
    group: c.group.toLowerCase() as FactGroup,
    orderKey: { stale: c.orderKey.stale, updatedAt: c.orderKey.updatedAt, rowId: c.orderKey.rowId, ordinal: c.orderKey.ordinal },
    supersededBy: c.fact.supersededBy?.id ?? null,
  }));
}

export interface LiveFactsOptions {
  filter: FactsFilter;
  onChanged: (c: ChangedFact[]) => void;
  onRefetch: () => void;
  /** False while hidden: no request is sent. A change missed meanwhile calls `onRefetch` once shown again, unless
   * the filter changed since. Default true. */
  enabled?: boolean;
}

/** Gathers the fact events of 250 ms, then sends one `changedFacts` for their Seq range. A failed request keeps
 * its range and retries, doubling up to 30 s; a 401 pauses until sign-in. An answer for an old filter is dropped
 * and asked again. */
export function useLiveFacts(o: LiveFactsOptions): void {
  const env = useRelayEnvironment();
  const latest = useRef(o);
  latest.current = o;
  const missed = useRef(false);
  const enabled = o.enabled !== false;
  // The reader reads under a new filter by itself, so what was missed under the old one is not read twice (this
  // effect runs before the next).
  const filterKey = factsLiveKey(o.filter);
  useEffect(() => {
    missed.current = false;
  }, [filterKey]);
  useEffect(() => {
    if (!enabled || !missed.current) return;
    missed.current = false;
    latest.current.onRefetch();
  }, [enabled]);

  useEffect(() => {
    let first: number | null = null;
    let last = 0;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let busy = false;
    let generation = 0;
    let unmounted = false;
    let pausedAt: number | null = null;
    let failures = 0;

    const keep = (range: { afterSeq: number; untilSeq: number }) => {
      first = first === null ? range.afterSeq + 1 : Math.min(first, range.afterSeq + 1);
      last = Math.max(last, range.untilSeq);
    };

    const schedule = (ms = factsBatchMs) => {
      if (timer === undefined && !busy && first !== null && !unmounted && pausedAt === null) timer = setTimeout(flush, ms);
    };

    const flush = () => {
      timer = undefined;
      if (first === null || unmounted || pausedAt !== null) return;
      if (latest.current.enabled === false) {
        first = null;
        failures = 0;
        missed.current = true;
        return;
      }
      const range = { afterSeq: first - 1, untilSeq: last };
      first = null;
      busy = true;
      const gen = generation;
      const stamp = signInStamp();
      const filter = latest.current.filter;
      const key = factsLiveKey(filter);
      const input = toFactFilterInput(filter) as unknown as FactFilterInput;
      const moot = () => unmounted || gen !== generation;
      const sameKey = () => stamp === signInStamp() && factsLiveKey(latest.current.filter) === key;
      fetchQuery<LiveFactsQuery>(env, liveQuery, { ...range, filter: input, scope: input.scope }, { fetchPolicy: "network-only" })
        .toPromise()
        .then(
          (d) => {
            failures = 0;
            if (moot()) return;
            if (!sameKey()) return keep(range);
            // What the range held is unknown, so the screen reads again.
            if (!d || d.changedFacts.truncated) return latest.current.onRefetch();
            latest.current.onChanged(toChanged(d));
          },
          (e: unknown) => {
            if (moot()) return;
            keep(range);
            if (e instanceof HttpError && e.status === 401) {
              if (stamp === signInStamp()) pausedAt = stamp;
              return;
            }
            failures++;
          },
        )
        .finally(() => {
          busy = false;
          schedule(failures > 0 ? Math.min(retryMs * 2 ** (failures - 1), retryMaxMs) : factsBatchMs);
        });
    };

    const offSession = session.subscribe(() => {
      if (pausedAt === null || signInStamp() === pausedAt) return;
      pausedAt = null;
      failures = 0;
      schedule();
    });

    const off = changeBus.on((e: ChangeEvent) => {
      if (latest.current.enabled === false) {
        if (!e.truncated && (e.entity === null || !factsLiveEntities.has(e.entity))) return;
        missed.current = true;
        generation++;
        first = null;
        clearTimeout(timer);
        timer = undefined;
        return;
      }
      if (e.truncated) {
        // The backlog was skipped: what is gathered or still out is moot.
        generation++;
        first = null;
        clearTimeout(timer);
        timer = undefined;
        latest.current.onRefetch();
        return;
      }
      if (e.entity === null || !factsLiveEntities.has(e.entity)) return;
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

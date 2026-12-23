import { useCallback, useEffect, useRef, useState } from "react";
import { fetchQuery, graphql, readInlineData, useRelayEnvironment } from "react-relay";
import { messageOf } from "../atlas/useAtlas";
import { commitWrite, useWriteLock } from "../shell/readOnly";
import type { useAgentUsageQuery as UsageQuery } from "./__generated__/useAgentUsageQuery.graphql";
import type { useAgentUsageQueryRefreshMutation } from "./__generated__/useAgentUsageQueryRefreshMutation.graphql";
import type { useAgentUsageQuery_usage$key } from "./__generated__/useAgentUsageQuery_usage.graphql";

export const periods = ["today", "7d", "30d"] as const;
export type Period = (typeof periods)[number];

const periodDays: Record<Period, number> = { today: 1, "7d": 7, "30d": 30 };

export function periodStart(period: Period, now: Date): Date {
  return new Date(now.getFullYear(), now.getMonth(), now.getDate() - (periodDays[period] - 1));
}

export type UsageState = "OK" | "MISSING" | "UNREADABLE" | "STALE";

export interface UsageTokens {
  in: number;
  out: number;
  cacheRead: number;
  cacheWrite: number;
}

export interface UsageRun {
  /** Null when the source had no time: the run is counted but left out of the per-day chart. */
  ts: string | null;
  cls: string;
  /** Null when the source named no model (a subagent that never resolved one). */
  model: string | null;
  effort: string | null;
  harness: string | null;
  status: string;
  costUsd: number;
  costEstimated: boolean;
  tokens: UsageTokens | null;
  seconds: number | null;
  project: string | null;
}

export interface Usage {
  state: UsageState;
  generated: string | null;
  ageSeconds: number | null;
  error: string | null;
  sources: { name: string; ok: boolean; rows: number; skipped: number | null; error: string | null }[];
  runs: UsageRun[];
  quotas: { pool: string; usedToday: number | null; limitToday: number | null; spent: boolean | null }[];
  credits: { account: string; grantUsd: number; spentUsd: number; leftUsdEstimate: number; granted: string | null; expires: string | null; paceUsdPerDayNeeded: number | null }[];
  down: { cls: string; reason: string; lastSeen: string | null }[];
}

const usageFragment = graphql`
  fragment useAgentUsageQuery_usage on AgentUsage @inline {
    state
    generated
    ageSeconds
    error
    sources {
      name
      ok
      rows
      skipped
      error
    }
    runs {
      ts
      class
      model
      effort
      harness
      status
      costUsd
      costEstimated
      tokens {
        in
        out
        cacheRead
        cacheWrite
      }
      seconds
      project
    }
    quotas {
      pool
      usedToday
      limitToday
      spent
    }
    credits {
      account
      grantUsd
      spentUsd
      leftUsdEstimate
      granted
      expires
      paceUsdPerDayNeeded
    }
    down {
      class
      reason
      lastSeen
    }
  }
`;

const usageQuery = graphql`
  query useAgentUsageQuery($from: DateTime, $to: DateTime) {
    agentUsage(from: $from, to: $to) {
      ...useAgentUsageQuery_usage
    }
  }
`;

const refreshMutation = graphql`
  mutation useAgentUsageQueryRefreshMutation($from: DateTime, $to: DateTime) {
    refreshAgentUsage(from: $from, to: $to) {
      usage {
        ...useAgentUsageQuery_usage
      }
      error
    }
  }
`;

export function usageOf(ref: useAgentUsageQuery_usage$key): Usage {
  const u = readInlineData(usageFragment, ref);
  return {
    state: (["OK", "MISSING", "UNREADABLE", "STALE"].includes(u.state) ? u.state : "UNREADABLE") as UsageState,
    generated: u.generated ? String(u.generated) : null,
    ageSeconds: u.ageSeconds ?? null,
    error: u.error ?? null,
    sources: u.sources.map((s) => ({ name: s.name, ok: s.ok, rows: s.rows, skipped: s.skipped ?? null, error: s.error ?? null })),
    runs: u.runs.map((r) => ({
      ts: r.ts == null ? null : String(r.ts),
      cls: r.class,
      model: r.model ?? null,
      effort: r.effort ?? null,
      harness: r.harness ?? null,
      status: r.status,
      costUsd: r.costUsd,
      costEstimated: r.costEstimated,
      tokens: r.tokens ? { in: r.tokens.in, out: r.tokens.out, cacheRead: r.tokens.cacheRead, cacheWrite: r.tokens.cacheWrite } : null,
      seconds: r.seconds ?? null,
      project: r.project ?? null,
    })),
    quotas: u.quotas.map((q) => ({ pool: q.pool, usedToday: q.usedToday ?? null, limitToday: q.limitToday ?? null, spent: q.spent ?? null })),
    credits: u.credits.map((c) => ({
      account: c.account,
      grantUsd: c.grantUsd,
      spentUsd: c.spentUsd,
      leftUsdEstimate: c.leftUsdEstimate,
      granted: c.granted ? String(c.granted) : null,
      expires: c.expires ? String(c.expires) : null,
      paceUsdPerDayNeeded: c.paceUsdPerDayNeeded ?? null,
    })),
    down: u.down.map((d) => ({ cls: d.class, reason: d.reason, lastSeen: d.lastSeen ? String(d.lastSeen) : null })),
  };
}

export interface AgentUsageRead {
  data: Usage | null;
  /** The local day the read or refresh behind `data` started the period at. */
  from: Date;
  loading: boolean;
  error: string | null;
  refreshing: boolean;
  /** The exporter's or the refresh's failure; the previous snapshot stays shown. */
  refreshError: string | null;
  refresh: () => void;
  reload: () => void;
}

interface Read {
  key: string;
  from: Date;
  data: Usage | null;
  loading: boolean;
  error: string | null;
}

/** A refresh answer replaces the data only for the period it was asked for. */
export function useAgentUsageQuery(period: Period): AgentUsageRead {
  const env = useRelayEnvironment();
  const [round, setRound] = useState(0);
  const key = `${period}|${round}`;
  // The period start is computed on every read, so a page left open past midnight follows.
  const [read, setRead] = useState<Read>(() => ({ key: "", from: periodStart(period, new Date()), data: null, loading: false, error: null }));
  const [refreshing, setRefreshing] = useState(false);
  const [refreshError, setRefreshError] = useState<string | null>(null);
  const keyNow = useRef(key);
  keyNow.current = key;
  // The hub refuses this mutation in a read-only agent session, so it is not sent there.
  const { locked, tried } = useWriteLock();

  useEffect(() => {
    let live = true;
    const from = periodStart(period, new Date());
    setRead((p) => ({ ...p, key, loading: true, error: null }));
    fetchQuery<UsageQuery>(env, usageQuery, { from: from.toISOString(), to: null }, { fetchPolicy: "network-only" })
      .toPromise()
      .then((d) => {
        if (!d) throw new Error("agentUsage: no answer");
        if (live) setRead({ key, from, data: usageOf(d.agentUsage), loading: false, error: null });
      })
      .catch((e: unknown) => live && setRead((p) => ({ ...p, key, loading: false, error: messageOf(e) })));
    return () => {
      live = false;
    };
  }, [env, key, period]);

  const reload = useCallback(() => setRound((r) => r + 1), []);

  const refresh = useCallback(() => {
    if (locked) return tried();
    if (refreshing) return;
    const asked = key;
    const from = periodStart(period, new Date());
    setRefreshing(true);
    setRefreshError(null);
    commitWrite<useAgentUsageQueryRefreshMutation>(env, {
      mutation: refreshMutation,
      variables: { from: from.toISOString(), to: null },
      onCompleted: (r, errors) => {
        setRefreshing(false);
        if (errors?.length) {
          setRefreshError(errors[0]!.message);
          return;
        }
        setRefreshError(r.refreshAgentUsage.error ?? null);
        // A period picked while the exporter ran is read again, now from the new snapshot.
        if (keyNow.current === asked) setRead({ key: asked, from, data: usageOf(r.refreshAgentUsage.usage), loading: false, error: null });
        else reload();
      },
      onError: (e) => {
        setRefreshing(false);
        setRefreshError(messageOf(e));
      },
    });
  }, [env, key, period, refreshing, reload, locked, tried]);

  return { data: read.data, from: read.from, loading: read.key !== key || read.loading, error: read.key === key ? read.error : null, refreshing, refreshError, refresh, reload };
}

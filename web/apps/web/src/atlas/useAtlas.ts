import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import type { TaskOverlay } from "@agentshub/core/atlas/overlays";
import { holderOf, isStackRef } from "@agentshub/core/atlas/selection";
import type { AtlasUnit, AtlasUnitName } from "@agentshub/core/atlas/units";
import { atlasSetOf, atlasViewOf, type AtlasSet, type AtlasViewId, type RawAtlasSet } from "@agentshub/core/atlas/views";
import { changeBus } from "../shell/changeBus";
import { checkRow, generationRow, withChecks } from "./generationChecks";
import type { AtlasCheckRow, AtlasGenerationRow, AtlasGenerations, AtlasHitGroup, AtlasHomeData } from "./types";
import type { useAtlasGenerationsQuery } from "./__generated__/useAtlasGenerationsQuery.graphql";
import type { useAtlasHomeQuery, useAtlasHomeQuery$data } from "./__generated__/useAtlasHomeQuery.graphql";
import type { useAtlasNodeQuery, useAtlasNodeQuery$data } from "./__generated__/useAtlasNodeQuery.graphql";
import type { useAtlasSearchQuery } from "./__generated__/useAtlasSearchQuery.graphql";
import type { useAtlasTaskOverlayQuery } from "./__generated__/useAtlasTaskOverlayQuery.graphql";
import type { useAtlasViewQuery, useAtlasViewQuery$data } from "./__generated__/useAtlasViewQuery.graphql";

export interface AtlasScope {
  project: string | null;
  org: string | null;
}

const scopeArg = (s: AtlasScope) => (s.project || s.org ? { project: s.project, org: s.org } : null);

export const serverView = (v: AtlasViewId) => v.replace("-", "_").toUpperCase() as "LANDSCAPE";

const homeQuery = graphql`
  query useAtlasHomeQuery($scope: GraphScopeInput) {
    atlasHome(scope: $scope) {
      views {
        view
        units {
          unit
          count
        }
        capped
        generatedAt
        stale
      }
      generation {
        id
        at
        by
        slots
        added
        removed
        dropped
        attrsChanged
        problems
        notes
        counted
        views
        countedOrgIds
      }
      readAt
      scenarios {
        key
        label
      }
    }
  }
`;

const viewQuery = graphql`
  query useAtlasViewQuery($view: AtlasViewId!, $scope: GraphScopeInput, $asOf: DateTime) {
    atlasView(view: $view, scope: $scope, asOf: $asOf) {
      view
      nodes {
        ref
        kind
        key
        label
        work
        unresolved
        attrs {
          origin
          sourcePath
          line
          json
        }
        sourcePath
        line
        sourceChanged {
          path
          at
        }
        offSwitch
        projectKeys
      }
      edges {
        id
        from
        to
        kind
        origin
        sourcePath
        line
        attrs
        work
      }
      nodesCapped
      edgesCapped
      edgesTotal
      attrsCapped
      generation {
        id
        at
      }
      asOf
      readAt
    }
  }
`;

const searchQuery = graphql`
  query useAtlasSearchQuery($text: String!, $scope: GraphScopeInput) {
    atlasSearch(text: $text, scope: $scope) {
      view
      total
      hits {
        ref
        kind
        key
        label
        work
      }
    }
  }
`;

const nodeQuery = graphql`
  query useAtlasNodeQuery($view: AtlasViewId!, $ref: String!, $scope: GraphScopeInput, $asOf: DateTime) {
    atlasNode(view: $view, ref: $ref, scope: $scope, asOf: $asOf) {
      node {
        ref
        kind
        key
        label
        work
        unresolved
        attrs {
          origin
          sourcePath
          line
          json
        }
        sourcePath
        line
        sourceChanged {
          path
          at
        }
        offSwitch
        projectKeys
      }
      edges(first: 100) {
        edges {
          node {
            edge {
              id
              from
              to
              kind
              origin
              sourcePath
              work
            }
            other {
              ref
              kind
              key
              label
              work
              unresolved
            }
            outgoing
          }
        }
      }
      asOf
    }
  }
`;

const generationsQuery = graphql`
  query useAtlasGenerationsQuery($scope: GraphScopeInput, $first: Int, $after: String, $checks: Boolean!) {
    atlasGenerations(scope: $scope, first: $first, after: $after) {
      edges {
        cursor
        node {
          id
          at
          by
          slots
          added
          removed
          dropped
          attrsChanged
          problems
          notes
          counted
          views
          countedOrgIds
        }
      }
      pageInfo {
        hasNextPage
        endCursor
      }
    }
    # The newest checks, read with the first page only; a row says its organisations' checks recorded after its push (withChecks)
    atlasSourceVerdicts(scope: $scope, first: 50) @include(if: $checks) {
      edges {
        node {
          at
          view
          outcome
          sourcesChanged
          reason
          orgId
        }
      }
      pageInfo {
        hasNextPage
      }
    }
  }
`;

const taskOverlayQuery = graphql`
  query useAtlasTaskOverlayQuery($project: String!, $containers: [String!]!, $scope: GraphScopeInput) {
    atlasTaskOverlay(project: $project, containers: $containers, scope: $scope) {
      containers {
        container
        counts {
          status
          count
        }
      }
      total
      readAt
    }
  }
`;

/** The server accepts at most this many containers (D171). */
export const taskOverlayContainers = 200;

export function messageOf(e: unknown): string {
  const errors = (e as { source?: { errors?: { message?: unknown }[] } } | null)?.source?.errors;
  const m = errors?.find((x) => typeof x?.message === "string")?.message;
  return typeof m === "string" ? m : e instanceof Error ? e.message : String(e);
}

export function homeOf(d: useAtlasHomeQuery$data): AtlasHomeData {
  const h = d.atlasHome;
  return {
    cards: h.views.flatMap((c) => {
      const view = atlasViewOf(c.view);
      if (view === null) return [];
      const units: AtlasUnit[] = c.units.map((u) => ({ unit: u.unit as AtlasUnitName, count: u.count }));
      return [{ view, units, capped: c.capped, generatedAt: c.generatedAt ? String(c.generatedAt) : null, stale: c.stale ?? null }];
    }),
    generation: h.generation ? generationRow(h.generation) : null,
    readAt: String(h.readAt),
    scenarios: h.scenarios.map((s) => ({ key: s.key, label: s.label || s.key })),
  };
}

export function setOf(view: AtlasViewId, d: useAtlasViewQuery$data): AtlasSet {
  const s = d.atlasView;
  const raw: RawAtlasSet = {
    nodes: s.nodes.map((n) => ({
      ref: n.ref,
      kind: n.kind,
      key: n.key,
      label: n.label,
      work: n.work,
      unresolved: n.unresolved,
      attrs: n.attrs.map((a) => ({ origin: a.origin, sourcePath: a.sourcePath, line: a.line ?? null, json: a.json })),
      sourcePath: n.sourcePath ?? null,
      line: n.line ?? null,
      projectKeys: n.projectKeys,
      sourceChanged: n.sourceChanged ? { path: n.sourceChanged.path, at: String(n.sourceChanged.at) } : null,
      offSwitch: n.offSwitch ?? null,
    })),
    edges: s.edges.map((e) => ({ id: e.id, from: e.from, to: e.to, kind: e.kind, origin: e.origin, sourcePath: e.sourcePath ?? null, line: e.line ?? null, attrs: e.attrs ?? null, work: e.work })),
    server: { nodesCapped: s.nodesCapped, edgesCapped: s.edgesCapped, edgesTotal: s.edgesTotal },
    generation: s.generation ? { id: s.generation.id, at: String(s.generation.at) } : null,
    asOf: s.asOf ? String(s.asOf) : null,
    attrsCapped: s.attrsCapped,
  };
  return atlasSetOf(view, raw);
}

export function nodeSetOf(view: AtlasViewId, d: useAtlasNodeQuery$data): AtlasSet | null {
  const a = d.atlasNode;
  if (!a) return null;
  const n = a.node;
  const others = new Map(a.edges.edges.map((e) => [e.node.other.ref, e.node.other]));
  others.delete(n.ref);
  const raw: RawAtlasSet = {
    nodes: [
      {
        ref: n.ref,
        kind: n.kind,
        key: n.key,
        label: n.label,
        work: n.work,
        unresolved: n.unresolved,
        attrs: n.attrs.map((x) => ({ origin: x.origin, sourcePath: x.sourcePath, line: x.line ?? null, json: x.json })),
        sourcePath: n.sourcePath ?? null,
        line: n.line ?? null,
        projectKeys: n.projectKeys,
        sourceChanged: n.sourceChanged ? { path: n.sourceChanged.path, at: String(n.sourceChanged.at) } : null,
        offSwitch: n.offSwitch ?? null,
      },
      ...[...others.values()].map((o) => ({ ref: o.ref, kind: o.kind, key: o.key, label: o.label, work: o.work, unresolved: o.unresolved, attrs: [], sourcePath: null, line: null, projectKeys: [], sourceChanged: null, offSwitch: null })),
    ],
    edges: a.edges.edges.map(({ node: { edge: e } }) => ({ id: e.id, from: e.from, to: e.to, kind: e.kind, origin: e.origin, sourcePath: e.sourcePath ?? null, line: null, attrs: null, work: e.work })),
    server: { nodesCapped: false, edgesCapped: false, edgesTotal: a.edges.edges.length },
    generation: null,
    asOf: a.asOf ? String(a.asOf) : null,
    attrsCapped: false,
  };
  return atlasSetOf(view, raw);
}

interface Read<T> {
  data: T | null;
  loading: boolean;
  error: string | null;
}

/** A new key forgets the old answer; `again` reads the same key once more. */
function useRead<T>(key: string | null, read: (() => Promise<T>) | null): Read<T> & { again: () => void } {
  const [s, setS] = useState<Read<T> & { key: string | null }>({ key: null, data: null, loading: false, error: null });
  const [n, setN] = useState(0);
  const latest = useRef(read);
  latest.current = read;
  useEffect(() => {
    const r = latest.current;
    if (key === null || !r) {
      setS({ key, data: null, loading: false, error: null });
      return;
    }
    let live = true;
    setS((p) => ({ key, data: p.key === key ? p.data : null, loading: true, error: null }));
    r().then(
      (data) => live && setS({ key, data, loading: false, error: null }),
      (e: unknown) => live && setS((p) => ({ ...p, key, loading: false, error: messageOf(e) })),
    );
    return () => {
      live = false;
    };
  }, [key, n]);
  const again = useCallback(() => setN((x) => x + 1), []);
  const current = s.key === key;
  return { data: current ? s.data : null, loading: current ? s.loading : key !== null, error: current ? s.error : null, again };
}

export interface AtlasReads {
  home: Read<AtlasHomeData>;
  set: Read<AtlasSet>;
  then: Read<AtlasSet>;
  now: Read<AtlasSet>;
  tasks: Read<TaskOverlay>;
  node: Read<AtlasSet>;
  search: Read<readonly AtlasHitGroup[]>;
  generations: AtlasGenerations;
  regenerated: number;
  refresh: () => void;
}

/** Only reads the frame cannot draw without: a search or overlay error is shown where it happens. */
export const frameError = (r: Pick<AtlasReads, "home" | "set" | "then" | "search"> & Partial<Pick<AtlasReads, "now">>): string | null => r.home.error ?? r.set.error ?? r.then.error ?? r.now?.error ?? null;

/** Everything the Atlas reads for the open view. An `atlas-generation` event only counts towards the pill;
 * `refresh` reads again and clears it. */
export function useAtlas(view: AtlasViewId | null, scope: AtlasScope, asOf: string | null, diff: boolean, q: string | null, node: string | null = null, tasksOf: string | null = null): AtlasReads {
  const env = useRelayEnvironment();
  const s = scopeArg(scope);
  const scopeKey = JSON.stringify(s);
  const [round, setRound] = useState(0);
  const [regenerated, setRegenerated] = useState(0);

  const home = useRead<AtlasHomeData>(`${scopeKey}|${round}`, () =>
    fetchQuery<useAtlasHomeQuery>(env, homeQuery, { scope: s }, { fetchPolicy: "network-only" })
      .toPromise()
      .then((d) => {
        if (!d) throw new Error("atlasHome: no answer");
        return homeOf(d);
      }),
  );
  // The home is read live only: under an as-of instant its scenarios would be today's.
  const homeData = home.data;
  const homeShown = useMemo(() => (asOf !== null && homeData ? { ...homeData, scenarios: [] } : homeData), [asOf, homeData]);
  const readSet = (v: AtlasViewId, at: string | null) => () =>
    fetchQuery<useAtlasViewQuery>(env, viewQuery, { view: serverView(v), scope: s, asOf: at }, { fetchPolicy: "network-only" })
      .toPromise()
      .then((d) => {
        if (!d) throw new Error("atlasView: no answer");
        return setOf(v, d);
      });
  const nowAt = diff ? null : asOf;
  const set = useRead<AtlasSet>(view ? `${view}|${scopeKey}|${nowAt}|${round}` : null, view ? readSet(view, nowAt) : null);
  const then = useRead<AtlasSet>(view && diff && asOf ? `${view}|${scopeKey}|${asOf}|${round}` : null, view && diff && asOf ? readSet(view, asOf) : null);
  const nowKey = view && asOf && !diff ? `${view}|${scopeKey}|now|${round}` : null;
  const now = useRead<AtlasSet>(nowKey, view && nowKey ? readSet(view, null) : null);
  const containers =
    tasksOf === null || asOf !== null || set.data === null ? [] : [...new Set(set.data.nodes.filter((n) => n.kind === "container" && n.projectKeys.includes(tasksOf)).map((n) => n.key))].sort().slice(0, taskOverlayContainers);
  const tasksKey = tasksOf === null || asOf !== null || set.data === null ? null : `${tasksOf}|${JSON.stringify(containers)}|${scopeKey}|${round}`;
  const tasks = useRead<TaskOverlay>(tasksKey, () =>
    fetchQuery<useAtlasTaskOverlayQuery>(env, taskOverlayQuery, { project: tasksOf as string, containers, scope: s }, { fetchPolicy: "network-only" })
      .toPromise()
      .then((d) => {
        if (!d) throw new Error("atlasTaskOverlay: no answer");
        const o = d.atlasTaskOverlay;
        return { readAt: String(o.readAt), total: o.total, containers: o.containers.map((c) => ({ container: c.container, counts: c.counts.map((x) => ({ status: x.status, count: x.count })) })) };
      }),
  );
  // A "+N more" stack is no node to read, a node removed since is held by the past set, and nothing is asked before
  // both sets are here.
  const bothRead = set.data !== null && (!(diff && asOf) || then.data !== null);
  const missing = view !== null && node !== null && !isStackRef(node) && bothRead && holderOf(node, set.data, diff ? then.data : null) === null;
  const detail = useRead<AtlasSet>(missing ? `${view}|${node}|${scopeKey}|${nowAt}|${round}` : null, () =>
    fetchQuery<useAtlasNodeQuery>(env, nodeQuery, { view: serverView(view as AtlasViewId), ref: node as string, scope: s, asOf: nowAt }, { fetchPolicy: "network-only" })
      .toPromise()
      .then((d) => {
        const one = d ? nodeSetOf(view as AtlasViewId, d) : null;
        if (!one) throw new Error("atlasNode: not in this view");
        return one;
      }),
  );
  const text = q?.trim() ?? "";
  const search = useRead<readonly AtlasHitGroup[]>(text ? `${text}|${scopeKey}|${round}` : null, () =>
    fetchQuery<useAtlasSearchQuery>(env, searchQuery, { text, scope: s }, { fetchPolicy: "network-only" })
      .toPromise()
      .then((d) =>
        (d?.atlasSearch ?? []).flatMap((g) => {
          const v = atlasViewOf(g.view);
          return v === null ? [] : [{ view: v, total: g.total, hits: g.hits.map((h) => ({ ref: h.ref, kind: h.kind, key: h.key, label: h.label, work: h.work })) }];
        }),
      ),
  );

  const [gens, setGens] = useState<{ key: string; rows: AtlasGenerationRow[]; checks: AtlasCheckRow[]; checksMore: boolean; next: string | null; hasMore: boolean; loading: boolean; error: string | null }>({
    key: "",
    rows: [],
    checks: [],
    checksMore: false,
    next: null,
    hasMore: false,
    loading: false,
    error: null,
  });
  const genKey = `${scopeKey}|${round}`;
  const page = useCallback(
    (key: string, after: string | null) => {
      setGens((p) => ({ ...(p.key === key ? p : { key, rows: [], checks: [], checksMore: false, next: null, hasMore: false }), loading: true, error: null }));
      fetchQuery<useAtlasGenerationsQuery>(env, generationsQuery, { scope: s, first: 50, after, checks: after === null }, { fetchPolicy: "network-only" })
        .toPromise()
        .then(
          (d) => {
            const c = d?.atlasGenerations;
            const checks = (d?.atlasSourceVerdicts?.edges ?? []).flatMap((e) => checkRow(e.node));
            setGens((p) =>
              p.key !== key
                ? p
                : {
                    key,
                    rows: [...(after ? p.rows : []), ...(c?.edges ?? []).map((e) => generationRow(e.node))],
                    checks: after ? p.checks : checks,
                    checksMore: after ? p.checksMore : !!d?.atlasSourceVerdicts?.pageInfo.hasNextPage,
                    next: c?.pageInfo.endCursor ?? null,
                    hasMore: !!c?.pageInfo.hasNextPage,
                    loading: false,
                    error: null,
                  },
            );
          },
          (e: unknown) => {
            console.error("atlas: the generations cannot be read", e);
            setGens((p) => (p.key === key ? { ...p, loading: false, error: messageOf(e) } : p));
          },
        );
    },
    [env, scopeKey],
  );
  useEffect(() => page(genKey, null), [genKey, page]);
  // A stable array while the page is: the as-of control reads the rows.
  const genRows = useMemo(() => withChecks(gens.rows, gens.checks, gens.checksMore), [gens.rows, gens.checks, gens.checksMore]);

  useEffect(
    () =>
      changeBus.on((e) => {
        if (e.entity === "atlas-generation") setRegenerated((n) => n + 1);
      }),
    [],
  );

  const refresh = useCallback(() => {
    setRegenerated(0);
    setRound((r) => r + 1);
  }, []);

  return {
    home: { ...home, data: homeShown },
    set,
    then,
    now,
    tasks,
    node: detail,
    search,
    generations: {
      rows: gens.key === genKey ? genRows : [],
      hasMore: gens.key === genKey && gens.hasMore,
      loading: gens.key !== genKey || gens.loading,
      error: gens.key === genKey ? gens.error : null,
      more: () => gens.next && page(genKey, gens.next),
    },
    regenerated,
    refresh,
  };
}

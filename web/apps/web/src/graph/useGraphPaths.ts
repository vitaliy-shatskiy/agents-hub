import { useCallback, useEffect, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import type { PathsData } from "@agentshub/core/graph/paths";
import type { GraphUrl } from "@agentshub/core/graph/url";
import { changeBus } from "../shell/changeBus";
import type { ChangeEvent } from "../shell/changes";
import type { useGraphPathsQuery, useGraphPathsQuery$data } from "./__generated__/useGraphPathsQuery.graphql";
import { graphEntities, refetchMaxWaitMs, refetchQuietMs } from "./useGraphWalk";

export interface PathsQuestion {
  from: string;
  to: string;
  project: string | null;
  org: string | null;
}

/** Null when there is nothing to ask; the server refuses both ends being one node. */
export function pathsQuestionOf(u: GraphUrl): PathsQuestion | null {
  if (u.mode !== "path" || !u.focus || !u.to || u.to === u.focus) return null;
  return { from: u.focus, to: u.to, project: u.project, org: u.org };
}

const keyOf = (q: PathsQuestion | null) => (q ? JSON.stringify([q.from, q.to, q.project, q.org]) : null);

/** A URL asking for a path past those found draws the last one. */
export const chosenPath = (want: 0 | 1 | 2, found: number): 0 | 1 | 2 => Math.max(0, Math.min(want, found - 1)) as 0 | 1 | 2;

function signatures(p: PathsData): Map<string, string> {
  const m = new Map<string, string>();
  const node = (n: PathsData["from"]) => m.set(`n ${n.ref}`, JSON.stringify([n.label, n.kind, n.work, n.unresolved, n.task?.title ?? null, n.task?.status ?? null, n.fact?.stale ?? null, n.fact?.retired ?? null]));
  const edge = (e: PathsData["others"][number], place: number) => m.set(`e ${e.id}`, JSON.stringify([e.from, e.to, e.kind, e.origin, e.work, place]));
  node(p.from);
  node(p.to);
  p.paths.forEach((x, k) => {
    x.nodes.forEach(node);
    x.edges.forEach((e) => edge(e, k));
  });
  p.others.forEach((e) => edge(e, -1));
  return m;
}
/** 0 = the same picture. */
export function pathsChanges(drawn: PathsData, fresh: PathsData): number {
  const was = signatures(drawn);
  const now = signatures(fresh);
  let n = 0;
  for (const [k, v] of now) if (was.get(k) !== v) n++;
  for (const k of was.keys()) if (!now.has(k)) n++;
  return n;
}

const query = graphql`
  query useGraphPathsQuery($from: String!, $to: String!, $scope: GraphScopeInput) {
    graphPaths(from: $from, to: $to, scope: $scope) {
      from {
        ref
        kind
        key
        label
        work
        unresolved
        fact {
          stale
          retired
          staleReason
        }
        task {
          code
          title
          status
          project
          colourSlot
        }
      }
      to {
        ref
        kind
        key
        label
        work
        unresolved
        fact {
          stale
          retired
          staleReason
        }
        task {
          code
          title
          status
          project
          colourSlot
        }
      }
      paths {
        nodes {
          ref
          kind
          key
          label
          work
          unresolved
          fact {
            stale
            retired
            staleReason
          }
          task {
            code
            title
            status
            project
            colourSlot
          }
        }
        edges {
          id
          from
          to
          kind
          origin
          sourcePath
          confidence
          work
        }
      }
      others {
        id
        from
        to
        kind
        origin
        sourcePath
        confidence
        work
      }
      maxSteps
    }
  }
`;

type RawNode = useGraphPathsQuery$data["graphPaths"]["from"];
type RawEdge = useGraphPathsQuery$data["graphPaths"]["others"][number];

const nodeOf = (n: RawNode): PathsData["from"] => ({
  ref: n.ref,
  kind: n.kind,
  key: n.key,
  label: n.label,
  work: n.work,
  unresolved: n.unresolved,
  fact: n.fact ? { stale: n.fact.stale, retired: n.fact.retired, staleReason: n.fact.staleReason ?? null } : null,
  task: n.task ? { code: n.task.code, title: n.task.title, status: n.task.status, project: n.task.project, colourSlot: n.task.colourSlot ?? null } : null,
});
const edgeOf = (e: RawEdge): PathsData["others"][number] => ({
  id: e.id,
  from: e.from,
  to: e.to,
  kind: e.kind,
  origin: e.origin,
  sourcePath: e.sourcePath ?? null,
  confidence: e.confidence,
  work: e.work,
});

export function pathsOf(d: useGraphPathsQuery$data): PathsData {
  const p = d.graphPaths;
  return {
    from: nodeOf(p.from),
    to: nodeOf(p.to),
    paths: p.paths.map((x) => ({ nodes: x.nodes.map(nodeOf), edges: x.edges.map(edgeOf) })),
    others: p.others.map(edgeOf),
    maxSteps: p.maxSteps,
  };
}

const errorsOf = (e: unknown) => (e as { source?: { errors?: { message?: unknown; extensions?: { code?: unknown } }[] } } | null)?.source?.errors ?? [];
/** The server's exact "node <ref> does not exist" for `from` or `to`; any other NOT_FOUND is shown as an error. */
export function endMissing(e: unknown, q: PathsQuestion): string | null {
  for (const end of [q.from, q.to]) {
    if (errorsOf(e).some((x) => x?.extensions?.code === "NOT_FOUND" && x.message === `node ${end} does not exist`)) return end;
  }
  return null;
}
function messageOf(e: unknown): string {
  const m = errorsOf(e).find((x) => typeof x?.message === "string")?.message;
  return typeof m === "string" ? m : e instanceof Error ? e.message : String(e);
}

export interface GraphPathsState {
  paths: PathsData | null;
  loading: boolean;
  error: string | null;
  missing: string | null;
  changed: number;
  /** Draws the held answer when there is one, else reads again. */
  refresh: () => void;
}

interface Shown {
  key: string | null;
  paths: PathsData | null;
  loading: boolean;
  error: string | null;
  missing: string | null;
  changed: number;
}

/** One request per question; an older answer is never drawn. A failed read is an error, never an empty set. Change
 * events re-ask in the background and only count the difference. */
export function useGraphPaths(q: PathsQuestion | null): GraphPathsState {
  const env = useRelayEnvironment();
  const key = keyOf(q);
  const [again, setAgain] = useState(0);
  const [s, setS] = useState<Shown>({ key: null, paths: null, loading: false, error: null, missing: null, changed: 0 });
  const { from, to, project, org } = q ?? { from: "", to: "", project: null, org: null };
  const now = useRef({ key, drawn: null as PathsData | null, held: null as PathsData | null, changed: 0 });
  now.current.key = key;
  const bg = useRef({ timer: undefined as ReturnType<typeof setTimeout> | undefined, first: null as number | null, last: 0, started: Number.NEGATIVE_INFINITY, busy: false });
  const loop = useRef({ fire: () => {}, arm: () => {} });
  const ask = useCallback(
    (x: PathsQuestion) => fetchQuery<useGraphPathsQuery>(env, query, { from: x.from, to: x.to, scope: x.project || x.org ? { project: x.project, org: x.org } : null }, { fetchPolicy: "network-only" }).toPromise(),
    [env],
  );
  const asked = useRef({ from, to, project, org });
  asked.current = { from, to, project, org };

  loop.current.fire = () => {
    const r = bg.current;
    r.timer = undefined;
    const k = now.current.key;
    if (k === null || !now.current.drawn) return;
    r.first = null;
    r.busy = true;
    r.started = Date.now();
    ask(asked.current).then(
      (d) => {
        r.busy = false;
        if (d && k === now.current.key && now.current.drawn) {
          const fresh = pathsOf(d);
          const n = pathsChanges(now.current.drawn, fresh);
          now.current.held = n > 0 ? fresh : null;
          now.current.changed = n;
          setS((p) => (p.key === k ? { ...p, changed: n } : p));
        }
        loop.current.arm();
      },
      () => {
        // A failed background re-ask waits for the next event.
        r.busy = false;
        loop.current.arm();
      },
    );
  };
  loop.current.arm = () => {
    const r = bg.current;
    if (r.busy || r.first === null || !now.current.drawn) return;
    if (r.timer !== undefined) clearTimeout(r.timer);
    const t0 = Date.now();
    let at = Math.min(r.last + refetchQuietMs, r.first + refetchMaxWaitMs);
    if (now.current.changed > 0) at = Math.max(at, r.started + refetchMaxWaitMs);
    r.timer = setTimeout(() => loop.current.fire(), Math.max(0, at - t0));
  };

  useEffect(() => {
    const r = bg.current;
    if (r.timer !== undefined) clearTimeout(r.timer);
    r.timer = undefined;
    r.first = null;
    now.current.drawn = null;
    now.current.held = null;
    now.current.changed = 0;
    if (key === null) {
      setS({ key, paths: null, loading: false, error: null, missing: null, changed: 0 });
      return;
    }
    let live = true;
    setS((p) => (p.key === key ? { ...p, loading: true, error: null, changed: 0 } : { key, paths: null, loading: true, error: null, missing: null, changed: 0 }));
    ask({ from, to, project, org }).then(
      (d) => {
        if (!live) return;
        if (!d) setS({ key, paths: null, loading: false, error: "graphPaths: no answer", missing: null, changed: 0 });
        else {
          const paths = pathsOf(d);
          now.current.drawn = paths;
          setS({ key, paths, loading: false, error: null, missing: null, changed: 0 });
          // Events that came during the read are re-asked now that there is a picture to compare with.
          loop.current.arm();
        }
      },
      (e: unknown) => {
        if (!live) return;
        const missing = endMissing(e, { from, to, project, org });
        setS({ key, paths: null, loading: false, error: missing ? null : messageOf(e), missing, changed: 0 });
      },
    );
    return () => {
      live = false;
    };
  }, [ask, key, again, from, to, project, org]);

  useEffect(() => {
    const off = changeBus.on((e: ChangeEvent) => {
      if (!e.truncated && (e.entity === null || !graphEntities.has(e.entity))) return;
      const r = bg.current;
      const at = Date.now();
      if (r.first === null) r.first = at;
      r.last = at;
      loop.current.arm();
    });
    return () => {
      off();
      const r = bg.current;
      if (r.timer !== undefined) clearTimeout(r.timer);
      r.timer = undefined;
    };
  }, []);

  const refresh = useCallback(() => {
    const held = now.current.held;
    const k = now.current.key;
    if (held && k !== null) {
      now.current.drawn = held;
      now.current.held = null;
      now.current.changed = 0;
      setS((p) => (p.key === k ? { ...p, paths: held, loading: false, error: null, missing: null, changed: 0 } : p));
      return;
    }
    setAgain((n) => n + 1);
  }, []);

  const current = s.key === key;
  return {
    paths: current ? s.paths : null,
    loading: current ? s.loading : q !== null,
    error: current ? s.error : null,
    missing: current ? s.missing : null,
    changed: current ? s.changed : 0,
    refresh,
  };
}

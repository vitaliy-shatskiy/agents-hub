import { useCallback, useEffect, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import type { GraphUrl } from "@agentshub/core/graph/url";
import type { WalkData } from "@agentshub/core/graph/view";
import type { AsOfCounts } from "./AsOfBar";
import { changeBus } from "../shell/changeBus";
import type { ChangeEvent } from "../shell/changes";
import type { useGraphWalkQuery, useGraphWalkQuery$data } from "./__generated__/useGraphWalkQuery.graphql";

export interface WalkQuestion {
  focus: string;
  mode: "neighbourhood" | "impact";
  depth: number;
  project: string | null;
  org: string | null;
  asOf: string | null;
}

export function questionOf(u: GraphUrl): WalkQuestion | null {
  if (!u.focus || u.mode === "path") return null;
  return { focus: u.focus, mode: u.mode, depth: u.depth, project: u.project, org: u.org, asOf: u.asOf };
}

const keyOf = (q: WalkQuestion | null) => (q ? JSON.stringify([q.focus, q.mode, q.depth, q.project, q.org, q.asOf]) : null);

export interface WalkAsOf extends AsOfCounts {
  at: string;
  before: string[];
  after: string[];
}

/** A `truncated` event (a skipped backlog) counts too. */
export const graphEntities: ReadonlySet<string> = new Set(["graph-node", "graph-edge"]);
/** A burst of events refetches this long after its last event, */
export const refetchQuietMs = 1_000;
/** but never later than this after its first, nor more often than this once the pill shows. */
export const refetchMaxWaitMs = 10_000;

const query = graphql`
  query useGraphWalkQuery($focus: String!, $mode: GraphWalkMode!, $depth: Int!, $scope: GraphScopeInput, $asOf: DateTime) {
    graphWalk(focus: $focus, mode: $mode, depth: $depth, scope: $scope, asOf: $asOf) {
      focus {
        ref
      }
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
      rules {
        kind
        direction
      }
      nodesCapped
      edgesTotal
      edgesCapped
      asOf {
        at
        addedNodes
        removedNodes
        addedEdges
        removedEdges
        atLeast
        before
        after
      }
    }
  }
`;

export function asOfOf(d: useGraphWalkQuery$data): WalkAsOf | null {
  const a = d.graphWalk.asOf;
  if (!a) return null;
  return {
    at: String(a.at),
    addedNodes: a.addedNodes,
    removedNodes: a.removedNodes,
    addedEdges: a.addedEdges,
    removedEdges: a.removedEdges,
    atLeast: a.atLeast,
    before: a.before.map(String),
    after: a.after.map(String),
  };
}

export function walkOf(d: useGraphWalkQuery$data, q: WalkQuestion): WalkData {
  const w = d.graphWalk;
  return {
    focus: w.focus.ref,
    mode: q.mode,
    depth: q.depth,
    nodes: w.nodes.map((n) => ({
      ref: n.ref,
      kind: n.kind,
      key: n.key,
      label: n.label,
      work: n.work,
      unresolved: n.unresolved,
      fact: n.fact ? { stale: n.fact.stale, retired: n.fact.retired, staleReason: n.fact.staleReason ?? null } : null,
      task: n.task ? { code: n.task.code, title: n.task.title, status: n.task.status, project: n.task.project, colourSlot: n.task.colourSlot ?? null } : null,
    })),
    edges: w.edges.map((e) => ({ id: e.id, from: e.from, to: e.to, kind: e.kind, origin: e.origin, sourcePath: e.sourcePath ?? null, confidence: e.confidence, work: e.work })),
    rules: w.rules.map((r) => ({ kind: r.kind, direction: r.direction === "OUT" ? "OUT" : r.direction === "IN" ? "IN" : "BOTH" })),
    nodesCapped: w.nodesCapped,
    edgesTotal: w.edgesTotal,
    edgesCapped: w.edgesCapped,
  };
}

const shown = (n: WalkData["nodes"][number]) => JSON.stringify([n.label, n.work, n.unresolved, n.kind, n.task?.title ?? null, n.task?.status ?? null, n.fact?.stale ?? null, n.fact?.retired ?? null]);
const edgeShown = (e: WalkData["edges"][number]) => JSON.stringify([e.from, e.to, e.kind, e.origin, e.work]);

/** 0 = the same picture. Edges added beyond the cap change only the total, hence the extra count. */
export function walkChanges(drawn: WalkData, fresh: WalkData): number {
  let n = 0;
  const count = <T>(a: readonly T[], b: readonly T[], id: (x: T) => string, face: (x: T) => string) => {
    const was = new Map(a.map((x) => [id(x), face(x)]));
    const now = new Map(b.map((x) => [id(x), face(x)]));
    for (const [k, f] of now) if (was.get(k) !== f) n++;
    for (const k of was.keys()) if (!now.has(k)) n++;
  };
  count(drawn.nodes, fresh.nodes, (x) => x.ref, shown);
  count(drawn.edges, fresh.edges, (x) => x.id, edgeShown);
  // A total the returned edges do not explain: edges added or removed beyond the cap.
  const unexplained = fresh.edgesTotal - drawn.edgesTotal !== fresh.edges.length - drawn.edges.length;
  if (drawn.nodesCapped !== fresh.nodesCapped || drawn.edgesCapped !== fresh.edgesCapped || unexplained) n++;
  return n;
}

const errorsOf = (e: unknown) => (e as { source?: { errors?: { message?: unknown; extensions?: { code?: unknown } }[] } } | null)?.source?.errors ?? [];
/** The server's exact "node <ref> does not exist"; any other NOT_FOUND (unknown project or organisation) is an
 * error. */
const focusMissing = (e: unknown, focus: string) => errorsOf(e).some((x) => x?.extensions?.code === "NOT_FOUND" && x.message === `node ${focus} does not exist`);
function messageOf(e: unknown): string {
  const errors = (e as { source?: { errors?: { message?: unknown }[] } } | null)?.source?.errors;
  const m = errors?.find((x) => typeof x?.message === "string")?.message;
  return typeof m === "string" ? m : e instanceof Error ? e.message : String(e);
}

export interface GraphWalkState {
  /** Changed only by the first answer to the question and by `refresh`. */
  walk: WalkData | null;
  asOf: WalkAsOf | null;
  loading: boolean;
  error: string | null;
  notFound: boolean;
  changed: number;
  refresh: () => void;
}

interface Shown {
  key: string | null;
  walk: WalkData | null;
  asOf: WalkAsOf | null;
  loading: boolean;
  error: string | null;
  notFound: boolean;
  changed: number;
}

/** Change events carry no organisation, so none is shown: a burst starts one background refetch whose difference
 * is only counted. The picture never changes on its own. */
export function useGraphWalk(q: WalkQuestion | null): GraphWalkState {
  const env = useRelayEnvironment();
  const key = keyOf(q);
  const [s, setS] = useState<Shown>({ key: null, walk: null, asOf: null, loading: false, error: null, notFound: false, changed: 0 });
  /** Timers and answers read this, never a render's values. */
  const now = useRef({ q, key, drawn: null as WalkData | null, fresh: null as WalkData | null, changed: 0, loading: false });
  now.current.q = q;
  now.current.key = key;
  const run = useRef({
    timer: undefined as ReturnType<typeof setTimeout> | undefined,
    first: null as number | null,
    last: 0,
    started: Number.NEGATIVE_INFINITY,
    busy: false,
    apply: false,
  });

  const read = useCallback(
    (x: WalkQuestion) =>
      fetchQuery<useGraphWalkQuery>(
        env,
        query,
        {
          focus: x.focus,
          mode: x.mode === "impact" ? "IMPACT" : "NEIGHBOURHOOD",
          depth: x.depth,
          scope: x.project || x.org ? { project: x.project, org: x.org } : null,
          asOf: x.asOf,
        },
        { fetchPolicy: "network-only" },
      ).toPromise(),
    [env],
  );

  const draw = useCallback((k: string, walk: WalkData, asOf: WalkAsOf | null) => {
    now.current.drawn = walk;
    now.current.fresh = null;
    now.current.changed = 0;
    setS((p) => (p.key === k ? { ...p, walk, asOf, loading: false, error: null, notFound: false, changed: 0 } : p));
  }, []);

  // `fire` and `arm` call each other: one ref lets each see the other's current version.
  const loop = useRef({ fire: () => {}, arm: () => {} });
  loop.current.fire = () => {
    const r = run.current;
    r.timer = undefined;
    const { q: x, key: k } = now.current;
    if (!x || k === null || (now.current.drawn === null && !r.apply)) return;
    r.first = null;
    r.busy = true;
    r.started = Date.now();
    const apply = r.apply;
    r.apply = false;
    read(x).then(
      (d) => {
        r.busy = false;
        if (d && k === now.current.key) {
          const fresh = walkOf(d, x);
          const drawn = now.current.drawn;
          if (apply || drawn === null) draw(k, fresh, asOfOf(d));
          else {
            const n = walkChanges(drawn, fresh);
            now.current.fresh = n > 0 ? fresh : null;
            now.current.changed = n;
            setS((p) => (p.key === k ? { ...p, changed: n } : p));
          }
        }
        loop.current.arm();
      },
      (e: unknown) => {
        r.busy = false;
        // A refetch the user asked for reports its failure; a background one waits for the next event.
        if (apply && k === now.current.key) setS((p) => (p.key === k ? { ...p, error: messageOf(e) } : p));
        loop.current.arm();
      },
    );
  };
  loop.current.arm = () => {
    const r = run.current;
    // One request in flight; with nothing drawn yet the first read's answer arms it.
    if (r.busy || (r.first === null && !r.apply) || (now.current.drawn === null && !r.apply)) return;
    if (r.timer !== undefined) clearTimeout(r.timer);
    const at0 = Date.now();
    let at = r.apply ? at0 : Math.min(r.last + refetchQuietMs, (r.first as number) + refetchMaxWaitMs);
    if (!r.apply && now.current.changed > 0) at = Math.max(at, r.started + refetchMaxWaitMs);
    r.timer = setTimeout(() => loop.current.fire(), Math.max(0, at - at0));
  };

  useEffect(() => {
    const r = run.current;
    if (r.timer !== undefined) clearTimeout(r.timer);
    r.timer = undefined;
    r.first = null;
    r.apply = false;
    now.current.drawn = null;
    now.current.fresh = null;
    now.current.changed = 0;
    now.current.loading = false;
    const x = now.current.q;
    if (!x || key === null) {
      setS({ key, walk: null, asOf: null, loading: false, error: null, notFound: false, changed: 0 });
      return;
    }
    let live = true;
    now.current.loading = true;
    setS({ key, walk: null, asOf: null, loading: true, error: null, notFound: false, changed: 0 });
    read(x).then(
      (d) => {
        if (!live) return;
        now.current.loading = false;
        if (!d) setS((p) => (p.key === key ? { ...p, loading: false, error: messageOf(new Error("graphWalk: no answer")) } : p));
        else {
          draw(key, walkOf(d, x), asOfOf(d));
          // Changes that came during the read are refetched now that there is a picture to compare with.
          loop.current.arm();
        }
      },
      (e: unknown) => {
        if (!live) return;
        now.current.loading = false;
        const missing = focusMissing(e, x.focus);
        setS((p) => (p.key === key ? { ...p, loading: false, notFound: missing, error: missing ? null : messageOf(e) } : p));
      },
    );
    return () => {
      live = false;
    };
  }, [key, read, draw]);

  useEffect(() => {
    const off = changeBus.on((e: ChangeEvent) => {
      if (!e.truncated && (e.entity === null || !graphEntities.has(e.entity))) return;
      // The past does not change: an as-of picture raises no pill and starts no refetch.
      if (now.current.q?.asOf) return;
      const r = run.current;
      const at = Date.now();
      if (r.first === null) r.first = at;
      r.last = at;
      loop.current.arm();
    });
    return () => {
      off();
      const r = run.current;
      if (r.timer !== undefined) clearTimeout(r.timer);
      r.timer = undefined;
    };
  }, []);

  const refresh = useCallback(() => {
    const k = now.current.key;
    // The first read is in flight: its answer is the fresh one.
    if (k === null || now.current.loading) return;
    const held = now.current.fresh;
    if (held) {
      draw(k, held, null);
      return;
    }
    run.current.apply = true;
    loop.current.arm();
  }, [draw]);

  const current = s.key === key;
  return {
    walk: current ? s.walk : null,
    asOf: current ? s.asOf : null,
    loading: current ? s.loading : q !== null,
    error: current ? s.error : null,
    notFound: current && s.notFound,
    changed: current ? s.changed : 0,
    refresh,
  };
}

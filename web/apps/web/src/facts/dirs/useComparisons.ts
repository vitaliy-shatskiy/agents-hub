import { useEffect, useMemo, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { changeBus } from "../../shell/changeBus";
import type { useComparisonsQuery } from "./__generated__/useComparisonsQuery.graphql";

export interface Comparison {
  identical: boolean;
  differing: number;
  firstDifferingCard: string | null;
}

export const comparisonEntities: ReadonlySet<string> = new Set(["memory-dir", "memory-rescan", "card", "card-dir", "card-fact", "fact"]);

const comparisonQuery = graphql`
  query useComparisonsQuery($id: ID!) {
    directoryComparison(id: $id) {
      identical
      differing
      firstDifferingCard {
        id
      }
    }
  }
`;

/** One comparison in flight at a time, top row first (D151); results are kept until a memory event. A failed read
 * leaves its id out until the next one. */
export function useComparisons(ids: string[]): Map<string, Comparison | "loading"> {
  const env = useRelayEnvironment();
  const [results, setResults] = useState<ReadonlyMap<string, Comparison>>(() => new Map());
  const [tick, setTick] = useState(0);
  const failed = useRef(new Set<string>());
  const inFlight = useRef<string | null>(null);
  const generation = useRef(0);
  const alive = useRef(true);
  const key = ids.join("\n");

  useEffect(() => {
    alive.current = true;
    const off = changeBus.on((e) => {
      if (!e.truncated && (e.entity === null || !comparisonEntities.has(e.entity))) return;
      generation.current++;
      failed.current.clear();
      setResults(new Map());
      setTick((n) => n + 1);
    });
    return () => {
      alive.current = false;
      off();
    };
  }, []);

  useEffect(() => {
    if (inFlight.current !== null) return;
    const next = ids.find((id) => !results.has(id) && !failed.current.has(id));
    if (next === undefined) return;
    inFlight.current = next;
    const gen = generation.current;
    const done = () => {
      inFlight.current = null;
      if (alive.current) setTick((n) => n + 1);
    };
    fetchQuery<useComparisonsQuery>(env, comparisonQuery, { id: next }, { fetchPolicy: "network-only" })
      .toPromise()
      .then(
        (d) => {
          // An answer from before a memory change is moot: the id is asked again.
          if (!alive.current || gen !== generation.current) return;
          if (!d) failed.current.add(next);
          else {
            const c = d.directoryComparison;
            setResults((m) => new Map(m).set(next, { identical: c.identical, differing: c.differing, firstDifferingCard: c.firstDifferingCard?.id ?? null }));
          }
        },
        () => {
          if (gen === generation.current) failed.current.add(next);
        },
      )
      .finally(done);
    // `key` stands for `ids`.
  }, [env, key, results, tick]);

  return useMemo(() => {
    const out = new Map<string, Comparison | "loading">();
    for (const id of ids) {
      const r = results.get(id);
      if (r) out.set(id, r);
      else if (!failed.current.has(id)) out.set(id, "loading");
    }
    return out;
  }, [key, results, tick]);
}

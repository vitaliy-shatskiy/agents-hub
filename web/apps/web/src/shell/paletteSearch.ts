import { useEffect, useMemo, useState } from "react";
import { fetchQuery, useRelayEnvironment, type GraphQLTaggedNode } from "react-relay";
import type { OperationType } from "relay-runtime";
import type { PaletteGroup, PaletteItem } from "./CommandPalette";

/** The rows one source of the site search lists at most. */
export const paletteCap = 8;

export interface PaletteSearch<Q extends OperationType> {
  title: string;
  query: GraphQLTaggedNode;
  /** One object per question (memoized); null asks nothing. */
  variables: Q["variables"] | null;
  /** The answer's rows; stable between renders. */
  items: (answer: Q["response"]) => PaletteItem[];
  /** False while a source above has not answered: the palette marks the first row that arrives, so Enter means the same
   * whichever read is faster. */
  shown?: boolean;
}

export interface FoundGroup extends PaletteGroup {
  /** The question has its answer, or there is no question. */
  settled: boolean;
}

/** One source of the site search: asks the hub and lists what it found. An older question's answer is dropped. */
export function usePaletteSearch<Q extends OperationType>({ title, query, variables, items, shown = true }: PaletteSearch<Q>): FoundGroup {
  const env = useRelayEnvironment();
  const [answer, setAnswer] = useState<{ to: Q["variables"]; data: Q["response"] | null } | null>(null);
  useEffect(() => {
    if (variables === null) return;
    const sub = fetchQuery<Q>(env, query, variables, { fetchPolicy: "network-only" }).subscribe({
      next: (data) => setAnswer({ to: variables, data }),
      // A failed search, or a feature the hub has off, lists nothing; the status bar shows the hub's state.
      error: () => setAnswer({ to: variables, data: null }),
    });
    return () => sub.unsubscribe();
  }, [env, query, variables]);
  const answered = variables !== null && answer?.to === variables;
  const data = answered ? answer.data : null;
  const settled = variables === null || answered;
  // One object per answer, so the shell's palette groups are rebuilt only when it changes.
  return useMemo(
    () => ({
      title,
      items:
        shown && data
          ? items(data)
              .slice(0, paletteCap)
              .map((i) => ({ ...i, found: true }))
          : [],
      settled,
    }),
    [title, items, shown, data, settled],
  );
}

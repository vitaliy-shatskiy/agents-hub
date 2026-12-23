import { useMemo, useRef, type ComponentType } from "react";
import type { ChangedFact } from "@agentshub/core/facts/live";
import { FactList } from "../FactList";
import type { FactsLiveFeed, FactsPaneProps } from "../FactsScreen";
import { useLiveFacts } from "../live";

/** The screen's live request names no card, so this view runs its own under the card's filter, only while shown; a
 * change missed while hidden reads the list again. */
export function CardFactsView({ cardId, list: List = FactList, ...pane }: FactsPaneProps & { cardId: string; list?: ComponentType<FactsPaneProps> }) {
  // The URL keeps the user's own filter; the list reads the effective one.
  const url = { ...pane.url, filter: { ...pane.url.filter, card: cardId } };
  const filter = useMemo(() => ({ ...pane.filter, card: cardId }), [pane.filter, cardId]);

  const listeners = useRef({ changed: new Set<(c: ChangedFact[]) => void>(), refetch: new Set<() => void>() });
  const live = useMemo<FactsLiveFeed>(
    () => ({
      on: (fn) => {
        listeners.current.changed.add(fn);
        return () => void listeners.current.changed.delete(fn);
      },
      onRefetch: (fn) => {
        listeners.current.refetch.add(fn);
        return () => void listeners.current.refetch.delete(fn);
      },
    }),
    [],
  );
  useLiveFacts({
    filter,
    enabled: pane.active,
    onChanged: (changed) => {
      for (const fn of listeners.current.changed) fn(changed);
    },
    onRefetch: () => {
      for (const fn of listeners.current.refetch) fn();
    },
  });

  return <List {...pane} url={url} filter={filter} live={live} inCard />;
}

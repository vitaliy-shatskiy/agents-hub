import { useEffect, useRef, useState } from "react";
import { fetchQuery, useRelayEnvironment } from "react-relay";
import type { GraphQLTaggedNode, OperationType } from "relay-runtime";
import { changeBus } from "../../shell/changeBus";
import { session } from "../../state";

/** The answer names the task by its row id, so the bus can tell which change is its own. */
type TaskQuery = OperationType & { response: { task: { rowId: number } | null | undefined } };

/** `undefined` while loading, `null` when failed (the part shows nothing), else the answer. Reads again when the
 * task's own row changes, a backlog was skipped, or a sign-in follows a failed read. */
export function useTaskRead<Q extends TaskQuery>(query: GraphQLTaggedNode, variables: Q["variables"]): Q["response"] | null | undefined {
  const env = useRelayEnvironment();
  const [data, setData] = useState<Q["response"] | null | undefined>(undefined);
  const key = JSON.stringify(variables);
  const latest = useRef({ variables, rowId: undefined as number | undefined, failed: false });
  latest.current.variables = variables;

  useEffect(() => {
    let live = true;
    setData(undefined);
    latest.current.rowId = undefined;
    latest.current.failed = false;
    // A sign-in that came while a read was out: that read's failure is the 401 it cures.
    let reading = 0;
    let signedInDuringRead = false;
    const read = (fetchPolicy: "store-or-network" | "network-only") => {
      reading++;
      let settled = false;
      const settle = () => {
        if (!settled) reading--;
        settled = true;
      };
      return fetchQuery<Q>(env, query, latest.current.variables, { fetchPolicy }).subscribe({
        next: (d) => {
          if (!live) return;
          latest.current.rowId = d.task?.rowId;
          latest.current.failed = false;
          signedInDuringRead = false;
          setData(d);
        },
        complete: settle,
        // A failed re-read keeps what the card has.
        error: () => {
          settle();
          if (!live) return;
          latest.current.failed = true;
          setData((was) => (was === undefined ? null : was));
          if (signedInDuringRead) {
            signedInDuringRead = false;
            // Issued inside this callback, Relay would join the read to the failing request still in flight.
            queueMicrotask(() => live && read("network-only"));
          }
        },
      });
    };
    // Listen before the first request: a sign-in that lands while it is out must not be lost.
    const off = changeBus.on((e) => {
      if (e.truncated || (e.entity === "task" && e.entityId === latest.current.rowId)) read("network-only");
    });
    let was = session.get();
    const offSession = session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && was !== "signedIn") {
        if (latest.current.failed) read("network-only");
        else if (reading > 0) signedInDuringRead = true;
      }
      was = now;
    });
    const first = read("store-or-network");
    return () => {
      live = false;
      first.unsubscribe();
      off();
      offSession();
    };
  }, [env, query, key]);

  return data;
}

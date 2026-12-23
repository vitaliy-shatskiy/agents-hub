import { useEffect, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import type { useGraphStartQuery, useGraphStartQuery$data } from "./__generated__/useGraphStartQuery.graphql";

const startQuery = graphql`
  query useGraphStartQuery($scope: GraphScopeInput) {
    graphStart(scope: $scope) {
      ref
      kind
      key
      label
      unresolved
      task {
        code
        title
      }
    }
  }
`;

export type StartNode = NonNullable<useGraphStartQuery$data["graphStart"]>[number];

/** `off`: the hub runs without the graph; `ready` with no nodes: the graph holds nothing in the scope. */
export type GraphStartRead = { state: "loading" } | { state: "off" } | { state: "failed" } | { state: "ready"; nodes: readonly StartNode[] };

/** Read once per scope, again on Retry. */
export function useGraphStart({ project, org }: { project: string | null; org: string | null }): [GraphStartRead, () => void] {
  const env = useRelayEnvironment();
  const [round, setRound] = useState(0);
  const key = JSON.stringify([project, org, round]);
  // An answer to another scope or round reads as loading.
  const [answer, setAnswer] = useState<{ key: string; read: GraphStartRead }>({ key: "", read: { state: "loading" } });
  useEffect(() => {
    let live = true;
    const done = (read: GraphStartRead) => live && setAnswer({ key, read });
    fetchQuery<useGraphStartQuery>(env, startQuery, { scope: project || org ? { project, org } : null }, { fetchPolicy: "network-only" })
      .toPromise()
      .then(
        (d) => done(!d ? { state: "failed" } : d.graphStart ? { state: "ready", nodes: d.graphStart } : { state: "off" }),
        () => done({ state: "failed" }),
      );
    return () => {
      live = false;
    };
  }, [env, project, org, key]);
  return [answer.key === key ? answer.read : { state: "loading" }, () => setRound((n) => n + 1)];
}

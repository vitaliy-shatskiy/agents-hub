import { useCallback, useMemo } from "react";
import { graphql } from "react-relay";
import { focusOn, formatGraphUrl, parseGraphUrl } from "@agentshub/core/graph/url";
import { nodeIcon, nodeTypeOf } from "@agentshub/core/graph/vocab";
import { t } from "@agentshub/core/i18n/t";
import { location$, navigate, placeOf } from "../routes";
import type { PaletteItem } from "../shell/CommandPalette";
import { usePaletteSearch, type FoundGroup } from "../shell/paletteSearch";
import { useStore } from "../state";
import type { paletteNodesQuery, paletteNodesQuery$data } from "./__generated__/paletteNodesQuery.graphql";

const nodesQuery = graphql`
  query paletteNodesQuery($text: String!, $scope: GraphScopeInput) {
    graphSearch(text: $text, scope: $scope) {
      nodes {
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
  }
`;

/** The site search's graph nodes, on the Graph page only: a pick focuses the node there. A task found by the
 * palette's own task search still opens its card; a fact in `listedFacts` (display ids) is not listed again. */
export function usePaletteNodes(text: string, shown: boolean, listedFacts: ReadonlySet<string>): FoundGroup {
  const [path = "", search = ""] = useStore(location$).split("?");
  const typed = placeOf(path).id === "graph" ? text.trim() : "";
  const { project, org } = parseGraphUrl(search);
  const variables = useMemo(() => (typed === "" ? null : { text: typed, scope: project || org ? { project, org } : null }), [typed, project, org]);
  const items = useCallback(
    (d: paletteNodesQuery$data): PaletteItem[] =>
      d.graphSearch.nodes
        .filter((n) => n.kind !== "fact" || !listedFacts.has(n.key))
        .map((n) => ({
          id: `find-node:${n.ref}`,
          label: n.task ? `${n.task.code} ${n.task.title}` : n.label || n.key,
          icon: nodeIcon[nodeTypeOf(n.kind, n.unresolved)],
          run: () => navigate(`/graph${formatGraphUrl(focusOn(parseGraphUrl(location$.get().split("?")[1] ?? ""), n.ref))}`),
        })),
    [listedFacts],
  );
  return usePaletteSearch<paletteNodesQuery>({ title: t("graphFrame.palette"), query: nodesQuery, variables, items, shown });
}

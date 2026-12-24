import { useMemo } from "react";
import { graphql } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { navigate } from "../routes";
import type { PaletteItem } from "../shell/CommandPalette";
import { paletteCap, usePaletteSearch, type FoundGroup } from "../shell/paletteSearch";
import { jumpTarget } from "./card/TaskCard";
import type { paletteTasksQuery, paletteTasksQuery$data } from "./__generated__/paletteTasksQuery.graphql";

const findQuery = graphql`
  query paletteTasksQuery($filter: TaskFilterInput!, $first: Int!) {
    tasks(filter: $filter, first: $first) {
      edges {
        node {
          displayId
          title
        }
      }
    }
  }
`;

const itemsOf = (d: paletteTasksQuery$data): PaletteItem[] => d.tasks.edges.map(({ node }) => ({ id: `find-task:${node.displayId}`, label: `${node.displayId} ${node.title}`, icon: "task", run: () => navigate(jumpTarget(node.displayId)) }));

/** The words of a title or description, or a task id ("DEMO-1328" in any case, or a bare number), which answers
 * that task alone. */
export function usePaletteTasks(text: string): FoundGroup {
  const typed = text.trim();
  const variables = useMemo(() => (typed === "" ? null : { filter: { text: typed }, first: paletteCap }), [typed]);
  return usePaletteSearch<paletteTasksQuery>({ title: t("tasksCard.palette.found"), query: findQuery, variables, items: itemsOf });
}

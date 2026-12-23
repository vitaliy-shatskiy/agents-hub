// The site search's facts: the ones whose text matches, and the jump to a typed fact id.
import { useMemo } from "react";
import { graphql } from "react-relay";
import { defaultFactsFilter, parseFactsUrl, toFactFilterInput, type FactsFilter } from "@agentshub/core/facts/filter";
import { t } from "@agentshub/core/i18n/t";
import { location$, navigate } from "../routes";
import type { PaletteItem } from "../shell/CommandPalette";
import { paletteCap, usePaletteSearch, type FoundGroup } from "../shell/paletteSearch";
import { scopeOf, withScope } from "../shell/Toolbar";
import { useStore } from "../state";
import { pathTab, tabPath } from "./tabs";
import type { FactFilterInput, paletteFactsQuery, paletteFactsQuery$data } from "./__generated__/paletteFactsQuery.graphql";

const findQuery = graphql`
  query paletteFactsQuery($filter: FactFilterInput!, $orderBy: FactOrder!, $first: Int!) {
    facts(filter: $filter, orderBy: $orderBy, first: $first) {
      edges {
        node {
          displayId
          text
        }
      }
    }
  }
`;

/** Accepts "f-311" too; `F-0` and a leading zero are no fact's. */
const factPattern = /^\s*[Ff]-([1-9]\d*)\s*$/;

function typedFactId(query: string): string | null {
  const m = factPattern.exec(query);
  return m ? `F-${m[1]!}` : null;
}

/** The fact's card. On the Facts page its address keeps the list's filter, elsewhere the page's project and mode: the
 * card reads the fact in the scope of its address. */
function factJumpTarget(id: string): string {
  const [path = "", search = ""] = location$.get().split("?");
  const card = tabPath(id);
  if (pathTab(path) === null) {
    const { projects, org } = scopeOf(location$.get());
    return withScope(card, projects?.[0] ?? null, org);
  }
  const q = search.replace(/(^|&)asof=[^&]*/g, "").replace(/^&/, "");
  return q ? `${card}?${q}` : card;
}

export const factsPaletteJump = (query: string) => {
  const id = typedFactId(query);
  return {
    title: t("facts.palette.group"),
    items: id ? [{ id: `open-fact:${id}`, label: t("facts.palette.open", { id }), icon: "bookmark" as const, run: () => navigate(factJumpTarget(id)) }] : [],
  };
};

/** The filter as the Facts page reads it: personal facts are left out while Org is Work. */
export const inWorkMode = (filter: FactsFilter, workMode: boolean): FactsFilter => (workMode ? { ...filter, personal: false } : filter);

const itemsOf = (d: paletteFactsQuery$data): PaletteItem[] =>
  d.facts.edges.map(({ node }) => ({ id: `find-fact:${node.displayId}`, label: `${node.displayId} ${node.text}`, icon: "bookmark", run: () => navigate(factJumpTarget(node.displayId)) }));

/** The facts the Facts list finds for the text, in the page's scope. A typed fact id is `factsPaletteJump`'s and asks
 * nothing. `listed`: the display ids both offer. */
export function usePaletteFacts(text: string, shown: boolean): FoundGroup & { listed: ReadonlySet<string> } {
  const loc = useStore(location$);
  const jump = typedFactId(text);
  const typed = jump ? "" : text.trim();
  const { project, org } = parseFactsUrl(loc.split("?")[1] ?? "").filter.scope;
  const workMode = scopeOf(loc).org === "work";
  const variables = useMemo(() => {
    if (typed === "") return null;
    const filter = inWorkMode({ ...defaultFactsFilter(project), scope: { project, org }, text: typed }, workMode);
    return { filter: toFactFilterInput(filter) as unknown as FactFilterInput, orderBy: "STALE_FIRST" as const, first: paletteCap };
  }, [typed, project, org, workMode]);
  const found = usePaletteSearch<paletteFactsQuery>({ title: t("facts.palette.group"), query: findQuery, variables, items: itemsOf, shown });
  return useMemo(() => ({ ...found, listed: new Set(jump ? [jump] : found.items.map((i) => i.id.slice("find-fact:".length))) }), [found, jump]);
}

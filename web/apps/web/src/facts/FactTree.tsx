import { useEffect, useState } from "react";
import { fetchQuery, graphql, useFragment, useRelayEnvironment } from "react-relay";
import { createOperationDescriptor, getRequest } from "relay-runtime";
import { toFactFilterInput, type FactsFilter } from "@agentshub/core/facts/filter";
import { t } from "@agentshub/core/i18n/t";
import { session, useStore } from "../state";
import { projectList } from "../shell/ProjectSwitcher";
import { Button } from "../ui/Button";
import { Chip } from "../ui/Chip";
import { Skeleton } from "../ui/Skeleton";
import { Tree, type TreeNode } from "../ui/Tree";
import { InlineStatus } from "../ui/ui";
import { cardLabels } from "./tabs";
import type { FactFilterInput, FactTreeQuery, FactTreeQuery$data } from "./__generated__/FactTreeQuery.graphql";
import type { FactTree_data$data, FactTree_data$key } from "./__generated__/FactTree_data.graphql";

export type TreeSel = { kind: "project"; key: string } | { kind: "personal" } | { kind: "card"; id: string } | { kind: "org"; name: string } | { kind: "everywhere" } | { kind: "import" } | { kind: "directories" };

/** The live query spreads it with the same arguments, so one answer updates the changed facts and the tree's
 * counts. */
export const factTreeFragment = graphql`
  fragment FactTree_data on Query @argumentDefinitions(scope: { type: "FactScopeInput!" }, filter: { type: "FactFilterInput!" }) {
    memoryCards(scope: $scope) {
      totalCount
      items {
        id
        rowId
        slug
        type
        facts
        stale
        differs
        work
        orgName
        owner
        project {
          key
          name
          colourSlot
          work
          confirmed
        }
      }
    }
    factCounts(filter: $filter) {
      total
      byGroup {
        group
        count
      }
      stale
      needsCheck
      conflicts
      fileOwned
      personalShown
      retired
    }
  }
`;

const treeQuery = graphql`
  query FactTreeQuery($scope: FactScopeInput!, $filter: FactFilterInput!) {
    ...FactTree_data @arguments(scope: $scope, filter: $filter)
  }
`;

/** Node ids: `p:<key>`, `personal`, `c:<card id>`, `o:<organisation>`, `everywhere`, `import`, `directories`. */
export const nodeOf = (s: TreeSel): string => {
  switch (s.kind) {
    case "project":
      return `p:${s.key}`;
    case "card":
      return `c:${s.id}`;
    case "org":
      return `o:${s.name}`;
    default:
      return s.kind;
  }
};

function selOf(id: string): TreeSel {
  if (id.startsWith("p:")) return { kind: "project", key: id.slice(2) };
  if (id.startsWith("c:")) return { kind: "card", id: id.slice(2) };
  if (id.startsWith("o:")) return { kind: "org", name: id.slice(2) };
  return { kind: id as "personal" | "everywhere" | "import" | "directories" };
}

type Counts = FactTree_data$data["factCounts"];
type Card = FactTree_data$data["memoryCards"]["items"][number];

export const groupCount = (c: Counts | null | undefined, group: "OWN" | "ORGANISATION" | "PERSONAL" | "EVERYWHERE") => c?.byGroup.find((g) => g.group === group)?.count ?? 0;

export interface FactTreeProps {
  scope: FactsFilter["scope"];
  /** Group counts follow the filter; a card's counter is the facts it renders, whatever the filter. */
  filter: FactsFilter;
  selected: string | null;
  onSelect: (node: TreeSel) => void;
  onOpen?: (node: TreeSel) => void;
  refetchKey?: number;
}

export function FactTree(p: FactTreeProps) {
  const env = useRelayEnvironment();
  const input = toFactFilterInput(p.filter);
  const vars = { scope: input.scope as { project?: string; org?: string }, filter: input as unknown as FactFilterInput };
  const varsKey = JSON.stringify(vars);
  const [read, setRead] = useState<{ key: string; data: FactTreeQuery$data | "failed" } | null>(null);
  const [again, setAgain] = useState(0);
  const failed = read?.data === "failed";

  useEffect(() => {
    if (!failed) return;
    let was = session.get();
    return session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && was !== "signedIn") setAgain((n) => n + 1);
      was = now;
    });
  }, [failed]);

  useEffect(() => {
    let live = true;
    let sub: { dispose: () => void } | undefined;
    const v = JSON.parse(varsKey) as typeof vars;
    const op = createOperationDescriptor(getRequest(treeQuery), v);
    const kept = env.retain(op);
    const network = again > 0 || (p.refetchKey ?? 0) > 0;
    fetchQuery<FactTreeQuery>(env, treeQuery, v, { fetchPolicy: network ? "network-only" : "store-or-network" })
      .toPromise()
      .then(
        () => {
          if (!live) return;
          const snap = env.lookup(op.fragment);
          setRead({ key: varsKey, data: snap.data as FactTreeQuery$data });
          sub = env.subscribe(snap, (next) => live && setRead({ key: varsKey, data: next.data as FactTreeQuery$data }));
        },
        () => live && setRead({ key: varsKey, data: "failed" }),
      );
    return () => {
      live = false;
      sub?.dispose();
      kept.dispose();
    };
  }, [env, varsKey, again, p.refetchKey]);

  if (read === null || read.key !== varsKey) return <Skeleton variant="tree" label={t("facts.frame.loading")} />;
  if (read.data === "failed")
    return (
      <div className="ah-inspector__section">
        <InlineStatus tone="error">{t("facts.frame.failed")}</InlineStatus>
        <Button onClick={() => setAgain((n) => n + 1)}>{t("common.retry")}</Button>
      </div>
    );
  return <TreeBody {...p} data={read.data} />;
}

function TreeBody(p: FactTreeProps & { data: FactTree_data$key }) {
  const d = useFragment(factTreeFragment, p.data);
  const projects = useStore(projectList);
  const [closed, setClosed] = useState<Set<string>>(new Set());
  const counts = d.factCounts;
  const cards = d.memoryCards.items;

  useEffect(() => {
    const labels = cardLabels.get();
    if (cards.every((c) => labels[c.id] === c.slug)) return;
    cardLabels.set({ ...labels, ...Object.fromEntries(cards.map((c) => [c.id, c.slug])) });
  }, [cards]);

  const cardNode = (c: Card): TreeNode => ({
    id: nodeOf({ kind: "card", id: c.id }),
    label: c.slug,
    icon: "article",
    count: c.facts,
    end: c.differs ? (
      <Chip tone="warning" icon="compare" title={t("facts.frame.differsTitle")}>
        {t("facts.frame.differs")}
      </Chip>
    ) : undefined,
  });
  const orgCard = (c: Card) => c.work && c.project === null;
  const ownCards = p.scope.org ? cards : cards.filter((c) => !orgCard(c));
  const orgCards = p.scope.org ? [] : cards.filter(orgCard);

  const scopeProject = p.scope.project ? (projects?.items.find((x) => x.key === p.scope.project) ?? cards.find((c) => c.project?.key === p.scope.project)?.project) : null;
  const work = p.scope.org !== null || (scopeProject?.work ?? false);
  const root: TreeNode = p.scope.project
    ? {
        id: nodeOf({ kind: "project", key: p.scope.project }),
        label: scopeProject?.name ?? p.scope.project,
        color: scopeProject?.confirmed ? (scopeProject.colourSlot ?? null) : null,
        unconfirmed: scopeProject ? !scopeProject.confirmed : undefined,
        work: scopeProject?.work,
        count: groupCount(counts, "OWN"),
        children: ownCards.map(cardNode),
      }
    : p.scope.org
      ? { id: nodeOf({ kind: "org", name: p.scope.org }), label: p.scope.org, icon: "group" as const, work: true, color: null, count: groupCount(counts, "OWN"), children: ownCards.map(cardNode) }
      : { id: nodeOf({ kind: "personal" }), label: t("facts.frame.personal"), icon: "user" as const, count: groupCount(counts, "OWN"), children: ownCards.map(cardNode) };

  // Shown whenever its group counts or a card of it is seen; named after the organisation its cards carry, never
  // without a name.
  const orgCount = groupCount(counts, "ORGANISATION");
  const orgName = orgCards[0]?.orgName ?? (work && !p.scope.org ? cards.find((c) => c.work)?.orgName : undefined);
  const showOrg = !p.scope.org && orgName !== undefined && (orgCards.length > 0 || orgCount > 0);
  const nodes: TreeNode[] = [
    root,
    ...(showOrg ? [{ id: nodeOf({ kind: "org", name: orgName }), label: orgName, icon: "group" as const, color: null, work: true, count: orgCount, children: orgCards.map(cardNode) }] : []),
    ...(work ? [] : [{ id: nodeOf({ kind: "everywhere" }), label: t("facts.frame.everywhere"), icon: "bookmark" as const, count: groupCount(counts, "EVERYWHERE") }]),
    { id: nodeOf({ kind: "import" }), label: t("facts.frame.import"), icon: "import" },
    { id: nodeOf({ kind: "directories" }), label: t("facts.frame.directories"), icon: "folder" },
  ];
  const expanded = new Set(nodes.filter((n) => n.children?.length && !closed.has(n.id)).map((n) => n.id));

  return (
    <Tree
      label={t("facts.frame.tree")}
      nodes={nodes}
      selectedId={p.selected}
      onSelect={(id) => p.onSelect(selOf(id))}
      expanded={expanded}
      onExpand={(id, open) => {
        const next = new Set(closed);
        if (open) next.delete(id);
        else next.add(id);
        setClosed(next);
      }}
      onOpen={(n) => (p.onOpen ? p.onOpen(selOf(n.id)) : p.onSelect(selOf(n.id)))}
    />
  );
}

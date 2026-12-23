import { startTransition, useContext, useEffect, useRef } from "react";
import { graphql, useLazyLoadQuery, usePaginationFragment } from "react-relay";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { changeBus } from "../../shell/changeBus";
import { Attempt, readOptions } from "../../tasks/card/attempt";
import { setAsOf } from "../../tasks/card/AsOfControl";
import { provenanceOf } from "../../tasks/card/writes";
import { Button } from "../../ui/Button";
import { EmptyState } from "../../ui/EmptyState";
import { HistoryEntry, type HistoryChange } from "../../ui/HistoryEntry";
import type { FactHistoryTabPaginationQuery } from "./__generated__/FactHistoryTabPaginationQuery.graphql";
import type { FactHistoryTabQuery } from "./__generated__/FactHistoryTabQuery.graphql";
import type { FactHistoryTab_query$data, FactHistoryTab_query$key } from "./__generated__/FactHistoryTab_query.graphql";
import type { FactScope } from "./useFactEdit";

export const factHistoryPage = 20;

const pageQuery = graphql`
  query FactHistoryTabQuery($displayId: String!, $scope: FactScopeInput!) {
    ...FactHistoryTab_query
  }
`;

// `node(id)` answers null for a fact, so the next page is read through `fact(displayId, scope)`.
const fragment = graphql`
  fragment FactHistoryTab_query on Query @refetchable(queryName: "FactHistoryTabPaginationQuery") @argumentDefinitions(count: { type: "Int", defaultValue: 20 }, cursor: { type: "String" }) {
    fact(displayId: $displayId, scope: $scope) {
      rowId
      displayId
      chain(cap: 20) {
        newer {
          displayId
        }
      }
      history(first: $count, after: $cursor) @connection(key: "FactHistoryTab_history") {
        totalCount
        edges {
          node {
            seq
            op
            by {
              at
              agent
              session
              account
              model
              tokens
            }
            changes {
              field
              from
              to
            }
          }
        }
      }
    }
  }
`;

type Node = NonNullable<FactHistoryTab_query$data["fact"]>["history"]["edges"][number]["node"];

type Key = Parameters<typeof t>[0];
const named: Record<string, Key> = {
  text: "facts.card.text",
  why: "facts.card.why",
  howToApply: "facts.card.how",
  kind: "facts.history.field.kind",
  verifiedAt: "facts.card.verifiedField",
  checkedAt: "facts.history.field.checkedAt",
  checkId: "facts.history.field.checkId",
  checkArgs: "facts.history.field.checkArgs",
  isStale: "facts.history.field.isStale",
  staleReason: "facts.history.field.staleReason",
  staleAt: "facts.history.field.staleAt",
  validFrom: "facts.card.validFromField",
  validTo: "facts.card.validToField",
  retireReason: "facts.history.field.retireReason",
  mergedIntoId: "facts.history.field.mergedInto",
  projectId: "facts.history.field.project",
};
/** Columns every save touches. */
const quiet = new Set(["updatedAt", "normalizedHash", "revision", "orgId"]);
const longText = new Set(["text", "why", "howToApply"]);
const iso = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/;
const words = (field: string) => field.replace(/([a-z0-9])([A-Z])/g, "$1 $2").toLowerCase();
const nameOf = (field: string) => (named[field] ? t(named[field]) : words(field));

const valueOf = (v: string | null) => {
  if (v === null || v === "") return t("facts.card.none");
  if (v === "true" || v === "false") return t(v === "true" ? "facts.history.yes" : "facts.history.no");
  if (!iso.test(v)) return v;
  const d = new Date(v);
  return Number.isNaN(d.getTime()) ? v : formatDateTime(d);
};

/** The change log writes only "create" and "update", so the kind is read from the changed fields. */
export function factKindOf(n: Pick<Node, "op" | "changes">, next: string | null = null): string {
  if (n.op.toLowerCase() === "create") return t("facts.history.create");
  const has = (...f: string[]) => n.changes.some((c) => f.includes(c.field));
  // Closed out with no retire reason while a newer fact exists: a supersede.
  if (has("validTo") && !has("retireReason", "mergedIntoId") && next) return t("facts.history.supersededBy", { id: next });
  return t(kindKeyOf(has));
}

function kindKeyOf(has: (...f: string[]) => boolean): Key {
  if (has("validTo", "retireReason", "mergedIntoId")) return "facts.history.retire";
  if (has("text", "why", "howToApply")) return "facts.history.edit";
  if (has("verifiedAt")) return "facts.history.verify";
  if (has("checkedAt")) return "facts.history.check";
  if (has("isStale", "staleReason", "staleAt")) return "facts.history.stale";
  return "facts.history.update";
}

export function factChangesOf(n: Pick<Node, "op" | "changes">, next: string | null = null): HistoryChange[] {
  const fields: HistoryChange[] = n.changes
    .filter((c) => !quiet.has(c.field))
    .map((c) => (longText.has(c.field) ? { field: nameOf(c.field), diff: { from: c.from ?? "", to: c.to ?? "" } } : { field: nameOf(c.field), from: valueOf(c.from ?? null), to: valueOf(c.to ?? null) }));
  return [{ field: factKindOf(n, next) }, ...fields];
}

function History({ query, asOf }: { query: FactHistoryTab_query$key; asOf: string | null }) {
  const { data, hasNext, loadNext, isLoadingNext, refetch } = usePaginationFragment<FactHistoryTabPaginationQuery, FactHistoryTab_query$key>(fragment, query);
  const fact = data.fact;
  const rowId = useRef(fact?.rowId);
  rowId.current = fact?.rowId;
  const again = useRef(refetch);
  again.current = refetch;
  useEffect(
    () =>
      changeBus.on((e) => {
        if (e.truncated || (e.entity === "fact" && e.entityId === rowId.current)) startTransition(() => void again.current({}, { fetchPolicy: "network-only" }));
      }),
    [],
  );
  if (!fact) return <EmptyState icon="bookmark" title={t("facts.history.missing")} />;
  const entries = fact.history.edges.map((e) => e.node);
  const total = fact.history.totalCount;
  const asOfMs = asOf === null ? null : new Date(asOf).getTime();
  const selected = asOfMs === null ? -1 : entries.findIndex((n) => new Date(n.by.at).getTime() <= asOfMs);
  const label = t("facts.history.label", { id: fact.displayId });
  return (
    <section className="flex flex-col gap-2 p-3" aria-label={label}>
      <div className="flex items-center">
        <span className="ah-secondary ml-auto">{t("tasksCard.history.count", { shown: entries.length, total })}</span>
      </div>
      {entries.length === 0 ? (
        <p className="ah-secondary">{t("facts.history.none")}</p>
      ) : (
        <ul className="flex flex-col" aria-label={label}>
          {entries.map((n, i) => (
            <HistoryEntry
              key={n.seq}
              at={formatDateTime(new Date(n.by.at), true)}
              by={{ ...provenanceOf(n.by), at: undefined, tokens: n.by.tokens ?? null }}
              changes={factChangesOf(n, fact.chain.newer[0]?.displayId ?? null)}
              current={i === 0}
              selected={i === selected}
              onViewAsOf={() => setAsOf(i === selected ? null : n.by.at)}
            />
          ))}
        </ul>
      )}
      {hasNext && (
        <div>
          <Button small variant="ghost" disabled={isLoadingNext} onClick={() => loadNext(factHistoryPage)}>
            {t("tasksCard.history.more", { n: total - entries.length })}
          </Button>
        </div>
      )}
    </section>
  );
}

export function FactHistoryTab({ displayId, scope, asOf }: { displayId: string; scope: FactScope; asOf: string | null }) {
  const data = useLazyLoadQuery<FactHistoryTabQuery>(pageQuery, { displayId, scope }, readOptions(useContext(Attempt)));
  if (!data) return <EmptyState icon="bookmark" title={t("facts.card.missing", { id: displayId })} />;
  return <History query={data} asOf={asOf} />;
}

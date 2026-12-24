import { startTransition, useContext, useEffect, useRef, useState } from "react";
import { graphql, useLazyLoadQuery, usePaginationFragment } from "react-relay";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { statusOrder } from "@agentshub/core/tasks/vocab";
import { changeBus } from "../../shell/changeBus";
import { Button } from "../../ui/Button";
import { Chip } from "../../ui/Chip";
import { EmptyState } from "../../ui/EmptyState";
import { HistoryEntry, type HistoryChange } from "../../ui/HistoryEntry";
import { SegmentedControl } from "../../ui/SegmentedControl";
import type { HistoryTabPaginationQuery } from "./__generated__/HistoryTabPaginationQuery.graphql";
import type { HistoryTabQuery } from "./__generated__/HistoryTabQuery.graphql";
import type { HistoryTab_task$data, HistoryTab_task$key } from "./__generated__/HistoryTab_task.graphql";
import { fieldValue } from "../fieldValue";
import { Attempt, readOptions } from "./attempt";
import { setAsOf } from "./AsOfControl";
import { provenanceOf } from "./writes";

export const historyPage = 20;

const pageQuery = graphql`
  query HistoryTabQuery($code: String!) {
    task(displayId: $code) {
      ...HistoryTab_task
    }
  }
`;

const fragment = graphql`
  fragment HistoryTab_task on Task @refetchable(queryName: "HistoryTabPaginationQuery") @argumentDefinitions(count: { type: "Int", defaultValue: 20 }, cursor: { type: "String" }, field: { type: "String" }, author: { type: "AuthorKind" }) {
    rowId
    displayId
    history(first: $count, after: $cursor, field: $field, author: $author) @connection(key: "HistoryTab_history", filters: ["field", "author"]) {
      totalCount
      edges {
        node {
          seq
          kind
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
          text
          cause
          marker
        }
      }
    }
  }
`;

type Node = HistoryTab_task$data["history"]["edges"][number]["node"];
type AuthorChoice = "all" | "owner" | "agent";

/** The task's own columns; a label, a link or a note has no field. */
const filterFields = ["title", "status", "priority", "description", "design", "acceptance", "deferUntil", "dueAt"] as const;
const longText = new Set(["description", "design", "acceptance"]);
const named: Record<string, Parameters<typeof t>[0]> = {
  title: "tasksCard.field.title",
  description: "tasksCard.field.description",
  design: "tasksCard.field.design",
  acceptance: "tasksCard.field.acceptance",
  deferUntil: "tasksCard.field.deferUntil",
  dueAt: "tasksCard.field.dueAt",
  priority: "tasksCard.field.priority",
  status: "tasksCard.field.status",
  type: "tasksCard.field.type",
  size: "tasksCard.field.size",
  hours: "tasksCard.field.hours",
};
const fieldName = (f: string) => (named[f] ? t(named[f]) : f);

function valueOf(field: string, v: string | null): string {
  if (v === null) return t("tasksCard.field.empty");
  if (field === "status" && (statusOrder as readonly string[]).includes(v)) return t(`uiList.status.${v as (typeof statusOrder)[number]}`);
  return fieldValue(field, v);
}

export function changesOf(n: Pick<Node, "kind" | "op" | "changes" | "text" | "cause"> & { marker?: string | null }): HistoryChange[] {
  const own = rowChanges(n);
  return n.marker === "undo" || n.marker === "redo" ? [...own, { field: t("tasksCard.history.marker"), note: t(`tasksCard.history.marker.${n.marker}`) }] : own;
}

function rowChanges(n: Pick<Node, "kind" | "op" | "changes" | "text" | "cause">): HistoryChange[] {
  switch (n.kind) {
    case "note": {
      const text = n.text ?? "";
      const note = n.op === "hidden" ? t("tasksCard.history.noteHidden", { text }) : n.op === "shown" ? t("tasksCard.history.noteShown", { text }) : text;
      return [{ field: t("tasksCard.history.note"), note }];
    }
    case "label":
      return [{ field: t("tasksCard.history.labelField"), note: n.text ?? n.op }];
    case "link":
      return [{ field: t("tasksCard.history.link"), note: n.text ?? n.op }];
    case "readiness": {
      const blocked = n.op === "blocked";
      const note = n.cause ? t(blocked ? "tasksCard.history.blockedBy" : "tasksCard.history.unblockedBy", { code: n.cause }) : t(blocked ? "tasksCard.history.blocked" : "tasksCard.history.unblocked");
      return [{ field: t("tasksCard.history.readiness"), note }];
    }
    default:
      return n.changes.map((c) =>
        longText.has(c.field) ? { field: fieldName(c.field), diff: { from: c.from ?? "", to: c.to ?? "" } } : { field: fieldName(c.field), from: valueOf(c.field, c.from ?? null), to: valueOf(c.field, c.to ?? null) },
      );
  }
}

function History({ task, asOf }: { task: HistoryTab_task$key; asOf: string | null }) {
  const { data, hasNext, loadNext, isLoadingNext, refetch } = usePaginationFragment<HistoryTabPaginationQuery, HistoryTab_task$key>(fragment, task);
  const [field, setField] = useState<string | null>(null);
  const [author, setAuthor] = useState<AuthorChoice>("all");
  const live = useRef({ field, author, rowId: data.rowId });
  live.current = { field, author, rowId: data.rowId };

  const read = (f: string | null, a: AuthorChoice, fetchPolicy: "store-and-network" | "network-only") =>
    startTransition(() => {
      refetch({ field: f, author: a === "all" ? null : (a.toUpperCase() as "OWNER" | "AGENT") }, { fetchPolicy });
    });
  const reader = useRef(read);
  reader.current = read;
  // A new version that arrives while the tab is open reads the first page again, under the filters in force.
  useEffect(
    () =>
      changeBus.on((e) => {
        if (e.truncated || (e.entity === "task" && e.entityId === live.current.rowId)) reader.current(live.current.field, live.current.author, "network-only");
      }),
    [],
  );

  const entries = data.history.edges.map((e) => e.node);
  const total = data.history.totalCount;
  const unfiltered = field === null && author === "all";
  const asOfMs = asOf === null ? null : new Date(asOf).getTime();
  // The newest change at or before the moment; a note does not change the card.
  const selected = asOfMs === null ? -1 : entries.findIndex((n) => n.kind !== "note" && new Date(n.by.at).getTime() <= asOfMs);

  return (
    <section className="flex flex-col gap-2 p-3" aria-label={t("tasksCard.history.label", { code: data.displayId })}>
      <div className="flex flex-wrap items-center gap-2">
        <div className="flex flex-wrap items-center gap-1" role="group" aria-label={t("tasksCard.history.fieldFilter")}>
          {filterFields.map((f) => (
            <Chip
              key={f}
              icon={false}
              pressed={field === f}
              onClick={() => {
                const next = field === f ? null : f;
                setField(next);
                read(next, author, "store-and-network");
              }}
            >
              {fieldName(f)}
            </Chip>
          ))}
        </div>
        <SegmentedControl<AuthorChoice>
          label={t("tasksCard.history.authorFilter")}
          items={[
            { id: "all", label: t("tasksCard.history.author.all") },
            { id: "owner", label: t("tasksCard.history.author.owner") },
            { id: "agent", label: t("tasksCard.history.author.agent") },
          ]}
          value={author}
          onChange={(a) => {
            setAuthor(a);
            read(field, a, "store-and-network");
          }}
        />
        <span className="ah-secondary ml-auto">{t("tasksCard.history.count", { shown: entries.length, total })}</span>
      </div>
      {entries.length === 0 ? (
        <p className="ah-secondary">{t("tasksCard.history.none")}</p>
      ) : (
        <ul className="flex flex-col" aria-label={t("tasksCard.history.label", { code: data.displayId })}>
          {entries.map((n, i) => (
            <HistoryEntry
              key={n.seq}
              at={formatDateTime(new Date(n.by.at), true)}
              by={{ ...provenanceOf(n.by), at: undefined, tokens: n.by.tokens ?? null }}
              changes={changesOf(n)}
              current={unfiltered && i === 0}
              selected={i === selected}
              onViewAsOf={() => setAsOf(i === selected ? null : n.by.at)}
            />
          ))}
        </ul>
      )}
      {hasNext && (
        <div>
          <Button small variant="ghost" disabled={isLoadingNext} onClick={() => loadNext(historyPage)}>
            {t("tasksCard.history.more", { n: total - entries.length })}
          </Button>
        </div>
      )}
    </section>
  );
}

export function HistoryTab({ code, asOf }: { code: string; asOf: string | null }) {
  const data = useLazyLoadQuery<HistoryTabQuery>(pageQuery, { code }, readOptions(useContext(Attempt)));
  if (!data.task) return <EmptyState icon="task" title={t("tasksCard.missing", { code })} />;
  return <History task={data.task} asOf={asOf} />;
}

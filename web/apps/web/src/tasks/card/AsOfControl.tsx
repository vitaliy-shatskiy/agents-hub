import { useMemo } from "react";
import { graphql } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { location$, navigate } from "../../routes";
import { AsOfControl as RecordAsOfControl } from "../../ui/AsOfControl";
import { TabBar } from "../../ui/TabBar";
import type { AsOfControlQuery } from "./__generated__/AsOfControlQuery.graphql";
import { useTaskRead } from "./useTaskRead";

// Re-exported so the card's callers import them from here.
export { asOfFromSearch, showMoment } from "../../ui/AsOfControl";

const versionsQuery = graphql`
  query AsOfControlQuery($code: String!) {
    task(displayId: $code) {
      rowId
      createdAt
      history(first: 100) {
        totalCount
        edges {
          node {
            seq
            kind
            by {
              at
              agent
            }
          }
        }
      }
    }
  }
`;

export function setAsOf(at: string | null): void {
  const [path = "", search = ""] = location$.get().split("?");
  const p = new URLSearchParams(search);
  if (at === null) p.delete("asof");
  else p.set("asof", at);
  const q = p.toString();
  navigate(q ? `${path}?${q}` : path);
}

export type CardSection = "details" | "history";

/** Offers the moments the card changed (a note does not change it), and says when the read holds only the newest
 * 100 changes. */
function TaskAsOfControl({ code, asOf, active = true }: { code: string; asOf: string | null; active?: boolean }) {
  const data = useTaskRead<AsOfControlQuery>(versionsQuery, { code });
  const task = data?.task ?? null;
  const versions = useMemo(() => (task?.history.edges ?? []).filter((e) => e.node.kind !== "note").map((e) => ({ seq: e.node.seq, at: e.node.by.at, label: e.node.by.agent ?? "owner" })), [task]);
  return <RecordAsOfControl at={asOf} versions={versions} createdAt={task?.createdAt ?? null} recordLabel={code} onChange={setAsOf} active={active} olderNotLoaded={task !== null && task.history.edges.length < task.history.totalCount} />;
}

export function CardToolbar({ code, asOf, section, onSection, active }: { code: string; asOf: string | null; section: CardSection; onSection: (s: CardSection) => void; active: boolean }) {
  return (
    <div className="ah-island__header ah-island__header--ruled sticky top-0" style={{ background: "var(--bg-island)", zIndex: 1 }}>
      <TabBar
        label={t("tasksCard.tab.label")}
        tabs={[
          { id: "details", label: t("tasksCard.tab.details") },
          { id: "history", label: t("tasksCard.tab.history") },
        ]}
        active={section}
        onSelect={(id) => onSection(id as CardSection)}
      />
      <div className="ml-auto">
        <TaskAsOfControl code={code} asOf={asOf} active={active} />
      </div>
    </div>
  );
}

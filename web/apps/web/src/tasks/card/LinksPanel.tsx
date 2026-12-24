import { WriteButton } from "../../shell/WriteButton";
import { useState } from "react";
import { graphql, useFragment, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { fromGql } from "@agentshub/core/tasks/vocab";
import { Chip } from "../../ui/Chip";
import { LinkList, type LinkRow } from "../../ui/LinkList";
import { Icon, InlineStatus } from "../../ui/ui";
import { openTask } from "../tabs";
import type { LinksPanel_task$key } from "./__generated__/LinksPanel_task.graphql";
import type { LinksPanelRemoveMutation } from "./__generated__/LinksPanelRemoveMutation.graphql";
import { commit, reasonOf, withFreshRevision } from "./writes";

/** The link types that affect readiness, in display order. */
export const readinessTypes = ["blocks", "parent-child", "waits-for", "conditional-blocks"] as const;

const fragment = graphql`
  fragment LinksPanel_task on Task {
    id
    revision
    displayId
    links(first: 100) {
      totalCount
      items {
        linkId
        type
        outgoing
        readiness
        otherDisplayId
        other {
          id
          displayId
          title
          status
          work
          project {
            colourSlot
          }
        }
      }
    }
  }
`;

const removeMutation = graphql`
  mutation LinksPanelRemoveMutation($id: ID!, $revision: Long!, $linkId: Long!) {
    removeTaskLink(id: $id, revision: $revision, linkId: $linkId) {
      id
      revision
      isBlocked
      status
      blockedReason
      ...LinksPanel_task
    }
  }
`;

/** A task the card's scope may not see shows its id only. */
export function LinksPanel({ task, onAdd, readOnly }: { task: LinksPanel_task$key; onAdd: () => void; readOnly?: boolean }) {
  const env = useRelayEnvironment();
  const d = useFragment(fragment, task);
  const [error, setError] = useState<string | null>(null);
  const visible: LinkRow[] = [];
  const hidden: { id: number; type: string; outgoing: boolean; readiness: boolean; code: string }[] = [];
  for (const l of d.links.items) {
    if (l.other)
      visible.push({
        id: l.linkId,
        type: l.type,
        outgoing: l.outgoing,
        readiness: l.readiness,
        code: l.other.displayId,
        title: l.other.title,
        status: fromGql(l.other.status),
        color: l.other.project.colourSlot ?? null,
        work: l.other.work,
      });
    else hidden.push({ id: l.linkId, type: l.type, outgoing: l.outgoing, readiness: l.readiness, code: l.otherDisplayId });
  }
  // The readiness types first in their fixed order, then the others by type.
  const rank = (h: (typeof hidden)[number]) => (h.readiness ? (readinessTypes as readonly string[]).indexOf(h.type) + 1 || readinessTypes.length + 1 : readinessTypes.length + 2);
  hidden.sort((a, b) => rank(a) - rank(b) || a.type.localeCompare(b.type));
  const remove = (linkId: number) => {
    setError(null);
    withFreshRevision(env, d.id, d.revision, (revision) => commit<LinksPanelRemoveMutation>(env, removeMutation, { id: d.id, revision, linkId })).catch((e: unknown) => setError(t("tasksCard.links.failed", { reason: reasonOf(e) })));
  };
  return (
    <section className="ah-slot" aria-label={t("tasksCard.links.title")}>
      <div className="ah-slot__head">
        <h4 className="ah-slot__title">{t("tasksCard.links.title")}</h4>
        <span className="ah-slot__rule" />
        {!readOnly && (
          <WriteButton variant="ghost" small icon="add" kbd={t("tasksCard.links.addKey")} onClick={onAdd}>
            {t("tasksCard.links.add")}
          </WriteButton>
        )}
      </div>
      <LinkList links={visible} total={d.links.totalCount - hidden.length} onOpen={(code) => openTask(code)} onRemove={readOnly ? undefined : remove} readOnly={readOnly} />
      {hidden.length > 0 && (
        <ul className="ah-links" aria-label={t("tasksCard.links.hidden")}>
          {hidden.map((l) => (
            <li key={l.id} className="ah-links__row" title={t("tasksCard.links.hiddenTip")}>
              <Icon name={l.outgoing ? "arrow-right" : "arrow-left"} size={12} label={l.outgoing ? t("uiRecord.links.outgoing") : t("uiRecord.links.incoming")} />
              <span className="ah-mono">{l.type}</span>
              {l.readiness && (
                <Chip icon="lock" title={t("uiRecord.links.readinessTip")}>
                  {t("uiRecord.links.readiness")}
                </Chip>
              )}
              <span className="ah-mono">{l.code}</span>
            </li>
          ))}
        </ul>
      )}
      {error && <InlineStatus tone="error">{error}</InlineStatus>}
    </section>
  );
}

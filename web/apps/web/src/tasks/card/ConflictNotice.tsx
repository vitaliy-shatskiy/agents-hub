import { t } from "@agentshub/core/i18n/t";
import { sessionLabel, type ProvenanceProps } from "../../ui/Note";
import { Banner } from "../../ui/ui";

/** Nothing is saved until one is picked. */
export function ConflictNotice({ by, onReview, onKeepMine, onTakeTheirs }: { by: ProvenanceProps; onReview: () => void; onKeepMine: () => void; onTakeTheirs: () => void }) {
  const text = by.session ? t("tasksCard.conflict.text", { who: by.who, session: sessionLabel(by.session) }) : t("tasksCard.conflict.textNoSession", { who: by.who });
  return (
    <Banner
      tone="warning"
      actions={[
        { label: t("tasksCard.conflict.review"), onClick: onReview },
        { label: t("tasksCard.conflict.keepMine"), onClick: onKeepMine },
        { label: t("tasksCard.conflict.takeTheirs"), onClick: onTakeTheirs },
      ]}
    >
      {text}
    </Banner>
  );
}

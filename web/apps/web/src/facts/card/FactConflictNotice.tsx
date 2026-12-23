import { t } from "@agentshub/core/i18n/t";
import { Banner } from "../../ui/ui";
import type { FactEditNotice } from "./useFactEdit";

/** Nothing is saved until Review, Keep mine or Take theirs is picked. */
export function FactConflictNotice({ notice, onReview, onKeepMine, onTakeTheirs }: { notice: FactEditNotice; onReview: () => void; onKeepMine: () => void; onTakeTheirs: () => void }) {
  const by = notice.by;
  const text = notice.successor ? t("facts.card.reworded", { who: by.who, id: notice.successor }) : by.session ? t("tasksCard.conflict.text", { who: by.who, session: by.session }) : t("tasksCard.conflict.textNoSession", { who: by.who });
  return (
    <Banner
      tone="warning"
      actions={[
        { label: t("tasksCard.conflict.review"), onClick: onReview },
        { label: t("tasksCard.conflict.keepMine"), onClick: onKeepMine },
        { label: t("tasksCard.conflict.takeTheirs"), onClick: onTakeTheirs },
      ]}
    >
      <p>{text}</p>
      {notice.successorText && <p>{notice.successorText}</p>}
    </Banner>
  );
}

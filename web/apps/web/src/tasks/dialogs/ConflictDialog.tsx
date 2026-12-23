import { useEffect, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { ConflictField, type ConflictChoice } from "../../ui/ConflictField";
import { Dialog } from "../../ui/Dialog";
import type { ProvenanceProps } from "../../ui/Note";
import { InlineStatus } from "../../ui/ui";
import "./conflict.css";

export function ConflictDialog({
  open,
  field,
  text,
  mine,
  theirs,
  mineBy,
  theirsBy,
  onApply,
  onClose,
}: {
  open: boolean;
  field: string;
  text: boolean;
  mine: string;
  theirs: string;
  mineBy: ProvenanceProps;
  theirsBy: ProvenanceProps;
  onApply: (choice: ConflictChoice, merged: string) => void;
  onClose: () => void;
}) {
  const [choice, setChoice] = useState<ConflictChoice | null>(null);
  const [merged, setMerged] = useState(mine);
  const [tried, setTried] = useState(false);
  useEffect(() => {
    if (!open) return;
    setChoice(null);
    setMerged(mine);
    setTried(false);
  }, [open, mine]);
  const apply = () => {
    setTried(true);
    if (choice) onApply(choice, merged);
  };
  return (
    <Dialog title={t("tasksCard.conflict.title", { field })} open={open} onClose={onClose} primary={{ label: t("tasksCard.conflict.apply"), kbd: t("tasksCard.edit.saveKey"), onPress: apply }}>
      <div className="ah-conflict-dialog">
        <ConflictField
          field={field}
          mine={mine || t("tasksCard.conflict.empty")}
          theirs={theirs || t("tasksCard.conflict.empty")}
          mineBy={mineBy}
          theirsBy={theirsBy}
          text={text}
          choice={choice}
          onChoice={setChoice}
          merged={merged}
          onMerged={setMerged}
        />
        {tried && !choice && <InlineStatus tone="warning">{t("tasksCard.conflict.pick", { field })}</InlineStatus>}
      </div>
    </Dialog>
  );
}

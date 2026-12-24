import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { ConflictField, type ConflictChoice } from "../ui/ConflictField";
import { Dialog } from "../ui/Dialog";
import type { ProvenanceProps } from "../ui/Note";
import { InlineStatus } from "../ui/ui";
import type { UndoDirection } from "./undoKeys";
import { lineKey, type UndoLine, type UndoPreview } from "./useUndo";
import "../tasks/dialogs/conflict.css";

const owner: ProvenanceProps = { who: "owner", kind: "owner" };

const byOf = (l: UndoLine): ProvenanceProps => ({
  who: l.currentBy?.agent ?? t("undo.current"),
  kind: l.currentBy?.agent && l.currentBy.agent !== "owner" ? "agent" : "owner",
  session: l.currentBy?.session ?? null,
  at: l.currentBy?.at ? formatDateTime(new Date(l.currentBy.at)) : undefined,
});

/** A conflict line reverts only when "Undo this too" is chosen; a line that cannot be undone says why. */
export function UndoPreviewDialog({
  direction,
  preview,
  choices,
  busy,
  onChoice,
  onApply,
  onClose,
}: {
  direction: UndoDirection;
  preview: UndoPreview;
  choices: Record<string, ConflictChoice>;
  busy: boolean;
  onChoice: (line: UndoLine, c: ConflictChoice) => void;
  onApply: () => void;
  onClose: () => void;
}) {
  const undo = direction === "undo";
  // The wide conflict dialog only when a line shows two sides.
  const sides = preview.steps.some((s) => s.changes.some((l) => l.conflict));
  return (
    <Dialog
      title={t(undo ? "undo.title.undo" : "undo.title.redo")}
      open
      onClose={onClose}
      initialFocus="primary"
      primary={{ label: t(undo ? "undo.apply.undo" : "undo.apply.redo"), kbd: t("undo.applyKey"), disabled: busy, onPress: onApply }}
    >
      <div className={sides ? "ah-conflict-dialog flex flex-col gap-3" : "flex flex-col gap-3"} aria-label={t(undo ? "undo.title.undo" : "undo.title.redo")}>
        {preview.steps.map((step) => (
          <section key={step.writeId} className="flex flex-col gap-2" aria-label={step.changes.map((c) => `${c.taskDisplayId} ${c.text ?? c.field}`).join(", ")}>
            {step.changes.map((line) =>
              !line.conflict ? (
                <p key={lineKey(line)}>
                  <span className="ah-mono">{line.taskDisplayId}</span> {line.text ?? line.field}
                </p>
              ) : (
                <div key={lineKey(line)} className="flex flex-col gap-1">
                  <p>
                    <span className="ah-mono">{line.taskDisplayId}</span> {line.text ?? line.field}
                  </p>
                  <InlineStatus tone="warning">{line.confirmable ? t("undo.conflict") : t("undo.refused", { reason: line.reason ?? "" })}</InlineStatus>
                  <ConflictField
                    field={`${line.taskDisplayId} ${line.field}`}
                    mine={line.result ?? "-"}
                    theirs={line.current ?? "-"}
                    mineBy={owner}
                    theirsBy={byOf(line)}
                    text={false}
                    choice={line.confirmable ? (choices[lineKey(line)] ?? null) : "theirs"}
                    onChoice={(c) => onChoice(line, c)}
                    only={line.confirmable ? undefined : "theirs"}
                    onlyWhy={line.reason ?? undefined}
                    labels={{
                      mine: t("undo.yours"),
                      theirs: t("undo.current"),
                      keepMine: t(undo ? "undo.revert" : "undo.redoRevert"),
                      takeTheirs: t("undo.keep"),
                      kept: t("undo.kept"),
                    }}
                  />
                </div>
              ),
            )}
          </section>
        ))}
        <p className="ah-secondary">{preview.capReached ? t("undo.cap") : preview.more ? t(undo ? "undo.more" : "undo.moreRedo") : t("undo.end")}</p>
      </div>
    </Dialog>
  );
}

import { useEffect, useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { toast } from "../../shell/toasts";
import { commit, reasonOf } from "../../tasks/card/writes";
import { showMoment } from "../../ui/AsOfControl";
import { ConflictField, type ConflictChoice } from "../../ui/ConflictField";
import { Dialog } from "../../ui/Dialog";
import { InlineStatus } from "../../ui/ui";
import type { FactCard_fact$data } from "../card/__generated__/FactCard_fact.graphql";
import { readFact, type FactScope } from "../card/useFactEdit";
import type { ConflictKeep, FactConflictDialogMutation } from "./__generated__/FactConflictDialogMutation.graphql";

const resolveMutation = graphql`
  mutation FactConflictDialogMutation($id: ID!, $keep: ConflictKeep!, $revision: Long!) {
    resolveConflict(id: $id, keep: $keep, revision: $revision) {
      notWritten
      fact {
        id
        revision
      }
    }
  }
`;

type Conflict = NonNullable<FactCard_fact$data["conflict"]>;

/** A back-flow conflict: a file edit applied over a database edit that had not reached the file (D149). */
export function FactConflictDialog({ open, onClose, displayId, scope, conflict }: { open: boolean; onClose: () => void; displayId: string; scope: FactScope; conflict: Conflict }) {
  const env = useRelayEnvironment();
  // A side outside the caller's scope is null: nothing is chosen against a text the user cannot see.
  const hidden = conflict.hubText == null ? t("facts.conflict.hiddenDatabase") : conflict.fileText == null ? t("facts.conflict.hiddenFile") : null;
  const offered: ConflictKeep | null = conflict.choices.includes("DATABASE") ? "DATABASE" : conflict.choices.includes("RETIRE_AGAIN") ? "RETIRE_AGAIN" : null;
  const other = hidden ? null : offered;
  const onlyWhy = hidden ? t("facts.conflict.hiddenOnly", { side: hidden }) : t("facts.conflict.noDatabase");
  const [choice, setChoice] = useState<ConflictChoice>("theirs");
  const [busy, setBusy] = useState(false);
  const [line, setLine] = useState<{ tone: "warning" | "error"; text: string } | null>(null);
  useEffect(() => {
    if (!open) return;
    setChoice("theirs");
    setLine(null);
  }, [open]);
  const keep: ConflictKeep = choice === "mine" && other ? other : "FILE";
  const effect = keep === "FILE" ? t("facts.conflict.effectFile") : keep === "DATABASE" ? t("facts.conflict.effectDatabase") : t("facts.conflict.effectRetire");
  const apply = async () => {
    setBusy(true);
    setLine(null);
    try {
      const r = await commit<FactConflictDialogMutation>(env, resolveMutation, { id: conflict.id, keep, revision: conflict.revision });
      await readFact(env, displayId, scope).catch(() => undefined);
      const left = r.resolveConflict.notWritten;
      if (left.length > 0) {
        setLine({ tone: "warning", text: t("facts.conflict.notWritten", { files: left.join("; ") }) });
        return;
      }
      onClose();
      toast({ tone: "success", title: t("facts.conflict.apply"), text: t("facts.conflict.done", { id: displayId }) });
    } catch (e) {
      setLine({ tone: "error", text: t("facts.conflict.failed", { reason: reasonOf(e) }) });
    } finally {
      setBusy(false);
    }
  };
  const at = showMoment(conflict.detectedAt);
  return (
    <Dialog
      title={t("facts.conflict.title", { id: displayId })}
      open={open}
      onClose={onClose}
      primary={{ label: t("facts.conflict.apply"), disabled: busy, onPress: () => void apply() }}
      footerStart={<span className="ah-secondary">{effect}</span>}
    >
      <ConflictField
        field={t("facts.conflict.field")}
        mine={conflict.hubText ?? t("facts.conflict.hiddenDatabase")}
        theirs={conflict.fileText ?? t("facts.conflict.hiddenFile")}
        mineBy={{ who: t("facts.conflict.hub"), kind: "agent" }}
        theirsBy={{ who: conflict.card.realPath, kind: "agent", at }}
        text={false}
        choice={choice}
        onChoice={(c) => setChoice(c === "merge" ? "theirs" : c)}
        only={other ? undefined : "theirs"}
        onlyWhy={other ? undefined : onlyWhy}
        labels={{
          mine: t("facts.conflict.database"),
          theirs: t("facts.conflict.file"),
          keepMine: other === "RETIRE_AGAIN" ? t("facts.conflict.retireAgain") : t("facts.conflict.useDatabase"),
          takeTheirs: t("facts.conflict.keepFile"),
        }}
      />
      {line && <InlineStatus tone={line.tone}>{line.text}</InlineStatus>}
    </Dialog>
  );
}

import { useEffect, useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { toast } from "../../shell/toasts";
import { commit, isConflict, reasonOf } from "../../tasks/card/writes";
import { Dialog } from "../../ui/Dialog";
import { Textarea } from "../../ui/FieldSlot";
import { InlineStatus } from "../../ui/ui";
import { closedOut, lastBy, readFact, sameWords, successorIn, wordsOf, type FactScope, type FactWords } from "../card/useFactEdit";
import type { RetireDialogMutation, RetireDialogMutation$data } from "./__generated__/RetireDialogMutation.graphql";

const retireMutation = graphql`
  mutation RetireDialogMutation($id: ID!, $revision: Long!, $reason: String, $scope: FactScopeInput!) {
    retireFact(id: $id, revision: $revision, reason: $reason, scope: $scope) {
      leftCards
      fact {
        id
        ...FactCard_fact
      }
    }
  }
`;

export interface RetireTarget {
  id: string;
  displayId: string;
  revision: number;
  /** A resend after CONFLICT goes only while the stored words are still these. */
  words: FactWords;
  cards: readonly string[];
  closed: boolean;
  successor: string | null;
  by: string;
}

/** On CONFLICT the fact is read again: the same words (only the revision moved) are sent once more, else the
 * dialog closes and the card says who changed it. */
export function RetireDialog({ open, onClose, fact, scope, onChanged }: { open: boolean; onClose: () => void; fact: RetireTarget; scope: FactScope; onChanged: (text: string) => void }) {
  const env = useRelayEnvironment();
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (!open) return;
    setReason("");
    setError(null);
  }, [open]);

  const send = (revision: number) => commit<RetireDialogMutation>(env, retireMutation, { id: fact.id, revision, reason: reason.trim() || null, scope });
  const done = (r: RetireDialogMutation$data) => {
    const n = r.retireFact.leftCards.length;
    onClose();
    toast({ tone: "success", title: t("facts.retire.confirm"), text: n === 1 ? t("facts.retire.doneOne", { id: fact.displayId }) : t("facts.retire.done", { id: fact.displayId, n }) });
  };
  const refuse = (who: string, successor: string | null) => {
    onClose();
    onChanged(successor ? t("facts.retire.reworded", { who, id: successor }) : t("facts.retire.changed", { who }));
  };
  const retire = async () => {
    // Retiring a closed-out fact writes nothing, so nothing is sent.
    if (fact.closed) return refuse(fact.by, fact.successor);
    setBusy(true);
    setError(null);
    try {
      try {
        return done(await send(fact.revision));
      } catch (e) {
        if (!isConflict(e)) throw e;
      }
      const now = await readFact(env, fact.displayId, scope);
      if (!closedOut(now) && sameWords(wordsOf(now), fact.words)) return done(await send(now.revision)); // Once: a second CONFLICT is an error.
      refuse(lastBy(now).who, successorIn(now)?.displayId ?? null);
    } catch (e) {
      setError(t("facts.retire.failed", { reason: reasonOf(e) }));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog title={t("facts.retire.title", { id: fact.displayId })} open={open} onClose={onClose} danger initialFocus="cancel" primary={{ label: t("facts.retire.confirm"), disabled: busy, onPress: () => void retire() }}>
      <div className="flex flex-col gap-2">
        {fact.cards.length > 0 ? (
          <>
            <p>{t("facts.retire.leaves")}</p>
            <ul aria-label={t("facts.retire.leaves")}>
              {fact.cards.map((c) => (
                <li key={c} className="ah-mono">
                  {c}
                </li>
              ))}
            </ul>
          </>
        ) : (
          <p>{t("facts.retire.noCards")}</p>
        )}
        <Textarea label={t("facts.retire.reason")} rows={2} value={reason} onChange={(e) => setReason(e.target.value)} />
        {busy && <InlineStatus busy>{t("tasksCard.edit.saving")}</InlineStatus>}
        {error && <InlineStatus tone="error">{error}</InlineStatus>}
      </div>
    </Dialog>
  );
}

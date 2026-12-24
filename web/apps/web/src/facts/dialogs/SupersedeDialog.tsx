import { useEffect, useRef, useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { commit, reasonOf } from "../../tasks/card/writes";
import { Dialog } from "../../ui/Dialog";
import { Textarea } from "../../ui/FieldSlot";
import { InlineStatus } from "../../ui/ui";
import { linesOf, maxLines, superseded, type FactScope, type FactWords } from "../card/useFactEdit";
import type { SupersedeDialogMutation } from "./__generated__/SupersedeDialogMutation.graphql";

const supersedeMutation = graphql`
  mutation SupersedeDialogMutation($id: ID!, $revision: Long!, $text: String!, $why: String, $howToApply: String, $scope: FactScopeInput!) {
    supersedeFact(id: $id, revision: $revision, text: $text, why: $why, howToApply: $howToApply, scope: $scope) {
      fact {
        id
        displayId
        ...FactCard_fact
      }
      superseded {
        id
        ...FactCard_fact
      }
    }
  }
`;

/** The dialog form of Edit (D150); afterwards the tab follows the new id. */
export function SupersedeDialog({ open, onClose, fact, scope }: { open: boolean; onClose: () => void; fact: { id: string; displayId: string; revision: number; words: FactWords; feedback: boolean }; scope: FactScope }) {
  const env = useRelayEnvironment();
  const [d, setD] = useState<FactWords>(fact.words);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const shown = useRef(fact.words);
  shown.current = fact.words;
  useEffect(() => {
    if (!open) return;
    setD(shown.current);
    setError(null);
  }, [open]);
  const lines = linesOf(d.text);
  const bad = lines > maxLines || d.text.trim() === "";
  const go = async () => {
    setBusy(true);
    setError(null);
    try {
      const r = await commit<SupersedeDialogMutation>(env, supersedeMutation, { id: fact.id, revision: fact.revision, text: d.text, why: d.why ?? "", howToApply: d.how ?? "", scope });
      onClose();
      superseded(fact.displayId, r.supersedeFact.fact.displayId);
    } catch (e) {
      setError(t("facts.supersede.failed", { reason: reasonOf(e) }));
    } finally {
      setBusy(false);
    }
  };
  return (
    <Dialog title={t("facts.supersede.title", { id: fact.displayId })} open={open} onClose={onClose} primary={{ label: t("facts.supersede.confirm"), disabled: busy || bad, onPress: () => void go() }}>
      <div className="flex flex-col gap-2">
        <p className="ah-secondary">{t("facts.supersede.hint")}</p>
        <Textarea
          label={t("facts.supersede.text")}
          rows={maxLines}
          value={d.text}
          autoFocus
          invalid={bad}
          hint={lines > maxLines ? t("facts.card.tooLong") : d.text.trim() === "" ? t("facts.card.empty") : t("facts.card.lines", { n: lines })}
          onChange={(e) => setD({ ...d, text: e.target.value })}
        />
        {fact.feedback && (
          <>
            <Textarea label={t("facts.card.why")} rows={2} value={d.why ?? ""} onChange={(e) => setD({ ...d, why: e.target.value || null })} />
            <Textarea label={t("facts.card.how")} rows={2} value={d.how ?? ""} onChange={(e) => setD({ ...d, how: e.target.value || null })} />
          </>
        )}
        {error && <InlineStatus tone="error">{error}</InlineStatus>}
      </div>
    </Dialog>
  );
}

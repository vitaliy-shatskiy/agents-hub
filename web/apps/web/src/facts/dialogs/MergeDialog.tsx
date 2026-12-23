import { useEffect, useRef, useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { stateOf, stepUp, type StepUpTarget } from "../../auth/stepUp";
import { commit, reasonOf } from "../../tasks/BulkBar";
import { Dialog } from "../../ui/Dialog";
import { InlineStatus } from "../../ui/ui";
import type { MergeDialogMutation } from "./__generated__/MergeDialogMutation.graphql";

const mutation = graphql`
  mutation MergeDialogMutation($a: ID!, $b: ID!, $grant: String!) {
    mergeFacts(a: $a, b: $b, grant: $grant) {
      id
      displayId
    }
  }
`;

export interface MergeFact {
  id: string;
  rowId: number;
  displayId: string;
  text: string;
}
/** `merge` is the server's step-up target, sent as it is. */
export interface MergePair {
  a: MergeFact;
  b: MergeFact;
  score: number;
  merge: StepUpTarget;
}

type Step = "idle" | "waiting" | "sending" | "cancelled" | "refused" | "failed" | { error: string };

/** Merge behind a fresh passkey (D96, D112). Cancel while Windows Hello is open aborts the ask and changes
 * nothing. */
export function MergeDialog({ pair, onClose, onMerged }: { pair: MergePair; onClose: () => void; onMerged: (keptDisplayId: string) => void }) {
  const env = useRelayEnvironment();
  const [step, setStep] = useState<Step>("idle");
  const asking = useRef<AbortController | null>(null);
  const gone = useRef(false);
  // The dialog leaves (a scope change, the tab closed): the ask ends and an approved grant is never sent.
  useEffect(() => {
    gone.current = false;
    return () => {
      gone.current = true;
      asking.current?.abort();
    };
  }, []);
  const kept = pair.a.rowId <= pair.b.rowId ? pair.a : pair.b;

  const close = () => {
    if (asking.current) {
      asking.current.abort();
      return;
    }
    if (step === "sending") return; // The grant is spent: the answer decides.
    onClose();
  };
  const confirm = async () => {
    const ctl = new AbortController();
    asking.current = ctl;
    setStep("waiting");
    let grant: string;
    try {
      grant = await stepUp(pair.merge, ctl.signal);
    } catch (e) {
      asking.current = null;
      if (!gone.current) setStep(stateOf(e));
      return;
    }
    asking.current = null;
    if (ctl.signal.aborted || gone.current) {
      if (!gone.current) setStep("cancelled");
      return;
    }
    setStep("sending");
    try {
      const done = await commit<MergeDialogMutation>(env, mutation, { a: pair.a.id, b: pair.b.id, grant });
      onMerged(done.mergeFacts.displayId);
    } catch (e) {
      setStep({ error: reasonOf(e) });
    }
  };

  const status =
    step === "idle" ? null : step === "waiting" ? (
      <InlineStatus tone="info" busy>
        {t("facts.import.merge.waiting")}
      </InlineStatus>
    ) : step === "sending" ? (
      <InlineStatus tone="info" busy>
        {t("facts.import.merge.sending")}
      </InlineStatus>
    ) : typeof step === "object" ? (
      <InlineStatus tone="error">{t("facts.import.merge.error", { reason: step.error })}</InlineStatus>
    ) : (
      <InlineStatus tone={step === "cancelled" ? "neutral" : "error"}>{t(`facts.import.merge.${step}`)}</InlineStatus>
    );

  return (
    <Dialog
      title={t("facts.import.merge.title", { a: pair.a.displayId, b: pair.b.displayId })}
      open
      onClose={close}
      primary={{ label: t("facts.import.merge.primary"), icon: "permission", onPress: () => void confirm(), disabled: step === "waiting" || step === "sending" }}
      footerStart={status}
    >
      <div className="flex flex-col gap-3">
        {[pair.a, pair.b].map((f) => (
          <section key={f.id} aria-label={f.displayId}>
            <h4 className="ah-mono">{f.displayId}</h4>
            <p className="ah-facts__text">{f.text}</p>
          </section>
        ))}
        <p className="text-text-secondary">{t("facts.import.merge.effect", { kept: kept.displayId })}</p>
      </div>
    </Dialog>
  );
}

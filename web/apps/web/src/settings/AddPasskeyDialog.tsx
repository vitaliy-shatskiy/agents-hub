import { useRef, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { CeremonyError } from "../auth/passkey";
import { Dialog } from "../ui/Dialog";
import { Icon, InlineStatus } from "../ui/ui";
import { confirmAdd, createPasskey, grantExpired, type AddGrant } from "./addPasskey";
import { stateOf, type StepState } from "../auth/stepUp";

/** `expired`: the grant's two minutes ran out (D185); `used`: step 2 spent it and was cancelled; `notAdded`: step
 * 2 failed with it spent. */
type Phase = Exclude<StepState, "done"> | "expired" | "used" | "notAdded";

/** Two steps, each on its own press (D185). Step 1's grant is spent when step 2 starts, so a failure returns to
 * step 1. No other passkey ceremony may start while `onBusy` is true. */
export function AddPasskeyDialog({ open, onClose, onAdded, onBusy }: { open: boolean; onClose: () => void; onAdded: () => void; onBusy: (busy: boolean) => void }) {
  const [step, setStep] = useState<1 | 2>(1);
  const [phase, setPhase] = useState<Phase>("idle");
  const grant = useRef<AddGrant | null>(null);
  const running = useRef<AbortController | null>(null);
  const waiting = phase === "waiting";

  const reset = () => {
    setStep(1);
    setPhase("idle");
    grant.current = null;
  };
  const back = (why: "expired" | "used" | "notAdded") => {
    grant.current = null;
    setStep(1);
    setPhase(why);
  };
  const close = () => {
    if (running.current) {
      running.current.abort();
      return;
    }
    reset();
    onClose();
  };

  const confirm = async () => {
    const ctl = new AbortController();
    running.current = ctl;
    setPhase("waiting");
    try {
      const g = await confirmAdd(ctl.signal);
      if (ctl.signal.aborted) throw new CeremonyError("cancelled");
      grant.current = g;
      setStep(2);
      setPhase("idle");
    } catch (e) {
      grant.current = null;
      setPhase(ctl.signal.aborted ? "cancelled" : stateOf(e));
    } finally {
      running.current = null;
    }
  };

  const create = async () => {
    const g = grant.current;
    if (g === null) return back("used");
    if (grantExpired(g, Date.now())) return back("expired");
    grant.current = null; // /auth/passkeys/options consumes it.
    const ctl = new AbortController();
    running.current = ctl;
    setPhase("waiting");
    onBusy(true);
    try {
      await createPasskey(g.grant, ctl.signal);
      running.current = null;
      reset();
      onAdded();
    } catch (e) {
      if (ctl.signal.aborted || stateOf(e) === "cancelled") setPhase("cancelled");
      else back(e instanceof CeremonyError && e.outcome === "expired" ? "expired" : "notAdded");
    } finally {
      running.current = null;
      onBusy(false);
    }
  };

  const status =
    phase === "waiting" ? (
      <InlineStatus tone="info" busy>
        {t("settings.waiting")}
      </InlineStatus>
    ) : phase === "cancelled" ? (
      <InlineStatus>{t(step === 1 ? "settings.cancelled" : "settings.addCancelled")}</InlineStatus>
    ) : phase === "refused" ? (
      <InlineStatus tone="error">{t("settings.notAccepted")}</InlineStatus>
    ) : phase === "failed" ? (
      <InlineStatus tone="error">{t("settings.unreachable")}</InlineStatus>
    ) : phase === "notAdded" ? (
      <InlineStatus tone="error">{t("settings.notAdded")}</InlineStatus>
    ) : phase === "expired" ? (
      <InlineStatus tone="warning">{t("settings.expired")}</InlineStatus>
    ) : phase === "used" ? (
      <InlineStatus tone="warning">{t("settings.used")}</InlineStatus>
    ) : undefined;

  const steps = [t("settings.step1"), t("settings.step2")];
  return (
    <Dialog
      title={t("settings.addTitle")}
      open={open}
      onClose={close}
      initialFocus="primary"
      footerStart={status}
      primary={step === 1 ? { label: t("settings.confirmWith"), icon: "permission", onPress: () => void confirm(), disabled: waiting } : { label: t("settings.create"), icon: "add", onPress: () => void create(), disabled: waiting }}
    >
      <ol className="flex flex-col gap-2">
        {steps.map((label, i) => {
          const n = (i + 1) as 1 | 2;
          return (
            <li key={label} className="flex items-center gap-2" aria-current={n === step ? "step" : undefined}>
              <span className="ah-menu__icon">{n < step ? <Icon name="checkmark" /> : `${n}.`}</span>
              {n === step ? <strong>{label}</strong> : <span>{label}</span>}
            </li>
          );
        })}
      </ol>
    </Dialog>
  );
}

import { useEffect, useRef, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Banner, CommandBlock, Gate, InlineStatus } from "../ui/ui";
import { CeremonyError, signIn } from "./passkey";
import { navigate } from "../routes";
import { newSession, saves } from "../state";
import { returnPath } from "./returnPath";

type Step = "idle" | "waiting" | "cancelled" | "failed" | "unreachable";

/** Checked here and again by the hub (D122). */
const nextPath = () => returnPath(new URLSearchParams(window.location.search).get("next"));

export function SignInPage() {
  const [step, setStep] = useState<Step>("idle");
  const abort = useRef<AbortController | null>(null);

  const start = async () => {
    abort.current = new AbortController();
    setStep("waiting");
    try {
      const to = returnPath(await signIn(nextPath(), abort.current.signal));
      // A new session: nothing queued by an older one is replayed.
      saves.clear();
      newSession("unknown");
      navigate(to, true);
    } catch (e) {
      setStep(e instanceof CeremonyError ? (e.outcome === "cancelled" ? "cancelled" : e.outcome === "unreachable" ? "unreachable" : "failed") : "failed");
    }
  };
  const retry = () => {
    fetch("/healthz").then(
      (r) => r.ok && setStep("idle"),
      () => setStep("unreachable"),
    );
  };

  useEffect(() => {
    if (step !== "waiting") return;
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && abort.current?.abort();
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [step]);

  return (
    <Gate
      title={t("signin.title")}
      host={window.location.host}
      banner={
        step === "unreachable" && (
          <Banner tone="error" actions={[{ label: t("common.retry"), onClick: retry }]}>
            {t("hub.unreachable")}
          </Banner>
        )
      }
      footer={
        <>
          <p style={{ margin: "0 0 var(--space-8)" }}>{t("signin.recovery")}</p>
          <CommandBlock command="aghub site enroll" />
        </>
      }
    >
      {step === "waiting" && (
        <InlineStatus tone="info" busy>
          {t("signin.waiting")}
        </InlineStatus>
      )}
      {step === "cancelled" && <InlineStatus>{t("signin.cancelled")}</InlineStatus>}
      {step === "failed" && <InlineStatus tone="error">{t("signin.failed")}</InlineStatus>}
      <div className="ah-gate__actions">
        <button type="button" className="ah-btn ah-btn--primary" data-autofocus autoFocus disabled={step === "waiting" || step === "unreachable"} onClick={() => void start()}>
          <span className="ah-btn__label">{t("signin.button")}</span>
        </button>
        {step === "waiting" && (
          <button type="button" className="ah-btn" onClick={() => abort.current?.abort()}>
            <span className="ah-btn__label">{t("common.cancel")}</span>
            <kbd className="ah-kbd">{t("key.esc")}</kbd>
          </button>
        )}
      </div>
    </Gate>
  );
}

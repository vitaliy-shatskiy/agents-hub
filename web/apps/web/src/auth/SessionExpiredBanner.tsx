import { useEffect, useRef, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Banner } from "../ui/ui";
import { CeremonyError, signIn } from "./passkey";

type Step = "idle" | "waiting" | "refused";

/** The banner signs in where the user is; everything open stays open (D120, D121). */
export function SessionExpiredBanner({ onSignedIn }: { onSignedIn: () => void }) {
  const [step, setStep] = useState<Step>("idle");
  const abort = useRef<AbortController | null>(null);

  useEffect(() => {
    if (step !== "waiting") return;
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && abort.current?.abort();
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [step]);

  const start = async () => {
    abort.current = new AbortController();
    setStep("waiting");
    try {
      await signIn(null, abort.current.signal);
      setStep("idle");
      onSignedIn();
    } catch (e) {
      setStep(e instanceof CeremonyError && e.outcome === "cancelled" ? "idle" : "refused");
    }
  };

  if (step === "waiting")
    return (
      <Banner tone="info" window actions={[{ label: t("common.cancel"), onClick: () => abort.current?.abort() }]}>
        {t("banner.waiting")}
      </Banner>
    );
  return (
    <Banner tone={step === "refused" ? "error" : "warning"} window actions={[{ label: t("banner.signIn"), onClick: () => void start() }]}>
      {step === "refused" ? t("banner.refused") : t("banner.signedOut")}
    </Banner>
  );
}

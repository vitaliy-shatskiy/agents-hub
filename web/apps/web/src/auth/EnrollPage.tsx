import { useEffect, useRef, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Banner, CommandBlock, Gate, InlineStatus } from "../ui/ui";
import { formatClock } from "@agentshub/core/format/dates";
import { cx } from "../ui/ui";
import { CeremonyError, enroll, enrollLink, type EnrollLink } from "./passkey";
import { navigate } from "../routes";
import { newSession, saves } from "../state";

type Step = "checking" | "idle" | "waiting" | "done" | "gone" | "expired" | "cancelled" | "failed" | "unreachable";

let taken = "";

/** The token leaves the address bar and history in the same tick: left there, any process of this user could
 * register a passkey. */
export function takeEnrollToken(): string {
  if (window.location.hash.length > 1) {
    taken = window.location.hash.slice(1);
    history.replaceState(null, "", window.location.pathname + window.location.search);
  }
  return taken;
}

/** /enroll#<token>: registers a passkey with the one-time link `aghub site enroll` prints (D106). */
export function EnrollPage() {
  const token = useRef(takeEnrollToken()).current;
  const [step, setStep] = useState<Step>("checking");
  const [link, setLink] = useState<EnrollLink | null>(null);
  const [now, setNow] = useState(() => Date.now());
  const abort = useRef<AbortController | null>(null);
  const ranOut = useRef(false);

  useEffect(() => {
    enrollLink(token).then(
      (l) => {
        setLink(l);
        setStep(l ? "idle" : "gone");
      },
      () => setStep("unreachable"),
    );
  }, [token]);

  // The link expires strictly on time, Windows Hello open or not (D123): a late answer is ignored.
  useEffect(() => {
    if (!link || step === "done" || step === "gone" || step === "expired") return;
    const tick = () => {
      setNow(Date.now());
      if (Date.now() < link.expiresAt.getTime()) return;
      ranOut.current = true;
      if (abort.current && !abort.current.signal.aborted) abort.current.abort();
      else setStep("gone");
    };
    const timer = window.setInterval(tick, 1_000);
    return () => window.clearInterval(timer);
  }, [link, step]);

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
      await enroll(token, abort.current.signal);
      // A new session: nothing queued by an older one is replayed.
      saves.clear();
      newSession("unknown");
      setStep("done");
    } catch (e) {
      const o = ranOut.current ? "expired" : e instanceof CeremonyError ? e.outcome : "refused";
      setStep(o === "refused" ? "failed" : o);
    } finally {
      abort.current = null;
    }
  };
  const retry = () => {
    fetch("/healthz").then(
      (r) => r.ok && setStep("idle"),
      () => setStep("unreachable"),
    );
  };

  const primary =
    step === "done" ? (
      <button type="button" className="ah-btn ah-btn--primary" data-autofocus autoFocus onClick={() => navigate("/tasks", true)}>
        <span className="ah-btn__label">{t("enroll.open")}</span>
      </button>
    ) : step !== "gone" && step !== "expired" && step !== "checking" ? (
      <button type="button" className="ah-btn ah-btn--primary" data-autofocus autoFocus disabled={step === "waiting" || step === "unreachable"} onClick={() => void start()}>
        <span className="ah-btn__label">{t("enroll.button")}</span>
      </button>
    ) : null;

  return (
    <Gate
      title={t("enroll.title")}
      host={window.location.host}
      banner={
        step === "unreachable" && (
          <Banner tone="error" actions={[{ label: t("common.retry"), onClick: retry }]}>
            {t("hub.unreachable")}
          </Banner>
        )
      }
    >
      <dl className="ah-gate__facts">
        <dt>{t("enroll.hostname")}</dt>
        <dd className="ah-mono">{link?.host ?? window.location.hostname}</dd>
        {link && step !== "done" && step !== "gone" && step !== "expired" && (
          <>
            <dt>{t("enroll.link")}</dt>
            <dd className={cx("ah-mono", link.expiresAt.getTime() - now < 60_000 && "text-warning")} data-countdown>
              {t("enroll.valid", { left: formatClock(link.expiresAt.getTime() - now) })}
            </dd>
          </>
        )}
      </dl>
      {step === "checking" && <InlineStatus busy>{t("enroll.checking")}</InlineStatus>}
      {step === "waiting" && (
        <InlineStatus tone="info" busy>
          {t("signin.waiting")}
        </InlineStatus>
      )}
      {step === "cancelled" && <InlineStatus>{t("signin.cancelled")}</InlineStatus>}
      {step === "failed" && <InlineStatus tone="error">{t("enroll.failed")}</InlineStatus>}
      {step === "done" && <InlineStatus tone="success">{t("enroll.done")}</InlineStatus>}
      {(step === "gone" || step === "expired") && (
        <>
          <InlineStatus tone="error">{step === "gone" ? t("enroll.gone") : t("enroll.expiredDuring")}</InlineStatus>
          <CommandBlock command="aghub site enroll" />
        </>
      )}
      {primary && (
        <div className="ah-gate__actions">
          {primary}
          {step === "waiting" && (
            <button type="button" className="ah-btn" onClick={() => abort.current?.abort()}>
              <span className="ah-btn__label">{t("common.cancel")}</span>
              <kbd className="ah-kbd">{t("key.esc")}</kbd>
            </button>
          )}
        </div>
      )}
    </Gate>
  );
}

import { useEffect, useRef, useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { stateOf, stepUp, type StepState, type StepUpTarget } from "../../auth/stepUp";
import { commit, reasonOf } from "../../tasks/BulkBar";
import { Dialog } from "../../ui/Dialog";
import { Banner, InlineStatus } from "../../ui/ui";
import { startRun, targetOf, type DirView } from "../dirs/switchRun";
import type { SwitchDialogCheckMutation, SwitchDialogCheckMutation$data } from "./__generated__/SwitchDialogCheckMutation.graphql";

// A mutation, never a query: the switch's readiness probe creates and deletes temporary files.
const checkMutation = graphql`
  mutation SwitchDialogCheckMutation($id: ID!, $back: Boolean!) {
    checkSwitch(id: $id, back: $back) {
      ready
      reasons
      cardFiles
      cardFileCount
      workBeforePersonal
    }
  }
`;

type Check = SwitchDialogCheckMutation$data["checkSwitch"];

const steps = ["facts.dirs.dialog.step1", "facts.dirs.dialog.step2", "facts.dirs.dialog.step3", "facts.dirs.dialog.step4"] as const;

export function PasskeyStatus({ step }: { step: StepState }) {
  if (step === "waiting")
    return (
      <InlineStatus busy tone="info">
        {t("facts.dirs.dialog.waiting")}
      </InlineStatus>
    );
  if (step === "cancelled") return <InlineStatus>{t("facts.dirs.dialog.cancelled")}</InlineStatus>;
  if (step === "refused") return <InlineStatus tone="error">{t("facts.dirs.dialog.notAccepted")}</InlineStatus>;
  if (step === "failed") return <InlineStatus tone="error">{t("facts.dirs.dialog.failed")}</InlineStatus>;
  return null;
}

export function usePasskeyStep(onGrant: (grant: string) => void) {
  const [step, setStep] = useState<StepState>("idle");
  const ctl = useRef<AbortController | null>(null);
  useEffect(() => () => ctl.current?.abort(), []);
  const run = async (target: StepUpTarget) => {
    const c = new AbortController();
    ctl.current = c;
    setStep("waiting");
    try {
      const grant = await stepUp(target, c.signal);
      // Cancelled meanwhile: the grant is dropped, never used.
      if (c.signal.aborted || ctl.current !== c) return;
      ctl.current = null;
      setStep("done");
      onGrant(grant);
    } catch (e) {
      if (ctl.current !== c) return;
      ctl.current = null;
      setStep(stateOf(e));
    }
  };
  const cancel = () => {
    const c = ctl.current;
    if (!c) return;
    ctl.current = null;
    c.abort();
    setStep("cancelled");
  };
  return { step, run, cancel, waiting: step === "waiting" };
}

/** Opens with `checkSwitch` and names what changes on disk before anything does. The primary asks a fresh passkey
 * for the row's server-built target. */
/** Why it cannot start now, from the live table; the primary is hidden while set. */
export function SwitchDialog({ dir, mode, onClose, blocked = null }: { dir: DirView; mode: "switch" | "back"; onClose: () => void; blocked?: string | null }) {
  const env = useRelayEnvironment();
  const target = targetOf(dir, mode);
  const [check, setCheck] = useState<Check | { failed: string } | null>(null);
  useEffect(() => {
    if (!target) return;
    let live = true;
    commit<SwitchDialogCheckMutation>(env, checkMutation, { id: dir.id, back: mode === "back" }).then(
      (r) => live && setCheck(r.checkSwitch),
      (e: unknown) => live && setCheck({ failed: reasonOf(e) }),
    );
    return () => {
      live = false;
    };
    // Once per dialog: the probe is not free.
  }, [env, dir.id, mode]);

  const passkey = usePasskeyStep((grant) => {
    void startRun(env, dir, mode, grant);
    onClose();
  });
  const settled = passkey.step === "waiting" || passkey.step === "done";
  const ready = target !== null && check !== null && "ready" in check && check.ready && (blocked === null || settled);
  // While Windows Hello asks, Cancel, Esc and the scrim abort the passkey and keep the dialog.
  const close = () => (passkey.waiting ? passkey.cancel() : onClose());
  const more = check && "ready" in check ? check.cardFileCount - check.cardFiles.length : 0;

  return (
    <Dialog
      title={t(mode === "switch" ? "facts.dirs.dialog.switchTitle" : "facts.dirs.dialog.backTitle", { name: dir.name })}
      open
      onClose={close}
      footerStart={<PasskeyStatus step={passkey.step} />}
      primary={
        ready
          ? {
              label: t(mode === "switch" ? "facts.dirs.dialog.primarySwitch" : "facts.dirs.dialog.primaryBack"),
              icon: "permission",
              disabled: passkey.step === "waiting" || passkey.step === "done",
              onPress: () => void passkey.run(target),
            }
          : undefined
      }
    >
      <div className="flex flex-col gap-3">
        <section>
          <h3 className="text-text-secondary">{t("facts.dirs.dialog.path")}</h3>
          <p className="ah-mono">{dir.path}</p>
        </section>
        {blocked !== null && !settled && <Banner tone="info">{blocked}</Banner>}
        {target === null ? (
          <p>{dir.state === "NOT_IMPORTED" ? t("facts.dirs.importFirst") : t("facts.dirs.dialog.notReady")}</p>
        ) : check === null ? (
          <InlineStatus busy>{t("facts.dirs.dialog.checking")}</InlineStatus>
        ) : "failed" in check ? (
          <InlineStatus tone="error">{t("facts.dirs.dialog.checkFailed", { reason: check.failed })}</InlineStatus>
        ) : (
          <>
            {check.workBeforePersonal && <Banner tone="warning">{t("facts.dirs.dialog.workFirst")}</Banner>}
            {!check.ready && (
              <section>
                <h3>{t("facts.dirs.dialog.notReady")}</h3>
                <ul className="flex flex-col gap-1">
                  {check.reasons.map((r) => (
                    <li key={r}>{r}</li>
                  ))}
                </ul>
              </section>
            )}
            {check.cardFiles.length > 0 && (
              <section>
                <h3 className="text-text-secondary">{t("facts.dirs.dialog.files")}</h3>
                <ul className="ah-mono">
                  {check.cardFiles.map((f) => (
                    <li key={f}>{f}</li>
                  ))}
                </ul>
                {more > 0 && <p className="text-text-secondary">{t("facts.dirs.dialog.more", { n: more })}</p>}
              </section>
            )}
            <section>
              <h3 className="text-text-secondary">{t("facts.dirs.dialog.onDisk")}</h3>
              <p>{t(mode === "switch" ? "facts.dirs.dialog.onDiskSwitch" : "facts.dirs.dialog.onDiskBack")}</p>
            </section>
            {mode === "switch" && (
              <section>
                <h3 className="text-text-secondary">{t("facts.dirs.dialog.steps")}</h3>
                <ol className="flex list-decimal flex-col gap-1 pl-5">
                  {steps.map((s) => (
                    <li key={s}>
                      <span>{t(s)}</span>
                      {s === "facts.dirs.dialog.step2" && <p className="text-text-secondary">{t("facts.dirs.dialog.step2Note")}</p>}
                    </li>
                  ))}
                </ol>
              </section>
            )}
          </>
        )}
      </div>
    </Dialog>
  );
}

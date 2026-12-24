import { useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { Dialog } from "../../ui/Dialog";
import { startRun, targetOf, type DirView } from "../dirs/switchRun";
import { PasskeyStatus, usePasskeyStep } from "./SwitchDialog";

/** D104: the same passkey steps as a switch, with the row's server-built `importStepUp`. Nothing on disk is
 * written. */
export function ImportDialog({ dir, onClose }: { dir: DirView; onClose: () => void }) {
  const env = useRelayEnvironment();
  const target = targetOf(dir, "import");
  const passkey = usePasskeyStep((grant) => {
    void startRun(env, dir, "import", grant);
    onClose();
  });
  const close = () => (passkey.waiting ? passkey.cancel() : onClose());
  return (
    <Dialog
      title={t("facts.dirs.dialog.importTitle", { name: dir.name })}
      open
      onClose={close}
      footerStart={<PasskeyStatus step={passkey.step} />}
      primary={
        target
          ? {
              label: t("facts.dirs.dialog.primaryImport"),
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
        <section>
          <h3 className="text-text-secondary">{t("facts.dirs.dialog.onDisk")}</h3>
          <p>{t("facts.dirs.dialog.onDiskImport")}</p>
        </section>
      </div>
    </Dialog>
  );
}

import { t } from "@agentshub/core/i18n/t";
import { useStore } from "../../state";
import { Dialog } from "../../ui/Dialog";
import { statusAsk } from "../useStatusChange";

/** Starting a task that links still block asks first; focus starts on Cancel. */
export function StartBlockedDialog() {
  const a = useStore(statusAsk);
  const q = a?.kind === "start" ? a : null;
  return (
    <Dialog title={t("tasksFrame.start.title")} open={q !== null} onClose={() => q?.answer(false)} initialFocus="cancel" primary={q ? { label: t("tasksFrame.start.confirm"), onPress: () => q.answer(true) } : undefined}>
      {q && <p>{q.codes.length === 1 ? t("tasksFrame.start.one", { code: q.codes[0]! }) : t("tasksFrame.start.many", { codes: q.codes.join(", ") })}</p>}
    </Dialog>
  );
}

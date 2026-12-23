import { useEffect, useId, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { formatDate } from "@agentshub/core/format/dates";
import { useStore } from "../../state";
import { Dialog } from "../../ui/Dialog";
import { statusAsk } from "../useStatusChange";

export function parseDeferDate(text: string, now = new Date()): Date | null {
  const m = /^\s*(\d{1,2})\.(\d{1,2})\.(\d{4})\s*$/.exec(text);
  if (!m) return null;
  const [d, mo, y] = [Number(m[1]), Number(m[2]), Number(m[3])];
  const date = new Date(y, mo - 1, d);
  if (date.getFullYear() !== y || date.getMonth() !== mo - 1 || date.getDate() !== d) return null;
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  return date < today ? null : date;
}

const inAWeek = () => {
  const d = new Date();
  d.setDate(d.getDate() + 7);
  return formatDate(d);
};

/** Deferring needs a date; it starts a week from today. */
export function DeferDialog() {
  const a = useStore(statusAsk);
  const q = a?.kind === "defer" ? a : null;
  const [text, setText] = useState(inAWeek);
  const [tried, setTried] = useState(false);
  const id = useId();
  useEffect(() => {
    if (q) {
      setText(inAWeek());
      setTried(false);
    }
  }, [q]);
  const date = parseDeferDate(text);
  const press = () => {
    setTried(true);
    if (q && date) q.answer(date.toISOString());
  };
  return (
    <Dialog title={t("tasksFrame.defer.title")} open={q !== null} onClose={() => q?.answer(null)} primary={q ? { label: t("tasksFrame.defer.confirm"), onPress: press } : undefined}>
      {q && (
        <>
          <p>{q.codes.length === 1 ? t("tasksFrame.defer.one", { code: q.codes[0]! }) : t("tasksFrame.defer.many", { n: q.codes.length })}</p>
          <label htmlFor={id}>{t("tasksFrame.defer.date")}</label>
          <div className="ah-input">
            <input
              id={id}
              className="ah-input__el ah-mono"
              value={text}
              autoFocus
              aria-invalid={tried && !date}
              onChange={(e) => setText(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter") {
                  e.preventDefault();
                  press();
                }
              }}
            />
          </div>
          {tried && !date && <p className="text-text-secondary">{t("tasksFrame.defer.invalid")}</p>}
        </>
      )}
    </Dialog>
  );
}

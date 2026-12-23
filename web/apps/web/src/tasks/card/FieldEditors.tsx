import { WriteFieldSlot } from "../../shell/WriteButton";
import { useEffect, useId, type KeyboardEvent, type MutableRefObject } from "react";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { useStore } from "../../state";
import { Button } from "../../ui/Button";
import { Prose, Textarea } from "../../ui/FieldSlot";
import type { ProvenanceProps } from "../../ui/Note";
import { parseDateTime } from "../../ui/dateTime";
import { InlineStatus, cx } from "../../ui/ui";
import { ConflictDialog } from "../dialogs/ConflictDialog";
import { ConflictNotice } from "./ConflictNotice";
import { fieldEdits, waitingFields } from "./fieldEdits";
import { useFieldEdit, type CardField, type FieldEdit } from "./useFieldEdit";

export interface FieldHost {
  taskId: string;
  code: string;
  revision: number;
  by: ProvenanceProps;
}

const you = (): ProvenanceProps => ({ who: t("tasksCard.you"), kind: "owner" });

export function parseDate(text: string): string | null {
  if (text.trim() === "") return null;
  const m = /^\s*(\d{1,2})\.(\d{1,2})\.(\d{4})\s*$/.exec(text);
  const d = m ? new Date(Number(m[3]), Number(m[2]) - 1, Number(m[1])) : null;
  if (!m || !d || d.getDate() !== Number(m[1]) || d.getMonth() !== Number(m[2]) - 1) throw new Error(t("tasksCard.field.badDate"));
  return d.toISOString();
}

export { parseDateTime };

const showDate = (v: string | null) => (v ? formatDate(new Date(v)) : "");
const showDateTime = (v: string | null) => (v ? formatDateTime(new Date(v)) : "");
const parseTitle = (text: string) => {
  if (text.trim() === "") throw new Error(t("tasksCard.field.emptyTitle"));
  return text;
};

const fieldName = (f: CardField) => t(`tasksCard.field.${f}`);

function EditorBody({ edit, field, multiline, hint, text, show }: { edit: FieldEdit; field: CardField; multiline: boolean; hint?: string; text: boolean; show: (v: string | null) => string }) {
  const id = useId();
  const name = fieldName(field);
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      edit.cancel();
    } else if (e.key === "Enter" && (e.ctrlKey || e.metaKey || !multiline)) {
      e.preventDefault();
      e.stopPropagation();
      void edit.save().catch(() => undefined);
    }
  };
  const value = edit.draft ?? "";
  return (
    <>
      <div className="flex flex-col gap-2" onKeyDown={onKeyDown}>
        {edit.notice && <ConflictNotice by={edit.notice.by} onReview={edit.review} onKeepMine={() => void edit.keepMine()} onTakeTheirs={edit.takeTheirs} />}
        {multiline ? (
          <Textarea label={name} value={value} autoFocus invalid={edit.invalid !== null} onChange={(e) => edit.setDraft(e.target.value)} />
        ) : (
          <div className="ah-field">
            {/* The slot header already names it: the box is named for assistive tech only. */}
            {field !== "title" && (
              <label className="ah-field__label" htmlFor={id}>
                {name}
              </label>
            )}
            <div className={cx("ah-input", edit.invalid !== null && "ah-input--invalid")}>
              <input
                id={id}
                className={cx("ah-input__el", !text && "ah-mono")}
                value={value}
                autoFocus
                aria-label={field === "title" ? name : undefined}
                aria-invalid={edit.invalid !== null || undefined}
                onChange={(e) => edit.setDraft(e.target.value)}
              />
            </div>
            {hint && <div className="ah-field__msg">{hint}</div>}
          </div>
        )}
        <div className="ah-slot__foot flex items-center gap-2">
          <Button variant="primary" small kbd={t("tasksCard.edit.saveKey")} disabled={edit.busy || edit.invalid !== null} onClick={() => void edit.save().catch(() => undefined)}>
            {t("tasksCard.edit.save")}
          </Button>
          <Button small kbd={t("key.esc")} onClick={edit.cancel}>
            {t("tasksCard.edit.cancel")}
          </Button>
          {edit.busy && <InlineStatus busy>{t("tasksCard.edit.saving")}</InlineStatus>}
          {!edit.busy && edit.foot && <InlineStatus tone={edit.foot.tone}>{edit.foot.text}</InlineStatus>}
          {!edit.busy && !edit.foot && edit.invalid && <InlineStatus tone="error">{edit.invalid}</InlineStatus>}
        </div>
      </div>
      {/* Outside the editor's key handler, so the dialog's Enter and Esc never reach Save or Cancel. */}
      {edit.notice && (
        <ConflictDialog
          open={edit.reviewing}
          field={name}
          text={text}
          mine={value}
          theirs={show(edit.notice.theirs)}
          mineBy={you()}
          theirsBy={edit.notice.by}
          onClose={edit.endReview}
          onApply={(choice, merged) => {
            if (choice === "theirs") edit.takeTheirs();
            else void edit.keepMine(choice === "merge" ? merged : undefined);
          }}
        />
      )}
    </>
  );
}

function useWaiting(taskId: string, field: CardField) {
  return fieldEdits.isWaiting(useStore(waitingFields), taskId, field);
}

export function TextFieldSlot({ host, field, value }: { host: FieldHost; field: "description" | "design" | "acceptance"; value: string | null }) {
  const edit = useFieldEdit({ ...host, field, base: value, label: t("tasksCard.field.of", { field: fieldName(field), code: host.code }) });
  const waiting = useWaiting(host.taskId, field);
  return (
    <WriteFieldSlot title={fieldName(field)} editing={edit.editing} onEdit={edit.start} waiting={waiting} editor={<EditorBody edit={edit} field={field} multiline text show={(v) => v ?? ""} />}>
      {value ? <Prose text={value} className="max-w-[760px]" /> : <p className="ah-secondary">{t("tasksCard.field.empty")}</p>}
    </WriteFieldSlot>
  );
}

function DateField({ host, field, value }: { host: FieldHost; field: "deferUntil" | "dueAt"; value: string | null }) {
  const withTime = field === "dueAt";
  const show = withTime ? showDateTime : showDate;
  const edit = useFieldEdit({ ...host, field, base: value, show, parse: withTime ? parseDateTime : parseDate, label: t("tasksCard.field.of", { field: fieldName(field), code: host.code }) });
  const waiting = useWaiting(host.taskId, field);
  return (
    <WriteFieldSlot
      title={fieldName(field)}
      editing={edit.editing}
      onEdit={edit.start}
      waiting={waiting}
      editor={<EditorBody edit={edit} field={field} multiline={false} text={false} show={show} hint={t(withTime ? "tasksCard.field.dateTimeHint" : "tasksCard.field.dateHint")} />}
    >
      <p className={cx("ah-mono", !value && "ah-secondary")}>{value ? show(value) : t("tasksCard.field.empty")}</p>
    </WriteFieldSlot>
  );
}

export function DateFields({ host, deferUntil, dueAt }: { host: FieldHost; deferUntil: string | null; dueAt: string | null }) {
  return (
    <div className="flex flex-col gap-2" aria-label={t("tasksCard.field.dates")}>
      <DateField host={host} field="deferUntil" value={deferUntil} />
      <DateField host={host} field="dueAt" value={dueAt} />
    </div>
  );
}

export function TitleEditor({ host, value, startRef, editingRef }: { host: FieldHost; value: string; startRef: MutableRefObject<(() => void) | null>; editingRef: MutableRefObject<boolean> }) {
  const edit = useFieldEdit({ ...host, field: "title", base: value, parse: parseTitle, label: t("tasksCard.field.of", { field: fieldName("title"), code: host.code }) });
  const waiting = useWaiting(host.taskId, "title");
  useEffect(() => {
    startRef.current = edit.start;
    editingRef.current = edit.editing;
  });
  return (
    <WriteFieldSlot title={fieldName("title")} editing={edit.editing} onEdit={edit.start} waiting={waiting} editor={<EditorBody edit={edit} field="title" multiline={false} text show={(v) => v ?? ""} />}>
      <h2 className="ah-title">{value}</h2>
    </WriteFieldSlot>
  );
}

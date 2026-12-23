import { t } from "@agentshub/core/i18n/t";

/** Empty text is none; a date that is not on the calendar throws. */
export function parseDateTime(text: string): string | null {
  if (text.trim() === "") return null;
  const m = /^\s*(\d{1,2})\.(\d{1,2})\.(\d{4})\s+(\d{1,2}):(\d{2})\s*$/.exec(text);
  const d = m ? new Date(Number(m[3]), Number(m[2]) - 1, Number(m[1]), Number(m[4]), Number(m[5])) : null;
  if (!m || !d || d.getDate() !== Number(m[1]) || d.getMonth() !== Number(m[2]) - 1 || d.getHours() !== Number(m[4])) throw new Error(t("uiRecord.asOf.badDateTime"));
  return d.toISOString();
}

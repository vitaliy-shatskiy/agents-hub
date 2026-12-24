import { formatDateTime } from "@agentshub/core/format/dates";

const instants = new Set(["deferUntil", "dueAt", "closedAt", "createdAt"]);

/** A changed field's value as text: a time field in the site's date format, any other as stored. */
export function fieldValue(field: string, v: string): string {
  if (!instants.has(field)) return v;
  const d = new Date(v);
  return Number.isNaN(d.getTime()) ? v : formatDateTime(d);
}

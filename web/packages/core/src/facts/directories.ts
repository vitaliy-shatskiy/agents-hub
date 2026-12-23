import { t } from "../i18n/t";

/** `identical`: null until compared (D151), `differing` the differing files; `configOrder` the place in `Memory:Roots`. */
export interface DirRow {
  id: string;
  state: "NOT_IMPORTED" | "SHADOW" | "SWITCHING" | "SWITCHED";
  work: boolean;
  configOrder: number;
  identical: boolean | null;
  differing: number;
  name: string;
}

/** Why Switch is disabled on this row (its tooltip), or null: the row's own comparison differs, or another directory
 * is switching (one at a time). */
export function switchBlocked(row: DirRow, rows: DirRow[]): string | null {
  if (row.identical === false) {
    const n = Math.max(1, row.differing);
    return n === 1 ? t("facts.dir.differsOne") : t("facts.dir.differsMany", { n });
  }
  const busy = rows.find((r) => r.state === "SWITCHING" && r.id !== row.id);
  return busy ? t("facts.dir.oneAtATime", { name: busy.name }) : null;
}

/**
 * The row with the primary button: the first ready one, personal before work, in config order (D55: no project names in
 * code).
 */
export function primaryDirectory(rows: DirRow[]): string | null {
  const ready = rows
    .filter((r) => r.state === "SHADOW" && r.identical === true && switchBlocked(r, rows) === null)
    .sort((a, b) => Number(a.work) - Number(b.work) || a.configOrder - b.configOrder || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
  return ready[0]?.id ?? null;
}

/** The import review's line ("2 of 4 directories switched"). */
export function switchedLine(rows: DirRow[]): string {
  return t("facts.dir.switched", { switched: rows.filter((r) => r.state === "SWITCHED").length, total: rows.length });
}

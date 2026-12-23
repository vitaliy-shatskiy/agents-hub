/** The task vocabularies of the site, spelled in one place. */

/** A status as the rows show it: `blocked` is derived from links (a blocked open or in-progress task), never stored. */
export type DisplayStatus = "open" | "in_progress" | "blocked" | "waiting" | "deferred" | "watch" | "done" | "dropped";

/** A status a task can be set to: everything but `blocked`. */
export type StoredStatus = Exclude<DisplayStatus, "blocked">;

/** The list's and the board's order. */
export const statusOrder: readonly DisplayStatus[] = ["open", "in_progress", "blocked", "waiting", "deferred", "watch", "done", "dropped"];

/** All but the two closed statuses. */
export const liveStatuses: readonly DisplayStatus[] = statusOrder.filter((s) => s !== "done" && s !== "dropped");

export type Priority = "P0" | "P1" | "P2" | "P3" | "P4";
export type Size = "XS" | "S" | "M" | "L";

/** The GraphQL enum value of a status: `in_progress` -> `IN_PROGRESS`. */
export const toGql = (s: DisplayStatus): string => s.toUpperCase();

/** The status of a GraphQL enum value; a value outside the eight throws. */
export function fromGql(s: string): DisplayStatus {
  const status = statusOrder.find((x) => x.toUpperCase() === s);
  if (!status) throw new Error(`fromGql: "${s}" is not a task status`);
  return status;
}

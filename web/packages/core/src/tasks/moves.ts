import type { en } from "../i18n/en";
import type { DisplayStatus, StoredStatus } from "./vocab";

/** What a move needs to know of a task: its display status, its stored status (never `blocked`), and whether links block it. */
export interface Movable {
  status: DisplayStatus;
  stored: StoredStatus;
  isBlocked: boolean;
}

export type MoveCheck = { ok: true } | { ok: false; reason: "blockedTarget" | "blockedToOpen" | "blockedToDone" | "same" } | { ok: "confirm"; reason: "startBlocked" } | { ok: "date" };

/**
 * Move rules every site control applies: nothing goes into `blocked` (it comes from links); a blocked task cannot go to
 * `done` or `open` and asks before starting; `deferred` asks for a date.
 */
export function canMove(task: Movable, to: DisplayStatus): MoveCheck {
  if (to === "blocked") return { ok: false, reason: "blockedTarget" };
  // the blocked rules before "same": a blocked open task dragged to Open gets its reason, not a silent bounce
  if (task.isBlocked && to === "done") return { ok: false, reason: "blockedToDone" };
  if (task.isBlocked && to === "open") return { ok: false, reason: "blockedToOpen" };
  if (to === task.stored) return { ok: false, reason: "same" };
  if (task.isBlocked && to === "in_progress") return { ok: "confirm", reason: "startBlocked" };
  if (to === "deferred") return { ok: "date" };
  return { ok: true };
}

/** The bulk bar's and the context menu's split: the tasks that may go (a confirmation or a date still asked), and
 * the refused ones with their reason. */
export function canMoveAll<T extends Movable>(tasks: T[], to: DisplayStatus): { ok: T[]; refused: { task: T; check: MoveCheck }[] } {
  const ok: T[] = [];
  const refused: { task: T; check: MoveCheck }[] = [];
  for (const task of tasks) {
    const check = canMove(task, to);
    if (check.ok === false) refused.push({ task, check });
    else ok.push(task);
  }
  return { ok, refused };
}

/** The catalogue key of each reason a move is refused or asked about. */
export const moveMessage: Record<"blockedTarget" | "blockedToOpen" | "blockedToDone" | "startBlocked", keyof typeof en> = {
  blockedTarget: "tasksCore.move.blockedTarget",
  blockedToOpen: "tasksCore.move.blockedToOpen",
  blockedToDone: "tasksCore.move.blockedToDone",
  startBlocked: "tasksCore.move.startBlocked",
};

/** A blocked task sits in `in_progress` once started, else in `blocked`. */
export function boardColumn(task: Movable): DisplayStatus {
  if (task.status === "blocked" && task.stored === "in_progress") return "in_progress";
  return task.status;
}

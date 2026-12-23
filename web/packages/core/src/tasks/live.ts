import type { TaskOrder } from "./filter";
import { compareTasks, type Sortable } from "./order";

/** A loaded row: its id and the sort key it was placed by. */
export interface LiveRow {
  id: string;
  sort: Sortable;
}

/**
 * One list's live state. `pulse` = id -> start; `left` = rows that stopped matching (kept, not counted); `newIds` = rows
 * waiting while scrolled away.
 */
export interface LiveState {
  rows: LiveRow[];
  endReached: boolean;
  pulse: Record<string, number>;
  left: string[];
  newIds: string[];
}

/** A task the `changedTasks` query named, with its new sort key and whether it still matches the list's filter. */
export interface Changed {
  id: string;
  sort: Sortable;
  matches: boolean;
}

/** Merges one batch of changed tasks; pure, the state passed in is never changed. A loaded row keeps its place (and
 * the key it was placed by) and pulses, entering `left` when it stops matching and leaving it when it matches again.
 * A new matching row goes in at its place with a pulse when the list is at the top and the place is inside the
 * loaded rows (or the list reached its end); while scrolled away it joins `newIds` instead. A row past the loaded
 * ones comes with paging; a non-matching unloaded row is ignored. The last change of an id in a batch wins. */
export function mergeChanged(s: LiveState, changed: Changed[], ctx: { order: TaskOrder; atTop: boolean; now: number }): LiveState {
  const last = new Map<string, Changed>();
  for (const c of changed) {
    last.delete(c.id); // keep the batch's order of last changes
    last.set(c.id, c);
  }
  const cmp = compareTasks(ctx.order);
  let rows = s.rows;
  const pulse = { ...s.pulse };
  const left = new Set(s.left);
  const newIds = new Set(s.newIds);

  for (const c of last.values()) {
    if (rows.some((r) => r.id === c.id)) {
      pulse[c.id] = ctx.now;
      if (c.matches) left.delete(c.id);
      else left.add(c.id);
      continue;
    }
    if (!c.matches) {
      newIds.delete(c.id);
      continue;
    }
    const at = rows.findIndex((r) => cmp(c.sort, r.sort) < 0);
    if (at < 0 && !s.endReached) {
      newIds.delete(c.id); // its place is on a page not loaded yet: paging brings it, the pill never counts it
      continue;
    }
    if (!ctx.atTop) {
      newIds.add(c.id);
      continue;
    }
    const i = at < 0 ? rows.length : at;
    rows = [...rows.slice(0, i), { id: c.id, sort: c.sort }, ...rows.slice(i)];
    pulse[c.id] = ctx.now;
    newIds.delete(c.id);
  }
  return { rows, endReached: s.endReached, pulse, left: [...left], newIds: [...newIds] };
}

/** A page arrived by scrolling: its rows go after the loaded ones (an id already loaded, e.g. inserted live, is not
 * added twice), leave `newIds` now that they are on screen, and `endReached` is the page's. Pure. */
export function appendPage(s: LiveState, page: LiveRow[], endReached: boolean): LiveState {
  const loaded = new Set(s.rows.map((r) => r.id));
  const fresh: LiveRow[] = [];
  for (const r of page) {
    if (loaded.has(r.id)) continue;
    loaded.add(r.id);
    fresh.push({ id: r.id, sort: r.sort });
  }
  return { ...s, rows: [...s.rows, ...fresh], endReached, newIds: s.newIds.filter((id) => !loaded.has(id)) };
}

/** Loaded rows that still match: the footer's "shown" (rows kept after they stopped matching are not counted). */
export function shownCount(s: LiveState): number {
  const left = new Set(s.left);
  return s.rows.filter((r) => !left.has(r.id)).length;
}

/** The "N new" pill's number. */
export function newCount(s: LiveState): number {
  return s.newIds.length;
}

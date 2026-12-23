import { groupOrder, type FactGroup } from "./vocab";

/** The list's order (the server's `FactOrder`): stale first everywhere but a card scope, which lists file order. */
export type FactListOrder = "stale-first" | "card-order";

/** The server's keyset key: stale first = group rank, stale desc, `updatedAt` desc, `rowId` desc; card order = `ordinal`. */
export interface FactOrderKey {
  stale: boolean;
  updatedAt: string;
  rowId: number;
  ordinal: number;
}

/** A loaded or pending row: its id, its group and the key it was placed by. */
export interface LiveFactRow {
  id: string;
  group: FactGroup;
  orderKey: FactOrderKey;
}

/**
 * One list's live state. A change never moves a loaded row. `pulsed` changed; `left` stopped matching (kept, dimmed, not
 * counted); `pending` wait while scrolled away; `successors` remembers a superseding row not seen yet.
 */
export interface FactsListState {
  rows: LiveFactRow[];
  endReached: boolean;
  pulsed: Set<string>;
  left: Set<string>;
  pending: Map<string, LiveFactRow>;
  newCount: number;
  successors: Map<string, string>;
}

/** A fact the `changedFacts` query named: whether it matches the list's filter, its group and keyset key, and its
 * successor when an edit superseded it. */
export interface ChangedFact extends LiveFactRow {
  matches: boolean;
  supersededBy?: string | null;
}

export function emptyFactsList(rows: LiveFactRow[] = [], endReached = false): FactsListState {
  return { rows: [...rows], endReached, pulsed: new Set(), left: new Set(), pending: new Map(), newCount: 0, successors: new Map() };
}

const rank = (g: FactGroup) => groupOrder.indexOf(g);

/** [epoch ms, fraction ns]: orders instants under 1 ms apart as .NET ticks do, which `Date.parse` cannot. */
function instant(iso: string): [number, number] {
  const m = /\.(\d+)/.exec(iso);
  const whole = Date.parse(m ? iso.replace(m[0], "") : iso);
  const ns = m ? Number(m[1]!.slice(0, 9).padEnd(9, "0")) : 0;
  return [whole, ns];
}

function compareInstants(a: string, b: string): number {
  const [aw, an] = instant(a);
  const [bw, bn] = instant(b);
  return aw - bw || an - bn;
}

export function compareFactRows(order: FactListOrder): (a: LiveFactRow, b: LiveFactRow) => number {
  if (order === "card-order") return (a, b) => a.orderKey.ordinal - b.orderKey.ordinal || a.orderKey.rowId - b.orderKey.rowId;
  return (a, b) => rank(a.group) - rank(b.group) || Number(b.orderKey.stale) - Number(a.orderKey.stale) || compareInstants(b.orderKey.updatedAt, a.orderKey.updatedAt) || b.orderKey.rowId - a.orderKey.rowId;
}

const rowOf = (c: LiveFactRow): LiveFactRow => ({ id: c.id, group: c.group, orderKey: { ...c.orderKey } });

/** Merges one batch of changed facts; pure, the state passed in is never changed. The last change of an id in the
 * batch wins.
 * - a loaded row pulses in place, entering `left` when it stops matching and leaving it when it matches again;
 * - a loaded row superseded by a matching successor (this batch's change, or a pending one) is replaced in place by
 *   the successor, which pulses and is not new; a successor not seen yet is remembered and pairs when it arrives;
 *   a successor that does not match, or is loaded already, leaves the old row to the rule above;
 * - a new matching fact goes in at its place with a pulse when the list is at the top and the place is inside the
 *   loaded rows (or the list reached its end); while scrolled away it joins `pending`. A place past the loaded rows
 *   comes with paging (and leaves `pending`); a fact that stops matching leaves `pending`. */
export function mergeChangedFacts(s: FactsListState, changed: ChangedFact[], ctx: { order: FactListOrder; atTop: boolean }): FactsListState {
  const last = new Map<string, ChangedFact>();
  for (const c of changed) {
    last.delete(c.id);
    last.set(c.id, c);
  }
  const cmp = compareFactRows(ctx.order);
  let rows = [...s.rows];
  const pulsed = new Set(s.pulsed);
  const left = new Set(s.left);
  const pending = new Map(s.pending);
  const successors = new Map(s.successors);
  const loaded = (id: string) => rows.some((r) => r.id === id);
  const replace = (oldId: string, next: LiveFactRow) => {
    rows = rows.map((r) => (r.id === oldId ? rowOf(next) : r));
    left.delete(oldId);
    pulsed.delete(oldId);
    successors.delete(oldId);
    pulsed.add(next.id);
    pending.delete(next.id);
  };

  for (const c of last.values()) {
    if (!loaded(c.id)) continue;
    const sid = c.supersededBy;
    if (sid && !loaded(sid)) {
      const inBatch = last.get(sid);
      const next = inBatch ? (inBatch.matches ? inBatch : undefined) : pending.get(sid);
      if (next) {
        replace(c.id, next);
        continue;
      }
      if (!inBatch) successors.set(c.id, sid);
    }
    pulsed.add(c.id);
    rows = rows.map((r) => (r.id === c.id ? { ...rowOf(c) } : r)); // in place, with the group and key the change reports
    if (c.matches) {
      left.delete(c.id);
      successors.delete(c.id);
    } else left.add(c.id);
  }

  for (const c of last.values()) {
    if (loaded(c.id)) continue; // loaded, or placed as a successor above
    if (!c.matches) {
      pending.delete(c.id);
      continue;
    }
    const waiting = [...successors].find(([oldId, sid]) => sid === c.id && loaded(oldId));
    if (waiting) {
      replace(waiting[0], c);
      continue;
    }
    const at = rows.findIndex((r) => cmp(c, r) < 0);
    if (at < 0 && !s.endReached) {
      pending.delete(c.id); // its place is on a page not loaded yet: paging brings it, the pill never counts it
      continue;
    }
    if (!ctx.atTop) {
      pending.set(c.id, rowOf(c));
      continue;
    }
    const i = at < 0 ? rows.length : at;
    rows = [...rows.slice(0, i), rowOf(c), ...rows.slice(i)];
    pulsed.add(c.id);
    pending.delete(c.id);
  }
  return { rows, endReached: s.endReached, pulsed, left, pending, newCount: pending.size, successors };
}

/** A page arrived by scrolling: its rows go after the loaded ones (an id already loaded, e.g. inserted live, is not
 * added twice), leave `pending` now that they are on screen, and `endReached` is the page's. Pure. */
export function appendFactsPage(s: FactsListState, page: LiveFactRow[], endReached: boolean): FactsListState {
  const ids = new Set(s.rows.map((r) => r.id));
  const fresh: LiveFactRow[] = [];
  for (const r of page) {
    if (ids.has(r.id)) continue;
    ids.add(r.id);
    fresh.push(rowOf(r));
  }
  const pending = new Map([...s.pending].filter(([id]) => !ids.has(id)));
  const successors = new Map([...s.successors].filter(([, sid]) => !ids.has(sid)));
  return { ...s, rows: [...s.rows, ...fresh], endReached, pending, newCount: pending.size, successors };
}

/** Loaded rows of one group that still match (the footer's `shown`). */
export function shownFactsCount(s: FactsListState, group: FactGroup = "own"): number {
  return s.rows.filter((r) => r.group === group && !s.left.has(r.id)).length;
}

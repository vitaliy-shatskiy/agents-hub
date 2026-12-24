import type { GraphMode, Id, LayoutMetrics } from "./types";

export interface GroupRows {
  id: Id;
  members: readonly Id[];
}

/**
 * Rows on one canvas-wide grid: each column centred on the tallest by whole rows; "+N more" only adds rows below; a
 * group takes an empty row above and below; Path mode uses 2 x path index.
 */
export function placeRows(
  columns: Map<number, Id[]>,
  groups: readonly GroupRows[],
  mode: GraphMode,
  m: LayoutMetrics,
  top: number,
  pathRow?: (id: Id) => number,
): { y: Map<Id, number>; groupRows: Map<Id, { y: number; h: number; titleY: number }>; rows: number } {
  const y = new Map<Id, number>();
  const groupRows = new Map<Id, { y: number; h: number; titleY: number }>();
  const keys = [...columns.keys()].sort((a, b) => a - b);
  if (mode === "path") {
    let rows = 0;
    for (const c of keys)
      for (const id of columns.get(c) as Id[]) {
        const r = 2 * (pathRow ? pathRow(id) : 0);
        y.set(id, top + m.rowPitch * r);
        rows = Math.max(rows, r + 1);
      }
    return { y, groupRows, rows };
  }
  const first = new Map<Id, GroupRows>();
  const lastOf = new Set<Id>();
  for (const g of groups) {
    const head = g.members[0];
    const tail = g.members[g.members.length - 1];
    if (head === undefined || tail === undefined) continue;
    first.set(head, g);
    lastOf.add(tail);
  }
  // Centring counts a group at its first `pileStep` members and its "+N more" at most, so "+N more" only adds rows below.
  const local = new Map<number, { at: Map<Id, number>; used: number; counted: number }>();
  let tallest = 0;
  for (const c of keys) {
    const at = new Map<Id, number>();
    let r = 0;
    let beyond = 0;
    for (const id of columns.get(c) as Id[]) {
      const g = first.get(id);
      if (g) {
        r += 1;
        beyond += Math.max(0, g.members.length - (m.pileStep + 1));
      }
      at.set(id, r);
      r += 1;
      if (lastOf.has(id)) r += 1;
    }
    local.set(c, { at, used: r, counted: r - beyond });
    tallest = Math.max(tallest, r - beyond);
  }
  let rows = 0;
  for (const c of keys) {
    const { at, used, counted } = local.get(c) as { at: Map<Id, number>; used: number; counted: number };
    const shift = Math.floor((tallest - counted) / 2);
    for (const id of columns.get(c) as Id[]) y.set(id, top + m.rowPitch * ((at.get(id) as number) + shift));
    rows = Math.max(rows, shift + used);
  }
  for (const g of groups) {
    const head = g.members[0];
    const tail = g.members[g.members.length - 1];
    if (head === undefined || tail === undefined) continue;
    const y0 = (y.get(head) as number) - m.groupPad;
    const h = (y.get(tail) as number) + m.nodeH + m.groupPad - y0;
    groupRows.set(g.id, { y: y0, h, titleY: y0 - Math.floor(m.groupTitleH / 2) });
  }
  return { y, groupRows, rows };
}

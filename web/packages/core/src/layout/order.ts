import { byCodeUnit, rankIn } from "./geometry";
import { rowOf } from "./layer";
import type { GraphLayoutInput, Id, LayoutNodeIn } from "./types";

/** The column nearer the focus (Path mode: the one to the left). */
export const innerOf = (c: number): number => (c > 0 ? c - 1 : c + 1);

/**
 * Order inside every column: hop 1 by edge type, node type, name, id; deeper hops by their parent's position first, so
 * the walk's edges never cross. Path mode: by row. Code-unit order.
 */
export function orderColumns(input: GraphLayoutInput, columns: Map<number, Id[]>): Map<number, Id[]> {
  const byId = new Map<Id, LayoutNodeIn>();
  for (const n of input.nodes) byId.set(n.id, n);
  const keys = [...columns.keys()].sort((a, b) => Math.abs(a) - Math.abs(b) || a - b);
  const out = new Map<number, Id[]>();
  const node = (id: Id) => byId.get(id) as LayoutNodeIn;
  const sameKeys = (x: LayoutNodeIn, y: LayoutNodeIn) =>
    rankIn(input.edgeTypeOrder, x.viaType ?? "") - rankIn(input.edgeTypeOrder, y.viaType ?? "") ||
    byCodeUnit(x.viaType ?? "", y.viaType ?? "") ||
    rankIn(input.typeOrder, x.type) - rankIn(input.typeOrder, y.type) ||
    byCodeUnit(x.type, y.type) ||
    byCodeUnit(x.name, y.name) ||
    byCodeUnit(x.id, y.id);
  for (const c of keys) {
    const ids = [...(columns.get(c) as Id[])];
    if (input.mode === "path") ids.sort((a, b) => rowOf(node(a)) - rowOf(node(b)) || byCodeUnit(a, b));
    else if (Math.abs(c) <= 1) ids.sort((a, b) => sameKeys(node(a), node(b)));
    else {
      const prev = out.get(innerOf(c)) ?? [];
      const at = new Map<Id, number>();
      prev.forEach((id, i) => at.set(id, i));
      const parent = (n: LayoutNodeIn) => (n.via === null ? prev.length : (at.get(n.via) ?? prev.length));
      ids.sort((a, b) => parent(node(a)) - parent(node(b)) || sameKeys(node(a), node(b)));
    }
    out.set(c, ids);
  }
  return out;
}

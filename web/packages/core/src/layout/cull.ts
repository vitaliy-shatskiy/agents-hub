import { byCodeUnit, rankIn } from "./geometry";
import type { GraphLayoutInput, Id, LayoutMetrics, LayoutNodeIn } from "./types";

export interface Placed {
  kind: "node" | "pile" | "stack";
  column: number;
  type: string;
  members?: Id[];
  group?: Id;
}
export interface Culled {
  placed: Map<Id, Placed>;
  owner: Map<Id, Id>; // every node in view -> the placed node that stands for it (itself, a pile, a "more:" or "stack:" node)
  groups: { id: Id; pile: Id; column: number; type: string; members: Id[]; total: number }[];
  columnsOf: Map<number, Id[]>; // the placed ids of every column, top to bottom (a group: its members, then its "+N more")
  piles: number; // piles in view, opened or closed
}

/** The type a level's per-column stack shows: it stands for nodes of every type. */
export const STACK_TYPE = "mixed";

/**
 * Semantic zoom. near: over `pileOver` nodes they pile per (column, type); an opened pile shows its first members plus
 * "+N more". middle/far: top K per column, the rest one stack.
 * A stack never stands for one node; the focus is never culled; Path mode never culls.
 */
export function cull(input: GraphLayoutInput, order: Map<number, Id[]>, m: LayoutMetrics): Culled {
  const byId = new Map<Id, LayoutNodeIn>();
  for (const n of input.nodes) byId.set(n.id, n);
  const placed = new Map<Id, Placed>();
  const owner = new Map<Id, Id>();
  const groups: Culled["groups"] = [];
  const columnsOf = new Map<number, Id[]>();
  const keys = [...order.keys()].sort((a, b) => a - b);
  const self = (id: Id, c: number, out: Id[]) => {
    const n = byId.get(id) as LayoutNodeIn;
    placed.set(id, { kind: "node", column: c, type: n.type });
    owner.set(id, id);
    out.push(id);
  };
  let piles = 0;
  const piled = input.mode !== "path" && input.zoom === "near" && input.nodes.length - 1 > m.pileOver;
  for (const c of keys) {
    const ids = order.get(c) as Id[];
    const out: Id[] = [];
    columnsOf.set(c, out);
    if (c === 0 || input.mode === "path") {
      for (const id of ids) self(id, c, out);
      continue;
    }
    if (input.zoom === "near" && !piled) {
      for (const id of ids) self(id, c, out);
      continue;
    }
    if (piled) {
      const byType = new Map<string, Id[]>();
      for (const id of ids) {
        const t = (byId.get(id) as LayoutNodeIn).type;
        const list = byType.get(t);
        if (list) list.push(id);
        else byType.set(t, [id]);
      }
      const types = [...byType.keys()].sort((a, b) => rankIn(input.typeOrder, a) - rankIn(input.typeOrder, b) || byCodeUnit(a, b));
      for (const t of types) {
        const members = byType.get(t) as Id[];
        // one node is drawn as itself, never as a pile of one
        if (members.length === 1) {
          self(members[0] as Id, c, out);
          continue;
        }
        const pile = `pile:${c}:${t}`;
        piles++;
        const open = Object.hasOwn(input.openPiles, pile) ? Math.floor(input.openPiles[pile] as number) : 0;
        if (!(open >= 1)) {
          placed.set(pile, { kind: "pile", column: c, type: t, members });
          members.forEach((id) => owner.set(id, pile));
          out.push(pile);
          continue;
        }
        // one member left over is drawn, never a "+1 more"
        const shown = members.length - open <= 1 ? members : members.slice(0, open);
        const hidden = members.slice(shown.length);
        const groupMembers: Id[] = [];
        for (const id of shown) {
          self(id, c, groupMembers);
          (placed.get(id) as Placed).group = pile;
        }
        if (hidden.length > 0) {
          const more = `more:${c}:${t}`;
          placed.set(more, { kind: "stack", column: c, type: t, members: hidden, group: pile });
          hidden.forEach((id) => owner.set(id, more));
          groupMembers.push(more);
        }
        groups.push({ id: pile, pile, column: c, type: t, members: groupMembers, total: members.length });
        out.push(...groupMembers);
      }
      continue;
    }
    const k = input.zoom === "far" ? m.topK.far : m.topK.middle;
    // one node over the K is drawn, never a "+1 more"
    if (ids.length <= k + 1) {
      for (const id of ids) self(id, c, out);
      continue;
    }
    const at = new Map<Id, number>();
    ids.forEach((id, i) => at.set(id, i));
    const ranked = [...ids].sort((a, b) => (byId.get(b) as LayoutNodeIn).degree - (byId.get(a) as LayoutNodeIn).degree || (at.get(a) as number) - (at.get(b) as number));
    const keep = new Set(ranked.slice(0, k));
    const rest: Id[] = [];
    for (const id of ids) {
      if (keep.has(id)) self(id, c, out);
      else rest.push(id);
    }
    const stack = `stack:${c}`;
    placed.set(stack, { kind: "stack", column: c, type: STACK_TYPE, members: rest });
    for (const id of rest) owner.set(id, stack);
    out.push(stack);
  }
  return { placed, owner, groups, columnsOf, piles };
}

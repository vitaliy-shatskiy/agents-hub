import type { BandLayoutInput, BandNodeIn } from "./bands";
import { byCodeUnit } from "./geometry";
import type { Id, LayoutMetrics } from "./types";

export interface BandStack {
  id: Id; // "stack:<group>"
  group: Id;
  members: Id[]; // code-unit order
  ranked: Id[]; // the same nodes in rank order: the ones the next level draws first
  flagged: number; // the flagged nodes among them
}
export interface BandCull {
  kept: Map<Id, BandNodeIn[]>; // per group, in rank order
  stacks: Map<Id, BandStack>; // per group that has one
  owner: Map<Id, Id>; // input node -> itself or its group's stack
}

/**
 * Per group keeps the top K (far 3, middle 8, near all) by flag, degree, name, id; the rest go behind one stack.
 * `input.keep` is always drawn.
 */
export function bandsCull(input: BandLayoutInput, topK: LayoutMetrics["topK"]): BandCull {
  const k = input.zoom === "far" ? topK.far : input.zoom === "middle" ? topK.middle : Number.POSITIVE_INFINITY;
  const byGroup = new Map<Id, BandNodeIn[]>();
  for (const g of input.groups) byGroup.set(g.id, []);
  for (const n of input.nodes) (byGroup.get(n.group) as BandNodeIn[]).push(n);
  const kept = new Map<Id, BandNodeIn[]>();
  const stacks = new Map<Id, BandStack>();
  const owner = new Map<Id, Id>();
  for (const [group, nodes] of byGroup) {
    const ranked = [...nodes].sort((a, b) => (b.flag ?? 0) - (a.flag ?? 0) || b.degree - a.degree || byCodeUnit(a.name, b.name) || byCodeUnit(a.id, b.id));
    let top = ranked.slice(0, k);
    // the selected node is always drawn: it takes the last place of its group
    const kept1 = input.keep === undefined ? undefined : ranked.find((n) => n.id === input.keep);
    if (kept1 !== undefined && !top.includes(kept1)) top = [...top.slice(0, -1), kept1];
    // never a stack smaller than `stackMin`
    if (ranked.length - top.length < (input.stackMin ?? 1)) top = ranked;
    const rest = ranked.filter((n) => !top.includes(n));
    kept.set(group, top);
    for (const n of top) owner.set(n.id, n.id);
    if (rest.length === 0) continue;
    const id = `stack:${group}`;
    stacks.set(group, { id, group, members: rest.map((n) => n.id).sort(byCodeUnit), ranked: rest.map((n) => n.id), flagged: rest.filter((n) => (n.flag ?? 0) > 0).length });
    for (const n of rest) owner.set(n.id, id);
  }
  return { kept, stacks, owner };
}

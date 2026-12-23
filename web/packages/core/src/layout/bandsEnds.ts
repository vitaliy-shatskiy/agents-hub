import type { BandEdgeIn, BandLayoutInput } from "./bands";
import type { BandCull } from "./bandsCull";
import type { BandGrid } from "./bandsGrid";
import { byCodeUnit } from "./geometry";
import { mergedOf, type RoutePreLine } from "./route";
import type { DiffMark, Id } from "./types";

/** One pair of ends in a gap: `ids` are the edges its lines carry. */
export interface GapPair {
  a: Id;
  b: Id;
  ids: readonly Id[];
}
export const pairKey = (a: Id, b: Id): string => `${a}|${b}`;
export const frameEnd = (group: Id): Id => `group:${group}`;

/**
 * Bus owners of a gap: the end with the most unowned pairs owns them all (ties: more edges, smaller id), until every
 * pair has an owner.
 */
export function gapOwners(lines: readonly GapPair[]): Map<string, Id> {
  const pairs = new Map<string, { a: Id; b: Id; edges: number }>();
  for (const l of lines) {
    const key = pairKey(l.a, l.b);
    const p = pairs.get(key);
    if (p) p.edges += l.ids.length;
    else pairs.set(key, { a: l.a, b: l.b, edges: l.ids.length });
  }
  const owners = new Map<string, Id>();
  while (owners.size < pairs.size) {
    const tally = new Map<Id, { lines: number; edges: number }>();
    for (const [key, p] of pairs) {
      if (owners.has(key)) continue;
      for (const end of [p.a, p.b]) {
        const t = tally.get(end) ?? { lines: 0, edges: 0 };
        t.lines++;
        t.edges += p.edges;
        tally.set(end, t);
      }
    }
    let best: Id | null = null;
    for (const [end, t] of tally) {
      const b = best === null ? undefined : tally.get(best);
      if (b === undefined || t.lines > b.lines || (t.lines === b.lines && (t.edges > b.edges || (t.edges === b.edges && byCodeUnit(end, best as Id) < 0)))) best = end;
    }
    for (const [key, p] of pairs) if (!owners.has(key) && (p.a === best || p.b === best)) owners.set(key, best);
  }
  return owners;
}

export interface BandEnds {
  pre: RoutePreLine[];
  inside: Id[];
  col: Map<Id, number>; // every possible end (placed node, stack, "group:<id>") -> its band's column
}

/**
 * An edge inside a group is held; others join the line of their end pair (a node alone in its grid column, else its
 * group frame). Adjacent bands: bus; same band: bracket; further: jump. Quiet edges make their own held line.
 */
export function bandsEnds(input: BandLayoutInput, c: BandCull, grid: BandGrid): BandEnds {
  const col = new Map<Id, number>();
  for (const [id, cell] of grid.cells) col.set(id, cell.col);
  for (const [id, f] of grid.frames) col.set(frameEnd(id), f.col);
  const groupOf = new Map(input.nodes.map((n) => [n.id, n.group]));
  const endOf = (node: Id): Id => {
    const placed = c.owner.get(node) as Id;
    return grid.alone.has(placed) ? placed : frameEnd(groupOf.get(node) as Id);
  };
  const inside: Id[] = [];
  const lines = new Map<string, { a: Id; b: Id; cls: RoutePreLine["cls"]; quiet: boolean; edges: BandEdgeIn[]; toA: boolean; toB: boolean }>();
  for (const e of [...input.edges].sort((p, q) => byCodeUnit(p.id, q.id))) {
    if (groupOf.get(e.from) === groupOf.get(e.to)) {
      inside.push(e.id);
      continue;
    }
    const from = endOf(e.from);
    const to = endOf(e.to);
    const cf = col.get(from) as number;
    const ct = col.get(to) as number;
    const first = cf !== ct ? cf < ct : byCodeUnit(from, to) < 0;
    const [a, b] = first ? [from, to] : [to, from];
    const span = Math.abs(cf - ct);
    const quiet = e.quiet === true;
    const key = quiet ? `${pairKey(a, b)}|quiet` : pairKey(a, b);
    const l = lines.get(key) ?? { a, b, cls: span === 0 ? "bracket" : span === 1 ? "bus" : "jump", quiet, edges: [], toA: false, toB: false };
    l.edges.push(e);
    if (to === a) l.toA = true;
    else l.toB = true;
    lines.set(key, l);
  }
  const pre = [...lines.keys()].sort(byCodeUnit).map((key): RoutePreLine => {
    const l = lines.get(key) as NonNullable<ReturnType<typeof lines.get>>;
    const marks = [...new Set(l.edges.map((e) => e.diff).filter((d): d is DiffMark => d !== undefined))];
    return {
      id: key,
      ...mergedOf(l.edges),
      a: l.a,
      b: l.b,
      cls: l.cls,
      headA: l.toA,
      headB: l.toB,
      towardFocus: true, // a band canvas has no focus: every base line is drawn strong
      ...(marks.length > 0 ? { diff: marks.length === 1 ? marks[0] : ("changed" as const) } : {}),
      ...(l.quiet ? { quiet: true } : {}),
    };
  });
  return { pre, inside, col };
}

import { byCodeUnit } from "./geometry";
import type { EdgeOrigin, GraphMode, Id, LayoutMetrics } from "./types";

/** A line before routing: the edges between one pair of placed nodes. */
export interface PreLine {
  id: Id;
  ids: Id[];
  a: Id;
  b: Id;
  cls: "bracket" | "bus" | "row" | "jump";
  type: string;
  types: string[]; // the edge types it carries, code-unit order (a mixed line ranks by its strongest)
  headA: boolean;
  headB: boolean;
  towardFocus: boolean;
  planned: boolean;
  origin: EdgeOrigin;
  onPath?: 0 | 1 | 2;
}

/**
 * The lanes of one gap, counted from `inner` outward in `dir`: brackets, the reserved jump lane, then one bus run per
 * owner. A margin gap holds brackets only.
 */
export interface Gap {
  inner: number;
  outer: number;
  dir: 1 | -1;
  margin: boolean;
  brackets: { line: Id; lane: number }[];
  buses: { owner: Id; lane: number }[];
  jumpLane: number | null;
  need: number;
  width: number;
}

/** +1 when a bus's far nodes all lie below its owner, -1 when all above, 0 when on both sides. */
const sideOf = (s: { top: number; bottom: number }, ownerY: number): 1 | -1 | 0 => (s.top === ownerY ? 1 : s.bottom === ownerY ? -1 : 0);

/** Who owns a bus run. */
export type OwnerPolicy = (a: Id, b: Id) => Id;
export const nearerFocus: OwnerPolicy = (a) => a;

export interface LaneContext {
  mode: GraphMode;
  columns: readonly number[]; // present columns, ascending
  col: (id: Id) => number;
  from: Id;
  to: Id | undefined;
  owner?: OwnerPolicy;
  held?: ReadonlySet<Id>; // lines held back from the base picture (capped, quiet)
}

/** The gaps between neighbouring present columns and, outside Path mode, the margin beyond each outermost side column. */
export function gapsOf(ctx: LaneContext): Gap[] {
  const cols = ctx.columns;
  const last = cols[cols.length - 1] ?? 0;
  const out: Gap[] = [];
  const gap = (inner: number, outer: number, dir: 1 | -1, margin: boolean): Gap => ({ inner, outer, dir, margin, brackets: [], buses: [], jumpLane: null, need: 0, width: 0 });
  for (let i = 0; i + 1 < cols.length; i++) {
    const k1 = cols[i] as number;
    const k2 = cols[i + 1] as number;
    if (ctx.mode === "path") out.push(k2 === last && k1 !== 0 ? gap(k2, k1, -1, false) : gap(k1, k2, 1, false));
    else if (k2 <= 0) out.push(gap(k2, k1, -1, false));
    else out.push(gap(k1, k2, 1, false));
  }
  if (ctx.mode !== "path") {
    const first = cols[0] ?? 0;
    if (first < 0) out.push(gap(first, first - 1, -1, true));
    if (last > 0) out.push(gap(last, last + 1, 1, true));
  }
  return out;
}

export const gapKey = (inner: number, outer: number): string => `${inner}>${outer}`;

/** The gap a line runs in (a bracket: the one on its column's side away from the focus); null for jumps and straight path rows. */
export function gapKeyOf(line: Pick<PreLine, "a" | "b" | "cls">, ctx: LaneContext): string | null {
  const ca = ctx.col(line.a);
  const cb = ctx.col(line.b);
  if (line.cls === "bracket") {
    if (ctx.mode === "neighbourhood" && ca < 0) {
      const next = ctx.columns.filter((c) => c < ca);
      return gapKey(ca, next.length > 0 ? (next[next.length - 1] as number) : ca - 1);
    }
    const next = ctx.columns.find((c) => c > ca);
    return gapKey(ca, next ?? ca + 1);
  }
  if (line.cls === "bus") return gapKey(ca, cb);
  if (line.cls === "row") {
    const last = ctx.columns[ctx.columns.length - 1] ?? 0;
    const fromEnd = line.a === ctx.from;
    const toEnd = line.b === ctx.to;
    if (fromEnd && toEnd) return null;
    if (fromEnd) return gapKey(0, 1);
    if (toEnd) return last === 1 ? gapKey(0, 1) : gapKey(last, last - 1);
    return null;
  }
  return null;
}

/** The end of a bus or path line that owns its run in the gap. */
export function busOwner(line: Pick<PreLine, "a" | "b" | "cls">, ctx: LaneContext): Id {
  if (line.cls === "row") return line.b === ctx.to && line.a !== ctx.from ? line.b : line.a;
  return (ctx.owner ?? nearerFocus)(line.a, line.b);
}

/**
 * Lanes from `busOffset` outward, one per segment: brackets (shortest innermost), the jump lane, then one bus per owner,
 * ordered so nested spans do not cross. A straight run takes no lane. Depends on y only.
 */
export function assignLanes(lines: readonly PreLine[], y: Map<Id, number>, m: LayoutMetrics, ctx: LaneContext): Map<string, Gap> {
  const gaps = new Map<string, Gap>();
  for (const g of gapsOf(ctx)) gaps.set(gapKey(g.inner, g.outer), g);
  const yOf = (id: Id) => y.get(id) as number;
  const hasJumps = lines.some((l) => l.cls === "jump");
  const bracketsIn = new Map<string, PreLine[]>();
  const busIn = new Map<string, Map<Id, { top: number; bottom: number }>>();
  const live = new Set<string>(); // "<gap>|<owner>" of the owners with a line in the base picture
  for (const l of lines) {
    const key = gapKeyOf(l, ctx);
    if (key === null || !gaps.has(key)) continue;
    if (l.cls === "bracket") {
      const list = bracketsIn.get(key);
      if (list) list.push(l);
      else bracketsIn.set(key, [l]);
      continue;
    }
    const owner = busOwner(l, ctx);
    const far = owner === l.a ? l.b : l.a;
    const spans = busIn.get(key) ?? new Map<Id, { top: number; bottom: number }>();
    busIn.set(key, spans);
    const s = spans.get(owner) ?? { top: yOf(owner), bottom: yOf(owner) };
    s.top = Math.min(s.top, yOf(far));
    s.bottom = Math.max(s.bottom, yOf(far));
    spans.set(owner, s);
    if (ctx.held?.has(l.id) !== true) live.add(`${key}|${owner}`);
  }
  const keys = [...gaps.keys()].sort(byCodeUnit);
  for (const key of keys) {
    const g = gaps.get(key) as Gap;
    const brs = (bracketsIn.get(key) ?? []).map((l) => {
      const ya = yOf(l.a);
      const yb = yOf(l.b);
      return { id: l.id, top: Math.min(ya, yb), bottom: Math.max(ya, yb) };
    });
    brs.sort((p, q) => p.bottom - p.top - (q.bottom - q.top) || p.top - q.top || byCodeUnit(p.id, q.id));
    let next = 0;
    const take = () => m.busOffset + m.lane * next++;
    for (const b of brs) g.brackets.push({ line: b.id, lane: take() });
    g.brackets.sort((p, q) => byCodeUnit(p.line, q.line));
    if (hasJumps && !g.margin) g.jumpLane = take();
    const spans = busIn.get(key);
    const owners = spans ? [...spans.keys()].sort(byCodeUnit) : [];
    const sorted = owners
      .map((o) => ({ owner: o, ...(spans?.get(o) as { top: number; bottom: number }) }))
      .filter((s) => s.bottom > s.top)
      .sort((p, q) => {
        const dp = sideOf(p, yOf(p.owner));
        const dq = sideOf(q, yOf(q.owner));
        if ((dp === 0) !== (dq === 0)) return dp === 0 ? 1 : -1;
        if (dp === 0) return p.bottom - p.top - (q.bottom - q.top) || p.top - q.top || byCodeUnit(p.owner, q.owner);
        return dq * yOf(q.owner) - dp * yOf(p.owner) || byCodeUnit(p.owner, q.owner);
      });
    // An outer-column owner runs in from the outer face, beyond every inner lane; held owners of a column share one
    // lane.
    const isOuter = (s: { owner: Id }) => ctx.col(s.owner) === g.outer;
    for (const column of [sorted.filter((s) => !isOuter(s)), sorted.filter(isOuter)]) {
      const held = column.filter((s) => !live.has(`${key}|${s.owner}`));
      for (const s of column) if (live.has(`${key}|${s.owner}`)) g.buses.push({ owner: s.owner, lane: take() });
      if (held.length === 0) continue;
      const lane = take();
      for (const s of held) g.buses.push({ owner: s.owner, lane });
    }
    g.buses.sort((p, q) => byCodeUnit(p.owner, q.owner));
    // a margin holding brackets keeps a fixed room for their plates (no text is measured here)
    const after = g.margin && g.brackets.length > 0 ? Math.max(m.entryMin, m.bracketLabelRoom) : m.entryMin;
    g.need = next > 0 ? m.busOffset + m.lane * (next - 1) + after : 0;
  }
  return gaps;
}

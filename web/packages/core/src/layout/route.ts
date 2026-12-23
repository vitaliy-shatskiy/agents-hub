import type { Culled } from "./cull";
import { byCodeUnit, rankIn, simplify } from "./geometry";
import { busOwner, gapKeyOf, type Gap, type LaneContext, type PreLine } from "./lanes";
import { defaultCap, type CapRule, type DiffMark, type EdgeClass, type EdgeOrigin, type GraphLayoutInput, type Id, type LayoutEdgeIn, type LayoutMetrics, type LayoutNodeIn, type Line, type Point } from "./types";

/** A pre-line for `routeLines`: may be `quiet` (held, never capped) or carry `diff`. */
export type RoutePreLine = PreLine & { diff?: DiffMark; quiet?: boolean };
export type EndKind = "node" | "pile" | "stack" | "group";

const strongestType = (l: Pick<PreLine, "types">, edgeTypeOrder: readonly string[]) => Math.min(...l.types.map((t) => rankIn(edgeTypeOrder, t)));

/**
 * The one cap: admitted lines (never jumps or quiet ones) are ranked and kept while they fit `edgeCap`; the first that
 * does not and all after it are capped.
 */
export function capLines(pre: readonly RoutePreLine[], rule: CapRule, edgeCap: number, o: { focus: Id; edgeTypeOrder: readonly string[]; kindOf: (id: Id) => EndKind }): Set<Id> {
  const rankType = (l: RoutePreLine) => strongestType(l, o.edgeTypeOrder);
  const capable = pre.filter((l) => l.cls !== "jump" && l.quiet !== true && (rule.ends === "all" || (o.kindOf(l.a) === "node" && o.kindOf(l.b) === "node")));
  const incident = (l: RoutePreLine) => (l.a === o.focus || l.b === o.focus ? 0 : 1);
  const marked = (l: RoutePreLine) => (rule.diffFirst === true && l.diff !== undefined ? 0 : 1);
  if (rule.rank === "focus") capable.sort((p, q) => incident(p) - incident(q) || Number(q.towardFocus) - Number(p.towardFocus) || rankType(p) - rankType(q) || byCodeUnit(p.id, q.id));
  else capable.sort((p, q) => marked(p) - marked(q) || q.ids.length - p.ids.length || rankType(p) - rankType(q) || byCodeUnit(p.id, q.id));
  const capped = new Set<Id>();
  let sum = 0;
  let over = false;
  for (const l of capable) {
    const cost = rule.unit === "lines" ? 1 : l.ids.length;
    if (!over && sum + cost <= edgeCap) sum += cost;
    else {
      over = true;
      capped.add(l.id);
    }
  }
  return capped;
}

/** An edge is the walk's own when it is the step a node was reached by; the focus's edges count too. */
function towardFocus(e: LayoutEdgeIn, byId: Map<Id, LayoutNodeIn>, focus: Id): boolean {
  if (e.from === focus || e.to === focus) return true;
  const step = (n: LayoutNodeIn | undefined, other: Id) => n !== undefined && n.via === other && (n.viaType === null || n.viaType === e.type);
  return step(byId.get(e.to), e.from) || step(byId.get(e.from), e.to);
}

/**
 * Merges the edges between one pair of placed nodes into a line. Every edge lands in exactly one of `ids`, `inside`,
 * `offPath`. Lines start at the end nearer the focus.
 */
export function preLines(input: GraphLayoutInput, c: Culled, edgeClass: Map<Id, EdgeClass>): { pre: PreLine[]; inside: Id[]; offPath: Id[] } {
  const byId = new Map<Id, LayoutNodeIn>();
  for (const n of input.nodes) byId.set(n.id, n);
  const at = new Map<Id, number>();
  for (const k of [...c.columnsOf.keys()].sort((a, b) => a - b)) (c.columnsOf.get(k) as Id[]).forEach((id, i) => at.set(id, i));
  const colOf = (id: Id) => c.placed.get(id)?.column as number;
  const edges = [...input.edges].sort((a, b) => byCodeUnit(a.id, b.id));
  const inside: Id[] = [];
  const offPath: Id[] = [];
  const groups = new Map<string, { a: Id; b: Id; cls: PreLine["cls"]; edges: LayoutEdgeIn[] }>();
  const keys: string[] = [];
  for (const e of edges) {
    const pa = c.owner.get(e.from) as Id;
    const pb = c.owner.get(e.to) as Id;
    if (pa === pb) {
      inside.push(e.id);
      continue;
    }
    const cls = edgeClass.get(e.id);
    if (cls === undefined) {
      offPath.push(e.id);
      continue;
    }
    const ca = colOf(pa);
    const cb = colOf(pb);
    let first: boolean;
    if (cls === "bracket") first = (at.get(pa) as number) < (at.get(pb) as number);
    else if (cls === "bus" && input.mode === "neighbourhood") first = Math.abs(ca) < Math.abs(cb);
    else first = ca < cb;
    const [a, b] = first ? [pa, pb] : [pb, pa];
    const key = `${a}|${b}`;
    const g = groups.get(key);
    if (g) g.edges.push(e);
    else {
      groups.set(key, { a, b, cls, edges: [e] });
      keys.push(key);
    }
  }
  keys.sort(byCodeUnit);
  const pre = keys.map((key): PreLine => {
    const g = groups.get(key) as { a: Id; b: Id; cls: PreLine["cls"]; edges: LayoutEdgeIn[] };
    const e0 = g.edges[0] as LayoutEdgeIn;
    const line: PreLine = {
      id: key,
      ...mergedOf(g.edges),
      a: g.a,
      b: g.b,
      cls: g.cls,
      headA: g.edges.some((e) => c.owner.get(e.to) === g.a),
      headB: g.edges.some((e) => c.owner.get(e.to) === g.b),
      towardFocus: g.edges.some((e) => towardFocus(e, byId, input.focus)),
    };
    if (e0.onPath !== undefined) line.onPath = e0.onPath;
    return line;
  });
  return { pre, inside, offPath };
}

/** What a line says of the edges it merges: their ids, the one type they share or "mixed" (`types` in code-unit order), planned only when all are, the first edge's origin. */
export function mergedOf(edges: readonly { id: Id; type: string; origin: EdgeOrigin; planned?: boolean }[]): Pick<PreLine, "ids" | "type" | "types" | "planned" | "origin"> {
  const types = [...new Set(edges.map((e) => e.type))].sort(byCodeUnit);
  return { ids: edges.map((e) => e.id), type: types.length === 1 ? (types[0] as string) : "mixed", types, planned: edges.every((e) => e.planned === true), origin: (edges[0] as { origin: EdgeOrigin }).origin };
}

export const PORTS: readonly number[] = [0, -8, 8, -16, 16];
const ASCENDING: readonly number[] = [...PORTS].sort((a, b) => a - b);

/**
 * Ports of lines entering one node: up to 5 take 0, -8, +8, -16, +16 (another set if a run would ride another line's),
 * top to bottom so they do not cross; more than 5 share ports.
 */
export function portsFor<T>(runs: readonly T[], verdict: (r: T, p: number) => 0 | 1 | 2): Map<T, number> {
  const n = runs.length;
  const out = new Map<T, number>();
  if (n === 0) return out;
  const memo = new Map<string, 0 | 1 | 2>();
  const v = (i: number, p: number): 0 | 1 | 2 => {
    const key = `${i}:${p}`;
    let x = memo.get(key);
    if (x === undefined) {
      x = verdict(runs[i] as T, p);
      memo.set(key, x);
    }
    return x;
  };
  const worst = (c: readonly number[]): number => c.reduce((w, p, i) => Math.max(w, v(i, p)), 0);
  // Shared ports: each line wants a port (an index into ASCENDING); one whose port would ride an unrelated run takes the
  // next port down the node that does not, never above the line before it, so the lines still do not cross.
  const shared = (wants: readonly number[]): number[] => {
    const last = ASCENDING.length - 1;
    let prev = 0;
    return wants.map((w, i) => {
      const want = Math.max(prev, w);
      const tries = [...Array.from({ length: last - want + 1 }, (_, k) => want + k), ...Array.from({ length: want - prev }, (_, k) => want - 1 - k)];
      prev = tries.find((t) => v(i, ASCENDING[t] as number) === 0) ?? tries.find((t) => v(i, ASCENDING[t] as number) <= 1) ?? want;
      return ASCENDING[prev] as number;
    });
  };
  let chosen: number[];
  if (n > PORTS.length) {
    // the first two take -16 and -8, the last two +8 and +16, the middle ones 0
    chosen = shared(runs.map((_, i) => (i < 2 ? i : i >= n - 2 ? i - (n - ASCENDING.length) : 2)));
  } else {
    const candidates: number[][] = [];
    const pick = (start: number, acc: number[]): void => {
      if (acc.length === n) candidates.push([...acc].sort((a, b) => a - b));
      else for (let k = start; k < PORTS.length; k++) pick(k + 1, [...acc, PORTS[k] as number]);
    };
    pick(0, []);
    const first = candidates[0] as number[];
    const free = candidates.find((c) => worst(c) === 0);
    const fallback = free ? undefined : shared(first.map((p) => ASCENDING.indexOf(p)));
    chosen = free ?? (fallback && worst(fallback) === 0 ? fallback : (candidates.find((c) => worst(c) <= 1) ?? fallback ?? first));
  }
  runs.forEach((r, i) => out.set(r, chosen[i] as number));
  return out;
}

interface Seg {
  line: Id;
  ends: readonly [Id, Id];
  y: number;
  lo: number;
  hi: number;
}

export interface RouteContext extends LaneContext {
  height: number;
  nodeH: number;
  kindOf: (id: Id) => EndKind;
  tops: { min: number; max: number }; // the top of the highest box and the bottom of the lowest (nodes and groups)
}

/**
 * Polylines and the cap. Bus: owner face, run, far port. Bracket: face, lane, face. Path row: straight. Jump: over or
 * under every box along its own lane. Default cap: lines between drawn nodes, focus edges first.
 */
export function routeLines(
  pre: readonly RoutePreLine[],
  gaps: Map<string, Gap>,
  y: Map<Id, number>,
  x: Map<number, number>,
  nodeW: number,
  input: GraphLayoutInput,
  m: LayoutMetrics,
  ctx: RouteContext,
): { lines: Line[]; jumps: Line[]; ports: Map<Id, number[]> } {
  const half = Math.floor(ctx.nodeH / 2);
  const left = (id: Id) => x.get(ctx.col(id)) as number;
  const right = (id: Id) => left(id) + nodeW;
  const cy = (id: Id) => (y.get(id) as number) + half;
  const ports = new Map<Id, Set<number>>();
  const usePort = (id: Id, p: number) => {
    const s = ports.get(id) ?? new Set<number>();
    s.add(p);
    ports.set(id, s);
  };
  const faceOf = (g: Gap, c: number) => (g.dir > 0 ? (c === g.inner ? (x.get(c) as number) + nodeW : (x.get(c) as number)) : c === g.inner ? (x.get(c) as number) : (x.get(c) as number) + nodeW);
  const laneX = (g: Gap, offset: number) => faceOf(g, g.inner) + g.dir * offset;
  // The face a bus end stands on: the inner column's, or the outer column's for an end there.
  const busFace = (g: Gap, l: PreLine, id: Id) => faceOf(g, l.cls === "bus" && ctx.col(id) === g.outer ? g.outer : g.inner);
  // a straight run has no lane: its "lane" is the owner's face (offset 0)
  const busLane = (g: Gap, owner: Id) => g.buses.find((b) => b.owner === owner)?.lane ?? 0;

  const routed = new Map<Id, { points: Point[]; zone: Line["zone"] }>();
  // Per gap: fixed horizontals (owner runs and bracket ends), then far runs with the port rule.
  const byGap = new Map<string, PreLine[]>();
  for (const l of pre) {
    const key = gapKeyOf(l, ctx);
    if (key === null) continue;
    const list = byGap.get(key);
    if (list) list.push(l);
    else byGap.set(key, [l]);
  }
  for (const key of [...byGap.keys()].sort(byCodeUnit)) {
    const g = gaps.get(key) as Gap;
    const ls = byGap.get(key) as PreLine[];
    const fixed: Seg[] = [];
    const span = (line: Id, ends: readonly [Id, Id], yy: number, x1: number, x2: number): Seg => ({ line, ends, y: yy, lo: Math.min(x1, x2), hi: Math.max(x1, x2) });
    const innerFace = faceOf(g, g.inner);
    for (const l of ls) {
      if (l.cls === "bracket") {
        const lx = laneX(g, g.brackets.find((b) => b.line === l.id)?.lane as number);
        fixed.push(span(l.id, [l.a, l.b], cy(l.a), innerFace, lx), span(l.id, [l.a, l.b], cy(l.b), innerFace, lx));
        const top = Math.min(cy(l.a), cy(l.b));
        const bottom = Math.max(cy(l.a), cy(l.b));
        const zone = bottom - top - 2 * m.labelClear > 0 ? { from: [lx, cy(l.a) < cy(l.b) ? top + m.labelClear : bottom - m.labelClear] as Point, to: [lx, cy(l.a) < cy(l.b) ? bottom - m.labelClear : top + m.labelClear] as Point } : null;
        routed.set(l.id, {
          points: simplify([
            [innerFace, cy(l.a)],
            [lx, cy(l.a)],
            [lx, cy(l.b)],
            [innerFace, cy(l.b)],
          ]),
          zone,
        });
      } else {
        const owner = busOwner(l, ctx);
        fixed.push(span(l.id, [l.a, l.b], cy(owner), busFace(g, l, owner), laneX(g, busLane(g, owner))));
      }
    }
    // Far runs, grouped by the far node they enter, far nodes top to bottom; inside a group the lines in the order of
    // their source's height (owner centre, then lane, then id).
    const runs = ls
      .filter((l) => l.cls !== "bracket")
      .map((l) => {
        const owner = busOwner(l, ctx);
        const lx = laneX(g, busLane(g, owner));
        const far = owner === l.a ? l.b : l.a;
        return { l, owner, far, lx, ownerFace: busFace(g, l, owner), outerFace: l.cls === "row" ? (g.dir > 0 ? left(far) : right(far)) : busFace(g, l, far) };
      })
      .sort((p, q) => cy(p.far) - cy(q.far) || byCodeUnit(p.far, q.far) || cy(p.owner) - cy(q.owner) || g.dir * (p.lx - q.lx) || byCodeUnit(p.l.id, q.l.id));
    type Run = (typeof runs)[number];
    const placed: Seg[] = [];
    const verdict = (r: Run, p: number): 0 | 1 | 2 => {
      if (p !== 0 && r.lx === innerFace) return 2; // a straight run has no lane to bend on: port 0 only
      let worst: 0 | 1 | 2 = 0;
      const yy = cy(r.far) + p;
      const lo = Math.min(r.lx, r.outerFace);
      const hi = Math.max(r.lx, r.outerFace);
      for (const list of [fixed, placed])
        for (const s of list) {
          if (s.line === r.l.id || s.y !== yy || Math.min(hi, s.hi) - Math.max(lo, s.lo) <= 0) continue;
          const shares = s.ends.includes(r.l.a) || s.ends.includes(r.l.b);
          worst = shares ? (worst === 2 ? 2 : 1) : 2;
        }
      return worst;
    };
    for (let i = 0; i < runs.length;) {
      let j = i;
      while (j < runs.length && (runs[j] as Run).far === (runs[i] as Run).far) j++;
      const group = runs.slice(i, j);
      i = j;
      const buses = group.filter((r) => r.l.cls === "bus");
      const ports = portsFor(buses, (r, p) => verdict(r, p));
      for (const r of group) {
        const port = ports.get(r) ?? 0;
        const py = cy(r.far) + port;
        usePort(r.far, port);
        usePort(r.owner, 0);
        placed.push(span(r.l.id, [r.l.a, r.l.b], py, r.lx, r.outerFace));
        const toFar = r.outerFace < r.lx ? -1 : 1; // `g.dir`: the far node is on the gap's outer side
        const zFrom = r.lx + toFar * m.labelClear;
        const zTo = r.outerFace - toFar * m.labelClear;
        const zone = (zTo - zFrom) * toFar > 0 ? { from: [zFrom, py] as Point, to: [zTo, py] as Point } : null;
        routed.set(r.l.id, {
          points: simplify([
            [r.ownerFace, cy(r.owner)],
            [r.lx, cy(r.owner)],
            [r.lx, py],
            [r.outerFace, py],
          ]),
          zone,
        });
      }
    }
  }
  // Straight path rows (between two middle nodes, or the two ends) and jumps.
  const jumpPort = m.jumpEntry;
  for (const l of pre) {
    if (routed.has(l.id)) continue;
    if (l.cls === "row") {
      const ya = cy(l.a);
      const x1 = right(l.a);
      const x2 = left(l.b);
      usePort(l.a, 0);
      usePort(l.b, 0);
      const zone = x2 - x1 - 2 * m.labelClear > 0 ? { from: [x1 + m.labelClear, ya] as Point, to: [x2 - m.labelClear, ya] as Point } : null;
      routed.set(l.id, {
        points: [
          [x1, ya],
          [x2, cy(l.b)],
        ],
        zone,
      });
      continue;
    }
    if (l.cls !== "jump") continue;
    const ca = ctx.col(l.a);
    const cb = ctx.col(l.b);
    const nextRight = ctx.columns.find((c) => c > ca) as number;
    const prevLeft = ctx.columns.filter((c) => c < cb).at(-1) as number;
    const g1 = (gaps.get(`${ca}>${nextRight}`) ?? gaps.get(`${nextRight}>${ca}`)) as Gap;
    const g2 = (gaps.get(`${prevLeft}>${cb}`) ?? gaps.get(`${cb}>${prevLeft}`)) as Gap;
    const j1 = laneX(g1, g1.jumpLane as number);
    const j2 = laneX(g2, g2.jumpLane as number);
    const over = cy(l.a) + cy(l.b) < ctx.height;
    const off = over ? -jumpPort : jumpPort;
    const run = over ? ctx.tops.min - m.busOffset : ctx.tops.max + m.busOffset;
    const ya = cy(l.a) + off;
    const yb = cy(l.b) + off;
    usePort(l.a, off);
    usePort(l.b, off);
    const same = g1 === g2;
    const points: Point[] = same
      ? [
          [right(l.a), ya],
          [j1, ya],
          [j1, yb],
          [left(l.b), yb],
        ]
      : [
          [right(l.a), ya],
          [j1, ya],
          [j1, run],
          [j2, run],
          [j2, yb],
          [left(l.b), yb],
        ];
    const zone = !same && j2 - j1 - 2 * m.labelClear > 0 ? { from: [j1 + m.labelClear, run] as Point, to: [j2 - m.labelClear, run] as Point } : null;
    routed.set(l.id, { points: simplify(points), zone });
  }

  const rankType = (l: PreLine) => strongestType(l, input.edgeTypeOrder);
  const cappedIds = capLines(pre, input.cap ?? defaultCap, input.edgeCap, { focus: input.focus, edgeTypeOrder: input.edgeTypeOrder, kindOf: ctx.kindOf });
  const lines: Line[] = [];
  const jumps: Line[] = [];
  // Output order: by edge type (a mixed line by its strongest), then id - the order labels are placed in.
  for (const l of [...pre].sort((p, q) => rankType(p) - rankType(q) || byCodeUnit(p.id, q.id))) {
    const r = routed.get(l.id) as { points: Point[]; zone: Line["zone"] };
    const kind: Line["kind"] = l.cls;
    const out: Line = {
      id: l.id,
      ids: l.ids,
      a: l.a,
      b: l.b,
      type: l.type,
      kind,
      points: r.points,
      headA: l.headA,
      headB: l.headB,
      towardFocus: l.towardFocus,
      planned: l.planned,
      origin: l.origin,
      capped: cappedIds.has(l.id),
      ...(l.onPath !== undefined ? { onPath: l.onPath } : {}),
      zone: r.zone,
      ...(l.diff !== undefined ? { diff: l.diff } : {}),
      ...(l.quiet === true ? { quiet: true } : {}),
    };
    (l.cls === "jump" ? jumps : lines).push(out);
  }
  const portsOut = new Map<Id, number[]>();
  for (const [id, s] of ports)
    portsOut.set(
      id,
      [...s].sort((a, b) => a - b),
    );
  return { lines, jumps, ports: portsOut };
}

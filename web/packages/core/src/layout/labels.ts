import { byCodeUnit, inside, intersects, rankIn } from "./geometry";
import type { Box, GraphLayout, Id, Line, PlacedLabel, PlateOf, Tone } from "./types";

/** A plate beside a run sits this far from it; plates on one run and label rows are this far apart. */
export const BESIDE = 4;

/**
 * Candidate boxes on a line's zone: centred, near the far head, near the start. `pack` instead packs a gap's zone row by
 * row.
 */
function candidates(z: NonNullable<Line["zone"]>, w: number, h: number, a: Box | undefined, pack: boolean, placed: readonly Box[]): Box[] {
  const c = candidates3d(z, w, h, a);
  if (!pack || c.length === 0) return c;
  const [fx, fy] = z.from;
  const [tx, ty] = z.to;
  if (fy === ty) {
    const lo = Math.min(fx, tx);
    const hi = Math.max(fx, tx);
    const y = fy - Math.floor(h / 2);
    const beside = placed.filter((b) => b.y < y + h && y < b.y + b.h).flatMap((b) => [b.x + b.w + BESIDE, b.x - BESIDE - w]);
    return [...[...c].reverse(), ...beside.filter((x) => x >= lo && x + w <= hi).map((x) => ({ x, y, w, h }))];
  }
  const len = Math.abs(ty - fy);
  const rows = Math.floor((len + BESIDE) / (h + BESIDE));
  const down = ty > fy;
  const ys = [down ? fy : fy - h, down ? ty - h : ty, ...Array.from({ length: Math.max(0, rows - 2) }, (_, k) => (down ? fy + (k + 1) * (h + BESIDE) : fy - h - (k + 1) * (h + BESIDE)))];
  const first = (c[0] as Box).x;
  const other = first === fx + BESIDE ? fx - BESIDE - w : fx + BESIDE;
  return [first, other].flatMap((x) => ys.map((yy) => ({ x, y: yy, w, h })));
}
function candidates3d(z: NonNullable<Line["zone"]>, w: number, h: number, a: Box | undefined): Box[] {
  const [fx, fy] = z.from;
  const [tx, ty] = z.to;
  if (fy === ty) {
    const len = Math.abs(tx - fx);
    if (w > len) return [];
    const lo = Math.min(fx, tx);
    const y = fy - Math.floor(h / 2);
    const xs = tx > fx ? [lo + Math.floor((len - w) / 2), tx - w, fx] : [lo + Math.floor((len - w) / 2), tx, fx - w];
    return xs.map((x) => ({ x, y, w, h }));
  }
  const len = Math.abs(ty - fy);
  if (h > len) return [];
  const lo = Math.min(fy, ty);
  const outward = a === undefined || fx >= a.x + a.w;
  const x = outward ? fx + BESIDE : fx - BESIDE - w;
  const ys = ty > fy ? [lo + Math.floor((len - h) / 2), ty - h, fy] : [lo + Math.floor((len - h) / 2), ty, fy - h];
  return ys.map((y) => ({ x, y, w, h }));
}

/**
 * Labels in priority order: the selected node's lines, the focus's, the chosen path's, the path's other end's; with
 * `labelAggregated` the focus's and the aggregated lines come before the selected node's. Each by edge type then id, the
 * path by column first. A plate takes the first candidate inside the canvas that hits nothing, else it is dropped and counted.
 */
export function placeLabels(
  l: GraphLayout,
  lines: readonly (Line & { tone: Tone })[],
  focus: Id,
  selected: Id | null,
  plate: PlateOf,
  target: Id | null = null,
  carried: ReadonlyMap<Id, Id> = new Map(),
): { labels: PlacedLabel[]; dropped: number } {
  const of = (x: Line, id: Id | null) => id !== null && (x.a === id || x.b === id);
  const byRank = (p: Line, q: Line) => rankIn(l.edgeTypeOrder, p.type) - rankIn(l.edgeTypeOrder, q.type) || byCodeUnit(p.type, q.type) || byCodeUnit(p.id, q.id);
  const focusLines = lines.filter((x) => !of(x, selected) && of(x, focus)).sort(byRank);
  // aggregated base lines go first, so a selection never moves their plates
  const plain = new Set(l.nodes.filter((n) => n.kind === "node").map((n) => n.id));
  const sel = new Set((l.selectLines ?? []).map((x) => x.id));
  const focused = new Set(focusLines.map((x) => x.id));
  const base = (x: Line) => !focused.has(x.id) && !x.capped && !x.quiet && x.kind !== "jump" && !sel.has(x.id) && !(plain.has(x.a) && plain.has(x.b));
  const aggregated = l.labelAggregated === true ? lines.filter(base).sort(byRank) : [];
  const first = new Set(aggregated.map((x) => x.id));
  const mine = lines.filter((x) => of(x, selected) && !first.has(x.id)).sort(byRank);
  // Path mode: every step of the chosen path (tone strong) after those, in path order - a path is read step by step
  const column = new Map(l.nodes.map((n) => [n.id, n.column]));
  const near = (x: Line) => Math.min(column.get(x.a) ?? 0, column.get(x.b) ?? 0);
  const path = lines.filter((x) => x.onPath !== undefined && x.tone === "strong" && !of(x, selected) && !of(x, focus)).sort((p, q) => near(p) - near(q) || byRank(p, q));
  // Path mode: the "to" end's other lines (on the paths not chosen) last, by rank, as the "from" end's are labelled
  const onPath = new Set(path.map((x) => x.id));
  const toEnd = lines.filter((x) => of(x, target) && !onPath.has(x.id) && !of(x, selected) && !of(x, focus)).sort(byRank);
  const canvas: Box = { x: 0, y: 0, w: l.width, h: l.height };
  const blocked: Box[] = [...l.nodes.map((n) => n.box), ...l.groups.map((g) => g.titleBox)];
  const boxOf = new Map(l.nodes.map((n) => [n.id, n.box]));
  const labels: PlacedLabel[] = [];
  let dropped = 0;
  // a trunk plate stands for its carried lines: dropped, it hides them all
  const riders = new Map<Id, number>();
  for (const rep of carried.values()) riders.set(rep, (riders.get(rep) ?? 0) + 1);
  for (const x of l.labelAggregated === true ? [...focusLines, ...aggregated, ...mine, ...path, ...toEnd] : [...mine, ...focusLines, ...path, ...toEnd]) {
    // carried by another line's plate: neither placed nor dropped
    if (carried.has(x.id)) continue;
    const p = plate(x);
    const found = x.zone
      ? candidates(
          x.zone,
          p.width,
          l.labelH,
          boxOf.get(x.a),
          l.labelPack === true,
          labels.map((b) => b.box),
        ).find((b) => inside(b, canvas) && !blocked.some((o) => intersects(o, b)))
      : undefined;
    if (!found) {
      dropped += 1 + (riders.get(x.id) ?? 0);
      continue;
    }
    blocked.push(found);
    labels.push({ line: x.id, box: found, text: p.text, icon: x.origin, ...(p.tip !== undefined ? { tip: p.tip } : {}) });
  }
  return { labels, dropped };
}

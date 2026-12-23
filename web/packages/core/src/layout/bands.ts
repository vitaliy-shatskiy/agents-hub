import { bandsCull } from "./bandsCull";
import { bandsEnds, frameEnd, gapOwners, pairKey } from "./bandsEnds";
import { bandsGrid, type BandCell, type BandFrame } from "./bandsGrid";
import { edgeCounts, nodeCounts } from "./counts";
import { byCodeUnit, simplify } from "./geometry";
import { assignLanes, gapKey, type Gap } from "./lanes";
import { BESIDE, placeLabels } from "./labels";
import { capLines, routeLines, type EndKind, type RoutePreLine } from "./route";
import {
  defaultMetrics,
  type Box,
  type CapRule,
  type DiffMark,
  type EdgeOrigin,
  type GraphLayout,
  type GraphLayoutInput,
  type Id,
  type LayoutMetrics,
  type Line,
  type PlacedGroup,
  type PlateOf,
  type PlacedNode,
  type Point,
  type ZoomLevel,
} from "./types";

export { gapOwners, pairKey, type GapPair } from "./bandsEnds";

/** rows: bands top to bottom, groups left to right; columns: bands left to right, groups top to bottom. */
export type BandAxis = "rows" | "columns";
export interface BandGroupIn {
  id: Id;
  band: number;
  order: number;
  title: string;
  type: string;
  planned?: boolean;
  parent?: Id; // one nesting level at most
}
export interface BandNodeIn {
  id: Id;
  group: Id;
  type: string;
  name: string;
  degree: number;
  flag?: number;
  planned?: boolean;
  heat?: 1 | 2 | 3 | 4 | 5;
  diff?: DiffMark;
  twoLines?: boolean;
}
export interface BandEdgeIn {
  id: Id;
  from: Id;
  to: Id;
  type: string;
  origin: EdgeOrigin;
  planned?: boolean;
  quiet?: boolean;
  diff?: DiffMark;
}
export interface BandMetrics {
  cellGap: number;
  channel: number;
  groupGap: number;
  zoneRows: number; // the label zone of a gap on the rows axis (two label rows)
  selectLane?: number; // room a gap keeps empty for the selected node's lines; unset = one lane
  zoneColumns: number; // the label zone of a gap on the columns axis
  platePad: number;
  widthSteps: readonly number[];
  widthMin: number;
  widthStep: number;
  rowGapTight: number;
  charW: number;
  monoW: number;
  nodeInset: number;
  compact?: { groupGap: number; margin: number }; // rows axis: groups and side margins close to these when a band is wider than the canvas
  frameMin?: number; // minimum length of a top-level frame along its band
  marginLead?: number; // margin before the first band when it differs from `margin`
  marginTrail?: number; // margin after the last band; shrinks to `margin` while the picture is longer than the viewport
  groupPadLead?: number; // pad on a frame's title side when it differs from `groupPad`
  nearRows: number; // wrap "level": at Near a group's column holds this many nodes at most
  middleSplit: number; // wrap "level": at Middle a group of more cells than this takes two columns
}
export const bandMetrics: BandMetrics = {
  cellGap: 16,
  channel: 16,
  groupGap: 24,
  zoneRows: 44,
  zoneColumns: 112,
  platePad: 12,
  widthSteps: [208, 176],
  widthMin: 152,
  widthStep: 4,
  rowGapTight: 8,
  charW: 7,
  monoW: 7,
  nodeInset: 38,
  nearRows: 16,
  middleSplit: 5,
};
export interface BandLayoutInput {
  axis: BandAxis;
  groups: readonly BandGroupIn[];
  nodes: readonly BandNodeIn[];
  edges: readonly BandEdgeIn[]; // edges whose ends are in `nodes`
  typeOrder: readonly string[];
  edgeTypeOrder: readonly string[];
  viewport: { width: number; height: number };
  zoom: ZoomLevel; // far: 3 per group, middle: 8, near: all; the rest one "stack:<group>"
  edgeCap: number; // lines drawn (a line from a group counts once)
  wrap?: "fit" | "level" | "halves" | number; // nodes per grid line in a group; "halves": two columns when over `middleSplit` cells; "level": filled column by column, Far one, Middle two when over `middleSplit`, Near columns of `nearRows` at most
  align?: "start" | "centre"; // centre: every band centred in a world at least as long as the viewport; unset = from `margin`
  titles?: "inside" | "border"; // border: the title plate sits on the frame's top border and may cover a line under it; unset = inside the top pad
  split?: boolean;
  widths?: "fixed" | "fit";
  rank?: "default" | "diff-first";
  stackMin?: number; // minimum nodes of a stack: with 2 a lone "+1 more" node is drawn instead; unset = 1
  zone?: "grow" | "fixed"; // fixed: the label zone never grows and a plate with no place is dropped; unset = grow until every plate fits
  keep?: Id; // the selected node is always drawn
  metrics?: Partial<LayoutMetrics & BandMetrics>;
}

/** A frame end's lines leave this far along the frame's face before its end (a parent's: after its start, where its own cells are): in the frame's pad, clear of every node's ports and of the title plate. */
const FRAME_PORT = 20;
/** A selection line leaves and enters a node this far after its centre along the gap; over a band it runs this far before the first box. */
const SELECT_PORT = 24;

const fail = (rule: string): never => {
  throw new RangeError(`layoutBands: ${rule}`);
};

/**
 * Ids are unique and without "|", none equal to a "group:" or "stack:" end; bands are integers >= 0; a parent has no
 * parent and shares the band.
 */
function validate(input: BandLayoutInput): void {
  const groups = new Map<Id, BandGroupIn>();
  for (const g of input.groups) {
    if (groups.has(g.id)) fail(`group ${g.id} twice`);
    if (g.id.includes("|")) fail(`group ${g.id}: "|" joins a line's ends, an id may not hold it`);
    if (!Number.isInteger(g.band) || g.band < 0) fail(`group ${g.id}: band ${g.band} is not an integer >= 0`);
    groups.set(g.id, g);
  }
  for (const g of input.groups) {
    if (g.parent === undefined) continue;
    const p = groups.get(g.parent);
    if (p === undefined) return fail(`group ${g.id}: parent ${g.parent} is missing`);
    if (p.parent !== undefined) fail(`group ${g.id} is nested twice`);
    if (p.band !== g.band) fail(`group ${g.id} is not in its parent's band`);
  }
  const nodes = new Set<Id>();
  for (const n of input.nodes) {
    if (nodes.has(n.id)) fail(`node ${n.id} twice`);
    if (n.id.includes("|")) fail(`node ${n.id}: "|" joins a line's ends, an id may not hold it`);
    for (const p of ["group:", "stack:"]) if (n.id.startsWith(p) && groups.has(n.id.slice(p.length))) fail(`node ${n.id}: the id of a ${p.slice(0, -1)} end of group ${n.id.slice(p.length)}`);
    if (!groups.has(n.group)) fail(`node ${n.id}: group ${n.group} is missing`);
    nodes.add(n.id);
  }
  const edges = new Set<Id>();
  for (const e of input.edges) {
    if (edges.has(e.id)) fail(`edge ${e.id} twice`);
    if (!nodes.has(e.from) || !nodes.has(e.to)) fail(`edge ${e.id}: an end is missing`);
    edges.add(e.id);
  }
}

export const bandMetricsOf = (input: Pick<BandLayoutInput, "metrics">): LayoutMetrics & BandMetrics => ({
  ...defaultMetrics,
  ...bandMetrics,
  ...input.metrics,
  topK: { ...defaultMetrics.topK, ...input.metrics?.topK },
});

/**
 * Lays out an Atlas canvas in band space (`u` across the bands, `v` along them; columns swap the axes), reusing the
 * graph layout's lanes, routing and counts.
 */
/** The nodes behind a group's "+N more" stack in rank order (flag, degree, name, id: the ones the next level draws first), as the layout
 * of `input` culls them; none when the level stacks nothing there. The placed stack's `members` stay in code-unit order. */
export const stackRanked = (input: BandLayoutInput, group: Id): readonly Id[] => bandsCull(input, bandMetricsOf(input).topK).stacks.get(group)?.ranked ?? [];

export function layoutBands(given: BandLayoutInput): GraphLayout {
  validate(given);
  let input = given;
  // the compact gaps: a band wider than the canvas closes the group gap and the margins, once, for every band
  const c = bandMetricsOf(given).compact;
  if (c !== undefined && given.axis === "rows" && layoutBandsAt(given, bandWidthSteps(given)[0] as BandWidthStep).width > given.viewport.width) input = { ...given, metrics: { ...given.metrics, groupGap: c.groupGap, margin: c.margin } };
  const steps = bandWidthSteps(input);
  let step = steps[0] as BandWidthStep;
  let l = layoutBandsAt(input, step);
  // widths "fit": the first step without a sideways scroll wins, else the last
  for (const s of steps.slice(1)) {
    if (l.width <= input.viewport.width) break;
    step = s;
    l = layoutBandsAt(input, s);
  }
  // a canvas a little taller than the viewport moves its rows `rowGapTight` apart when that makes it fit
  if (l.height > input.viewport.height) {
    const t = layoutBandsAt(input, step, true);
    if (t.height <= input.viewport.height) return t;
  }
  return l;
}

/** One try of `widths`: the node width (across the band on the columns axis, along it on the rows axis) and whether the columns' label zones are cut to their longest edge label. */
export interface BandWidthStep {
  nodeW: number;
  cut: boolean;
}
/**
 * "fixed": the first width step. "fit": each step, then cut label zones (columns), then 4 px narrower down to
 * `widthMin`.
 */
export function bandWidthSteps(input: Pick<BandLayoutInput, "axis" | "widths" | "metrics">): BandWidthStep[] {
  const m = bandMetricsOf(input);
  const first = m.widthSteps[0] ?? m.nodeW;
  if (input.widths !== "fit") return [{ nodeW: first, cut: false }];
  const out: BandWidthStep[] = m.widthSteps.map((w) => ({ nodeW: w, cut: false }));
  const lastW = m.widthSteps[m.widthSteps.length - 1] ?? first;
  const cut = input.axis === "columns";
  if (cut) out.push({ nodeW: lastW, cut });
  for (let w = lastW - m.widthStep; w >= m.widthMin; w -= m.widthStep) out.push({ nodeW: w, cut });
  return out;
}

/**
 * The text a line's plate prints (the caller's `atlasPlate` prints the same): "N edges" for a mixed line, the kind and
 * its count ("runs 70") for a line with an end that is no plain node (a group frame or a stack), else the kind. `plain`
 * tells a plain node's id: an id's prefix tells nothing (a node may be called "group:x").
 */
export const plateText = (l: { type: string; ids: readonly Id[]; a: Id; b: Id }, plain: (id: Id) => boolean): string => {
  if (l.type === "mixed" && l.ids.length > 1) return `${l.ids.length} edges`;
  return plain(l.a) && plain(l.b) ? l.type : `${l.type} ${l.ids.length}`;
};

/** Rounds of zone growth before the layout gives up: it then sets `zoneGrowthCapped` (the audit flags it and the plates left without room). */
const GROW_ROUNDS = 32;

/** One width step: a gap's zone grows and the layout is redone until no base label is dropped. */
export function layoutBandsAt(input: BandLayoutInput, step: BandWidthStep, tight = false): GraphLayout {
  return bandZoneRounds(input, step, tight).l;
}

/** `layoutBandsAt` with the number of growth rounds it took (0: every plate fit at once). */
export function bandZoneRounds(input: BandLayoutInput, step: BandWidthStep, tight = false): { l: GraphLayout; rounds: number } {
  const extra = new Map<number, number>();
  for (let round = 0; ; round++) {
    const { l, grow } = layoutBandsWith(input, step, tight, extra);
    // a fixed zone asks for no growth: the plates that find no place are dropped where they are placed (`placeLabels`)
    if (grow.size === 0 || input.zone === "fixed") return { l, rounds: round };
    if (round === GROW_ROUNDS) return { l: { ...l, zoneGrowthCapped: true }, rounds: round };
    for (const [k, px] of grow) extra.set(k, (extra.get(k) ?? 0) + px);
  }
}

function layoutBandsWith(input: BandLayoutInput, step: BandWidthStep, tight: boolean, extra: ReadonlyMap<number, number>): { l: GraphLayout; grow: Map<number, number> } {
  const m = bandMetricsOf(input);
  const rows = input.axis === "rows";
  const nodeW = step.nodeW;
  const size = rows ? { du: m.nodeH, dv: nodeW } : { du: nodeW, dv: m.nodeH };
  const c = bandsCull(input, m.topK);
  const grid = bandsGrid(input, c, size, m, tight);
  const ends = bandsEnds(input, c, grid);

  const half = Math.floor(size.dv / 2);
  const y = new Map<Id, number>();
  for (const [id, cell] of grid.cells) y.set(id, cell.v);
  const parents = new Set(input.groups.map((g) => g.parent));
  const frameAnchor = (id: Id, f: BandFrame) => (parents.has(id) ? f.v + FRAME_PORT : f.v + f.dv - FRAME_PORT);
  for (const [id, f] of grid.frames) y.set(frameEnd(id), frameAnchor(id, f) - half);
  const col = (id: Id) => ends.col.get(id) as number;
  const byGap = new Map<number, typeof ends.pre>();
  for (const l of ends.pre) if (l.cls === "bus") byGap.set(col(l.a), [...(byGap.get(col(l.a)) ?? []), l]);
  const owners = new Map<string, Id>();
  for (const k of [...byGap.keys()].sort((a, b) => a - b)) for (const [key, owner] of gapOwners(byGap.get(k) ?? [])) owners.set(key, owner);
  // capped and quiet lines take no lane of their own
  const cap: CapRule = { unit: "lines", ends: "all", rank: "edgeCount", diffFirst: input.rank === "diff-first" };
  const nodeIds = new Set(input.nodes.map((n) => n.id));
  const plain = (id: Id) => nodeIds.has(id);
  const kindOf = (id: Id): EndKind => (grid.cells.has(id) ? (plain(id) ? "node" : "stack") : "group");
  const held = capLines(ends.pre, cap, input.edgeCap, { focus: "", edgeTypeOrder: input.edgeTypeOrder, kindOf });
  for (const l of ends.pre) if (l.quiet) held.add(l.id);
  const ctx = { mode: "impact" as const, columns: grid.cols, col, from: "", to: undefined, owner: (a: Id, b: Id) => owners.get(pairKey(a, b)) ?? a, held };
  const gaps = assignLanes(ends.pre, y, m, ctx);

  // A gap holds its lanes, one selection lane and the label zone. A held line between two group frames never shows, so
  // its plate does not count.
  const plateW = (l: { type: string; ids: readonly Id[]; a: Id; b: Id }) => plateText(l, plain).length * m.charW + m.platePad;
  const shows = (l: RoutePreLine) => !held.has(l.id) || grid.cells.has(l.a) || grid.cells.has(l.b);
  const longest = new Map<number, number>();
  for (const l of ends.pre) if (l.cls === "bus" && shows(l)) longest.set(col(l.a), Math.max(longest.get(col(l.a)) ?? 0, plateW(l)));
  // a zone is never narrower than its longest plate, so a label is never cut
  const zoneOf = (k: number) => (rows ? m.zoneRows : step.cut ? (longest.get(k) ?? 0) : Math.max(m.zoneColumns, longest.get(k) ?? 0)) + (extra.get(k) ?? 0);
  const last = grid.cols[grid.cols.length - 1] ?? 0;
  const gapOf = (k: number): Gap | undefined => gaps.get(gapKey(k, k + 1));
  const widthOf = (k: number) => (k === last ? (gapOf(k)?.need ?? 0) : (gapOf(k)?.need ?? 0) + (m.selectLane ?? m.lane) + zoneOf(k));
  const face = new Map<number, number>(); // the router sees bands as zero-width columns
  const start = new Map<number, number>(); // a band's real start along u
  let f = 0;
  let u = m.marginLead ?? m.margin;
  for (const k of grid.cols) {
    face.set(k, f);
    start.set(k, u);
    const g = gapOf(k);
    if (g) g.width = widthOf(k);
    f += widthOf(k);
    u += (grid.ext.get(k) ?? 0) + widthOf(k);
  }
  const room = rows ? input.viewport.height : input.viewport.width;
  const sizeU = m.marginTrail === undefined ? u + m.margin : Math.max(u + Math.min(m.margin, m.marginTrail), Math.min(u + m.marginTrail, room));
  const sizeV = grid.vMax + m.margin;
  const endU = (k: number) => (start.get(k) as number) + (grid.ext.get(k) ?? 0);

  const routeInput: GraphLayoutInput = {
    mode: "impact",
    focus: "",
    nodes: [],
    edges: [],
    typeOrder: input.typeOrder,
    edgeTypeOrder: input.edgeTypeOrder,
    viewport: input.viewport,
    zoom: input.zoom,
    openPiles: {},
    edgeCap: input.edgeCap,
    cap,
  };
  const routed = routeLines(ends.pre, gaps, y, face, 0, routeInput, m, { ...ctx, height: sizeV, nodeH: size.dv, kindOf, tops: { min: m.margin, max: grid.vMax } });

  // From router faces to the screen: a point in a gap keeps its distance from the far side of the band.
  const inGap = (k: number, x: number) => x - (face.get(k) as number) + endU(k);
  const firstCol = grid.cols[0] as number;
  const gapAt = (x: number) => grid.cols.filter((k) => (face.get(k) as number) < x).at(-1) ?? firstCol;
  /** The u of an end's own face toward the gap after band k (its band: the far side; the next band: the near side). */
  const ownFace = (id: Id, k: number) => {
    const cell = grid.cells.get(id);
    const frame = cell ? undefined : grid.frames.get(id.slice("group:".length));
    const ru = cell ? cell.ru : (frame?.ru ?? 0);
    const du = cell ? size.du : (frame?.du ?? 0);
    const s = start.get(col(id)) as number;
    return col(id) === k ? s + ru + du : s + ru;
  };
  const screen = (p: Point): Point => (rows ? [p[1], p[0]] : p);
  const place = (l: Line): Line => {
    const lowCol = Math.min(col(l.a), col(l.b));
    const pts = l.points;
    const n = pts.length;
    const first = l.kind === "jump" ? lowCol : l.kind === "bracket" ? col(l.a) : lowCol;
    const lastGap = l.kind === "jump" ? Math.max(col(l.a), col(l.b)) - 1 : first;
    const real = pts.map((p, k): Point => [inGap(l.kind !== "jump" ? first : k === 0 ? first : k === n - 1 ? lastGap : gapAt(p[0]), p[0]), p[1]]);
    // which end each endpoint stands on: a jump and a bracket run a -> b; a bus from its owner to the far end
    const owner = l.kind === "bus" ? (owners.get(pairKey(l.a, l.b)) ?? l.a) : l.a;
    const far = owner === l.a ? l.b : l.a;
    const head: Point = [ownFace(owner, first), (real[0] as Point)[1]];
    const tail: Point = [ownFace(far, lastGap), (real[n - 1] as Point)[1]];
    const z = l.zone;
    const zoneGap = l.kind === "jump" && z ? gapAt(z.from[0]) : first;
    let zoneOut = z === null ? null : { from: screen([inGap(zoneGap, z.from[0]), z.from[1]]), to: screen([inGap(l.kind === "jump" ? gapAt(z.to[0]) : first, z.to[0]), z.to[1]]) };
    if (l.kind === "bus") {
      // a gap line's zone is its run inside the gap's label zone (the stretch before the next band), whoever owns it
      const ze = start.get(first + 1) as number;
      const zs = ze - zoneOf(first);
      const pts2 = [head, ...real, tail];
      const run = pts2.slice(1).find((q, k) => {
        const p = pts2[k] as Point;
        return p[1] === q[1] && Math.min(p[0], q[0]) <= zs && Math.max(p[0], q[0]) >= ze;
      });
      zoneOut = run && ze > zs ? { from: screen([zs, run[1]]), to: screen([ze, run[1]]) } : null;
    }
    return { ...l, points: simplify([head, ...real, tail]).map(screen), zone: zoneOut };
  };
  const lines = routed.lines.map(place);
  const jumps = routed.jumps.map(place);
  // A plate beside its run may need the canvas to reach past the far side.
  const showable = new Set(ends.pre.filter(shows).map((l) => l.id));
  let screenW = rows ? sizeV : sizeU;
  for (const x of [...lines, ...jumps]) {
    const z = x.zone;
    const canShow = x.kind === "jump" ? grid.cells.has(x.a) || grid.cells.has(x.b) : showable.has(x.id); // a jump shows with its selected end
    if (!z || z.from[1] === z.to[1] || !canShow) continue;
    const w = plateW(x);
    if (z.from[0] - BESIDE - w < 0) screenW = Math.max(screenW, z.from[0] + BESIDE + w);
  }

  // Selection lines: one per edge between its two placed nodes, drawn only while one of them is selected. A node is left
  // at its face into the channel beside its grid line, along the corridor after its grid cell to the selection lane of
  // the gap, and entered the same way; over a band the line runs above every box.
  const selLane = (k: number) => {
    const need = gapOf(k)?.need ?? 0;
    return endU(k) + (need > 0 ? need - m.entryMin + m.lane : m.busOffset);
  };
  // Heights taken by base lines and jumps per gap: a selection corridor avoids them.
  const across = new Map<number, Set<number>>();
  for (const x of [...lines, ...jumps]) {
    const pts = x.points.map(screen);
    for (let k = 1; k < pts.length; k++) {
      const p = pts[k - 1] as Point;
      const q = pts[k] as Point;
      if (p[1] !== q[1]) continue;
      for (const g of grid.cols) if (Math.min(p[0], q[0]) < (start.get(g + 1) ?? sizeU) && Math.max(p[0], q[0]) > endU(g)) across.set(g, (across.get(g) ?? new Set<number>()).add(p[1]));
    }
  }
  /** The corridor after a cell's grid line into the gap after band k: the middle of the cell gap, else the nearest free height inside it, 2 px at a time. */
  let crowded = false;
  const corridor = (id: Id, k: number) => {
    const from = (grid.cells.get(id) as BandCell).v + size.dv;
    const mid = from + Math.floor(grid.cellGap / 2);
    const taken = across.get(k);
    for (let d = 0; d < grid.cellGap; d += 2) for (const v of d === 0 ? [mid] : [mid - d, mid + d]) if (v > from && v < from + grid.cellGap && taken?.has(v) !== true) return v;
    crowded = true; // every height of the cell gap is taken: the middle, flagged on the layout for the audit
    return mid;
  };
  const leave = (id: Id, side: 1 | -1, k: number): Point[] => {
    const cell = grid.cells.get(id) as BandCell;
    const u0 = (start.get(cell.col) as number) + cell.ru;
    const faceU = side > 0 ? u0 + size.du : u0;
    const channel = faceU + side * Math.floor(grid.channel / 2);
    const port = cell.v + Math.min(size.dv, half + SELECT_PORT);
    return [
      [faceU, port],
      [channel, port],
      [channel, corridor(id, k)],
    ];
  };
  const over = Math.max(2, m.margin - SELECT_PORT); // inside the canvas under narrow margins too
  const selectLines: Line[] = [...input.edges]
    .sort((p, q) => byCodeUnit(p.id, q.id))
    .map((e): Line => {
      const from = c.owner.get(e.from) as Id;
      const to = c.owner.get(e.to) as Id;
      const [p, q] = col(from) <= col(to) ? [from, to] : [to, from];
      const kp = col(p);
      const kq = col(q);
      let pts: Point[];
      // while selected, its plate takes free room in the zone of the first gap it crosses (its run there: the corridor
      // into q, or the run over the bands); a line inside one band crosses none
      const zoneRun = (k: number, v: number) => ({ from: screen([(start.get(k + 1) as number) - zoneOf(k), v]), to: screen([start.get(k + 1) as number, v]) });
      const zone = p === q || kq === kp ? null : zoneRun(kp, kq - kp === 1 ? corridor(q, kp) : over);
      if (p === q) pts = leave(p, 1, kp);
      else if (kq - kp <= 1) pts = [...leave(p, 1, kp), [selLane(kp), corridor(p, kp)], [selLane(kp), corridor(q, kp)], ...leave(q, kq === kp ? 1 : -1, kp).reverse()];
      else pts = [...leave(p, 1, kp), [selLane(kp), corridor(p, kp)], [selLane(kp), over], [selLane(kq - 1), over], [selLane(kq - 1), corridor(q, kq - 1)], ...leave(q, -1, kq - 1).reverse()];
      return {
        id: `sel:${e.id}`,
        ids: [e.id],
        a: from,
        b: to,
        type: e.type,
        kind: "bus",
        points: simplify(pts).map(screen),
        headA: false,
        headB: true,
        towardFocus: true,
        planned: e.planned === true,
        origin: e.origin,
        capped: false,
        zone,
        ...(e.diff !== undefined ? { diff: e.diff } : {}),
      };
    });

  // The picture: boxes in band space, turned to the screen.
  const box = (bu: number, bv: number, du: number, dv: number): Box => (rows ? { x: bv, y: bu, w: dv, h: du } : { x: bu, y: bv, w: du, h: dv });
  const byId = new Map(input.nodes.map((n) => [n.id, n]));
  const groupIn = new Map(input.groups.map((g) => [g.id, g]));
  const nodes: PlacedNode[] = [];
  for (const [id, cell] of grid.cells) {
    const n = byId.get(id);
    const stack = n ? undefined : c.stacks.get(cell.group);
    const g = groupIn.get(cell.group) as BandGroupIn;
    nodes.push({
      id,
      kind: n ? "node" : "stack",
      box: box((start.get(cell.col) as number) + cell.ru, cell.v, size.du, size.dv),
      column: g.band,
      type: n ? n.type : g.type,
      current: false,
      ...(stack ? { count: stack.members.length, members: stack.members } : {}),
      group: cell.group,
      ports: routed.ports.get(id) ?? [],
      ...(n?.planned !== undefined ? { planned: n.planned } : {}),
      ...(n?.diff !== undefined ? { diff: n.diff } : {}),
      ...(n?.heat !== undefined ? { heat: n.heat } : {}),
      ...(n?.flag !== undefined ? { flag: n.flag } : stack && stack.flagged > 0 ? { flag: stack.flagged } : {}),
    });
  }
  const members = new Map<Id, number>();
  for (const n of input.nodes) {
    members.set(n.group, (members.get(n.group) ?? 0) + 1);
    const p = groupIn.get(n.group)?.parent;
    if (p !== undefined) members.set(p, (members.get(p) ?? 0) + 1);
  }
  // The title plate lies in the top pad, as wide as its text asks but never into a line; the renderer cuts the text to
  // it.
  const titleRoom = (id: Id, fr: BandFrame): number => {
    if (!rows) return fr.du - 2 * m.platePad;
    let first = fr.v + fr.dv - m.platePad + 4;
    for (const cell of grid.cells.values()) if (cell.group === id || groupIn.get(cell.group)?.parent === id) first = Math.min(first, cell.v + half - m.jumpEntry);
    return first - 4 - (fr.v + m.platePad);
  };
  const groups: PlacedGroup[] = grid.order.map((id) => {
    const g = groupIn.get(id) as BandGroupIn;
    const fr = grid.frames.get(id) as NonNullable<ReturnType<typeof grid.frames.get>>;
    const b = box((start.get(fr.col) as number) + fr.ru, fr.v, fr.du, fr.dv);
    const count = members.get(id) ?? 0;
    const border = input.titles === "border";
    // on the border the plate also holds the kind icon (20 px) and the count
    const titleW = border ? Math.max(0, Math.min(b.w - 2 * m.platePad, (g.title.length + String(count).length + 1) * m.charW + m.platePad + 20)) : Math.max(0, Math.min(titleRoom(id, fr), g.title.length * m.charW + m.platePad));
    return {
      id,
      box: b,
      titleBox: { x: b.x + m.platePad, y: border ? b.y - Math.floor(m.groupTitleH / 2) : b.y + 2, w: titleW, h: m.groupTitleH },
      type: g.type,
      count,
      band: g.band,
      ...(g.planned !== undefined ? { planned: g.planned } : {}),
      ...(g.parent !== undefined ? { parent: g.parent } : {}),
    };
  });

  // Stage 8: counts - the graph layout's counters (a node behind "stack:<group>" is stacked) over the same lines.
  const kinds = new Map(nodes.map((n) => [n.id, { kind: n.kind }]));
  const l: GraphLayout = {
    width: screenW,
    height: rows ? sizeU : sizeV,
    compact: false,
    level: input.zoom,
    nodes,
    groups,
    lines,
    jumps,
    counts: {
      nodes: nodeCounts(input, { owner: c.owner, piles: 0 }),
      edges: edgeCounts(input, { placed: kinds }, lines, jumps, ends.inside, []),
    },
    edgeTypeOrder: [...input.edgeTypeOrder],
    labelH: m.labelH,
    labelAggregated: true, // a band canvas has no focus: its labels are the aggregated lines' and the selected node's
    labelPack: true,
    selectLines,
    ...(crowded ? { corridorCrowded: true } : {}),
  };
  // Rows axis: a run's dropped plates need extra rows. Columns axis: clusters of overlapping plates sit side by side.
  // The gap takes the largest need.
  const plate: PlateOf = (x) => {
    const text = plateText(x, plain);
    return { text, width: text.length * m.charW + m.platePad };
  };
  const base = lines.filter((x) => !x.capped && !x.quiet);
  const placed = new Set(
    placeLabels(
      l,
      base.map((x) => ({ ...x, tone: "strong" as const })),
      "",
      null,
      plate,
    ).labels.map((x) => x.line),
  );
  const dropped = new Map<number, { at: number; w: number }[]>();
  for (const x of base) {
    if (x.kind !== "bus" || placed.has(x.id) || (plain(x.a) && plain(x.b)) || !x.zone) continue;
    const k = Math.min(col(x.a), col(x.b));
    dropped.set(k, [...(dropped.get(k) ?? []), { at: rows ? x.zone.from[0] : x.zone.from[1], w: plate(x).width }]);
  }
  const grow = new Map<number, number>();
  for (const [k, list] of dropped) {
    let need = 0;
    if (rows) {
      const runs = new Map<number, { n: number; sides: number }>();
      for (const p of list) {
        const r = runs.get(p.at) ?? { n: 0, sides: 2 };
        r.n++;
        if (p.at - BESIDE - p.w < 0) r.sides = 1;
        runs.set(p.at, r);
      }
      for (const r of runs.values()) need = Math.max(need, Math.ceil(r.n / r.sides) * (m.labelH + BESIDE));
    } else {
      const sorted = [...list].sort((p, q) => p.at - q.at);
      let from = 0;
      for (let i = 1; i <= sorted.length; i++) {
        if (i < sorted.length && (sorted[i] as { at: number }).at - (sorted[i - 1] as { at: number }).at < m.labelH) continue;
        need = Math.max(
          need,
          sorted.slice(from, i).reduce((s, p) => s + p.w + BESIDE, 0),
        );
        from = i;
      }
    }
    grow.set(k, need);
  }
  return { l, grow };
}

/** The widest level whose layout fits the viewport (near, then middle, then far). */
export function fitBandLevel(input: Omit<BandLayoutInput, "zoom">): ZoomLevel {
  for (const zoom of ["near", "middle"] as const) {
    const l = layoutBands({ ...input, zoom });
    if (l.width <= input.viewport.width && l.height <= input.viewport.height) return zoom;
  }
  return "far";
}

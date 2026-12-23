import { bandMetrics, type BandMetrics } from "./bands";
import { edgeCounts, nodeCounts } from "./counts";
import { byCodeUnit, simplify } from "./geometry";
import { assignLanes, type LaneContext, type PreLine } from "./lanes";
import { capLines, type RoutePreLine } from "./route";
import { defaultMetrics, type Box, type CapRule, type DiffMark, type GraphLayout, type Id, type LayoutMetrics, type Line, type PlacedGroup, type PlacedNode, type Point } from "./types";

export interface TableColIn {
  name: string;
  type: string;
  key?: "pk" | "fk";
  diff?: DiffMark;
  self?: boolean; // self reference: shown as "self", no line
}
/** A table of the module, or (`outside`) a referenced table of another module, drawn as a plain 36 px node. `tag`, `count` and `end` are what the caller's EntityTable header will show (a word, a row-count badge, a 16 px icon): the width makes room for them. */
export interface TableIn {
  id: Id;
  name: string;
  columns: readonly TableColIn[]; // schema order: primary key first, then foreign keys, then the rest
  planned?: boolean;
  outside?: boolean;
  diff?: DiffMark;
  tag?: string;
  count?: number;
  end?: boolean;
}
export interface TableRefIn {
  id: Id;
  from: Id;
  fromColumn: string;
  to: Id;
  soft: boolean; // no constraint (an id kept as text): no arrowhead
  diff?: DiffMark;
}

/**
 * What EntityTable renders (design-system/components/bundle.css, border-box): head 28 px, rows 24 px, 1 px border; name
 * 7.2 px a character (12 px mono), type 6.6 (11 px); min width 208. Header extras follow the name with a gap of 8.
 * Outside tables are plain 36 px nodes, min width 144.
 */
export interface TableMetrics {
  headH: number;
  rowH: number;
  border: number;
  headInset: number;
  rowInset: number;
  headGap: number;
  tagInset: number;
  tagCharW: number;
  badgeMin: number;
  badgeInset: number;
  badgeCharW: number;
  endW: number;
  monoName: number;
  monoType: number;
  tableMin: number;
  outsideH: number;
  nodeMin: number;
  tableGap: number; // at least this between two tables of a column (tops then rounded to whole rows)
}
export const tableMetrics: TableMetrics = {
  headH: 28,
  rowH: 24,
  border: 1,
  headInset: 42,
  rowInset: 58,
  headGap: 8,
  tagInset: 10,
  tagCharW: 7.04,
  badgeMin: 16,
  badgeInset: 8,
  badgeCharW: 6.6,
  endW: 16,
  monoName: 7.2,
  monoType: 6.6,
  tableMin: 208,
  outsideH: 36,
  nodeMin: 144,
  tableGap: 16,
};
type TableAllMetrics = LayoutMetrics & BandMetrics & TableMetrics;
export interface TableLayoutInput {
  tables: readonly TableIn[];
  refs: readonly TableRefIn[];
  viewport: { width: number; height: number };
  edgeCap: number; // lines kept (each line carries one reference)
  maxRows: number; // 12: more columns -> keys and referenced columns, then "+ N more"
  rows?: "kit"; // the kit's cut (`visibleColumns`); unset = keys and referenced columns only
  frame?: boolean; // one group "module" around the module's tables, title on its top border
  metrics?: Partial<TableAllMetrics>;
}

const metricsOf = (input: Pick<TableLayoutInput, "metrics">): TableAllMetrics => ({
  ...defaultMetrics,
  ...bandMetrics,
  ...tableMetrics,
  ...input.metrics,
  topK: { ...defaultMetrics.topK, ...input.metrics?.topK },
});

const fail = (rule: string): never => {
  throw new RangeError(`layoutTables: ${rule}`);
};

/** Ids unique, every reference's ends exist, a module table's reference leaves from one of its columns, maxRows a whole number >= 1. */
function validate(input: TableLayoutInput): void {
  if (!Number.isInteger(input.maxRows) || input.maxRows < 1) fail(`maxRows ${input.maxRows} is not an integer >= 1`);
  const tables = new Map<Id, TableIn>();
  for (const t of input.tables) {
    if (tables.has(t.id)) fail(`table ${t.id} twice`);
    tables.set(t.id, t);
  }
  const refs = new Set<Id>();
  for (const r of input.refs) {
    if (refs.has(r.id)) fail(`reference ${r.id} twice`);
    refs.add(r.id);
    const from = tables.get(r.from);
    if (from === undefined || !tables.has(r.to)) return fail(`reference ${r.id}: an end is missing`);
    if (from.outside !== true && !from.columns.some((c) => c.name === r.fromColumn)) fail(`reference ${r.id}: ${r.fromColumn} is no column of ${r.from}`);
  }
}

/** The rows a table shows: every column up to `maxRows`; past it the keys and the columns its references leave from, in schema order, and the rest counted in a last "+ N more" row. */
export function tableRows(t: TableIn, refs: readonly TableRefIn[], maxRows: number, rule?: "kit"): { shown: TableColIn[]; more: number; hidden?: TableColIn[] } {
  if (t.columns.length <= maxRows) return { shown: [...t.columns], more: 0 };
  const referenced = new Set(refs.filter((r) => r.from === t.id).map((r) => r.fromColumn));
  if (rule === "kit") {
    // a column a line leaves from is kept, as a key is: a router finds its row among the shown ones
    const v = visibleColumns(
      t.columns.map((c) => (referenced.has(c.name) ? { ...c, keep: true } : c)),
      maxRows,
    );
    const names = new Set(v.shown.map((c) => c.name));
    return { shown: t.columns.filter((c) => names.has(c.name)), more: v.hidden.length, hidden: t.columns.filter((c) => !names.has(c.name)) };
  }
  const shown = t.columns.filter((c) => c.key !== undefined || referenced.has(c.name));
  return { shown, more: t.columns.length - shown.length };
}

/** Shows `maxRows - 1` columns and a "+N more" row; `key` and `keep` columns are never hidden; schema order is kept. */
export function visibleColumns<C extends { key?: unknown; keep?: boolean }>(columns: readonly C[], maxRows: number): { shown: C[]; hidden: C[] } {
  if (columns.length <= maxRows) return { shown: [...columns], hidden: [] };
  const kept = (c: C) => c.key !== undefined || c.keep === true;
  let room = Math.max(0, maxRows - 1 - columns.filter(kept).length);
  const shown: C[] = [];
  const hidden: C[] = [];
  for (const c of columns) {
    if (kept(c)) shown.push(c);
    else if (room > 0) {
      shown.push(c);
      room--;
    } else hidden.push(c);
  }
  return { shown, hidden };
}

/** The "+ N more" row's text (the kit's `uiAtlas.entity.more`). */
const moreText = (n: number, kit: boolean) => (kit ? `+${n} more columns` : `+ ${n} more`);

/** A module table's width: max(208, the header, the widest row), each as EntityTable draws it (see `TableMetrics`); font-free, whole px. */
export function tableWidth(t: TableIn, rows: { shown: readonly TableColIn[]; more: number; hidden?: readonly TableColIn[] }, metrics?: TableLayoutInput["metrics"]): number {
  const m = metricsOf({ metrics });
  let head = m.headInset + t.name.length * m.charW;
  if (t.tag !== undefined) head += m.headGap + m.tagInset + t.tag.length * m.tagCharW;
  if (t.end === true) head += m.headGap + m.endW;
  if (t.count !== undefined) head += m.headGap + Math.max(m.badgeMin, m.badgeInset + String(t.count).length * m.badgeCharW);
  const row = (name: string, type: string) => m.rowInset + name.length * m.monoName + type.length * m.monoType;
  let w = Math.max(m.tableMin, head);
  for (const c of rows.shown) w = Math.max(w, row(c.name, c.type));
  if (rows.more > 0) w = Math.max(w, row(moreText(rows.more, "hidden" in rows), ""));
  return Math.ceil(w - 1e-9); // keeps float noise from adding a pixel
}

interface Sized {
  t: TableIn;
  w: number;
  h: number;
  rows: { shown: TableColIn[]; more: number } | null; // null: an outside table
}

/**
 * Module tables in columns of equal height, as many as the width holds; referenced tables of other modules in a last
 * column. A reference runs from its key's row to the target's key row through one lane per target in the gutter; columns
 * are offset half a row so opposite runs never meet.
 */
export function layoutTables(input: TableLayoutInput): GraphLayout {
  validate(input);
  const m = metricsOf(input);
  const sized: Sized[] = input.tables.map((t) => {
    if (t.outside === true) return { t, w: Math.max(m.nodeMin, Math.ceil(t.name.length * m.charW + m.nodeInset)), h: m.outsideH, rows: null };
    const rows = tableRows(t, input.refs, input.maxRows, input.rows);
    return { t, w: tableWidth(t, rows, input.metrics), h: m.headH + m.rowH * (rows.shown.length + (rows.more > 0 ? 1 : 0)) + 2 * m.border, rows };
  });
  const mod = sized.filter((s) => s.rows !== null);
  const out = sized.filter((s) => s.rows === null);
  if (mod.length === 0) return layoutAt(input, m, mod, out, 0);
  const inner = m.busOffset + m.entryMin;
  const widest = Math.max(...mod.map((s) => s.w));
  const upper = Math.min(mod.length, Math.max(1, Math.floor((input.viewport.width - 2 * m.margin + inner) / (widest + inner))));
  let l = layoutAt(input, m, mod, out, upper);
  for (let n = upper - 1; n >= 1 && l.width > input.viewport.width; n--) l = layoutAt(input, m, mod, out, n);
  return l;
}

/** The tables' order split into `n` runs (each non-empty) whose tallest is as low as it can be; ties keep the earlier cut. */
function partition(hs: readonly number[], pitch: (h: number) => number, n: number): number[][] {
  const k = hs.length;
  const pre = [0];
  for (const h of hs) pre.push((pre.at(-1) as number) + pitch(h));
  const colH = (a: number, b: number) => (pre[b - 1] as number) - (pre[a] as number) + (hs[b - 1] as number);
  const best: number[][] = [Array.from({ length: k + 1 }, (_, i) => (i === 0 ? 0 : Infinity))];
  const cut: number[][] = [[]];
  for (let c = 1; c <= n; c++) {
    const row = Array.from({ length: k + 1 }, () => Infinity);
    const at = Array.from({ length: k + 1 }, () => 0);
    for (let i = c; i <= k; i++)
      for (let j = c - 1; j < i; j++) {
        const v = Math.max((best[c - 1] as number[])[j] as number, colH(j, i));
        if (v < (row[i] as number)) {
          row[i] = v;
          at[i] = j;
        }
      }
    best.push(row);
    cut.push(at);
  }
  const cols: number[][] = [];
  let i = k;
  for (let c = n; c >= 1; c--) {
    const j = (cut[c] as number[])[i] as number;
    cols.unshift(Array.from({ length: i - j }, (_, q) => j + q));
    i = j;
  }
  return cols;
}

const TYPE = "references";
/** The id of the module's frame (`input.frame`), its pad around the tables and above them (14 and 18 px). */
export const MODULE = "module";
const FRAME_PAD = 14;
const FRAME_LEAD = 18;
const CAP: CapRule = { unit: "lines", ends: "nodes", rank: "edgeCount" };

function layoutAt(input: TableLayoutInput, m: TableAllMetrics, mod: readonly Sized[], out: readonly Sized[], n: number): GraphLayout {
  const pitch = (h: number) => Math.ceil((h + m.tableGap) / m.rowH) * m.rowH;
  const columns: Sized[][] =
    n === 0
      ? []
      : partition(
          mod.map((s) => s.h),
          pitch,
          n,
        ).map((idx) => idx.map((i) => mod[i] as Sized));
  if (out.length > 0) columns.push([...out]);
  const nCols = columns.length;
  const colOf = new Map<Id, number>();
  const rel = new Map<Id, number>(); // a table's top below its column's top
  const sizeOf = new Map<Id, Sized>();
  const half = Math.floor(m.rowH / 2);
  // an outside node's centre at the height of a row centre of its column: 1 + 28 + 12 - 18 = 23 (mod 24) below the column's top
  const outsideShift = (((m.border + m.headH + half - Math.floor(m.outsideH / 2)) % m.rowH) + m.rowH) % m.rowH;
  columns.forEach((col, c) => {
    let r = 0;
    for (const s of col) {
      colOf.set(s.t.id, c);
      sizeOf.set(s.t.id, s);
      rel.set(s.t.id, r + (s.rows === null ? outsideShift : 0));
      r += pitch(s.h);
    }
  });

  // Port heights below a table's top: a row's centre (1 + 28 + 24k + 12), the header's centre, an outside node's centre.
  const rowY = (k: number) => m.border + m.headH + m.rowH * k + half;
  const headY = m.border + Math.floor(m.headH / 2);
  const portOf = (s: Sized, column: string | null): number => {
    if (s.rows === null) return Math.floor(s.h / 2);
    const k = column === null ? s.rows.shown.findIndex((c) => c.key === "pk") : s.rows.shown.findIndex((c) => c.name === column);
    return k < 0 ? headY : rowY(k);
  };

  // Gutter g lies left of column g. A target owns a lane in each gutter it is entered from; a source beside it runs
  // straight there, any other over the top.
  const refs = [...input.refs].sort((p, q) => byCodeUnit(p.id, q.id));
  const enteredL = new Set<Id>();
  const enteredR = new Set<Id>();
  for (const r of refs) {
    const cs = colOf.get(r.from) as number;
    const ct = colOf.get(r.to) as number;
    if (cs < ct) enteredL.add(r.to);
    if (cs > ct) enteredR.add(r.to);
  }
  const entryOf = (cs: number, ct: number, t: Id) => (cs < ct ? ct : cs > ct ? ct + 1 : enteredR.has(t) && !enteredL.has(t) ? ct + 1 : ct);
  const entered = new Map<Id, Set<number>>(); // the gutters each table's key row is entered from
  for (const r of refs) {
    const ge = entryOf(colOf.get(r.from) as number, colOf.get(r.to) as number, r.to);
    entered.set(r.to, (entered.get(r.to) ?? new Set<number>()).add(ge));
  }
  const route = refs.map((r) => {
    const cs = colOf.get(r.from) as number;
    const ct = colOf.get(r.to) as number;
    const s = sizeOf.get(r.from) as Sized;
    const t = sizeOf.get(r.to) as Sized;
    const ys = portOf(s, s.rows === null ? null : r.fromColumn);
    let yt = portOf(t, null);
    if (r.from === r.to && ys === yt) yt = headY; // a primary key that references its own table: into the header
    // A line leaving the row its own table is entered at takes a face where none enters, so arrowheads do not hide it.
    const fromKeyRow = r.from !== r.to && s.rows !== null && ys === portOf(s, null);
    const faces = [cs, cs + 1];
    const free = fromKeyRow ? faces.filter((g) => !(entered.get(r.from)?.has(g) ?? false)) : faces;
    const exits = free.length > 0 ? free : faces;
    let ge = entryOf(cs, ct, r.to);
    // a source whose free face opens on the other gutter beside the target (one column) runs straight there
    if (!exits.includes(ge)) ge = exits.find((g) => g === ct || g === ct + 1) ?? ge;
    const direct = exits.includes(ge);
    const ex = direct ? ge : (exits.slice().sort((p, q) => Math.abs(p - ge) - Math.abs(q - ge) || p - q)[0] as number);
    return { r, cs, ct, ge, ex, direct, ys, yt, s, t };
  });

  // Tracks over the tables, one per target reached over the top: the widest reach outermost.
  const reach = new Map<Id, number>();
  for (const x of route) if (!x.direct) reach.set(x.r.to, Math.max(reach.get(x.r.to) ?? 0, Math.abs(x.ge - x.ex)));
  const tracks = [...reach.keys()].sort((p, q) => (reach.get(q) as number) - (reach.get(p) as number) || byCodeUnit(p, q));
  const trackY = new Map(tracks.map((t, i) => [t, m.margin + m.lane * i]));
  const top0 = m.margin + (tracks.length > 0 ? m.lane * (tracks.length - 1) + m.busOffset : 0);
  const topOf = (id: Id) => top0 + ((colOf.get(id) as number) % 2 === 1 ? half : 0) + (rel.get(id) as number);

  // The cap, lines as the unit.
  const pre: RoutePreLine[] = route.map((x) => ({
    id: x.r.id,
    ids: [x.r.id],
    a: x.r.from,
    b: x.r.to,
    cls: "bus",
    type: TYPE,
    types: [TYPE],
    headA: false,
    headB: !x.r.soft,
    towardFocus: true,
    planned: x.s.t.planned === true || x.t.t.planned === true,
    origin: "file",
    ...(x.r.diff !== undefined ? { diff: x.r.diff } : {}),
  }));
  const capped = capLines(pre, CAP, input.edgeCap, { focus: "", edgeTypeOrder: [TYPE], kindOf: () => "node" });

  // per gutter, lanes with the target as owner; fully capped targets share one
  const perGutter = new Map<number, { lines: PreLine[]; y: Map<Id, number> }>();
  const addRun = (g: number, line: PreLine, owner: Id, ownerY: number, far: Id, farY: number) => {
    const e = perGutter.get(g) ?? { lines: [], y: new Map<Id, number>() };
    perGutter.set(g, e);
    e.lines.push({ ...line, a: owner, b: far });
    e.y.set(owner, ownerY);
    e.y.set(far, farY);
  };
  route.forEach((x, i) => {
    const line = pre[i] as PreLine;
    const owner = `o:${x.r.to}`;
    const ys = topOf(x.r.from) + x.ys;
    const yt = topOf(x.r.to) + x.yt;
    if (x.direct) addRun(x.ge, line, owner, yt, `f:${x.r.id}`, ys);
    else {
      const ty = trackY.get(x.r.to) as number;
      addRun(x.ex, line, owner, ty, `f:${x.r.id}`, ys);
      addRun(x.ge, line, owner, yt, `t:${x.r.id}`, ty);
    }
  });
  const lanes = new Map<number, { lane: Map<Id, number>; need: number }>();
  for (const [g, e] of perGutter) {
    const ctx: LaneContext = { mode: "impact", columns: [0, 1], col: (id) => (id.startsWith("o:") ? 0 : 1), from: "", to: undefined, held: capped };
    const gap = assignLanes(e.lines, e.y, m, ctx).get("0>1");
    lanes.set(g, { lane: new Map((gap?.buses ?? []).map((b) => [b.owner, b.lane])), need: gap?.need ?? 0 });
  }

  // Columns left to right, each gutter as wide as its lanes (inner gutters at least busOffset + entryMin, margins `margin`).
  const gutterL: number[] = [];
  const colX: number[] = [];
  let x0 = 0;
  for (let g = 0; g <= nCols; g++) {
    const need = lanes.get(g)?.need ?? 0;
    const w = Math.max(need, g === 0 || g === nCols ? m.margin : m.busOffset + m.entryMin);
    gutterL.push(x0);
    x0 += w;
    if (g < nCols) {
      colX.push(x0);
      x0 += Math.max(...(columns[g] as Sized[]).map((s) => s.w));
    }
  }
  const width = x0;
  const laneX = (g: number, t: Id) => (gutterL[g] as number) + (lanes.get(g)?.lane.get(`o:${t}`) ?? m.busOffset);
  const boxOf = (id: Id): Box => {
    const s = sizeOf.get(id) as Sized;
    return { x: colX[colOf.get(id) as number] as number, y: topOf(id), w: s.w, h: s.h };
  };
  const faceX = (id: Id, g: number) => {
    const b = boxOf(id);
    return g === colOf.get(id) ? b.x : b.x + b.w;
  };

  const ports = new Map<Id, Set<number>>();
  const usePort = (id: Id, y: number) => {
    const b = boxOf(id);
    ports.set(id, (ports.get(id) ?? new Set<number>()).add(y - (b.y + Math.floor(b.h / 2))));
  };
  const lines: Line[] = route.map((x, i) => {
    const p = pre[i] as RoutePreLine;
    const ys = topOf(x.r.from) + x.ys;
    const yt = topOf(x.r.to) + x.yt;
    usePort(x.r.from, ys);
    usePort(x.r.to, yt);
    const lt = laneX(x.ge, x.r.to);
    let points: Point[];
    let zone: Line["zone"];
    if (x.direct) {
      points = [
        [faceX(x.r.from, x.ge), ys],
        [lt, ys],
        [lt, yt],
        [faceX(x.r.to, x.ge), yt],
      ];
      const d = Math.sign(yt - ys);
      zone = Math.abs(yt - ys) - 2 * m.labelClear > 0 ? { from: [lt, ys + d * m.labelClear], to: [lt, yt - d * m.labelClear] } : null;
    } else {
      const ty = trackY.get(x.r.to) as number;
      const le = laneX(x.ex, x.r.to);
      points = [
        [faceX(x.r.from, x.ex), ys],
        [le, ys],
        [le, ty],
        [lt, ty],
        [lt, yt],
        [faceX(x.r.to, x.ge), yt],
      ];
      const d = Math.sign(lt - le);
      zone = Math.abs(lt - le) - 2 * m.labelClear > 0 ? { from: [le + d * m.labelClear, ty], to: [lt - d * m.labelClear, ty] } : null;
    }
    return {
      id: p.id,
      ids: p.ids,
      a: p.a,
      b: p.b,
      type: p.type,
      kind: "bus",
      points: simplify(points),
      headA: p.headA,
      headB: p.headB,
      towardFocus: p.towardFocus,
      planned: p.planned,
      origin: p.origin,
      capped: capped.has(p.id),
      zone,
      ...(p.diff !== undefined ? { diff: p.diff } : {}),
    };
  });

  const nodes: PlacedNode[] = columns.flatMap((col, c) =>
    col.map((s): PlacedNode => ({
      id: s.t.id,
      kind: "node",
      box: boxOf(s.t.id),
      column: c,
      type: "table",
      current: false,
      ports: [...(ports.get(s.t.id) ?? [])].sort((a, b) => a - b),
      ...(s.t.planned !== undefined ? { planned: s.t.planned } : {}),
      ...(s.t.diff !== undefined ? { diff: s.t.diff } : {}),
      ...(s.rows !== null ? { table: { columns: s.rows.shown.map((r) => r.name), more: s.rows.more } } : {}),
      ...(s.rows !== null && input.frame === true ? { group: MODULE } : {}),
    })),
  );
  // the module's frame: around its tables and the tracks over them; the references to other modules cross its border
  const inside = nodes.filter((nd) => nd.group === MODULE);
  const groups: PlacedGroup[] = [];
  if (inside.length > 0) {
    const x0f = Math.min(...inside.map((nd) => nd.box.x)) - FRAME_PAD;
    const x1f = Math.max(...inside.map((nd) => nd.box.x + nd.box.w)) + FRAME_PAD;
    const y0f = Math.min(m.margin, ...inside.map((nd) => nd.box.y)) - FRAME_LEAD;
    const y1f = Math.max(...inside.map((nd) => nd.box.y + nd.box.h)) + FRAME_PAD;
    const box: Box = { x: x0f, y: y0f, w: x1f - x0f, h: y1f - y0f };
    groups.push({ id: MODULE, box, titleBox: { x: box.x + m.platePad, y: box.y - Math.floor(m.groupTitleH / 2), w: Math.max(0, box.w - 2 * m.platePad), h: m.groupTitleH }, type: "table", count: inside.length, band: 0 });
  }
  const bottom = Math.max(top0, ...nodes.map((nd) => nd.box.y + nd.box.h));
  const kinds = new Map(nodes.map((nd) => [nd.id, { kind: nd.kind }]));
  return {
    width,
    height: bottom + m.margin,
    compact: false,
    level: "near",
    nodes,
    groups,
    lines,
    jumps: [],
    counts: {
      nodes: nodeCounts({ nodes: nodes.map((nd) => ({ id: nd.id, type: nd.type })) }, { owner: new Map(nodes.map((nd) => [nd.id, nd.id])), piles: 0 }),
      edges: edgeCounts({ edges: input.refs.map((r) => ({ id: r.id, from: r.from, to: r.to, type: TYPE, origin: "file" as const })) }, { placed: kinds }, lines, [], [], []),
    },
    edgeTypeOrder: [TYPE],
    labelH: m.labelH,
  };
}

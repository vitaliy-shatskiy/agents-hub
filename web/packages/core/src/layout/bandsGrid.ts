import type { BandGroupIn, BandLayoutInput, BandMetrics } from "./bands";
import type { BandCull } from "./bandsCull";
import { byCodeUnit, rankIn } from "./geometry";
import type { Id, LayoutMetrics } from "./types";

/**
 * Band space: `u` runs across the bands (rows axis: screen y; columns axis: screen x), `v` along a band. A grid line of
 * a group is a run of cells along `v`; lines stack along `u`. `du` x `dv` is a node box in band space.
 */
export interface BandCell {
  group: Id;
  col: number; // the band's place among the present bands, from 1
  ru: number; // u from the band's start
  v: number;
  line: number;
  cell: number;
}
export interface BandFrame {
  col: number;
  ru: number;
  v: number;
  du: number;
  dv: number;
}
export interface BandGrid {
  cols: number[]; // 1..n, one per present band, ascending band
  bandOf: Map<number, number>; // col -> the input's band
  cells: Map<Id, BandCell>; // placed nodes and stacks
  frames: Map<Id, BandFrame>; // per group
  order: Id[]; // groups: by band, a parent before its children
  ext: Map<number, number>; // col -> the band's size along u
  vMax: number; // the far end of the last frame along v
  alone: Set<Id>; // placed nodes and stacks alone in their grid column (no other cell of the group at their cell index)
  channel: number; // the gap between grid lines it used (tight or not)
  cellGap: number; // the gap between cells of a line it used
}

/**
 * Inside a group the kept nodes by type, name, id, then the stack, `wrap` a line; a frame is its cells plus `groupPad`;
 * a parent's own cells come before its children.
 */
export function bandsGrid(input: BandLayoutInput, c: BandCull, size: { du: number; dv: number }, m: LayoutMetrics & BandMetrics, tight = false): BandGrid {
  // `tight` moves rows `rowGapTight` apart; wraps use the usual gaps.
  const channel = tight && input.axis === "rows" ? m.rowGapTight : m.channel;
  const cellGap = tight && input.axis === "columns" ? m.rowGapTight : m.cellGap;
  // the pad on the title side (the screen's top): across the band on the rows axis, along it on the columns axis
  const lead = m.groupPadLead ?? m.groupPad;
  const padU0 = input.axis === "rows" ? lead : m.groupPad;
  const padV0 = input.axis === "rows" ? m.groupPad : lead;
  const level = input.wrap === "level" || input.wrap === "halves";
  const halves = input.wrap === "halves" || input.zoom === "middle";
  const bands = [...new Set(input.groups.map((g) => g.band))].sort((a, b) => a - b);
  const colOf = new Map(bands.map((b, k) => [b, k + 1]));
  const byOrder = (a: BandGroupIn, b: BandGroupIn) => a.order - b.order || byCodeUnit(a.id, b.id);
  const children = new Map<Id, BandGroupIn[]>();
  for (const g of input.groups) if (g.parent !== undefined) children.set(g.parent, [...(children.get(g.parent) ?? []), g]);
  const along = (input.axis === "rows" ? input.viewport.width : input.viewport.height) - 2 * m.margin - 2 * m.groupPad;
  const fit = Math.max(1, Math.floor((along + m.cellGap) / (size.dv + m.cellGap)));
  // default: near-square, at most what keeps the group within its band's share of the viewport (the band's room along v
  // divided evenly among its top-level groups)
  const shareOf = (tops: number) => Math.max(1, Math.floor((Math.floor((along + 2 * m.groupPad - (tops - 1) * m.groupGap) / tops) - 2 * m.groupPad + m.cellGap) / (size.dv + m.cellGap)));
  // split (columns axis): a band taller than the viewport, its groups' own cells on one line each, becomes
  // ceil(h / viewport.height) sub-columns, each group's cells divided evenly among them (children are not split)
  const own = (g: BandGroupIn) => (c.kept.get(g.id)?.length ?? 0) + (c.stacks.has(g.id) ? 1 : 0);
  const subColumns = new Map<number, number>();
  if (input.split === true && input.axis === "columns")
    for (const band of new Set(input.groups.map((g) => g.band))) {
      const tops = input.groups.filter((x) => x.band === band && x.parent === undefined);
      const h = tops.reduce((s, g) => s + 2 * m.groupPad + Math.max(0, own(g) * (size.dv + m.cellGap) - m.cellGap), 0) + Math.max(0, tops.length - 1) * m.groupGap;
      subColumns.set(band, Math.max(1, Math.ceil(h / input.viewport.height)));
    }
  const wrapOf = (n: number, tops: number, band: number, top: boolean) =>
    top && subColumns.has(band)
      ? Math.max(1, Math.ceil(n / (subColumns.get(band) as number)))
      : typeof input.wrap === "number"
        ? Math.max(1, Math.floor(input.wrap))
        : input.wrap === "fit"
          ? fit
          : Math.max(1, Math.min(shareOf(tops), Math.ceil(Math.sqrt(n))));
  const out: BandGrid = { cols: bands.map((_, k) => k + 1), bandOf: new Map(bands.map((b, k) => [k + 1, b])), cells: new Map(), frames: new Map(), order: [], ext: new Map(), vMax: m.margin, alone: new Set(), channel, cellGap };

  const place = (g: BandGroupIn, col: number, ru: number, v: number, tops: number): BandFrame => {
    out.order.push(g.id);
    const ids = [...(c.kept.get(g.id) ?? [])].sort((a, b) => rankIn(input.typeOrder, a.type) - rankIn(input.typeOrder, b.type) || byCodeUnit(a.name, b.name) || byCodeUnit(a.id, b.id)).map((n) => n.id);
    const stack = c.stacks.get(g.id);
    if (stack) ids.push(stack.id);
    // "level": cells run down a column (a line index), columns follow along the band (a cell index)
    const n = ids.length;
    const perCol = !level || n === 0 ? 1 : input.wrap === "level" && input.zoom === "near" ? Math.min(m.nearRows, Math.ceil(n / Math.ceil(n / m.nearRows))) : halves && n > m.middleSplit ? Math.ceil(n / 2) : n;
    const wrap = level ? Math.max(1, Math.ceil(n / perCol)) : wrapOf(n, tops, g.band, g.parent === undefined);
    const used = Math.min(n, wrap);
    const lines = level ? Math.min(n, perCol) : Math.ceil(n / wrap);
    const perCell = new Map<number, number>();
    ids.forEach((id, k) => {
      const cell = level ? Math.floor(k / perCol) : k % wrap;
      const line = level ? k % perCol : Math.floor(k / wrap);
      perCell.set(cell, (perCell.get(cell) ?? 0) + 1);
      out.cells.set(id, { group: g.id, col, ru: ru + padU0 + line * (size.du + channel), v: v + padV0 + cell * (size.dv + cellGap), line, cell });
    });
    for (const id of ids) if (perCell.get((out.cells.get(id) as BandCell).cell) === 1) out.alone.add(id);
    let du = lines > 0 ? lines * size.du + (lines - 1) * channel : 0;
    let dv = used > 0 ? used * size.dv + (used - 1) * cellGap : 0;
    for (const child of [...(children.get(g.id) ?? [])].sort(byOrder)) {
      const f = place(child, col, ru + padU0, v + padV0 + (dv > 0 ? dv + m.groupGap : 0), tops);
      dv = (dv > 0 ? dv + m.groupGap : 0) + f.dv;
      du = Math.max(du, f.du);
    }
    const frame: BandFrame = { col, ru, v, du: du + padU0 + m.groupPad, dv: Math.max(dv + padV0 + m.groupPad, g.parent === undefined ? (m.frameMin ?? 0) : 0) };
    out.frames.set(g.id, frame);
    return frame;
  };

  const length = new Map<number, number>(); // col -> the band's length along v: its frames and the gaps between them
  for (const band of bands) {
    const col = colOf.get(band) as number;
    let v = m.margin;
    let ext = 0;
    const tops = input.groups.filter((x) => x.band === band && x.parent === undefined).sort(byOrder);
    for (const g of tops) {
      const f = place(g, col, 0, v, tops.length);
      v += f.dv + m.groupGap;
      ext = Math.max(ext, f.du);
      out.vMax = Math.max(out.vMax, f.v + f.dv);
    }
    out.ext.set(col, ext);
    length.set(col, Math.max(0, v - m.groupGap - m.margin));
  }
  if (input.align === "centre") {
    // the world is at least as long as the viewport, every band centred
    const world = Math.max(input.axis === "rows" ? input.viewport.width : input.viewport.height, Math.max(0, ...length.values()) + 2 * m.margin);
    const shift = new Map([...length].map(([col, len]) => [col, Math.round((world - len) / 2) - m.margin]));
    for (const cell of out.cells.values()) cell.v += shift.get(cell.col) ?? 0;
    for (const f of out.frames.values()) f.v += shift.get(f.col) ?? 0;
    out.vMax = world - m.margin;
  }
  return out;
}

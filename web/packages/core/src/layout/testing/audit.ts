import { collinearOverlap, inside, intersects, segmentEntersBox } from "../geometry";
import type { Box, GraphLayout, GraphLayoutInput, Id, Line, PlateOf, Point, SelectedLayout } from "../types";

export type Bucket = "drawn" | "aggregated" | "jump" | "inside" | "cap" | "offPath" | "quiet";

/** The placed node that stands for each input node, from the public output only (itself, or the pile or stack holding it). */
export function ownersOf(l: GraphLayout): Map<Id, Id> {
  const owner = new Map<Id, Id>();
  for (const n of l.nodes) {
    if (n.kind === "node") owner.set(n.id, n.id);
    for (const m of n.members ?? []) owner.set(m, n.id);
  }
  return owner;
}

/**
 * Recomputes the edge buckets from the public output, first match: inside > offPath > quiet > jump > cap > aggregated >
 * drawn. Throws on an edge carried twice, not at all, or by a wrong line.
 */
export function edgeBuckets(input: { mode?: GraphLayoutInput["mode"]; edges: readonly { id: Id; from: Id; to: Id; onPath?: 0 | 1 | 2 }[] }, l: GraphLayout, inside?: (e: { id: Id; from: Id; to: Id }) => boolean): Record<Bucket, Set<Id>> {
  const out: Record<Bucket, Set<Id>> = { drawn: new Set(), aggregated: new Set(), jump: new Set(), inside: new Set(), cap: new Set(), offPath: new Set(), quiet: new Set() };
  const owner = ownersOf(l);
  const kind = new Map(l.nodes.map((n) => [n.id, n.kind]));
  const groupOf = new Map(l.nodes.map((n) => [n.id, n.group]));
  const standsFor = (end: Id, placed: Id) => end === placed || end === `group:${groupOf.get(placed) ?? ""}`;
  const carrier = new Map<Id, { line: Line; jump: boolean }>();
  for (const [list, jump] of [
    [l.lines, false],
    [l.jumps, true],
  ] as const)
    for (const line of list)
      for (const id of line.ids) {
        if (carrier.has(id)) throw new Error(`edge ${id} is carried by two lines`);
        carrier.set(id, { line, jump });
      }
  for (const e of input.edges) {
    const a = owner.get(e.from);
    const b = owner.get(e.to);
    if (a === undefined || b === undefined) throw new Error(`edge ${e.id} has an end no placed node stands for`);
    const c = carrier.get(e.id);
    if (inside ? inside(e) : a === b) {
      if (c) throw new Error(`edge ${e.id} inside ${a} is carried by ${c.line.id}`);
      out.inside.add(e.id);
      continue;
    }
    if (input.mode === "path" && e.onPath === undefined) {
      if (c) throw new Error(`off-path edge ${e.id} is carried by ${c.line.id}`);
      out.offPath.add(e.id);
      continue;
    }
    if (!c) throw new Error(`edge ${e.id} is carried by no line`);
    const between = (standsFor(c.line.a, a) && standsFor(c.line.b, b)) || (standsFor(c.line.a, b) && standsFor(c.line.b, a));
    if (!between) throw new Error(`edge ${e.id} is carried by ${c.line.id}, not between its ends`);
    if (c.line.quiet) out.quiet.add(e.id);
    else if (c.jump) out.jump.add(e.id);
    else if (c.line.capped) out.cap.add(e.id);
    else if (kind.get(c.line.a) !== "node" || kind.get(c.line.b) !== "node") out.aggregated.add(e.id);
    else out.drawn.add(e.id);
  }
  return out;
}

/** Node boxes that intersect, and groups that hold a node that is not their member. */
export function boxOverlaps(l: GraphLayout): string[] {
  const out: string[] = [];
  const nodes = [...l.nodes].sort((a, b) => a.box.x - b.box.x || a.box.y - b.box.y);
  for (let i = 0; i < nodes.length; i++)
    for (let j = i + 1; j < nodes.length; j++) {
      const a = nodes[i] as (typeof nodes)[number];
      const b = nodes[j] as (typeof nodes)[number];
      if (b.box.x >= a.box.x + a.box.w) break;
      if (intersects(a.box, b.box)) out.push(`${a.id} x ${b.id}`);
    }
  for (const g of l.groups) {
    for (const n of l.nodes) {
      const member = n.group === g.id;
      if (member && !inside(n.box, g.box)) out.push(`${n.id} outside its group ${g.id}`);
      if (!member && intersects(n.box, g.box)) out.push(`${n.id} inside group ${g.id}`);
      if (intersects(n.box, g.titleBox)) out.push(`${n.id} under the title of ${g.id}`);
    }
    for (const h of l.groups) if (h.id < g.id && intersects(h.box, g.box)) out.push(`group ${h.id} x ${g.id}`);
  }
  return out;
}

const segs = (pts: readonly Point[]) => pts.slice(1).map((q, i) => [pts[i] as Point, q] as const);

/** Off-grid or diagonal points, segments through a node box, and collinear overlaps between lines that share no end node. */
export function lineProblems(lines: readonly Line[], l: GraphLayout): string[] {
  const out: string[] = [];
  const horizontal = new Map<number, { line: Line; p: Point; q: Point }[]>();
  const vertical = new Map<number, { line: Line; p: Point; q: Point }[]>();
  for (const line of lines) {
    for (const [x, y] of line.points) if (!Number.isInteger(x) || !Number.isInteger(y)) out.push(`${line.id}: point ${x},${y} off the grid`);
    if (line.points.length < 2) out.push(`${line.id}: fewer than two points`);
    for (const [p, q] of segs(line.points)) {
      if (p[0] !== q[0] && p[1] !== q[1]) {
        out.push(`${line.id}: diagonal segment`);
        continue;
      }
      for (const n of l.nodes) if (segmentEntersBox(p, q, n.box)) out.push(`${line.id}: enters ${n.id}`);
      const [map, key] = p[1] === q[1] ? [horizontal, p[1]] : [vertical, p[0]];
      const list = map.get(key) ?? [];
      list.push({ line, p, q });
      map.set(key, list);
    }
  }
  for (const list of [...horizontal.values(), ...vertical.values()])
    for (let i = 0; i < list.length; i++)
      for (let j = i + 1; j < list.length; j++) {
        const s = list[i] as (typeof list)[number];
        const t = list[j] as (typeof list)[number];
        if (s.line === t.line) continue;
        if (s.line.a === t.line.a || s.line.a === t.line.b || s.line.b === t.line.a || s.line.b === t.line.b) continue;
        if (collinearOverlap(s.p, s.q, t.p, t.q) > 0) out.push(`${s.line.id} overlaps ${t.line.id}`);
      }
  return out;
}

/** Boxes outside the canvas. */
export function outOfCanvas(l: GraphLayout, s?: SelectedLayout): string[] {
  const canvas: Box = { x: 0, y: 0, w: l.width, h: l.height };
  const out: string[] = [];
  for (const n of l.nodes) if (!inside(n.box, canvas)) out.push(`node ${n.id}`);
  for (const g of l.groups) {
    if (!inside(g.box, canvas)) out.push(`group ${g.id}`);
    if (!inside(g.titleBox, canvas)) out.push(`title ${g.id}`);
  }
  for (const line of [...l.lines, ...l.jumps]) for (const [x, y] of line.points) if (x < 0 || y < 0 || x > l.width || y > l.height) out.push(`line ${line.id}`);
  for (const lab of s?.labels ?? []) if (!inside(lab.box, canvas)) out.push(`label ${lab.line}`);
  return out;
}

/**
 * Aggregated base plates that were dropped, and selected-line plates dropped with no rule allowing it. Selection lines
 * are exempt.
 */
export function plateDrops(l: GraphLayout, s: SelectedLayout, plate: PlateOf): string[] {
  if (l.labelAggregated !== true) return [];
  const out: string[] = l.zoneGrowthCapped === true ? ["layout: zone growth stopped at its round cap"] : [];
  const plain = new Set(l.nodes.filter((n) => n.kind === "node").map((n) => n.id));
  const placed = new Set(s.labels.map((x) => x.line));
  const sel = new Set((l.selectLines ?? []).map((x) => x.id));
  for (const x of s.lines) {
    if (placed.has(x.id) || sel.has(x.id) || (x.tone !== "selected" && plain.has(x.a) && plain.has(x.b))) continue;
    if (!x.capped && !x.quiet && x.kind !== "jump" && !(plain.has(x.a) && plain.has(x.b))) {
      out.push(`${x.id}: aggregated plate dropped`);
      continue;
    }
    const w = plate(x).width;
    const z = x.zone;
    if (!z) {
      out.push(`${x.id}: must carry its plate and has no zone`);
      continue;
    }
    if (z.from[1] === z.to[1]) {
      const len = Math.abs(z.to[0] - z.from[0]);
      if (w > len) out.push(`${x.id}: plate ${w} wider than its zone ${len}`);
    } else {
      const len = Math.abs(z.to[1] - z.from[1]);
      if (l.labelH > len) out.push(`${x.id}: plate ${l.labelH} high, its zone ${len}`);
      else if (z.from[0] + 4 + w > l.width && z.from[0] - 4 - w < 0) out.push(`${x.id}: plate ${w} has no room beside its zone inside the canvas`);
    }
  }
  return out;
}

/** Labels outside their zone or the canvas, over a node, a group title or another label, or not as wide as their plate; band layouts: `plateDrops`. */
export function labelProblems(l: GraphLayout, s: SelectedLayout, plate: PlateOf): string[] {
  const out: string[] = plateDrops(l, s, plate);
  const canvas: Box = { x: 0, y: 0, w: l.width, h: l.height };
  const byId = new Map(s.lines.map((x) => [x.id, x]));
  s.labels.forEach((lab, i) => {
    const line = byId.get(lab.line);
    if (!line) return out.push(`${lab.line}: label of a line not drawn`);
    const p = plate(line);
    if (lab.text !== p.text || lab.box.w !== p.width) out.push(`${lab.line}: plate ${lab.box.w} '${lab.text}' is not ${p.width} '${p.text}'`);
    if (!inside(lab.box, canvas)) out.push(`${lab.line}: outside the canvas`);
    const z = line.zone;
    if (!z) out.push(`${lab.line}: no zone`);
    else if (z.from[1] === z.to[1]) {
      const lo = Math.min(z.from[0], z.to[0]);
      const hi = Math.max(z.from[0], z.to[0]);
      if (lab.box.x < lo || lab.box.x + lab.box.w > hi || lab.box.y + Math.floor(lab.box.h / 2) !== z.from[1]) out.push(`${lab.line}: outside its zone`);
    } else {
      const lo = Math.min(z.from[1], z.to[1]);
      const hi = Math.max(z.from[1], z.to[1]);
      const beside = lab.box.x === z.from[0] + 4 || lab.box.x + lab.box.w === z.from[0] - 4;
      if (lab.box.y < lo || lab.box.y + lab.box.h > hi || !beside) out.push(`${lab.line}: outside its zone`);
    }
    for (const n of l.nodes) if (intersects(lab.box, n.box)) out.push(`${lab.line}: over ${n.id}`);
    for (const g of l.groups) if (intersects(lab.box, g.titleBox)) out.push(`${lab.line}: over the title of ${g.id}`);
    s.labels.forEach((other, j) => {
      if (j > i && intersects(lab.box, other.box)) out.push(`${lab.line}: over the label of ${other.line}`);
    });
  });
  return out;
}

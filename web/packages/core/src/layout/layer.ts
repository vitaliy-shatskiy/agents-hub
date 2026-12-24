import { byCodeUnit } from "./geometry";
import { defaultMetrics, type EdgeClass, type GraphLayoutInput, type GraphMode, type Id, type LayoutNodeIn } from "./types";

/** Engine-made ids start with these; a line id is "<a>|<b>". */
const RESERVED = ["pile:", "more:", "stack:"];

const RANGE: Record<GraphMode, readonly [number, number]> = { neighbourhood: [-3, 3], impact: [0, 4], path: [0, 6] };

function fail(rule: string): never {
  throw new RangeError(`layoutGraph: ${rule}`);
}

/** The node's path row (Path mode only; the ends and an unset row are row 0). */
export const rowOf = (n: LayoutNodeIn): number => n.row ?? 0;

/**
 * Checks the input and classes each edge by its ends' columns (bracket, bus, jump; Path mode: row). Loops run over
 * id-sorted copies, so the first error does not depend on input order.
 */
export function classify(input: GraphLayoutInput): { columns: Map<number, Id[]>; edgeClass: Map<Id, EdgeClass> } {
  const [lo, hi] = RANGE[input.mode];
  const sorted = [...input.nodes].sort((x, y) => byCodeUnit(x.id, y.id));
  const edges = [...input.edges].sort((x, y) => byCodeUnit(x.id, y.id));
  const byId = new Map<Id, LayoutNodeIn>();
  for (const n of sorted) {
    if (byId.has(n.id)) fail(`duplicate node id ${n.id}`);
    if (n.id.includes("|") || RESERVED.some((p) => n.id.startsWith(p))) fail(`node id ${n.id} holds '|' or an engine prefix (pile:, more:, stack:)`);
    if (!Number.isInteger(n.column) || n.column < lo || n.column > hi) fail(`column ${n.column} of ${n.id} is outside ${input.mode}'s ${lo}..${hi}`);
    if (!Number.isInteger(n.degree) || n.degree < 0) fail(`degree of ${n.id} is not a whole number`);
    if (n.row !== undefined && input.mode !== "path") fail(`a path row on a ${input.mode} input (${n.id})`);
    byId.set(n.id, n);
  }
  // An opened pile shows whole steps of `pileStep`, so "+N more" adds a step below and nothing above moves (stage 4).
  const step = input.metrics?.pileStep ?? defaultMetrics.pileStep;
  for (const pile of Object.keys(input.openPiles).sort(byCodeUnit)) {
    const v = input.openPiles[pile] as number;
    if (!Number.isInteger(v) || v <= 0 || v % step !== 0) fail(`openPiles ${pile} = ${v} is not a positive multiple of ${step}`);
  }
  const focus = byId.get(input.focus);
  if (!focus) fail(`the focus ${input.focus} is not a node`);
  if (focus.column !== 0) fail("the focus is not in column 0");
  let last = 0;
  for (const n of sorted) last = Math.max(last, n.column);
  if (input.mode === "path") {
    const target = input.target === undefined ? undefined : byId.get(input.target);
    if (!target) fail(`the path target ${String(input.target)} is not a node`);
    if (target.id === focus.id) fail("the path ends are one node");
    if (target.column !== last || last < 1) fail("the path target is not in the last column");
    const cells = new Set<string>();
    for (const n of sorted) {
      const r = rowOf(n);
      if (!Number.isInteger(r) || r < 0 || r > 2) fail(`path row ${r} of ${n.id} is outside 0..2`);
      const isEnd = n.id === focus.id || n.id === target.id;
      if (isEnd && r !== 0) fail(`the path end ${n.id} is not on row 0`);
      if (!isEnd && (n.column === 0 || n.column === last)) fail(`${n.id} shares a column with a path end`);
      const cell = `${n.column}:${r}`;
      if (cells.has(cell)) fail(`two path nodes in column ${n.column}, row ${r}`);
      cells.add(cell);
    }
  } else if (input.target !== undefined) fail(`a target on a ${input.mode} input`);
  else for (const n of sorted) if (n.column === 0 && n.id !== focus.id) fail(`${n.id} shares column 0 with the focus`);

  const edgeIds = new Set<Id>();
  const edgeClass = new Map<Id, EdgeClass>();
  for (const e of edges) {
    if (edgeIds.has(e.id)) fail(`duplicate edge id ${e.id}`);
    edgeIds.add(e.id);
    const a = byId.get(e.from);
    const b = byId.get(e.to);
    if (!a || !b) fail(`edge ${e.id} has an end that is not a node`);
    if (e.onPath !== undefined && input.mode !== "path") fail(`edge ${e.id} is on a path on a ${input.mode} input`);
    if (input.mode === "path") {
      if (e.onPath === undefined) continue;
      if (e.from === e.to) fail(`path edge ${e.id} is a loop`);
      checkPathEdge(input, sorted, e.id, a, b, e.onPath, last);
      edgeClass.set(e.id, "row");
      continue;
    }
    const ca = a.column;
    const cb = b.column;
    if (ca === cb) edgeClass.set(e.id, "bracket");
    else if (Math.abs(ca - cb) === 1 && ((ca >= 0 && cb >= 0) || (ca <= 0 && cb <= 0))) edgeClass.set(e.id, "bus");
    else edgeClass.set(e.id, "jump");
  }

  const columns = new Map<number, Id[]>();
  for (const { id, column: c } of sorted) {
    const list = columns.get(c);
    if (list) list.push(id);
    else columns.set(c, [id]);
  }
  return { columns, edgeClass };
}

/** A path step joins two nodes of one path whose straight run along the row passes no other node. */
function checkPathEdge(input: GraphLayoutInput, sorted: readonly LayoutNodeIn[], id: Id, a: LayoutNodeIn, b: LayoutNodeIn, k: number, last: number): void {
  if (!Number.isInteger(k) || k < 0 || k > 2) fail(`path edge ${id} is on path ${k}, outside 0..2`);
  const [p, q] = a.column <= b.column ? [a, b] : [b, a];
  if (p.column === q.column) fail(`path edge ${id} joins two nodes of one column`);
  const isFrom = p.id === input.focus;
  const isTo = q.id === input.target;
  for (const n of [p, q]) if (n.id !== input.focus && n.id !== input.target && rowOf(n) !== k) fail(`path edge ${id} on path ${k} ends on row ${rowOf(n)}`);
  const row = isFrom && isTo ? 0 : k;
  const freeFrom = isFrom ? 1 : p.column + 1;
  const freeTo = isTo ? last - 1 : q.column - 1;
  if (!isFrom && !isTo && q.column !== p.column + 1) fail(`path edge ${id} skips a column`);
  if (isFrom && !isTo && q.column !== 1) fail(`path edge ${id} leaves the start past column 1`);
  for (const n of sorted) if (n.column >= freeFrom && n.column <= freeTo && rowOf(n) === row && n.id !== p.id && n.id !== q.id) fail(`path edge ${id} runs through ${n.id}`);
}

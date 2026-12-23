import { placeLabels } from "./labels";
import type { GraphLayout, Id, Line, PlateOf, SelectedLayout, Tone } from "./types";

/**
 * Tones only: selected lines painted last, then strong or dimmed; adds the selected node's held lines. Never moves a box
 * or a point.
 */
export function selectLayout(l: GraphLayout, sel: { selected: Id | null; path?: 0 | 1 | 2 }, plate: PlateOf, carried: ReadonlyMap<Id, Id> = new Map()): SelectedLayout {
  const s = sel.selected;
  const mine = (x: Line) => s !== null && (x.a === s || x.b === s);
  const isPath = l.lines.some((x) => x.kind === "row");
  const chosen = sel.path ?? 0;
  const tone = (x: Line): Tone => (mine(x) ? "selected" : isPath ? (x.onPath === chosen ? "strong" : "dimmed") : x.towardFocus ? "strong" : "dimmed");
  const held = (x: Line) => x.capped || x.quiet === true;
  const base = l.lines.filter((x) => !held(x));
  const extra = s === null ? [] : [...l.lines.filter((x) => held(x) && mine(x)), ...l.jumps.filter(mine), ...(l.selectLines ?? []).filter(mine)];
  const all = [...base, ...extra].map((x) => ({ ...x, tone: tone(x) }));
  const lines = [...all.filter((x) => x.tone !== "selected"), ...all.filter((x) => x.tone === "selected")];
  const focus = l.nodes.find((n) => n.current)?.id ?? null;
  // Path mode: the "to" end is the one node of the last column (`layer` checks it)
  const last = Math.max(0, ...l.nodes.map((n) => n.column));
  const target = isPath ? (l.nodes.find((n) => n.column === last && n.kind === "node")?.id ?? null) : null;
  const placed = placeLabels(l, lines, focus ?? "", s, plate, target, carried);
  // a trunk plate lights when any carried line is selected
  const lit = new Set<Id>();
  for (const x of lines) {
    const rep = carried.get(x.id);
    if (x.tone === "selected" && rep !== undefined) lit.add(rep);
  }
  const labels = placed.labels.map((b) => (lit.has(b.line) ? { ...b, tone: "selected" as const } : b));
  return { lines, labels, dropped: placed.dropped, counts: l.counts };
}

/** Off-screen line ends: exports `offscreenEnds`, the border markers of a scrolled canvas. */
import { byCodeUnit } from "../layout/geometry";
import type { Box, Id } from "../layout/types";

/** A marker on the canvas border toward a line end scrolled out of view: `at` = its centre along that border, in canvas px. */
export interface EndMarker {
  node: Id;
  side: "top" | "bottom" | "left" | "right";
  at: number;
  /** Hidden ends this marker also stands for: their markers would overlap it on its border; unset = none. */
  more?: number;
}

/** A marker's centre stays this far from a border's ends, so it is never cut by the corner. */
export const markerInset = 16;

/** A canvas thinner than two insets has no room to clamp in: its marker sits in the middle, inside the canvas. */
const clamp = (v: number, size: number) => Math.round(size < 2 * markerInset ? size / 2 : Math.max(markerInset, Math.min(size - markerInset, v)));

/**
 * The markers of a canvas showing `view` (its scroll offset and visible size) of a diagram drawn `offsetX` px in: one per end that
 * a drawn line reaches from a node in view while the end itself is out of it, on the border it lies beyond (the farther overshoot
 * wins at a corner), at its centre clamped to the border. An end without a box (folded away, not scrolled away) gets none, and so
 * does a line with both ends in view or both out; markers that would overlap merge (`merged`). Pure: a caller recomputes it only when the view or the picture changes.
 */
export function offscreenEnds(nodes: readonly { id: Id; box: Box }[], lines: readonly { a: Id; b: Id }[], view: { x: number; y: number; width: number; height: number }, offsetX: number): EndMarker[] {
  if (view.width <= 0 || view.height <= 0) return [];
  const boxOf = new Map(nodes.map((n) => [n.id, { ...n.box, x: n.box.x + offsetX }]));
  const inView = (b: Box) => b.x < view.x + view.width && b.x + b.w > view.x && b.y < view.y + view.height && b.y + b.h > view.y;
  const out = new Map<Id, EndMarker>();
  for (const l of lines) {
    const a = boxOf.get(l.a);
    const b = boxOf.get(l.b);
    if (!a || !b || inView(a) === inView(b)) continue;
    const [id, box] = inView(a) ? [l.b, b] : [l.a, a];
    if (out.has(id)) continue;
    const over = { left: view.x - (box.x + box.w), right: box.x - (view.x + view.width), top: view.y - (box.y + box.h), bottom: box.y - (view.y + view.height) };
    const side = (Object.keys(over) as EndMarker["side"][]).reduce((p, q) => (over[q] > over[p] ? q : p));
    const across = side === "left" || side === "right" ? clamp(box.y + box.h / 2 - view.y, view.height) : clamp(box.x + box.w / 2 - view.x, view.width);
    out.set(id, { node: id, side, at: across });
  }
  return merged([...out.values()]);
}

/** Markers closer than one marker on one border never pile up: the first along the border stands for the rest (`more`). */
function merged(markers: readonly EndMarker[]): EndMarker[] {
  const out: EndMarker[] = [];
  for (const m of [...markers].sort((p, q) => byCodeUnit(p.side, q.side) || p.at - q.at)) {
    const last = out.at(-1);
    if (last?.side === m.side && m.at - last.at < 2 * markerInset) out[out.length - 1] = { ...last, more: (last.more ?? 0) + 1 };
    else out.push(m);
  }
  return out;
}

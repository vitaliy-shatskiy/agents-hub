import type { Box, Point } from "./types";

/** Open interiors: boxes that only touch do not intersect. */
export function intersects(a: Box, b: Box): boolean {
  return a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
}

export function inside(inner: Box, outer: Box): boolean {
  return inner.x >= outer.x && inner.y >= outer.y && inner.x + inner.w <= outer.x + outer.w && inner.y + inner.h <= outer.y + outer.h;
}

/** An orthogonal segment passes through the box interior (running along an edge or ending on it does not). */
export function segmentEntersBox(p: Point, q: Point, b: Box): boolean {
  const [x1, y1] = p;
  const [x2, y2] = q;
  if (y1 === y2) {
    if (!(y1 > b.y && y1 < b.y + b.h)) return false;
    const lo = Math.min(x1, x2);
    const hi = Math.max(x1, x2);
    return lo < b.x + b.w && hi > b.x;
  }
  if (x1 === x2) {
    if (!(x1 > b.x && x1 < b.x + b.w)) return false;
    const lo = Math.min(y1, y2);
    const hi = Math.max(y1, y2);
    return lo < b.y + b.h && hi > b.y;
  }
  throw new RangeError("segmentEntersBox: the segment is not orthogonal");
}

/** The shared length (> 0 only when they overlap) of two orthogonal segments on one line. */
export function collinearOverlap(p1: Point, q1: Point, p2: Point, q2: Point): number {
  const h1 = p1[1] === q1[1];
  const h2 = p2[1] === q2[1];
  const v1 = p1[0] === q1[0];
  const v2 = p2[0] === q2[0];
  if (h1 && h2 && !(v1 && v2) && p1[1] === p2[1]) {
    const lo = Math.max(Math.min(p1[0], q1[0]), Math.min(p2[0], q2[0]));
    const hi = Math.min(Math.max(p1[0], q1[0]), Math.max(p2[0], q2[0]));
    return Math.max(0, hi - lo);
  }
  if (v1 && v2 && !(h1 && h2) && p1[0] === p2[0]) {
    const lo = Math.max(Math.min(p1[1], q1[1]), Math.min(p2[1], q2[1]));
    const hi = Math.min(Math.max(p1[1], q1[1]), Math.max(p2[1], q2[1]));
    return Math.max(0, hi - lo);
  }
  return 0;
}

/** Swaps x and y, so bands reuse the column routing. */
export function transpose<T extends Box | Point>(v: T): T {
  if (Array.isArray(v)) {
    const p = v as unknown as Point;
    return [p[1], p[0]] as unknown as T;
  }
  const b = v as Box;
  return { x: b.y, y: b.x, w: b.h, h: b.w } as T;
}

/** UTF-16 code unit order: deterministic, never locale-dependent. */
export const byCodeUnit = (a: string, b: string): number => (a < b ? -1 : a > b ? 1 : 0);

/** The index of `key` in `order`, unknown keys after every known one. */
export function rankIn(order: readonly string[], key: string): number {
  const i = order.indexOf(key);
  return i < 0 ? order.length : i;
}

/** Drops repeated points and the middle point of three on one straight line. */
export function simplify(points: readonly Point[]): Point[] {
  const out: Point[] = [];
  for (const p of points) {
    const last = out[out.length - 1];
    if (last && last[0] === p[0] && last[1] === p[1]) continue;
    const prev = out[out.length - 2];
    if (prev && last && ((prev[0] === last[0] && last[0] === p[0]) || (prev[1] === last[1] && last[1] === p[1]))) out[out.length - 1] = p;
    else out.push(p);
  }
  return out;
}

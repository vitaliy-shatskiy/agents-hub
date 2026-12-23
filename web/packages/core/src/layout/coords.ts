import { gapKey, type Gap } from "./lanes";
import type { LayoutMetrics } from "./types";

export interface Size {
  nodeW: number;
  gap: number;
  margin: number;
}
export const sizeOf = (m: LayoutMetrics, compact: boolean): Size => (compact ? { nodeW: m.nodeWCompact, gap: m.gapCompact, margin: m.marginCompact } : { nodeW: m.nodeW, gap: m.gap, margin: m.margin });

/** The gap between two neighbouring present columns, whichever is inner. */
function between(gaps: Map<string, Gap>, k1: number, k2: number): Gap | undefined {
  return gaps.get(gapKey(k1, k2)) ?? gaps.get(gapKey(k2, k1));
}

function widthAt(gaps: Map<string, Gap>, columns: readonly number[], s: Size): { x: Map<number, number>; width: number; marginL: number; marginR: number } {
  const first = columns[0];
  const last = columns[columns.length - 1];
  const left = first === undefined ? undefined : gaps.get(gapKey(first, first - 1));
  const right = last === undefined ? undefined : gaps.get(gapKey(last, last + 1));
  const marginL = Math.max(s.margin, left?.margin ? left.need : 0);
  const marginR = Math.max(s.margin, right?.margin ? right.need : 0);
  const x = new Map<number, number>();
  let at = marginL;
  columns.forEach((c, i) => {
    if (i > 0) at += Math.max(s.gap, between(gaps, columns[i - 1] as number, c)?.need ?? 0);
    x.set(c, at);
    at += s.nodeW;
  });
  return { x, width: at + marginR, marginL, marginR };
}

/**
 * Gap width = max(`gap`, last lane + `entryMin`). Standard size unless only the compact one fits. Label widths play no
 * part, so nothing moves when fonts load. Sets each gap's `width`.
 */
export function placeColumns(gaps: Map<string, Gap>, columns: readonly number[], viewport: { width: number }, m: LayoutMetrics): { x: Map<number, number>; compact: boolean; width: number } {
  const standard = widthAt(gaps, columns, sizeOf(m, false));
  const small = widthAt(gaps, columns, sizeOf(m, true));
  const compact = standard.width > viewport.width && small.width <= viewport.width;
  const s = sizeOf(m, compact);
  const chosen = compact ? small : standard;
  for (const g of [...gaps.values()]) g.width = g.margin ? (g.dir < 0 ? chosen.marginL : chosen.marginR) : Math.max(s.gap, g.need);
  return { x: chosen.x, compact, width: chosen.width };
}

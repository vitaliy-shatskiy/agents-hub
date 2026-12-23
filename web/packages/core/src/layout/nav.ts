import type { GraphLayout, Id } from "./types";

/**
 * Stage 11: the nearest placed node in a direction. Candidates lie strictly in that direction by centre; score = distance
 * along + 2 x distance across (EdgeLabel README `nav`); ties by id. Centres are doubled so they stay integers.
 */
export function nearestInDirection(l: GraphLayout, from: Id, dir: "up" | "down" | "left" | "right"): Id | null {
  const start = l.nodes.find((n) => n.id === from);
  if (!start) return null;
  const c = (b: { x: number; y: number; w: number; h: number }) => [2 * b.x + b.w, 2 * b.y + b.h] as const;
  const [fx, fy] = c(start.box);
  let best: Id | null = null;
  let bestScore = 0;
  for (const n of l.nodes) {
    if (n.id === from) continue;
    const [x, y] = c(n.box);
    const dx = x - fx;
    const dy = y - fy;
    const along = dir === "right" ? dx : dir === "left" ? -dx : dir === "down" ? dy : -dy;
    if (along <= 0) continue;
    const score = along + 2 * Math.abs(dir === "left" || dir === "right" ? dy : dx);
    if (best === null || score < bestScore || (score === bestScore && n.id < best)) {
      best = n.id;
      bestScore = score;
    }
  }
  return best;
}

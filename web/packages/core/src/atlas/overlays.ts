import type { GraphLayout } from "../layout/types";
import { commitAttrs } from "./attrs";
import type { AtlasDiff } from "./diff";
import type { AtlasUrl } from "./url";
import { overlayOrigin, type AtlasNode } from "./views";

/** An overlay: commits of 30 days, or live tasks. */
export type OverlayId = "commits" | "tasks";
export type Heat = 1 | 2 | 3 | 4 | 5;

/** The heat step of a commit count: 1 for 0, 2 for 1-3, 3 for 4-9, 4 for 10-19, 5 for 20 or more. */
export function commitHeat(commits: number): Heat {
  return commits >= 20 ? 5 : commits >= 10 ? 4 : commits >= 4 ? 3 : commits >= 1 ? 2 : 1;
}

/** The overlays whose numbers exist at the URL's level: Commits at a project's Component level, Tasks at its Container level. */
export function overlaysOffered(url: Pick<AtlasUrl, "view" | "path">): readonly OverlayId[] {
  if (url.view !== "project") return [];
  const level = url.path[1];
  return level === "component" ? ["commits"] : level === "container" ? ["tasks"] : [];
}

/** The overlay drawn: the URL's, when its level offers it; Tasks never in an as-of view (live only). */
export function overlayOn(url: Pick<AtlasUrl, "view" | "path" | "overlay" | "asOf">): OverlayId | null {
  if (url.overlay === null || !overlaysOffered(url).includes(url.overlay)) return null;
  return url.overlay === "tasks" && url.asOf !== null ? null : url.overlay;
}

export interface NodeCommits {
  commits: number;
  daysAgo: number | null;
  heat: Heat;
}

/** A node's commits of the 30 days up to `at` (now or the as-of instant), from the stored dates; null when the overlay has no row for
 * it, or its row cannot be read. */
export function nodeCommits(n: AtlasNode, at: string): NodeCommits | null {
  const stored = n.byOrigin[overlayOrigin];
  if (stored === undefined) return null;
  const r = commitAttrs(stored, at);
  return r.ok ? { commits: r.value.commits30, daysAgo: r.value.daysAgo, heat: commitHeat(r.value.commits30) } : null;
}

/** Task counts per container by status; `total` counts a task once. */
export interface TaskOverlay {
  readAt: string;
  total: number;
  containers: readonly { container: string; counts: readonly { status: string; count: number }[] }[];
}

/** A container's tasks: the statuses that have tasks, and their sum; none = 0 (an empty hub, never an error). */
export function containerTasks(o: TaskOverlay | null, container: string): { total: number; counts: readonly { status: string; count: number }[] } {
  const counts = (o?.containers.find((c) => c.container === container)?.counts ?? []).filter((c) => c.count > 0);
  return { total: counts.reduce((s, c) => s + c.count, 0), counts };
}

/** Marked nodes and edges, drawn and held back; drawn + held equals the diff banner's numbers. */
export interface MarkTally {
  nodes: { marked: number; drawn: number; held: number };
  edges: { marked: number; drawn: number; held: number };
}
export function markTally(diff: AtlasDiff, layout: GraphLayout): MarkTally {
  const nodes = layout.nodes.filter((n) => n.diff !== undefined).length;
  // a drawn line carries its edges by id; a table reference is one line per column of its edge ("<edge>:<n>")
  const drawn = new Set<string>();
  for (const l of layout.lines)
    for (const id of l.ids) {
      if (diff.edgeMarks.has(id)) drawn.add(id);
      else {
        const edge = id.replace(/:\d+$/, "");
        if (diff.edgeMarks.has(edge)) drawn.add(edge);
      }
    }
  const tally = (marked: number, shown: number) => ({ marked, drawn: Math.min(shown, marked), held: Math.max(0, marked - shown) });
  return { nodes: tally(diff.nodeMarks.size, nodes), edges: tally(diff.edgeMarks.size, drawn.size) };
}

/** The generations before and after `asOf`; from now, one step back is the generation before the newest. */
export function generationSteps(ats: readonly string[], asOf: string | null): { before: string[]; after: string[] } {
  const known = [...new Set(ats)].map((at) => ({ at, ms: Date.parse(at) })).filter((x) => !Number.isNaN(x.ms));
  const newest = known.reduce<number | null>((m, x) => (m === null || x.ms > m ? x.ms : m), null);
  const past = known.filter((x) => x.ms !== newest).sort((a, b) => b.ms - a.ms);
  if (asOf === null) return { before: past.map((x) => x.at), after: [] };
  const at = Date.parse(asOf);
  // an instant after the newest generation steps back to it: the picture of that push
  const before = known.filter((x) => x.ms < at).sort((a, b) => b.ms - a.ms);
  return {
    before: before.map((x) => x.at),
    after: past
      .filter((x) => x.ms > at)
      .reverse()
      .map((x) => x.at),
  };
}

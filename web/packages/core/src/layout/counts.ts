import { byCodeUnit } from "./geometry";
import type { Counts, GraphLayoutInput, Id, Line } from "./types";

/** Node counts: `total` = `drawn` + `piled` + `stacked`. */
export function nodeCounts(input: { nodes: readonly { id: Id; type: string }[] }, c: { owner: { get: (id: Id) => Id | undefined }; piles: number }): Counts["nodes"] {
  let drawn = 0;
  let piled = 0;
  let stacked = 0;
  for (const n of input.nodes) {
    const o = c.owner.get(n.id);
    if (o === n.id) drawn++;
    else if (o !== undefined && (o.startsWith("pile:") || o.startsWith("more:"))) piled++;
    else stacked++;
  }
  const types = input.nodes.map((n) => n.type).sort(byCodeUnit);
  const byType: Record<string, number> = {};
  for (const t of types) byType[t] = (byType[t] ?? 0) + 1;
  return { total: input.nodes.length, drawn, piled, stacked, piles: c.piles, byType };
}

/** Each edge counts in the first matching bucket: inside > offPath > quiet > jump > cap > aggregated > drawn. */
export function edgeCounts(
  input: Pick<GraphLayoutInput, "edges">,
  c: { placed: { get: (id: Id) => { kind: string } | undefined } },
  lines: readonly Line[],
  jumps: readonly Line[],
  inside: readonly Id[],
  offPath: readonly Id[],
): Counts["edges"] {
  const kind = (id: Id) => c.placed.get(id)?.kind;
  let drawn = 0;
  let aggregated = 0;
  let cap = 0;
  let base = 0;
  let jump = 0;
  let quiet = 0;
  for (const l of jumps) {
    if (l.quiet) quiet += l.ids.length;
    else jump += l.ids.length;
  }
  for (const l of lines) {
    if (l.quiet) quiet += l.ids.length;
    else if (l.capped) cap += l.ids.length;
    else if (kind(l.a) !== "node" || kind(l.b) !== "node") aggregated += l.ids.length;
    else drawn += l.ids.length;
    if (!l.capped && !l.quiet) base++;
  }
  return { total: input.edges.length, lines: base, drawn, aggregated, held: { jump, inside: inside.length, cap, offPath: offPath.length, quiet } };
}

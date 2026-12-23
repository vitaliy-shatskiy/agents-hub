/** One summed label per trunk: exports `trunksOf` and `trunkPlates`. */
import { byCodeUnit } from "../layout/geometry";
import { plateText, type BandLayoutInput } from "../layout/bands";
import { frameEnd } from "../layout/bandsEnds";
import type { Box, GraphLayout, Id, Line, PlateOf } from "../layout/types";
import { t } from "../i18n/t";

/** A trunk: the base picture's aggregated lines whose label zones end on one face of one end (a frame, a stack or a node). */
export interface Trunk {
  key: string;
  lines: readonly Line[];
}

const dist = (p: readonly [number, number], b: Box) => Math.hypot(Math.max(b.x - p[0], 0, p[0] - (b.x + b.w)), Math.max(b.y - p[1], 0, p[1] - (b.y + b.h)));

/** Each line that may carry a label belongs to the end its zone runs into, on that face; line order is `l.lines`. */
export function trunksOf(l: GraphLayout, plain: (id: Id) => boolean): Trunk[] {
  const boxOf = new Map<Id, Box>(l.nodes.map((n) => [n.id, n.box]));
  for (const g of l.groups) boxOf.set(frameEnd(g.id), g.box);
  const out = new Map<string, Line[]>();
  for (const x of l.lines) {
    if (x.zone === null || x.capped || x.quiet === true || x.kind === "jump" || (plain(x.a) && plain(x.b))) continue;
    const to = x.zone.to;
    const ends = [x.a, x.b].flatMap((id) => {
      const box = boxOf.get(id);
      return box ? [{ id, box }] : [];
    });
    const end = ends.sort((p, q) => dist(to, p.box) - dist(to, q.box))[0];
    if (end === undefined) continue;
    const mx = (x.zone.from[0] + to[0]) / 2;
    const my = (x.zone.from[1] + to[1]) / 2;
    const b = end.box;
    const side = my < b.y ? "top" : my > b.y + b.h ? "bottom" : mx < b.x ? "left" : "right";
    const key = `${end.id}@${side}`;
    out.set(key, [...(out.get(key) ?? []), x]);
  }
  return [...out].map(([key, lines]) => ({ key, lines }));
}

/**
 * A trunk of several lines prints one label on its line with the most edges (the summed count, the tooltip listing
 * each); the others are `carried`.
 */
export function trunkPlates(l: GraphLayout, input: Pick<BandLayoutInput, "nodes" | "groups">, plate: PlateOf): { plate: PlateOf; carried: ReadonlyMap<Id, Id> } {
  const ids = new Set(input.nodes.map((n) => n.id));
  const plain = (id: Id) => ids.has(id);
  const names = new Map<Id, string>([...input.nodes.map((n): [Id, string] => [n.id, n.name]), ...input.groups.map((g): [Id, string] => [frameEnd(g.id), g.title])]);
  const carried = new Map<Id, Id>();
  const summed = new Map<Id, { text: string; width: number; tip: string }>();
  for (const trunk of trunksOf(l, plain)) {
    if (trunk.lines.length < 2) continue;
    const rep = [...trunk.lines].sort((p, q) => q.ids.length - p.ids.length || byCodeUnit(p.id, q.id))[0] as Line;
    const all = [...new Set(trunk.lines.flatMap((x) => x.ids))];
    const type = trunk.lines.every((x) => x.type === rep.type) ? rep.type : "mixed";
    const own = plate({ ...rep, type, ids: all });
    const end = trunk.key.slice(0, trunk.key.lastIndexOf("@"));
    const parts = trunk.lines.map((x) => {
      const far = x.a === end ? x.b : x.a;
      return t("atlasMaps.trunk.part", { plate: plateText(x, plain), end: names.get(far) ?? far });
    });
    summed.set(rep.id, { ...own, tip: t("atlasMaps.trunk.tip", { total: own.text, parts: parts.join(", ") }) });
    for (const x of trunk.lines) if (x.id !== rep.id) carried.set(x.id, rep.id);
  }
  return { plate: (x) => summed.get(x.id) ?? plate(x), carried };
}

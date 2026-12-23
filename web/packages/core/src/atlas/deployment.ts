import { deployAttrs } from "./attrs";
import { columnMetrics, bandCanvas, type AtlasCanvas, type CanvasContext, type CanvasGroup } from "./canvas";
import { kindTitle } from "./landscape";
import type { ViewUrl } from "./url";
import type { AtlasNode, AtlasSet } from "./views";

export type DeployCategory = "mismatch" | "observed-only" | "declared-only";
/** A fact's category: mismatch, observed only or declared only; null when both sides agree or nothing is derived. */
export function deployCategory(n: AtlasNode): DeployCategory | null {
  const r = deployAttrs(n.attrs);
  if (!r.ok) return null;
  switch (r.value.state) {
    case "mismatch":
      return "mismatch";
    case "observed":
      return "observed-only";
    case "declared":
    case "not observed":
      return "declared-only";
    default:
      return null;
  }
}
const columns: readonly (readonly string[])[] = [
  ["service", "account"],
  ["endpoint", "directory", "registry-key", "file"],
];
const chipIds: readonly DeployCategory[] = ["mismatch", "observed-only", "declared-only"];

/**
 * Service and accounts left, resources right; access lines are drawn only for the selection; `only=` narrows to a
 * category and keeps its count.
 */
export function deriveDeployment(set: AtlasSet, url: ViewUrl, ctx: CanvasContext): AtlasCanvas {
  const src = ctx.diff?.union ?? set;
  const kinds = columns.flat();
  const groups: CanvasGroup[] = columns.flatMap((ks, band) => ks.map((k) => ({ id: `kind:${k}`, band, title: kindTitle(k), type: k })));
  groups.push({ id: "kind:other", band: 1, title: kindTitle("other") });
  const category = new Map(src.nodes.map((n) => [n.ref, deployCategory(n)]));
  const only = (chipIds as readonly string[]).includes(url.only ?? "") ? (url.only as DeployCategory) : null;
  const countOf = (c: DeployCategory, nodes: readonly AtlasNode[]) => nodes.filter((n) => category.get(n.ref) === c).length;
  return bandCanvas({
    view: "deployment",
    set,
    url,
    ctx,
    axis: "columns",
    kindOrder: kinds,
    groups,
    groupOf: (n) => (kinds.includes(n.kind) ? `kind:${n.kind}` : "kind:other"),
    keep: (n) => only === null || category.get(n.ref) === only,
    planned: (n) => n.planned || category.get(n.ref) === "declared-only",
    quiet: (e) => e.attrs.access !== undefined,
    notes: (n) => {
      const r = deployAttrs(n.attrs);
      const access = r.ok && r.value.access !== null ? { access: r.value.access } : {};
      const tag = category.get(n.ref) === "observed-only" ? { tag: { key: "atlas.deploy.observedOnly" as const, args: {} } } : {};
      // the category is its own note, so a mismatch shows without an access list
      const c = category.get(n.ref) ?? null;
      const deploy = c !== null ? { deploy: c } : {};
      return Object.keys(access).length + Object.keys(tag).length + Object.keys(deploy).length > 0 ? { ...access, ...tag, ...deploy } : null;
    },
    chips: chipIds.map((id) => ({ id, label: { key: `atlas.chip.${id}` as const, args: {} }, count: countOf(id, src.nodes), on: only === id })),
    extra: (inView) => ({ mismatches: countOf("mismatch", inView), observedOnly: countOf("observed-only", inView), declaredOnly: countOf("declared-only", inView) }),
    widths: "fit",
    // paths need room: 368 px, 304 before the canvas scrolls sideways
    metrics: { ...columnMetrics(52, [368, 304], 8), widthMin: 304 },
  });
}

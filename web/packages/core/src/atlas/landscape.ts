import { en } from "../i18n/en";
import { t } from "../i18n/t";
import { bandCanvas, mapMetrics, type AtlasCanvas, type CanvasContext, type CanvasGroup } from "./canvas";
import type { AtlasKey } from "./plural";
import type { ViewUrl } from "./url";
import type { AtlasSet } from "./views";

/**
 * One group per harness kind in three fixed bands. Kinds outside them are left off; the inspector still lists them as
 * connections.
 */
export const landscapeBands: readonly (readonly string[])[] = [
  ["account", "repo", "claude-md", "rule"],
  ["agent", "skill", "command", "hook"],
  ["model", "mcp-server", "service", "config", "script"],
];
const kindOrder = landscapeBands.flat();

/** A kind's group title (the kind's plural name), "Other" for a kind the catalogue does not name. */
export const kindTitle = (kind: string): string => {
  const key = `atlas.kind.${kind}`;
  return t((Object.prototype.hasOwnProperty.call(en, key) ? key : "atlas.kind.other") as AtlasKey);
};
/** A group per kind, Far by default, flagged first (a source changed after the generation, D169). */
export function deriveLandscape(set: AtlasSet, url: ViewUrl, ctx: CanvasContext): AtlasCanvas {
  const groups: CanvasGroup[] = landscapeBands.flatMap((kinds, band) => kinds.map((k) => ({ id: `kind:${k}`, band, title: k === "repo" ? t("atlas.landscape.projects") : kindTitle(k), type: k })));
  return bandCanvas({
    view: "landscape",
    set,
    url,
    ctx,
    axis: "rows",
    wrap: "level",
    metrics: mapMetrics(168, url.zoom === "far"),
    kindOrder,
    groups,
    keep: (n) => kindOrder.includes(n.kind),
    groupOf: (n) => `kind:${n.kind}`,
    flag: (n) => (n.sourceChanged !== null ? 1 : 0),
    notes: (n) => (n.sourceChanged !== null ? { flagIcon: "time" } : null),
  });
}

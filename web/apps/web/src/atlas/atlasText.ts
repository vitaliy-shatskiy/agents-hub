import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import type { en } from "@agentshub/core/i18n/en";
import { pl } from "@agentshub/core/atlas/plural";
import type { AtlasUnit } from "@agentshub/core/atlas/units";
import { atlasViews, type AtlasViewId, type AtlasViewInfo } from "@agentshub/core/atlas/views";

export const grouped = (n: number) => String(n).replace(/\B(?=(\d{3})+(?!\d))/g, ",");

export const plural = (base: string, n: number) => `${base}.${n === 1 ? "one" : "other"}` as keyof typeof en;

export const viewInfo = (v: AtlasViewId): AtlasViewInfo => atlasViews.find((x) => x.id === v) as AtlasViewInfo;

export const viewTitle = (v: AtlasViewId) => t(viewInfo(v).titleKey);

/** A capped set says "2,000+" on every count: the cut set is a lower bound. */
export function unitsText(units: readonly AtlasUnit[], capped: boolean): string {
  return units
    .map((u) => {
      const count = capped ? t("atlasFrame.capped", { count: grouped(u.count) }) : grouped(u.count);
      // A capped count is never singular.
      return t(pl(`atlas.unit.${u.unit}`, capped ? 2 : u.count), { count });
    })
    .join(t("atlas.footer.join"));
}

export const when = (iso: string | null) => (iso ? formatDateTime(new Date(iso)) : null);

export const staleReason = (stale: string | null) => (stale === "source-changed" ? t("atlasFrame.stale.source") : stale === "age" ? t("atlasFrame.stale.age") : undefined);

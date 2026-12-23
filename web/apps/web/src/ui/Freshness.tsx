import { t } from "@agentshub/core/i18n/t";
import { cx, Icon } from "./ui";
import type { IconName } from "@agentshub/core/icons";

export type FreshnessState = "fresh" | "check" | "retired";

const icon: Record<FreshnessState, IconName> = { fresh: "checkmark", check: "time", retired: "remove" };

/** Colour, icon and word, always together. The red `stale` chip is for caches, not facts, so it is not offered
 * here. */
export function Freshness({ state, quiet, title, children }: { state: FreshnessState; quiet?: boolean; title?: string; children?: string }) {
  return (
    <span className={cx("ah-chip", `ah-chip--fresh-${state}`, quiet && "ah-chip--quiet")} title={title}>
      <Icon name={icon[state]} size={12} />
      <span>{children ? t("facts.freshness.aged", { state: t(`facts.freshness.${state}`), age: children }) : t(`facts.freshness.${state}`)}</span>
    </span>
  );
}

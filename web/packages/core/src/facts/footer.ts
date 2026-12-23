import { t } from "../i18n/t";
import type { FactGroup } from "./vocab";

/**
 * "6 of 6 facts · 4 organisation · ...": the own group is the "of N", other groups are named apart; an empty own group
 * leads with the other rows' count. `shown` is clamped to the own count.
 */
export function factsFooter(o: { shown: number; byGroup: Partial<Record<FactGroup, number>>; scope: string; more: boolean; orgName?: string }): string {
  const total = Math.max(0, o.byGroup.own ?? 0);
  const shown = Math.max(0, Math.min(o.shown, total));
  const named: [FactGroup, Parameters<typeof t>[0]][] = [
    ["organisation", "facts.footer.organisation"],
    ["personal", "facts.footer.personal"],
    ["everywhere", "facts.footer.everywhere"],
  ];
  const counted = named.flatMap(([group, key]) => ((o.byGroup[group] ?? 0) > 0 ? [{ n: o.byGroup[group] ?? 0, key }] : []));
  const others = counted.map(({ n, key }) => t(key, { n }));
  // no own fact but other rows: lead with the count the table holds, not "0 of 0"
  const lead = total === 0 && counted.length > 0 ? t("facts.footer.all", { n: counted.reduce((sum, c) => sum + c.n, 0) }) : t("facts.footer.count", { shown, total });
  const parts = [lead, ...others];
  parts.push(o.scope);
  if (o.more) parts.push(t("facts.footer.more"));
  return parts.join(t("facts.footer.join"));
}

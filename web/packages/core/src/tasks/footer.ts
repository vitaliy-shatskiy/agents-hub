import { t } from "../i18n/t";

/** "100 of 412 · Project · 3 filters, 41 hidden". `shown` is clamped to `total`; `hidden` is null when unknown. */
export function footerText(o: { shown: number; total: number; scope: string; more: boolean; filters?: number; hidden?: number | null }): string {
  const total = Math.max(0, o.total);
  const shown = Math.max(0, Math.min(o.shown, total));
  const n = o.filters ?? 0;
  const hidden = o.hidden ?? 0;
  const filters = n === 0 ? null : hidden > 0 ? t("tasksList.footer.filtersHidden", { n, hidden }) : t("tasksList.footer.filters", { n });
  const scope = filters === null ? o.scope : t("tasksList.footer.scopeFilters", { scope: o.scope, filters });
  return t(o.more ? "tasksCore.footerMore" : "tasksCore.footer", { count: t("list.count", { shown, total }), scope });
}

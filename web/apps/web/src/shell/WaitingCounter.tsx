import { t } from "@agentshub/core/i18n/t";
import type { OrgScope } from "@agentshub/core/tasks/filter";
import { store } from "../state";
import { Badge } from "../ui/Chip";
import { Icon } from "../ui/ui";

/** The Tasks screen writes it from the same answer as the tree's counts; elsewhere the toolbar reads it. */
export const waitingNow = store<{ scope: string; count: number } | null>(null);

export const scopeKey = (s: { projects: string[] | null; org: OrgScope }) => `${(s.projects ?? []).join(",")}|${s.org}`;

/** So the toolbar counter and the island's count come from the same answer. */
export function publishWaiting(scope: { projects: string[] | null; org: OrgScope }, totalCount: number): void {
  waitingNow.set({ scope: scopeKey(scope), count: totalCount });
}

export function WaitingCounter(p: { count: number; onOpen: () => void }) {
  if (p.count <= 0) return null;
  const label = p.count === 1 ? t("shell.waiting.one") : t("shell.waiting.label", { n: p.count });
  return (
    <button type="button" className="ah-btn ah-btn--ghost" aria-label={label} title={label} onClick={p.onOpen} data-toolbar="waiting">
      <Icon name="user-hourglass" />
      <Badge>{p.count}</Badge>
    </button>
  );
}

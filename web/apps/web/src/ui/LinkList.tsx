import { t } from "@agentshub/core/i18n/t";
import type { DisplayStatus } from "@agentshub/core/tasks/vocab";
import { Icon } from "./ui";
import { Button } from "./Button";
import { Badge, Chip } from "./Chip";
import { ProjectBadge } from "./ProjectBadge";
import { TaskStatus } from "./TaskStatus";

export interface LinkRow {
  id: number;
  type: string;
  outgoing: boolean;
  readiness: boolean;
  code: string;
  title: string;
  status: DisplayStatus;
  color: number | null;
  work: boolean;
  /** What the status became since, in the as-of view. */
  statusNote?: string;
}

const readinessOrder = ["blocks", "parent-child", "waits-for", "conditional-blocks"];

interface Group {
  type: string;
  readiness: boolean;
  links: LinkRow[];
}

function groupsOf(links: LinkRow[]): Group[] {
  const byType = new Map<string, Group>();
  for (const l of links) {
    const g = byType.get(l.type) ?? { type: l.type, readiness: false, links: [] };
    g.readiness ||= l.readiness;
    g.links.push(l);
    byType.set(l.type, g);
  }
  const rank = (g: Group) => (g.readiness ? (readinessOrder.indexOf(g.type) >= 0 ? readinessOrder.indexOf(g.type) : readinessOrder.length) : readinessOrder.length + 1);
  return [...byType.values()].sort((a, b) => rank(a) - rank(b) || a.type.localeCompare(b.type));
}

/** A row is a link, not a selection: one click opens. `total` above the rows shown adds a cap line. */
export function LinkList({ links, total, onOpen, onRemove, readOnly }: { links: LinkRow[]; total: number; onOpen: (code: string) => void; onRemove?: (id: number) => void; readOnly?: boolean }) {
  if (links.length === 0) return <div className="ah-links ah-secondary">{t("uiRecord.links.none")}</div>;
  const removable = !!onRemove && !readOnly;
  return (
    <div className="ah-links">
      {groupsOf(links).map((g) => (
        <section key={g.type} className="ah-links__group" aria-label={t("uiRecord.links.group", { type: g.type })} data-readiness={g.readiness || undefined}>
          <h4 className="ah-rule-title">
            <span className="ah-mono">{g.type}</span>
            {g.readiness && (
              <Chip icon="lock" title={t("uiRecord.links.readinessTip")}>
                {t("uiRecord.links.readiness")}
              </Chip>
            )}
            <Badge>{g.links.length}</Badge>
          </h4>
          {g.links.map((l) => {
            const dir = l.outgoing ? t("uiRecord.links.outgoing") : t("uiRecord.links.incoming");
            const row = (
              <button
                type="button"
                className="ah-links__row"
                // min-width 0: the row shrinks, so the title cuts and the status stays in view.
                style={removable ? { width: "auto", flex: 1, minWidth: 0, margin: 0 } : undefined}
                title={t("uiRecord.links.rowTip", { direction: dir, code: l.code, title: l.title })}
                onClick={() => onOpen(l.code)}
              >
                <Icon name={l.outgoing ? "arrow-right" : "arrow-left"} size={12} label={dir} />
                <ProjectBadge color={l.color} code={l.code} work={l.work} />
                <span className="ah-links__title">{l.title}</span>
                <TaskStatus status={l.status} compact />
                {l.statusNote && <span className="ah-links__end">{l.statusNote}</span>}
              </button>
            );
            if (!removable)
              return (
                <div key={l.id} className="contents">
                  {row}
                </div>
              );
            return (
              <div key={l.id} style={{ display: "flex", alignItems: "center" }}>
                {row}
                <Button small variant="ghost" iconOnly icon="close" label={t("uiRecord.links.remove", { code: l.code })} onClick={() => onRemove(l.id)} />
              </div>
            );
          })}
        </section>
      ))}
      {total > links.length && <div className="ah-secondary">{t("uiRecord.links.cap", { shown: links.length, total })}</div>}
    </div>
  );
}

import { t } from "@agentshub/core/i18n/t";
import { formatDateTime } from "@agentshub/core/format/dates";
import { cx, Icon, type Tone } from "../ui/ui";
import { HubDetails } from "./HubStatusPopover";
import type { HubStatus } from "./ShellData";
import type { IconName } from "@agentshub/core/icons";

interface Item {
  id: string;
  label: string;
  tone?: Exclude<Tone, "neutral">;
  icon?: IconName;
  title?: string;
}

const day = 24 * 3_600_000;

export function statusItems(status: HubStatus | null, reachable: boolean, now: Date): { left: Item[]; healthy: Item[] } {
  const left: Item[] = [];
  const right: Item[] = [];
  if (!reachable) left.push({ id: "disconnected", label: t("status.disconnected"), tone: "error", icon: "exception" });
  if (status) {
    const { backup, queue } = status;
    const at = backup.lastVerifiedAt ? new Date(backup.lastVerifiedAt) : null;
    if (at && backup.ok && now.getTime() - at.getTime() <= day) right.push({ id: "backup", label: t("status.backup", { at: formatDateTime(at) }), icon: "checkmark" });
    else
      left.push({
        id: "backup",
        label: at ? t("status.backupOverdue") : t("status.noBackup"),
        tone: "warning",
        icon: "warning",
        title: backup.error ?? (at ? t("status.backup", { at: formatDateTime(at) }) : undefined),
      });
    if (queue.waiting > 0) left.push({ id: "queued", label: queue.waiting === 1 ? t("status.queuedOne") : t("status.queued", { n: queue.waiting }), tone: "info", icon: "hourglass" });
    if (queue.rejected > 0) left.push({ id: "rejected", label: queue.rejected === 1 ? t("status.rejectedOne") : t("status.rejected", { n: queue.rejected }), tone: "warning", icon: "warning" });
  }
  return { left, healthy: right };
}

function Entry({ item }: { item: Item }) {
  return (
    <span className={cx("ah-statusbar__item", item.tone && `ah-statusbar__item--${item.tone}`)} data-status={item.id} title={item.title}>
      {item.icon && <Icon name={item.icon} size={12} />}
      {item.label}
    </span>
  );
}

export function StatusBar({ status, reachable, now }: { status: HubStatus | null; reachable: boolean; now: Date }) {
  const { left, healthy } = statusItems(status, reachable, now);
  const right: Item[] = [];
  return (
    <footer className="ah-statusbar">
      <div className="ah-statusbar__group">
        {left.map((i) => (
          <Entry key={i.id} item={i} />
        ))}
        {healthy.map((i) => (
          <HubDetails key={i.id} status={status} placement="top start" className="ah-statusbar__item" data={{ "data-status": i.id }}>
            {i.icon && <Icon name={i.icon} size={12} />}
            <span>{i.label}</span>
          </HubDetails>
        ))}
      </div>
      <div className="ah-statusbar__group ah-statusbar__group--right">
        {right.map((i) => (
          <Entry key={i.id} item={i} />
        ))}
      </div>
    </footer>
  );
}

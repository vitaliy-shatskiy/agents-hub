import type { ReactNode } from "react";
import { Button, Dialog, DialogTrigger, Popover } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { formatDateTime } from "@agentshub/core/format/dates";
import type { IconName } from "@agentshub/core/icons";
import { cx, Icon, type Tone } from "../ui/ui";
import type { HubStatus } from "./ShellData";

export function HubDetails({
  status,
  className,
  placement,
  label,
  data,
  children,
}: {
  status: HubStatus | null;
  className: string;
  placement: "bottom end" | "top start";
  label?: string;
  data?: Readonly<Record<`data-${string}`, string>>;
  children: ReactNode;
}) {
  return (
    <DialogTrigger>
      <Button className={className} aria-label={label} aria-haspopup="dialog" {...data}>
        {children}
      </Button>
      <Popover className="ah-overlay" placement={placement} offset={6}>
        <Dialog className="ah-popover" aria-label={t("hub.title")}>
          <div className="ah-popover__title">
            <Icon name="services" />
            <span>{t("hub.title")}</span>
          </div>
          {status && (
            <div className="ah-popover__body">
              <dl>
                <dt>{t("hub.version")}</dt>
                <dd className="ah-mono">{status.version}</dd>
                <dt>{t("hub.backup")}</dt>
                <dd>{status.backup.lastVerifiedAt ? <span className="ah-mono">{formatDateTime(new Date(status.backup.lastVerifiedAt))}</span> : t("hub.none")}</dd>
                <dt>{t("hub.queued")}</dt>
                <dd className="ah-mono">{status.queue.waiting}</dd>
                <dt>{t("hub.rejected")}</dt>
                <dd className="ah-mono">{status.queue.rejected}</dd>
                <dt>{t("hub.workers")}</dt>
                <dd>{status.workers.length === 0 ? t("hub.none") : status.workers.map((w) => t("hub.worker", { name: w.name, state: w.awake ? t("hub.awake") : t("hub.asleep") })).join(", ")}</dd>
              </dl>
              {status.backup.error && <p className="ah-popover__note">{status.backup.error}</p>}
            </div>
          )}
        </Dialog>
      </Popover>
    </DialogTrigger>
  );
}

export function HubStatusPopover({ status, problem }: { status: HubStatus | null; problem: { label: string; tone?: Exclude<Tone, "neutral">; icon?: IconName } | null }) {
  if (!problem) return null;
  return (
    <HubDetails status={status} placement="bottom end" className={cx("ah-chip ah-chip--btn", problem.tone && `ah-chip--${problem.tone}`)} data={{ "data-toolbar": "hub" }}>
      <Icon name={problem.icon ?? "warning"} size={12} />
      <span>{problem.label}</span>
    </HubDetails>
  );
}

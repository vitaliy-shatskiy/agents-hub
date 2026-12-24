import { Button, Dialog, DialogTrigger, Popover } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { formatDateTime, formatLeft, formatTime } from "@agentshub/core/format/dates";
import { Icon } from "../ui/ui";
import type { HubStatus } from "./ShellData";

/** One item per mode (D124); only Eco is reported so far. */
export function EcoItem({ eco, now }: { eco: HubStatus["eco"]; now: Date }) {
  if (!eco) return null;
  const until = eco.until ? new Date(eco.until) : null;
  const label = until ? t("eco.label", { time: formatTime(until) }) : t("eco.labelOn");
  const countdown = until ? t("eco.countdown", { time: formatTime(until), left: formatLeft(until.getTime() - now.getTime()) }) : t("eco.countdownOpen");
  return (
    <span className="ah-tip ah-tip--bottom ah-tip--end">
      <DialogTrigger>
        <Button className="ah-chip ah-chip--btn ah-mode ah-chip--info" aria-label={t("a11y.withDetail", { label, detail: countdown })} aria-haspopup="dialog">
          <Icon name="leaf" size={12} />
          <span>{label}</span>
        </Button>
        <Popover className="ah-overlay" placement="bottom end" offset={6}>
          <Dialog className="ah-popover" aria-labelledby="eco-title">
            <div className="ah-popover__title">
              <Icon name="leaf" />
              <span id="eco-title">{t("eco.title")}</span>
            </div>
            <div className="ah-popover__body">
              <p>{t("eco.restricts")}</p>
              <dl>
                <dt>{t("eco.ends")}</dt>
                <dd>
                  {until ? (
                    <>
                      <span className="ah-mono">{formatDateTime(until)}</span> {t("eco.in", { left: formatLeft(until.getTime() - now.getTime()) })}
                    </>
                  ) : (
                    t("eco.untilChange")
                  )}
                </dd>
                {eco.since && (
                  <>
                    <dt>{t("eco.started")}</dt>
                    <dd className="ah-mono">{formatDateTime(new Date(eco.since))}</dd>
                  </>
                )}
              </dl>
              <p className="ah-popover__note">{t("eco.note")}</p>
            </div>
          </Dialog>
        </Popover>
      </DialogTrigger>
      <span className="ah-tooltip" role="tooltip">
        <span>{countdown}</span>
      </span>
    </span>
  );
}

import { Button, Dialog, DialogTrigger, Popover } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { formatDateTime, formatLeft, formatTime } from "@agentshub/core/format/dates";
import { Icon } from "../ui/ui";

/** Every field is null for a link minted before the hub kept them. */
export type ReadOnlyLink = { agent: string | null | undefined; agentSession: string | null | undefined; linkMadeAt: string | null | undefined; linkMadeBy: string | null | undefined };

/** No link known: only the viewer's name and the end show. */
export const noLink: ReadOnlyLink = { agent: null, agentSession: null, linkMadeAt: null, linkMadeBy: null };

function agentRow(name: string, link: ReadOnlyLink): string {
  const agent = link.agent ?? name;
  return link.agentSession ? t("shell.readOnly.agentSession", { agent, session: link.agentSession.slice(0, 8) }) : agent;
}

export function ReadOnlyItem({ until, ended, agent, now, link }: { until: Date; ended: boolean; agent: string; now: Date; link: ReadOnlyLink }) {
  const time = formatTime(until);
  const made = link.linkMadeAt ? new Date(link.linkMadeAt) : null;
  const by = !link.linkMadeBy ? "" : link.linkMadeBy === "owner" ? t("shell.readOnly.madeByOwner") : t("shell.readOnly.madeBy", { who: link.linkMadeBy });
  const label = ended ? t("shell.readOnly.ended") : t("shell.readOnly.label", { time });
  const left = formatLeft(until.getTime() - now.getTime());
  const countdown = ended ? t("shell.readOnly.endedAt", { time }) : t("shell.readOnly.countdown", { time, left });
  return (
    <span className="ah-tip ah-tip--bottom ah-tip--end">
      <DialogTrigger>
        <Button className="ah-chip ah-chip--btn ah-mode ah-chip--info" aria-label={t("a11y.withDetail", { label, detail: countdown })} aria-haspopup="dialog" data-toolbar="read-only">
          <Icon name="eye" size={12} />
          <span>{label}</span>
        </Button>
        <Popover className="ah-overlay" placement="bottom end" offset={6}>
          <Dialog className="ah-popover" aria-label={t("shell.readOnly.title")}>
            <div className="ah-popover__title">
              <Icon name="eye" />
              <span>{t("shell.readOnly.title")}</span>
            </div>
            <div className="ah-popover__body">
              <p>{t("shell.readOnly.what")}</p>
              <dl>
                <dt>{t("shell.readOnly.agent")}</dt>
                <dd>{agentRow(agent, link)}</dd>
                {made && (
                  <>
                    <dt>{t("shell.readOnly.made")}</dt>
                    <dd>
                      <span className="ah-mono">{formatDateTime(made)}</span>
                      {by}
                    </dd>
                  </>
                )}
                <dt>{t("shell.readOnly.ends")}</dt>
                <dd>
                  <span className="ah-mono">{formatDateTime(until)}</span>
                  {ended ? t("shell.readOnly.endsEnded") : t("shell.readOnly.endsIn", { left })}
                </dd>
              </dl>
              <p className="ah-popover__note">{t("shell.readOnly.note")}</p>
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

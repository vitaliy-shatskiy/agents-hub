import { t } from "@agentshub/core/i18n/t";
import { cx, Icon } from "./ui";

export function WorkMarker({ className }: { className?: string }) {
  return (
    <span className={cx("ah-chip ah-work", className)} title={t("uiList.workTitle")}>
      <Icon name="briefcase" size={12} />
      <span>{t("uiList.work")}</span>
    </span>
  );
}

export interface ProjectBadgeProps {
  color: number | null;
  code?: string;
  name?: string;
  short?: boolean;
  work?: boolean;
  /** An unconfirmed project has no colour slot: a hollow square, the word "unconfirmed" and no tint. */
  unconfirmed?: boolean;
  by?: string;
  className?: string;
}

export function ProjectBadge({ color, code, name, short, work, unconfirmed, by, className }: ProjectBadgeProps) {
  const slot = color === null || unconfirmed ? null : Math.max(1, Math.min(8, Math.round(color)));
  const shortForm = short && code;
  const title = unconfirmed ? t(by ? "uiList.unconfirmedTitleBy" : "uiList.unconfirmedTitle", { name: name ?? code ?? "", by: by ?? "" }) : code && name && short ? name : undefined;
  return (
    <span className={cx("ah-project", unconfirmed && "ah-project--unconfirmed", className)} title={title}>
      <span className={cx("ah-swatch", unconfirmed && "ah-swatch--none", slot !== null && `ah-project-${slot}`)} aria-hidden="true" />
      {code && <span className="ah-project__code ah-mono">{code}</span>}
      {name && !shortForm && <span className="ah-project__name">{name}</span>}
      {unconfirmed && !shortForm && (
        <span className="ah-chip ah-project__state">
          <span>{t("uiList.unconfirmed")}</span>
        </span>
      )}
      {unconfirmed && shortForm && <span className="ah-visually-hidden">{`, ${t("uiList.unconfirmed")}`}</span>}
      {work && <WorkMarker />}
    </span>
  );
}

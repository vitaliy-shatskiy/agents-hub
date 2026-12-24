import { t } from "@agentshub/core/i18n/t";
import { Icon, cx } from "../ui";
import type { IconName } from "@agentshub/core/icons";

export interface ZoomLevelItem {
  id: string;
  label: string;
  title?: string;
}

export interface ZoomControlsProps {
  levels: readonly ZoomLevelItem[];
  level: string;
  onLevel: (id: string) => void;
  onFit?: () => void;
  column?: boolean;
  minimap?: { on: boolean; onToggle: () => void };
}

/** The steps are named levels of detail, not percentages: nothing is scaled. The screen binds the keys and leaves
 * Ctrl with `+`, `-`, `0` to the browser. */
export function ZoomControls({ levels, level, onLevel, onFit, column, minimap }: ZoomControlsProps) {
  // An unknown `level` reads as the first one, so the control never throws.
  const at = Math.max(
    0,
    levels.findIndex((l) => l.id === level),
  );
  const here = levels[at];
  const out = levels[at - 1];
  const next = levels[at + 1];
  const button = (icon: IconName, label: string, onClick: () => void, disabled?: boolean) => (
    <button type="button" className="ah-zoom__btn" aria-label={label} title={label} onClick={onClick} disabled={disabled}>
      <Icon name={icon} />
    </button>
  );
  return (
    <div className={cx("ah-zoom", column && "ah-zoom--column")} role="group" aria-label={t("diagram.zoom.group")}>
      {button("remove", out ? t("diagram.zoom.outTo", { level: out.label }) : t("diagram.zoom.out"), () => out && onLevel(out.id), !out)}
      <span className="ah-zoom__btn ah-zoom__value ah-zoom__level" role="status" title={here?.title}>
        {here?.label}
      </span>
      {button("add", next ? t("diagram.zoom.inTo", { level: next.label }) : t("diagram.zoom.in"), () => next && onLevel(next.id), !next)}
      {onFit && button("fullscreen", t("diagram.zoom.fit"), onFit)}
      {minimap && (
        <button
          type="button"
          className="ah-zoom__btn"
          aria-pressed={minimap.on}
          aria-label={t(minimap.on ? "diagram.zoom.minimapHide" : "diagram.zoom.minimapShow")}
          title={t(minimap.on ? "diagram.zoom.minimapHide" : "diagram.zoom.minimapShow")}
          data-minimap-toggle=""
          onClick={minimap.onToggle}
        >
          <Icon name={minimap.on ? "eye-crossed" : "eye"} />
        </button>
      )}
    </div>
  );
}

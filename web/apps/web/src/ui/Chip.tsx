import { useId, type ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx, Icon, type Tone } from "./ui";
import type { IconName } from "@agentshub/core/icons";
import "./pressed.css";

const toneIcon: Record<Tone, IconName> = { neutral: "unrelated", info: "info-filled", success: "success", warning: "warning", error: "exception" };

export interface ChipProps {
  tone?: Tone;
  icon?: IconName | false;
  iconLabel?: string;
  variant?: "status" | "tag";
  onClick?: () => void;
  pressed?: boolean;
  /** It stays a tab stop (aria-disabled, never disabled) with the reason as its description. */
  disabled?: string | null;
  size?: "touch";
  title?: string;
  className?: string;
  data?: Readonly<Record<`data-${string}`, string>>;
  children: ReactNode;
}

export function Chip({ tone = "neutral", icon, iconLabel, variant = "status", onClick, pressed, disabled = null, size, title, className, data, children }: ChipProps) {
  const whyId = useId();
  if (variant === "tag") return <span className={cx("ah-tag", className)}>{children}</span>;
  const name = icon === false ? null : (icon ?? toneIcon[tone]);
  const touch = size === "touch";
  // Pressed is never colour alone: an outline, and a toggle without an icon keeps a check mark's slot so it never
  // moves its neighbours.
  const toggle = !!onClick && pressed !== undefined;
  const on = toggle && pressed;
  const classes = cx("ah-chip", onClick && "ah-chip--btn", onClick && touch && "ah-chip--touch", tone !== "neutral" && `ah-chip--${tone}`, on && "ah-chip--on", on && tone === "neutral" && "ah-chip--on-fill", className);
  const iconSize = onClick && touch ? 16 : 12;
  const body = (
    <>
      {name && <Icon name={name} size={iconSize} label={iconLabel} />}
      {toggle && !name && (
        <span className="ah-chip__check" data-chip-check="" style={{ visibility: on ? "visible" : "hidden" }}>
          <Icon name="checkmark" size={iconSize} />
        </span>
      )}
      <span>{children}</span>
    </>
  );
  if (onClick && disabled !== null)
    return (
      <>
        <button type="button" className={classes} title={title ?? disabled} aria-disabled="true" aria-describedby={whyId} onClick={onClick} {...data}>
          {body}
        </button>
        <span id={whyId} className="ah-visually-hidden">
          {disabled}
        </span>
      </>
    );
  return onClick ? (
    <button type="button" className={classes} title={title} aria-pressed={pressed} onClick={onClick} {...data}>
      {body}
    </button>
  ) : (
    <span className={classes} title={title} {...data}>
      {body}
    </span>
  );
}

export interface BadgeProps {
  children?: ReactNode;
  tone?: "neutral" | "warning" | "error";
  variant?: "count" | "new" | "dot";
  label?: string;
  className?: string;
}

export function Badge({ children, tone = "neutral", variant = "count", label, className }: BadgeProps) {
  if (variant === "dot") return <span className={cx("ah-badge ah-badge--dot", className)} role="img" aria-label={label ?? t("uiList.badge.new")} />;
  if (variant === "new") return <span className={cx("ah-badge ah-badge--new", className)}>{children ?? t("uiList.badge.new")}</span>;
  const shown = typeof children === "number" && children > 99 ? t("uiList.badge.cap") : children;
  return (
    <span className={cx("ah-badge", tone !== "neutral" && `ah-badge--${tone}`, className)} aria-label={label}>
      {shown}
    </span>
  );
}

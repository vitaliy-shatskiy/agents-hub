import type { ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Kbd } from "./Kbd";
import { cx, Icon } from "./ui";
import type { IconName } from "@agentshub/core/icons";

export type ButtonVariant = "primary" | "danger" | "ghost" | "default";

export interface ButtonProps {
  variant?: ButtonVariant;
  small?: boolean;
  icon?: IconName;
  iconOnly?: boolean;
  label?: string;
  kbd?: string;
  disabled?: boolean;
  /** It stays in place, same size and still a tab stop; a click calls `onLockedClick` only. */
  locked?: string | null;
  onLockedClick?: () => void;
  onClick?: () => void;
  autoFocus?: boolean;
  className?: string;
  children?: ReactNode;
  /** Tooltip and accessible description; a locked button says why instead. */
  tip?: string;
  /** `aria-pressed`; left out, the button is no toggle. */
  pressed?: boolean;
}

export const lockedTip = (label: string | undefined, why: string) => (label ? t("a11y.locked", { label, why }) : why);

export function Button({ variant = "default", small, icon, iconOnly, label, kbd, disabled, locked, onLockedClick, onClick, autoFocus, className, children, tip, pressed }: ButtonProps) {
  const name = label ?? (typeof children === "string" ? children : undefined);
  return (
    <button
      type="button"
      className={cx("ah-btn", variant !== "default" && !locked && `ah-btn--${variant}`, locked && variant === "ghost" && "ah-btn--ghost", small && "ah-btn--sm", iconOnly && "ah-btn--icon", locked && "ah-btn--locked", className)}
      aria-label={iconOnly ? label : undefined}
      title={locked ? lockedTip(name, locked) : iconOnly ? label : tip}
      aria-pressed={pressed}
      aria-disabled={locked ? true : undefined}
      aria-description={locked ?? tip}
      data-locked={locked ? true : undefined}
      disabled={locked ? undefined : disabled}
      onClick={locked ? onLockedClick : onClick}
      autoFocus={autoFocus}
      data-autofocus={autoFocus ? true : undefined}
    >
      {icon && <Icon name={icon} />}
      {!iconOnly && <span className="ah-btn__label">{children}</span>}
      {kbd && !iconOnly && <Kbd>{kbd}</Kbd>}
    </button>
  );
}

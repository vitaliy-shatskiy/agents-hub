import { useLayoutEffect, useRef, type ReactNode } from "react";
import { ShortcutHints, type Hint } from "./ShortcutHints";
import { cx, Icon } from "./ui";
import type { IconName } from "@agentshub/core/icons";

export type { Hint };

export interface EmptyStateProps {
  icon?: IconName;
  title?: string;
  children?: ReactNode;
  actions?: ReactNode;
  hints?: Hint[];
  className?: string;
}

/** Errors are not empty states. */
export function EmptyState({ icon, title, children, actions, hints, className }: EmptyStateProps) {
  const root = useRef<HTMLDivElement>(null);
  const body = useRef<HTMLDivElement>(null);
  // Vertical centring leaves half a pixel when the free space is odd: shift by 1px onto whole pixels.
  useLayoutEffect(() => {
    const r = root.current;
    const b = body.current;
    if (!r || !b) return;
    const fix = () => {
      b.style.marginTop = "";
      const free = Math.round(r.clientHeight - b.offsetHeight);
      if (free > 0 && free % 2) b.style.marginTop = "1px";
    };
    fix();
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(fix);
    ro.observe(r);
    return () => ro.disconnect();
  });
  return (
    <div className={cx("ah-emptystate", className)} ref={root}>
      <div className="ah-emptystate__body" ref={body}>
        {icon && (
          <span className="ah-emptystate__icon inline-flex">
            <Icon name={icon} size={20} />
          </span>
        )}
        {title && <h3 className="ah-emptystate__title">{title}</h3>}
        {children && <p className="ah-emptystate__text">{children}</p>}
        {actions && <div className="ah-emptystate__actions">{actions}</div>}
        {hints && <ShortcutHints items={hints} />}
      </div>
    </div>
  );
}

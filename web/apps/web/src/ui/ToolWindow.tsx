import { useState, type ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx, Icon } from "./ui";
import { Badge } from "./Chip";
import "./layout.css";
import type { IconName } from "@agentshub/core/icons";

export interface ToolWindowProps {
  title: string;
  /** The region's name when the title would repeat another region's. */
  label?: string;
  icon?: IconName;
  tone?: "warning";
  count?: number;
  ruled?: boolean;
  collapsible?: boolean;
  collapsed?: boolean;
  onCollapse?: (c: boolean) => void;
  summary?: string;
  actions?: ReactNode;
  children: ReactNode;
  footer?: ReactNode;
}

/** `collapsed` with `onCollapse` controls it; without, it keeps its own state. */
export function ToolWindow(p: ToolWindowProps) {
  const [own, setOwn] = useState(false);
  const collapsed = !!p.collapsible && (p.collapsed ?? own);
  const name = p.label ?? p.title;
  const set = (c: boolean) => {
    setOwn(c);
    p.onCollapse?.(c);
  };
  return (
    <section className={cx("ah-island", collapsed && "ah-island--collapsed")} aria-label={name}>
      <header
        className={cx("ah-island__header", p.ruled && !collapsed && "ah-island__header--ruled", p.collapsible && "ah-island__header--toggle")}
        // A click anywhere on the header row toggles; its own controls keep their clicks. The chevron stays the
        // keyboard's way.
        onClick={
          p.collapsible
            ? (e) => {
                const target = e.target as Element;
                const control = target.closest("button, a, input, select, textarea, [role=button], [role=menu], .ah-island__actions");
                if (control && !control.classList.contains("ah-island__toggle")) return;
                set(!collapsed);
              }
            : undefined
        }
      >
        {p.collapsible && (
          <button type="button" className="ah-island__toggle" aria-expanded={!collapsed} aria-label={t(collapsed ? "uiFrame.expand" : "uiFrame.collapse", { name })} title={t(collapsed ? "uiFrame.expandTitle" : "uiFrame.collapseTitle")}>
            <Icon name={collapsed ? "chevron-right" : "chevron-down"} />
          </button>
        )}
        {p.icon && (
          <span className={cx("ah-island__icon", p.tone && `ah-island__icon--${p.tone}`)}>
            <Icon name={p.icon} />
          </span>
        )}
        <h2 className="ah-island__title">{p.title}</h2>
        {p.count !== undefined && <Badge tone={p.tone}>{p.count}</Badge>}
        {collapsed && p.summary && <span className="ah-island__summary">{p.summary}</span>}
        {!collapsed && p.actions && <div className="ah-island__actions">{p.actions}</div>}
      </header>
      {!collapsed && <div className="ah-island__body">{p.children}</div>}
      {!collapsed && p.footer && <footer className="ah-island__footer">{p.footer}</footer>}
    </section>
  );
}

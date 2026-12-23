import { useRef, type KeyboardEvent } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { IconName } from "@agentshub/core/icons";
import { cx, Icon } from "./ui";
import { pressedKey } from "./shortcut";

export interface TabSpec {
  id: string;
  label: string;
  code?: string;
  icon?: IconName;
  color?: number | null;
  unconfirmed?: boolean;
  preview?: boolean;
  closable?: boolean;
}

/** A tab opened by a single click is a preview (italic). One tab stop for the whole bar. */
export function TabBar({ tabs, active, onSelect, onClose, label }: { tabs: TabSpec[]; active: string; onSelect: (id: string) => void; onClose?: (id: string) => void; label?: string }) {
  const ref = useRef<HTMLDivElement>(null);
  const move = (delta: number) => {
    if (tabs.length === 0) return;
    const i = Math.max(
      0,
      tabs.findIndex((x) => x.id === active),
    );
    const next = tabs[(i + delta + tabs.length) % tabs.length]!;
    onSelect(next.id);
    ref.current?.querySelector<HTMLElement>(`[data-tab="${CSS.escape(next.id)}"]`)?.focus();
  };
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key === "ArrowRight") {
      e.preventDefault();
      move(1);
    } else if (e.key === "ArrowLeft") {
      e.preventDefault();
      move(-1);
    } else if (e.key === "Delete" || (pressedKey(e, ["w"]) !== null && !e.shiftKey && (e.ctrlKey || e.metaKey))) {
      const tab = tabs.find((x) => x.id === active);
      if (tab?.closable && onClose) {
        e.preventDefault();
        onClose(tab.id);
      }
    }
  };
  return (
    <div className="ah-tabs" role="tablist" aria-label={label ?? t("uiRecord.tab.list")} onKeyDown={onKeyDown} ref={ref}>
      {tabs.map((tab) => {
        const on = tab.id === active;
        return (
          <div key={tab.id} className={cx("ah-tab", on && "ah-tab--active", tab.closable && "ah-tab--closable")}>
            <button
              type="button"
              role="tab"
              className={cx("ah-tab__main", tab.preview && "ah-tab__main--preview")}
              data-tab={tab.id}
              aria-selected={on}
              tabIndex={on ? 0 : -1}
              title={tab.preview ? t("uiRecord.tab.previewTip") : undefined}
              onClick={() => onSelect(tab.id)}
            >
              {tab.unconfirmed ? <span className="ah-swatch ah-swatch--none" title={t("uiList.unconfirmedTab")} aria-hidden="true" /> : tab.color != null && <span className={`ah-swatch ah-project-${Math.max(1, Math.min(8, tab.color))}`} />}
              {tab.icon && <Icon name={tab.icon} />}
              {tab.code && <span className="ah-tab__code">{tab.code}</span>}
              <span className="ah-tab__label">{tab.label}</span>
              {tab.unconfirmed && <span className="ah-visually-hidden">{`, ${t("uiList.unconfirmed")}`}</span>}
            </button>
            {tab.closable && (
              <button type="button" className="ah-tab__close" tabIndex={-1} aria-label={t("uiRecord.tab.close", { label: tab.label })} onClick={() => onClose?.(tab.id)}>
                <Icon name="close" size={12} />
              </button>
            )}
          </div>
        );
      })}
    </div>
  );
}

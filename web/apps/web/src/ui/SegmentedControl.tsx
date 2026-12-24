import { useRef, type KeyboardEvent } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { IconName } from "@agentshub/core/icons";
import { Icon } from "./ui";
import "./pressed.css";

export interface SegmentedControlProps<K extends string> {
  label: string;
  /** `disabled`: why this choice cannot be made now; `title` replaces the "Label (key)" tooltip of `kbd`. */
  items: { id: K; label: string; icon?: IconName; kbd?: string; disabled?: string | null; title?: string }[];
  value: K;
  onChange: (k: K) => void;
  disabled?: string | null;
}

export function SegmentedControl<K extends string>({ label, items, value, onChange, disabled = null }: SegmentedControlProps<K>) {
  const ref = useRef<HTMLDivElement>(null);
  const move = (by: number) => {
    const at = Math.max(
      0,
      items.findIndex((i) => i.id === value),
    );
    let next = items[(at + by + items.length) % items.length];
    for (let i = 2; next && next.disabled && i <= items.length; i++) next = items[(at + by * i + items.length * i) % items.length];
    if (!next || next.disabled || disabled !== null) return;
    onChange(next.id);
    ref.current?.querySelectorAll<HTMLElement>("[data-seg]").forEach((el) => {
      if (el.dataset.seg === next.id) el.focus();
    });
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key === "ArrowRight" || e.key === "ArrowDown") {
      e.preventDefault();
      move(1);
    } else if (e.key === "ArrowLeft" || e.key === "ArrowUp") {
      e.preventDefault();
      move(-1);
    }
  };
  return (
    <div className="ah-seg" role="radiogroup" aria-label={label} onKeyDown={onKeyDown} ref={ref}>
      {items.map((i) => {
        const on = i.id === value;
        return (
          <button
            key={i.id}
            type="button"
            role="radio"
            className="ah-seg__item"
            data-seg={i.id}
            aria-checked={on}
            aria-keyshortcuts={i.kbd}
            aria-label={i.label}
            disabled={disabled !== null || !!i.disabled}
            title={disabled ?? i.disabled ?? i.title ?? (i.kbd ? t("uiList.seg.withKey", { label: i.label, key: i.kbd }) : undefined)}
            tabIndex={on ? 0 : -1}
            onClick={() => onChange(i.id)}
          >
            {i.icon && <Icon name={i.icon} />}
            <span>{i.label}</span>
          </button>
        );
      })}
    </div>
  );
}

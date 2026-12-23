import type { ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Icon, cx } from "../ui";
import type { IconName } from "@agentshub/core/icons";

export type VizSlot = 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8;

export type LegendItem =
  | { kind?: "swatch"; viz?: VizSlot; label: ReactNode }
  | { kind: "line"; state?: "planned" | "selected" | "dimmed"; viz?: VizSlot; arrow?: boolean; label: ReactNode }
  | { kind: "box"; state?: "planned" | "hover" | "selected" | "dimmed"; label: ReactNode }
  | { kind: "heat"; label: ReactNode }
  | { kind: "icon"; icon: IconName; color?: string; label: ReactNode };

export interface LegendProps {
  title?: string;
  items: readonly LegendItem[];
  row?: boolean;
}

function Key({ item }: { item: LegendItem }) {
  switch (item.kind) {
    case "line":
      return <span className={cx("ah-legend__line", item.state && `ah-legend__line--${item.state}`, item.arrow && "ah-legend__line--arrow", item.viz && `ah-viz-${item.viz}`)} />;
    case "box":
      return <span className={cx("ah-legend__box", item.state && `ah-legend__box--${item.state}`)} />;
    case "heat":
      return (
        <span className="ah-legend__heat">
          {[1, 2, 3, 4, 5].map((n) => (
            <i key={n} style={{ background: `var(--heat-${n})` }} />
          ))}
        </span>
      );
    case "icon":
      return (
        <span style={{ display: "inline-flex", color: item.color }}>
          <Icon name={item.icon} size={12} />
        </span>
      );
    default:
      return <span className={cx("ah-legend__swatch", `ah-viz-${item.viz ?? 1}`)} />;
  }
}

/** Colour is never the only carrier: every key has its word. */
export function Legend({ title, items, row }: LegendProps) {
  return (
    <div className={cx("ah-legend", row && "ah-legend--row")} role="list" aria-label={title ?? t("diagram.legend")}>
      {title && <span className="ah-legend__title">{title}</span>}
      {items.map((item, i) => (
        <span className="ah-legend__item" role="listitem" key={i}>
          <span className="ah-legend__key" style={item.kind === "heat" ? { width: "auto" } : undefined} aria-hidden="true">
            <Key item={item} />
          </span>
          {item.label}
        </span>
      ))}
    </div>
  );
}

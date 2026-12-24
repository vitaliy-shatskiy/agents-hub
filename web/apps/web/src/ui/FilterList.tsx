import type { IconName } from "@agentshub/core/icons";
import { cx, Icon } from "./ui";
import "./layout.css";

export interface FilterListRow {
  id: string;
  word: string;
  count: number | string;
  checked: boolean;
  disabled?: boolean;
  family?: number;
  icon?: IconName;
  data?: Record<string, string | number>;
}

/** `block` is the screen's class prefix (`ah-atlas`, `ah-graph`). */
export function FilterList(p: { id: string; block: string; title: string; badge: number | string; rows: readonly FilterListRow[]; describedBy?: string; onChange: (id: string, shown: boolean) => void }) {
  return (
    <fieldset className={cx("ah-filter", `${p.block}__filter`)} aria-label={p.title} aria-describedby={p.describedBy} data-filter={p.id}>
      <h4 className="ah-rule-title">
        {p.title}
        <span className="ah-badge" data-badge={p.id}>
          {p.badge}
        </span>
      </h4>
      {p.rows.map((r) => (
        <div key={r.id} className={cx("ah-filter__row", `${p.block}__row`, r.disabled && `${p.block}__row--disabled`)}>
          <label className="ah-check">
            <input type="checkbox" name={`${p.id}-${r.id}`} className="ah-check__el" checked={r.checked} disabled={r.disabled} {...r.data} onChange={(e) => p.onChange(r.id, e.currentTarget.checked)} />
            <span className="ah-check__box" aria-hidden="true">
              <Icon name="checkmark" size={12} />
            </span>
            <span className="ah-check__text">
              <span className="ah-filter__face">
                {r.family !== undefined && <span className={cx("ah-swatch", `ah-viz-${r.family}`)} aria-hidden="true" />}
                {r.icon && <Icon name={r.icon} />}
                <span className={`${p.block}__row-word`}>{r.word}</span>
              </span>
            </span>
          </label>
          <span className={cx("ah-secondary ah-mono ah-filter__count", `${p.block}__row-count`)}>{r.count}</span>
        </div>
      ))}
    </fieldset>
  );
}

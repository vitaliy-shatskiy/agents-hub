import { Button, MenuTrigger, Popover } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { MenuBody } from "../ContextMenu";
import { cx, Icon } from "../ui";
import type { IconName } from "@agentshub/core/icons";

export interface Crumb {
  id: string;
  label: string;
  icon?: IconName;
  mono?: boolean;
}

const MAX = 5;

/** Past five segments the middle folds into a "..." menu. */
export function Breadcrumb({ label, items, onSelect }: { label: string; items: Crumb[]; onSelect: (id: string) => void }) {
  const folded = items.length > MAX;
  const hidden = folded ? items.slice(1, items.length - (MAX - 2)) : [];
  const shown: (Crumb | "fold")[] = folded ? [items[0]!, "fold", ...items.slice(items.length - (MAX - 2))] : items;
  return (
    <nav aria-label={label} className="min-w-0">
      <ol className="ah-crumbs">
        {shown.map((c, i) => {
          const last = i === shown.length - 1;
          return (
            <li key={c === "fold" ? "fold" : c.id}>
              {i > 0 && (
                <span className="ah-crumbs__sep" aria-hidden="true">
                  <Icon name="chevron-right" size={12} />
                </span>
              )}
              {c === "fold" ? (
                <MenuTrigger>
                  <Button className="ah-crumbs__item" aria-label={t("uiAtlas.crumbs.more")}>
                    ...
                  </Button>
                  <Popover className="ah-overlay" placement="bottom start" offset={4}>
                    <MenuBody items={hidden.map((h) => ({ id: h.id, label: h.label, icon: h.icon }))} label={t("uiAtlas.crumbs.more")} onPick={(entry) => onSelect(entry.id)} />
                  </Popover>
                </MenuTrigger>
              ) : last ? (
                <span className={cx("ah-crumbs__item", c.mono && "ah-mono")} aria-current="page">
                  {c.icon && <Icon name={c.icon} />}
                  {c.label}
                </span>
              ) : (
                <button type="button" className={cx("ah-crumbs__item", c.mono && "ah-mono")} onClick={() => onSelect(c.id)}>
                  {c.icon && <Icon name={c.icon} />}
                  {c.label}
                </button>
              )}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}

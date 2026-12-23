import type { KeyboardEvent, ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Freshness } from "../Freshness";
import { Kbd } from "../Kbd";
import { cx, Icon } from "../ui";
import type { IconName } from "@agentshub/core/icons";

export interface ViewCardProps {
  id: string;
  title: string;
  icon: IconName;
  question: string;
  counts: string;
  generated: string | null;
  stale?: string;
  kbd?: string[];
  selected: boolean;
  active: boolean;
  onSelect: () => void;
  onOpen: () => void;
  children?: ReactNode;
}

/** The title's button covers the card and the chip, so the stale reason is also its `title`. */
export function ViewCard(p: ViewCardProps) {
  const onKeyDown = (e: KeyboardEvent<HTMLButtonElement>) => {
    if (e.key !== "Enter" || e.altKey || e.ctrlKey || e.metaKey) return;
    e.preventDefault(); // The native click that Enter would add must not select.
    p.onOpen();
  };
  return (
    <article className={cx("ah-vcard", p.selected && "ah-vcard--selected", p.selected && p.active && "ah-vcard--active")} data-view={p.id} aria-label={p.title} aria-current={p.selected ? "true" : undefined}>
      <button type="button" className="ah-vcard__title" title={p.stale} onClick={() => (p.selected ? p.onOpen() : p.onSelect())} onKeyDown={onKeyDown}>
        <Icon name={p.icon} />
        <span>{p.title}</span>
      </button>
      {p.kbd && p.kbd.length > 0 && (
        <span className="ah-vcard__kbd">
          <Kbd>{p.kbd.join(" ")}</Kbd>
        </span>
      )}
      <p className="ah-vcard__q">{p.question}</p>
      {p.children && <div className="ah-vcard__extra">{p.children}</div>}
      <div className="ah-vcard__meta">
        <span className="ah-mono">{p.counts}</span>
        {p.stale && <Freshness state="check" title={p.stale} />}
        {p.generated && (
          <span className="ah-vcard__gen">
            {t("uiAtlas.view.generated")} <span className="ah-mono">{p.generated}</span>
          </span>
        )}
      </div>
    </article>
  );
}

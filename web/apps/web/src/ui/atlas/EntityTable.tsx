import type { KeyboardEvent, ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { Box, DiffMark } from "@agentshub/core/layout/types";
import { Badge, Chip } from "../Chip";
import { cx, Icon } from "../ui";
import type { IconName } from "@agentshub/core/icons";

export interface EntityColumn {
  name: string;
  /** As the database writes it, lowercase. */
  type: string;
  key?: "pk" | "fk";
  /** The row is tinted and the key slot holds `+`, `-` or `~`; a keyed column keeps its key icon. */
  diff?: DiffMark;
  title?: string;
  /** "self" after the type; no line is drawn for it. */
  self?: boolean;
}

export interface EntityTableProps {
  /** Becomes `data-entity`: an edge can end on a row of this table. */
  id: string;
  name: string;
  columns: EntityColumn[];
  more: number;
  moreTitle?: string;
  /** Its height sizes only a table without columns; with columns the rows give the height. */
  box: Box;
  state?: "planned";
  tag?: string;
  count?: number;
  icon?: IconName;
  end?: ReactNode;
  selected: boolean;
  dimmed: boolean;
  tooltip: string;
  /** Carries `data-node` and leaves `Enter` to the canvas. */
  node?: boolean;
  flags?: readonly string[];
  diffMark?: DiffMark;
  /** A canvas that keeps one tab stop passes -1. */
  tabIndex?: number;
  onClick: () => void;
}

const keyIcon = { pk: "permission", fk: "link" } as const;

function keyLabel(key: "pk" | "fk", diff?: DiffMark): string {
  const name = t(key === "pk" ? "uiAtlas.entity.pk" : "uiAtlas.entity.fk");
  return diff ? t(`uiAtlas.entity.key.${diff}`, { key: name }) : name;
}

const diffMark: Record<DiffMark, string> = { added: "+", removed: "-", changed: "~" };

/** Whether a click selects or acts is the caller's rule. */
export function EntityTable(p: EntityTableProps) {
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.target !== e.currentTarget || e.altKey || e.ctrlKey || e.metaKey || (e.key !== " " && (e.key !== "Enter" || p.node))) return;
    e.preventDefault();
    p.onClick();
  };
  // A table without columns is its header alone, as high as its box.
  const plain = p.columns.length === 0 && p.more === 0;
  return (
    <div
      className={cx("ah-entity ah-entity--abs", p.state === "planned" && "ah-entity--planned", p.selected && "ah-entity--selected", p.dimmed && "ah-entity--dimmed")}
      role="table"
      aria-label={[t(p.state === "planned" ? "uiAtlas.entity.tablePlanned" : "uiAtlas.entity.table", { name: p.name }), ...(p.flags ?? [])].join(", ")}
      aria-current={p.selected ? "true" : undefined}
      data-entity={p.id}
      data-node={p.node ? p.id : undefined}
      data-diff={p.diffMark}
      title={p.tooltip}
      tabIndex={p.tabIndex ?? 0}
      style={plain ? { left: p.box.x, top: p.box.y, width: p.box.w, minWidth: 0, height: p.box.h } : { left: p.box.x, top: p.box.y, width: p.box.w }}
      onClick={p.onClick}
      onKeyDown={onKeyDown}
    >
      <div className="ah-entity__head" role="row" style={plain ? { flex: 1, boxShadow: "none" } : undefined}>
        <Icon name={p.icon ?? "table"} />
        <span className="ah-entity__name" role="columnheader">
          {p.name}
        </span>
        {p.tag && <Chip variant="tag">{p.tag}</Chip>}
        {p.end}
        {p.diffMark && (
          <span className={`ah-diff__${p.diffMark}`} aria-hidden="true">
            {diffMark[p.diffMark]}
          </span>
        )}
        {p.count !== undefined && <Badge label={p.count === 1 ? t("uiAtlas.entity.rowsOne") : t("uiAtlas.entity.rows", { n: p.count })}>{p.count}</Badge>}
      </div>
      {p.columns.map((c) => (
        <div key={c.name} className={cx("ah-entity__row", c.diff && `ah-entity__row--${c.diff}`)} role="row" title={c.title}>
          <span className={cx("ah-entity__key", c.key === "pk" && "ah-entity__key--pk")} role="cell">
            {c.key ? (
              <Icon name={keyIcon[c.key]} size={12} label={keyLabel(c.key, c.diff)} />
            ) : (
              c.diff && (
                <span className={`ah-diff__${c.diff}`} role="img" aria-label={t(`uiAtlas.entity.${c.diff}`)}>
                  {diffMark[c.diff]}
                </span>
              )
            )}
          </span>
          <span className={cx("ah-entity__col", c.key === "pk" && "ah-entity__col--pk")} role="cell">
            {c.name}
          </span>
          <span className="ah-entity__type" role="cell">
            {c.type}
            {c.self && <span className="ah-entity__self">{t("uiAtlas.entity.self")}</span>}
          </span>
        </div>
      ))}
      {p.more > 0 && (
        <div className="ah-entity__row ah-entity__more" role="row" title={p.moreTitle}>
          <span className="ah-entity__key" role="cell">
            <Icon name="more-options" />
          </span>
          <span className="ah-entity__col" role="cell">
            {t("uiAtlas.entity.more", { n: p.more })}
          </span>
          <span className="ah-entity__type" role="cell" />
        </div>
      )}
    </div>
  );
}

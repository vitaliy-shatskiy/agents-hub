import type { ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { Box, DiffMark, Id } from "@agentshub/core/layout/types";
import { WorkMarker } from "../ProjectBadge";
import { Icon, cx } from "../ui";
import type { IconName } from "@agentshub/core/icons";
import "./diagram.css";

export interface NodeFace {
  title: string;
  subtitle: string;
  sub?: ReactNode;
  /** A "+N more" stack belongs to no one kind. */
  bare?: boolean;
  tag?: string;
  icon: IconName;
  family: 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8;
  code?: boolean;
  mono?: boolean;
  /** The layout's `PlacedNode.planned` draws it too. */
  planned?: boolean;
  tone?: "warning";
  dimmed?: boolean;
  work?: boolean;
  struck?: boolean;
  marks?: readonly string[];
  /** `middle` keeps the file name (up to 24 characters, else the last 10) and cuts before it. */
  clip?: "end" | "middle";
  /** The word of the mark comes in `marks`: the badge alone is silent. */
  diff?: DiffMark;
  heat?: 1 | 2 | 3 | 4 | 5;
  data?: Readonly<Record<`data-${string}`, string>>;
  tooltip: string;
  end?: ReactNode;
}

export interface DiagramNodeProps extends NodeFace {
  id: Id;
  box: Box;
  kind: "node" | "pile" | "stack";
  count?: number;
  /** No inline icon, so the name keeps the room. */
  current: boolean;
  selected: boolean;
  tabIndex?: number;
  onClick: () => void;
  onOpen?: () => void;
  openTip?: string;
}

const diffGlyph: Record<DiffMark, string> = { added: "+", removed: "-", changed: "~" };

/** A file name up to this long stays whole as the tail; a longer one keeps its last 10 characters. */
const wholeName = 24;

function Title({ title, clip }: { title: string; clip?: "end" | "middle" }) {
  if (clip === "middle" && title.length > 14) {
    const slash = Math.max(title.lastIndexOf("/"), title.lastIndexOf("\\"));
    const name = title.length - slash - 1;
    const tail = slash > 0 && name > 0 && name <= wholeName ? name : 10;
    return (
      <span className="ah-node__title ah-node__title--mid">
        <span>{title.slice(0, -tail)}</span>
        <span className="ah-node__tail">
          <bdi>{title.slice(-tail)}</bdi>
        </span>
      </span>
    );
  }
  return <span className="ah-node__title">{title}</span>;
}

export function DiagramNode(p: DiagramNodeProps) {
  // A 36 px node is one line; its subtitle is said in the accessible name only.
  const two = Boolean(p.subtitle) && p.box.h >= 52;
  const name = [p.title, p.subtitle, p.tag, p.planned && t("diagram.node.planned"), p.work && t("uiList.work"), p.current && t("diagram.node.current"), ...(p.marks ?? [])].filter(Boolean).join(", ");
  return (
    <button
      type="button"
      className={cx(
        "ah-node ah-node--abs",
        two && "ah-node--two",
        p.planned && "ah-node--planned",
        p.kind !== "node" && "ah-node--stack",
        p.tone === "warning" && "ah-node--warning",
        p.current && "ah-node--current",
        p.struck && "ah-node--struck",
        p.code && "ah-node--code",
        p.selected && "ah-node--selected",
        p.dimmed && "ah-node--dimmed",
        p.diff && `ah-node--${p.diff}`,
        p.heat && `ah-node--heat ah-node--heat-${p.heat}`,
      )}
      style={{ left: p.box.x, top: p.box.y, width: p.box.w, height: p.box.h }}
      aria-pressed={p.selected}
      aria-label={name}
      title={p.tooltip}
      tabIndex={p.tabIndex}
      data-node={p.id}
      data-count={p.kind === "node" ? undefined : p.count}
      data-work={p.work ? "" : undefined}
      data-diff={p.diff}
      {...p.data}
      onClick={p.onClick}
    >
      {!p.bare && <span className={cx("ah-swatch", `ah-viz-${p.family}`)} aria-hidden="true" />}
      <Icon name={p.icon} />
      <span className="ah-node__text">
        <Title title={p.title} clip={p.clip} />
        {two && (
          <span className="ah-node__subline">
            <span className={cx("ah-node__sub", p.mono && "ah-mono")}>{p.sub ?? p.subtitle}</span>
            {p.tag && <span className="ah-tag">{p.tag}</span>}
          </span>
        )}
      </span>
      {!two && p.tag && <span className="ah-tag">{p.tag}</span>}
      {p.work && <WorkMarker />}
      {p.end}
      {p.onOpen && p.kind === "node" && (
        <span
          className="ah-node__open"
          aria-hidden="true"
          title={p.openTip ?? t("uiList.table.openTip")}
          onClick={(e) => {
            e.stopPropagation();
            p.onOpen?.();
          }}
        >
          <Icon name="arrow-up-right" />
        </span>
      )}
      {p.diff && (
        <span className="ah-node__diff" aria-hidden="true">
          {diffGlyph[p.diff]}
        </span>
      )}
    </button>
  );
}

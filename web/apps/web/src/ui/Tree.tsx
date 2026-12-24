import { useEffect, useRef, type KeyboardEvent, type ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Icon } from "./ui";
import "./layout.css";
import { Badge } from "./Chip";
import { ProjectBadge } from "./ProjectBadge";
import type { IconName } from "@agentshub/core/icons";
import { OpenButton } from "./OpenButton";

export interface TreeNode {
  id: string;
  label: string;
  icon?: IconName;
  count?: number;
  meta?: string;
  end?: ReactNode;
  color?: number | null;
  work?: boolean;
  unconfirmed?: boolean;
  children?: TreeNode[];
}

export interface TreeProps {
  label: string;
  nodes: TreeNode[];
  selectedId: string | null;
  onSelect: (id: string) => void;
  expanded: Set<string>;
  onExpand: (id: string, open: boolean) => void;
  onOpen?: (node: TreeNode) => void;
  /** Off in the shell: a tree row picks a view with one click and opens nothing. */
  openButton?: boolean;
}

interface Flat {
  node: TreeNode;
  depth: number;
  kids: boolean;
  open: boolean;
  parent: string | null;
}

/** Hover never selects; the first click selects, a click on the selected row acts. The chevron toggles at any
 * time. */
export function Tree(p: TreeProps) {
  const root = useRef<HTMLUListElement>(null);
  const focusId = useRef<string | null>(null);
  const flat: Flat[] = [];
  (function walk(nodes: TreeNode[], depth: number, parent: string | null) {
    for (const node of nodes) {
      const kids = !!node.children?.length;
      const open = kids && p.expanded.has(node.id);
      flat.push({ node, depth, kids, open, parent });
      if (open) walk(node.children!, depth + 1, node.id);
    }
  })(p.nodes, 0, null);
  const tabStop = flat.some((f) => f.node.id === p.selectedId) ? p.selectedId : (flat[0]?.node.id ?? null);

  useEffect(() => {
    if (focusId.current === null) return;
    root.current?.querySelector<HTMLElement>(`[data-node="${CSS.escape(focusId.current)}"]`)?.focus();
    focusId.current = null;
  });

  const go = (id: string) => {
    focusId.current = id;
    p.onSelect(id);
  };

  function onKey(e: KeyboardEvent<HTMLUListElement>) {
    const i = flat.findIndex((f) => f.node.id === p.selectedId);
    const f = flat[i];
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      e.preventDefault();
      const next = i < 0 ? flat[0] : flat[i + (e.key === "ArrowDown" ? 1 : -1)];
      if (next) go(next.node.id);
    } else if (e.key === "ArrowRight" && f) {
      e.preventDefault();
      if (f.kids && !f.open) p.onExpand(f.node.id, true);
      else if (f.open && flat[i + 1]) go(flat[i + 1]!.node.id);
    } else if (e.key === "ArrowLeft" && f) {
      e.preventDefault();
      if (f.open) p.onExpand(f.node.id, false);
      else if (f.parent !== null) go(f.parent);
    } else if (e.key === "Enter" && f) {
      e.preventDefault();
      if (f.kids) p.onExpand(f.node.id, !f.open);
      else if (p.onOpen) p.onOpen(f.node);
      else p.onSelect(f.node.id);
    }
  }

  return (
    <ul ref={root} className="ah-tree" role="tree" aria-label={p.label} onKeyDown={onKey}>
      {flat.map((f) => {
        const n = f.node;
        const selected = n.id === p.selectedId;
        const openable = !!p.onOpen && !!p.openButton && !f.kids;
        return (
          <li
            key={n.id}
            role="treeitem"
            className="ah-tree__row"
            data-node={n.id}
            data-openable={openable ? "" : undefined}
            aria-level={f.depth + 1}
            aria-expanded={f.kids ? f.open : undefined}
            aria-selected={selected}
            tabIndex={n.id === tabStop ? 0 : -1}
            style={{ "--ah-depth": f.depth } as React.CSSProperties}
            onClick={() => {
              if (!selected) p.onSelect(n.id);
              else if (f.kids) p.onExpand(n.id, !f.open);
              else p.onOpen?.(n);
            }}
          >
            <span
              className="ah-tree__chevron"
              onClick={
                f.kids
                  ? (e) => {
                      e.stopPropagation();
                      p.onExpand(n.id, !f.open);
                    }
                  : undefined
              }
            >
              {f.kids && <Icon name={f.open ? "chevron-down" : "chevron-right"} />}
            </span>
            {n.icon && <Icon name={n.icon} />}
            <span className="ah-tree__label">{n.color !== undefined || n.unconfirmed ? <ProjectBadge color={n.color ?? null} name={n.label} work={n.work} unconfirmed={n.unconfirmed} /> : n.label}</span>
            {n.meta && <span className="ah-tree__meta">{n.meta}</span>}
            {(n.count !== undefined || n.end) && (
              <span className="ah-tree__end">
                {n.end}
                {n.count !== undefined && <Badge>{n.count}</Badge>}
              </span>
            )}
            {openable && (
              <OpenButton
                label={t("uiList.table.openRow", { id: n.label })}
                onOpen={() => {
                  if (!selected) p.onSelect(n.id);
                  p.onOpen?.(n);
                }}
              />
            )}
          </li>
        );
      })}
    </ul>
  );
}

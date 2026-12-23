import { Fragment, useEffect, useRef, useState, type KeyboardEvent, type SyntheticEvent } from "react";
import { Header, Menu, MenuItem, MenuSection, Separator, type Key } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { cx, Icon, useRowPick } from "./ui";
import type { IconName } from "@agentshub/core/icons";

export interface MenuEntry {
  id: string;
  label: string;
  icon?: IconName;
  kbd?: string;
  checked?: boolean;
  disabled?: boolean;
  danger?: boolean;
}
export type MenuSpec = MenuEntry | { separator: true } | { group: string };

const isEntry = (i: MenuSpec): i is MenuEntry => "label" in i;

export interface MenuBodyProps {
  items: MenuSpec[];
  label: string;
  mode?: "action" | "radio" | "check";
  onPick: (entry: MenuEntry) => void;
  autoFocus?: boolean | "first" | "last";
  /** Opening it was the explicit first step, so one click picks. */
  oneClick?: boolean;
}

/** Hover never selects: the first click selects a row, a click on the selected row or `Enter` acts. */
export function MenuBody({ items, label, mode = "action", onPick, autoFocus = "first", oneClick = false }: MenuBodyProps) {
  const entries = items.filter(isEntry);
  const byId = (id: Key) => entries.find((e) => e.id === String(id));
  const pickId = (id: Key) => {
    const entry = byId(id);
    if (entry && !entry.disabled) onPick(entry);
  };
  const rows = useRowPick((key) => pickId(key), ["Enter", " "]);
  // React Aria opens the menu on press start and picks on release even if the press began on the trigger; a release
  // counts only when its press started inside the menu.
  const pressedInside = useRef(false);
  const notOurs = (e: SyntheticEvent) => {
    if (pressedInside.current) return;
    e.preventDefault();
    e.stopPropagation();
  };
  const oneClickWrap = {
    onPointerDownCapture: () => void (pressedInside.current = true),
    onMouseDownCapture: () => void (pressedInside.current = true),
    onPointerUpCapture: notOurs,
    onMouseUpCapture: notOurs,
    onClickCapture: notOurs,
  };
  const withIcons = entries.some((e) => e.icon || e.checked !== undefined);
  const checkedIds = new Set(entries.filter((e) => e.checked).map((e) => e.id));

  const renderItem = (e: MenuEntry) => (
    <MenuItem key={e.id} id={e.id} textValue={e.label} isDisabled={e.disabled} className={({ isFocusVisible }) => cx("ah-menu__item", rows.isActive(e.id, isFocusVisible) && "ah-menu__item--active", e.danger && "ah-menu__item--danger")}>
      {withIcons && <span className="ah-menu__icon">{e.icon ? <Icon name={e.icon} /> : e.checked ? <Icon name="checkmark" /> : null}</span>}
      <span className="ah-menu__label">{e.label}</span>
      {e.kbd && <span className="ah-menu__kbd">{e.kbd}</span>}
      {e.icon && e.checked && (
        <span className="ah-menu__check">
          <Icon name="checkmark" />
        </span>
      )}
    </MenuItem>
  );

  const nodes: { header?: string; rows: MenuSpec[] }[] = [{ rows: [] }];
  for (const item of items) {
    if ("group" in item) nodes.push({ header: item.group, rows: [] });
    else nodes[nodes.length - 1]!.rows.push(item);
  }

  const selection =
    mode === "action"
      ? {}
      : {
          selectionMode: mode === "radio" ? ("single" as const) : ("multiple" as const),
          disallowEmptySelection: mode === "radio",
          selectedKeys: checkedIds,
          onSelectionChange: (keys: "all" | Set<Key>) => {
            const next = keys === "all" ? new Set(entries.map((e) => e.id)) : new Set([...keys].map(String));
            const changed = entries.find((e) => next.has(e.id) !== checkedIds.has(e.id) && (mode === "check" || next.has(e.id)));
            if (changed && !changed.disabled) onPick(changed);
          },
        };

  return (
    <div className="contents" {...(oneClick ? oneClickWrap : rows.wrap)}>
      <Menu className="ah-menu" aria-label={label} autoFocus={autoFocus} onAction={mode === "action" ? pickId : undefined} {...selection}>
        {nodes.map((node, n) => {
          const body = node.rows.map((row, i) => (isEntry(row) ? renderItem(row) : <Separator key={`sep${n}-${i}`} className="ah-menu__sep" />));
          return node.header === undefined ? (
            <Fragment key={n}>{body}</Fragment>
          ) : (
            <MenuSection key={n}>
              <Header className="ah-menu__group">{node.header}</Header>
              {body}
            </MenuSection>
          );
        })}
      </Menu>
    </div>
  );
}

export interface ContextMenuProps {
  /** Viewport px, clamped by the caller to stay 8 px inside the window. */
  x: number;
  y?: number;
  /** Instead of `y`: the menu grows upward from this distance to the foot of the window. */
  bottom?: number;
  items: MenuSpec[];
  onSelect: (item: MenuEntry) => void;
  onClose: () => void;
  open?: boolean;
  label?: string;
  /** A press on it is not "outside", so the trigger can close the menu itself. */
  ignore?: string;
}

export function ContextMenu({ open = true, ...rest }: ContextMenuProps) {
  return open ? <OpenMenu {...rest} /> : null;
}

function OpenMenu({ x, y, bottom, items, onSelect, onClose, label, ignore }: Omit<ContextMenuProps, "open">) {
  const ref = useRef<HTMLDivElement>(null);
  const [opener] = useState(() => (typeof document === "undefined" ? null : document.activeElement));
  useEffect(() => {
    const down = (e: MouseEvent) => {
      const target = e.target as Element;
      if (ref.current?.contains(target) || (ignore && target.closest?.(ignore))) return;
      onClose();
    };
    document.addEventListener("mousedown", down);
    return () => document.removeEventListener("mousedown", down);
  }, [ignore, onClose]);
  useEffect(
    () => () => {
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus();
    },
    [opener],
  );
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key === "Escape" || e.key === "Tab") {
      if (e.key === "Escape") e.preventDefault();
      onClose();
    }
  };
  return (
    <div ref={ref} style={{ position: "fixed", left: x, top: bottom === undefined ? (y ?? 0) : undefined, bottom, zIndex: "var(--layer-menu)" }} onKeyDown={onKeyDown}>
      <MenuBody
        items={items}
        label={label ?? t("uiList.contextMenu.label")}
        onPick={(entry) => {
          onSelect(entry);
          onClose();
        }}
      />
    </div>
  );
}

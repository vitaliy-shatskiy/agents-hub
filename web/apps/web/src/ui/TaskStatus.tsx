import { useState, type ReactNode } from "react";
import { Button, MenuTrigger, Popover } from "react-aria-components";
import { formatDate } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { statusOrder, type DisplayStatus, type Priority as PriorityLevel } from "@agentshub/core/tasks/vocab";
import { MenuBody, type MenuEntry, type MenuSpec } from "./ContextMenu";
import { cx, Icon } from "./ui";
import type { IconName } from "@agentshub/core/icons";

export const statusIcon: Record<DisplayStatus, IconName> = {
  open: "unrelated",
  in_progress: "spinner-static",
  blocked: "lock",
  waiting: "user-hourglass",
  deferred: "calendar",
  watch: "eye",
  done: "ok",
  dropped: "close",
};

const priorities: readonly PriorityLevel[] = ["P0", "P1", "P2", "P3", "P4"];
const priorityIcon: Record<PriorityLevel, IconName> = { P0: "arrow-up", P1: "chevron-up", P2: "remove", P3: "chevron-down", P4: "arrow-down" };

/** Arrives as `YYYY-MM-DD`, a timestamp or already formatted. */
function deferDate(value: string): string {
  const day = /^(\d{4})-(\d{2})-(\d{2})/.exec(value);
  if (day) return `${day[3]}.${day[2]}.${day[1]}`;
  if (/^\d{2}\.\d{2}\.\d{4}$/.test(value)) return value;
  const d = new Date(value);
  return Number.isNaN(d.getTime()) ? value : formatDate(d);
}

function Selector({ className, label, title, face, items, menuLabel, onPick }: { className: string; label: string; title?: string; face: ReactNode; items: MenuSpec[]; menuLabel: string; onPick: (entry: MenuEntry) => void }) {
  const [open, setOpen] = useState(false);
  return (
    <MenuTrigger isOpen={open} onOpenChange={setOpen}>
      {/* React Aria's Button drops `title`, so the tooltip sits on a wrapper. */}
      <span className="inline-flex" title={title}>
        <Button className={className} aria-label={label}>
          {face}
        </Button>
      </span>
      <Popover className="ah-overlay" placement="bottom start" offset={4}>
        <MenuBody
          items={items}
          label={menuLabel}
          mode="radio"
          oneClick
          onPick={(entry) => {
            setOpen(false);
            onPick(entry);
          }}
        />
      </Popover>
    </MenuTrigger>
  );
}

export interface TaskStatusProps {
  status: DisplayStatus;
  deferUntil?: string | null;
  blockedReason?: string[];
  /** A blocked task never gets a selector: blocked is derived from links. */
  onChange?: (s: DisplayStatus) => void;
  compact?: boolean;
  label?: string;
}

export function TaskStatus({ status, deferUntil, blockedReason, onChange, compact, label }: TaskStatusProps) {
  const date = status === "deferred" && deferUntil ? deferDate(deferUntil) : null;
  const full = label ?? (date ? t("uiList.status.deferredTo", { date }) : t(`uiList.status.${status}`));
  let word = full;
  if (compact && !label) {
    if (status === "waiting") word = t("uiList.status.waitingShort");
    if (date) {
      const [dd, mm, yyyy] = date.split(".");
      // The only place a date is shortened: two digits for a year other than this one.
      const short = yyyy && Number(yyyy) !== new Date().getFullYear() ? `${dd}.${mm}.${yyyy.slice(-2)}` : `${dd}.${mm}`;
      word = t("uiList.status.deferredShort", { date: short });
    }
  }
  const reason = status === "blocked" && blockedReason?.length ? blockedReason.join("; ") : undefined;
  const title = reason ?? (word !== full ? full : undefined);
  const className = cx("ah-chip", `ah-chip--task-${status.replace("_", "-")}`);
  const face = (
    <>
      <Icon name={statusIcon[status]} size={12} />
      <span>{word}</span>
    </>
  );

  if (!onChange || status === "blocked") {
    return (
      <span className={className} title={title}>
        {face}
      </span>
    );
  }
  // `blocked` is derived and never a target.
  const items: MenuEntry[] = statusOrder.filter((s) => s !== "blocked").map((s) => ({ id: s, label: t(`uiList.status.${s}`), icon: statusIcon[s], checked: s === status }));
  return (
    <Selector
      className={cx(className, "ah-chip--btn")}
      label={t("uiList.status.change", { status: full })}
      title={title}
      face={
        <>
          {face}
          <Icon name="chevron-down" size={12} />
        </>
      }
      items={items}
      menuLabel={t("uiList.status.menu")}
      onPick={(entry) => onChange(entry.id as DisplayStatus)}
    />
  );
}

export interface PriorityProps {
  value: PriorityLevel;
  onChange?: (p: PriorityLevel) => void;
}

export function Priority({ value, onChange }: PriorityProps) {
  const className = cx("ah-priority", `ah-priority--${value.toLowerCase()}`);
  const face = (
    <>
      <Icon name={priorityIcon[value]} size={12} />
      {value}
    </>
  );
  if (!onChange) {
    return (
      <span className={className} aria-label={t("uiList.priority.label", { level: value })}>
        {face}
      </span>
    );
  }
  const items: MenuEntry[] = priorities.map((p) => ({
    id: p,
    label: p,
    icon: priorityIcon[p],
    checked: p === value,
    kbd: p === "P0" ? t("uiList.priority.mostUrgent") : p === "P4" ? t("uiList.priority.leastUrgent") : undefined,
  }));
  return (
    <Selector
      className={cx(className, "ah-priority--btn")}
      label={t("uiList.priority.change", { level: value })}
      face={
        <>
          {face}
          <Icon name="chevron-down" size={12} />
        </>
      }
      items={items}
      menuLabel={t("uiList.priority.menu")}
      onPick={(entry) => onChange(entry.id as PriorityLevel)}
    />
  );
}

import { useEffect, useMemo, useState } from "react";
import { Button as AriaButton, MenuTrigger, Popover } from "react-aria-components";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { strictSince } from "@agentshub/core/tasks/filter";
import { Button } from "./Button";
import { MenuBody, type MenuEntry, type MenuSpec } from "./ContextMenu";
import { parseDateTime } from "./dateTime";
import { Dialog } from "./Dialog";
import { Kbd } from "./Kbd";
import { cx, Icon } from "./ui";
import { pressedKey } from "./shortcut";

/** An instant with its offset, else none: the server would read a bare date or a time without an offset
 * differently. */
export function asOfFromSearch(search: string): string | null {
  const v = new URLSearchParams(search).get("asof");
  return v !== null && v.includes("T") ? strictSince(v) : null;
}

/** `DD.MM.YYYY HH:mm` (D16); `seconds` only where two moments shown together share a minute. */
export function showMoment(at: string | Date, seconds = false): string {
  return formatDateTime(typeof at === "string" ? new Date(at) : at, seconds);
}

const minuteOf = (ms: number) => Math.floor(ms / 60_000);

interface Version {
  ms: number;
  at: string;
  label: string;
}

/** Counted in local calendar days, so a day stays a day across a clock change. */
const presets = [
  { id: "preset:hour", label: "uiRecord.asOf.hourAgo", at: (now: Date) => new Date(now.getTime() - 3_600_000) },
  { id: "preset:day", label: "uiRecord.asOf.yesterday", at: (now: Date) => new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1, now.getHours(), now.getMinutes(), now.getSeconds()) },
  { id: "preset:week", label: "uiRecord.asOf.weekAgo", at: (now: Date) => new Date(now.getFullYear(), now.getMonth(), now.getDate() - 7, now.getHours(), now.getMinutes(), now.getSeconds()) },
] as const;

const typing = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu']") !== null);

function typedMoment(text: string, created: number | null, record: string): { at: string } | { error: string } | null {
  if (text.trim() === "") return null;
  try {
    const at = parseDateTime(text);
    if (at === null) return null;
    if (created !== null && new Date(at).getTime() < created) return { error: t("uiRecord.asOf.before", { record }) };
    if (new Date(at).getTime() > Date.now()) return { error: t("uiRecord.asOf.future") };
    return { at };
  } catch (e) {
    return { error: e instanceof Error ? e.message : String(e) };
  }
}

export interface AsOfControlProps {
  at: string | null;
  /** Any order; two at one instant are one. `label` is who, printed after the moment. */
  versions: { seq: number; at: string; label: string }[];
  createdAt: string | null;
  recordLabel: string;
  onChange: (at: string | null) => void;
  /** False while the record's tab is not shown: `Alt+H` is then not taken. Default true. */
  active?: boolean;
  olderNotLoaded?: boolean;
}

/** `Alt+H` opens the menu unless typed into a field, a dialog or a menu. */
export function AsOfControl({ at, versions: given, createdAt, recordLabel, onChange, active = true, olderNotLoaded = false }: AsOfControlProps) {
  const created = createdAt ? new Date(createdAt).getTime() : null;
  const [open, setOpen] = useState(false);
  const [typedOpen, setTypedOpen] = useState(false);
  const [typed, setTyped] = useState("");

  const versions = useMemo<Version[]>(() => {
    const seen = new Set<number>();
    const rows: Version[] = [];
    for (const v of given) {
      const ms = new Date(v.at).getTime();
      if (seen.has(ms)) continue;
      seen.add(ms);
      rows.push({ ms, at: v.at, label: v.label });
    }
    return rows.sort((a, b) => b.ms - a.ms);
  }, [given]);

  // The newest version at or before the moment (the newest of all when it shows now).
  const shown = at === null ? 0 : versions.findIndex((v) => v.ms <= new Date(at).getTime());
  const prev = shown >= 0 ? versions[shown + 1] : undefined;
  const olderInHistory = prev === undefined && olderNotLoaded;
  // From the newest the way is back to now; from before the first one, the first.
  const nextAt: string | null | undefined = shown > 0 ? versions[shown - 1]!.at : shown === 0 ? (at !== null ? null : undefined) : versions.length > 0 ? versions[versions.length - 1]!.at : undefined;

  useEffect(() => {
    if (!active) return;
    const onKey = (e: KeyboardEvent) => {
      if (!e.altKey || e.ctrlKey || e.metaKey || e.shiftKey || pressedKey(e, ["h"]) === null || typing(e.target)) return;
      e.preventDefault();
      setOpen(true);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [active]);

  const items = useMemo<MenuSpec[]>(() => {
    if (!open) return [];
    const now = new Date();
    const before = (d: Date) => created !== null && d.getTime() < created;
    return [
      { id: "custom", label: t("uiRecord.asOf.custom"), icon: "calendar" },
      { separator: true },
      ...presets.map((p) => {
        const instant = p.at(now);
        return { id: p.id, label: t(p.label), disabled: before(instant), kbd: before(instant) ? t("uiRecord.asOf.before", { record: recordLabel }) : showMoment(instant) };
      }),
      { id: "now", label: t("uiRecord.asOf.nowItem"), checked: at === null },
      ...(versions.length > 0
        ? ([
            { group: t("uiRecord.asOf.versions") },
            ...versions.slice(0, 10).map((v) => ({
              id: `version:${v.at}`,
              label: showMoment(
                v.at,
                versions.some((o) => o !== v && minuteOf(o.ms) === minuteOf(v.ms)),
              ),
              kbd: v.label,
            })),
          ] as MenuSpec[])
        : []),
    ];
  }, [open, created, recordLabel, at, versions]);

  const pick = (entry: MenuEntry) => {
    setOpen(false);
    const preset = presets.find((p) => p.id === entry.id);
    if (entry.id === "custom") {
      setTyped("");
      setTypedOpen(true);
    } else if (entry.id === "now") onChange(null);
    else if (entry.id.startsWith("version:")) onChange(entry.id.slice("version:".length));
    else if (preset) onChange(preset.at(new Date()).toISOString());
  };

  const moment = typedMoment(typed, created, recordLabel);
  const label = at === null ? t("uiRecord.asOf.now") : t("uiRecord.asOf.at", { at: showMoment(at) });
  return (
    <div className="flex items-center gap-1">
      <Button small variant="ghost" iconOnly icon="arrow-left" label={t(olderInHistory ? "uiRecord.asOf.olderInHistory" : "uiRecord.asOf.previous")} disabled={!prev} onClick={() => prev && onChange(prev.at)} />
      <MenuTrigger isOpen={open} onOpenChange={setOpen}>
        <span className="inline-flex">
          <AriaButton className={cx("ah-btn", "ah-btn--sm", at !== null && "ah-btn--primary")} aria-label={label}>
            <Icon name="history" />
            <span className="ah-btn__label">{label}</span>
            <Icon name="chevron-down" size={12} />
            <Kbd>{t("uiRecord.asOf.key")}</Kbd>
          </AriaButton>
        </span>
        <Popover className="ah-overlay" placement="bottom end" offset={4}>
          <MenuBody items={items} label={t("uiRecord.asOf.menu")} onPick={pick} />
        </Popover>
      </MenuTrigger>
      <Button small variant="ghost" iconOnly icon="arrow-right" label={t("uiRecord.asOf.next")} disabled={nextAt === undefined} onClick={() => nextAt !== undefined && onChange(nextAt)} />
      <Dialog
        title={t("uiRecord.asOf.dialog", { record: recordLabel })}
        open={typedOpen}
        onClose={() => setTypedOpen(false)}
        primary={{
          label: t("uiRecord.asOf.show"),
          disabled: moment === null || "error" in moment,
          onPress: () => {
            if (moment && "at" in moment) {
              setTypedOpen(false);
              onChange(moment.at);
            }
          },
        }}
      >
        <div className="ah-field">
          <label className="ah-field__label" htmlFor="asof-typed">
            {t("uiRecord.asOf.field")}
          </label>
          <div className={cx("ah-input", moment && "error" in moment && "ah-input--invalid")}>
            <input id="asof-typed" className="ah-input__el ah-mono" value={typed} placeholder={t("uiRecord.asOf.hint")} autoFocus aria-invalid={(moment && "error" in moment) || undefined} onChange={(e) => setTyped(e.target.value)} />
          </div>
          <div className={cx("ah-field__msg", moment && "error" in moment && "ah-field__msg--error")}>
            {moment && "error" in moment ? (
              <>
                <Icon name="exception" size={12} />
                {moment.error}
              </>
            ) : (
              t("uiRecord.asOf.hint")
            )}
          </div>
        </div>
      </Dialog>
    </div>
  );
}

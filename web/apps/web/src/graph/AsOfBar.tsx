import { useMemo, useState } from "react";
import { Button as AriaButton, MenuTrigger, Popover } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { Button } from "../ui/Button";
import { MenuBody, type MenuEntry, type MenuSpec } from "../ui/ContextMenu";
import { Dialog } from "../ui/Dialog";
import { Banner, cx, Icon } from "../ui/ui";
import { showMoment } from "../tasks/card/AsOfControl";
import { parseDateTime } from "../tasks/card/FieldEditors";

/** From the server: the counts are never taken from what is drawn. */
export interface AsOfCounts {
  addedNodes: number;
  removedNodes: number;
  addedEdges: number;
  removedEdges: number;
  /** A walk was cut at its cap: the counts are lower bounds. */
  atLeast: boolean;
}

const minuteOf = (at: string) => Math.floor(new Date(at).getTime() / 60_000);

/** Two steps in one minute are shown with seconds, or they would read the same. */
export function sharesMinute(at: string, before: readonly string[] | null | undefined, after: readonly string[] | null | undefined): boolean {
  return [before?.[0], after?.[0]].some((x) => x !== undefined && minuteOf(x) === minuteOf(at));
}

export interface AsOfBarProps {
  at: string | null;
  before: readonly string[] | null;
  after: readonly string[] | null;
  onPick: (at: string | null) => void;
  words?: { menu: string; dialog: string };
}

/** Counted in local calendar days, so a day stays a day across a clock change. */
const presets = [
  { id: "preset:hour", label: "graphAsof.hourAgo", at: (now: Date) => new Date(now.getTime() - 3_600_000) },
  { id: "preset:day", label: "graphAsof.yesterday", at: (now: Date) => new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1, now.getHours(), now.getMinutes(), now.getSeconds()) },
  { id: "preset:week", label: "graphAsof.weekAgo", at: (now: Date) => new Date(now.getFullYear(), now.getMonth(), now.getDate() - 7, now.getHours(), now.getMinutes(), now.getSeconds()) },
] as const;

function typedMoment(text: string): { at: string } | { error: string } | null {
  if (text.trim() === "") return null;
  try {
    const at = parseDateTime(text);
    if (at === null) return null;
    if (new Date(at).getTime() > Date.now()) return { error: t("graphAsof.future") };
    return { at };
  } catch (e) {
    return { error: e instanceof Error ? e.message : String(e) };
  }
}

/** The typed field sits in a dialog, so its keys never reach the page's shortcuts. */
export function AsOfBar({ at, before, after, onPick, words }: AsOfBarProps) {
  const [open, setOpen] = useState(false);
  const [typedOpen, setTypedOpen] = useState(false);
  const [typed, setTyped] = useState("");

  // From now the step back is the caller's to offer.
  const prev = before ? before[0] : undefined;
  // Past the last later change the picture is now's.
  const next: string | null | undefined = at === null || !after ? undefined : (after[0] ?? null);

  const items = useMemo<MenuSpec[]>(() => {
    if (!open) return [];
    const now = new Date();
    return [
      { id: "custom", label: t("graphAsof.custom"), icon: "calendar" },
      { separator: true },
      ...presets.map((p) => ({ id: p.id, label: t(p.label), kbd: showMoment(p.at(now)) })),
      { id: "now", label: t("graphAsof.nowItem"), checked: at === null },
    ];
  }, [open, at]);

  const pick = (entry: MenuEntry) => {
    setOpen(false);
    const preset = presets.find((p) => p.id === entry.id);
    if (entry.id === "custom") {
      setTyped("");
      setTypedOpen(true);
    } else if (entry.id === "now") onPick(null);
    else if (preset) onPick(preset.at(new Date()).toISOString());
  };

  const moment = typedMoment(typed);
  const label = at === null ? t("graphAsof.now") : t("graphAsof.at", { at: showMoment(at, sharesMinute(at, before, after)) });
  return (
    <div className="flex items-center gap-1" data-graph-asof-control="">
      <Button small variant="ghost" iconOnly icon="arrow-left" label={t("graphAsof.previous")} disabled={prev === undefined} onClick={() => prev !== undefined && onPick(prev)} />
      <MenuTrigger isOpen={open} onOpenChange={setOpen}>
        <span className="inline-flex">
          <AriaButton className={cx("ah-btn", "ah-btn--sm", at !== null && "ah-btn--primary")} aria-label={label}>
            <Icon name="history" />
            <span className="ah-btn__label">{label}</span>
            <Icon name="chevron-down" size={12} />
          </AriaButton>
        </span>
        <Popover className="ah-overlay" placement="bottom end" offset={4}>
          <MenuBody items={items} label={words?.menu ?? t("graphAsof.menu")} onPick={pick} />
        </Popover>
      </MenuTrigger>
      <Button small variant="ghost" iconOnly icon="arrow-right" label={t("graphAsof.next")} disabled={next === undefined} onClick={() => next !== undefined && onPick(next)} />
      <Dialog
        title={words?.dialog ?? t("graphAsof.dialog")}
        open={typedOpen}
        onClose={() => setTypedOpen(false)}
        primary={{
          label: t("graphAsof.show"),
          disabled: moment === null || "error" in moment,
          onPress: () => {
            if (moment && "at" in moment) {
              setTypedOpen(false);
              onPick(moment.at);
            }
          },
        }}
      >
        <div className="ah-field">
          <label className="ah-field__label" htmlFor="graph-asof-typed">
            {t("graphAsof.field")}
          </label>
          <div className={cx("ah-input", moment && "error" in moment && "ah-input--invalid")}>
            <input id="graph-asof-typed" className="ah-input__el ah-mono" value={typed} placeholder={t("graphAsof.hint")} autoFocus aria-invalid={(moment && "error" in moment) || undefined} onChange={(e) => setTyped(e.target.value)} />
          </div>
          <div className={cx("ah-field__msg", moment && "error" in moment && "ah-field__msg--error")}>
            {moment && "error" in moment ? (
              <>
                <Icon name="exception" size={12} />
                {moment.error}
              </>
            ) : (
              t("graphAsof.hint")
            )}
          </div>
        </div>
      </Dialog>
    </div>
  );
}

export function AsOfBanner({ at, counts, seconds = false, onBack }: { at: string; counts: AsOfCounts | null; seconds?: boolean; onBack: () => void }) {
  const moment = showMoment(at, seconds);
  const text = counts
    ? t("graphAsof.bannerCounts", {
        at: moment,
        counts: t(counts.atLeast ? "graphAsof.countsAtLeast" : "graphAsof.counts", {
          addedNodes: counts.addedNodes,
          addedEdges: counts.addedEdges,
          removedNodes: counts.removedNodes,
          removedEdges: counts.removedEdges,
        }),
      })
    : t("graphAsof.banner", { at: moment });
  return (
    <div data-graph-asof="" style={{ display: "contents" }}>
      <Banner tone="info" actions={[{ label: t("graphAsof.back"), onClick: onBack }]}>
        {text}
      </Banner>
    </div>
  );
}
